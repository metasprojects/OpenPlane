// Find a tool (F3): type what you want to do, press Enter. It searches the builder's commands, everything in the Add menu and the
// plane's own parts. findTools() does the matching and has no page code in it, so the tests can run it.

/** Other words people type for a command (by id) or an Add menu entry (by its label). */
export const WORDS = {
  undo: 'back revert mistake', redo: 'again forward', save: 'store keep write', saveAs: 'copy new file duplicate plane', testFly: 'play launch start game nuclear option',
  modelOut: 'export glb gltf blender unity unreal godot model save as 3d', versions: 'history backup restore old version go back time machine', help: 'keys shortcuts controls hotkeys keyboard mouse', add: 'new part insert create',
  toggleEdit: 'tab points vertices mesh', grab: 'move translate drag position', rotate: 'turn spin angle', scale: 'resize size bigger smaller', duplicate: 'copy clone', delete: 'remove erase',
  refreshModel: 'update reload again changed file blender import sync', 'combine-join': 'union boolean weld merge parts together csg one', 'combine-cut': 'subtract boolean difference hole carve csg minus opening', 'combine-overlap': 'intersect boolean common csg',
  makeWork: 'model import blender flaps ailerons rudder wheels working real controls', mirrorPart: 'symmetry symmetric copy other side flip', mirrorX: 'symmetry symmetric both sides', makeEditable: 'convert mesh unlock points', hide: 'invisible', hideOthers: 'isolate solo focus', unhide: 'show unhide all',
  onSkin: 'attach stick surface snap', layOn: 'attach stick align surface normal', snap: 'magnet grid', snapMenu: 'magnet grid points', prop: 'soft selection falloff sculpt', selectAll: 'everything',
  extrude: 'pull out extend', inset: 'inner face panel', loopcut: 'edge loop ring split add ring', merge: 'weld join collapse', subdivideApply: 'more detail smooth divide', recalc: 'normals inside out flip', flip: 'normals invert',
  roundEdges: 'bevel fillet chamfer', sharpEdges: 'crease hard', hingeHere: 'animate flap door motion moving', wingSweep: 'angle back delta', wingDihedral: 'angle up anhedral', wingTwist: 'washout incidence', smoothBody: 'round rings subdivision',
  paint: 'colour color camouflage camo livery skin brush', addReference: 'blueprint picture photo drawing background', importObj: 'blender maya max obj stl glb gltf fbx model file cad', eyePicture: 'pilot view seat', viewCockpit: 'pilot view seat inside first person',
  ortho: 'orthographic perspective camera', quad: 'four views split', xray: 'see through transparent', wire: 'mesh lines wireframe', measure: 'distance size ruler dimensions', markers: 'centre of gravity center balance cg neutral point', frameSel: 'zoom focus', frameAll: 'zoom fit everything',
  'Fuselage (rings)': 'body tube hull', 'Canopy (glass)': 'windshield window cockpit', Wing: 'main', Tailplane: 'elevator stabilizer horizontal tail', Fin: 'rudder vertical tail stabilizer', 'Jet engine': 'turbofan turbojet afterburner thrust motor',
  'Propeller engine': 'prop piston turboprop motor', 'Main rotor': 'helicopter blades', Wheel: 'landing gear tyre tire undercarriage', 'Auto-place all gear': 'landing gear wheels undercarriage', 'Fuel tank in the body': 'fuel petrol gas kerosene balance', 'Fuel tanks in the wings': 'fuel petrol gas kerosene balance', Hardpoint: 'pylon missile bomb weapon rack station', Gun: 'cannon', 'Gun turret': 'cannon tail gunner',
  'Head-up display': 'hud glass', 'Artificial horizon': 'attitude', 'Decal (picture on the skin)…': 'sticker logo number marking roundel', 'Keep what is selected…': 'save part library reuse', Cockpit: 'pilot seat',
};

const clean = s => String(s).toLowerCase().normalize('NFKD').replace(/[̀-ͯ]/g, '').replace(/[^a-z0-9]+/g, ' ').trim();

/** One letter wrong, missing, extra or two swapped. */
export function oneTypo(a, b) {
  if (a === b) return true;
  if (Math.abs(a.length - b.length) > 1) return false;
  let i = 0;
  while (i < a.length && a[i] === b[i]) i++;
  if (a.length === b.length) return a.slice(i + 1) === b.slice(i + 1) || (a[i] === b[i + 1] && a[i + 1] === b[i] && a.slice(i + 2) === b.slice(i + 2));
  const [s, l] = a.length < b.length ? [a, b] : [b, a];
  return s.slice(i) === l.slice(i + 1);
}

/** How well one typed word fits a tool: 0 is best, null is not at all. */
function fit(word, label, words) {
  if (label.startsWith(word)) return 0;
  const names = label.split(' '), more = words.split(' ');
  if (names.some(n => n.startsWith(word))) return 1;
  if (more.some(n => n.startsWith(word))) return 2;
  if (word.length >= 3 && label.includes(word)) return 3;
  if (word.length >= 5) {
    // While somebody is still typing, the word is compared with as much of the name.
    const near = n => n.length >= word.length - 1 && [n, n.slice(0, word.length), n.slice(0, word.length + 1)].some(x => oneTypo(word, x));
    if (names.some(near)) return 4;
    if (more.some(near)) return 5;
  }
  return null;
}

/**
 * The tools that fit what was typed, best first. tools: [{ id, label, words?, part? }]. Every typed word has to fit somewhere.
 * With nothing typed: the ones used last (`last`, newest first), then the rest; the plane's own parts only come up when asked for.
 */
export function findTools(tools, text, last = []) {
  const typed = clean(text).split(' ').filter(Boolean);
  if (!typed.length) {
    const recent = last.map(id => tools.find(t => t.id === id)).filter(Boolean);
    return [...recent, ...tools.filter(t => !t.part && !recent.includes(t))];
  }
  const found = [];
  tools.forEach((t, order) => {
    const label = clean(t.label), words = clean(`${t.words || ''} ${WORDS[t.id] || WORDS[t.label] || ''} ${t.group || ''}`);
    let score = 0;
    for (const w of typed) { const f = fit(w, label, words); if (f == null) return; score += f; }
    if (label === typed.join(' ')) score -= 1;
    found.push({ t, score: score + (t.part ? 0.5 : 0) - (last.includes(t.id) ? 0.25 : 0), order });
  });
  return found.sort((a, b) => a.score - b.score || a.t.label.length - b.t.label.length || a.order - b.order).map(f => f.t);
}
