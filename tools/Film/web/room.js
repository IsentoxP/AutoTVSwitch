// The furniture. Units are meters; x right, y up, z towards the camera. The back wall is z = 0.
const PLAIN = 0, OAK = 1, OAKV = 2, FABRIC = 3, METAL = 5, REMOTE = 6, ART = 8, LED = 9;
const BLACK = [0.018, 0.019, 0.021], DARK = [0.045, 0.047, 0.052], OAKC = [0.36, 0.235, 0.14], WALNUT = [0.17, 0.10, 0.06], STEEL = [0.55, 0.56, 0.58];

export const REMOTE_AT = [1.03, 0.4246, 1.88], REMOTE_YAW = 0.10;
export const MONITORS = [{ c: [-2.325, 1.115, 0.335], yaw: 0.13 }, { c: [-1.685, 1.115, 0.335], yaw: -0.13 }];
export const TV = { c: [1.15, 0.935, 0.24], h: [0.722, 0.406] };
export const LAMP = [2.72, 1.42, 0.62, 0.125];

export function buildRoom(state) {
  const groups = []; let cur;
  const group = () => { cur = []; groups.push(cur); };
  const add = (type, mat, c, h, r, color, rough, yaw = 0) => cur.push({ type, mat, c, h, r, color, rough, yaw });
  const box = (c, h, r, color, rough = 0.5, mat = PLAIN, yaw = 0) => add(0, mat, c, h, Math.min(r, ...h.map(v => v * 0.98)), color, rough, yaw);
  const cyl = (c, r, h, color, rough = 0.5, mat = PLAIN) => add(1, mat, c, [r, h, r], 0, color, rough);
  const ball = (c, h, color, rough = 0.5, mat = PLAIN, yaw = 0) => add(2, mat, c, h, 0, color, rough, yaw);
  const rod = (a, b, r, color, rough = 0.4, mat = PLAIN) => add(3, mat, a, b, r, color, rough);
  let seed = 11; const rand = () => (seed = (seed * 16807) % 2147483647) / 2147483647;

  group(); // desk
  box([-2.0, 0.735, 0.42], [0.92, 0.016, 0.38], 0.004, OAKC, 0.42, OAK);
  for (const x of [-2.82, -1.18]) {
    box([x, 0.36, 0.42], [0.025, 0.36, 0.02], 0.004, DARK, 0.45); box([x, 0.012, 0.42], [0.03, 0.012, 0.34], 0.005, DARK, 0.45); box([x, 0.708, 0.42], [0.03, 0.011, 0.33], 0.004, DARK, 0.45);
  }
  box([-2.0, 0.62, 0.12], [0.78, 0.04, 0.05], 0.006, DARK, 0.5);

  group(); // monitors
  for (const m of MONITORS) {
    const s = Math.sin(m.yaw), k = Math.cos(m.yaw), at = (x, y, z) => [m.c[0] + k * x + s * z, y, m.c[2] - s * x + k * z];
    box(m.c, [0.3115, 0.1785, 0.009], 0.005, BLACK, 0.35, PLAIN, m.yaw);
    box(at(0, 1.10, -0.022), [0.17, 0.10, 0.018], 0.014, BLACK, 0.5, PLAIN, m.yaw);
    box(at(0, 0.90, -0.055), [0.028, 0.15, 0.010], 0.006, STEEL, 0.32, METAL, m.yaw);
    box(at(0, 0.7555, -0.02), [0.12, 0.0045, 0.095], 0.004, STEEL, 0.32, METAL, m.yaw);
  }

  group(); // keyboard, mouse and desk mat
  box([-1.98, 0.7525, 0.625], [0.42, 0.0015, 0.15], 0.0014, [0.05, 0.052, 0.058], 1, FABRIC);
  box([-2.06, 0.762, 0.625], [0.165, 0.008, 0.060], 0.005, STEEL, 0.35, METAL);
  for (let r = 0; r < 5; r++) for (let c = 0; c < 15; c++) {
    if (r === 4 && c > 3 && c < 10) { if (c === 4) box([-2.06 - 0.147 + 6.5 * 0.021, 0.7735, 0.667], [0.0615, 0.0045, 0.0092], 0.0025, [0.62, 0.63, 0.65], 0.55); continue; }
    const accent = (r === 0 && c === 0) || (r === 2 && c === 14);
    box([-2.06 - 0.147 + c * 0.021, 0.7735 + (4 - r) * 0.0007, 0.583 + r * 0.021], [0.0092, 0.0045, 0.0092], 0.0025, accent ? [0.30, 0.33, 0.38] : [0.62, 0.63, 0.65], 0.55);
  }
  ball([-1.72, 0.759, 0.63], [0.031, 0.026, 0.056], [0.62, 0.63, 0.65], 0.35, PLAIN, -0.12);

  group(); // on the desk
  cyl([-1.30, 0.797, 0.56], 0.040, 0.046, [0.50, 0.48, 0.45], 0.35); cyl([-1.30, 0.8405, 0.56], 0.036, 0.003, [0.05, 0.028, 0.016], 0.1);
  rod([-1.262, 0.82, 0.565], [-1.238, 0.815, 0.568], 0.006, [0.50, 0.48, 0.45], 0.35); rod([-1.238, 0.815, 0.568], [-1.240, 0.785, 0.568], 0.006, [0.50, 0.48, 0.45], 0.35); rod([-1.240, 0.785, 0.568], [-1.264, 0.775, 0.565], 0.006, [0.50, 0.48, 0.45], 0.35);
  cyl([-2.78, 0.802, 0.34], 0.058, 0.05, [0.42, 0.40, 0.38], 0.7);
  for (let i = 0; i < 16; i++) {
    const a = i * 2.4, r = 0.05 + 0.06 * rand(), y = 0.93 + 0.17 * rand(), p = [-2.78 + r * Math.cos(a), y, 0.34 + r * Math.sin(a) * 0.8];
    rod([-2.78, 0.85, 0.34], p, 0.0022, [0.06, 0.10, 0.05], 0.6); ball(p, [0.034, 0.007, 0.018], [0.055, 0.13, 0.06], 0.45, PLAIN, a);
  }

  group(); // PC and its HDMI cable
  box([-0.80, 0.25, 0.42], [0.105, 0.225, 0.215], 0.008, BLACK, 0.4);
  box([-0.80, 0.25, 0.638], [0.095, 0.215, 0.003], 0.002, DARK, 0.3, METAL);
  box([-0.873, 0.42, 0.6415], [0.004, 0.004, 0.0012], 0.0011, [1, 1, 1], 5, LED);
  for (const x of [-0.88, -0.72]) for (const z of [0.25, 0.59]) cyl([x, 0.0125, z], 0.018, 0.0125, BLACK, 0.6);
  const pts = [[-0.80, 0.10, 0.20], [-0.74, 0.012, 0.13], [-0.45, 0.008, 0.07], [-0.10, 0.008, 0.09], [0.18, 0.012, 0.07], [0.30, 0.16, 0.05]];
  for (let i = 0; i + 1 < pts.length; i++) rod(pts[i], pts[i + 1], 0.0042, BLACK, 0.5);

  group(); // shelf with books
  box([-2.0, 1.66, 0.12], [0.66, 0.013, 0.115], 0.003, OAKC, 0.42, OAK);
  const spines = [[0.32, 0.31, 0.29], [0.10, 0.14, 0.17], [0.34, 0.18, 0.11], [0.08, 0.08, 0.09], [0.42, 0.40, 0.36], [0.14, 0.19, 0.16], [0.24, 0.24, 0.26]];
  for (let i = 0, x = -2.61; i < 14; i++) { const w = 0.010 + 0.013 * rand(), h = 0.09 + 0.035 * rand(); x += w; box([x, 1.674 + h, 0.115], [w * 0.97, h, 0.07 + 0.012 * rand()], 0.002, spines[Math.floor(rand() * 7)], 0.7); x += w; }
  box([-1.78, 1.688, 0.12], [0.11, 0.014, 0.08], 0.002, spines[4], 0.7); box([-1.785, 1.715, 0.12], [0.10, 0.012, 0.074], 0.002, spines[1], 0.7); ball([-1.78, 1.765, 0.12], [0.038, 0.038, 0.038], STEEL, 0.22, METAL);
  cyl([-1.46, 1.73, 0.12], 0.045, 0.056, [0.14, 0.15, 0.16], 0.6);
  for (let i = 0; i < 12; i++) { const a = i * 2.4, r = 0.03 + 0.05 * rand(), p = [-1.46 + r * Math.cos(a), 1.82 + 0.09 * rand(), 0.13 + r * Math.sin(a) * 0.6]; rod([-1.46, 1.78, 0.12], p, 0.002, [0.06, 0.10, 0.05], 0.6); ball(p, [0.030, 0.007, 0.016], [0.06, 0.14, 0.07], 0.45, PLAIN, a); }

  group(); // print between desk and TV
  box([-0.52, 1.52, 0.014], [0.235, 0.315, 0.012], 0.002, WALNUT, 0.45, OAKV); box([-0.52, 1.52, 0.0275], [0.220, 0.300, 0.002], 0, [0.6, 0.6, 0.6], 0.6, ART);

  group(); // slatted wall behind the TV
  box([1.15, 1.35, 0.006], [1.13, 1.35, 0.006], 0, BLACK, 0.9);
  for (let i = 0; i < 38; i++) { const k = 0.95 + 0.35 * rand(); box([0.04 + i * 0.06, 1.35, 0.022], [0.0195, 1.349, 0.011], 0.002, WALNUT.map(v => v * k), 0.5, OAKV); }

  group(); // console
  box([1.15, 0.29, 0.27], [1.0, 0.135, 0.20], 0.005, OAKC, 0.42, OAK);
  for (const x of [0.655, 1.15, 1.645]) box([x, 0.29, 0.4705], [0.2435, 0.125, 0.004], 0.002, OAKC.map(v => v * 0.9), 0.42, OAK);
  for (const x of [0.28, 2.02]) for (const z of [0.12, 0.42]) cyl([x, 0.0775, z], 0.013, 0.0775, DARK, 0.4);

  group(); // TV and sound bar
  box([1.15, 0.935, 0.222], [0.7265, 0.4105, 0.0165], 0.005, BLACK, 0.3);
  box([1.15, 0.80, 0.196], [0.45, 0.2, 0.018], 0.012, BLACK, 0.5);
  for (const s of [-1, 1]) { rod([1.15 + s * 0.52, 0.53, 0.22], [1.15 + s * 0.56, 0.431, 0.36], 0.006, DARK, 0.3, METAL); rod([1.15 + s * 0.52, 0.53, 0.22], [1.15 + s * 0.56, 0.431, 0.12], 0.006, DARK, 0.3, METAL); }
  box([1.15, 0.458, 0.40], [0.42, 0.030, 0.042], 0.012, [0.04, 0.041, 0.045], 0.9, FABRIC);

  group(); // decoration on the console
  ball([2.00, 0.50, 0.30], [0.062, 0.078, 0.062], [0.40, 0.38, 0.35], 0.65); cyl([2.00, 0.585, 0.30], 0.022, 0.03, [0.40, 0.38, 0.35], 0.65);
  for (let i = 0; i < 9; i++) {
    let p = [2.00, 0.6, 0.30]; const dx = (rand() - 0.42) * 0.09, dz = (rand() - 0.5) * 0.07;
    for (let k = 0; k < 4; k++) { const q = [p[0] + dx * (0.5 + k * 0.35), p[1] + 0.085 - k * 0.009, p[2] + dz * (0.5 + k * 0.3)]; rod(p, q, 0.0017, [0.33, 0.25, 0.17], 0.8); if (k > 1) ball(q, [0.007, 0.018, 0.007], [0.52, 0.42, 0.30], 0.9); p = q; }
  }
  box([0.29, 0.442, 0.28], [0.095, 0.016, 0.07], 0.002, spines[1], 0.7); box([0.29, 0.470, 0.28], [0.085, 0.012, 0.064], 0.002, spines[4], 0.7);

  group(); // floor lamp
  cyl([2.72, 0.010, 0.62], 0.13, 0.010, BLACK, 0.4); rod([2.72, 0.02, 0.62], [2.72, 1.29, 0.62], 0.008, BLACK, 0.4); cyl([2.72, 1.30, 0.62], 0.035, 0.012, [0.5, 0.36, 0.18], 0.25, METAL);

  group(); // rug
  box([1.15, 0.007, 2.05], [1.35, 0.007, 0.95], 0.006, [0.30, 0.295, 0.28], 1, FABRIC);

  group(); // coffee table
  box([1.15, 0.395, 1.86], [0.52, 0.0155, 0.28], 0.006, WALNUT.map(v => v * 1.5), 0.33, OAK);
  for (const [x, z] of [[-1, -1], [1, -1], [-1, 1], [1, 1]]) rod([1.15 + x * 0.44, 0.385, 1.86 + z * 0.21], [1.15 + x * 0.48, 0.022, 1.86 + z * 0.25], 0.011, DARK, 0.4);
  box([1.45, 0.4225, 1.78], [0.115, 0.012, 0.085], 0.002, spines[6], 0.6, PLAIN, 0.25); box([1.45, 0.4435, 1.78], [0.105, 0.009, 0.078], 0.002, spines[2], 0.6, PLAIN, 0.12);
  cyl([0.76, 0.4515, 1.77], 0.038, 0.041, [0.12, 0.13, 0.14], 0.4); cyl([0.76, 0.4905, 1.77], 0.034, 0.003, [0.05, 0.028, 0.016], 0.1);

  group(); // remote
  {
    const [x, y, z] = REMOTE_AT, k = Math.cos(REMOTE_YAW), s = Math.sin(REMOTE_YAW), at = (u, v, w) => [x + k * u + s * w, y + v, z - s * u + k * w];
    const RC = [0.030, 0.031, 0.034], BC = [0.055, 0.057, 0.062], top = 0.0085;
    box([x, y - 0.0052, z], [0.0215, 0.0088, 0.082], 0.0085, RC, 0.38, REMOTE, REMOTE_YAW);
    const button = (u, w, r, press = 0) => cyl(at(u, top - 0.0047 + 0.0006 - press * 0.0009, w), r, 0.0013, BC, 0.33, REMOTE);
    cyl(at(0, top - 0.0048, -0.04), 0.0168, 0.0011, BC, 0.3, REMOTE); button(0, -0.04, 0.0085, state.pressOk);
    button(0, 0, 0.0052, state.pressHome); button(-0.0125, 0, 0.0052); button(0.0125, 0, 0.0052); button(0, 0.02, 0.0052); button(-0.0125, 0.02, 0.0052); button(0.0125, 0.02, 0.0052);
    button(-0.0125, 0.04, 0.0052); button(-0.0125, 0.055, 0.0052); button(0.0125, 0.04, 0.0052); button(0.0125, 0.055, 0.0052); button(0, -0.068, 0.0046);
  }

  group(); // sofa, seen from behind
  const SOFA = [0.17, 0.175, 0.185];
  box([1.15, 0.24, 3.30], [1.02, 0.11, 0.44], 0.04, SOFA, 1, FABRIC);
  for (const x of [0.68, 1.62]) { box([x, 0.40, 3.24], [0.46, 0.085, 0.40], 0.06, SOFA, 1, FABRIC); box([x, 0.60, 3.60], [0.45, 0.20, 0.10], 0.075, SOFA, 1, FABRIC); }
  box([1.15, 0.42, 3.74], [1.04, 0.33, 0.075], 0.05, SOFA, 1, FABRIC);
  for (const x of [0.06, 2.24]) box([x, 0.34, 3.32], [0.085, 0.25, 0.46], 0.06, SOFA, 1, FABRIC);
  box([0.40, 0.62, 3.40], [0.20, 0.17, 0.065], 0.06, [0.36, 0.25, 0.17], 1, FABRIC, 0.2);

  return pack(groups);
}

function pack(groups) {
  const prims = [], min = [], max = [];
  for (const g of groups) {
    const lo = [1e9, 1e9, 1e9], hi = [-1e9, -1e9, -1e9], first = prims.length / 16;
    for (const p of g) {
      const e = p.type === 3 ? null : p.yaw ? [Math.abs(Math.cos(p.yaw)) * p.h[0] + Math.abs(Math.sin(p.yaw)) * p.h[2], p.h[1], Math.abs(Math.sin(p.yaw)) * p.h[0] + Math.abs(Math.cos(p.yaw)) * p.h[2]] : p.h;
      for (let i = 0; i < 3; i++) {
        lo[i] = Math.min(lo[i], e ? p.c[i] - e[i] : Math.min(p.c[i], p.h[i]) - p.r); hi[i] = Math.max(hi[i], e ? p.c[i] + e[i] : Math.max(p.c[i], p.h[i]) + p.r);
      }
      prims.push(p.type, p.mat, Math.cos(p.yaw), Math.sin(p.yaw), ...p.c, p.r, ...p.h, 0, ...p.color, p.rough);
    }
    min.push(...lo.map(v => v - 1e-4), first); max.push(...hi.map(v => v + 1e-4), g.length);
  }
  return { prims: new Float32Array(prims), count: prims.length / 16, min: new Float32Array(min), max: new Float32Array(max), groups: groups.length };
}
