// Timing, camera and everything shown on the screens.
export const DURATION = 18, FPS = 60;
const PACE = DURATION / 16;   // the times below are written for 16 s

export const T = Object.fromEntries(Object.entries({ list: 3.6, down: 4.35, ok: 5.05, off: 6.9, tvPc: 7.45, toast: 8.7, toastEnd: 10.9, home: 12.0, tvHome: 12.35, on: 13.05 }).map(([k, v]) => [k, v * PACE]));

export const CAPTIONS = [
  [0.4, 2.7, 'Your PC, at the desk.'],
  [3.3, 5.9, 'Pick its HDMI input on the TV.'],
  [6.9, 10.6, 'Windows follows.'],
  [11.3, 13.0, 'Press Home.'],
  [13.4, 15.7, 'Back at the desk.'],
].map(([a, b, text]) => [a * PACE, b * PACE, text]);

const clamp = (x, a = 0, b = 1) => Math.min(b, Math.max(a, x));
export const smooth = (a, b, t) => { const x = clamp((t - a) / (b - a)); return x * x * (3 - 2 * x); };
const pulse = (t, at, len = 0.16) => smooth(at - 0.09, at, t) * (1 - smooth(at + len, at + len + 0.22, t));

// time, position, target, vertical fov, focus point, aperture radius
const REMOTE = [1.03, 0.43, 1.88], TV = [1.15, 0.92, 0.25], DESK = [-2.0, 1.08, 0.34];
const KEYS = [
  [0.0, [-1.50, 1.26, 1.78], [-1.93, 1.03, 0.30], 36, DESK, 0.010],
  [1.8, [-1.28, 1.22, 1.72], [-1.88, 1.02, 0.30], 36, DESK, 0.010],
  [3.7, [0.86, 0.665, 2.43], [1.03, 0.49, 1.45], 46, REMOTE, 0.0034],
  [5.2, [0.90, 0.655, 2.40], [1.04, 0.485, 1.42], 46, REMOTE, 0.0034],
  [5.7, [0.86, 0.72, 2.52], [1.04, 0.66, 1.00], 44, TV, 0.005],
  [6.65, [-0.42, 1.42, 5.05], [-0.38, 0.86, 0.40], 38, [-0.4, 0.9, 0.4], 0.012],
  [7.7, [-0.36, 1.40, 5.00], [-0.33, 0.86, 0.40], 38, [-0.4, 0.9, 0.4], 0.012],
  [9.6, [1.42, 1.02, 2.50], [1.17, 0.90, 0.24], 35, TV, 0.010],
  [10.7, [1.34, 0.98, 2.40], [1.16, 0.88, 0.24], 35, TV, 0.010],
  [11.55, [0.965, 0.605, 2.27], [1.045, 0.375, 1.29], 46, REMOTE, 0.0030],
  [12.2, [0.950, 0.595, 2.245], [1.040, 0.365, 1.265], 46, REMOTE, 0.0030],
  [12.7, [0.74, 0.78, 2.58], [0.86, 0.70, 0.90], 43, TV, 0.006],
  [13.5, [-0.45, 1.24, 2.95], [-0.95, 0.96, 0.35], 40, DESK, 0.010],
  [15.0, [-1.44, 1.265, 1.86], [-1.91, 1.03, 0.30], 36, DESK, 0.010],
  [16.0, [-1.50, 1.26, 1.78], [-1.93, 1.03, 0.30], 36, DESK, 0.010],
].map(([t, ...rest]) => [t * PACE, ...rest]);
const flat = KEYS.map(k => [...k[1], ...k[2], k[3], ...k[4], k[5]]);

// Monotone cubic interpolation: smooth, without overshooting a key
function pchip(t, c) {
  const n = KEYS.length, x = i => KEYS[i][0], y = i => flat[i][c];
  let i = 0; while (i < n - 2 && t > x(i + 1)) i++;
  const slope = j => (y(j + 1) - y(j)) / (x(j + 1) - x(j));
  const tan = j => {
    if (j === 0 || j === n - 1) return 0;
    const a = slope(j - 1), b = slope(j), h0 = x(j) - x(j - 1), h1 = x(j + 1) - x(j);
    if (a * b <= 0) return 0;
    const w1 = 2 * h1 + h0, w2 = h1 + 2 * h0; return (w1 + w2) / (w1 / a + w2 / b);
  };
  const h = x(i + 1) - x(i), s = clamp((t - x(i)) / h), s2 = s * s, s3 = s2 * s;
  return (2 * s3 - 3 * s2 + 1) * y(i) + (s3 - 2 * s2 + s) * h * tan(i) + (3 * s2 - 2 * s3) * y(i + 1) + (s3 - s2) * h * tan(i + 1);
}
const sub = (a, b) => a.map((v, i) => v - b[i]), dot = (a, b) => a.reduce((s, v, i) => s + v * b[i], 0);
const norm = a => { const l = Math.hypot(...a); return a.map(v => v / l); };
const cross = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];

export function camera(t) {
  t = clamp(t, 0, DURATION);
  const v = flat[0].map((_, c) => pchip(t, c));
  // A trace of handheld movement that closes with the loop
  const w = 2 * Math.PI / DURATION, s = 0.0035;
  const p = [v[0] + s * Math.sin(w * 3 * t), v[1] + s * 0.8 * Math.sin(w * 4 * t + 1), v[2]], g = [v[3], v[4], v[5]];
  const Z = norm(sub(g, p)), X = norm(cross(Z, [0, 1, 0])), Y = cross(X, Z);
  return { P: p, X, Y, Z, tan: Math.tan(v[6] * Math.PI / 360), focus: dot(sub([v[7], v[8], v[9]], p), Z), aperture: v[10] };
}

export function state(t) {
  return {
    monitors: t < T.off ? 1 : t < T.on ? 1 - smooth(T.off, T.off + 0.12, t) : smooth(T.on, T.on + 0.35, t),
    pressDown: pulse(t, T.down), pressOk: pulse(t, T.ok), pressHome: pulse(t, T.home),
  };
}

// ---------- screens
const F = '"Segoe UI Variable Display","Segoe UI",sans-serif';
const make = (w, h) => { const c = document.createElement('canvas'); c.width = w; c.height = h; return [c, c.getContext('2d')]; };
const rr = (g, x, y, w, h, r) => { g.beginPath(); g.roundRect(x, y, w, h, r); };
const lin = (g, x0, y0, x1, y1, stops) => { const l = g.createLinearGradient(x0, y0, x1, y1); stops.forEach(([o, c]) => l.addColorStop(o, c)); return l; };
let seed = 7; const rand = () => (seed = (seed * 16807) % 2147483647) / 2147483647;

function wallpaper(w, h) {
  const [c, g] = make(w, h);
  g.fillStyle = lin(g, 0, 0, w, h, [[0, '#8fa6c4'], [0.5, '#5d7698'], [1, '#2b3a53']]); g.fillRect(0, 0, w, h);
  for (let i = 0; i < 5; i++) {
    const y = h * (0.30 + i * 0.17), a = h * (0.30 - i * 0.025);
    g.beginPath(); g.moveTo(0, y + a * 0.6); g.bezierCurveTo(w * 0.28, y - a * 1.3, w * 0.52, y + a * 1.7, w, y - a * 0.8); g.lineTo(w, h); g.lineTo(0, h); g.closePath();
    g.shadowColor = 'rgba(10,18,34,.38)'; g.shadowBlur = h * 0.11; g.shadowOffsetY = -h * 0.012;
    const k = i / 4; g.fillStyle = lin(g, 0, y - a, w, y + a * 2, [[0, `rgb(${150 - 112 * k},${174 - 120 * k},${204 - 126 * k})`], [1, `rgb(${84 - 62 * k},${108 - 76 * k},${144 - 92 * k})`]]); g.fill();
  }
  return c;
}
function landscape(w, h, p) {   // abstract poster: sky, sun, hills
  const [c, g] = make(w, h);
  g.fillStyle = lin(g, 0, 0, 0, h, [[0, p[0]], [0.75, p[1]]]); g.fillRect(0, 0, w, h);
  g.fillStyle = p[2]; g.beginPath(); g.arc(w * p[4], h * 0.42, h * 0.13, 0, 7); g.fill();
  for (let i = 0; i < 4; i++) {
    const o = rand() * 9, y = h * (0.52 + i * 0.12); g.beginPath(); g.moveTo(0, h);
    for (let x = 0; x <= w; x += 6) g.lineTo(x, y + h * 0.07 * Math.sin(x / w * (3 + i) + o) + h * 0.025 * Math.sin(x / w * 13 + o * 2));
    g.lineTo(w, h); g.closePath(); g.globalAlpha = 0.45 + 0.18 * i; g.fillStyle = p[3]; g.fill(); g.globalAlpha = 1;
  }
  return c;
}
function taskbar(g, w, h) {
  const b = h * 0.045; g.fillStyle = 'rgba(16,20,28,.86)'; g.fillRect(0, h - b, w, b);
  const s = b * 0.5, x0 = w / 2 - s * 5;
  ['#7fb2ee', '#d5dae2', '#e2b765', '#7bc0b4', '#b0a4d8', '#d5dae2'].forEach((c, i) => {
    g.fillStyle = c; rr(g, x0 + i * s * 1.8, h - b * 0.75, s, s, s * 0.22); g.fill();
    if (i === 0) { g.fillStyle = 'rgb(16,20,28)'; g.fillRect(x0 + s * 0.46, h - b * 0.75, s * 0.08, s); g.fillRect(x0, h - b * 0.75 + s * 0.46, s, s * 0.08); }
  });
  g.fillStyle = '#e8ebf0'; g.font = `${b * 0.34}px ${F}`; g.textAlign = 'right'; g.fillText('20:15', w - b * 0.5, h - b * 0.38); g.textAlign = 'left';
}
function shadowed(g, draw) { g.save(); g.shadowColor = 'rgba(0,0,0,.55)'; g.shadowBlur = 60; g.shadowOffsetY = 24; draw(); g.restore(); }

export async function createScreens() {
  const load = async n => { const i = new Image(); i.src = `/img/${n}`; await i.decode(); return i; };
  const [ui, uiTv] = await Promise.all([load('overview.png'), load('overview-tv.png')]);
  const W = 1920, H = 1080, paper = wallpaper(W, H);

  const [a, ga] = make(W, H);
  ga.drawImage(paper, 0, 0); shadowed(ga, () => ga.drawImage(ui, 440, 105, 1100, 800)); taskbar(ga, W, H);

  const [b, gb] = make(W, H);
  gb.drawImage(paper, 0, 0);
  shadowed(gb, () => { gb.fillStyle = '#f4f5f7'; rr(gb, 130, 90, 1080, 850, 14); gb.fill(); });
  gb.fillStyle = '#e3e6eb'; rr(gb, 130, 90, 1080, 60, [14, 14, 0, 0]); gb.fill();
  gb.drawImage(landscape(940, 330, ['#6d87a8', '#d9c3a5', '#f6e3c0', '#33465c', 0.7]), 200, 190);
  gb.fillStyle = '#252a33'; gb.font = `600 46px ${F}`; gb.fillText('Weekend plans', 200, 595);
  gb.fillStyle = '#9aa2af'; [900, 860, 910, 640, 0, 880, 760].forEach((w, i) => { rr(gb, 200, 635 + i * 38, w, 13, 6); gb.fill(); });
  shadowed(gb, () => { gb.fillStyle = '#1b1f27'; rr(gb, 1290, 150, 500, 640, 14); gb.fill(); });
  gb.drawImage(landscape(420, 420, ['#3c4f78', '#c98f72', '#f3d3a4', '#222d44', 0.35]), 1330, 190);
  gb.fillStyle = '#e8ebf0'; rr(gb, 1330, 640, 260, 18, 9); gb.fill(); gb.fillStyle = '#6b7280'; rr(gb, 1330, 675, 180, 14, 7); gb.fill();
  gb.fillStyle = '#3a404b'; rr(gb, 1330, 730, 420, 8, 4); gb.fill(); gb.fillStyle = '#e8ebf0'; rr(gb, 1330, 730, 170, 8, 4); gb.fill();
  taskbar(gb, W, H);

  // TV: home screen
  const [home, gh] = make(W, H);
  gh.fillStyle = '#0f1116'; gh.fillRect(0, 0, W, H);
  gh.drawImage(landscape(W, 700, ['#3a3f66', '#d9895f', '#ffd9a0', '#241f33', 0.68]), 0, 0);
  gh.fillStyle = lin(gh, 0, 380, 0, 700, [[0, 'rgba(15,17,22,0)'], [1, 'rgba(15,17,22,1)']]); gh.fillRect(0, 380, W, 321);
  gh.fillStyle = lin(gh, 0, 0, 1100, 0, [[0, 'rgba(15,17,22,.6)'], [1, 'rgba(15,17,22,0)']]); gh.fillRect(0, 0, 1100, 700);
  gh.fillStyle = '#fff'; gh.font = `600 34px ${F}`; gh.fillText('Home', 110, 100);
  gh.fillStyle = 'rgba(255,255,255,.65)'; gh.fillText('Apps', 250, 100); gh.fillText('Library', 372, 100);
  gh.textAlign = 'right'; gh.fillText('20:15', W - 110, 100); gh.textAlign = 'left';
  gh.fillStyle = '#fff'; gh.font = `700 92px ${F}`; gh.fillText('Evening Light', 110, 360);
  gh.fillStyle = 'rgba(255,255,255,.75)'; gh.font = `32px ${F}`; gh.fillText('Continue watching', 110, 420);
  gh.fillStyle = '#fff'; rr(gh, 110, 465, 190, 66, 33); gh.fill(); gh.fillStyle = '#14161b'; gh.font = `600 30px ${F}`; gh.fillText('Play', 175, 508);
  const palettes = [['#27405c', '#7fb0b5', '#e9f2e6', '#142536', 0.3], ['#5a2f45', '#e08f6f', '#ffdca8', '#2c1626', 0.7], ['#22403a', '#a9b97b', '#f5eec0', '#12241f', 0.5], ['#38346b', '#b98cc0', '#f7dcea', '#1a1838', 0.25], ['#4b4437', '#d7b987', '#fff0cc', '#241f18', 0.6]];
  palettes.forEach((p, i) => { gh.save(); rr(gh, 110 + i * 345, 715, 320, 200, 16); gh.clip(); gh.drawImage(landscape(320, 200, p), 110 + i * 345, 715); gh.restore(); });
  gh.strokeStyle = '#fff'; gh.lineWidth = 6; rr(gh, 103, 708, 334, 214, 20); gh.stroke();
  palettes.forEach((p, i) => { gh.save(); rr(gh, 110 + i * 345, 960, 320, 200, 16); gh.clip(); gh.drawImage(landscape(320, 200, palettes[(i + 2) % 5]), 110 + i * 345, 960); gh.restore(); });

  // TV: Windows
  const [pc, gp] = make(W, H);
  gp.drawImage(paper, 0, 0); shadowed(gp, () => gp.drawImage(uiTv, 474, 48, 972, 707)); taskbar(gp, W, H);

  const [tv, gt] = make(W, H), [monA, gma] = make(W, H), [monB, gmb] = make(W, H);
  const dimmed = (g, src, k) => { g.globalAlpha = 1; g.fillStyle = '#000'; g.fillRect(0, 0, W, H); g.globalAlpha = k; if (k > 0) g.drawImage(src, 0, 0); g.globalAlpha = 1; };

  function drawTv(t) {
    const g = gt;
    if (t >= T.ok + 0.45 && t < T.tvPc) {              // no signal yet
      g.fillStyle = '#020203'; g.fillRect(0, 0, W, H);
      const k = smooth(T.ok + 0.5, T.ok + 0.7, t) * (1 - smooth(T.tvPc - 0.35, T.tvPc - 0.2, t));
      g.globalAlpha = k; g.fillStyle = 'rgba(40,44,54,1)'; rr(g, 1500, 80, 320, 100, 22); g.fill(); g.fillStyle = '#fff'; g.font = `600 44px ${F}`; g.fillText('HDMI 1', 1590, 146); g.globalAlpha = 1;
      g.globalAlpha = k; g.fillStyle = '#fff'; g.beginPath(); g.arc(1550, 130, 9, 0, 7); g.fill(); g.globalAlpha = 1;
      return;
    }
    if (t >= T.tvPc && t < T.tvHome) {
      dimmed(g, pc, smooth(T.tvPc, T.tvPc + 0.3, t) * (1 - smooth(T.tvHome - 0.16, T.tvHome - 0.02, t)));
      const k = smooth(T.toast, T.toast + 0.4, t) * (1 - smooth(T.toastEnd, T.toastEnd + 0.35, t));
      if (k > 0) {
        const y = 806 + (1 - k) * 40; g.globalAlpha = k;
        shadowed(g, () => { g.fillStyle = 'rgba(17,19,25,.97)'; rr(g, 575, y, 800, 150, 75); g.fill(); });
        g.strokeStyle = 'rgba(255,255,255,.35)'; g.lineWidth = 3; rr(g, 575, y, 800, 150, 75); g.stroke();
        g.fillStyle = '#30d158'; g.beginPath(); g.arc(660, y + 75, 16, 0, 7); g.fill();
        g.fillStyle = '#fff'; g.font = `600 58px ${F}`; g.fillText('120 Hz  ·  HDR  ·  Sound', 705, y + 95); g.globalAlpha = 1;
      }
      return;
    }
    dimmed(g, home, t < T.tvHome ? 1 : smooth(T.tvHome, T.tvHome + 0.3, t));
    const k = smooth(T.list, T.list + 0.35, t) * (t < T.ok + 0.5 ? 1 : 0);
    if (k > 0) {
      g.fillStyle = `rgba(6,7,10,${0.55 * k})`; g.fillRect(0, 0, W, H);
      const x = W - 720 * k; g.fillStyle = '#1b1e26'; g.fillRect(x, 0, 720, H);
      g.fillStyle = '#fff'; g.font = `700 62px ${F}`; g.fillText('Inputs', x + 80, 170);
      const m = smooth(T.down, T.down + 0.18, t), y = 250 + m * 170, hit = pulse(t, T.ok);
      g.fillStyle = `rgb(${52 + 22 * hit},${92 + 26 * hit},${158 + 30 * hit})`; rr(g, x + 50 + 8 * hit, y + 4 * hit, 620 - 16 * hit, 146 - 8 * hit, 28); g.fill();
      ['TV', 'HDMI 1', 'HDMI 2', 'HDMI 3'].forEach((n, i) => {
        g.fillStyle = "#fff"; g.font = `600 58px ${F}`; g.fillText(n, x + 100, 343 + i * 170);
        if (i === 1) { g.globalAlpha = 0.6; g.textAlign = 'right'; g.fillText('PC', x + 620, 343 + i * 170); g.textAlign = 'left'; g.globalAlpha = 1; }
      });
    }
  }

  // Remote print: red = paint, green = light
  const [decal, gd] = make(528, 2040);
  function drawDecal(s) {
    const g = gd, px = 12000, cx = 264, at = z => (z / 0.17 + 0.5) * 2040;
    g.globalCompositeOperation = 'source-over'; g.fillStyle = '#000'; g.fillRect(0, 0, 528, 2040); g.globalCompositeOperation = 'lighter';
    const ring = (z, r, k) => { if (k <= 0) return; g.strokeStyle = `rgba(0,255,0,${k})`; g.lineWidth = 10; g.beginPath(); g.arc(cx, at(z), r * px, 0, 7); g.stroke(); };
    const icon = (x, z, d) => { g.save(); g.translate(cx + x * px, at(z)); g.strokeStyle = '#f00'; g.fillStyle = '#f00'; g.lineWidth = 7; g.lineJoin = 'round'; g.lineCap = 'round'; g.beginPath(); d(g); g.stroke(); g.restore(); };
    for (const [x, z] of [[0, -0.0525], [0, -0.0275], [-0.0125, -0.04], [0.0125, -0.04]]) { g.fillStyle = '#900'; g.beginPath(); g.arc(cx + x * px, at(z), 7, 0, 7); g.fill(); }
    ring(-0.04, 0.0072, s.pressOk); ring(0, 0.0062, s.pressHome);
    if (s.pressDown > 0) { g.strokeStyle = `rgba(0,255,0,${s.pressDown})`; g.lineWidth = 14; g.beginPath(); g.arc(cx, at(-0.04), 0.0125 * px, 0.8, Math.PI - 0.8); g.stroke(); }
    icon(0, 0, q => { q.moveTo(-26, 2); q.lineTo(0, -24); q.lineTo(26, 2); q.moveTo(-18, -4); q.lineTo(-18, 24); q.lineTo(18, 24); q.lineTo(18, -4); });
    icon(-0.0125, 0, q => { q.moveTo(8, -20); q.lineTo(-14, 0); q.lineTo(8, 20); });
    icon(0.0125, 0, q => { for (const y of [-14, 0, 14]) { q.moveTo(-18, y); q.lineTo(18, y); } });
    icon(0, 0.02, q => { q.moveTo(-20, -16); q.lineTo(2, 0); q.lineTo(-20, 16); q.closePath(); q.moveTo(14, -16); q.lineTo(14, 16); q.moveTo(24, -16); q.lineTo(24, 16); });
    icon(-0.0125, 0.04, q => { q.moveTo(-14, 0); q.lineTo(14, 0); q.moveTo(0, -14); q.lineTo(0, 14); });
    icon(-0.0125, 0.055, q => { q.moveTo(-14, 0); q.lineTo(14, 0); });
    g.globalCompositeOperation = 'source-over';
  }

  let level = -1;
  return {
    monA, monB, tv, decal,
    draw(t, s) { if (s.monitors !== level) { level = s.monitors; dimmed(gma, a, level); dimmed(gmb, b, level); } drawTv(t); drawDecal(s); },
  };
}
