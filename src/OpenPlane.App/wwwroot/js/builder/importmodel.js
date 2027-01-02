// The window that brings a whole 3D model in: the model to turn round, its parts, what is wrong with it, and how it comes in.
// The server reads, mends and places it (ModelEndpoints); this shows it and asks.
import * as THREE from 'three';
import { OrbitControls } from 'three/addons/OrbitControls.js';
import { api } from '../api.js';
import { esc, fmt, fmtInt, html, modal, showError } from '../ui.js';
import { skyEnvironment } from './skin.js';
import { CAD_RX, cadToGlb } from './cad.js';

export const MODEL_RX = /\.(obj|stl|glb|gltf|fbx|step|stp|iges|igs|brep|brp)$/i;
/** What can lie beside a model: its data, its materials and its pictures. */
export const BESIDE_RX = /\.(bin|mtl|png|jpe?g|webp|tga|bmp)$/i;
export const MODEL_ACCEPT = '.obj,.stl,.glb,.gltf,.fbx,.step,.stp,.iges,.igs,.brep,.zip,.bin,.mtl,.png,.jpg,.jpeg,.webp';
/** The most triangles that come in unless the player asks for more. */
const EASY = 200000;
const MAX_SIDE = 2048, MAX_PICTURE = 4 * 1024 * 1024;

const UNITS = [['auto', 'Automatic'], ['m', 'Metres'], ['cm', 'Centimetres'], ['mm', 'Millimetres'], ['in', 'Inches'], ['ft', 'Feet']];
const UPS = [['auto', 'Automatic'], ['y', 'Y'], ['z', 'Z']];
const MOVES = {
  gear: 'moves with the gear', airbrake: 'airbrake', canopy: 'opens with the canopy', bay: 'opens with the weapon bay', throttle: 'follows the throttle', speed: 'moves with speed',
  pitch: 'follows the stick', roll: 'follows the stick', yaw: 'follows the pedals', spin: 'spins', tilt: 'tilts to hover', pick: 'can move: pick with what later',
};

/** The nose a quarter turn on from this one, seen from above. */
export function turned(forward, up) {
  const round = up === 'z' ? ['-y', '+x', '+y', '-x'] : ['+z', '+x', '-z', '-x'];
  return round[(round.indexOf(forward) + 1) % 4];
}

/** How much detail can be picked for a model of this many triangles: [most triangles (0: all), label]. */
export function details(triangles) {
  return [[0, `All of it (${fmtInt(triangles)})`], ...[500000, EASY, 100000, 50000, 20000, 8000].filter(n => n < triangles * 0.9).map(n => [n, `About ${fmtInt(n)}`])];
}

/** Faults mended by picking another axis: which one. */
const TURNS = { standing: 'up', sideways: 'forward' };

/** What to say about a file of a 3D program OpenPlane can't read, or null for any other file. */
export function notReadable(name) {
  const ext = (name.match(/\.([a-z0-9]+)$/i)?.[1] || '').toLowerCase();
  if (/^(blend|usd|usda|usdc|usdz|dae|3ds|ply|3mf|lwo|x3d|abc|max|c4d|ma|mb|skp)$/.test(ext)) return `OpenPlane can't read .${ext} files. Open it in Blender (free) or the program it came from, export it as glTF (.glb), and drop that here.`;
  if (/^(sldprt|sldasm|f3d|ipt|iam|3dm|x_t|sat|catpart|prt)$/.test(ext)) return `OpenPlane can't read .${ext} files. Export it from your CAD program as STEP (.step), and drop that here.`;
  return null;
}

/** What is still wrong, in a sentence each, and what one press mends. */
export function toMend(facts) {
  const faults = facts.faults || [];
  return {
    kinds: faults.filter(f => f.can_fix).map(f => f.kind),
    lines: [
      ...faults.map(f => ({ text: f.text, bad: f.can_fix || !!TURNS[f.kind] })),
      ...(facts.unfit || []).map(p => ({ text: `"${p.name || 'A picture'}" ${p.why}. ${p.width ? "It's made smaller on the way in." : "It's made into one on the way in, if the browser can read it."}`, bad: false })),
      ...(facts.notes || []).map(text => ({ text, bad: false })),
    ],
  };
}

/** A model file and what lies beside it, sent to the server to be read. */
export async function read(files) {
  files = await Promise.all(files.map(f => (CAD_RX.test(f.name) ? cadToGlb(f) : f)));
  if (files.length === 1) return api.upload(`/api/models/read?name=${encodeURIComponent(files[0].name)}`, files[0]);
  const form = new FormData();
  for (const f of files) form.append('files', f, f.webkitRelativePath || f.name);
  return api.form('/api/models/read', form);
}

/** Pictures the game can't take made to fit: smaller, or a PNG or JPEG out of another kind. */
export async function fitPictures(facts) {
  for (const p of facts.unfit || []) {
    const url = `/api/models/${facts.model_id}/pictures/${p.image}`;
    try {
      const was = await (await fetch(url)).blob(), bitmap = await createImageBitmap(was);
      const by = Math.min(1, MAX_SIDE / Math.max(bitmap.width, bitmap.height)), canvas = document.createElement('canvas');
      canvas.width = Math.max(1, Math.round(bitmap.width * by)); canvas.height = Math.max(1, Math.round(bitmap.height * by));
      const g = canvas.getContext('2d');
      g.imageSmoothingQuality = 'high';
      g.drawImage(bitmap, 0, 0, canvas.width, canvas.height);
      const as = (type, q) => new Promise(r => canvas.toBlob(r, type, q));
      let out = await as('image/png');
      if (out.size > MAX_PICTURE) out = await as('image/jpeg', 0.92);
      if (out.size > MAX_PICTURE) out = await as('image/jpeg', 0.8);
      await api.upload(url, out);
    } catch { /* (a kind of picture the browser can't read: the server leaves it out and says so) */ }
  }
}

/** The model in its own little 3D view. */
class ModelView {
  constructor(host, picked) {
    this.host = host; this.parts = new Map(); this.textures = new Map(); this.lit = null; this.off = new Set();
    const r = this.renderer = new THREE.WebGLRenderer({ antialias: true, alpha: true });
    r.setPixelRatio(Math.min(2, window.devicePixelRatio || 1));
    r.toneMapping = THREE.ACESFilmicToneMapping;
    host.prepend(r.domElement);
    r.domElement.setAttribute('aria-label', 'The model. Drag to turn it, scroll to come closer.');
    this.scene = new THREE.Scene();
    this.scene.environment = this.sky = skyEnvironment(r);
    const sun = new THREE.DirectionalLight(0xfff4e6, 1.6);
    sun.position.set(-6, 10, 7);
    this.scene.add(sun);
    this.root = new THREE.Group();
    this.root.scale.x = -1;                       // the plane's own axes, as in the builder's view
    this.ground = new THREE.Group();
    this.scene.add(this.root, this.ground);
    this.camera = new THREE.PerspectiveCamera(32, 1, 0.01, 2000);
    this.controls = new OrbitControls(this.camera, r.domElement);
    this.controls.enableDamping = false;
    this.controls.addEventListener('change', () => this.draw());
    this.ghost = new THREE.MeshBasicMaterial({ color: 0x8a8a90, transparent: true, opacity: 0.1, depthWrite: false });
    this.mark = new THREE.MeshStandardMaterial({ color: 0xff4433, emissive: 0xff2a1a, emissiveIntensity: 0.35, roughness: 0.6 });
    this.tip = new THREE.Vector3();
    this.sized = new ResizeObserver(() => this.resize());
    this.sized.observe(host);
    let down = null;
    r.domElement.addEventListener('pointerdown', e => { down = [e.clientX, e.clientY]; });
    r.domElement.addEventListener('pointerup', e => { if (down && Math.hypot(e.clientX - down[0], e.clientY - down[1]) < 4) picked(this.at(e)); down = null; });
  }

  resize() {
    const w = this.host.clientWidth, h = this.host.clientHeight;
    if (!w || !h) return;
    this.renderer.setSize(w, h, false);
    this.camera.aspect = w / h;
    this.camera.updateProjectionMatrix();
    this.draw();
  }

  draw() {
    if (this.asked || this.gone) return;
    this.asked = requestAnimationFrame(() => {
      this.asked = 0;
      this.renderer.render(this.scene, this.camera);
      const tag = this.host.querySelector('.mi-nose');
      if (!tag || !this.length) return;
      const p = this.tip.clone().project(this.camera), w = this.host.clientWidth, h = this.host.clientHeight;
      tag.hidden = p.z > 1;
      tag.style.left = `${Math.min(w - tag.offsetWidth - 8, Math.max(8, (p.x + 1) / 2 * w - tag.offsetWidth / 2))}px`;
      tag.style.top = `${Math.min(h - tag.offsetHeight - 8, Math.max(8, (1 - p.y) / 2 * h + 10))}px`;
    });
  }

  at(e) {
    const b = this.renderer.domElement.getBoundingClientRect(), ray = new THREE.Raycaster();
    ray.setFromCamera(new THREE.Vector2((e.clientX - b.left) / b.width * 2 - 1, 1 - (e.clientY - b.top) / b.height * 2), this.camera);
    return ray.intersectObjects([...this.parts.values()].map(p => p.mesh), false)[0]?.object.userData.node ?? null;
  }

  picture(id, image) {
    if (!(image >= 0)) return null;
    let t = this.textures.get(image);
    if (!t) {
      t = new THREE.TextureLoader().load(`/api/models/${id}/pictures/${image}`, () => this.draw(), undefined, () => {});
      t.wrapS = t.wrapT = THREE.RepeatWrapping; t.colorSpace = THREE.SRGBColorSpace; t.anisotropy = 4;
      this.textures.set(image, t);
    }
    return t;
  }

  /** Shows what the server packed (ModelPreview). The first time, or when `fresh`, the camera goes where it sees all of it. */
  show(id, buffer, fresh) {
    const head = new DataView(buffer).getUint32(0, true), about = JSON.parse(new TextDecoder().decode(new Uint8Array(buffer, 4, head)));
    this.clear();
    const looks = about.materials.map(m => new THREE.MeshStandardMaterial({
      color: new THREE.Color().setRGB(...m.color.slice(0, 3), THREE.SRGBColorSpace), metalness: m.metallic, roughness: Math.max(0.05, m.roughness), map: this.picture(id, m.picture),
      emissive: new THREE.Color().setRGB(...(m.glow || [0, 0, 0]).slice(0, 3), THREE.SRGBColorSpace), transparent: !!m.see_through, opacity: m.see_through ? Math.max(0.15, m.color[3] ?? 1) : 1, depthWrite: !m.see_through,
    }));
    const plain = new THREE.MeshStandardMaterial({ color: 0x9aa0a6, roughness: 0.6 });
    this.looks = [...looks, plain];
    const box = new THREE.Box3();
    for (const p of about.parts) {
      const at = 4 + head + p.at, all = new THREE.InterleavedBuffer(new Float32Array(buffer, at, p.corners * 8), 8), g = new THREE.BufferGeometry();
      g.setAttribute('position', new THREE.InterleavedBufferAttribute(all, 3, 0));
      g.setAttribute('normal', new THREE.InterleavedBufferAttribute(all, 3, 3));
      g.setAttribute('uv', new THREE.InterleavedBufferAttribute(all, 2, 6));
      g.setIndex(new THREE.BufferAttribute(new Uint32Array(buffer, at + p.corners * 32, p.triangles * 3), 1));
      p.materials.forEach(([, first, count], i) => g.addGroup(first * 3, count * 3, i));
      g.computeBoundingBox();
      box.union(g.boundingBox);
      const mesh = new THREE.Mesh(g);
      mesh.userData.node = p.node;
      this.parts.set(p.node, { mesh, looks: p.materials.map(([m]) => looks[m] || plain) });
      this.root.add(mesh);
    }
    if (box.isEmpty()) box.set(new THREE.Vector3(-1, -1, -1), new THREE.Vector3(1, 1, 1));
    const size = box.getSize(new THREE.Vector3()), mid = box.getCenter(new THREE.Vector3()), most = Math.max(size.x, size.y, size.z);
    this.length = most;
    this.root.position.set(mid.x, -mid.y, -mid.z);
    // The ground under it and the way the nose should point.
    const css = getComputedStyle(document.documentElement), colour = (n, other) => css.getPropertyValue(n).trim() || other;
    const step = 10 ** Math.floor(Math.log10(most)) / (most / 10 ** Math.floor(Math.log10(most)) < 3 ? 2 : 1), n = Math.ceil(most * 1.6 / step) * 2;
    const grid = new THREE.GridHelper(n * step, n, colour('--line-strong', '#444'), colour('--line', '#2a2a2a'));
    grid.position.y = -size.y / 2;
    const arrow = new THREE.ArrowHelper(new THREE.Vector3(0, 0, 1), new THREE.Vector3(0, -size.y / 2 + most * 0.002, size.z / 2 + most * 0.05), most * 0.22, colour('--red', '#ff4433'), most * 0.07, most * 0.045);
    arrow.line.material.linewidth = 2;
    this.ground.add(grid, arrow);
    this.tip.set(0, -size.y / 2, size.z / 2 + most * 0.27);
    if (fresh || !this.seen) {
      this.seen = true;
      this.camera.near = most / 500; this.camera.far = most * 40;
      // As near as every corner of its box still fits, from the side the builder's own view starts from.
      const from = new THREE.Vector3(-0.72, 0.42, 0.7).normalize(), right = new THREE.Vector3(0, 1, 0).cross(from).normalize(), up = from.clone().cross(right);
      const tall = Math.tan(this.camera.fov / 2 * Math.PI / 180), wide = tall * (this.host.clientWidth / this.host.clientHeight || 1), c = new THREE.Vector3();
      let away = 0;
      for (let i = 0; i < 8; i++) {
        c.set((i & 1 ? 0.5 : -0.5) * size.x, (i & 2 ? 0.5 : -0.5) * size.y, (i & 4 ? 0.5 : -0.5) * size.z - most * 0.08);
        away = Math.max(away, c.dot(from) + Math.max(Math.abs(c.dot(right)) / wide, Math.abs(c.dot(up)) / tall));
      }
      this.camera.position.copy(from.multiplyScalar(away * 1.05));
      this.controls.target.set(0, 0, most * 0.08);                 // (a little ahead, for the arrow)
      this.camera.position.z += most * 0.08;
      this.controls.update();
    }
    this.dress();
    this.resize();
  }

  dress() {
    for (const [node, p] of this.parts) {
      const all = m => p.looks.map(() => m);
      p.mesh.material = node === this.lit ? all(this.mark) : this.off.has(node) ? all(this.ghost) : p.looks;
      p.mesh.renderOrder = this.off.has(node) ? 2 : 0;
    }
    this.draw();
  }

  clear() {
    for (const p of this.parts.values()) { p.mesh.geometry.dispose(); this.root.remove(p.mesh); }
    this.parts.clear();
    for (const m of this.looks || []) m.dispose();
    for (const o of [...this.ground.children]) { this.ground.remove(o); o.traverse?.(x => { x.geometry?.dispose(); x.material?.dispose?.(); }); }
  }

  dispose() {
    this.gone = true;
    cancelAnimationFrame(this.asked);
    this.sized.disconnect(); this.controls.dispose(); this.clear();
    for (const t of this.textures.values()) t.dispose();
    this.ghost.dispose(); this.mark.dispose(); this.sky.dispose();
    this.renderer.dispose(); this.renderer.forceContextLoss(); this.renderer.domElement.remove();
  }
}

/** Opens the window for a model (its file, or the model and the files beside it). Resolves with what came in ({ shapes, materials, notes, triangles }) or null. */
export async function importModel(files) {
  const main = files.find(f => MODEL_RX.test(f.name)) || files[0], ext = (main.name.match(/\.([a-z0-9]+)$/i)?.[1] || '').toLowerCase(), memo = `openplane-import-${ext}`;
  let last = {};
  try { last = JSON.parse(localStorage.getItem(memo) || '{}'); } catch { }
  let view = null;
  const placed = await modal(close => {
    const el = html(`<div class="mi">
      <div class="mi-top"><h2>Bring in "${esc(main.name)}"</h2><span class="muted small" data-a="about" role="status">${CAD_RX.test(main.name) ? "Reading it… A big CAD file can take a minute." : "Reading it…"}</span></div>
      <div class="mi-main">
        <div class="mi-view"><span class="mi-tag mi-turn">Drag to turn it</span><span class="mi-tag mi-nose" hidden>Nose this way</span><span class="mi-tag mi-size" data-a="size" hidden></span></div>
        <div class="mi-side" hidden>
          <div class="mi-box mi-three"></div>
          <div class="mi-box mi-parts"><div class="mi-head"><span class="label-caps">Parts to bring in</span><span><button type="button" class="btn small" data-a="all">All</button> <button type="button" class="btn small" data-a="none">None</button></span></div><div class="mi-list" role="group" aria-label="Parts to bring in"></div></div>
          <div class="mi-box mi-mend"></div>
          <div class="mi-box mi-two"></div>
        </div>
      </div>
      <div class="mi-foot"><span class="muted small">You can move, scale, paint and edit every part afterwards.</span><span class="btn-row"><button type="button" class="btn" data-a="cancel">Cancel</button><button type="button" class="btn primary" data-a="go" disabled>Bring it in</button></span></div>
    </div>`);
    const $ = s => el.querySelector(s), go = $('[data-a=go]');
    $('[data-a=cancel]').onclick = () => close(null);
    const ask = { units: UNITS.some(u => u[0] === last.units) ? last.units : 'auto', up: UPS.some(u => u[0] === last.up) ? last.up : 'auto', forward: 'auto', fix: [], triangles: null, join: false };
    let facts = null, off = new Set(), turn = 0;

    const field = (label, list, value, set, hint) => {
      const f = html(`<label class="field"${hint ? ` title="${esc(hint)}"` : ''}><span class="label">${esc(label)}</span><select>${list.map(([v, l]) => `<option value="${esc(v)}"${String(v) === String(value) ? ' selected' : ''}>${esc(l)}</option>`).join('')}</select></label>`);
      f.querySelector('select').onchange = e => set(e.target.value);
      return f;
    };
    const count = () => facts.parts.filter(p => !off.has(p.node));
    const button = () => {
      const n = count().length;
      go.disabled = !n;
      go.textContent = !n ? 'Tick a part' : ask.join || n === 1 ? 'Bring it in' : `Bring in ${n} parts`;
    };

    const axes = () => {
      const three = $('.mi-three'), other = facts.up === 'z' ? ['+x', '-x', '+y', '-y'] : ['+x', '-x', '+z', '-z'], name = v => (v[0] === '+' ? '' : '−') + v[1].toUpperCase();
      three.replaceChildren(
        field('Made in', UNITS, ask.units, v => { ask.units = v; look(); }, 'The units of the program it was made in'),
        field('Up is', UPS.map(([v, l]) => [v, v === 'auto' ? `Auto (${facts.up.toUpperCase()})` : l]), ask.up, v => { ask.up = v; ask.forward = 'auto'; look(true); }, 'The axis that points up in the file'),
        field('Nose points to', [['auto', ask.forward === 'auto' ? `Auto (${name(facts.forward)})` : 'Automatic'], ...other.map(v => [v, name(v)])], ask.forward, v => { ask.forward = v; look(true); }, 'The axis the nose points along in the file'),
        html('<button type="button" class="btn small mi-turnit" title="A quarter turn, until the nose points along the red arrow">Turn it</button>'));
      three.querySelector('.mi-turnit').onclick = () => { ask.forward = turned(facts.forward, facts.up); look(true); };
    };

    const list = () => {
      const box = $('.mi-list');
      box.replaceChildren(...facts.parts.map(p => {
        const row = html(`<label class="mi-part" data-node="${p.node}"><input type="checkbox"${off.has(p.node) ? '' : ' checked'}><span class="n" title="${esc(p.name)}">${esc(p.name)}</span>${MOVES[p.moves] ? `<span class="mi-moves">${esc(MOVES[p.moves])}</span>` : ''}<span class="t">${fmtInt(p.triangles)}</span></label>`);
        row.querySelector('input').onchange = e => { if (e.target.checked) off.delete(p.node); else off.add(p.node); view.dress(); button(); };
        row.onpointerenter = () => { view.lit = p.node; view.dress(); };
        row.onpointerleave = () => { view.lit = null; view.dress(); };
        return row;
      }));
    };
    const tickAll = on => { off.clear(); if (!on) for (const p of facts.parts) off.add(p.node); view.dress(); list(); button(); };
    $('[data-a=all]').onclick = () => tickAll(true);
    $('[data-a=none]').onclick = () => tickAll(false);

    const mend = () => {
      const box = $('.mi-mend'), { kinds, lines } = toMend(facts), turn = facts.faults.find(f => TURNS[f.kind] && f.suggest);
      box.hidden = !lines.length && !ask.fix.length;
      const n = lines.filter(l => l.bad).length;
      box.replaceChildren(
        html(`<div class="mi-head"><span class="label-caps">${n ? `${n} thing${n > 1 ? 's' : ''} to mend` : ask.fix.length ? 'Mended' : 'Good to know'}</span><span></span></div>`),
        ...lines.map(l => html(`<div class="mi-fault${l.bad ? ' bad' : ''}"><b aria-hidden="true">${l.bad ? '!' : '·'}</b><span>${esc(l.text)}</span></div>`)));
      const by = box.querySelector('.mi-head > span:last-child');
      const add = (label, run) => { const b = html(`<button type="button" class="btn small">${label}</button>`); b.onclick = run; by.append(b); };
      if (kinds.length || turn) add(n > 1 ? 'Fix all' : 'Fix it', () => { ask.fix = [...new Set([...ask.fix, ...kinds])]; if (turn) { ask.forward = 'auto'; ask[TURNS[turn.kind]] = turn.suggest; } look(!!turn); });
      else if (ask.fix.length) add('Leave it as it was', () => { ask.fix = []; look(); });
    };

    const detail = () => {
      const choices = details(facts.triangles);
      if (ask.triangles === null) ask.triangles = facts.triangles > EASY ? EASY : 0;
      $('.mi-two').replaceChildren(
        field('Triangles', choices, ask.triangles, v => { ask.triangles = +v; }, 'Fewer triangles run faster in the game. The full model stays in the plane\'s file.'),
        ...(facts.parts.length > 1 ? [field('Bring it in as', [['', 'Separate parts'], ['1', 'One shape']], ask.join ? '1' : '', v => { ask.join = !!v; button(); }, 'Separate parts keep their names and movement')] : []));
    };

    const draw = () => {
      const [w, h, l] = facts.size_m, n = facts.parts.length;
      $('[data-a=about]').textContent = [`${fmtInt(n)} part${n === 1 ? '' : 's'}`, `${fmtInt(facts.triangles)} triangles`, facts.pictures ? `${facts.pictures} picture${facts.pictures === 1 ? '' : 's'}` : ''].filter(Boolean).join(' · ');
      const size = $('[data-a=size]'), d = Math.max(w, h, l) < 3 ? 2 : 1;
      size.textContent = `${fmt(l, d)} m long · ${fmt(w, d)} m wide · ${fmt(h, d)} m high`;
      size.hidden = false; $('.mi-side').hidden = false;
      for (const node of [...off]) if (!facts.parts.some(p => p.node === node)) off.delete(node);
      axes(); list(); mend(); detail(); button();
    };

    const show = async (fresh, mine) => {
      const q = new URLSearchParams({ units: ask.units, up: ask.up, forward: ask.forward, fix: ask.fix.join() });
      const r = await fetch(`/api/models/${facts.model_id}/preview?${q}`);
      if (!r.ok) throw new Error((await r.json().catch(() => null))?.error || "The model couldn't be shown.");
      const buffer = await r.arrayBuffer();
      if (mine === turn && view && !view.gone) view.show(facts.model_id, buffer, fresh);
    };
    /** Asks again with what is picked now; only the newest answer counts. */
    const look = async (fresh = false) => {
      const mine = ++turn;
      go.disabled = true;
      try {
        const r = await api.post(`/api/models/${facts.model_id}/look`, { units: ask.units, up: ask.up, forward: ask.forward, fix: ask.fix });
        if (mine !== turn) return;
        facts = r;
        draw();
        await show(fresh, mine);
      } catch (e) { if (mine === turn) { showError(e, "That didn't work:"); button(); } }
    };

    go.onclick = async () => {
      const mine = ++turn;
      go.disabled = true; go.textContent = 'Bringing it in…';
      try {
        await fitPictures(facts);
        const r = await api.post(`/api/models/${facts.model_id}/place`, { units: ask.units, up: ask.up, forward: ask.forward, fix: ask.fix, join: ask.join, triangles: ask.triangles || null, nodes: count().map(p => p.node) });
        if (mine !== turn) return;
        try { localStorage.setItem(memo, JSON.stringify({ units: ask.units, up: ask.up })); } catch { }
        close(r);
      } catch (e) { showError(e, "Couldn't bring it in:"); button(); }
    };

    (async () => {
      try {
        facts = await read(files);
        if (!el.isConnected) return;
        view = new ModelView($('.mi-view'), node => {
          if (node === null) return;
          if (off.has(node)) off.delete(node); else off.add(node);
          view.dress(); list(); button();
          el.querySelector(`.mi-part[data-node="${node}"]`)?.scrollIntoView({ block: 'nearest' });
        });
        view.off = off;
        if (ask.units !== 'auto' || ask.up !== 'auto') { await look(true); return; }
        draw();
        await show(true, turn);
      } catch (e) { close(null); showError(e, "Couldn't read the model:"); }
    })();
    return el;
  }, { label: `Bring in ${main.name}`, className: 'model' });
  view?.dispose();
  return placed || null;
}

/** Puts what came in into a plane: its materials (the ones the plane has already are used again) and its parts under new ids. Returns the parts' ids. */
export function putIn(spec, placed, newId, materialLike) {
  const looks = new Map(placed.materials.map(m => [m.id, materialLike(spec, m)])), ids = new Map(placed.shapes.map(s => [s.id, newId()]));
  for (const s of placed.shapes) {
    const copy = { ...s, id: ids.get(s.id) };
    if (copy.material_id) copy.material_id = looks.get(copy.material_id) || null;
    if (copy.material_ids) copy.material_ids = copy.material_ids.map(m => (m ? looks.get(m) || null : m));
    if (copy.motion?.attached_to) copy.motion = { ...copy.motion, attached_to: ids.get(copy.motion.attached_to) };
    (spec.shapes ||= []).push(copy);
  }
  return [...ids.values()];
}
