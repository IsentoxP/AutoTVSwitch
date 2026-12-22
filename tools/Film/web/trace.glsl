#version 300 es
// Path tracer: next event estimation for the diffuse lobe, BSDF sampling for the glossy lobe.
precision highp float;
precision highp int;
precision highp sampler2D;

#define MAX_GROUPS 24
#define RECTS 5

uniform sampler2D uPrims;
uniform sampler2D uTexA, uTexB, uTexTv, uDecal;
uniform vec4 uGMin[MAX_GROUPS];   // xyz, first primitive
uniform vec4 uGMax[MAX_GROUPS];   // xyz, primitive count
uniform int uGroups;
uniform vec3 uRectC[RECTS], uRectU[RECTS], uRectV[RECTS], uRectE[RECTS], uRectAvg[RECTS];
uniform vec4 uLamp;               // center, radius
uniform vec3 uLampE;
uniform float uGlow;                 // screens as seen in reflections, relative to their light
uniform vec3 uCamP0, uCamP1, uCamX0, uCamX1, uCamY0, uCamY1, uCamZ0, uCamZ1;
uniform vec3 uLens;               // tan(vfov/2), aperture radius, focus distance
uniform vec2 uSize;
uniform vec4 uRemote;             // position, yaw
uniform int uFrame, uSample, uCount;

layout(location = 0) out vec4 oColor;
layout(location = 1) out vec4 oNormal;
layout(location = 2) out vec4 oAlbedo;

const float PI = 3.14159265;
const float FAR = 1e9;

// ---------- random numbers: rotated Kronecker sequence for the first dimensions, PCG afterwards
uint gState; int gDim; int gIndex; uint gPixel;
uint pcg(uint v) { uint s = v * 747796405u + 2891336453u; uint w = ((s >> ((s >> 28u) + 4u)) ^ s) * 277803737u; return (w >> 22u) ^ w; }
float u2f(uint u) { return float(u >> 8u) / 16777216.0; }
const uint ALPHA[12] = uint[12](3242174889u, 2447445414u, 1779033704u, 3144134277u, 1013904243u, 2773480762u, 1359893119u, 2600822924u, 528734635u, 1541459225u, 3418070365u, 2654435769u);
float rnd() {
  int d = gDim++;
  if (d < 12) return u2f(pcg(gPixel + uint(d) * 7919u) + uint(gIndex) * ALPHA[d]);
  gState = pcg(gState);
  return u2f(gState);
}

// ---------- noise
float hash3(ivec3 p) { return u2f(pcg(uint(p.x) + pcg(uint(p.y) + pcg(uint(p.z))))); }
float noise(vec3 p) {
  ivec3 i = ivec3(floor(p)); vec3 f = fract(p); f = f * f * (3.0 - 2.0 * f);
  return mix(mix(mix(hash3(i), hash3(i + ivec3(1,0,0)), f.x), mix(hash3(i + ivec3(0,1,0)), hash3(i + ivec3(1,1,0)), f.x), f.y),
             mix(mix(hash3(i + ivec3(0,0,1)), hash3(i + ivec3(1,0,1)), f.x), mix(hash3(i + ivec3(0,1,1)), hash3(i + ivec3(1,1,1)), f.x), f.y), f.z);
}
float fbm(vec3 p) { float a = 0.5, s = 0.0; for (int i = 0; i < 4; i++) { s += a * noise(p); p = p * 2.03 + 17.0; a *= 0.5; } return s; }

// ---------- intersections
float roundBox(vec3 ro, vec3 rd, vec3 size, float rad) {
  vec3 m = 1.0 / rd, n = m * ro, k = abs(m) * (size + rad);
  vec3 t1 = -n - k, t2 = -n + k;
  float tN = max(max(t1.x, t1.y), t1.z), tF = min(min(t2.x, t2.y), t2.z);
  if (tN > tF || tN < 0.0) return -1.0;
  if (rad <= 0.0) return tN;
  vec3 pos = ro + tN * rd, s = sign(pos);
  ro *= s; rd *= s; pos = pos * s - size;
  pos = max(pos.xyz, pos.yzx);
  if (min(min(pos.x, pos.y), pos.z) < 0.0) return tN;
  vec3 oc = ro - size, dd = rd * rd, oo = oc * oc, od = oc * rd;
  float r2 = rad * rad, t = 1e20, a, b, c, h;
  b = od.x + od.y + od.z; c = oo.x + oo.y + oo.z - r2; h = b * b - c; if (h > 0.0) t = -b - sqrt(h);
  a = dd.y + dd.z; b = od.y + od.z; c = oo.y + oo.z - r2; h = b * b - a * c;
  if (h > 0.0) { h = (-b - sqrt(h)) / a; if (h > 0.0 && h < t && abs(ro.x + rd.x * h) < size.x) t = h; }
  a = dd.z + dd.x; b = od.z + od.x; c = oo.z + oo.x - r2; h = b * b - a * c;
  if (h > 0.0) { h = (-b - sqrt(h)) / a; if (h > 0.0 && h < t && abs(ro.y + rd.y * h) < size.y) t = h; }
  a = dd.x + dd.y; b = od.x + od.y; c = oo.x + oo.y - r2; h = b * b - a * c;
  if (h > 0.0) { h = (-b - sqrt(h)) / a; if (h > 0.0 && h < t && abs(ro.z + rd.z * h) < size.z) t = h; }
  return t > 1e19 ? -1.0 : t;
}
float cylinder(vec3 ro, vec3 rd, float r, float h) {
  float a = dot(rd.xz, rd.xz), b = dot(ro.xz, rd.xz), c = dot(ro.xz, ro.xz) - r * r, d = b * b - a * c;
  if (d < 0.0) return -1.0;
  float t = (-b - sqrt(d)) / a;
  if (t > 0.0 && abs(ro.y + t * rd.y) < h) return t;
  t = (-sign(rd.y) * h - ro.y) / rd.y;
  vec2 q = ro.xz + t * rd.xz;
  return t > 0.0 && dot(q, q) < r * r ? t : -1.0;
}
float ellipsoid(vec3 ro, vec3 rd, vec3 r) {
  vec3 o = ro / r, d = rd / r; float a = dot(d, d), b = dot(o, d), c = dot(o, o) - 1.0, h = b * b - a * c;
  return h < 0.0 ? -1.0 : (-b - sqrt(h)) / a;
}
float capsule(vec3 ro, vec3 rd, vec3 pa, vec3 pb, float r) {
  vec3 ba = pb - pa, oa = ro - pa;
  float baba = dot(ba, ba), bard = dot(ba, rd), baoa = dot(ba, oa), rdoa = dot(rd, oa), oaoa = dot(oa, oa);
  float a = baba - bard * bard, b = baba * rdoa - baoa * bard, c = baba * oaoa - baoa * baoa - r * r * baba, h = b * b - a * c;
  if (h >= 0.0) {
    float t = (-b - sqrt(h)) / a, y = baoa + t * bard;
    if (y > 0.0 && y < baba) return t;
    vec3 oc = y <= 0.0 ? oa : ro - pb;
    b = dot(rd, oc); c = dot(oc, oc) - r * r; h = b * b - c;
    if (h > 0.0) return -b - sqrt(h);
  }
  return -1.0;
}
vec4 prim(int i, int k) { return texelFetch(uPrims, ivec2(k, i), 0); }
vec3 toLocal(vec3 v, vec2 cs) { return vec3(cs.x * v.x - cs.y * v.z, v.y, cs.y * v.x + cs.x * v.z); }
vec3 toWorld(vec3 v, vec2 cs) { return vec3(cs.x * v.x + cs.y * v.z, v.y, -cs.y * v.x + cs.x * v.z); }

float primHit(int i, vec3 ro, vec3 rd) {
  vec4 a = prim(i, 0), b = prim(i, 1), c = prim(i, 2);
  if (a.x > 2.5) return capsule(ro, rd, b.xyz, c.xyz, b.w);
  vec3 o = toLocal(ro - b.xyz, a.zw), d = toLocal(rd, a.zw);
  if (a.x < 0.5) return roundBox(o, d, c.xyz - b.w, b.w);
  if (a.x < 1.5) return cylinder(o, d, c.x, c.y);
  return ellipsoid(o, d, c.xyz);
}

// Room as an inward facing box
const vec3 ROOM_A = vec3(-3.9, 0.0, 0.0), ROOM_B = vec3(3.4, 2.7, 6.6);

// id: primitive index, -1 none, -2 room, -3 lamp, -10-r rectangle light
bool traverse(vec3 ro, vec3 rd, inout float tMax, out int id, bool quick) {
  id = -1;
  vec3 inv = 1.0 / rd;
  for (int g = 0; g < uGroups; g++) {
    vec3 t0 = (uGMin[g].xyz - ro) * inv, t1 = (uGMax[g].xyz - ro) * inv, lo = min(t0, t1), hi = max(t0, t1);
    float n = max(max(lo.x, lo.y), lo.z), f = min(min(hi.x, hi.y), hi.z);
    if (n > f || f < 0.0 || n > tMax) continue;
    int first = int(uGMin[g].w), last = first + int(uGMax[g].w);
    for (int i = first; i < last; i++) {
      float t = primHit(i, ro, rd);
      if (t > 1e-5 && t < tMax) { tMax = t; id = i; if (quick) return true; }
    }
  }
  return id >= 0;
}
void closest(vec3 ro, vec3 rd, out float t, out int id, out vec2 uv) {
  t = FAR; uv = vec2(0.0);
  traverse(ro, rd, t, id, false);
  vec3 r = max((ROOM_A - ro) / rd, (ROOM_B - ro) / rd);
  float tr = min(min(r.x, r.y), r.z);
  if (tr < t) { t = tr; id = -2; }
  float tl = ellipsoid(ro - uLamp.xyz, rd, vec3(uLamp.w));
  if (tl > 1e-5 && tl < t) { t = tl; id = -3; }
  for (int i = 0; i < RECTS; i++) {
    vec3 n = cross(uRectU[i], uRectV[i]);
    float d = dot(rd, n); if (d >= 0.0) continue;
    float q = dot(uRectC[i] - ro, n) / d; if (q < 1e-5 || q > t) continue;
    vec3 p = ro + q * rd - uRectC[i];
    vec2 w = vec2(dot(p, uRectU[i]) / dot(uRectU[i], uRectU[i]), dot(p, uRectV[i]) / dot(uRectV[i], uRectV[i]));
    if (abs(w.x) < 1.0 && abs(w.y) < 1.0) { t = q; id = -10 - i; uv = w * 0.5 + 0.5; }
  }
}
vec3 screenTex(int r, vec2 uv, float lod) {
  uv.y = 1.0 - uv.y;
  if (r == 0) return textureLod(uTexA, uv, lod).rgb;
  if (r == 1) return textureLod(uTexB, uv, lod).rgb;
  if (r == 2) return textureLod(uTexTv, uv, lod).rgb;
  return vec3(1.0);
}

// ---------- surfaces
struct Surface { vec3 n, albedo, emit; float rough, metal, spec; };

vec3 bump(vec3 p, vec3 n, float scale, float amount) {
  vec3 q = p * scale; float e = 0.35, h = noise(q);
  vec3 g = vec3(noise(q + vec3(e,0.0,0.0)) - h, noise(q + vec3(0.0,e,0.0)) - h, noise(q + vec3(0.0,0.0,e)) - h) / e;
  return normalize(n - amount * (g - n * dot(g, n)));
}
vec3 wood(vec3 p, vec3 base, float seed) {   // grain along x
  float warp = fbm(vec3(p.x * 1.3, p.y * 7.0, p.z * 7.0) + seed) * 2.2;
  float ring = 0.5 + 0.5 * sin((p.z * 34.0 + p.y * 34.0 + warp * 7.0));
  float fibre = noise(vec3(p.x * 9.0, p.y * 420.0, p.z * 420.0) + seed);
  return base * (0.72 + 0.26 * ring + 0.22 * (fibre - 0.5));
}
Surface surface(int id, vec3 p, vec3 rd) {
  Surface s; s.emit = vec3(0.0); s.metal = 0.0; s.spec = 1.0;
  if (id == -2) {
    vec3 a = abs(p - ROOM_A), b = abs(p - ROOM_B);
    if (a.y < 1e-3) {          // floor boards along x
      s.n = vec3(0.0,1.0,0.0);
      float row = floor(p.z / 0.16), shift = hash3(ivec3(int(row), 3, 9)) * 2.0, col = floor((p.x + shift) / 1.7);
      float id2 = hash3(ivec3(int(row), int(col), 5));
      s.albedo = wood(vec3(p.x, id2 * 3.0, p.z), vec3(0.20, 0.135, 0.09) * (0.75 + 0.45 * id2), id2 * 40.0);
      vec2 e = vec2(fract((p.x + shift) / 1.7) * 1.7, fract(p.z / 0.16) * 0.16);
      float gap = min(min(e.x, 1.7 - e.x), min(e.y, 0.16 - e.y));
      s.albedo *= smoothstep(0.0, 0.0022, gap) * 0.85 + 0.15;
      s.rough = 0.27 + 0.16 * fbm(p * vec3(3.0, 1.0, 9.0)) + 0.3 * (1.0 - smoothstep(0.0, 0.003, gap));
      s.n = bump(p, s.n, 30.0, 0.012);
    } else {
      s.n = a.z < 1e-3 ? vec3(0.0,0.0,1.0) : a.x < 1e-3 ? vec3(1.0,0.0,0.0) : b.x < 1e-3 ? vec3(-1.0,0.0,0.0) : b.y < 1e-3 ? vec3(0.0,-1.0,0.0) : vec3(0.0,0.0,-1.0);
      s.albedo = (b.y < 1e-3 ? vec3(0.55) : vec3(0.30, 0.31, 0.33)) * (0.93 + 0.14 * fbm(p * 1.7));
      s.n = bump(p, s.n, 95.0, 0.05); s.rough = 0.75; s.spec = 0.5;
    }
    return s;
  }
  vec4 a = prim(id, 0), b = prim(id, 1), c = prim(id, 2), e = prim(id, 3);
  vec3 q = toLocal(p - b.xyz, a.zw);
  if (a.x < 0.5) { vec3 k = c.xyz - b.w, w = max(abs(q) - k, 0.0); if (dot(w, w) < 1e-14) { vec3 z = abs(q) / c.xyz; w = step(max(max(z.x, z.y), z.z) - 1e-5, z); } if (b.w <= 0.0) { vec3 z = abs(q) / c.xyz; w = step(max(max(z.x, z.y), z.z) - 1e-4, z); } s.n = normalize(sign(q) * w); }
  else if (a.x < 1.5) s.n = abs(q.y) > c.y - 1e-4 ? vec3(0.0, sign(q.y), 0.0) : normalize(vec3(q.x, 0.0, q.z));
  else if (a.x < 2.5) s.n = normalize(q / (c.xyz * c.xyz));
  if (a.x > 2.5) { vec3 ba = c.xyz - b.xyz; float h = clamp(dot(p - b.xyz, ba) / dot(ba, ba), 0.0, 1.0); s.n = normalize(p - b.xyz - h * ba); }
  else s.n = toWorld(s.n, a.zw);
  s.albedo = e.rgb; s.rough = e.a;
  int m = int(a.y + 0.5);
  float seed = float(id) * 1.37;
  if (m == 1) { s.albedo = wood(q, e.rgb, seed); s.rough += 0.12 * (noise(q * vec3(20.0, 300.0, 300.0)) - 0.5); s.spec = 0.8; }
  else if (m == 2) { s.albedo = wood(q.yxz, e.rgb, seed); s.spec = 0.8; }                    // vertical grain
  else if (m == 3) {                                                                         // woven fabric
    vec3 w = p * 640.0; float weave = sin(w.x) * sin(w.y + w.z);
    s.albedo *= 0.82 + 0.13 * weave + 0.3 * (fbm(p * 26.0) - 0.45);
    s.n = bump(p, s.n, 230.0, 0.32); s.n = bump(p, s.n, 7.0, 0.10); s.spec = 0.0; s.rough = 1.0;
  }
  else if (m == 5) s.metal = 1.0;
  else if (m == 6) {                                                                         // remote with printed icons
    vec2 cs = vec2(cos(uRemote.w), sin(uRemote.w)); vec3 r = toLocal(p - uRemote.xyz, cs);
    if (s.n.y > 0.6) { vec4 d = textureLod(uDecal, vec2(r.x / 0.044 + 0.5, r.z / 0.17 + 0.5), 0.0); s.albedo = mix(s.albedo, vec3(0.75), d.r); s.emit = vec3(0.86, 0.93, 1.0) * d.g * 3.0; }
    s.n = bump(p, s.n, 1500.0, 0.05);
  }
  else if (m == 8) {                                                                         // framed print
    vec2 u = q.xy / c.xy; float hill = 0.35 * sin(u.x * 2.3 + 0.6) - 0.25, hill2 = 0.22 * sin(u.x * 3.1 + 2.4) - 0.52;
    s.albedo = mix(vec3(0.62, 0.60, 0.56), vec3(0.50, 0.42, 0.35), 0.5 - 0.5 * u.y);
    if (length(q.xy - vec2(0.055, 0.05)) < 0.052) s.albedo = vec3(0.60, 0.31, 0.18);
    if (u.y < hill) s.albedo = vec3(0.15, 0.20, 0.23); if (u.y < hill2) s.albedo = vec3(0.055, 0.075, 0.09);
    if (max(abs(u.x), abs(u.y)) > 0.8) s.albedo = vec3(0.7);
  }
  else if (m == 9) s.emit = e.rgb * e.a, s.albedo = vec3(0.3), s.rough = 0.4;                // small indicator light
  return s;
}

void basis(vec3 n, out vec3 t, out vec3 b) { float s = n.z >= 0.0 ? 1.0 : -1.0, a = -1.0 / (s + n.z), c = n.x * n.y * a; t = vec3(1.0 + s * n.x * n.x * a, s * c, -s * n.x); b = vec3(c, s + n.y * n.y * a, -n.y); }
vec3 cosineDir(vec3 n) { float u = rnd(), v = rnd() * 2.0 * PI; vec3 t, b; basis(n, t, b); float r = sqrt(u); return normalize(t * r * cos(v) + b * r * sin(v) + n * sqrt(max(0.0, 1.0 - u))); }
float lum(vec3 c) { return dot(c, vec3(0.2126, 0.7152, 0.0722)); }

vec3 direct(vec3 p, vec3 n) {
  float w[RECTS + 1]; float sum = 0.0;
  for (int i = 0; i < RECTS; i++) {
    vec3 d = uRectC[i] - p, ln = normalize(cross(uRectU[i], uRectV[i])); float size = length(uRectU[i]) + length(uRectV[i]);
    float d2 = max(dot(d, d), 0.02), l = sqrt(d2);
    float side = dot(p - uRectC[i], ln);
    w[i] = side <= 0.0 ? 0.0 : lum(uRectAvg[i]) * 4.0 * length(cross(uRectU[i], uRectV[i])) / d2 * clamp(side / l + 0.1, 0.0, 1.0) * clamp((dot(n, d) + size) / l, 0.0, 1.0);
    sum += w[i];
  }
  { vec3 d = uLamp.xyz - p; float d2 = dot(d, d); w[RECTS] = lum(uLampE) * PI * uLamp.w * uLamp.w / d2 * clamp((dot(n, d) + uLamp.w) / sqrt(d2), 0.0, 1.0); sum += w[RECTS]; }
  float pick = rnd() * sum, r1 = rnd(), r2 = rnd();
  if (sum <= 0.0) return vec3(0.0);
  int k = 0; for (; k < RECTS; k++) { if (pick < w[k]) break; pick -= w[k]; }
  float pk = w[k] / sum; if (pk <= 0.0) return vec3(0.0);
  vec3 d, e; float g;
  if (k < RECTS) {
    vec3 q = uRectC[k] + uRectU[k] * (r1 * 2.0 - 1.0) + uRectV[k] * (r2 * 2.0 - 1.0), c = cross(uRectU[k], uRectV[k]);
    d = q - p; float d2 = dot(d, d); d /= sqrt(d2);
    float cl = -dot(d, normalize(c)); if (cl <= 0.0) return vec3(0.0);
    g = cl * 4.0 * length(c) / d2; e = uRectE[k] * screenTex(k, vec2(r1, r2), 5.0);
    float t = sqrt(d2) - 2e-3; int id; float ndl = dot(n, d);
    if (ndl <= 0.0 || traverse(p, d, t, id, true)) return vec3(0.0);
    return e * g * ndl / (PI * pk);
  }
  vec3 z = uLamp.xyz - p; float d2 = dot(z, z), l = sqrt(d2); z /= l;
  float cm = sqrt(max(0.0, 1.0 - uLamp.w * uLamp.w / d2)), ct = mix(1.0, cm, r1), st = sqrt(max(0.0, 1.0 - ct * ct)), ph = 2.0 * PI * r2;
  vec3 tx, by; basis(z, tx, by); d = normalize(tx * st * cos(ph) + by * st * sin(ph) + z * ct);
  float ndl = dot(n, d), t = l - uLamp.w - 1e-3; int id;
  if (ndl <= 0.0 || traverse(p, d, t, id, true)) return vec3(0.0);
  return uLampE * 2.0 * PI * (1.0 - cm) * ndl / (PI * pk);
}

vec3 radiance(vec3 ro, vec3 rd, out vec4 gn, out vec4 ga) {
  vec3 L = vec3(0.0), T = vec3(1.0); bool glossy = true; float spread = 0.0, cap = 2.5;
  gn = vec4(0.0); ga = vec4(0.0);
  for (int bounce = 0; bounce < 6; bounce++) {
    float t; int id; vec2 uv; closest(ro, rd, t, id, uv);
    vec3 p = ro + t * rd; Surface s;
    if (id == -3) { vec3 n = normalize(p - uLamp.xyz); if (glossy) L += T * min(uLampE * (bounce == 0 ? 0.16 : 0.5), vec3(30.0)) ; if (bounce == 0) { gn = vec4(n, t); ga = vec4(1.0); } break; }
    if (id <= -10) {
      int r = -10 - id;
      vec3 e = bounce == 0 ? screenTex(r, uv, 0.0) * (r < 3 ? vec3(1.55) : uRectE[r]) : screenTex(r, uv, spread) * uRectE[r] * (r < 3 ? uGlow : 1.0);
      if (glossy) L += bounce == 0 ? e : min(T * e, vec3(cap));
      s.n = normalize(cross(uRectU[r], uRectV[r])); s.albedo = vec3(0.012); s.rough = r == 2 ? 0.09 : 0.2; s.metal = 0.0; s.spec = r < 3 ? 1.0 : 0.0; s.emit = vec3(0.0);
      if (bounce == 0) cap = 0.05;
      if (bounce == 0) ga = vec4(e / 1.55 + 0.02, 2.0);
    } else {
      s = surface(id, p, rd);
      if (bounce == 0) ga = vec4(s.albedo + s.emit, 1.0);
      if (glossy || bounce < 2) L += bounce == 0 ? s.emit : min(T * s.emit * 0.5, vec3(cap));
    }
    if (any(isnan(s.n))) s.n = -rd;
    if (dot(s.n, rd) > 0.0) s.n = normalize(s.n - 1.02 * dot(s.n, rd) * rd);
    if (bounce == 0) gn = vec4(s.n, t);
    p += s.n * 2e-4;
    float nv = clamp(dot(s.n, -rd), 1e-3, 1.0), rough = clamp(s.rough, 0.04, 1.0);
    vec3 f0 = mix(vec3(0.04), s.albedo, s.metal) * mix(s.spec, 1.0, s.metal);
    vec3 F = f0 + (max(vec3(1.0 - rough), f0) - f0) * pow(1.0 - nv, 5.0) * mix(s.spec, 1.0, s.metal);
    vec3 kd = s.albedo * (1.0 - s.metal) * (1.0 - F);
    if (lum(kd) > 0.015) { vec3 dl = T * kd * direct(p, s.n); L += bounce == 0 ? dl : min(dl, vec3(4.0)); }
    float ps = s.metal > 0.5 ? 1.0 : lum(F) <= 0.0 ? 0.0 : clamp(lum(F) / (lum(F) + lum(kd)), 0.12, 0.95);
    if (rnd() < ps) {
      float al = rough * rough, u = rnd(), v = 2.0 * PI * rnd(), ct = sqrt((1.0 - u) / (1.0 + (al * al - 1.0) * u)), st = sqrt(max(0.0, 1.0 - ct * ct));
      vec3 tx, by; basis(s.n, tx, by); vec3 h = tx * st * cos(v) + by * st * sin(v) + s.n * ct, d = reflect(rd, h);
      float nl = dot(s.n, d), vh = dot(-rd, h); if (nl <= 0.0 || vh <= 0.0) break;
      float k = al * 0.5, G = nl / (nl * (1.0 - k) + k) * nv / (nv * (1.0 - k) + k);
      T *= min(F * G * vh / (nv * max(ct, 1e-3)), vec3(1.5)) / ps; rd = d; glossy = true; cap = min(cap, mix(2.5, 0.12, smoothstep(0.12, 0.38, rough))); spread = max(spread, 1.0 + rough * 9.0);
    } else { T *= kd / (1.0 - ps); rd = cosineDir(s.n); glossy = false; spread = 6.0; }
    ro = p;
    float q = max(max(T.x, T.y), T.z);
    if (bounce > 1) { if (rnd() > q) break; T /= max(q, 1e-3); }
    if (q < 1e-4) break;
  }
  return L;
}

void main() {
  uvec2 px = uvec2(gl_FragCoord.xy);
  gPixel = pcg(px.x + pcg(px.y + pcg(uint(uFrame))));
  vec4 sum = vec4(0.0), sn = vec4(0.0), sa = vec4(0.0);
  for (int i = 0; i < uCount; i++) {
    gIndex = uSample + i; gDim = 0; gState = pcg(gPixel ^ pcg(uint(gIndex) + 9176u));
    vec2 j = vec2(rnd(), rnd());
    j = vec2(j.x < 0.5 ? sqrt(2.0 * j.x) - 1.0 : 1.0 - sqrt(2.0 - 2.0 * j.x), j.y < 0.5 ? sqrt(2.0 * j.y) - 1.0 : 1.0 - sqrt(2.0 - 2.0 * j.y));
    vec2 u = ((gl_FragCoord.xy + j * 0.85) * 2.0 - uSize) / uSize.y * uLens.x;
    float lr = sqrt(rnd()) * uLens.y, la = rnd() * 2.0 * PI, tm = rnd();
    vec3 X = normalize(mix(uCamX0, uCamX1, tm)), Y = normalize(mix(uCamY0, uCamY1, tm)), Z = normalize(mix(uCamZ0, uCamZ1, tm)), P = mix(uCamP0, uCamP1, tm);
    vec3 f = (X * u.x + Y * u.y + Z) * uLens.z, o = X * lr * cos(la) + Y * lr * sin(la);
    vec4 gn, ga; vec3 c = radiance(P + o, normalize(f - o), gn, ga);
    uvec3 bits = floatBitsToUint(c) & 0x7f800000u;   // the compiler drops isnan()
    if (bits.x == 0x7f800000u || bits.y == 0x7f800000u || bits.z == 0x7f800000u) c = vec3(0.0);
    if (ga.a > 1.5) c = min(c, (ga.rgb - 0.02) * 1.55 + 0.06);        // a screen shows its picture plus a faint reflection
    sum += vec4(min(c, vec3(40.0)), 1); sn += gn; sa += ga;
  }
  oColor = sum; oNormal = sn; oAlbedo = sa;
}
