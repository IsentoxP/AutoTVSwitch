// Rendered frames to an H.264 MP4, with a minimal muxer so no other tool is needed.
const bytes = (...parts) => { const list = parts.map(p => typeof p === 'number' ? new Uint8Array([p]) : typeof p === 'string' ? new TextEncoder().encode(p) : p), out = new Uint8Array(list.reduce((s, p) => s + p.length, 0)); let o = 0; for (const p of list) { out.set(p, o); o += p.length; } return out; };
const u16 = v => new Uint8Array([v >> 8, v]), u32 = v => new Uint8Array([v >>> 24, v >> 16, v >> 8, v]);
const box = (type, ...parts) => { const body = bytes(...parts); return bytes(u32(body.length + 8), type, body); };
const full = (type, flags, ...parts) => box(type, u32(flags), ...parts);
const zeros = n => new Uint8Array(n);
const MATRIX = bytes(u32(0x10000), zeros(12), u32(0x10000), zeros(12), u32(0x40000000));

export function mux(chunks, avcC, W, H, fps) {
  const scale = fps * 256, delta = 256, n = chunks.length, length = n * delta;
  const ftyp = box('ftyp', 'isom', u32(512), 'isom', 'iso2', 'avc1', 'mp41');
  const sizes = bytes(...chunks.map(c => u32(c.data.length))), keys = chunks.flatMap((c, i) => c.key ? [i + 1] : []);
  const moov = offset => box('moov',
    full('mvhd', 0, zeros(8), u32(scale), u32(length), u32(0x10000), u16(0x100), zeros(10), MATRIX, zeros(24), u32(2)),
    box('trak',
      full('tkhd', 3, zeros(8), u32(1), zeros(4), u32(length), zeros(16), MATRIX, u32(W << 16), u32(H << 16)),
      box('mdia', full('mdhd', 0, zeros(8), u32(scale), u32(length), u16(0x55c4), u16(0)), full('hdlr', 0, zeros(4), 'vide', zeros(12), 'Video', 0),
        box('minf', full('vmhd', 1, zeros(8)), box('dinf', full('dref', 0, u32(1), full('url ', 1))),
          box('stbl',
            full('stsd', 0, u32(1), box('avc1', zeros(6), u16(1), zeros(16), u16(W), u16(H), u32(0x480000), u32(0x480000), zeros(4), u16(1), zeros(32), u16(24), u16(0xffff), box('avcC', avcC), box('colr', 'nclx', u16(1), u16(1), u16(1), 0))),
            full('stts', 0, u32(1), u32(n), u32(delta)), full('stss', 0, u32(keys.length), ...keys.map(u32)), full('stsc', 0, u32(1), u32(1), u32(n), u32(1)),
            full('stsz', 0, u32(0), u32(n), sizes), full('stco', 0, u32(1), u32(offset)))))));
  const head = ftyp.length + moov(0).length + 8;   // index first, so the video starts before it is fully loaded
  return new Blob([ftyp, moov(head), u32(chunks.reduce((s, c) => s + c.data.length, 8)), 'mdat', ...chunks.map(c => c.data)], { type: 'video/mp4' });
}

export async function encode({ query, num, post, log, captions, smooth, FPS, DURATION }) {
  const total = num('to', DURATION * FPS), first = num('from', 0), load = async f => createImageBitmap(await (await fetch(`/out/f${String(f).padStart(4, '0')}.png`)).blob());
  const probe = await load(first), W = probe.width, H = probe.height, chunks = []; let avcC, failed;
  const canvas = new OffscreenCanvas(W, H), g = canvas.getContext('2d', { alpha: false, willReadFrequently: true }), yuv = new Uint8ClampedArray(W * H * 3 / 2);
  const encoder = new VideoEncoder({
    output: (c, meta) => { const d = new Uint8Array(c.byteLength); c.copyTo(d); chunks.push({ data: d, key: c.type === 'key', time: c.timestamp }); if (meta?.decoderConfig?.description) { avcC = new Uint8Array(meta.decoderConfig.description); log(`color: ${JSON.stringify(meta.decoderConfig.colorSpace)}`); } },
    error: e => failed = e,
  });
  const config = { codec: 'avc1.64002a', width: W, height: H, framerate: FPS, bitrate: num('mbit', 24) * 1e6, latencyMode: 'quality', bitrateMode: 'variable', avc: { format: 'avc' } };
  if (!(await VideoEncoder.isConfigSupported(config)).supported) throw new Error('H.264 encoder not available');
  encoder.configure(config);
  for (let f = first; f < total; f++) {
    const image = await load(f); g.drawImage(image, 0, 0); image.close();
    if (num('captions', 0)) caption(g, f / FPS, W, H, captions, smooth);
    const frame = new VideoFrame(toYuv(g.getImageData(0, 0, W, H).data, W, H, yuv), { format: 'I420', codedWidth: W, codedHeight: H, colorSpace: { primaries: 'bt709', transfer: 'bt709', matrix: 'bt709', fullRange: false }, timestamp: Math.round((f - first) * 1e6 / FPS), duration: Math.round(1e6 / FPS) });
    encoder.encode(frame, { keyFrame: (f - first) % (FPS * 2) === 0 }); frame.close();
    while (encoder.encodeQueueSize > 4) await new Promise(r => setTimeout(r, 2));
    if (failed) throw failed; if (f % 120 === 0) await log(`encoding ${f}/${total}`);
  }
  await encoder.flush(); if (failed) throw failed;
  if (chunks.some((c, i) => i && c.time <= chunks[i - 1].time)) throw new Error('Encoder reordered frames');
  const file = mux(chunks, avcC, W, H, FPS); await post(`/out/${query.get('name') ?? 'film.mp4'}`, file);
  return `${chunks.length} frames, ${(file.size / 1e6).toFixed(1)} MB`;
}

function caption(g, t, W, H, captions, smooth) {
  for (const [a, b, text] of captions) {
    const k = smooth(a, a + 0.45, t) * (1 - smooth(b - 0.4, b, t)); if (k <= 0) continue;
    g.globalAlpha = k; g.font = `600 ${H * 0.056}px "Segoe UI Variable Display","Segoe UI",sans-serif`; g.fillStyle = '#fff'; g.shadowColor = 'rgba(0,0,0,.75)'; g.shadowBlur = H * 0.025;
    g.fillText(text, W * 0.05, H * 0.92 + (1 - smooth(a, a + 0.45, t)) * H * 0.012); g.globalAlpha = 1; g.shadowBlur = 0;
  }
}

// Frames to an animated WebP: unlike a video, a README plays it by itself
export async function webp({ query, num, post, log, captions, smooth, FPS, DURATION }) {
  const total = num('to', DURATION * FPS), step = num('step', 2), w = num('w', 1280), h = w * 9 / 16, u24 = v => new Uint8Array([v, v >> 8, v >> 16]), le32 = v => new Uint8Array([v, v >> 8, v >> 16, v >>> 24]);
  const chunk = (type, ...parts) => { const body = bytes(...parts); return bytes(type, le32(body.length), body, zeros(body.length & 1)); };
  const big = new OffscreenCanvas(1920, 1080), g = big.getContext('2d', { alpha: false }), small = new OffscreenCanvas(w, h), s = small.getContext('2d', { alpha: false }), frames = [];
  s.imageSmoothingQuality = 'high';
  for (let f = 0; f < total; f += step) {
    const image = await createImageBitmap(await (await fetch(`/out/f${String(f).padStart(4, '0')}.png`)).blob()); g.drawImage(image, 0, 0, 1920, 1080); image.close();
    caption(g, f / FPS, 1920, 1080, captions, smooth); s.drawImage(big, 0, 0, w, h);
    const d = new Uint8Array(await (await small.convertToBlob({ type: 'image/webp', quality: num('q', 60) / 100 })).arrayBuffer()), v = new DataView(d.buffer);
    let o = 12; while (String.fromCharCode(...d.subarray(o, o + 4)) !== 'VP8 ') { o += 8 + v.getUint32(o + 4, true); o += o & 1; if (o >= d.length) throw new Error('No VP8 data'); }
    const size = v.getUint32(o + 4, true), ms = x => Math.round(x * 1000 / FPS);
    frames.push(chunk('ANMF', zeros(6), u24(w - 1), u24(h - 1), u24(ms(f + step) - ms(f)), 2, d.subarray(o, o + 8 + size + (size & 1))));
    if (f % 120 === 0) await log(`frame ${f}/${total}`);
  }
  const body = bytes('WEBP', chunk('VP8X', 2, zeros(3), u24(w - 1), u24(h - 1)), chunk('ANIM', zeros(4), zeros(2)), ...frames), file = new Blob([bytes('RIFF', le32(body.length), body)]);
  const decoder = new ImageDecoder({ data: await file.arrayBuffer(), type: 'image/webp' }); await decoder.tracks.ready;
  const { frameCount, repetitionCount } = decoder.tracks.selectedTrack, last = (await decoder.decode({ frameIndex: frameCount - 1 })).image;
  await post(`/out/${query.get('name') ?? 'film.webp'}`, file);
  return `${frameCount} frames, loops: ${repetitionCount}, ends at ${(last.timestamp + last.duration) / 1e6} s, ${last.codedWidth}x${last.codedHeight}, ${(file.size / 1e6).toFixed(1)} MB`;
}

// Canvas to limited-range BT.709 4:2:0, so the colors do not depend on the browser's own conversion
function toYuv(px, W, H, out) {
  const cw = W >> 1, u = W * H, v = u + cw * (H >> 1);
  for (let i = 0, p = 0; i < u; i++, p += 4) out[i] = 16.5 + 0.182586 * px[p] + 0.614231 * px[p + 1] + 0.062007 * px[p + 2];
  for (let y = 0; y < H; y += 2) for (let x = 0; x < W; x += 2) {
    const a = (y * W + x) * 4, b = a + W * 4, r = (px[a] + px[a + 4] + px[b] + px[b + 4]) / 4, g = (px[a + 1] + px[a + 5] + px[b + 1] + px[b + 5]) / 4, l = (px[a + 2] + px[a + 6] + px[b + 2] + px[b + 6]) / 4, c = (y >> 1) * cw + (x >> 1);
    out[u + c] = 128.5 - 0.100644 * r - 0.338572 * g + 0.439216 * l; out[v + c] = 128.5 + 0.439216 * r - 0.398942 * g - 0.040274 * l;
  }
  return out;
}

// Plays the finished file and compares it with the rendered frames
export async function check({ query, num, FPS }) {
  const video = document.createElement('video'); video.muted = true; video.src = URL.createObjectURL(await (await fetch(`/out/${query.get("name")}`)).blob());
  await new Promise((ok, no) => { video.onloadeddata = ok; video.onerror = () => no(new Error(video.error.message)); });
  const lines = [`${video.videoWidth}x${video.videoHeight}, ${video.duration.toFixed(2)} s`], W = 480, H = 270;
  for (const f of query.get('frames').split(',').map(Number)) {
    await new Promise(r => { video.onseeked = r; video.currentTime = (f + 0.5) / FPS; });
    const image = await createImageBitmap(await (await fetch(`/out/f${String(f).padStart(4, '0')}.png`)).blob());
    const [a, b] = [video, image].map(s => { const c = new OffscreenCanvas(W, H), g = c.getContext('2d'); g.drawImage(s, 0, 0, W, H); return g.getImageData(0, 0, W, H * 0.8).data; });
    const mean = d => [0, 1, 2].map(k => { let s = 0; for (let i = k; i < d.length; i += 4) s += d[i]; return (s / d.length * 4).toFixed(1); }).join(' ');
    let e = 0; for (let i = 0; i < a.length; i++) e += Math.abs(a[i] - b[i]);
    if (query.has("snap")) { const c = new OffscreenCanvas(video.videoWidth, video.videoHeight); c.getContext("2d").drawImage(video, 0, 0); await fetch(`/out/snap_${f}.png`, { method: "POST", body: await c.convertToBlob() }); }
    lines.push(`frame ${f}: video ${mean(a)} | render ${mean(b)} | difference ${(e / a.length).toFixed(2)}`);
  }
  return lines.join('\n');
}
