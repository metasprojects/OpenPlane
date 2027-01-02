// The solid shape of wing panels and their strips, exactly as OpenPlane.Core's Skin/WingShape.cs makes them for the game
// (the tests compare the two): one wing section of the panel's thickness, cut where the pieces meet.
import { vec } from './geometry.js';
import { wingSection, camberLine, camberSlope } from './wingsection.js';

const { add, sub, mul, dot, len, lerp } = vec;
const cross = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
const len2 = a => dot(a, a);
const unit = a => { const l = len(a); return l > 1e-12 ? mul(a, 1 / l) : [0, 0, 0]; };
const clamp01 = v => (v < 0 ? 0 : v > 1 ? 1 : v);
const mid = (a, b) => mul(add(a, b), 0.5);
const NOSE_TOL = 0.012, END_TOL = 0.985;

/** Half the thickness of the section (as a share of its chord) for a thickness ratio of 1. */
export const halfThickness = (x, sharp = false) => sharp ? 2 * x * (1 - x) : 5 * (0.2969 * Math.sqrt(x) - 0.1260 * x - 0.3516 * x * x + 0.2843 * x * x * x - 0.1036 * x * x * x * x);

class SkinMesh {
  constructor() { this.positions = []; this.normals = []; this.uvs = []; this.indices = []; this.places = []; }
  add(p, n, u, v) { const f = Math.fround; this.positions.push(f(p[0]), f(p[1]), f(p[2])); this.normals.push(f(n[0]), f(n[1]), f(n[2])); this.uvs.push(f(u), f(v)); this.places.push(0, 0, 0); return this.positions.length / 3 - 1; }
  p(i) { return this.positions.slice(i * 3, i * 3 + 3); }
  n(i) { return this.normals.slice(i * 3, i * 3 + 3); }
  tri(a, b, c) {
    const f = cross(sub(this.p(b), this.p(a)), sub(this.p(c), this.p(a)));
    if (len2(f) < 1e-16) return;
    if (dot(f, add(add(this.n(a), this.n(b)), this.n(c))) < 0) this.indices.push(a, c, b); else this.indices.push(a, b, c);
  }
  quad(a, b, c, d) { this.tri(a, b, c); this.tri(a, c, d); }
}

/** The side of the faces that close a piece: they take the colour of the edge they touch (SkinMesh.End). */
export const END = 2;
/** Notes where a corner lies on the piece: along its span, back along its chord, and the side (for the paint sheet). */
const place = (m, id, r, i, side) => { m.places.splice(id * 3, 3, r.t, r.us[i - (r.mid.length - r.us.length)] ?? 0, side); return id; };

export class WingShape {
  constructor(w, freeTip, rootUp = null, tipUp = null) {
    this.rootUp = rootUp; this.tipUp = tipUp;   // where the next panel leans another way: the direction both share at the joint, so their skins meet
    this.rl = w.root_leading; this.rt = w.root_trailing; this.tl = w.tip_leading; this.tt = w.tip_trailing;
    this.up = len2(w.up || [0, 1, 0]) > 1e-9 ? unit(w.up || [0, 1, 0]) : [0, 1, 0];
    this.tc = w.thickness_ratio > 0 ? Math.max(0.02, Math.min(0.3, w.thickness_ratio)) : 0.1;
    this.sec = wingSection(w.section);
    this.tcTip = this.sec?.tip_thickness ?? this.tc;
    this.camber = this.sec?.camber ?? 0; this.camberTip = this.sec?.tip_camber ?? this.camber;
    this.freeTip = freeTip;
    this.rootMid = mid(this.rl, this.rt);
    const span = sub(mid(this.tl, this.tt), this.rootMid);
    const chord = add(sub(this.rt, this.rl), sub(this.tt, this.tl));
    const c = len2(chord) > 1e-12 ? unit(chord) : [0, 0, -1];
    const e = sub(span, mul(c, dot(span, c)));
    this.spanLen = len(e);
    this.spanDir = this.spanLen > 1e-6 ? mul(e, 1 / this.spanLen) : unit(cross(this.up, c));
    if (this.spanLen < 1e-6) this.spanLen = 1e-6;
    this.lead = []; this.trail = [];
    for (const s of w.surfaces || []) {
      const lead = s.edge === 'leading';
      const a = lead ? s.root_leading : s.root_trailing, b = lead ? s.tip_leading : s.tip_trailing;
      const s0 = this.spanOf(a), s1 = this.spanOf(b), f0 = this.beyond(a, s0, lead), f1 = this.beyond(b, s1, lead);
      (lead ? this.lead : this.trail).push(s1 < s0 ? [s1, s0, f1, f0] : [s0, s1, f0, f1]);
    }
    const a = this.section(0), b = this.section(1);
    const p0 = add(a.nose, mul(a.chord, 0.4)), p1 = add(b.nose, mul(b.chord, 0.4));
    this.uvO = p0;
    this.uvU = len2(sub(p1, p0)) > 1e-9 ? unit(sub(p1, p0)) : this.spanDir;
    const v = sub(c, mul(this.uvU, dot(c, this.uvU)));
    this.uvV = len2(v) > 1e-9 ? unit(v) : c;
  }

  spanOf(p) { return dot(sub(p, this.rootMid), this.spanDir) / this.spanLen; }

  beyond(p, s, lead) {
    s = clamp01(s);
    const l = lerp(this.rl, this.tl, s), cv = sub(lerp(this.rt, this.tt, s), l);
    const x = dot(sub(p, l), cv) / Math.max(1e-8, len2(cv));
    return Math.max(0, Math.min(20, lead ? -x : x - 1));
  }

  static reach(strips, s) {
    let best = -1, near = 0, dist = Infinity;
    for (const [s0, s1, f0, f1] of strips) {
      const t = s1 - s0 > 1e-9 ? clamp01((s - s0) / (s1 - s0)) : 0;
      const f = f0 + (f1 - f0) * t, d = s < s0 ? s0 - s : s > s1 ? s - s1 : 0;
      if (d <= 1e-4) best = Math.max(best, f); else if (d < dist) { dist = d; near = f; }
    }
    return best >= 0 ? best : near;
  }

  section(s) {
    s = clamp01(s);
    const l = lerp(this.rl, this.tl, s), cv = sub(lerp(this.rt, this.tt, s), l);
    const a = WingShape.reach(this.lead, s), b = WingShape.reach(this.trail, s);
    return { nose: sub(l, mul(cv, a)), chord: mul(cv, 1 + a + b) };
  }

  place(p) {
    const { nose, chord } = this.section(this.spanOf(p));
    const l2 = Math.max(1e-8, len2(chord));
    let x = clamp01(dot(sub(p, nose), chord) / l2);
    if (x < NOSE_TOL) x = 0; else if (x > END_TOL) x = 1;
    return [x, Math.sqrt(l2)];
  }

  panel() { return this.piece(this.rl, this.rt, this.tt, this.tl, false, false); }
  surface(s, moving) { return this.piece(s.root_leading, s.root_trailing, s.tip_trailing, s.tip_leading, moving, s.edge === 'leading'); }

  piece(rl, rt, tt, tl, moving, leading) {
    const m = new SkinMesh();
    const cr = this.place(mid(rl, rt))[1];
    if (moving) {
      const g = Math.max(0.003, Math.min(0.008, 0.004 * cr));
      const rs = len(sub(mid(tl, tt), mid(rl, rt)));
      const k = rs > 1e-6 ? Math.min(0.05, g / rs) : 0;
      [rl, rt, tl, tt] = [lerp(rl, tl, k), lerp(rt, tt, k), lerp(tl, rl, k), lerp(tt, rt, k)];
      const kc = Math.min(0.1, g / Math.max(1e-6, len(sub(mid(rt, tt), mid(rl, tl)))));
      if (leading) { rt = lerp(rt, rl, kc); tt = lerp(tt, tl, kc); } else { rl = lerp(rl, rt, kc); tl = lerp(tl, tt, kc); }
    }
    const stations = [0, 1];
    const sa = this.spanOf(mid(rl, rt)), sb = this.spanOf(mid(tl, tt));
    if (Math.abs(sb - sa) > 1e-6)
      for (const [s0, s1] of [...this.lead, ...this.trail])
        for (const s of [s0, s1]) {
          const t = (s - sa) / (sb - sa);
          if (t > 0.004 && t < 0.996 && stations.every(q => Math.abs(q - t) > 0.004)) stations.push(t);
        }
    stations.sort((a, b) => a - b);
    const x0r = this.place(rl)[0], x0t = this.place(tl)[0], x1r = this.place(rt)[0], x1t = this.place(tt)[0];
    const nose = x0r === 0 && x0t === 0;
    const cover = Math.max(x1r - x0r, x1t - x0t);
    const n = nose ? (cover > 0.5 ? 14 : 9) : (cover > 0.5 ? 8 : 4);
    const us = Array.from({ length: n + 1 }, (_, i) => { const q = i / n; return nose ? q * q * (0.35 + 0.65 * q) : q; });
    us[n] = 1;
    const rows = stations.map(t => ({ ...this.row(lerp(rl, tl, t), lerp(rt, tt, t), us, moving && !leading && !nose), t, us }));
    for (const side of [1, -1]) {
      const grid = rows.map(r => this.emitRow(m, r, side));
      for (let r = 0; r + 1 < rows.length; r++) {
        if (len2(sub(rows[r + 1].mid[0], rows[r].mid[0])) < 1e-14) continue;
        for (let i = 0; i + 1 < grid[r].length; i++) m.quad(grid[r][i], grid[r][i + 1], grid[r + 1][i + 1], grid[r + 1][i]);
      }
    }
    for (let r = 0; r + 1 < rows.length; r++) {
      if (!nose && !rows[r].rounded) this.wall(m, rows[r], rows[r + 1], 0, -1);
      this.wall(m, rows[r], rows[r + 1], rows[r].mid.length - 1, 1);
    }
    this.cap(m, rows[0], mul(this.spanDir, -1), false);
    this.cap(m, rows[rows.length - 1], this.spanDir, this.freeTip && this.spanOf(mid(tl, tt)) > 0.98);
    return m;
  }

  row(a, b, us, rounded) {
    const [xa, ca] = this.place(a), [xb, cb] = this.place(b);
    const chord = sub(b, a), l = len(chord);
    const c = l > 1e-9 ? mul(chord, 1 / l) : [0, 0, -1];
    const along = clamp01(this.spanOf(mid(a, b))), way = this.rootUp || this.tipUp ? unit(lerp(this.rootUp || this.up, this.tipUp || this.up, along)) : this.up;
    let up = sub(way, mul(c, dot(way, c)));
    up = len2(up) > 1e-9 ? unit(up) : this.up;
    const tc = this.tcTip === this.tc ? this.tc : this.tc + (this.tcTip - this.tc) * along, camber = this.camber + (this.camberTip - this.camber) * along, sharp = !!this.sec?.sharp;
    const rise = u => (this.sec ? mul(up, camberLine(this.sec, xa + (xb - xa) * u, camber) * (ca + (cb - ca) * u)) : [0, 0, 0]);
    const leanAt = u => (this.sec ? camberSlope(this.sec, xa + (xb - xa) * u, camber) : 0);
    const halfAt = u => {
      const x = xa + (xb - xa) * u, full = ca + (cb - ca) * u;
      return Math.max(x <= 0 ? 0 : Math.min(0.004, 0.0015 * full), halfThickness(x, sharp) * tc * full);
    };
    const mids = [], half = [], slope = [], lean = [];
    if (rounded) {
      const h0 = halfAt(0);
      for (const deg of [90, 65, 40, 18]) {
        const r = deg * Math.PI / 180;
        mids.push(add(sub(a, mul(c, h0 * Math.sin(r))), rise(0))); lean.push(leanAt(0)); half.push(h0 * Math.cos(r)); slope.push(deg >= 90 ? 1e6 : Math.tan(r));
      }
    }
    for (const u of us) {
      mids.push(add(lerp(a, b, u), rise(u))); lean.push(leanAt(u)); half.push(halfAt(u));
      const x = xa + (xb - xa) * u;
      if (x <= 1e-6 && xa <= 1e-6 && !sharp) { slope.push(1e6); continue; }
      const u0 = Math.max(0, u - 1e-3), u1 = Math.min(1, u + 1e-3);
      slope.push(l > 1e-9 ? (halfAt(u1) - halfAt(u0)) / ((u1 - u0) * l) : 0);
    }
    return { mid: mids, half, slope, lean, up, chord: c, rounded };
  }

  uv(p, side) {
    const d = sub(p, this.uvO);
    return [(side > 0 ? 0 : 1.3) - dot(d, this.uvV), dot(d, this.uvU) + (side > 0 ? 0.3 : 1.9)];
  }

  emitRow(m, r, side) {
    return r.mid.map((q, i) => {
      const p = add(q, mul(r.up, side * r.half[i]));
      return place(m, m.add(p, unit(sub(mul(r.up, side), mul(r.chord, r.slope[i] + side * r.lean[i]))), ...this.uv(p, side)), r, i, side);
    });
  }

  wall(m, a, b, i, facing) {
    if (a.half[i] + b.half[i] < 1e-5) return;
    const n = mul(a.chord, facing);
    const at = (r, side) => { const p = add(r.mid[i], mul(r.up, side * r.half[i])); return place(m, m.add(p, n, ...this.uv(p, 1)), r, i, END); };
    m.quad(at(a, 1), at(b, 1), at(b, -1), at(a, -1));
  }

  cap(m, r, outward, round) {
    const rings = [];
    for (const deg of round ? [0, 30, 60, 90] : [0])
      for (const side of [1, -1]) {
        const a = deg * Math.PI / 180, sin = Math.sin(a), cos = Math.cos(a);
        rings.push(r.mid.map((q, i) => {
          const p = add(add(q, mul(r.up, side * r.half[i] * cos)), mul(outward, r.half[i] * sin));
          const n = round ? unit(add(sub(mul(r.up, side * cos), mul(r.chord, Math.min(4, r.slope[i]) * cos * 0.5)), mul(outward, Math.max(0.02, sin)))) : outward;
          return place(m, m.add(p, n, ...this.uv(p, side)), r, i, END);
        }));
      }
    const last = r.mid.length - 1;
    if (!round) { for (let i = 0; i < last; i++) m.quad(rings[0][i], rings[0][i + 1], rings[1][i + 1], rings[1][i]); return; }
    for (let k = 0; k + 2 < rings.length; k++)
      for (let i = 0; i < last; i++) m.quad(rings[k][i], rings[k][i + 1], rings[k + 2][i + 1], rings[k + 2][i]);
  }
}

/** The shape of each panel, in order. A tip is free when no other panel carries on from it. */
export function wingShapes(panels) {
  const mids = panels.map(w => ({ root: mid(w.root_leading, w.root_trailing), tip: mid(w.tip_leading, w.tip_trailing), chord: len(sub(w.tip_leading, w.tip_trailing)) }));
  return panels.map((w, i) => {
    const near = Math.max(0.08, 0.3 * mids[i].chord);
    const joined = mids.some((o, j) => j !== i && (len(sub(o.root, mids[i].tip)) < near || len(sub(o.tip, mids[i].tip)) < near));
    let rootUp = null, tipUp = null;
    panels.forEach((o, j) => { if (j !== i) { rootUp ??= sharedUp(o, w); tipUp ??= sharedUp(w, o); } });
    return new WingShape(w, !joined, rootUp, tipUp);
  });
}

/** The direction halfway between two panels that carry on from each other and lean differently; null for any others. */
function sharedUp(inner, outer) {
  const meet = (a, b) => Math.abs(a[0] - b[0]) < 0.002 && Math.abs(a[1] - b[1]) < 0.002 && Math.abs(a[2] - b[2]) < 0.002;
  if (!meet(inner.tip_leading, outer.root_leading) || !meet(inner.tip_trailing, outer.root_trailing)) return null;
  const a = inner.up || [0, 1, 0], b = outer.up || [0, 1, 0]; if (len2(a) < 1e-9 || len2(b) < 1e-9) return null;
  const u = unit(a), v = unit(b), same = dot(u, v); return same > 0.999999 || same < -0.2 ? null : unit(add(u, v));
}
