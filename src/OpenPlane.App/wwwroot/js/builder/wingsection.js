// A wing's section besides its thickness: camber, reflex, nose and tip thickness, as Design/WingSection.cs has it.

/** A wing's section with every number in range, or null for the plain one (Design/WingSection.cs). */
export function wingSection(s) {
  if (!s) return null;
  const within = (v, lo, hi, other) => (Number.isFinite(+v) ? Math.max(lo, Math.min(hi, +v)) : other);
  const r = { camber: within(s.camber ?? 0, -0.09, 0.09, 0), camber_at: within(s.camber_at ?? 0.4, 0.15, 0.8, 0.4), reflex: within(s.reflex ?? 0, 0, 0.03, 0), sharp: !!s.sharp,
    tip_thickness: s.tip_thickness == null ? null : within(s.tip_thickness, 0.02, 0.3, 0.1),
    tip_camber: s.tip_camber == null ? null : within(s.tip_camber, -0.09, 0.09, 0) };
  return r.camber === 0 && r.reflex === 0 && !r.sharp && r.tip_thickness == null && r.tip_camber == null ? null : r;
}
/** Height of the section's middle line over the chord line, and how steeply it rises, as shares of the chord. */
export const camberLine = (s, x, c = s.camber) => { const p = s.camber_at, t = (x - 0.5) * 2;
  return (x < p ? c / (p * p) * (2 * p * x - x * x) : c / ((1 - p) * (1 - p)) * (1 - 2 * p + 2 * p * x - x * x)) - s.reflex * (x <= 0.5 ? 0 : 6.75 * t * t * (1 - t)); };
export const camberSlope = (s, x, c = s.camber) => { const p = s.camber_at, t = (x - 0.5) * 2;
  return (x < p ? 2 * c / (p * p) * (p - x) : 2 * c / ((1 - p) * (1 - p)) * (p - x)) - s.reflex * (x <= 0.5 ? 0 : 13.5 * (2 * t - 3 * t * t)); };
