// The stock plane a design is built on, while it is left on "automatic": growing, shrinking or a new engine can make the app take another one, and
// with it come other landing gear, weapon mounts, radar, screens and sounds. That is worth saying.

const JETS = new Set(['Fighter1', 'Multirole1', 'FastBomber1']);

/**
 * Follows the automatic pick. `state` is kept by the caller ({}); returns null (nothing to say), { from, to } when the plane just moved from one stock
 * jet to another, or { back: true } when it returned to the one it had, so an open message can go.
 */
export function followBuiltOn(state, chosen, picked) {
  const auto = !chosen || chosen === 'auto', was = state.now;
  state.now = auto ? picked : null;
  if (!auto || !was || !picked || was === picked) return !auto && state.left ? (state.left = null, { back: true }) : null;
  if (state.left === picked) { state.left = null; return { back: true }; }
  if (!JETS.has(was) || !JETS.has(picked)) { state.left = null; return { back: true }; }
  state.left = state.left || was;
  return { from: state.left, to: picked };
}
