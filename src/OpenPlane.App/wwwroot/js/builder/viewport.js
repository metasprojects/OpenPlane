// The builder's 3D view: drawing, cameras (single or quad view), navigation, picking and overlays. What the mouse does
// beyond navigation (selecting, transforming) is decided by the builder through the callbacks.
//
// Plane parts live under `planeRoot`, which mirrors x so the plane's own (Unity, left-handed) coordinates can be used
// directly: x right, y up, z forward. three.js flips face winding for mirrored transforms by itself. u2w / w2u convert.
import * as THREE from 'three';
import { tankSize } from './tanks.js';
import { TransformControls } from 'three/addons/TransformControls.js';
import { CameraRig, VIEWS } from './camera.js';
import { icon } from '../icons.js';
import {
  buildWing, loft, meshCenter, isSelfMirrored, fuselageTransform, shapeMesh, shapeTransform, quatMul, CENTRE_TOL, decalFrames, vec, loftPaint, wingRide,
} from './geometry.js';
import { wingShapes, END } from './wingshape.js';
import { movedBy, matrixOf, hingeLine, moveBy, tiltAt, deflection, wheelsOut, foldsAway, legShare, legAxis } from './motion.js';
import { doorCorners } from './skindoors.js';
import { modelsOf, partUnder } from './covers.js';
import { isArea, boxUv, movedUv } from './paintlayout.js';
import { skinOf, hasPictures, tilePictures, wearOf, skinMaterial, skinGeometry, PaintMaterial, sizeOf, skyEnvironment, isSkinTexture, cutBoxes, cutOut, MAX_CUTS, PLAIN_BELOW_M } from './skin.js';
import { buildInstrument } from './instruments.js';
import { munitionOf, munitionLook, storeLook, solidMaterials } from './munitions.js';
import { engineLook } from './engines.js';
import { jobsOf, cutOpenings, reaches, cutCorners, seenInto, fans, fewDoors, MAX_OPENINGS, MAX_IN_ALL } from './openings.js';
import { rotorLook } from './rotors.js';
import { turnRotors } from './rotorturn.js';
import { turretGun } from './turretgun.js';
import { wheelRim } from './wheelrim.js';
import { materialById, materialAt, glassOf, paintOf, shapeMaterial, eyeOf } from './parts.js';

export const u2w = p => new THREE.Vector3(-p[0], p[1], p[2]);
export const w2u = v => [-v.x, v.y, v.z];
const MIRROR = new THREE.Matrix4().makeScale(-1, 1, 1);
const css = name => getComputedStyle(document.documentElement).getPropertyValue(name).trim();

const PAINT_LIFT = 0.003;
const PART_COLORS = { engine: 0x3b3f46, prop: 0x2a2d32, gear: 0x34373c, wheel: 0x141416, hardpoint: 0x7ccf7a, gun: 0xe6b45b, glass: 0x5B9BE6 };
const DUCT = { id: 'duct', kind: 'paint', color: [0.07, 0.07, 0.075, 1], metallic: 0.2, smoothness: 0.25, skin: 'smooth' };   // as DesignGenerator.DuctIndex
const WINDOW_PANE = { id: 'window-pane', kind: 'paint', color: [0.035, 0.045, 0.055, 1], metallic: 0.35, smoothness: 0.92, skin: 'smooth' };   // as DesignGenerator.DarkGlassIndex
/** The shape of the small picture from the pilot's eye. */
const EYE_ASPECT = 1.6;
const QUAD_VIEWS = ['top', 'front', 'right'];
const clamp01 = v => Math.max(0, Math.min(1, Number.isFinite(+v) ? +v : 0));
// Instruments are built facing local +z with 12 o'clock at +y, then turned so the face looks along the rotation's +y and
// 12 o'clock is its +z, as the mod does (DesignVisuals.AddInstruments: q * LookRotation(up, forward), a half turn about
// (0, 1, 1)/sqrt 2). Flyout's own gauges follow the same convention.
const FACE_UP = [0, Math.SQRT1_2, Math.SQRT1_2, 0];

/** The palette material a converted body's slot is drawn with (as DesignMaterials.ForSlot and DesignGenerator.ApplyLook). */
function slotMaterial(spec, src, slot, chosen) {
  const table = Array.isArray(src.materials) ? src.materials : null;
  let base, isPaint;
  if (table && slot < table.length) { const e = materialAt(spec, table[slot]); base = e || paintOf(spec); isPaint = !e || !e.kind || e.kind === 'paint'; }
  else if (slot === 0) { base = paintOf(spec); isPaint = true; }
  else { base = glassOf(spec); isPaint = false; }
  return chosen && isPaint ? chosen : base;
}

export class Viewport {
  constructor(container, cb) {
    this.container = container;
    this.cb = cb;
    this.items = new Map();        // key "kind:id" -> { object, sig, kind }
    this.meshGeoCache = new Map(); // source mesh index -> BufferGeometry
    this.pictures = new Map();
    this.meshIndexCache = new Map(); // source mesh index -> { index, slot }: its triangles as drawn (sorted by material slot)
    this.selfMirrored = new Map();
    this.sourceMeshes = [];
    this.selected = new Set();
    this.active = null;
    this.hidden = new Set();
    this.locked = new Set();
    this.editKey = null;
    this.spec = null;
    this.needsRender = true;
    this.extent = 10;
    this.shading = { wire: false, xray: false };
    this.quad = false;
    this.labels = [];              // HTML labels placed every frame: { el, p (plane), quad? }

    const r = this.renderer = new THREE.WebGLRenderer({ antialias: true, preserveDrawingBuffer: true });
    r.setPixelRatio(Math.min(window.devicePixelRatio || 1, 2));
    r.domElement.tabIndex = 0;
    r.domElement.setAttribute('aria-label', '3D view of the plane. Middle-drag or Alt+drag to orbit, Shift+middle-drag or right-drag to pan, wheel to zoom. Click a part to select it.');
    r.domElement.setAttribute('role', 'application');
    container.prepend(r.domElement);
    this.canvas = r.domElement;

    this.scene = new THREE.Scene();
    this.rig = new CameraRig();
    this.eyeRig = new CameraRig();
    this.quadRigs = QUAD_VIEWS.map(v => { const q = new CameraRig(); q.setView(v); return q; });
    // Daylight: a sky the paint and glass reflect, a sun, and a weak fill from below and behind.
    this.scene.environment = skyEnvironment(r);
    this.anisotropy = Math.min(8, r.capabilities.getMaxAnisotropy());
    const sun = new THREE.DirectionalLight(0xfff6ea, 1.9); sun.position.set(-8, 14, 10); this.scene.add(sun);
    const fill = new THREE.DirectionalLight(0xdfe8ff, 0.45); fill.position.set(10, -4, -12); this.scene.add(fill);

    this.planeRoot = new THREE.Group();
    this.planeRoot.scale.set(-1, 1, 1);
    this.scene.add(this.planeRoot);
    this.markers = new THREE.Group(); this.planeRoot.add(this.markers);
    this.drawn = new THREE.Group(); this.planeRoot.add(this.drawn);
    this.tub = new THREE.Group(); this.planeRoot.add(this.tub);                  // the open cockpit's floor, walls and sill
    this.bays = new THREE.Group(); this.planeRoot.add(this.bays);                // the weapon bays' seams, doors and insides
    this.cuts = cutBoxes();
    this.overlay = new THREE.Group(); this.planeRoot.add(this.overlay);          // edit-mode cage, loop-cut preview, measure box
    this.refGroup = new THREE.Group(); this.scene.add(this.refGroup);            // reference images (world space)
    this.ground = new THREE.Group(); this.scene.add(this.ground);
    this.groundY = 0;

    this.gizmo = new TransformControls(this.rig.camera, r.domElement);
    this.gizmo.setSize(0.8);
    this.gizmoProxy = new THREE.Object3D();
    this.scene.add(this.gizmoProxy, this.gizmo);
    this.gizmo.enabled = false;
    this.gizmo.visible = false;
    this.gizmo.addEventListener('change', () => this.requestRender());
    this.gizmo.addEventListener('dragging-changed', e => {
      if (e.value) {
        this.gizmoStart = { p: this.gizmoProxy.position.clone(), q: this.gizmoProxy.quaternion.clone(), s: this.gizmoProxy.scale.clone() };
        this.cb.onGizmoStart?.(this.gizmo.mode);
      } else this.cb.onGizmoEnd?.();
    });
    this.gizmo.addEventListener('objectChange', () => {
      if (!this.gizmoStart) return;
      const st = this.gizmoStart;
      if (this.gizmo.mode === 'translate') this.cb.onGizmoChange?.({ type: 'translate', d: w2u(this.gizmoProxy.position.clone().sub(st.p)) });
      else if (this.gizmo.mode === 'rotate') {
        const dq = this.gizmoProxy.quaternion.clone().multiply(st.q.clone().invert());
        this.cb.onGizmoChange?.({ type: 'rotate', q: [dq.x, -dq.y, -dq.z, dq.w] }); // world -> plane (x mirrored)
      } else {
        const s = this.gizmoProxy.scale;
        this.cb.onGizmoChange?.({ type: 'scale', s: [s.x / st.s.x, s.y / st.s.y, s.z / st.s.z] });
      }
    });

    this.buildNavGizmo();
    this.setupPointer();
    this.applyTheme();
    this.resizeObserver = new ResizeObserver(() => this.resize());
    this.resizeObserver.observe(container);
    this.onTheme = () => this.applyTheme();
    window.addEventListener('openplane-theme', this.onTheme);
    this.resize();
    this.loop = () => {
      this.raf = requestAnimationFrame(this.loop);
      if (this.tries?.rotors > 0) this.turnRotors();
      if (!this.needsRender) return;
      this.needsRender = false;
      this.render();
    };
    this.loop();
  }

  requestRender() { this.needsRender = true; }

  dispose() {
    cancelAnimationFrame(this.raf);
    this.resizeObserver.disconnect();
    window.removeEventListener('openplane-theme', this.onTheme);
    this.gizmo.dispose();
    this.scene.traverse(o => { o.geometry?.dispose?.(); if (o.material) [].concat(o.material).forEach(m => { m.map?.dispose(); m.dispose(); }); });
    for (const t of this.refTextures?.values() || []) t.dispose();
    this.renderer.dispose();
    this.canvas.remove();
  }

  /**
   * Hands the drawn plane and the canvas to another window (flying it inside the app) until `back` is called. While it is lent nothing here draws,
   * and the plane stands as built: no selection, markers or cages.
   */
  lend(host) {
    cancelAnimationFrame(this.raf); this.resizeObserver.disconnect();
    const was = { selected: [...this.selected], active: this.active, editKey: this.editKey, tries: this.tries, shading: { ...this.shading }, background: this.scene.background, gizmo: this.gizmo.enabled, parent: this.planeRoot.parent };
    this.setEditKey(null); this.setSelection([], null); this.setShading({ wire: false, xray: false });
    const seat = this.items.get('cockpit:cockpit')?.object, gone = [this.markers, this.overlay, seat, ...[...this.items.values()].filter(it => it.kind === 'tank').map(it => it.object)].filter(Boolean).map(o => [o, o.visible]); for (const [o] of gone) o.visible = false;
    const wheels = [...this.items.values()].filter(it => it.kind === 'gear').map(it => it.object);
    // What the builder draws in signal colours to be found, guns and stand-ins for the game's own weapons, looks like what it is out there.
    const plain = [];
    for (const it of this.items.values()) {
      if (it.kind !== 'gun' && it.kind !== 'hardpoint') continue;
      it.object.traverse(o => { for (const m of [].concat(o.material || [])) for (const [from, to] of [[PART_COLORS.gun, 0x2c2e31], [PART_COLORS.hardpoint, 0xb4b7b9]]) if (m.color?.getHex() === from) { plain.push([m, from, m.opacity]); m.color.setHex(to); if (to === 0xb4b7b9 && m.opacity > 0.3) m.opacity = 1; } });
    }
    // Pieces shot off (flight/damage.js): one side of a wing is cut away along the plane's middle, with what sits on it; the whole of one that is there once.
    const onIt = [...this.items.values()].filter(it => !['wing', 'fuselage', 'cockpit', 'instrument'].includes(it.kind)).map(it => [it, new THREE.Box3().setFromObject(it.object)]).filter(([, b]) => !b.isEmpty()), halves = { 1: new THREE.Plane(), '-1': new THREE.Plane() }, off = [];
    const whole = () => { for (const [o, m, v] of off.splice(0).reverse()) { if (m) { for (const c of [].concat(o.material)) c.dispose(); o.material = m; } else o.visible = v; } this.renderer.localClippingEnabled = false; };
    const cut = (m, plane) => { const u = m.userData; m.userData = {}; const c = m.clone(); m.userData = c.userData = u; if (Object.hasOwn(m, 'onBeforeCompile')) c.onBeforeCompile = m.onBeforeCompile; if (Object.hasOwn(m, 'customProgramCacheKey')) c.customProgramCacheKey = m.customProgramCacheKey; c.clippingPlanes = plane ? [plane] : []; return c; };
    const half = (object, side) => object.traverse(o => { if (!o.material) return; off.push([o, o.material]); o.material = Array.isArray(o.material) ? o.material.map(m => cut(m, halves[side])) : cut(o.material, halves[side]); });
    // What goes with these wings: item -> sides.
    const taken = (lost, sitsOn) => {
      const cuts = new Map(), take = (it, side) => { if (it) cuts.set(it, (cuts.get(it) || new Set()).add(side)); };
      for (const s of lost) {
        take(this.items.get(`wing:${s.id}`), s.side);
        for (const [it, b] of onIt) for (const side of s.side ? [s.side] : [1, -1]) {
          // Drawn, the plane's right is on the left (u2w).
          const far = side > 0 ? -b.min.x : b.max.x, near = Math.max(0, side > 0 ? -b.max.x : b.min.x); if (far > 0.02 && sitsOn(s, [side * (far - Math.min(0.3, (far - near) / 2)), (b.min.y + b.max.y) / 2, (b.min.z + b.max.z) / 2])) take(it, side);
        }
      }
      return cuts;
    };
    const without = (lost, sitsOn) => {
      whole(); this.renderer.localClippingEnabled = lost.length > 0;
      for (const [it, sides] of taken(lost, sitsOn)) if (sides.has(0) || sides.size > 1) { off.push([it.object, null, it.object.visible]); it.object.visible = false; } else half(it.object, [...sides][0]);
    };
    // The same pieces to fly away on their own, in the plane's place: { group, middle, placed(), dispose() }. Ask before they are taken off the plane.
    const loose = (lost, sitsOn) => {
      const group = new THREE.Group(), box = new THREE.Box3(), planes = [], made = [], home = this.planeRoot.updateWorldMatrix(true, true) || this.planeRoot.matrixWorld.clone().invert(), shown = o => { for (; o && o !== this.planeRoot; o = o.parent) if (!o.visible) return false; return true; };
      for (const [it, sides] of taken(lost, sitsOn)) {
        const side = sides.has(0) || sides.size > 1 ? 0 : [...sides][0], plane = side ? new THREE.Plane() : null; if (plane) planes.push([plane, side]);
        it.object.traverse(o => {
          if (!o.isMesh || !o.geometry || !shown(o)) return; const ms = [].concat(o.material).map(m => cut(m, plane)); made.push(...ms);
          const c = new THREE.Mesh(o.geometry, Array.isArray(o.material) ? ms : ms[0]); c.matrixAutoUpdate = false; c.matrix.multiplyMatrices(home, o.matrixWorld); c.castShadow = o.castShadow; group.add(c);
          const b = (o.geometry.boundingBox || (o.geometry.computeBoundingBox(), o.geometry.boundingBox)).clone().applyMatrix4(c.matrix); if (side > 0) b.min.x = Math.max(b.min.x, 0); else if (side < 0) b.max.x = Math.min(b.max.x, 0); if (!b.isEmpty()) box.union(b);
        });
      }
      group.scale.copy(this.planeRoot.scale);   // (the plane is drawn mirrored: its right is x here)
      return { group, middle: (box.isEmpty() ? new THREE.Vector3() : box.getCenter(new THREE.Vector3())).multiply(group.scale), dispose: () => { for (const m of made) m.dispose(); },
        placed: () => { group.updateWorldMatrix(true, false); for (const [p, side] of planes) p.set(new THREE.Vector3(side, 0, 0), 0).applyMatrix4(group.matrixWorld); } };
    };
    // The weapons drawn on the stations, in the order of this list of their places (x right, y up, z forward): a mesh each, or null. In a bay the builder draws them half see-through; there they are solid.
    const hung = [], solid = new Map(), stores = places => {
      const found = [], home = this.planeRoot.updateWorldMatrix(true, true) || this.planeRoot.matrixWorld.clone().invert(), at = new THREE.Vector3();
      for (const it of this.items.values()) if (it.kind === 'hardpoint') it.object.traverse(o => { if (!o.isMesh || o.parent.name === 'pylon' || o.parent.parent?.name === 'pylon') return; found.push([o, at.setFromMatrixPosition(o.matrixWorld).applyMatrix4(home).clone()]); hung.push([o, o.visible]); });
      for (const [o] of found) for (const m of [].concat(o.material)) if (m.transparent && !solid.has(m)) { solid.set(m, [m.opacity, m.depthWrite]); m.transparent = false; m.opacity = 1; m.depthWrite = true; m.needsUpdate = true; }
      const list = places.map(p => { let best = -1, near = 0.6; found.forEach(([, q], i) => { const d = Math.hypot(q.x - p[0], q.y - p[1], q.z - p[2]); if (d < near) { near = d; best = i; } }); return best < 0 ? null : found.splice(best, 1)[0][0]; });
      for (const [o] of found) o.visible = false;   // (a station for drop tanks or a gun pod: nothing hangs there in the app's flight)
      return list;
    };
    // The mouse is the other window's: here it would pick and drag parts of the plane.
    this.lentOut = true; this.gizmo.enabled = false;
    host.prepend(this.canvas);
    return {
      root: this.planeRoot, renderer: this.renderer, canvas: this.canvas, light: this.scene.environment,
      /** The controls' places: driver -> share (motion.js). */
      move: tries => { const doors = +this.tries?.bay || 0; this.tries = { ...tries }; this.applyMotion(); if ((+tries.bay || 0) !== doors) this.turnBayDoors(); for (const [o] of gone) o.visible = false; },
      wheels: down => { for (const o of wheels) o.visible = down; },
      without, loose, stores,
      /** After the plane was put somewhere else: the open cockpit goes with it. */
      placed: () => { this.planeRoot.updateWorldMatrix(true, false); this.cuts.into.value.copy(this.planeRoot.matrixWorld).invert().premultiply(MIRROR); if (off.length) for (const side of [1, -1]) halves[side].set(new THREE.Vector3(-side, 0, 0), 0).applyMatrix4(this.planeRoot.matrixWorld); },
      back: () => {
        whole(); for (const [o, v] of hung) o.visible = v; for (const [m, [opacity, depth]] of solid) { m.transparent = true; m.opacity = opacity; m.depthWrite = depth; m.needsUpdate = true; }
        for (const [o, v] of gone) o.visible = v; for (const o of wheels) o.visible = true; was.parent.add(this.planeRoot); this.planeRoot.position.set(0, 0, 0); this.cuts.into.value.identity(); this.lentOut = false; this.gizmo.enabled = was.gizmo; for (const [m, c, o] of plain) { m.color.setHex(c); m.opacity = o; }
        this.container.prepend(this.canvas); this.renderer.autoClear = true; this.tries = was.tries; this.setShading(was.shading); this.setEditKey(was.editKey); this.setSelection(was.selected, was.active); this.applyMotion(); this.turnBayDoors(); this.applyVisibility();
        this.resizeObserver.observe(this.container); this.resize(); this.loop(); this.requestRender();
      },
    };
  }

  // ---------------------------------------------------------------- theme, ground, sizing

  applyTheme() {
    const c = n => new THREE.Color(css(n) || '#000');
    this.colors = {
      bg: c('--viewport-bg'), grid: c('--line'), major: c('--line-strong'), red: c('--red'), text: c('--text'),
      muted: c('--muted'), blue: c('--blue'), ok: c('--ok'), warn: c('--warn'), panel: c('--panel'),
      redCss: css('--red'), textCss: css('--text'), mutedCss: css('--muted'),
    };
    this.scene.background = this.colors.bg;
    this.rebuildGround(this.extent * 3, this.groundY);
    this.refreshHighlights();
    this.navDirty = true;
    this.cb.onThemeChange?.();
    this.requestRender();
  }

  rebuildGround(size, groundY) {
    clearAndDispose(this.ground);
    const s = Math.max(20, Math.ceil(size / 10) * 10);
    const minor = new THREE.GridHelper(s, s, this.colors.grid, this.colors.grid);
    minor.material.transparent = true; minor.material.opacity = 0.8;
    const major = new THREE.GridHelper(s, s / 5, this.colors.major, this.colors.major);
    major.position.y = 0.002;
    // The centre line along the nose axis (z) in blue, the wing axis (x) in red, like Blender's axis lines.
    const axis = (a, b, color) => new THREE.Line(new THREE.BufferGeometry().setFromPoints([a, b]), new THREE.LineBasicMaterial({ color }));
    const zl = axis(new THREE.Vector3(0, 0.004, -s / 2), new THREE.Vector3(0, 0.004, s / 2), this.colors.blue);
    const xl = axis(new THREE.Vector3(-s / 2, 0.004, 0), new THREE.Vector3(s / 2, 0.004, 0), this.colors.red);
    xl.material.transparent = zl.material.transparent = true; xl.material.opacity = zl.material.opacity = 0.7;
    this.ground.add(minor, major, zl, xl);
    const a = Math.max(0.6, s * 0.02);
    const shape = new THREE.Shape();
    shape.moveTo(0, a * 1.4); shape.lineTo(a, 0); shape.lineTo(a * 0.35, 0); shape.lineTo(a * 0.35, -a); shape.lineTo(-a * 0.35, -a); shape.lineTo(-a * 0.35, 0); shape.lineTo(-a, 0); shape.closePath();
    const arrow = new THREE.Mesh(new THREE.ShapeGeometry(shape), new THREE.MeshBasicMaterial({ color: this.colors.blue, side: THREE.DoubleSide, transparent: true, opacity: 0.8 }));
    arrow.rotation.x = -Math.PI / 2;
    arrow.position.set(0, 0.006, s / 2 - a * 2.2);
    this.ground.add(arrow);
    this.ground.position.y = groundY;
    this.groundY = groundY;
    this.requestRender();
  }

  resize() {
    const w = Math.max(1, this.container.clientWidth), h = Math.max(1, this.container.clientHeight);
    this.renderer.setSize(w, h, false);
    this.size = { w, h };
    this.updateAspects();
    this.requestRender();
  }

  updateAspects() {
    const { w, h } = this.size || { w: 1, h: 1 };
    this.eyeRig.setAspect(EYE_ASPECT);
    if (this.quad) { for (const q of [...this.quadRigs, this.rig]) q.setAspect((w / 2) / (h / 2)); }
    else this.rig.setAspect(w / h);
  }

  /** Viewport rectangles in CSS pixels: [{ x, y, w, h, rig }] (y from the top). */
  viewports() {
    const { w, h } = this.size || { w: 1, h: 1 };
    if (!this.quad) return [{ x: 0, y: 0, w, h, rig: this.rig, main: true }];
    const hw = Math.floor(w / 2), hh = Math.floor(h / 2);
    return [
      { x: 0, y: 0, w: hw, h: hh, rig: this.quadRigs[0] },
      { x: hw, y: 0, w: w - hw, h: hh, rig: this.quadRigs[1] },
      { x: 0, y: hh, w: hw, h: h - hh, rig: this.quadRigs[2] },
      { x: hw, y: hh, w: w - hw, h: h - hh, rig: this.rig, main: true },
    ];
  }

  /** The small picture from the pilot's eye (plane space) in the corner, while the cockpit is worked on; null takes it away. */
  setEyePicture(eye) {
    if (!eye) { if (this.eyePicture) { this.eyePicture = false; this.requestRender(); } return; }
    this.eyeRig.enterCockpit(u2w(eye));
    this.eyePicture = true;
    this.requestRender();
  }

  /** Where that picture lies (CSS pixels from the top left), or null: it isn't drawn when the view is small or is that view already. */
  eyePictureRect() {
    const { w, h } = this.size || { w: 1, h: 1 };
    if (!this.eyePicture || this.quad || this.rig.cockpit || w < 560 || h < 380) return null;
    const pw = Math.round(Math.max(220, Math.min(380, w * 0.3))), ph = Math.round(pw / EYE_ASPECT);
    return { x: 8, y: h - ph - 40, w: pw, h: ph, rig: this.eyeRig };
  }

  viewportAt(clientX, clientY) {
    const rect = this.canvas.getBoundingClientRect();
    const x = clientX - rect.left, y = clientY - rect.top;
    return this.viewports().find(v => x >= v.x && x < v.x + v.w && y >= v.y && y < v.y + v.h) || this.viewports()[0];
  }

  /** The rig the user last worked in (for header view buttons and the transform's view axis). */
  get activeRig() { return this.focusRig && (this.quad || this.focusRig === this.rig) ? this.focusRig : this.rig; }

  setQuad(on) {
    if (on) this.rig.leaveCockpit();
    this.quad = !!on;
    if (this.quad) for (const q of this.quadRigs) { q.target.copy(this.rig.target); q.dist = this.rig.dist; q.sceneSize = this.rig.sceneSize; q.update(); }
    this.focusRig = this.rig;
    this.updateAspects();
    this.cb.onViewChange?.();
    this.requestRender();
  }

  // ---------------------------------------------------------------- rendering

  render() {
    const r = this.renderer;
    const { h: H } = this.size || { h: 1 };
    r.setScissorTest(true);
    // From the pilot's eye the seat marker and the balance markers would be in the way.
    const seat = this.items.get('cockpit:cockpit')?.object;
    const seatShown = seat?.visible, markersShown = this.markers.visible;
    const eye = this.eyePictureRect();
    for (const v of eye ? [...this.viewports(), eye] : this.viewports()) {
      const cam = v.rig.camera;
      r.setViewport(v.x, H - v.y - v.h, v.w, v.h);
      r.setScissor(v.x, H - v.y - v.h, v.w, v.h);
      this.updateReferenceVisibility(v.rig);
      if (seat) seat.visible = seatShown && !v.rig.cockpit;
      this.markers.visible = markersShown && !v.rig.cockpit;
      this.gizmo.camera = this.gizmoRig ? this.gizmoRig.camera : this.activeRig.camera;
      this.gizmo.visible = this.gizmo.enabled && v !== eye;
      r.render(this.scene, cam);
    }
    if (seat) seat.visible = seatShown;
    this.markers.visible = markersShown;
    r.setScissorTest(false);
    this.placeLabels();
    if (this.navDirty || this.navRigView !== this.activeRig.yaw + ':' + this.activeRig.pitch) this.drawNav();
  }

  /** Projects a plane-space point to CSS pixels in a viewport. */
  project(p, vp = this.viewports().find(v => v.main)) {
    const v = u2w(p).project(vp.rig.camera);
    return { x: vp.x + (v.x + 1) / 2 * vp.w, y: vp.y + (1 - v.y) / 2 * vp.h, z: v.z, visible: v.z > -1 && v.z < 1 };
  }

  placeLabels() {
    const vp = this.viewports().find(v => v.main);
    for (const l of this.labels) {
      const s = this.project(l.p, vp);
      l.el.style.display = s.visible ? '' : 'none';
      l.el.style.left = `${s.x}px`; l.el.style.top = `${s.y}px`;
      if (l.over) l.at = s;
    }
    // Words over their own ball make room for each other: the lowest stays put, the rest move up, each with a thin line down to its place.
    const put = [];
    for (const l of this.labels.filter(l => l.over && l.at?.visible).sort((a, b) => b.at.y - a.at.y)) {
      let y = l.at.y - l.h / 2 - 8;
      for (let hit = true; hit;) { hit = false; for (const q of put) if (Math.abs(q.x - l.at.x) < (q.w + l.w) / 2 + 4 && Math.abs(q.y - y) < (q.h + l.h) / 2 + 2) { y = q.y - (q.h + l.h) / 2 - 2.5; hit = true; } }
      put.push({ x: l.at.x, y, w: l.w, h: l.h });
      l.el.style.top = `${y}px`; l.el.style.setProperty('--lead', `${Math.max(0, l.at.y - y - l.h / 2)}px`);
    }
  }

  // ---------------------------------------------------------------- the plane

  setSourceMeshes(meshes) {
    this.sourceMeshes = meshes || [];
    for (const g of this.meshGeoCache.values()) g.dispose();
    this.meshGeoCache.clear();
    this.meshIndexCache.clear();
    this.selfMirrored.clear();
    for (const [, it] of this.items) { this.planeRoot.remove(it.object); this.disposeObject(it.object); }
    this.items.clear();
  }

  /** Rebuilds only the parts whose data changed. */
  setPlane(spec) {
    this.spec = spec;
    this.setCovers(null);
    const paint = spec.paint?.base_color || [0.6, 0.62, 0.64, 1];
    // Every part's colour depends on the plane paint and the palette, so a change to either redraws them.
    const looks = (spec.materials || []).map(m => [m?.id, m?.kind, m?.color, m?.metallic, m?.smoothness, m?.skin, m?.finish, m?.picture, m?.normal_picture, m?.metal_picture, m?.glow_picture]);   // not the names
    const paintKey = paint.join(',') + '|' + (spec.paint?.smoothness ?? 0.3) + '|' + (spec.paint?.metallic ?? 0) + '|' + (spec.paint?.skin || '') + wearOf(spec) + '|' + JSON.stringify(looks) + '|' + (this.livePaint ? 'painting' : (spec.paint_sheet || '') + (spec.paint_relief || '')) + '|' + this.shading.wire + this.shading.xray;
    const wanted = new Map();
    // While a wing is shown folded or swept, what may hang on it is placed again whenever that wing changes.
    const posed = (spec.wings || []).filter(w => +w.fold?.preview > 0 || +w.swing?.preview > 0), pose = posed.length ? JSON.stringify(posed) : '';
    const add = (kind, item, more = '') => {
      const rides = !!pose && ['hardpoint', 'gun', 'light', 'decal'].includes(kind);
      wanted.set(`${kind}:${item.id}`, { kind, item, rides, sig: paintKey + signature(item) + more + (rides ? pose : '') });
    };
    (spec.fuselages || []).forEach(f => add('fuselage', f));
    (spec.shapes || []).forEach(s => add('shape', s));
    // A wing with a model draws only what the model leaves bare (known from the last check).
    (spec.wings || []).forEach(w => add('wing', w, modelsOf(spec, w.id).length ? `model${JSON.stringify(this.bare?.[w.id] || [])}` : ''));
    const again = () => { if (this.spec) this.setPlane(this.spec); };
    (spec.engines || []).forEach(e => add('engine', e, engineLook(e, again) ? '+' : ''));
    (spec.rotors || []).forEach(r => add('rotor', r));
    (spec.gear || []).forEach(g => add('gear', g, modelsOf(spec, g.id).length ? 'model' : ''));
    (spec.hardpoints || []).forEach(h => {
      // Drawn again when its weapon changes shape, and once more when the new shape arrives.
      const m = munitionOf(spec, h);
      add('hardpoint', h, m ? JSON.stringify(m) + (munitionLook(m, again) ? '+' : '') : storeLook(h.original_payload, again) ? '+' : '');
    });
    (spec.guns || []).forEach(g => add('gun', g));
    (spec.instruments || []).forEach(n => add('instrument', n));
    (spec.lights || []).forEach(l => add('light', l));
    (spec.decals || []).forEach(d => add('decal', d));
    (spec.openings || []).forEach(o => add('opening', o));
    (spec.tanks || []).forEach(t => add('tank', t));
    // A plane with glass of its own doesn't get the seat marker's glass bubble: it looked like a second canopy.
    const domed = (spec.shapes || []).some(s => !s.interior && (s.material === 'glass' || materialById(spec, s.material_id)?.kind === 'glass'));
    if (spec.cockpit) add('cockpit', { id: 'cockpit', ...spec.cockpit, domed });

    for (const [key, it] of this.items) {
      if (!wanted.has(key)) { this.planeRoot.remove(it.object); this.disposeObject(it.object); this.items.delete(key); }
    }
    for (const [key, w] of wanted) {
      const cur = this.items.get(key);
      if (cur && cur.sig === w.sig) continue;
      if (cur) { this.planeRoot.remove(cur.object); this.disposeObject(cur.object); }
      const obj = this.buildItem(w.kind, w.item, spec);
      tilePictures(obj);
      if (w.rides) this.rideAlong(obj, spec);
      obj.userData = { kind: w.kind, id: w.item.id, key };
      this.planeRoot.add(obj);
      this.items.set(key, { object: obj, sig: w.sig, kind: w.kind });
    }
    this.applyVisibility();
    this.cutWindows();
    this.applyMotion();
    this.cutOpening();
    this.refreshHighlights();
    this.updateExtent();
    this.setReferences(spec.references || []);
    this.requestRender();
  }

  disposeObject(obj) {
    obj.traverse(o => {
      this.uncut(o);
      if (o.geometry && !o.userData.sharedGeometry) o.geometry.dispose();
      if (o.material && !o.userData.worn) [].concat(o.material).forEach(m => m.dispose());
    });
  }

  updateExtent() {
    const box = new THREE.Box3();
    for (const [key, it] of this.items) if (!this.hidden.has(key)) box.expandByObject(it.object);
    if (box.isEmpty()) { this.bounds = null; return; }
    this.bounds = box;
    const size = box.getSize(new THREE.Vector3());
    const ext = Math.max(size.x, size.y, size.z, 2);
    for (const q of [this.rig, ...this.quadRigs]) q.sceneSize = ext;
    if (Math.abs(ext - this.extent) / this.extent > 0.25) { this.extent = ext; this.rebuildGround(ext * 3, this.groundY); }
  }

  /**
   * A three.js material for a palette entry ({ kind, color [r,g,b,a] 0..1, metallic, smoothness }): paint is solid, glass is
   * see-through (its alpha, at least 0.2), a light colour glows. `shade` lightens (+) or darkens (-) it a little.
   */
  surfaceMaterial(def, shade = 0, skinned = true) {
    const c = def?.color || [0.6, 0.62, 0.64, 1];
    // Colours are stored as the game (and the colour picker) sees them: sRGB.
    const color = new THREE.Color().setRGB(clamp01(c[0]), clamp01(c[1]), clamp01(c[2]), THREE.SRGBColorSpace);
    if (shade) color.offsetHSL(0, 0, shade);
    const style = skinned ? skinOf(this.spec, def) : 'smooth';
    const m = style === 'smooth' ? new THREE.MeshStandardMaterial({ color }) : skinMaterial(color, def, style, wearOf(this.spec), this.anisotropy, () => this.requestRender());
    m.roughness = Math.max(0.06, 1 - clamp01(def?.smoothness ?? 0.3)); m.metalness = clamp01(def?.metallic ?? 0);
    if (def?.kind === 'glass') { m.transparent = true; m.opacity = Math.max(0.2, Math.min(1, c[3] ?? 0.25)); m.depthWrite = false; }
    if (def?.kind === 'light') { m.emissive.copy(color); m.emissiveIntensity = 1; }
    if (hasPictures(def)) {
      m.userData.pictured = true;
      m.map = this.materialTexture(def.picture, true); m.normalMap = this.materialTexture(def.normal_picture, false);
      m.metalnessMap = m.roughnessMap = this.materialTexture(def.metal_picture, false);
      if (def.metal_picture) m.roughness = 1 - clamp01(def.smoothness ?? 0.3);
      if (def.glow_picture) { m.emissiveMap = this.materialTexture(def.glow_picture, true); m.emissive.setRGB(1, 1, 1); }
    }
    m.userData.glass = def?.kind === 'glass';
    m.polygonOffset = true; m.polygonOffsetFactor = 1; m.polygonOffsetUnits = 1;
    return this.shade(m);
  }

  shade(m) {
    m.wireframe = this.shading.wire;
    if (this.shading.xray) { m.transparent = true; m.opacity = Math.min(m.opacity ?? 1, 0.32); m.depthWrite = false; }
    m.userData.baseOpacity = m.opacity;
    // Its own glow, which the selection highlight adds to (kept as an array so material.clone() copies it).
    if (m.emissive) m.userData.baseEmissive = m.emissive.toArray();
    return m;
  }

  buildItem(kind, item, spec) {
    const g = new THREE.Group();
    const paint = paintOf(spec);
    // One three.js material per palette entry (and shade) in this part.
    const mats = new Map();
    const look = (def, shade = 0) => {
      const k = `${JSON.stringify(def)}|${shade}`;
      if (!mats.has(k)) mats.set(k, this.surfaceMaterial(def, shade));
      return mats.get(k);
    };
    const std = (o) => this.shade(new THREE.MeshStandardMaterial(o));
    const twin = (obj, pos, mirror, tol = CENTRE_TOL) => {
      g.add(obj);
      if (mirror && Math.abs(pos?.[0] || 0) > tol) {
        const m = new THREE.Group();
        m.scale.x = -1;
        const c = obj.clone();
        c.traverse(o => { if (o.isMesh) { o.userData.sharedGeometry = true; o.material = Array.isArray(o.material) ? o.material.map(x => x.clone()) : o.material.clone(); } });
        m.add(c);
        g.add(m);
        return c;
      }
      return null;
    };
    // A twin with a place of its own on the paint sheet shows its own paint.
    const ownPaint = (copy, part) => {
      const a = part?.paint_area;
      copy?.traverse(o => {
        if (!o.userData.paintLayer) return;
        o.raycast = () => {};
        if (!isArea(a?.left) || !isArea(a.right)) return;
        o.geometry = o.geometry.clone();
        o.userData.sharedGeometry = false;
        o.geometry.setAttribute('uv', new THREE.BufferAttribute(Float32Array.from(movedUv(o.geometry.attributes.uv.array, a.right, a.left)), 2));
      });
    };
    switch (kind) {
      case 'fuselage': {
        if (item.kind === 'mesh') {
          const src = this.sourceMeshes[item.mesh_index];
          if (!src) return g;
          let geo = this.meshGeoCache.get(item.mesh_index);
          if (!geo) {
            geo = new THREE.BufferGeometry();
            geo.setAttribute('position', new THREE.Float32BufferAttribute(src.vertices, 3));
            // Triangles sorted by material slot, one draw group per slot, so each slot can have its own colour.
            const tris = src.triangles || [], nt = Math.floor(tris.length / 3);
            const tm = Array.isArray(src.triangle_materials) && src.triangle_materials.length >= nt ? src.triangle_materials : null;
            const slotOf = t => Math.max(0, Math.min(1023, tm[t] | 0));
            let slots = 1;
            if (tm) for (let t = 0; t < nt; t++) slots = Math.max(slots, slotOf(t) + 1);
            const index = new Uint32Array(nt * 3);
            if (tm && slots > 1) {
              const counts = new Array(slots).fill(0);
              for (let t = 0; t < nt; t++) counts[slotOf(t)]++;
              const start = [];
              let at = 0;
              for (let s = 0; s < slots; s++) { start[s] = at; if (counts[s]) geo.addGroup(at * 3, counts[s] * 3, s); at += counts[s]; }
              const next = [...start];
              for (let t = 0; t < nt; t++) { const s = slotOf(t), o = next[s]++ * 3; index[o] = tris[t * 3]; index[o + 1] = tris[t * 3 + 1]; index[o + 2] = tris[t * 3 + 2]; }
            } else {
              index.set(tris.slice(0, nt * 3));
              geo.addGroup(0, nt * 3, 0);
            }
            geo.setIndex(new THREE.BufferAttribute(index, 1));
            const slot = new Uint16Array(nt);
            for (const { start, count, materialIndex } of geo.groups) slot.fill(materialIndex, start / 3, (start + count) / 3);
            this.meshIndexCache.set(item.mesh_index, { index, slot });
            geo.userData.slots = slots;
            geo.userData.hasSlots = !!tm;
            const on = Array.isArray(src.picture_uvs) && src.picture_uvs.length === src.vertices.length / 3 * 2 ? src.picture_uvs : null;
            geo = skinGeometry(geo, { pictures: on && Float32Array.from({ length: index.length * 2 }, (_, i) => on[index[i >> 1] * 2 + (i & 1)]), plain: src.role === 'interior' || sizeOf(src.vertices) < PLAIN_BELOW_M });
            geo.computeBoundingSphere();
            this.meshGeoCache.set(item.mesh_index, geo);
          }
          // A chosen material replaces the paint slots; glass stays glass (a body without slots takes it all over).
          const chosen = materialById(spec, item.material_id);
          const list = Array.from({ length: geo.userData.slots }, (_, s) => look(chosen && !geo.userData.hasSlots ? chosen : slotMaterial(spec, src, s, chosen)));
          const mesh = new THREE.Mesh(geo, list);
          mesh.userData.sharedGeometry = true;
          mesh.userData.skins = list.map((_, s) => (chosen && !geo.userData.hasSlots ? chosen : slotMaterial(spec, src, s, chosen)));
          mesh.matrixAutoUpdate = false;
          mesh.matrix.fromArray(fuselageTransform(item, src).matrix);
          const solid = this.meshIndexCache.get(item.mesh_index), own = Array.isArray(src.uvs) && src.uvs.length === src.vertices.length / 3 * 2 ? src.uvs : null;
          const bare = t => { const s = Array.isArray(src.triangle_materials) ? solid.slot[t] : 0; const k = slotMaterial(spec, src, s, chosen)?.kind; return !!k && k !== 'paint'; };
          const uv = !this.painted(spec) ? null : own ? Float32Array.from({ length: solid.index.length * 2 }, (_, i) => own[solid.index[i >> 1] * 2 + (i & 1)])
            : isArea(item.paint_area?.right) ? boxUv(src.vertices, solid.index, null, item.paint_area.right, bare) : null;
          const painted = this.paintLayer(geo, uv, spec, slotMaterial(spec, src, 0, chosen));
          if (painted) mesh.add(painted);
          if (!this.selfMirrored.has(item.mesh_index)) this.selfMirrored.set(item.mesh_index, isSelfMirrored(src.vertices));
          const sym = this.selfMirrored.get(item.mesh_index);
          if (item.tilts) { mesh.userData.tilts = [(item.position || [0, 0, 0])[0], (item.position || [0, 0, 0])[2]]; mesh.userData.still = mesh.matrix.toArray(); }
          else if (item.motion) mesh.userData.rest = mesh.matrix.toArray();
          const moved = Math.abs((item.position || [0])[0]) > 1e-3 || (item.rotation_deg || []).some(v => Math.abs(+v || 0) > 1e-6);
          ownPaint(twin(mesh, sym ? [moved ? 1 : 0, 0, 0] : [1, 0, 0], item.mirror, sym ? 1e-3 : 0), own ? null : item);
        } else {
          const { positions, indices, duct } = loft(item);
          if (!indices.length) return g;
          let geo = new THREE.BufferGeometry();
          geo.setAttribute('position', new THREE.BufferAttribute(positions, 3));
          geo.setIndex(new THREE.BufferAttribute(indices.slice(0, duct), 1));
          geo = skinGeometry(geo, { plain: !!item.interior || sizeOf(positions) < PLAIN_BELOW_M });
          const pos = item.position || [0, 0, 0], def = materialById(spec, item.material_id) || paint;
          const mesh = new THREE.Mesh(geo, look(def));
          mesh.userData.skins = [def];
          const painted = this.painted(spec) ? this.paintLayer(geo, loftPaint(item), spec, def) : null;
          if (painted) mesh.add(painted);
          if (duct < indices.length) {
            const inner = new THREE.BufferGeometry();
            inner.setAttribute('position', new THREE.BufferAttribute(positions, 3));
            inner.setIndex(new THREE.BufferAttribute(indices.slice(duct), 1));
            const lining = new THREE.Mesh(skinGeometry(inner, { plain: true }), look(DUCT));
            lining.userData.skins = [DUCT];
            mesh.add(lining);
          }
          if (item.tilts) { const zs = (item.rings || []).map(r => +r.z || 0); mesh.userData.tilts = [pos[0], (+pos[2] || 0) + (Math.min(...zs) + Math.max(...zs)) / 2]; }
          // Near the centre line its shape decides, as in the game: one drawn to one side, or turned, has a twin.
          let sided = Math.abs(+pos[0] || 0) > CENTRE_TOL;
          if (item.mirror && !sided) {
            const v = new THREE.Vector3(), at = new Float32Array(positions.length), o = +pos[0] || 0;
            mesh.updateMatrix();
            for (let i = 0; i + 2 < positions.length; i += 3) { v.fromArray(positions, i).applyMatrix4(mesh.matrix); at[i] = v.x - o; at[i + 1] = v.y; at[i + 2] = v.z; }
            sided = !isSelfMirrored(at);
          }
          ownPaint(twin(mesh, [sided ? 1 : 0, 0, 0], item.mirror), item);
        }
        break;
      }
      case 'shape': {
        const m = shapeMesh(item);
        if (!m.indices.length) return g;
        const t = shapeTransform(item);
        const placed = []; for (let i = 0; i < m.positions.length; i += 3) placed.push(...t.toPlane([m.positions[i], m.positions[i + 1], m.positions[i + 2]]));
        let geo = new THREE.BufferGeometry();
        geo.setAttribute('position', new THREE.BufferAttribute(m.positions, 3));
        geo.setIndex(new THREE.BufferAttribute(m.indices, 1));
        // One material for the part, or one draw group for each of the materials its faces have.
        for (const p of m.groups || []) geo.addGroup(p.start, p.count, p.slot);
        geo = skinGeometry(geo, { toPlane: t.toPlane, plain: !!item.interior || sizeOf(placed) < PLAIN_BELOW_M, pictures: m.pictures });
        const defs = m.groups ? item.material_ids.map(id => materialById(spec, id) || paint) : [shapeMaterial(spec, item)], def = defs[m.groups?.[0].slot || 0];
        const mesh = new THREE.Mesh(geo, m.groups ? defs.map(d => look(d)) : look(def));
        mesh.userData.skins = defs;
        // (where some faces wear the plane's paint and others a material of their own, the sheet lies on the first only)
        const mixed = m.groups && item.material_ids.some(id => id == null);
        const bare = m.groups && (i => { const slot = m.groups.find(p => i * 3 < p.start + p.count).slot, d = defs[slot]; return item.material_ids[slot] != null && (mixed || !!d.kind && d.kind !== 'paint'); });
        const painted = this.painted(spec) && isArea(item.paint_area?.right) ? this.paintLayer(geo, boxUv(m.positions, m.indices, item.scale, item.paint_area.right, bare), spec, def) : null;
        if (painted) mesh.add(painted);
        mesh.matrixAutoUpdate = false;
        mesh.matrix.fromArray(t.matrix);
        mesh.userData.rest = t.matrix;
        let twinNeeded = !!item.mirror;
        if (twinNeeded) twinNeeded = !isSelfMirrored(placed);
        ownPaint(twin(mesh, [twinNeeded ? 1 : 0, 0, 0], twinNeeded, 0.5), item);
        break;
      }
      case 'wing': {
        // Panels in the wing's material (or, kept from a converted plane, each panel's own); a surface in its own
        // material or else its panel's. The shapes are the game's (wingshape.js): a real wing section with hinge gaps.
        const panels = buildWing(item), shapes = wingShapes(panels);
        const wingDef = materialById(spec, item.material_id);
        const fixed = item.kind === 'panels';
        const parts = new Map();   // material json -> { def, meshes }
        let tilting = null, hinge = null;   // the panel at hand tilts up with the propellers: [out, forward]; the control surface (or whole panel) at hand turns
        const painting = new Map();   // the same, for the paint: [mesh, its places on the paint sheet]
        const into = (def, m, paint) => {
          const moves = (tilting ? 'tilts' : '') + (hinge ? JSON.stringify([hinge.a, hinge.b]) : '');
          const put = (map, k, more, x) => { if (!map.has(k)) map.set(k, { ...more, list: [], tilting, hinge }); map.get(k).list.push(x); };
          put(parts, JSON.stringify(def) + moves, { def }, m);
          if (paint) put(painting, moves, {}, [m, paint]);
        };
        // With a model as its look, only the strips the model doesn't have are drawn, and the outline while it is selected.
        const worn = modelsOf(spec, item.id).length > 0, bare = new Set((this.bare?.[item.id] || []).map(String));
        const mean = (...p) => [0, 1, 2].map(i => p.reduce((s, q) => s + q[i], 0) / p.length);
        const turns = (p, back, inputs, travel) => ({ a: vec.lerp(p.root_leading, p.root_trailing, back), b: vec.lerp(p.tip_leading, p.tip_trailing, back), mid: mean(p.root_leading, p.root_trailing, p.tip_leading, p.tip_trailing), inputs, travel });
        panels.forEach((p, i) => {
          const pDef = wingDef || (fixed ? materialAt(spec, p.material) : null) || paint;
          tilting = p.tilts ? [(p.root_leading[0] + p.tip_leading[0]) / 2, (p.root_leading[2] + p.root_trailing[2]) / 2] : null;
          const whole = (p.inputs || []).length > 0, all = whole ? turns(p, 0.25, p.inputs, Math.max(Math.abs(+p.min_deg || 0), Math.abs(+p.max_deg || 0))) : null;
          hinge = all;
          if (!worn || bare.has(`${i},-1`)) into(pDef, shapes[i].panel(), p.paint);
          for (const [si, s] of (p.surfaces || []).entries()) {
            if (worn && !bare.has(`${i},${si}`)) continue;
            const sDef = (fixed ? materialAt(spec, s.material) : materialById(spec, s.material_id)) || pDef;
            const moves = !whole && s.role !== 'fixed' && (s.inputs || []).length > 0;
            hinge = moves ? turns(s, s.edge === 'leading' ? 1 : 0, s.inputs, Math.max(Math.abs(+s.min_deg || 0), Math.abs(+s.max_deg || 0))) : all;
            into(sDef, shapes[i].surface(s, moves), s.paint);
          }
        });
        for (const { def, list, tilting: at, hinge: h } of parts.values()) {
          const m = new THREE.Mesh(joined(list), look(def));
          if (at) m.userData.tilts = at;
          if (h) m.userData.hinge = h;
          g.add(m);
        }
        for (const { list, tilting: at, hinge: h } of painting.values()) {
          const painted = this.wingPaint(list, spec, wingDef || (fixed ? materialAt(spec, panels[0]?.material) : null) || paint);
          if (!painted) continue;
          if (at) painted.userData.tilts = at;
          if (h) painted.userData.hinge = h;
          g.add(painted);
        }
        if (worn) g.add(this.wingOutline(panels));
        break;
      }
      case 'engine': {
        const pos = item.position || [0, 0, 0];
        const e = new THREE.Group(), look = engineLook(item);   // plain stand-ins until its shape is here
        const prop = item.variant ? item.variant === 'piston' || item.variant === 'turboprop' || item.variant === 'electric' : item.type === 'prop';
        if (prop) {
          const d = Math.max(0.3, +item.prop_diameter_m || 2);
          const disc = new THREE.Mesh(new THREE.CylinderGeometry(d / 2, d / 2, 0.04, 40), std({ color: PART_COLORS.prop, transparent: true, opacity: 0.35, roughness: 0.5 }));
          disc.rotation.x = Math.PI / 2;
          const spinner = new THREE.Mesh(new THREE.ConeGeometry(d * 0.09, d * 0.22, 24), std({ color: PART_COLORS.engine, roughness: 0.4, metalness: 0.4 }));
          spinner.rotation.x = Math.PI / 2;
          spinner.position.z = d * 0.1;
          const blades = new THREE.Mesh(new THREE.BoxGeometry(d * 0.96, d * 0.07, 0.03), std({ color: PART_COLORS.prop, roughness: 0.6 }));
          disc.material.opacity = look ? 0.12 : 0.35; disc.userData.disc = true;
          e.add(disc, ...(look ? [] : [spinner, blades]));
        } else {
          const d = Math.max(0.2, +item.diameter_m || 0.9);
          const L = Math.max(1.2, d * 3);
          const can = new THREE.Mesh(new THREE.CylinderGeometry(d / 2, d * 0.42, L, 32, 1, true), std({ color: PART_COLORS.engine, roughness: 0.45, metalness: 0.5, side: THREE.DoubleSide }));
          can.rotation.x = Math.PI / 2;
          const face = new THREE.Mesh(new THREE.CircleGeometry(d / 2, 32), std({ color: 0x111113, roughness: 0.8 }));
          face.position.z = L / 2;
          const ab = item.sizing === 'designed' ? !!item.afterburner : (+item.afterburner_kn || 0) > (+item.thrust_kn || 0);
          const nozzle = new THREE.Mesh(new THREE.CircleGeometry(d * 0.42, 32), std({ color: ab ? 0xc0582a : 0x2a2d31, roughness: 0.6 }));
          nozzle.position.z = -L / 2;
          nozzle.rotation.y = Math.PI;
          if (!look) e.add(can, face, nozzle);
        }
        if (look) {
          const mats = solidMaterials(look.materials).map(m => this.shade(m));
          look.parts.forEach((part, i) => { const m = new THREE.Mesh(part, mats); m.userData.sharedGeometry = true; if (look.names?.[i] && look.names[i] !== 'engine') { m.userData.turns = look.names[i]; m.userData.blades = look.blades; } e.add(m); });
        }
        e.position.set(pos[0], pos[1], pos[2]);
        if (prop && item.hover) e.userData.tilts = [pos[0], pos[2]];
        twin(e, pos, item.mirror);
        break;
      }
      case 'rotor': {
        // The mast with its swash plate, the head and the blades (RotorMesh, the same shape as in pictures and exported models); a NOTAR tail as a slot on the boom.
        const pos = item.position || [0, 0, 0], role = item.role || 'main', ro = new THREE.Group();
        if (role === 'notar') {
          ro.add(new THREE.Mesh(new THREE.BoxGeometry(0.06, 0.18, Math.max(0.6, (+item.radius_m || 0.4) * 2.5)), std({ color: 0x15171a, roughness: 0.8 })));
          ro.quaternion.setFromUnitVectors(new THREE.Vector3(0, 1, 0), new THREE.Vector3(item.push_left ? -1 : 1, 0, 0));
        } else { ro.name = 'rotor-shape'; this.fitRotor(ro, item); }
        ro.position.set(pos[0], pos[1], pos[2]);
        g.add(ro);
        break;
      }
      case 'gear': if (modelsOf(spec, item.id).length) break;   // (its model is drawn as the shape it is)
        if (item.kind === 'skid') {
        // A skid: a tube along the plane on two legs, which lean in to the belly once the plane has been worked out.
        const pos = item.position || [0, 0, 0];
        const legs = Math.max(0.05, +item.strut_length || 0.4), r = Math.max(0.02, +item.wheel_radius || 0.05), L = Math.max(0.5, +item.skid_length_m || 2.5);
        const sk = new THREE.Group();
        const tube = new THREE.Mesh(new THREE.CapsuleGeometry(r, L, 4, 12), std({ color: PART_COLORS.gear, roughness: 0.45, metalness: 0.6 }));
        tube.rotation.x = Math.PI / 2;
        tube.position.y = -legs;
        sk.add(tube);
        const held = new THREE.Group(); held.name = 'skid-legs';
        this.fitSkidLegs(held, item);
        sk.add(held);
        sk.position.set(pos[0], pos[1], pos[2]);
        twin(sk, pos, item.mirror);
        break;
      } else {
        const pos = item.position || [0, 0, 0];
        const strut = Math.max(0.05, +item.strut_length || 0.5), r = Math.max(0.05, +item.wheel_radius || 0.3);
        const gg = new THREE.Group();
        const leg = this.wheelLeg(item, strut, r);
        const held = new THREE.Group(); held.name = 'leg-strut';
        this.fitStrut(held, item);
        const fold = new THREE.Group(); fold.name = 'leg-fold';
        fold.add(leg, held);
        gg.add(fold);
        gg.position.set(pos[0], pos[1], pos[2]);
        twin(gg, pos, item.mirror);
        break;
      }
      case 'hardpoint': {
        const pos = item.position || [0, 0, 0];
        const h = new THREE.Group();
        const pylon = new THREE.Group(); pylon.name = 'pylon';
        this.fitPylon(pylon, item);
        const own = munitionOf(spec, item), look = own ? munitionLook(own) : storeLook(item.original_payload);
        if (look) {
          const body = new THREE.Mesh(look.geometry, solidMaterials(look.materials, { transparent: !!item.internal, opacity: item.internal ? 0.55 : 1 }).map(m => this.shade(m)));
          body.userData.sharedGeometry = true;
          body.position.y = -0.09 - (+(own || look).diameter_m || 0.15) / 2;
          h.add(pylon, body);
        }
        const store = new THREE.Mesh(new THREE.CapsuleGeometry(0.1, 1.5, 4, 12), std({ color: PART_COLORS.hardpoint, transparent: true, opacity: item.internal ? 0.25 : 0.45, roughness: 0.6 }));
        store.rotation.x = Math.PI / 2;
        store.position.y = -0.2;
        if (!look) h.add(pylon, store);
        const q = item.rotation || [0, 0, 0, 1];
        h.quaternion.set(q[0], q[1], q[2], q[3]);
        h.position.set(pos[0], pos[1], pos[2]);
        twin(h, pos, item.mirror);
        break;
      }
      case 'gun': {
        const pos = item.position || [0, 0, 0];
        const dir = new THREE.Vector3(...(item.direction || [0, 0, 1])).normalize();
        // (a turret picked from the game's list has the calibre in its name; otherwise the gun's own counts)
        const cal = ((item.turret && parseFloat(/(\d+(\.\d+)?)mm/.exec(item.turret)?.[1])) || Math.max(5, +item.caliber_mm || 20)) / 1000;
        if (item.turret) {
          const lift = this.turretLift(item), t = turretGun(cal, dir, pos[1] + lift < (spec.cockpit?.position?.[1] ?? 0.2), std);
          t.position.set(pos[0], pos[1] + lift, pos[2]); t.name = 'turret'; t.userData.lift = lift;
          twin(t, pos, item.mirror);
          break;
        }
        const len = 1.2 + cal * 20;
        const barrel = new THREE.Mesh(new THREE.CylinderGeometry(cal * 1.6, cal * 1.6, len, 12), std({ color: PART_COLORS.gun, roughness: 0.4, metalness: 0.6 }));
        barrel.quaternion.setFromUnitVectors(new THREE.Vector3(0, 1, 0), dir);
        barrel.position.set(pos[0], pos[1], pos[2]).add(dir.clone().multiplyScalar(len / 2));
        twin(barrel, pos, item.mirror);
        break;
      }
      case 'cockpit': {
        const pos = item.position || [0, 0, 0];
        const c = new THREE.Mesh(new THREE.SphereGeometry(1, 32, 16, 0, Math.PI * 2, 0, Math.PI / 2),
          std({ color: PART_COLORS.glass, transparent: true, opacity: 0.55, roughness: 0.1, metalness: 0.3 }));
        c.scale.set(0.42, 0.42, 1.0);
        c.position.set(pos[0], pos[1], pos[2]);
        if (!item.domed) g.add(c);
        // The pilot's eye: a small ball with a cone showing the way it looks (forward), joined to the seat by a line.
        const eye = eyeOf(item);
        const ball = new THREE.Mesh(new THREE.SphereGeometry(0.06, 16, 12), std({ color: 0xf2f2ee, roughness: 0.4 }));
        ball.position.set(eye[0], eye[1], eye[2]);
        const aim = new THREE.Mesh(new THREE.ConeGeometry(0.045, 0.16, 16), std({ color: this.colors.blue, roughness: 0.5, transparent: true, opacity: 0.8 }));
        aim.rotation.x = Math.PI / 2;     // the cone's tip (+y) points forward (+z)
        aim.position.set(eye[0], eye[1], eye[2] + 0.15);
        const stalk = new THREE.Line(new THREE.BufferGeometry().setFromPoints([new THREE.Vector3(...pos), new THREE.Vector3(...eye)]),
          new THREE.LineBasicMaterial({ color: this.colors.muted, transparent: true, opacity: 0.7 }));
        g.add(ball, aim, stalk);
        break;
      }
      case 'tank': {
        // The tank itself hides under the skin; its edges show through it.
        const [w, h, l] = tankSize(item), pos = item.position || [0, 0, 0], t = new THREE.Group(), box = new THREE.BoxGeometry(w, h, l);
        const lines = new THREE.LineSegments(new THREE.EdgesGeometry(box), new THREE.LineBasicMaterial({ color: PART_COLORS.gun, transparent: true, opacity: 0.75, depthTest: false }));
        lines.renderOrder = 5; lines.raycast = () => {};
        t.add(new THREE.Mesh(box, std({ color: PART_COLORS.gun, transparent: true, opacity: 0.3, roughness: 0.6 })), lines);
        t.position.set(pos[0], pos[1], pos[2]); twin(t, pos, item.mirror);
        break;
      }
      case 'opening': break;         // drawn by cutWindows, with the skin it is cut out of
      case 'instrument': twin(this.buildInstrument(item, std, spec), item.position, item.mirror); break;
      case 'decal': {
        // A flat picture just off the skin (the game wraps it onto the skin's curves); see-through where the PNG is.
        const tex = this.decalTexture(item.image);
        const mat = new THREE.MeshBasicMaterial({ map: tex, transparent: true, alphaTest: 0.05, opacity: Math.max(0.05, Math.min(1, item.opacity ?? 1)),
          side: THREE.DoubleSide, depthWrite: false, polygonOffset: true, polygonOffsetFactor: -4 });
        const w = Math.max(0.02, +item.width_m || 1) / 2, h = Math.max(0.02, +item.height_m || 1) / 2;
        for (const f of decalFrames(item)) {
          const at = (sx, sy) => vec.add(vec.add(vec.add(f.pos, vec.mul(f.right, sx * w)), vec.mul(f.up, sy * h)), vec.mul(f.n, 0.01));
          const pts = [at(-1, -1), at(1, -1), at(1, 1), at(-1, 1)];
          const u0 = f.flip ? 1 : 0, u1 = f.flip ? 0 : 1;
          const geo = new THREE.BufferGeometry();
          geo.setAttribute('position', new THREE.Float32BufferAttribute(pts.flat(), 3));
          geo.setAttribute('uv', new THREE.Float32BufferAttribute([u0, 0, u1, 0, u1, 1, u0, 1], 2));
          geo.setIndex([0, 1, 2, 0, 2, 3]);
          g.add(new THREE.Mesh(geo, mat));
        }
        break;
      }
      case 'light': {
        const lamp = this.buildLight(item, item.color, std);
        g.add(lamp);
        // The twin on the other side; a navigation light's twin swaps red and green (as the game does).
        if (item.mirror && Math.abs((item.position || [0])[0]) > CENTRE_TOL) {
          const c = [...(item.color || [1, 1, 1, 1])];
          if (item.kind === 'nav') [c[0], c[1]] = [c[1], c[0]];
          const m = new THREE.Group();
          m.scale.x = -1;
          m.add(this.buildLight(item, c, std));
          g.add(m);
        }
        break;
      }
    }
    return g;
  }

  /** Every painted layer drawn now. */
  paintLayers() { const out = []; this.planeRoot.traverse(o => { if (o.userData.paintLayer) out.push(o); }); return out; }

  /** Whether the plane is painted (or being painted: `livePaint` is then the sheet the brush works on). */
  painted(spec) { return !!(this.livePaint || spec.paint_sheet); }

  /**
   * What is painted on a part, a hair outside its skin. `geo` is the part's skin (skinGeometry's corners, in the order of its
   * triangles) and `uv` the place of each corner on the paint sheet; corners at -1 are bare.
   */
  paintLayer(geo, uv, spec, def) {
    if (!uv || !this.painted(spec)) return null;
    const p = geo.attributes.position, n = geo.attributes.normal, skin = geo.attributes.uv, tris = [];
    for (let t = 0; t < p.count / 3; t++) if (uv[t * 6] >= 0 && uv[t * 6 + 2] >= 0 && uv[t * 6 + 4] >= 0) tris.push(t);
    if (!tris.length) return null;
    const pos = new Float32Array(tris.length * 9), nor = new Float32Array(tris.length * 9), at = new Float32Array(tris.length * 6), lines = new Float32Array(tris.length * 6);
    tris.forEach((t, o) => {
      for (let c = 0; c < 3; c++) {
        const i = t * 3 + c, j = o * 3 + c;
        for (let q = 0; q < 3; q++) { nor[j * 3 + q] = n.array[i * 3 + q]; pos[j * 3 + q] = p.array[i * 3 + q] + n.array[i * 3 + q] * PAINT_LIFT; }
        for (let q = 0; q < 2; q++) { at[j * 2 + q] = uv[i * 2 + q]; lines[j * 2 + q] = skin.array[i * 2 + q]; }
      }
    });
    return this.paintMesh(pos, nor, at, lines, spec, def);
  }

  /** What is painted on wing pieces: [skin, its places on the sheet] each (their ends take the colour of the edge they touch). */
  /** What a wing with a model flies with: its edges and its hinges, drawn over the model while the wing or its model is selected. */
  wingOutline(panels) {
    const pts = [], quad = q => { for (const [a, b] of [[0, 1], [1, 2], [2, 3], [3, 0]]) pts.push(...q[a], ...q[b]); };
    for (const p of panels) {
      quad([p.root_leading, p.tip_leading, p.tip_trailing, p.root_trailing]);
      for (const s of p.surfaces || []) if (s.role !== 'fixed') quad([s.root_leading, s.tip_leading, s.tip_trailing, s.root_trailing]);
    }
    const geo = new THREE.BufferGeometry();
    geo.setAttribute('position', new THREE.BufferAttribute(new Float32Array(pts), 3));
    const lines = new THREE.LineSegments(geo, new THREE.LineBasicMaterial({ color: this.colors?.blue || 0x5b9be6, depthTest: false, transparent: true, opacity: 0.9 }));
    lines.renderOrder = 27; lines.visible = false; lines.userData.outline = true; lines.raycast = () => {};
    return lines;
  }

  /**
   * The models of wings cut up as the game has them (/api/builder/covers), shown in the place of the shapes while the controls are tried.
   * null: the shapes themselves again.
   */
  setCovers(pieces) {
    if (this.covers) { this.planeRoot.remove(this.covers); this.disposeObject(this.covers); this.covers = null; if (!pieces) this.applyVisibility(); }
    if (!pieces?.length) return;
    const g = new THREE.Group(), paint = paintOf(this.spec), floats = b => new Float32Array(Uint8Array.from(atob(b), c => c.charCodeAt(0)).buffer);
    for (const p of pieces) {
      let geo = new THREE.BufferGeometry();
      geo.setAttribute('position', new THREE.BufferAttribute(floats(p.positions), 3));
      p.groups.forEach((x, i) => geo.addGroup(x.start, x.count, i));
      geo = skinGeometry(geo, { pictures: p.pictures ? floats(p.pictures) : null });
      const m = new THREE.Mesh(geo, p.groups.map(x => this.surfaceMaterial(materialAt(this.spec, x.material) || paint, 0)));
      if (p.hinge) {
        geo.computeBoundingBox();
        m.userData.hinge = { a: p.hinge[0], b: p.hinge[1], mid: geo.boundingBox.getCenter(new THREE.Vector3()).toArray(), inputs: p.inputs || [], travel: p.travel || 0 };
      }
      g.add(m);
    }
    this.covers = g;
    this.planeRoot.add(g);
    this.applyVisibility(); this.applyMotion(); this.requestRender();
  }

  wingPaint(pieces, spec, def) {
    if (!this.painted(spec) || !pieces.length) return null;
    const pos = [], normals = [], uvs = [], lines = [];
    for (const [m, paint] of pieces)
      for (let i = 0; i + 2 < m.indices.length; i += 3) {
        const side = m.places[m.indices[i] * 3 + 2], r = side === END ? paint.top || paint.under : side > 0 ? paint.top : side < 0 ? paint.under : null;
        if (!r) continue;
        for (let k = 0; k < 3; k++) {
          const c = m.indices[i + k];
          for (let q = 0; q < 3; q++) { pos.push(m.positions[c * 3 + q] + m.normals[c * 3 + q] * PAINT_LIFT); normals.push(m.normals[c * 3 + q]); }
          uvs.push(r[0] + (r[2] - r[0]) * m.places[c * 3], r[1] + (r[3] - r[1]) * m.places[c * 3 + 1]);
          lines.push(m.uvs[c * 2], m.uvs[c * 2 + 1]);
        }
      }
    return pos.length ? this.paintMesh(new Float32Array(pos), new Float32Array(normals), new Float32Array(uvs), new Float32Array(lines), spec, def) : null;
  }

  paintMesh(pos, normals, uvs, lines, spec, def) {
    const geo = new THREE.BufferGeometry();
    geo.setAttribute('position', new THREE.BufferAttribute(pos, 3));
    geo.setAttribute('normal', new THREE.BufferAttribute(normals, 3));
    geo.setAttribute('uv', new THREE.BufferAttribute(uvs, 2));
    geo.setAttribute('uv1', new THREE.BufferAttribute(lines, 2));
    const sheet = this.livePaint || this.decalTexture(spec.paint_sheet), base = paintOf(spec);
    const relief = this.livePaint ? this.liveRelief : this.decalTexture(spec.paint_relief, false);
    if (!this.livePaint) for (const t of [sheet, relief]) if (t) t.anisotropy = this.anisotropy;
    const m = new THREE.Mesh(geo, this.shade(new PaintMaterial({
      sheet, relief, style: skinOf(spec, def || base), wear: wearOf(spec), anisotropy: this.anisotropy, done: () => this.requestRender(),
      alphaTest: this.shading.xray ? 0.15 : 0.5, roughness: 1 - clamp01(base.smoothness ?? 0.3), polygonOffset: true, polygonOffsetFactor: -1, polygonOffsetUnits: -2,
    })));
    m.raycast = () => {};        // clicks go to the part under it
    m.userData.paintLayer = true;
    m.userData.under = (def || base).color;
    return m;
  }

  /** A decal picture's texture (cached by name; the view redraws when it arrives). `colour`: it shows colours, not numbers. */
  decalTexture(image, colour = true) {
    this.decalTextures ??= new Map();
    if (!image) return null;
    let t = this.decalTextures.get(image);
    if (!t) {
      let done;
      const ready = new Promise(r => { done = r; });
      const kept = this.pictures.get(image)?.file, url = kept ? URL.createObjectURL(kept) : `/api/references/${encodeURIComponent(image)}`;
      const end = () => { if (kept) URL.revokeObjectURL(url); done(); };
      t = new THREE.TextureLoader().load(url, () => { this.requestRender(); end(); }, undefined, end);
      t.userData.ready = ready;
      if (colour) t.colorSpace = THREE.SRGBColorSpace;
      this.decalTextures.set(image, t);
    }
    return t;
  }

  /** One of a material's own pictures (laid on by the parts' second set of places, repeating past its edges), or null. `colour`: it shows colours, not numbers. */
  materialTexture(image, colour) {
    if (!image) return null;
    this.materialTextures ??= new Map();
    const key = `${image}|${colour}`;
    let t = this.materialTextures.get(key);
    if (!t) {
      const kept = this.pictures.get(image)?.file, url = kept ? URL.createObjectURL(kept) : `/api/references/${encodeURIComponent(image)}`;
      const end = () => { if (kept) URL.revokeObjectURL(url); this.requestRender(); };
      t = new THREE.TextureLoader().load(url, end, undefined, end);
      t.wrapS = t.wrapT = THREE.RepeatWrapping; t.channel = 1; t.anisotropy = this.anisotropy;
      if (colour) t.colorSpace = THREE.SRGBColorSpace;
      this.materialTextures.set(key, t);
    }
    return t;
  }

  /** Pictures made here (the painted sheet after each stroke), kept in the page: name -> { file, stored }. The newest 140. */
  keepPicture(name, file) {
    const old = this.pictures.get(name);
    this.pictures.delete(name);
    this.pictures.set(name, old || { file, stored: false });
    for (const k of this.pictures.keys()) { if (this.pictures.size <= 140) break; this.pictures.delete(k); }
  }

  /** A point of the plane on the screen: { x, y } as a mouse event gives them. */
  clientOf(p) { const r = this.canvas.getBoundingClientRect(), v = this.viewports().find(q => q.main), s = this.project(p, v); return s && { x: r.left + s.x, y: r.top + s.y }; }

  /** Resolves when a decal picture has arrived. */
  async loadDecal(image) { await this.decalTexture(image)?.userData.ready; }

  /** The ray under the cursor in plane space: { o, d }. */
  rayAt(clientX, clientY, vp) { const r = this.raycaster(clientX, clientY, vp).ray; return { o: w2u(r.origin), d: w2u(r.direction) }; }

  // ---------------------------------------------------------------- windows and holes

  /** Puts a cut skin back as it was. */
  uncut(m) {
    if (m.hullInside) { m.remove(m.hullInside); m.hullInside.material.dispose(); m.hullInside = null; }
    if (!m.wholeSkin) return;
    if (m.geometry !== m.wholeSkin) m.geometry.dispose();
    m.geometry = m.wholeSkin; m.userData.sharedGeometry = m.wholeShared;
    m.wholeSkin = null;
  }

  /** A drawn piece's place in the plane: at rest, or as it is shown now. */
  placeOf(m, root, rest) {
    const at = new THREE.Matrix4();
    for (let o = m; o && o !== root; o = o.parent) {
      const kept = rest && (o.userData.rest || o.userData.still);
      if (!kept && o.matrixAutoUpdate) o.updateMatrix();
      at.premultiply(kept ? new THREE.Matrix4().fromArray(kept) : o.matrix);
    }
    return at;
  }

  /** A body or shape whose skin openings go through: not a part inside, not a gear or bay door. */
  hasSkin(it) {
    const item = (it.kind === 'shape' ? this.spec.shapes : this.spec.fuselages)?.find(x => x.id === it.object.userData.id);
    return !!item && !item.interior && !/^(gear|bay)$/.test(item.motion?.driver) && !(item.kind === 'mesh' && this.sourceMeshes[item.mesh_index]?.role);
  }

  /** Is any opening (windowAt) so near to this mesh, standing at `at`, that it may be cut? */
  opensNear(mesh, at) {
    if (!mesh.geometry.boundingBox) mesh.geometry.computeBoundingBox();
    const own = mesh.geometry.boundingBox, box = own.clone().applyMatrix4(at), v = new THREE.Vector3();
    const corners = [0, 1, 2, 3, 4, 5, 6, 7].map(i => v.set(i & 1 ? own.min.x : own.max.x, i & 2 ? own.min.y : own.max.y, i & 4 ? own.min.z : own.max.z).applyMatrix4(at).toArray());
    return this.windowAt.some(j => box.distanceToPoint(v.set(...j.where.at)) <= j.where.radius + 0.8 + 0.4 * j.where.along && reaches(j, corners));
  }

  isCut(it) {
    let cut = false;
    if (this.windowAt.length && this.hasSkin(it)) it.object.traverse(m => { cut ||= !!m.isMesh && this.opensNear(m, this.placeOf(m, it.object, true)); });
    return cut;
  }

  /**
   * Cuts the windows and holes out of the bodies as they are drawn (the file has them cut by SkinOpenings.cs) and draws the panes,
   * (A gear or bay door stays whole: it lies over the well.)
   * walls and frames as parts of the opening. Only when an opening, a body or what is hidden changed; true when it did something.
   */
  cutWindows() {
    if (!this.spec) return false;
    const list = (this.spec.openings || []).slice(0, MAX_OPENINGS).filter(o => this.items.has(`opening:${o.id}`) && !this.hidden.has(`opening:${o.id}`));
    const bodies = [...this.items].filter(([k, it]) => (it.kind === 'fuselage' || it.kind === 'shape') && !this.hidden.has(k));
    const sig = list.length ? JSON.stringify(list) : '';
    if (!sig && !this.windowSig) return false;
    const wells = () => fewDoors(list.flatMap(o => jobsOf(o).map(j => ({ ...j, of: o }))).slice(0, MAX_IN_ALL));
    // Only a body with an opening near it is cut. Any other part may move without all of them being cut again (that took 60 ms a step on a bomber).
    if (sig !== this.windowSig || !this.windowNear) { this.windowAt = wells(); this.windowNear = new WeakMap(); }
    const near = it => { if (!this.windowNear.has(it.object)) this.windowNear.set(it.object, this.isCut(it)); return this.windowNear.get(it.object); };
    const objects = [...bodies.filter(([, it]) => near(it)).map(([, it]) => it.object), ...list.map(o => this.items.get(`opening:${o.id}`).object)];
    if (sig === this.windowSig && objects.length === this.windowOn.length && objects.every((o, i) => o === this.windowOn[i])) return false;
    this.windowSig = sig; this.windowOn = objects; this.windowParts = [];
    const jobs = wells(), skins = [];
    for (const [key, it] of this.items) {
      if (it.kind === 'opening') { for (const m of [...it.object.children]) { it.object.remove(m); m.geometry.dispose(); if (!m.userData.worn) m.material.dispose(); } continue; }
      if (it.kind !== 'fuselage' && it.kind !== 'shape') continue;
      it.object.traverse(m => this.uncut(m));
      if (!jobs.length || this.hidden.has(key) || !this.hasSkin(it)) continue;
      it.object.traverse(m => {
        if (!m.isMesh) return;
        const at = this.placeOf(m, it.object, true), p = m.geometry.attributes.position;
        if (!this.opensNear(m, at)) return;
        const corners = new Float32Array(p.count * 3), e = at.elements, a = p.array;
        for (let i = 0; i < corners.length; i += 3) for (let q = 0; q < 3; q++) corners[i + q] = e[q] * a[i] + e[4 + q] * a[i + 1] + e[8 + q] * a[i + 2] + e[12 + q];
        skins.push({ mesh: m, root: it.object, back: at.clone().invert(), corners, turned: at.determinant() < 0, layer: !!m.userData.paintLayer });
      });
    }
    cutOpenings(skins, jobs).forEach((touched, i) => {
      if (!touched.size) return;
      const m = skins[i].mesh, from = m.geometry, names = Object.keys(from.attributes), geo = new THREE.BufferGeometry();
      const made = cutCorners(names.map(n => ({ array: from.attributes[n].array, size: from.attributes[n].itemSize })), from.groups, touched);
      names.forEach((n, k) => geo.setAttribute(n, new THREE.BufferAttribute(made.attrs[k].array, made.attrs[k].size)));
      for (const g of made.groups) geo.addGroup(g.start, g.count, g.materialIndex);
      geo.userData = from.userData;
      m.wholeSkin = from; m.wholeShared = !!m.userData.sharedGeometry;
      m.geometry = geo; m.userData.sharedGeometry = false;
    });
    // Through clear glass, and from the pilot's seat, the hull's inside shows in the dark grey the game gives it.
    if (!this.shading.xray) for (const i of seenInto(jobs)) {
      if (skins[i].layer) continue;
      const m = skins[i].mesh, inside = new THREE.Mesh(m.geometry, this.shade(new THREE.MeshStandardMaterial({ color: 0x383b3d, roughness: 0.7, metalness: 0.1, side: THREE.BackSide })));
      inside.raycast = () => {};
      m.add(inside); m.hullInside = inside;
    }
    // The pieces of each opening by what they look like and by the skin they go along with.
    for (const o of list) {
      const root = this.items.get(`opening:${o.id}`).object, looks = new Map(), own = materialById(this.spec, o.material_id), ring = materialById(this.spec, o.frame_material_id);
      const into = (def, skin, polys, motion = null) => {
        if (!polys.length) return;
        const k = `${JSON.stringify(def)}|${skin}|${motion ? JSON.stringify(motion) : ''}`;
        if (!looks.has(k)) looks.set(k, { def, skin, polys: [], motion });
        looks.get(k).polys.push(...polys);
        return looks.get(k);
      };
      for (const j of jobs) {
        if (j.of !== o) continue;
        if (!j.done) { root.add(this.lostWindow(j.where)); continue; }
        const [skin, t] = j.host, m = skins[skin].mesh, g = m.wholeSkin.groups.find(q => t * 3 >= q.start && t * 3 < q.start + q.count);
        if (j.kind !== 'hole') for (const [i, , p] of j.pane) into(own || (j.kind === 'glass' ? glassOf(this.spec) : WINDOW_PANE), i, [p]);
        into(j.kind === 'hole' ? own || DUCT : DUCT, skin, j.walls);
        for (const leaf of j.leaves) {
          for (const [i, p] of leaf.inner) into(own || DUCT, i, [p], leaf.motion);
          for (const i of new Set(leaf.outer.map(p => p[0]))) this.skinDoor(root, skins[i], leaf.outer.filter(p => p[0] === i).map(([, t2, p]) => [t2, p]), leaf.motion);
        }
        // The frame takes the colour its skin has there on its picture.
        const frame = into(ring || m.userData.skins?.[g?.materialIndex || 0] || paintOf(this.spec), skin, j.ring), at = m.wholeSkin.attributes.uv1, cut = at && j.pane.find(p => p[0] === skin);
        if (frame && cut) frame.spot ??= [0, 1].map(q => cut[2].reduce((sum, c) => sum + c[3] * at.array[cut[1] * 6 + q] + c[4] * at.array[cut[1] * 6 + 2 + q] + c[5] * at.array[cut[1] * 6 + 4 + q], 0) / cut[2].length);
      }
      for (const { def, skin, polys, spot, motion } of looks.values()) {
        const flat = new THREE.BufferGeometry();
        flat.setAttribute('position', new THREE.Float32BufferAttribute(fans(polys), 3));
        const pictures = spot && Float32Array.from({ length: flat.attributes.position.count * 2 }, (_, i) => spot[i & 1]);
        const m = new THREE.Mesh(skinGeometry(flat, { plain: true, pictures }), this.surfaceMaterial(def));
        m.matrixAutoUpdate = false;
        tilePictures(m);
        root.add(m);
        this.windowParts.push({ m, ...skins[skin], motion });
      }
    }
    return true;
  }

  /** A gear door's outside: a piece of the skin (or of the paint on it) it was cut from, wearing whatever that wears now. */
  skinDoor(root, skin, pieces, motion) {
    const of = skin.mesh, from = of.wholeSkin, names = Object.keys(from.attributes), geo = new THREE.BufferGeometry();
    const made = doorCorners(names.map(n => ({ array: from.attributes[n].array, size: from.attributes[n].itemSize })), from.groups, pieces);
    names.forEach((n, k) => geo.setAttribute(n, new THREE.BufferAttribute(made.attrs[k].array, made.attrs[k].size)));
    for (const g of made.groups) geo.addGroup(g.start, g.count, g.materialIndex);
    const m = new THREE.Mesh(geo);
    m.material.dispose();
    Object.defineProperty(m, 'material', { get: () => of.material, set() {}, enumerable: true });
    m.userData.worn = true; m.matrixAutoUpdate = false; m.renderOrder = of.renderOrder;
    if (skin.layer) m.raycast = () => {};
    root.add(m);
    this.windowParts.push({ m, ...skin, back: null, motion });
  }

  /** Where a window would be, when it isn't on a body. */
  lostWindow(w) {
    const at = q => vec.add(vec.add(w.at, vec.mul(w.right, q[0])), vec.add(vec.mul(w.up, q[1]), vec.mul(w.out, 0.01)));
    const geo = new THREE.BufferGeometry();
    geo.setAttribute('position', new THREE.Float32BufferAttribute(fans([w.line.map(at)]), 3));
    return new THREE.Mesh(geo, new THREE.MeshBasicMaterial({ color: this.colors?.red || 0xd64545, transparent: true, opacity: 0.45, side: THREE.DoubleSide, depthWrite: false }));
  }

  /** Panes and frames go along with a body that moves (a door with a window in it). Doors cut from the skin hang open while the wheels are down. */
  followWindows() {
    for (const { m, mesh, root, back, motion } of this.windowParts || []) {
      m.matrix.copy(this.placeOf(mesh, root, false)); if (back) m.matrix.multiply(back);
      if (motion) m.matrix.premultiply(new THREE.Matrix4().fromArray(matrixOf(moveBy(motion, wheelsOut(this.spec, this.tries)))));
      m.matrixWorldNeedsUpdate = true;
    }
  }

  /** Does something with the skins as they are without their windows, so a part can go over the place one was cut out of. */
  wholeSkins(objs, run) {
    const cut = [];
    for (const o of objs) o.traverse(m => { if (m.wholeSkin) { cut.push([m, m.geometry]); m.geometry = m.wholeSkin; } });
    try { return run(); } finally { for (const [m, g] of cut) m.geometry = g; }
  }

  /**
   * The skin closest to a point, looked for against `normal` (null: every way round) and no further than `reach`: { point, normal, key }, all in
   * plane space, or null. `keys`: the parts to look at.
   */
  skinNear(point, normal, keys, reach = 0.6) {
    const objs = keys.map(k => this.items.get(k)?.object).filter(Boolean), ray = new THREE.Raycaster();
    const ways = normal ? [normal] : [[0, 1, 0], [0, -1, 0], [1, 0, 0], [-1, 0, 0], [0, 0, 1], [0, 0, -1], ...[1, -1].flatMap(x => [1, -1].flatMap(y => [[x, y, 0], [x, y, 1], [x, y, -1]]))].map(vec.norm);
    const back = normal ? reach : 0.05;
    let best = null;
    this.wholeSkins(objs, () => {
      for (const n of ways) {
        ray.set(u2w(vec.add(point, vec.mul(n, back))), u2w(vec.mul(n, -1))); ray.far = back + reach;
        for (const h of ray.intersectObjects(objs, true)) {
          if (!h.face || !h.object.isMesh || (best && Math.abs(h.distance - back) >= best.d)) continue;
          const turn = new THREE.Matrix3().getNormalMatrix(h.object.matrixWorld), flat = h.face.normal.clone().applyMatrix3(turn);
          if (flat.dot(ray.ray.direction) >= 0) continue;
          const m = (h.normal ? h.normal.clone().applyMatrix3(turn) : flat).normalize();
          let o = h.object;
          while (o && !o.userData?.key) o = o.parent;
          best = { d: Math.abs(h.distance - back), point: w2u(h.point), normal: w2u(m), key: o?.userData.key };
        }
      }
    });
    return best;
  }

  /** The skin under the cursor (decals and reference pictures skipped): its point, the way it faces (plane space, towards the camera) and whose it is. */
  pickSurface(clientX, clientY, skip = k => k.startsWith('decal:')) {
    const ray = this.raycaster(clientX, clientY);
    const objs = [...this.items.entries()].filter(([k]) => !skip(k) && !k.startsWith('opening:') && !this.hidden.has(k)).map(([, it]) => it.object);
    const hits = this.wholeSkins(objs, () => ray.intersectObjects(objs, true));
    for (const h of hits) {
      if (!h.face || !h.object.isMesh) continue;
      const n = h.face.normal.clone().applyMatrix3(new THREE.Matrix3().getNormalMatrix(h.object.matrixWorld)).normalize();
      if (n.dot(ray.ray.direction) > 0) n.negate();
      let o = h.object;
      while (o && !o.userData?.key) o = o.parent;
      return { point: w2u(h.point), normal: w2u(n), key: o?.userData.key };
    }
    return null;
  }

  /** An instrument as the game builds it: in a frame facing local +z (12 o'clock up), turned into place. */
  buildInstrument(item, std, spec) {
    const root = new THREE.Group();
    const p = item.position || [0, 0, 0];
    root.position.set(+p[0] || 0, +p[1] || 0, +p[2] || 0);
    const q = quatMul(item.rotation && item.rotation.length >= 4 ? item.rotation.map(Number) : [0, 0, 0, 1], FACE_UP);
    root.quaternion.set(q[0], q[1], q[2], q[3]).normalize();
    root.add(buildInstrument(item, std, m => this.shade(m), eyeOf(spec?.cockpit)));
    return root;
  }

  /** Puts each side of a light, store, gun or decal where the wing it is on carries it (shown folded or swept). */
  rideAlong(obj, spec) {
    obj.updateMatrixWorld(true);
    for (const o of obj.children) {
      const mid = new THREE.Box3().setFromObject(o).getCenter(new THREE.Vector3()), side = mid.x < 0 ? -1 : 1;
      const turn = wingRide(spec.wings, [Math.abs(mid.x), mid.y, mid.z], side);
      if (!turn) continue;
      const at = new THREE.Vector3(...turn.at), flip = new THREE.Matrix4().makeScale(side, 1, 1);
      const m = new THREE.Matrix4().makeTranslation(at.x, at.y, at.z)
        .multiply(new THREE.Matrix4().makeRotationAxis(new THREE.Vector3(...turn.axis), turn.deg * Math.PI / 180))
        .multiply(new THREE.Matrix4().makeTranslation(-at.x, -at.y, -at.z));
      o.updateMatrix();
      o.matrix.premultiply(flip.clone().multiply(m).multiply(flip));
      o.matrixAutoUpdate = false;
    }
  }

  /** A lamp: a glowing ball `size` across with a soft halo (a strip is a thin glowing bar `size` long). */
  buildLight(item, color, std) {
    const c = color || [1, 1, 1, 1];
    const col = new THREE.Color().setRGB(clamp01(c[0]), clamp01(c[1]), clamp01(c[2]), THREE.SRGBColorSpace);
    const size = Math.max(0.01, +item.size || 0.1);
    const lit = () => { const m = std({ color: col, roughness: 0.4 }); m.emissive.copy(col); return this.shade(m); };
    const root = new THREE.Group();
    const p = item.position || [0, 0, 0];
    root.position.set(+p[0] || 0, +p[1] || 0, +p[2] || 0);
    const q = item.rotation && item.rotation.length >= 4 ? item.rotation.map(Number) : [0, 0, 0, 1];
    root.quaternion.set(q[0], q[1], q[2], q[3]).normalize();
    if (item.kind === 'strip') root.add(new THREE.Mesh(new THREE.BoxGeometry(size, 0.015, 0.04), lit()));
    else root.add(new THREE.Mesh(new THREE.SphereGeometry(size / 2, 18, 12), lit()));
    const halo = this.shade(new THREE.MeshStandardMaterial({ color: col, emissive: col, transparent: true, opacity: 0.18, depthWrite: false }));
    const hs = item.kind === 'strip' ? new THREE.Mesh(new THREE.BoxGeometry(size + 0.08, 0.09, 0.12), halo) : new THREE.Mesh(new THREE.SphereGeometry(size * 1.3, 18, 12), halo);
    root.add(hs);
    return root;
  }

  // ---------------------------------------------------------------- selection, visibility, shading

  setSelection(keys, active) {
    this.selected = new Set(keys || []);
    this.active = active || null;
    this.showHinge();
    this.refreshHighlights();
    this.requestRender();
  }

  setHiddenLocked(hidden, locked) {
    this.hidden = new Set(hidden || []);
    this.locked = new Set(locked || []);
    this.applyVisibility();
    if (this.cutWindows()) { this.followWindows(); this.cutOpening(); this.refreshHighlights(); }
    this.requestRender();
  }

  setEditKey(key) { this.editKey = key; this.applyMotion(); this.refreshHighlights(); this.requestRender(); }

  // ---------------------------------------------------------------- moving shapes

  /** Tries a movement out: every shape with this driver goes `share` (-1 to 1) of its way. Only looks; nothing is saved. */
  tryMotion(driver, share) {
    this.tries = { ...this.tries, [driver]: share };
    this.applyMotion();
    if (driver === 'bay') this.turnBayDoors();
    if (driver === 'rotors') this.turnRotors();
    this.requestRender();
  }

  /** The rotors a frame further round, while they are tried out. */
  turnRotors() {
    const now = performance.now(), dt = Math.min(0.05, (now - (this.turnedAt ?? now)) / 1000); this.turnedAt = now;
    const list = [...this.items.values()].filter(it => it.kind === 'rotor').map(it => ({ item: this.spec?.rotors?.find(r => r.id === it.object.userData.id), shape: it.object.getObjectByName('rotor-shape') })).filter(x => x.item && x.shape);
    turnRotors(list, this.turned ||= new Map(), this.tries?.rotors || 0, dt); if (list.length) this.requestRender();
  }

  applyMotion() {
    if (this.covers) this.applyVisibility();
    for (const [key, it] of this.items) {
      if (it.kind !== 'shape' && it.kind !== 'fuselage') continue;
      const item = this.spec?.[it.kind === 'shape' ? 'shapes' : 'fuselages']?.find(s => s.id === it.object.userData.id);
      if (!item?.motion && !it.moved) continue;
      // The shape being edited stays where it rests, so its corners stay under the cursor. (The mirrored copy is the second one.)
      let copy = 0;
      it.object.traverse(o => {
        if (!o.userData.rest) return;
        const f = item?.motion && key !== this.editKey ? movedBy(this.spec, item, this.tries, copy++ > 0, this.tiltPivots) : null;
        o.matrix.fromArray(o.userData.rest);
        if (f) o.matrix.premultiply(new THREE.Matrix4().fromArray(matrixOf(f)));
        o.matrixWorldNeedsUpdate = true;
      });
      it.moved = !!item?.motion;
    }
    // Propellers, nacelles and wings that tilt up to hover. (Turning about a line across the plane, the mirrored copy turns the same way.)
    for (const [key, it] of [...this.items, ...(this.covers ? [['covers', { kind: 'wing', object: this.covers }]] : [])]) {
      if (it.kind !== 'engine' && it.kind !== 'fuselage' && it.kind !== 'wing') continue;
      it.object.traverse(o => {
        const at = o.userData.tilts, h = o.userData.hinge;
        if (!at && !h) return;
        if (!o.userData.still) { o.updateMatrix(); o.userData.still = o.matrix.toArray(); o.matrixAutoUpdate = false; }
        const share = !at || key === this.editKey ? 0 : +this.tries?.tilt || 0, t = share ? tiltAt(this.tiltPivots, at) : null;
        o.matrix.fromArray(o.userData.still);
        const deg = h && key !== this.editKey ? deflection(h, this.tries, this.balance) : 0;
        if (deg) o.matrix.premultiply(new THREE.Matrix4().fromArray(matrixOf(moveBy({ pivot: h.a, axis: vec.sub(h.b, h.a), amount: deg }, 1))));
        if (t) o.matrix.premultiply(new THREE.Matrix4().fromArray(matrixOf(moveBy(t, share))));
        o.matrixWorldNeedsUpdate = true;
      });
    }
    this.foldLegs();
    this.followWindows();
    this.showHinge();
  }

  /** The legs with their wheels up, down, or on the way (as they are built: down). */
  foldLegs() {
    const out = legShare(wheelsOut(this.spec, this.tries));
    for (const [key, it] of this.items) {
      if (it.kind !== 'gear') continue;
      const leg = this.spec?.gear?.find(g => g.id === it.object.userData.id); if (!leg) continue;
      const on = key === this.editKey || !foldsAway(leg) ? 1 : out, axis = on < 1 ? legAxis(this.spec, leg) : [1, 0, 0];
      it.object.traverse(o => { if (o.name === 'leg-fold') { o.quaternion.setFromAxisAngle(new THREE.Vector3(...axis), (1 - on) * Math.PI / 2); o.visible = on > 0.02; } });
    }
  }

  /** The hinge line of the selected moving shape (or the way it slides). */
  showHinge() {
    this.clearGroup(this.overlay, 'hinge');
    const item = this.active?.startsWith('shape:') ? this.spec?.shapes?.find(s => `shape:${s.id}` === this.active) : null;
    const h = item && hingeLine(item);
    if (!h || !this.colors) return;
    const g = new THREE.Group(); g.name = 'hinge';
    const V = p => new THREE.Vector3(...p);
    const line = new THREE.Line(new THREE.BufferGeometry().setFromPoints([V(h.a), V(h.b)]), new THREE.LineBasicMaterial({ color: this.colors.blue, depthTest: false, transparent: true }));
    line.renderOrder = 28;
    g.add(line);
    const ends = new THREE.Points(new THREE.BufferGeometry().setFromPoints(h.slide ? [V(h.b)] : [V(h.a), V(h.b)]), new THREE.PointsMaterial({ color: this.colors.blue, size: 7, sizeAttenuation: false, depthTest: false, transparent: true }));
    ends.renderOrder = 29;
    g.add(ends);
    this.overlay.add(g);
  }

  applyVisibility() {
    const turned = this.covers && ['roll', 'pitch', 'yaw', 'gear', 'airbrake'].some(d => this.tries?.[d]);
    if (this.covers) this.covers.visible = turned;
    const cut = turned ? new Set((this.spec?.shapes || []).filter(s => partUnder(this.spec, s)?.startsWith('wing:')).map(s => `shape:${s.id}`)) : null;
    for (const [key, it] of this.items) it.object.visible = !this.hidden.has(key) && !cut?.has(key);
  }

  refreshHighlights() {
    if (!this.colors) return;
    for (const [key, it] of this.items) {
      const editing = key === this.editKey;
      // A model shows a little that its wing or leg is selected.
      const on = it.kind === 'shape' && partUnder(this.spec, this.spec?.shapes?.find(s => `shape:${s.id}` === key));
      const level = editing ? 0 : key === this.active ? 0.55 : this.selected.has(key) ? 0.32 : on && this.selected.has(on) ? 0.12 : 0;
      it.object.traverse(o => {
        if (o.userData.outline) o.visible = this.selected.has(key) || editing || [...this.selected].some(k => k.startsWith('shape:') && partUnder(this.spec, this.spec?.shapes?.find(s => `shape:${s.id}` === k)) === key);
        if (!o.isMesh || o.userData.worn) return;      // (a door from the skin wears the body's own material)
        for (const m of [].concat(o.material || [])) {
          if (!m?.emissive) continue;
          // A part's own glow (light colours, lamps, screens) stays, dimmed under the highlight.
          const base = Array.isArray(m.userData.baseEmissive) ? new THREE.Color().fromArray(m.userData.baseEmissive) : new THREE.Color(0, 0, 0);
          m.emissive.copy(level ? base.multiplyScalar(0.4).add(this.colors.red.clone().multiplyScalar(level)) : base);
        }
      });
    }
  }

  setShading({ wire, xray }) {
    this.shading = { wire: !!wire, xray: !!xray };
    // Rebuild everything so every material picks it up.
    for (const [, it] of this.items) { this.planeRoot.remove(it.object); this.disposeObject(it.object); }
    this.items.clear();
    if (this.spec) this.setPlane(this.spec);
    for (const m of this.overlayMaterials || []) m.depthTest = !this.shading.xray;
    this.requestRender();
  }

  // ---------------------------------------------------------------- analysis markers

  setAnalysis(a) {
    clearAndDispose(this.markers, new Set([checker]));
    this.setOpening(a?.flight?.cockpit_opening, a?.flight?.stock_cockpit);
    this.setBays(a?.weapon_bays);
    this.setPylons(a?.pylons);
    this.setSkidLegs(a?.skid_legs);
    this.setOnSkin(a?.on_skin);
    this.tiltPivots = a?.flight?.tilt_pivots || null;
    this.balance = a?.flight?.center_of_mass || null;
    const bare = JSON.stringify(a?.bare || {});
    if (bare !== JSON.stringify(this.bare || {})) { this.bare = a?.bare || {}; if (this.spec) this.setPlane(this.spec); }
    if (this.tries?.tilt) this.applyMotion();
    if (!a?.flight) { this.requestRender(); return; }
    const size = Math.max(0.2, this.extent * 0.022);
    const cg = a.flight.center_of_mass;
    const cgMark = new THREE.Mesh(new THREE.SphereGeometry(size, 24, 16), new THREE.MeshBasicMaterial({ map: checkerTexture(), depthTest: false, transparent: true }));
    cgMark.position.set(cg[0], cg[1], cg[2]);
    cgMark.renderOrder = 10;
    this.markers.add(cgMark);
    if (a.flight.wing_area_m2 > 0) {
      const np = new THREE.Mesh(new THREE.ConeGeometry(size * 0.8, size * 1.8, 4), new THREE.MeshBasicMaterial({ color: this.colors.blue, depthTest: false, transparent: true }));
      np.rotation.x = Math.PI;
      np.position.set(0, cg[1] + size * 2.4, a.flight.neutral_point_z);
      np.renderOrder = 10;
      this.markers.add(np);
    }
    // A jump jet's nozzles as the plane gets them (worked out from its balance point, so they come with the analysis).
    for (const n of a.flight.hover_nozzles || []) this.markers.add(this.hoverNozzle(n));
    const ground = a.ground_y ?? (this.bounds ? this.bounds.min.y - 0.3 : 0);
    if (Math.abs(ground - this.groundY) > 1e-3) this.rebuildGround(this.extent * 3, ground);
    this.requestRender();
  }

  /** The pylons as the game makes them: from the skin above each station down to it. */
  setPylons(list) {
    this.pylons = list || null;
    for (const [, it] of this.items) {
      if (it.kind !== 'hardpoint') continue;
      const item = (this.spec?.hardpoints || []).find(h => h.id === it.object.userData.id);
      if (item) it.object.traverse(o => { if (o.name === 'pylon') this.fitPylon(o, item); });
    }
  }

  /** Where the game has each skid's legs meet the belly. */
  setSkidLegs(list) {
    this.skidLegs = list || null;
    for (const [, it] of this.items) {
      if (it.kind !== 'gear') continue;
      const item = (this.spec?.gear || []).find(g => g.id === it.object.userData.id);
      if (item?.kind === 'skid') it.object.traverse(o => { if (o.name === 'skid-legs') this.fitSkidLegs(o, item); });
    }
  }

  /** Where rotor masts, turrets and a helicopter's wheel legs meet the skin in the game. */
  setOnSkin(list) {
    this.onSkin = list || null;
    for (const [, it] of this.items) {
      const id = it.object.userData.id;
      if (it.kind === 'rotor') {
        const item = (this.spec?.rotors || []).find(r => r.id === id);
        const shape = item && it.object.getObjectByName('rotor-shape'); if (shape) this.fitRotor(shape, item);
      } else if (it.kind === 'gear') {
        const item = (this.spec?.gear || []).find(w => w.id === id);
        if (item) it.object.traverse(o => { if (o.name === 'leg-strut') this.fitStrut(o, item); });
      } else if (it.kind === 'gun') {
        const item = (this.spec?.guns || []).find(g => g.id === id);
        if (!item?.turret) continue;
        const lift = this.turretLift(item);
        it.object.traverse(o => { if (o.name === 'turret') { o.position.y += lift - (o.userData.lift || 0); o.userData.lift = lift; } });
      }
    }
  }

  /** The strut from the top of a helicopter's wheel leg to the body, where the leg ends short of it. */
  fitStrut(into, item) {
    for (const o of [...into.children]) { into.remove(o); this.disposeObject(o); }
    const at = item.position || [0, 0, 0];
    const top = this.onSkin?.legs?.find(l => l.at.every((v, k) => Math.abs(k ? v - at[k] : Math.abs(v) - Math.abs(at[k])) < 0.002))?.top;
    if (!top) return;
    const to = new THREE.Vector3(top[0] - at[0], top[1] - at[1], top[2] - at[2]), len = to.length();
    if (len < 0.05 || to.y < 0) return;
    const r = Math.min(0.08, Math.max(0.035, (+item.wheel_radius || 0.3) * 0.2));
    const rod = new THREE.Mesh(new THREE.CylinderGeometry(r, r, len, 12), this.shade(new THREE.MeshStandardMaterial({ color: 0x4b4a42, roughness: 0.8, metalness: 0.15 })));
    rod.quaternion.setFromUnitVectors(new THREE.Vector3(0, 1, 0), to.clone().normalize());
    rod.position.copy(to).multiplyScalar(0.5);
    into.add(rod);
  }

  /** How far a turret moves up or down to stand on the skin (0 until the plane has been worked out). */
  turretLift(item) {
    const at = item.position || [0, 0, 0];
    const seat = this.onSkin?.turrets?.find(t => t.at.every((v, k) => Math.abs(k ? v - at[k] : Math.abs(v) - Math.abs(at[k])) < 0.002));
    return seat ? seat.y - at[1] : 0;
  }

  /** A rotor's shape: its mast reaches down to the skin once the plane has been worked out. The line round it, while it is picked, is how far its blades reach. */
  fitRotor(into, item) {
    const at = item.position || [0, 0, 0], seat = this.onSkin?.masts?.find(m => m.at.every((v, k) => Math.abs(v - at[k]) < 0.002)), paint = paintOf(this.spec);
    const own = item.material && (this.spec?.materials || []).find(m => m?.id === item.material)?.color;
    const look = rotorLook(item, seat, paint, own, () => { if (into.parent && this.onSkin?.masts?.find(m => m.at.every((v, k) => Math.abs(v - at[k]) < 0.002)) === seat) this.fitRotor(into, item); });
    if (!look) return;   // (the shape it had stays until the new one is here)
    for (const o of [...into.children]) { into.remove(o); this.disposeObject(o); }
    const mats = solidMaterials(look.materials).map(m => this.shade(m));
    for (const p of look.parts) { const m = new THREE.Mesh(p.geometry, mats); m.userData.sharedGeometry = true; if (p.name !== 'still') { m.userData.turns = 'rotor'; m.userData.part = p.name; } into.add(m); }
    into.quaternion.setFromRotationMatrix(new THREE.Matrix4().makeBasis(new THREE.Vector3(...look.x), new THREE.Vector3(...look.y), new THREE.Vector3(...look.z)));
    const R = Math.max(0.1, +item.radius_m || 1), round = new THREE.LineLoop(new THREE.BufferGeometry().setFromPoints(Array.from({ length: 96 }, (_, i) => new THREE.Vector3(Math.cos(i / 48 * Math.PI) * R, Math.sin(i / 48 * Math.PI) * R, 0))), new THREE.LineBasicMaterial({ color: 0x8fa3b5, transparent: true, opacity: 0.28 }));
    round.name = 'rotor-reach'; round.userData.outline = true; round.visible = this.selected.has('rotor:' + item.id); into.add(round);
    this.requestRender();
  }

  /** A landing gear leg as it looks on a jet: cylinder, bright piston, scissor link, brace, axle and one or two wheels with rims. (The game puts the stock plane's own leg there.) */
  wheelLeg(item, strut, r) {
    // A helicopter's legs stand in the dust its rotor throws up: dark paint and dull metal instead of a jet's white.
    const field = (this.spec?.rotors || []).some(q => q?.role === 'main');
    const g = new THREE.Group(), white = this.shade(new THREE.MeshStandardMaterial(field ? { color: 0x4b4a42, roughness: 0.8, metalness: 0.15 } : { color: 0xd9dcdd, roughness: 0.45, metalness: 0.15 })), bright = this.shade(new THREE.MeshStandardMaterial(field ? { color: 0x8c8880, roughness: 0.36, metalness: 0.8 } : { color: 0xc9ced2, roughness: 0.18, metalness: 0.9 }));
    const rubber = this.shade(new THREE.MeshStandardMaterial({ color: PART_COLORS.wheel, roughness: 0.92 })), dark = this.shade(new THREE.MeshStandardMaterial({ color: 0x3a3e42, roughness: 0.5, metalness: 0.6 }));
    // (A leg that leans: its top is nearer to the plane's middle, its wheel stays under the mount point.)
    const inward = -Math.sign(item.position?.[0] || 0) * Math.max(0, +item.leg_in_m || 0), at = (x, y, z) => [x + inward * (1 + y / strut), y, z];
    // (Four or six wheels stand in pairs on a beam under the leg, GearDef.WheelPlaces.)
    const nose = item.kind === 'nose', count = +item.wheels || (nose && r > 0.215 ? 2 : 1), two = count > 1, beam = count > 2, axles = count > 4 ? [2.16 * r, 0, -2.16 * r] : beam ? [1.1 * r, -1.1 * r] : [0];
    const thick = beam ? Math.min(0.13, r * 0.24) : Math.min(0.075, Math.max(0.03, r * 0.17)), w = r * (two && !beam ? 0.42 : 0.62), side = beam ? r * 0.52 : two ? w * 0.85 : 0;
    const rod = (from, to, rad, mat, n = 16) => {
      const a = new THREE.Vector3(...from), way = new THREE.Vector3(...to).sub(a), m = new THREE.Mesh(new THREE.CylinderGeometry(rad, rad, Math.max(1e-3, way.length()), n), mat);
      m.position.copy(a).addScaledVector(way, 0.5); m.quaternion.setFromUnitVectors(new THREE.Vector3(0, 1, 0), way.normalize()); g.add(m); return m;
    };
    const mid = -Math.max(strut * 0.35, strut - Math.max(0.25, r * 1.5)), back = -thick * 2.6;
    rod(at(0, 0, 0), at(0, mid, 0), thick, white); rod(at(0, mid + thick * 0.5, 0), at(0, mid - thick * 0.3, 0), thick * 1.22, dark);
    rod(at(0, mid, 0), at(0, -strut, 0), thick * 0.68, bright);
    // The scissor link behind it, and a brace up to the body ahead.
    const knee = (mid - strut) / 2;
    for (const x of [-thick * 0.55, thick * 0.55]) { rod(at(x, mid, -thick * 0.8), at(x, knee, back), thick * 0.2, white, 8); rod(at(x, knee, back), at(x, -strut + thick, -thick * 0.5), thick * 0.2, white, 8); }
    if (strut > 0.4) rod(at(0, mid * 0.72, 0), at(0, 0, strut * 0.42), thick * 0.42, white, 12);
    if (field) {
      // The oleo's gland nut and clamps, the dirt that gathers over the axle, and the brake line down the back, held by the clamps.
      const line = this.shade(new THREE.MeshStandardMaterial({ color: 0x191a1b, roughness: 0.7 })), dirt = this.shade(new THREE.MeshStandardMaterial({ color: 0x5f5443, roughness: 0.95 }));
      rod(at(0, mid - thick * 0.3, 0), at(0, mid - thick * 0.75, 0), thick * 0.98, bright, 6);
      for (const k of [0.3, 0.62]) rod(at(0, mid * k, 0), at(0, mid * k - thick * 0.45, 0), thick * 1.14, dark);
      rod(at(0, -strut + thick * 1.9, 0), at(0, -strut - thick * 0.2, 0), thick * 0.86, dirt);
      const side2 = thick * 0.9, pipe = [[side2, 0, -thick * 1.05], [side2, mid, -thick * 1.25], [side2 * 1.7, knee, -thick * 2.3], [side2, -strut + thick * 0.8, -thick * 0.9]];
      for (let i = 0; i + 1 < pipe.length; i++) rod(at(...pipe[i]), at(...pipe[i + 1]), Math.max(0.006, thick * 0.13), line, 8);
    }
    for (const z of axles) rod([-(side + w * 0.55), -strut, z], [side + w * 0.55, -strut, z], beam ? r * 0.09 : thick * 0.5, dark);
    if (beam) {
      // The beam with its brake rods, and the small jack that holds it level while the leg folds.
      rod([0, -strut, axles[0] + r * 0.12], [0, -strut, axles.at(-1) - r * 0.12], r * 0.15, white); rod(at(0, -strut, -r * 0.34), at(0, -strut, r * 0.34), r * 0.21, white);
      for (const x of [-r * 0.2, r * 0.2]) rod([x, -strut - r * 0.12, axles[0]], [x, -strut - r * 0.12, axles.at(-1)], r * 0.035, bright, 8);
      rod(at(0, mid - thick * 0.2, thick), [0, -strut + r * 0.13, axles[0] * 0.72], r * 0.06, bright, 10);
    }
    for (const z of axles) for (const x of two ? [-side, side] : [0]) {
      const h = w / 2, tyre = [[0.60, -0.72], [0.80, -0.96], [0.93, -0.82], [0.99, -0.45], [1, 0], [0.99, 0.45], [0.93, 0.82], [0.80, 0.96], [0.60, 0.72]].map(([a, b]) => new THREE.Vector2(a * r, b * h));
      const m = new THREE.Mesh(new THREE.LatheGeometry(tyre, 36), rubber), rim = wheelRim(r, h, q => { const own = field ? q.clone() : q; if (field) { own.color.multiply(new THREE.Color(0x8a8272)); own.roughness = Math.max(own.roughness, 0.7); } return this.shade(own); }); m.rotation.z = Math.PI / 2; for (const q of [m, rim]) { q.position.set(x, -strut, z); g.add(q); }
    }
    return g;
  }

  fitSkidLegs(into, item) {
    for (const o of [...into.children]) { into.remove(o); this.disposeObject(o); }
    const at = item.position || [0, 0, 0], y = -Math.max(0.05, +item.strut_length || 0.4), r = Math.max(0.02, +item.wheel_radius || 0.05) * 0.8;
    const reach = 0.3 * Math.max(0.5, +item.skid_length_m || 2.5);
    const fit = this.skidLegs?.find(s => s.at.every((v, k) => Math.abs(v - at[k]) < 0.002));
    const tops = fit ? fit.tops.map(t => t.map((v, k) => v - at[k])) : [[0, 0, reach], [0, 0, -reach]];
    for (const t of tops) {
      const from = new THREE.Vector3(0, y, t[2]), to = new THREE.Vector3(...t), way = to.clone().sub(from);
      const leg = new THREE.Mesh(new THREE.CylinderGeometry(r, r, way.length(), 10), this.shade(new THREE.MeshStandardMaterial({ color: PART_COLORS.gear, roughness: 0.45, metalness: 0.6 })));
      leg.position.copy(from).addScaledVector(way, 0.5);
      leg.quaternion.setFromUnitVectors(new THREE.Vector3(0, 1, 0), way.normalize());
      into.add(leg);
    }
  }

  /** What holds a station's store: its fitted pylon in the plane's paint, or a small block until the plane has been worked out. */
  fitPylon(into, item) {
    for (const o of [...into.children]) { into.remove(o); this.disposeObject(o); }
    if (item.internal) return;
    const at = item.position || [0, 0, 0], q = item.rotation || [0, 0, 0, 1];
    const fit = this.pylons?.find(p => p.at.every((v, k) => Math.abs(v - at[k]) < 0.002));
    if (!fit) {
      if (this.pylons) return;
      into.add(new THREE.Mesh(new THREE.BoxGeometry(0.08, 0.14, 0.7), this.shade(new THREE.MeshStandardMaterial({ color: PART_COLORS.hardpoint, roughness: 0.6 }))));
      return;
    }
    const geo = new THREE.BufferGeometry();
    geo.setAttribute('position', new THREE.Float32BufferAttribute(fit.corners, 3));
    geo.computeVertexNormals();
    into.quaternion.set(q[0], q[1], q[2], q[3]).invert();      // (it stands upright however the store is turned)
    const c = paintOf(this.spec).color || [0.6, 0.6, 0.6];
    into.add(new THREE.Mesh(geo, this.shade(new THREE.MeshStandardMaterial({ color: new THREE.Color().setRGB(clamp01(c[0] * 0.9), clamp01(c[1] * 0.9), clamp01(c[2] * 0.9), THREE.SRGBColorSpace), roughness: 0.6, metalness: 0.1 }))));
    // The rack at its foot, which holds the store: a beam with two pairs of braces.
    const rack = this.shade(new THREE.MeshStandardMaterial({ color: 0x33373a, roughness: 0.55, metalness: 0.5 }));
    const box = (x, y, z, px, py, pz, turn = 0) => { const m = new THREE.Mesh(new THREE.BoxGeometry(x, y, z), rack); m.position.set(px, py, pz); m.rotation.z = turn; into.add(m); };
    box(0.055, 0.085, 0.56, 0, -0.045, 0);
    for (const z of [-0.19, 0.19]) for (const s of [-1, 1]) { box(0.085, 0.022, 0.035, s * 0.055, -0.072, z, s * -0.35); box(0.03, 0.03, 0.05, s * 0.092, -0.092, z); }
  }

  /**
   * The open cockpit: the body's skin inside the opening's box isn't drawn, and the tub is. The box is only left out of the picture:
   * the game cuts the skin itself (CockpitOpening.Cut), with the same edges.
   */
  setOpening(o, stock) {
    clearAndDispose(this.tub);
    this.opening = o || null;
    if (stock) this.outlineStockCockpit(stock);
    if (o) {
      const part = (m, id, color, roughness) => {
        if (!m?.triangles?.length) return;      // a stock plane's cockpit brings its own floor and walls
        const def = materialById(this.spec, id);
        const geo = new THREE.BufferGeometry();
        geo.setAttribute('position', new THREE.Float32BufferAttribute(m.triangles.flatMap(i => m.vertices.slice(i * 3, i * 3 + 3)), 3));
        geo.computeVertexNormals();
        this.tub.add(new THREE.Mesh(geo, def ? this.surfaceMaterial(def, 0, false) : this.shade(new THREE.MeshStandardMaterial({ color, roughness }))));
      };
      part(o.tub, 'cockpit', 0x2b2e30, 0.65);
      part(o.sill, 'ck-black', 0x0d0d0e, 0.75);
    }
    this.cutOpening();
  }

  /**
   * Where a stock plane's cockpit comes to be: its sills and the top of its panel, its screens and its sticks, from the numbers in
   * StockCockpitShape. The real one is only ever in the player's own game.
   */
  outlineStockCockpit(o) {
    const rim = o.rim.map(p => new THREE.Vector3(...p)), out = o.out_m > 0.03 || o.panel_in_the_open;
    const eye = eyeOf(this.spec.cockpit), ahead = Math.max(...rim.map(p => p.z)), size = (ahead - eye[2]) || 0.8;
    const line = new THREE.LineBasicMaterial({ color: out ? 0xffa53d : 0x7cc8ff });
    const wall = this.shade(new THREE.MeshStandardMaterial({ color: 0x26333d, roughness: 0.85, side: THREE.DoubleSide }));
    // Down from the rim: the side walls to the consoles, and the panel to over the knees.
    const foot = rim.map(p => {
      const front = Math.max(0, Math.min(1, ((p.z - eye[2]) / size - 0.55) / 0.3));
      return new THREE.Vector3(p.x * (1 - 0.04 * (1 - front)) + eye[0] * 0.04 * (1 - front), p.y - (0.3 + 0.18 * front) * size, p.z + 0.04 * front);
    });
    const top = rim.map((p, i) => new THREE.Vector3(p.x, p.y, foot[i].z)), v = [];
    for (let i = 0; i + 1 < rim.length; i++) for (const p of [top[i], foot[i], foot[i + 1], top[i], foot[i + 1], top[i + 1]]) v.push(p.x, p.y, p.z);
    const geo = new THREE.BufferGeometry();
    geo.setAttribute('position', new THREE.Float32BufferAttribute(v, 3));
    geo.computeVertexNormals();
    this.tub.add(new THREE.Mesh(geo, wall));
    this.tub.add(new THREE.Line(new THREE.BufferGeometry().setFromPoints(rim), line), new THREE.Line(new THREE.BufferGeometry().setFromPoints(foot), line));
    const glow = new THREE.MeshStandardMaterial({ color: 0x10262b, roughness: 0.4, side: THREE.DoubleSide });
    glow.emissive.set(0x2f9c8e).multiplyScalar(0.55);
    this.shade(glow);
    for (const c of o.screens) {
      const g = new THREE.BufferGeometry();
      g.setAttribute('position', new THREE.Float32BufferAttribute([c[0], c[1], c[2], c[0], c[2], c[3]].flat(), 3));
      g.computeVertexNormals();
      this.tub.add(new THREE.Mesh(g, glow));
      this.tub.add(new THREE.LineLoop(new THREE.BufferGeometry().setFromPoints(c.map(p => new THREE.Vector3(...p))), line));
    }
    for (const p of o.sticks) {
      const m = this.shade(new THREE.MeshStandardMaterial({ color: 0x3a4147, roughness: 0.6 }));
      const grip = new THREE.Mesh(new THREE.CylinderGeometry(0.022 * size / 0.8, 0.018 * size / 0.8, 0.16 * size / 0.8, 12), m);
      grip.position.set(p[0], p[1] - 0.08 * size / 0.8, p[2]);
      this.tub.add(grip);
    }
  }

  /**
   * The weapon bays as the game cuts them: the doors' seams on the belly, and when the doors are tried out (the "bay" movement)
   * the doors turned down on their hinges and the bay behind them.
   */
  setBays(list) {
    for (const o of [...this.bays.children]) { this.bays.remove(o); this.disposeObject(o); }      // (their paint and skin pictures are the plane's)
    const shape = (corners, plain, pictures = null) => {
      const geo = new THREE.BufferGeometry();
      geo.setAttribute('position', new THREE.Float32BufferAttribute(corners, 3));
      return skinGeometry(geo, { plain, pictures });
    };
    const mesh = (corners, material) => new THREE.Mesh(shape(corners, true), material);
    for (const b of (list || []).filter(x => x.doors).slice(0, MAX_CUTS - 1)) {
      const g = new THREE.Group(); g.userData.box = b;
      const line = (points, Kind) => {
        const ink = new THREE.LineBasicMaterial({ color: 0x15181a, transparent: true, opacity: 0.85 });
        // Drawn 4 cm nearer than it is: the straight bits between its points dip under a curved belly.
        ink.onBeforeCompile = sh => { sh.vertexShader = sh.vertexShader.replace('#include <project_vertex>', '#include <project_vertex>\n  mvPosition.z += 0.04; gl_Position = projectionMatrix * mvPosition;'); };
        return new Kind(new THREE.BufferGeometry().setFromPoints(points.map(p => new THREE.Vector3(...p))), ink);
      };
      const seams = new THREE.Group(); seams.name = 'seams';
      seams.add(line(b.outline, THREE.LineLoop), line(b.middle, THREE.Line));
      const open = new THREE.Group(); open.name = 'open';
      const own = b.color?.length >= 3 ? b.color : null, dull = (k = 1) => { const m = new THREE.MeshStandardMaterial({ color: 0xb9bdb6, roughness: 0.75 }); if (own) m.color.setRGB(own[0], own[1], own[2], THREE.SRGBColorSpace); m.color.multiplyScalar(k); return this.shade(m); };
      const fit = (host, corners, material) => { if (corners?.length) host.add(mesh(corners, material)); };
      const skins = (host, list) => {
        for (const s of list || []) {
          const def = s.material || paintOf(this.spec), geo = shape(s.corners, false, s.pictures);
          host.add(new THREE.Mesh(geo, this.surfaceMaterial(def)));
          const paint = s.places && this.painted(this.spec) ? this.paintLayer(geo, s.places, this.spec, def) : null;
          if (paint) host.add(paint);
        }
      };
      open.add(mesh(b.inside, dull()));
      fit(open, b.ribs, dull(0.62)); fit(open, b.rails, this.shade(new THREE.MeshStandardMaterial({ color: 0x2b2e30, roughness: 0.6, metalness: 0.3 }))); fit(open, b.pipes, this.shade(new THREE.MeshStandardMaterial({ color: 0x8a8d8c, roughness: 0.45, metalness: 0.7 })));
      skins(open, b.between);      // (the skin between the doors' teeth: all the skin over an open bay is hidden)
      for (const [door, way] of [[b.left, -1], [b.right, 1]]) {
        const d = new THREE.Group(); d.matrixAutoUpdate = false; d.userData.hinge = { at: door.hinge[0], to: door.hinge[1], way };
        d.add(mesh(door.inner, dull())); fit(d, door.ribs, dull(0.62));
        skins(d, door.skin);
        open.add(d);
      }
      g.add(seams, open);
      tilePictures(g);
      this.bays.add(g);
    }
    this.turnBayDoors();
  }

  /** Turns the bay doors as far as they are tried open (95 degrees all the way, as the game's BayDoorFollower). */
  turnBayDoors() {
    const share = clamp01(+this.tries?.bay || 0);
    for (const g of this.bays.children) {
      g.getObjectByName('seams').visible = !(share > 0);
      const open = g.getObjectByName('open'); open.visible = share > 0;
      for (const d of open.children) {
        const h = d.userData.hinge; if (!h) continue;
        const at = new THREE.Vector3(...h.at), axis = new THREE.Vector3(...h.to).sub(at).normalize();
        d.matrix.makeTranslation(at.x, at.y, at.z).multiply(new THREE.Matrix4().makeRotationAxis(axis, h.way * share * 95 * Math.PI / 180))
          .multiply(new THREE.Matrix4().makeTranslation(-at.x, -at.y, -at.z));
        d.matrixWorldNeedsUpdate = true;
      }
    }
    this.cutOpening();
  }

  /** Leaves the open cockpit and the open bays out of every solid outside piece (the pieces are rebuilt on each edit, so this runs after each). */
  cutOpening() {
    const boxes = [this.opening, ...(+this.tries?.bay > 0 ? this.bays.children.map(g => g.userData.box) : [])].filter(Boolean).slice(0, MAX_CUTS);
    // World x is the plane's, mirrored.
    boxes.forEach((o, i) => { this.cuts.low.value[i].set(-o.max[0], o.min[1], o.min[2]); this.cuts.high.value[i].set(-o.min[0], o.max[1], o.max[2]); });
    boxes.forEach((o, i) => this.cuts.narrows.value[i].set(...(o.narrows || [-1e6, 1e6, 0, 0])));
    this.cuts.count.value = boxes.length;
    if (!boxes.length) return;
    for (const [, it] of this.items) {
      if (it.kind !== 'fuselage' && it.kind !== 'shape' && it.kind !== 'opening') continue;
      const item = it.kind === 'opening' ? null : (it.kind === 'shape' ? this.spec?.shapes : this.spec?.fuselages)?.find(x => x.id === it.object.userData.id);
      if (item?.interior || item?.motion || (item?.kind === 'mesh' && this.sourceMeshes[item.mesh_index]?.role === 'interior')) continue;
      it.object.traverse(m => { for (const mat of [].concat(m.material || [])) if (!mat.userData.glass) cutOut(mat, this.cuts); });
    }
  }

  /** One swivelling nozzle, pointing back (the same outline as HoverJets.Mesh), with a line showing where it blows to hover. */
  hoverNozzle(n) {
    const r = n.radius_m, g = new THREE.Group();
    const outline = n.front ? [[0.95, 0.001], [0.8, 0.62], [0.35, 0.98], [-0.1, 1.08], [-0.55, 1.06], [-1.2, 1], [-2.1, 0.92], [-2.15, 0.86], [-1.2, 0.84], [-0.9, 0.001]]
      : [[0.35, 1.16], [0.3, 1.2], [-0.2, 1.18], [-0.8, 1.1], [-1.5, 1], [-1.55, 0.94], [-0.6, 0.98], [-0.2, 0.001]];
    // The lathe turns about y: tipped over, y runs along the plane.
    const body = new THREE.Mesh(new THREE.LatheGeometry(outline.map(([z, q]) => new THREE.Vector2(q * r, z * r)), 28),
      new THREE.MeshStandardMaterial({ color: PART_COLORS.engine, roughness: 0.45, metalness: 0.8, side: THREE.DoubleSide }));
    body.rotation.x = Math.PI / 2;
    const down = new THREE.Line(new THREE.BufferGeometry().setFromPoints([new THREE.Vector3(0, -1.1 * r, 0), new THREE.Vector3(0, -1.1 * r - 2.5 * Math.sqrt(Math.max(0.05, n.share)), 0)]),
      new THREE.LineBasicMaterial({ color: this.colors.blue, transparent: true, opacity: 0.6 }));
    g.add(body, down);
    g.position.set(...n.position);
    return g;
  }

  setMarkersVisible(on) { this.markers.visible = on; this.requestRender(); }

  // ---------------------------------------------------------------- edit-mode overlay

  /**
   * Draws the edit cage. o = { verts: [{ p, sel, act, hide }], edges: [{ a: p, b: p, sel }], faces: [{ c, sel }],
   * lines: [{ pts: [p...], closed, sel }] } in plane space.
   */
  setEditOverlay(o) {
    this.clearGroup(this.overlay, 'edit');
    if (!o) { this.requestRender(); return; }
    const g = new THREE.Group(); g.name = 'edit';
    const c = this.colors;
    // Like Blender: a dark wire for the cage, the signal colour for what's selected, white for the active element.
    const WIRE = [0.043, 0.043, 0.047], RED = [c.red.r, c.red.g, c.red.b], WHITE = [1, 1, 1];
    this.overlayMaterials = [];
    const onTop = !!o.onTop;
    const mat = (M, opts) => { const m = new M({ depthTest: !this.shading.xray && !onTop, transparent: true, ...opts }); this.overlayMaterials.push(m); return m; };
    const edges = o.edges || [];
    if (edges.length) {
      // Typed arrays filled in place: an edit cage can have tens of thousands of edges and is redrawn on every move.
      const pos = new Float32Array(edges.length * 6), col = new Float32Array(edges.length * 6);
      let i = 0;
      for (const e of edges) {
        const k = e.sel ? RED : WIRE;
        pos[i] = e.a[0]; pos[i + 1] = e.a[1]; pos[i + 2] = e.a[2]; pos[i + 3] = e.b[0]; pos[i + 4] = e.b[1]; pos[i + 5] = e.b[2];
        col[i] = col[i + 3] = k[0]; col[i + 1] = col[i + 4] = k[1]; col[i + 2] = col[i + 5] = k[2];
        i += 6;
      }
      const geo = new THREE.BufferGeometry();
      geo.setAttribute('position', new THREE.BufferAttribute(pos, 3));
      geo.setAttribute('color', new THREE.BufferAttribute(col, 3));
      const ls = new THREE.LineSegments(geo, mat(THREE.LineBasicMaterial, { vertexColors: true, opacity: 0.9 }));
      ls.renderOrder = 20;
      g.add(ls);
    }
    for (const l of o.lines || []) {
      const pts = l.pts.map(p => new THREE.Vector3(p[0], p[1], p[2]));
      if (l.closed && pts.length) pts.push(pts[0].clone());
      const line = new THREE.Line(new THREE.BufferGeometry().setFromPoints(pts), mat(THREE.LineBasicMaterial, { color: l.sel ? c.red : new THREE.Color(...WIRE), opacity: l.sel ? 1 : 0.8 }));
      line.renderOrder = 20;
      g.add(line);
    }
    const points = (list, size, colorOf) => {
      const shown = (list || []).filter(v => !v.hide);
      if (!shown.length) return;
      const pos = new Float32Array(shown.length * 3), col = new Float32Array(shown.length * 3);
      shown.forEach((v, j) => { const k = colorOf(v); pos[j * 3] = v.p[0]; pos[j * 3 + 1] = v.p[1]; pos[j * 3 + 2] = v.p[2]; col[j * 3] = k[0]; col[j * 3 + 1] = k[1]; col[j * 3 + 2] = k[2]; });
      const geo = new THREE.BufferGeometry();
      geo.setAttribute('position', new THREE.BufferAttribute(pos, 3));
      geo.setAttribute('color', new THREE.BufferAttribute(col, 3));
      const pts = new THREE.Points(geo, mat(THREE.PointsMaterial, { size, sizeAttenuation: false, vertexColors: true }));
      pts.renderOrder = 21;
      g.add(pts);
    };
    points(o.verts, 7, v => (v.act ? WHITE : v.sel ? RED : WIRE));
    points((o.faces || []).map(f => ({ p: f.c, sel: f.sel })), 6, v => (v.sel ? RED : WIRE));
    this.overlay.add(g);
    this.requestRender();
  }

  /** A thin polyline preview (loop cut, measuring), plane space. */
  setPreviewLine(pts, closed = false, color = null) {
    this.clearGroup(this.overlay, 'preview');
    if (pts?.length) {
      const v = pts.map(p => new THREE.Vector3(p[0], p[1], p[2]));
      if (closed) v.push(v[0].clone());
      const line = new THREE.Line(new THREE.BufferGeometry().setFromPoints(v), new THREE.LineBasicMaterial({ color: color || this.colors.warn, depthTest: false, transparent: true }));
      line.renderOrder = 30; line.name = 'preview';
      this.overlay.add(line);
    }
    this.requestRender();
  }

  /** The proportional-editing radius: a circle facing the camera around a plane-space centre. */
  setPropCircle(center, radius) {
    this.clearGroup(this.scene, 'prop');
    if (center && radius > 0) {
      const pts = [];
      for (let k = 0; k <= 64; k++) { const t = k / 64 * Math.PI * 2; pts.push(new THREE.Vector3(Math.cos(t) * radius, Math.sin(t) * radius, 0)); }
      const ring = new THREE.Line(new THREE.BufferGeometry().setFromPoints(pts), new THREE.LineBasicMaterial({ color: this.colors.text, depthTest: false, transparent: true, opacity: 0.8 }));
      ring.name = 'prop'; ring.renderOrder = 31;
      ring.position.copy(u2w(center));
      ring.quaternion.copy(this.activeRig.camera.quaternion);
      this.scene.add(ring);
    }
    this.requestRender();
  }

  /** The measurement overlay: a box around the selection with its length, span and height. */
  /** Lines, arrows, balls and words on the plane (builder/overlays.js says which). */
  setDrawings(list) {
    clearAndDispose(this.drawn);
    for (const l of this.labels.filter(l => l.drawn)) l.el.remove();
    this.labels = this.labels.filter(l => !l.drawn);
    const V = p => new THREE.Vector3(...p), thick = Math.max(0.02, this.extent * 0.0025);
    const put = (geo, color, see = 1) => { const m = new THREE.Mesh(geo, new THREE.MeshBasicMaterial({ color: this.colors[color], depthTest: false, transparent: true, opacity: see })); m.renderOrder = 9; this.drawn.add(m); return m; };
    const rod = (a, b, r0, r1, color) => { const d = b.clone().sub(a), n = d.length(); if (n < 1e-4) return; const m = put(new THREE.CylinderGeometry(r1, r0, n, 10), color); m.position.copy(a).addScaledVector(d, 0.5); m.quaternion.setFromUnitVectors(new THREE.Vector3(0, 1, 0), d.divideScalar(n)); };
    for (const x of list || []) {
      if (x.kind === 'ball') put(new THREE.SphereGeometry(x.r, 24, 16), x.color, x.see).position.set(...x.at);
      else if (x.kind === 'line') { const a = V(x.from), b = V(x.to), n = x.dashed ? Math.max(1, Math.round(a.distanceTo(b) / (thick * 8))) : 1; for (let i = 0; i < n; i++) rod(a.clone().lerp(b, i / n), a.clone().lerp(b, (i + (n > 1 ? 0.6 : 1)) / n), thick, thick, x.color); }
      else if (x.kind === 'arrow') { const a = V(x.from), b = V(x.to), neck = b.clone().addScaledVector(b.clone().sub(a).normalize(), -thick * 9); rod(a, neck, thick, thick, x.color); rod(neck, b, thick * 3.2, 0, x.color); }
      else if (x.kind === 'words') { const el = document.createElement('div'); el.className = 'measure-label drawn'; el.textContent = x.text; this.container.append(el); this.labels.push({ el, p: x.at, drawn: true, over: !!x.over, w: el.offsetWidth, h: el.offsetHeight }); }
    }
    this.requestRender();
  }

  setMeasure(box) {
    this.clearGroup(this.overlay, 'measure');
    for (const l of this.labels.filter(l => l.measure)) l.el.remove();
    this.labels = this.labels.filter(l => !l.measure);
    if (box) {
      const [a, b] = box;
      const geo = new THREE.EdgesGeometry(new THREE.BoxGeometry(b[0] - a[0] || 1e-3, b[1] - a[1] || 1e-3, b[2] - a[2] || 1e-3));
      const lines = new THREE.LineSegments(geo, new THREE.LineDashedMaterial({ color: this.colors.warn, dashSize: 0.2, gapSize: 0.12, depthTest: false, transparent: true }));
      lines.computeLineDistances();
      lines.position.set((a[0] + b[0]) / 2, (a[1] + b[1]) / 2, (a[2] + b[2]) / 2);
      lines.name = 'measure'; lines.renderOrder = 25;
      this.overlay.add(lines);
      const lab = (text, p) => {
        const el = document.createElement('div');
        el.className = 'measure-label';
        el.textContent = text;
        this.container.append(el);
        this.labels.push({ el, p, measure: true });
      };
      const f = v => `${(Math.round(v * 100) / 100).toFixed(2)} m`;
      lab(`span ${f(b[0] - a[0])}`, [(a[0] + b[0]) / 2, a[1], b[2]]);
      lab(`length ${f(b[2] - a[2])}`, [b[0], a[1], (a[2] + b[2]) / 2]);
      lab(`height ${f(b[1] - a[1])}`, [b[0], (a[1] + b[1]) / 2, b[2]]);
    }
    this.requestRender();
  }

  clearGroup(parent, name) {
    for (const o of [...parent.children]) if (o.name === name) { parent.remove(o); this.disposeObject(o); }
  }

  // ---------------------------------------------------------------- reference images

  setReferences(refs) {
    this.refTextures ||= new Map();
    const sig = JSON.stringify(refs) + '|' + (this.bounds ? [this.bounds.min.toArray(), this.bounds.max.toArray()].join() : '');
    if (sig === this.refSig) return;
    this.refSig = sig;
    clearAndDispose(this.refGroup, new Set(this.refTextures.values()));
    // Pictures no reference uses any more are freed (their GPU copy too).
    const usedImages = new Set(refs.map(r => r.image));
    for (const [img, tex] of this.refTextures) if (!usedImages.has(img)) { tex.dispose(); this.refTextures.delete(img); }
    const b = this.bounds || new THREE.Box3(new THREE.Vector3(-5, -2, -6), new THREE.Vector3(5, 2, 6));
    const margin = Math.max(0.5, this.extent * 0.15);
    for (const r of refs) {
      if (!r.visible || !r.image) continue;
      let tex = this.refTextures.get(r.image);
      if (!tex) {
        tex = new THREE.TextureLoader().load(`/api/references/${encodeURIComponent(r.image)}`, t => {
          t.userData.aspect = t.image.height / t.image.width;
          this.refSig = null; this.setReferences(this.spec?.references || []); this.requestRender();
        });
        tex.colorSpace = THREE.SRGBColorSpace;
        this.refTextures.set(r.image, tex);
      }
      const aspect = tex.userData.aspect || 0.5;
      const w = Math.max(0.1, +r.width_m || 10), h = w * aspect;
      const mat = new THREE.MeshBasicMaterial({ map: tex, transparent: true, opacity: Math.max(0.05, Math.min(1, +r.opacity || 0.5)), side: THREE.DoubleSide, depthWrite: false });
      const mesh = new THREE.Mesh(new THREE.PlaneGeometry(w, h), mat);
      const c = r.center || [0, 0];
      // Plane-space basis (u = image right, v = image up, n = towards the camera), then into world space.
      // World bounds: plane x is world -x, so the plane's extent across x is max(|min.x|, |max.x|).
      const halfX = Math.max(Math.abs(b.min.x), Math.abs(b.max.x));
      let u, v, n, at;
      if (r.view === 'side') { u = [0, 0, 1]; v = [0, 1, 0]; n = [1, 0, 0]; at = [-halfX - margin, c[1], c[0]]; }
      else if (r.view === 'front') { u = [-1, 0, 0]; v = [0, 1, 0]; n = [0, 0, 1]; at = [c[0], c[1], b.min.z - margin]; }
      else { u = [1, 0, 0]; v = [0, 0, 1]; n = [0, 1, 0]; at = [c[0], b.min.y - margin, c[1]]; }
      mesh.quaternion.setFromRotationMatrix(new THREE.Matrix4().makeBasis(u2w(u), u2w(v), u2w(n)));
      mesh.rotateZ((+r.rotation_deg || 0) * Math.PI / 180);
      if (r.flip) mesh.scale.x = -1;
      mesh.position.copy(u2w(at));
      mesh.renderOrder = -5;
      mesh.userData = { refId: r.id, view: r.view || 'top', locked: !!r.locked };
      this.refGroup.add(mesh);
    }
    this.requestRender();
  }

  /** References show in views that look straight along their axis (like Blender's background images). */
  updateReferenceVisibility(rig) {
    const d = rig.offsetDir();
    const dirOf = { top: new THREE.Vector3(0, 1, 0), side: new THREE.Vector3(-1, 0, 0), front: new THREE.Vector3(0, 0, 1) };
    for (const m of this.refGroup.children) m.visible = d.dot(dirOf[m.userData.view] || dirOf.top) > 0.965;
  }

  /** The reference image (id) under the cursor in an aligned view, and the plane point hit. */
  pickReference(clientX, clientY) {
    const vp = this.viewportAt(clientX, clientY);
    this.updateReferenceVisibility(vp.rig);
    const ray = this.raycaster(clientX, clientY, vp);
    const hits = ray.intersectObjects(this.refGroup.children.filter(m => m.visible), false);
    return hits.length ? { id: hits[0].object.userData.refId, locked: hits[0].object.userData.locked, point: w2u(hits[0].point) } : null;
  }

  // ---------------------------------------------------------------- picking

  raycaster(clientX, clientY, vp = this.viewportAt(clientX, clientY)) {
    const rect = this.canvas.getBoundingClientRect();
    const x = clientX - rect.left - vp.x, y = clientY - rect.top - vp.y;
    const ndc = new THREE.Vector2((x / vp.w) * 2 - 1, -(y / vp.h) * 2 + 1);
    const ray = new THREE.Raycaster();
    ray.params.Line.threshold = 0.05;
    ray.setFromCamera(ndc, vp.rig.camera);
    return ray;
  }

  /** The part under the cursor: its key, or null. Hidden and locked parts are skipped. */
  pickObject(clientX, clientY) {
    const ray = this.raycaster(clientX, clientY);
    const fromSeat = this.viewportAt(clientX, clientY).rig.cockpit;   // the seat marker isn't drawn from the pilot's eye
    const objs = [...this.items.entries()].filter(([k]) => !this.hidden.has(k) && !this.locked.has(k) && !(fromSeat && k === 'cockpit:cockpit')).map(([, it]) => it.object);
    const hits = ray.intersectObjects(objs, true);
    for (const h of hits) {
      let o = h.object;
      while (o && !o.userData?.key) o = o.parent;
      if (o) return { key: o.userData.key, point: w2u(h.point), distance: h.distance };
    }
    return null;
  }

  /** Distance from the camera to the first visible surface along the ray through a point (for occlusion tests). */
  surfaceDistance(clientX, clientY, onlyKey = null) {
    const ray = this.raycaster(clientX, clientY);
    const objs = onlyKey ? [this.items.get(onlyKey)?.object].filter(Boolean) : [...this.items.values()].map(it => it.object);
    const hits = ray.intersectObjects(objs, true);
    return hits.length ? hits[0].distance : Infinity;
  }

  /** Camera position (plane space) of the viewport under a point, for occlusion tests. */
  cameraPlanePos(clientX, clientY) { return w2u(this.viewportAt(clientX, clientY).rig.camera.position); }

  /** Where a ray under the cursor meets the plane through `point` with `normal` (both plane space), or null. */
  planeHit(clientX, clientY, point, normal, vp = null) {
    const ray = this.raycaster(clientX, clientY, vp || this.viewportAt(clientX, clientY));
    const n = u2w(normal).normalize();
    const plane = new THREE.Plane().setFromNormalAndCoplanarPoint(n, u2w(point));
    const hit = ray.ray.intersectPlane(plane, new THREE.Vector3());
    return hit ? w2u(hit) : null;
  }

  /** The camera's looking direction in plane space for a viewport (default: the active one). */
  viewDir(rig = this.activeRig) { const f = rig.basis().forward; return [-f.x, f.y, f.z]; }

  /** Keys of parts whose bounding-box centre falls in a client-space rectangle. */
  objectsInRect(r, vp) {
    const out = [];
    for (const [key, it] of this.items) {
      if (this.hidden.has(key) || this.locked.has(key)) continue;
      const box = new THREE.Box3().expandByObject(it.object);
      if (box.isEmpty()) continue;
      const c = w2u(box.getCenter(new THREE.Vector3()));
      const s = this.projectIn(c, vp);
      if (s.visible && s.cx >= r.x0 && s.cx <= r.x1 && s.cy >= r.y0 && s.cy <= r.y1) out.push(key);
    }
    return out;
  }

  /** Projection to client coordinates for a viewport. */
  projectIn(p, vp) {
    const rect = this.canvas.getBoundingClientRect();
    const s = this.project(p, vp);
    return { cx: rect.left + s.x, cy: rect.top + s.y, visible: s.visible, z: s.z };
  }

  /** The world box (plane space [min, max]) of parts, or of everything visible. */
  boxOf(keys = null) {
    const box = new THREE.Box3();
    for (const [key, it] of this.items) if ((!keys || keys.includes(key)) && !this.hidden.has(key)) box.expandByObject(it.object);
    if (box.isEmpty()) return null;
    const a = w2u(box.min), b = w2u(box.max);
    return [[Math.min(a[0], b[0]), a[1], a[2]], [Math.max(a[0], b[0]), b[1], b[2]]];
  }

  // ---------------------------------------------------------------- camera commands

  setView(name) { this.activeRig.setView(name); this.cb.onViewChange?.(); this.requestRender(); }

  /** Cockpit view: the camera at the pilot's eye (plane space), looking forward. Any other view leaves it. */
  setCockpitView(eye) {
    this.activeRig.enterCockpit(u2w(eye));
    this.navDirty = true;
    this.cb.onViewChange?.();
    this.requestRender();
  }
  toggleOrtho() { this.activeRig.toggleOrtho(); this.cb.onViewChange?.(); this.requestRender(); }

  /** Frames a plane-space box (or everything when null) in the active view; all quad views follow. */
  frameBox(box) {
    const b = box ? new THREE.Box3(u2w(box[0]), u2w(box[0])).expandByPoint(u2w(box[1])) : (this.bounds || new THREE.Box3(new THREE.Vector3(-5, -2, -6), new THREE.Vector3(5, 2, 6))).clone();
    const center = b.getCenter(new THREE.Vector3());
    if (b.getSize(new THREE.Vector3()).length() < 0.6) b.expandByScalar(0.3);
    const corners = [0, 1, 2, 3, 4, 5, 6, 7].map(i => new THREE.Vector3(i & 1 ? b.max.x : b.min.x, i & 2 ? b.max.y : b.min.y, i & 4 ? b.max.z : b.min.z));
    const rigs = this.quad ? [this.rig, ...this.quadRigs] : [this.activeRig];
    for (const r of rigs) r.frameCorners(center, corners);
    this.cb.onViewChange?.();
    this.requestRender();
  }

  // ---------------------------------------------------------------- gizmo

  /** Shows the move/rotate/scale gizmo at a plane point (mode null hides it). */
  setGizmo(mode, at) {
    if (!mode || !at) {
      this.gizmo.enabled = false; this.gizmo.visible = false;
      if (this.gizmo.object) this.gizmo.detach();
      this.requestRender();
      return;
    }
    if (this.gizmo.dragging) return;
    this.gizmoProxy.position.copy(u2w(at));
    this.gizmoProxy.quaternion.identity();
    this.gizmoProxy.scale.set(1, 1, 1);
    this.gizmo.setMode(mode);
    if (this.gizmo.object !== this.gizmoProxy) this.gizmo.attach(this.gizmoProxy);
    this.gizmo.enabled = true; this.gizmo.visible = true;
    this.requestRender();
  }

  setGizmoSnap(on) {
    this.gizmo.setTranslationSnap(on ? 0.1 : null);
    this.gizmo.setRotationSnap(on ? THREE.MathUtils.degToRad(5) : null);
    this.gizmo.setScaleSnap(on ? 0.1 : null);
  }

  // ---------------------------------------------------------------- navigation gizmo (top right)

  buildNavGizmo() {
    const wrap = document.createElement('div');
    wrap.className = 'vp-overlay vp-nav';
    wrap.innerHTML = `<canvas width="192" height="192" aria-label="View gizmo: click an axis for that view, drag to orbit" role="button" tabindex="-1"></canvas>
      <button type="button" class="navbtn" data-nav="pan" title="Drag to pan (Shift+middle mouse, or right-drag)" aria-label="Pan the view">${icon('pan')}</button>
      <button type="button" class="navbtn" data-nav="zoom" title="Drag to zoom (mouse wheel)" aria-label="Zoom the view">${icon('search')}</button>
      <button type="button" class="navbtn" data-nav="ortho" title="Perspective / orthographic (Numpad 5)" aria-label="Switch perspective and orthographic">${icon('grid')}</button>`;
    this.container.append(wrap);
    this.navWrap = wrap;
    this.navCanvas = wrap.querySelector('canvas');
    const drag = (el, fn) => el.addEventListener('pointerdown', e => {
      e.preventDefault(); e.stopPropagation();
      el.setPointerCapture(e.pointerId);
      let lx = e.clientX, ly = e.clientY, moved = 0;
      const mv = ev => { const dx = ev.clientX - lx, dy = ev.clientY - ly; lx = ev.clientX; ly = ev.clientY; moved += Math.abs(dx) + Math.abs(dy); fn(dx, dy); this.cb.onViewChange?.(); this.requestRender(); };
      const up = ev => { el.removeEventListener('pointermove', mv); el.removeEventListener('pointerup', up); el.releasePointerCapture?.(ev.pointerId); if (moved < 3) el.dispatchEvent(new CustomEvent('navclick', { detail: ev })); };
      el.addEventListener('pointermove', mv); el.addEventListener('pointerup', up);
    });
    drag(this.navCanvas, (dx, dy) => this.activeRig.orbit(dx, dy));
    this.navCanvas.addEventListener('navclick', e => {
      const ev = e.detail, rect = this.navCanvas.getBoundingClientRect();
      const x = (ev.clientX - rect.left) * 2, y = (ev.clientY - rect.top) * 2;
      const hit = (this.navHits || []).find(h => Math.hypot(h.x - x, h.y - y) < 22);
      if (hit) this.setView(hit.view);
    });
    drag(wrap.querySelector('[data-nav=pan]'), (dx, dy) => this.activeRig.pan(dx, dy, this.size?.h || 600));
    drag(wrap.querySelector('[data-nav=zoom]'), (dx, dy) => this.activeRig.zoom(Math.exp(dy * 0.01)));
    wrap.querySelector('[data-nav=ortho]').addEventListener('click', () => this.toggleOrtho());
  }

  drawNav() {
    const ctx = this.navCanvas.getContext('2d');
    const rig = this.activeRig;
    this.navRigView = rig.yaw + ':' + rig.pitch;
    this.navDirty = false;
    const { right, up, back } = rig.basis();
    ctx.clearRect(0, 0, 192, 192);
    ctx.fillStyle = 'rgba(128,128,128,0.10)';
    ctx.beginPath(); ctx.arc(96, 96, 92, 0, Math.PI * 2); ctx.fill();
    const c = this.colors;
    const axes = [
      { d: [-1, 0, 0], col: c.redCss || '#FF4538', label: 'X', view: 'right', nview: 'left' },   // plane +x = world -x
      { d: [0, 1, 0], col: '#7ccf7a', label: 'Y', view: 'top', nview: 'bottom' },
      { d: [0, 0, 1], col: '#5B9BE6', label: 'Z', view: 'front', nview: 'back' },
    ];
    const items = [];
    for (const a of axes) {
      const v = new THREE.Vector3(...a.d);
      const sx = v.dot(right), sy = v.dot(up), depth = v.dot(back);
      items.push({ x: 96 + sx * 62, y: 96 - sy * 62, depth, a, pos: true });
      items.push({ x: 96 - sx * 62, y: 96 + sy * 62, depth: -depth, a, pos: false });
    }
    items.sort((p, q) => p.depth - q.depth);
    this.navHits = [];
    for (const it of items) {
      if (it.pos) { ctx.strokeStyle = it.a.col; ctx.lineWidth = 4; ctx.beginPath(); ctx.moveTo(96, 96); ctx.lineTo(it.x, it.y); ctx.stroke(); }
      ctx.beginPath(); ctx.arc(it.x, it.y, it.pos ? 17 : 13, 0, Math.PI * 2);
      if (it.pos) { ctx.fillStyle = it.a.col; ctx.fill(); }
      else { ctx.fillStyle = 'rgba(0,0,0,0.35)'; ctx.fill(); ctx.strokeStyle = it.a.col; ctx.lineWidth = 3; ctx.stroke(); }
      if (it.pos) { ctx.fillStyle = '#000'; ctx.font = 'bold 20px Bahnschrift, Segoe UI, sans-serif'; ctx.textAlign = 'center'; ctx.textBaseline = 'middle'; ctx.fillText(it.a.label, it.x, it.y + 1); }
      this.navHits.push({ x: it.x, y: it.y, view: it.pos ? it.a.view : it.a.nview });
    }
  }

  // ---------------------------------------------------------------- pointer: navigation here, the rest via callbacks

  setupPointer() {
    const el = this.canvas;
    let nav = null;        // { mode: 'orbit' | 'pan', x, y, button, rig, moved }
    let rightDown = null;
    el.addEventListener('contextmenu', e => e.preventDefault());

    el.addEventListener('pointerdown', e => {
      if (this.lentOut) return;
      el.focus({ preventScroll: true });
      const vp = this.viewportAt(e.clientX, e.clientY);
      this.focusRig = vp.rig;
      if (this.gizmo.enabled && this.gizmo.axis) return;          // the gizmo takes it
      if (this.cb.onPointerDown?.(e, vp)) { e.preventDefault(); return; }
      const orbit = e.button === 1 && !e.shiftKey && !e.ctrlKey || e.button === 0 && e.altKey && !e.shiftKey;
      const pan = e.button === 1 && e.shiftKey || e.button === 0 && e.altKey && e.shiftKey;
      const zoom = e.button === 1 && e.ctrlKey;
      if (orbit || pan || zoom) {
        e.preventDefault();
        el.setPointerCapture(e.pointerId);
        nav = { mode: zoom ? 'zoom' : pan ? 'pan' : 'orbit', x: e.clientX, y: e.clientY, rig: vp.rig, vp };
        return;
      }
      if (e.button === 2) {
        el.setPointerCapture(e.pointerId);
        rightDown = { x: e.clientX, y: e.clientY, lx: e.clientX, ly: e.clientY, moved: 0, rig: vp.rig, vp };
        return;
      }
      if (e.button === 0) { el.setPointerCapture(e.pointerId); this.cb.onLeftDown?.(e, vp); }
    });

    el.addEventListener('pointermove', e => {
      if (this.lentOut) return;
      if (nav) {
        const dx = e.clientX - nav.x, dy = e.clientY - nav.y;
        nav.x = e.clientX; nav.y = e.clientY;
        if (nav.mode === 'orbit') nav.rig.orbit(dx, dy);
        else if (nav.mode === 'pan') nav.rig.pan(dx, dy, nav.vp.h);
        else nav.rig.zoom(Math.exp(dy * 0.01));
        this.cb.onViewChange?.();
        this.requestRender();
        return;
      }
      if (rightDown) {
        const dx = e.clientX - rightDown.lx, dy = e.clientY - rightDown.ly;
        rightDown.lx = e.clientX; rightDown.ly = e.clientY;
        rightDown.moved += Math.abs(dx) + Math.abs(dy);
        if (rightDown.moved > 4) { rightDown.rig.pan(dx, dy, rightDown.vp.h); this.cb.onViewChange?.(); this.requestRender(); }
        return;
      }
      if (this.quad && !this.gizmo.dragging) {
        const vp = this.viewportAt(e.clientX, e.clientY);
        if (this.gizmoRig !== vp.rig) { this.gizmoRig = vp.rig; this.requestRender(); }
      }
      this.cb.onPointerMove?.(e);
    });

    const end = e => {
      if (this.lentOut) return;
      if (nav) { nav = null; el.releasePointerCapture?.(e.pointerId); return; }
      if (rightDown) {
        const r = rightDown; rightDown = null;
        el.releasePointerCapture?.(e.pointerId);
        if (r.moved <= 4) this.cb.onRightClick?.(e);
        return;
      }
      this.cb.onPointerUp?.(e);
    };
    el.addEventListener('pointerup', end);
    el.addEventListener('pointercancel', end);

    el.addEventListener('wheel', e => {
      e.preventDefault();
      if (this.lentOut) return;
      if (this.cb.onWheel?.(e)) return;
      const vp = this.viewportAt(e.clientX, e.clientY);
      this.focusRig = vp.rig;
      const factor = Math.exp(Math.sign(e.deltaY) * Math.min(Math.abs(e.deltaY), 120) * 0.0016);
      vp.rig.zoom(factor);
      this.cb.onViewChange?.();
      this.requestRender();
    }, { passive: false });
  }
}

// ---------------------------------------------------------------- helpers

// A part's signature for 'did it change?': its JSON, with a shape's (possibly huge) vertex and face lists stood in for by
// the identity of the arrays. Edits always put new arrays there, so a new array means new geometry.
const arrayIds = new WeakMap();
let nextArrayId = 1;
function signature(item) {
  if (!Array.isArray(item.vertices)) return JSON.stringify(item);
  const id = a => { if (!Array.isArray(a)) return 0; let n = arrayIds.get(a); if (!n) { n = nextArrayId++; arrayIds.set(a, n); } return n; };
  return JSON.stringify(item, (k, val) => (k === 'vertices' || k === 'faces' || k === 'face_materials' || k === 'face_uvs' ? `#${id(val)}` : val));
}

/** Finished wing pieces (wingshape.js) as one mesh. */
function joined(meshes) {
  const n = k => meshes.reduce((a, m) => a + m[k].length, 0);
  const pos = new Float32Array(n('positions')), nor = new Float32Array(pos.length), uv = new Float32Array(n('uvs')), idx = new Uint32Array(n('indices'));
  let v = 0, x = 0;
  for (const m of meshes) {
    pos.set(m.positions, v * 3); nor.set(m.normals, v * 3); uv.set(m.uvs, v * 2);
    for (const i of m.indices) idx[x++] = i + v;
    v += m.positions.length / 3;
  }
  const geo = new THREE.BufferGeometry();
  geo.setAttribute('position', new THREE.BufferAttribute(pos, 3));
  geo.setAttribute('normal', new THREE.BufferAttribute(nor, 3));
  geo.setAttribute('uv', new THREE.BufferAttribute(uv, 2));
  geo.setIndex(new THREE.BufferAttribute(idx, 1));
  return geo;
}

let checker = null;
function checkerTexture() {
  if (checker) return checker;
  const c = document.createElement('canvas');
  c.width = c.height = 64;
  const g = c.getContext('2d');
  g.fillStyle = '#ffffff'; g.fillRect(0, 0, 64, 64);
  g.fillStyle = '#111111'; g.fillRect(0, 0, 32, 32); g.fillRect(32, 32, 32, 32);
  checker = new THREE.CanvasTexture(c);
  checker.colorSpace = THREE.SRGBColorSpace;
  return checker;
}

export { VIEWS, CENTRE_TOL, meshCenter };

/** Removes every child of a group and frees what they hold on the GPU: geometries, materials and textures (except shared ones). */
function clearAndDispose(group, keepTextures = new Set()) {
  for (const child of [...group.children]) {
    child.traverse(o => {
      o.geometry?.dispose?.();
      for (const m of [].concat(o.material || [])) {
        if (m.map && !keepTextures.has(m.map) && !isSkinTexture(m.map)) m.map.dispose();
        m.dispose();
      }
    });
  }
  group.clear();
}
