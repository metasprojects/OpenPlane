// Works out the air round the plane beside the page, so the window stays quick (air.js does the sums).
import { skin, room, flow, swirl, smoke, pressure } from './air.js';

let r = null, s = null, lift = null, fields = {}, side = null;
const say = (what, more = {}, move = []) => postMessage({ what, ...more }, move);

onmessage = e => {
  const m = e.data;
  try {
    if (m.do === 'skin') { const k = skin(m.corners, 1e9); say('skin', { at: k.at, normal: k.normal }); return; }
    if (m.do === 'plane') {
      s = skin(m.corners, m.edge); say('skin', { at: s.at, normal: s.normal, from: s.from });
      r = room(m.corners, m.cells); lift = m.strips.length ? swirl(m.strips, [0, 1, 0]) : null; say('room', { lo: r.lo, hi: r.hi, h: r.h, o: r.o, n: r.n, lift: lift ? lift.lift : 0 });
      fields = { ahead: flow(r, [0, 0, -1]) }; say('part', { done: 0.4 });
      fields.below = flow(r, [0, 1, 0]); say('part', { done: 0.75 });
      if (lift) fields.lift = flow(r, [0, 0, 0], lift.sheets); say('ready');
    } else if (m.do === 'look') {
      if (m.beta && !fields.beside) { fields.beside = flow(r, [1, 0, 0]); side = m.strips?.length ? swirl(m.strips, [1, 0, 0]) : null; if (side) fields.turn = flow(r, [0, 0, 0], side.sheets); }
      const d = m.wind, f = [[fields.ahead, -d[2], [0, 0, -1]], [fields.below, d[1], [0, 1, 0]]];
      if (fields.lift) f.push([fields.lift, m.gain]); if (d[0] && fields.beside) { f.push([fields.beside, d[0], [1, 0, 0]]); if (fields.turn) f.push([fields.turn, d[0]]); }
      const cone = m.mach > 1.02 ? bow(m.mach, d) : null, lines = m.seeds ? smoke(r, f, m.seeds, { cone }) : null, push = m.push ? pressure(r, f, s.at, s.normal, m.mach, d) : null;
      postMessage({ what: 'look', id: m.id, lines, push }, [...(lines || []).map(l => l.buffer), ...(push ? [push.buffer] : [])]);
    }
  } catch (x) { say('failed', { error: String(x?.message || x) }); }
};

/** Faster than sound the air knows nothing of the plane until it is inside the cone from its nose. */
function bow(mach, d) {
  let nose = [0, 0, -1e9]; for (let i = 0; i < s.at.length; i += 3) if (s.at[i + 2] > nose[2]) nose = [s.at[i], s.at[i + 1], s.at[i + 2]];
  const t = 1 / Math.sqrt(mach * mach - 1), soft = 1.2 * r.h;
  return q => { const x = q[0] - nose[0], y = q[1] - nose[1], z = q[2] - nose[2], along = x * d[0] + y * d[1] + z * d[2] + 0.4, off = Math.sqrt(Math.max(0, x * x + y * y + z * z - (along - 0.4) ** 2)), in2 = along * t - off; return in2 <= 0 ? 0 : in2 >= soft ? 1 : in2 / soft; };
}
