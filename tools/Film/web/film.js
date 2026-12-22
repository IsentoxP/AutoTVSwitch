import { DURATION, FPS, CAPTIONS, camera, state, createScreens, smooth } from './story.js';
import { buildRoom, MONITORS, TV, LAMP, REMOTE_AT, REMOTE_YAW } from './room.js';
import { encode, check, webp } from './encode.js';

const query = new URLSearchParams(location.search), num = (k, d) => query.has(k) ? +query.get(k) : d;
const post = (path, body) => fetch(path, { method: 'POST', body });
const log = text => post('/log', text);

const VS = `#version 300 es
void main() { vec2 p = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2); gl_Position = vec4(p * 2.0 - 1.0, 0, 1); }`;

// Edge-aware filter; removes the last noise without touching texture, which is divided out first
const DENOISE = `#version 300 es
precision highp float; uniform sampler2D uC, uN, uA; uniform int uStep; uniform float uSigma; out vec4 o;
float l(vec3 c) { return dot(c, vec3(.2126, .7152, .0722)); }
void main() {
  ivec2 p = ivec2(gl_FragCoord.xy), s = textureSize(uC, 0) - 1; vec4 c = texelFetch(uC, p, 0), n = texelFetch(uN, p, 0); vec4 a4 = texelFetch(uA, p, 0); vec3 a = a4.rgb; float keep = a4.a > 1.9 ? 25.0 : 1.0;   // keep print on screens crisp
 
  float k[3] = float[3](.375, .25, .0625), w = 0.0; vec3 sum = vec3(0); float cl = l(c.rgb);
  for (int y = -2; y <= 2; y++) for (int x = -2; x <= 2; x++) {
    ivec2 q = clamp(p + ivec2(x, y) * uStep, ivec2(0), s); vec3 d = texelFetch(uC, q, 0).rgb; vec4 m = texelFetch(uN, q, 0); vec3 b = texelFetch(uA, q, 0).rgb;
    float dn = distance(n.xyz, m.xyz), dz = abs(n.w - m.w) / (0.004 * n.w * float(uStep) + 1e-3), da = distance(a, b) / (0.02 + l(a)), dl = (l(d) - cl) / (uSigma * sqrt(cl + 0.002) + 1e-4);
    float v = k[abs(x)] * k[abs(y)] * exp(-dn * dn * 60.0 - dz * dz * 0.12 - da * da * 10.0 * keep - dl * dl * keep);
    sum += d * v; w += v;
  }
  o = vec4(sum / w, 1);
}`;
const DIVIDE = `#version 300 es
precision highp float; uniform sampler2D uC; uniform sampler2D uA; uniform float uInv; uniform int uClean; out vec4 o; float l(vec3 c) { return dot(c, vec3(.2126, .7152, .0722)); }
void main() {   // a pixel brighter than all of its neighbours (or darker) is a stray sample
  ivec2 p = ivec2(gl_FragCoord.xy), s = textureSize(uC, 0) - 1; o = texelFetch(uC, p, 0); if (uClean > 0 && texelFetch(uA, p, 0).a * uInv < 1.9) {   // screens carry no such noise, only fine print
    float a = -1.0, b = -1.0, c = 1e9, d = 1e9, k = l(o.rgb);          // two brightest and two darkest neighbours
    for (int y = -1; y <= 1; y++) for (int x = -1; x <= 1; x++) if (x != 0 || y != 0) { float v = l(texelFetch(uC, clamp(p + ivec2(x, y), ivec2(0), s), 0).rgb); if (v > a) { b = a; a = v; } else b = max(b, v); if (v < c) { d = c; c = v; } else d = min(d, v); }
    if (k > b) o.rgb *= b / k; else if (k < d) o.rgb *= d / max(k, 1e-6);
  }
  o *= uInv;
}`;
const BLUR = `#version 300 es
precision highp float; uniform sampler2D uC; uniform vec2 uDir; uniform float uFirst; out vec4 o;
void main() {
  vec2 s = vec2(textureSize(uC, 0)), uv = uFirst > 0.0 ? gl_FragCoord.xy * uFirst / s : gl_FragCoord.xy / s; vec3 c = vec3(0); float w = 0.0;
  for (int i = -24; i <= 24; i++) { float g = exp(-float(i * i) / 160.0); vec3 d = texture(uC, uv + uDir * float(i) / s).rgb; c += min(d, vec3(6)) * g; w += g; }
  o = vec4(c / w, 1);
}`;
const GRADE = `#version 300 es
precision highp float; uniform sampler2D uC, uB; uniform vec2 uSize; uniform float uExposure; uniform int uFrame; out vec4 o;
uint pcg(uint v) { uint s = v * 747796405u + 2891336453u; uint w = ((s >> ((s >> 28u) + 4u)) ^ s) * 277803737u; return (w >> 22u) ^ w; }
vec3 aces(vec3 v) {
  v = v * mat3(0.59719, 0.35458, 0.04823, 0.07600, 0.90834, 0.01566, 0.02840, 0.13383, 0.83777);
  v = (v * (v + 0.0245786) - 0.000090537) / (v * (0.983729 * v + 0.4329510) + 0.238081);
  return clamp(v * mat3(1.60475, -0.53108, -0.07367, -0.10208, 1.10813, -0.00605, -0.00327, -0.07276, 1.07602), 0.0, 1.0);
}
void main() {
  vec2 uv = gl_FragCoord.xy / uSize; vec3 c = texelFetch(uC, ivec2(gl_FragCoord.xy), 0).rgb;
  c = mix(c, texture(uB, uv).rgb, 0.055); vec2 d = (uv - 0.5) * vec2(uSize.x / uSize.y, 1); c *= 1.0 - 0.28 * smoothstep(0.25, 1.1, length(d));
  c = aces(c * uExposure * 1.65); c = mix(c * 12.92, 1.055 * pow(c, vec3(1.0 / 2.4)) - 0.055, step(0.0031308, c));
  uint h = pcg(uint(gl_FragCoord.x) + pcg(uint(gl_FragCoord.y) + pcg(uint(uFrame)))); float n = float(h >> 8u) / 16777216.0 - 0.5;
  o = vec4(c + n * 1.6 / 255.0, 1);
}`;

async function createRenderer(W, H) {
  const canvas = document.createElement('canvas'); canvas.width = W; canvas.height = H;
  const gl = canvas.getContext('webgl2', { antialias: false, alpha: false, preserveDrawingBuffer: true, powerPreference: 'high-performance' });
  for (const e of ['EXT_color_buffer_float', 'EXT_float_blend', 'OES_texture_float_linear', 'EXT_texture_filter_anisotropic']) if (!gl.getExtension(e)) throw new Error(`${e} missing`);
  const info = gl.getExtension('WEBGL_debug_renderer_info'); await log(`GPU: ${gl.getParameter(info.UNMASKED_RENDERER_WEBGL)}`);
  const program = fs => {
    const p = gl.createProgram();
    for (const [type, src] of [[gl.VERTEX_SHADER, VS], [gl.FRAGMENT_SHADER, fs]]) { const s = gl.createShader(type); gl.shaderSource(s, src); gl.compileShader(s); if (!gl.getShaderParameter(s, gl.COMPILE_STATUS)) throw new Error(gl.getShaderInfoLog(s)); gl.attachShader(p, s); }
    gl.linkProgram(p); if (!gl.getProgramParameter(p, gl.LINK_STATUS)) throw new Error(gl.getProgramInfoLog(p));
    const cache = {}; return { p, u: n => cache[n] ??= gl.getUniformLocation(p, n) };
  };
  const t0 = performance.now(), trace = program(await (await fetch('trace.glsl')).text()), denoise = program(DENOISE), divide = program(DIVIDE), blur = program(BLUR), grade = program(GRADE);
  await log(`shaders: ${((performance.now() - t0) / 1000).toFixed(1)} s`);
  gl.bindVertexArray(gl.createVertexArray());

  const target = (w, h, n, format = gl.RGBA32F) => {
    const fb = gl.createFramebuffer(), tex = []; gl.bindFramebuffer(gl.FRAMEBUFFER, fb);
    for (let i = 0; i < n; i++) { const t = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D, t); gl.texStorage2D(gl.TEXTURE_2D, 1, format, w, h); for (const f of [gl.TEXTURE_MIN_FILTER, gl.TEXTURE_MAG_FILTER]) gl.texParameteri(gl.TEXTURE_2D, f, gl.LINEAR); for (const f of [gl.TEXTURE_WRAP_S, gl.TEXTURE_WRAP_T]) gl.texParameteri(gl.TEXTURE_2D, f, gl.CLAMP_TO_EDGE); gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0 + i, gl.TEXTURE_2D, t, 0); tex.push(t); }
    gl.drawBuffers(tex.map((_, i) => gl.COLOR_ATTACHMENT0 + i)); return { fb, tex, w, h };
  };
  const acc = target(W, H, 3), avg = [0, 1, 2].map(() => target(W, H, 1)), ping = target(W, H, 1), BW = W >> 2, BH = H >> 2, bloom = [target(BW, BH, 1, gl.RGBA16F), target(BW, BH, 1, gl.RGBA16F)];
  const image = (srgb) => { const t = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D, t); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR); for (const f of [gl.TEXTURE_WRAP_S, gl.TEXTURE_WRAP_T]) gl.texParameteri(gl.TEXTURE_2D, f, gl.CLAMP_TO_EDGE); return (c) => { gl.bindTexture(gl.TEXTURE_2D, t); gl.texImage2D(gl.TEXTURE_2D, 0, srgb ? gl.SRGB8_ALPHA8 : gl.RGBA8, gl.RGBA, gl.UNSIGNED_BYTE, c); gl.generateMipmap(gl.TEXTURE_2D); return t; }; };
  const upA = image(true), upB = image(true), upTv = image(true), upDecal = image(false);
  const data = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D, data); for (const f of [gl.TEXTURE_MIN_FILTER, gl.TEXTURE_MAG_FILTER]) gl.texParameteri(gl.TEXTURE_2D, f, gl.NEAREST);

  const small = document.createElement('canvas'); small.width = 32; small.height = 18; const sg = small.getContext('2d', { willReadFrequently: true });
  const average = c => { sg.drawImage(c, 0, 0, 32, 18); const d = sg.getImageData(0, 0, 32, 18).data, s = [0, 0, 0]; for (let i = 0; i < d.length; i += 4) for (let k = 0; k < 3; k++) s[k] += Math.pow(d[i + k] / 255, 2.2); return s.map(v => v / 576); };
  const bind = (prog, name, unit, tex) => { gl.activeTexture(gl.TEXTURE0 + unit); gl.bindTexture(gl.TEXTURE_2D, tex); gl.uniform1i(prog.u(name), unit); };
  const draw = (t, w = t.w, h = t.h) => { gl.bindFramebuffer(gl.FRAMEBUFFER, t.fb ?? null); gl.viewport(0, 0, w, h); gl.drawArrays(gl.TRIANGLES, 0, 3); };
  const screens = await createScreens(); let shown = -1, texA, texB, avgA, avgB;

  return async function render(t, frame, spp) {
    const s = state(t); screens.draw(t, s);
    const room = buildRoom(s), GAIN = 11;
    gl.activeTexture(gl.TEXTURE0);
    if (s.monitors !== shown) { shown = s.monitors; texA = upA(screens.monA); texB = upB(screens.monB); avgA = average(screens.monA); avgB = average(screens.monB); }
    const texTv = upTv(screens.tv), decal = upDecal(screens.decal);
    gl.bindTexture(gl.TEXTURE_2D, data); gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA32F, 4, room.count, 0, gl.RGBA, gl.FLOAT, room.prims);

    const rects = MONITORS.map((m, i) => { const c = Math.cos(m.yaw), k = Math.sin(m.yaw); return { c: [m.c[0] + k * 0.0093, m.c[1], m.c[2] + c * 0.0093], u: [0.305 * c, 0, -0.305 * k], v: [0, 0.1716, 0], e: [GAIN, GAIN, GAIN], a: i ? avgB : avgA }; });
    rects.push({ c: TV.c, u: [TV.h[0], 0, 0], v: [0, TV.h[1], 0], e: [GAIN, GAIN, GAIN], a: average(screens.tv) });
    rects.push({ c: [-3.89, 1.45, 2.3], u: [0, 0, -0.75], v: [0, 0.75, 0], e: [1.7, 2.5, 3.9], a: [1, 1, 1] });      // dusk through a window
    rects.push({ c: [-0.2, 2.69, 3.2], u: [1.6, 0, 0], v: [0, 0, -0.9], e: [1.25, 1.28, 1.36], a: [1, 1, 1] });     // soft fill from the ceiling
    // v has to point so that u x v faces into the room
    rects[3].u = [0, 0, -0.75]; rects[4].v = [0, 0, 0.9];
    const arr = k => new Float32Array(rects.flatMap(r => k === 'a' ? r.a.map((v, i) => v * r.e[i]) : r[k]));

    gl.useProgram(trace.p); bind(trace, 'uPrims', 0, data); bind(trace, 'uTexA', 1, texA); bind(trace, 'uTexB', 2, texB); bind(trace, 'uTexTv', 3, texTv); bind(trace, 'uDecal', 4, decal);
    gl.uniform4fv(trace.u('uGMin'), room.min); gl.uniform4fv(trace.u('uGMax'), room.max); gl.uniform1i(trace.u('uGroups'), room.groups);
    gl.uniform3fv(trace.u('uRectC'), arr('c')); gl.uniform3fv(trace.u('uRectU'), arr('u')); gl.uniform3fv(trace.u('uRectV'), arr('v')); gl.uniform3fv(trace.u('uRectE'), arr('e')); gl.uniform3fv(trace.u('uRectAvg'), arr('a'));
    gl.uniform4f(trace.u('uLamp'), ...LAMP); gl.uniform3f(trace.u('uLampE'), 34, 22, 12.5); gl.uniform1f(trace.u("uGlow"), 1.55 / GAIN); gl.uniform4f(trace.u('uRemote'), ...REMOTE_AT, REMOTE_YAW);
    const c0 = camera(t), c1 = camera(t + 0.5 / FPS);
    for (const k of ['P', 'X', 'Y', 'Z']) { gl.uniform3f(trace.u(`uCam${k}0`), ...c0[k]); gl.uniform3f(trace.u(`uCam${k}1`), ...c1[k]); }
    gl.uniform3f(trace.u('uLens'), c0.tan, c0.aperture, c0.focus); gl.uniform2f(trace.u('uSize'), W, H); gl.uniform1i(trace.u('uFrame'), frame);
    gl.bindFramebuffer(gl.FRAMEBUFFER, acc.fb); gl.clearColor(0, 0, 0, 0); gl.clear(gl.COLOR_BUFFER_BIT);
    gl.enable(gl.BLEND); gl.blendFunc(gl.ONE, gl.ONE);
    const chunk = num('chunk', 8), px = new Uint8Array(4);
    for (let i = 0; i < spp; i += chunk) {
      gl.uniform1i(trace.u('uSample'), i); gl.uniform1i(trace.u('uCount'), Math.min(chunk, spp - i)); draw(acc);
      const sync = gl.fenceSync(gl.SYNC_GPU_COMMANDS_COMPLETE, 0); gl.flush();
      while (gl.clientWaitSync(sync, 0, 0) === gl.TIMEOUT_EXPIRED) await new Promise(r => { const c = new MessageChannel(); c.port1.onmessage = r; c.port2.postMessage(0); });
      gl.deleteSync(sync);
    }
    gl.disable(gl.BLEND);

    gl.useProgram(divide.p); bind(divide, "uA", 1, acc.tex[2]); gl.uniform1f(divide.u('uInv'), 1 / spp); for (let i = 0; i < 3; i++) { gl.uniform1i(divide.u("uClean"), i ? 0 : 1); bind(divide, 'uC', 0, acc.tex[i]); draw(avg[i]); }
    let from = avg[0], to = ping; const passes = num('denoise', 3);
    gl.useProgram(denoise.p); bind(denoise, 'uN', 1, avg[1].tex[0]); bind(denoise, 'uA', 2, avg[2].tex[0]);
    for (let i = 0; i < passes; i++) { bind(denoise, 'uC', 0, from.tex[0]); gl.uniform1i(denoise.u('uStep'), 1 << i); gl.uniform1f(denoise.u('uSigma'), num("sigma", 2.4) / Math.sqrt(spp) / (1 << i) * 2); draw(to); [from, to] = [to, from]; }
    gl.useProgram(blur.p); bind(blur, 'uC', 0, from.tex[0]); gl.uniform1f(blur.u('uFirst'), 4); gl.uniform2f(blur.u('uDir'), 4 * W / 960 / 2, 0); draw(bloom[0]);
    bind(blur, 'uC', 0, bloom[0].tex[0]); gl.uniform1f(blur.u('uFirst'), 0); gl.uniform2f(blur.u('uDir'), 0, W / 960 / 2); draw(bloom[1]);
    gl.useProgram(grade.p); bind(grade, 'uC', 0, from.tex[0]); bind(grade, 'uB', 1, bloom[1].tex[0]); gl.uniform2f(grade.u('uSize'), W, H); gl.uniform1f(grade.u('uExposure'), num("exposure", 1.35)); gl.uniform1i(grade.u('uFrame'), frame); draw({ w: W, h: H });
    if (gl.isContextLost()) throw new Error('GPU context lost');
    return canvas;
  };
}
const workers = Array.from({ length: 3 }, () => { const w = new Worker("save.js"); w.free = Promise.resolve(); return w; });
let turn = 0;
// Hands the picture to a worker; waits only if that one is still busy
async function save(name, canvas) {
  const w = workers[turn++ % workers.length]; await w.free; const image = await createImageBitmap(canvas);
  w.free = new Promise((ok, no) => { w.onmessage = e => e.data ? no(new Error(e.data)) : ok(); }); w.free.catch(() => {}); w.postMessage({ image, name }, [image]);
}

async function main() {
  const W = num('w', 1920), H = Math.round(W * 9 / 16), spp = num('spp', 64), mode = query.get('mode');
  if (mode === 'check') return check({ query, num, FPS });
  if (mode === 'encode') return encode({ query, num, post, log, captions: CAPTIONS, smooth, FPS, DURATION });
  if (mode === 'webp') return webp({ query, num, post, log, captions: CAPTIONS, smooth, FPS, DURATION });
  const render = await createRenderer(W, H);
  const times = mode === 'still' ? query.get('t').split(',').map(Number) : [];
  const total = mode === 'still' ? times.length : num('to', DURATION * FPS), first = num('from', 0), step = num('step', 1), began = performance.now(); let made = 0;
  for (let f = first; f < total; f += step) {
    const name = mode === 'still' ? `${query.get('name') ?? 'still'}_${times[f]}.png` : `f${String(f).padStart(4, '0')}.png`;
    if (mode !== 'still' && (await fetch(`/out/${name}`, { method: 'HEAD' })).ok) continue;
    const t = mode === 'still' ? times[f] : f / FPS, start = performance.now();
    await save(name, await render(t, f, spp)); made++;
    if (mode === 'still' || made % 30 === 0) await log(`${name}  ${((performance.now() - start) / 1000).toFixed(2)} s  (average ${((performance.now() - began) / 1000 / made).toFixed(2)} s)`);
    if (query.has('seconds') && performance.now() - began > num('seconds') * 1000) break;
  }
  await Promise.all(workers.map(w => w.free));
  return `${made} images in ${((performance.now() - began) / 1000).toFixed(0)} s`;
}
main().then(r => post('/done', r), e => post('/fail', String(e?.stack ?? e)));
