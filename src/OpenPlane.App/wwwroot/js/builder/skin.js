// Skin detail in the 3D view: panel lines, rivets, hatches and wear over the paint, as the game draws them. The tile comes
// from the app (OpenPlane.Core's Skin/SkinTexture.cs makes it for both); meshes get coordinates in metres along the surface.
import * as THREE from 'three';

export const TILE_M = 4, PLAIN_AT = 0.08, PLAIN_BELOW_M = 0.9;
export const SKIN_STYLES = [['panels', 'Panel lines'], ['riveted', 'Riveted metal'], ['stealth', 'Stealth panels'], ['smooth', 'Smooth']];
export const WEAR_LEVELS = [[0, 'Factory new'], [1, 'In service'], [2, 'Worn']];
const LEVEL = 0.95, SHINE_LEVEL = 0.9, CREASE = Math.cos(50 * Math.PI / 180);
const isStyle = s => SKIN_STYLES.some(([k]) => k === s);

/** The skin detail a material is drawn with (as DesignMaterials.SkinOf). */
export function skinOf(spec, def) {
  if (def?.kind && def.kind !== 'paint') return 'smooth';
  if (hasPictures(def)) return 'smooth';   // its pictures are its detail
  if (isStyle(def?.skin)) return def.skin;
  if (def?.finish) return 'smooth';
  return isStyle(spec?.paint?.skin) ? spec.paint.skin : 'panels';
}
/** Whether a material has pictures of its own (laid on by a part's places on them). */
export const hasPictures = def => !!(def?.picture || def?.normal_picture || def?.metal_picture || def?.glow_picture);
export const wearOf = spec => Math.max(0, Math.min(2, Math.round(spec?.paint?.wear ?? 1)));

const tiles = new Map();   // "style|wear" -> { shade, normal, ready }

/** The two pictures of a tile; plain until they arrive, then `done` is called. */
export function skinTile(style, wear, anisotropy, done) {
  const key = `${style}|${wear}`;
  let t = tiles.get(key);
  if (!t) {
    const make = (px, srgb) => {
      const x = new THREE.DataTexture(new Uint8Array(px), 1, 1, THREE.RGBAFormat);
      x.wrapS = x.wrapT = THREE.RepeatWrapping;
      x.magFilter = THREE.LinearFilter; x.minFilter = THREE.LinearMipmapLinearFilter;
      x.generateMipmaps = true; x.anisotropy = anisotropy;
      x.repeat.set(1 / TILE_M, 1 / TILE_M);
      if (srgb) x.colorSpace = THREE.SRGBColorSpace;
      x.needsUpdate = true;
      return x;
    };
    t = { shade: make([242, 242, 242, 230], true), normal: make([128, 128, 255, 255], false), waiting: [] };
    // The same pictures laid by a mesh's second coordinates, for paint (its first ones are its place on the paint sheet).
    for (const k of ['shade', 'normal']) { const c = t[k].clone(); c.channel = 1; c.needsUpdate = true; t[`${k}1`] = c; }
    tiles.set(key, t);
    fetch(`/api/skin/${style}/${wear}`).then(r => (r.ok ? r.arrayBuffer() : Promise.reject(new Error(r.status)))).then(buf => {
      const half = buf.byteLength / 2, n = Math.round(Math.sqrt(half / 4));
      for (const [tex, at] of [[t.shade, 0], [t.shade1, 0], [t.normal, half], [t.normal1, half]]) {
        tex.dispose();   // the plain 1-pixel version
        tex.image = { data: new Uint8Array(buf, at, half), width: n, height: n };
        tex.needsUpdate = true;
      }
      t.waiting.forEach(f => f()); t.waiting = null;
    }).catch(() => { t.waiting = null; tiles.delete(key); });
  }
  if (t.waiting && done) t.waiting.push(done);
  return t;
}
export const isSkinTexture = tex => [...tiles.values()].some(t => t.shade === tex || t.normal === tex || t.shade1 === tex || t.normal1 === tex);

/** Lit paint with a skin tile: the tile's alpha is how shiny the paint is there. */
export class SkinMaterial extends THREE.MeshStandardMaterial {
  constructor(o) {
    super(o);
    this.onBeforeCompile = shader => {
      shader.fragmentShader = shader.fragmentShader.replace('#include <roughnessmap_fragment>',
        `float roughnessFactor = roughness;
#ifdef USE_MAP
  roughnessFactor = 1.0 - (1.0 - roughness) * min(1.1, sampledDiffuseColor.a / ${SHINE_LEVEL.toFixed(2)});
#endif`);
    };
  }
  customProgramCacheKey() { return 'openplane-skin'; }
}

export function skinMaterial(color, def, style, wear, anisotropy, done) {
  const t = skinTile(style, wear, anisotropy, done);
  const m = new SkinMaterial({ color: color.clone(), map: t.shade, normalMap: t.normal });
  // The tile shows unmarked paint a little dark, to leave room for brighter panels.
  const lin = ((LEVEL + 0.055) / 1.055) ** 2.4;
  m.color.multiplyScalar(1 / lin);
  return m;
}

/**
 * What is painted on the plane: the paint sheet's colours with the skin's panel lines, rivets and wear over them. The mesh
 * has its places on the sheet as `uv` and its skin coordinates as `uv1`.
 */
export class PaintMaterial extends THREE.MeshStandardMaterial {
  constructor({ sheet = null, relief = null, style = 'smooth', wear = 0, anisotropy = 1, done = null, ...o } = {}) {
    super(o);
    if (sheet) this.map = sheet;
    this.tile = style === 'smooth' ? null : skinTile(style, wear, anisotropy, done);
    this.reliefHere = { value: null };
    this.setRelief(relief);
    this.onBeforeCompile = shader => {
      if (this.reliefHere.value) embossed(shader, this.reliefHere, !!this.tile);
      if (!this.tile) return;
      shader.uniforms.skinShade = { value: this.tile.shade1 };
      shader.fragmentShader = shader.fragmentShader
        .replace('#include <common>', '#include <common>\nuniform sampler2D skinShade;')
        .replace('#include <map_fragment>', `#include <map_fragment>
  vec4 skinHere = texture2D(skinShade, vNormalMapUv);
  diffuseColor.rgb *= skinHere.rgb * ${(1 / ((LEVEL + 0.055) / 1.055) ** 2.4).toFixed(4)};`)
        .replace('#include <roughnessmap_fragment>', `float roughnessFactor = 1.0 - (1.0 - roughness) * min(1.1, skinHere.a / ${SHINE_LEVEL.toFixed(2)});`);
    };
  }
  /** The bumps and the shine of the paint (paint.js relief), laid like the sheet; null for none. */
  setRelief(t) {
    if (!!t !== !!this.reliefHere.value) this.needsUpdate = true;
    this.reliefHere.value = t || null;
    this.normalMap = this.tile?.normal1 || t || null;
  }
  copy(from) { super.copy(from); this.tile = from.tile; this.reliefHere = { value: from.reliefHere?.value || null }; return this; }
  customProgramCacheKey() { return `openplane-paint${this.tile ? '-skin' : ''}${this.reliefHere?.value ? '-relief' : ''}`; }
}

/** Reads the paint's relief picture in the shader. The numbers are those of OpenPlane.Core's Skin/PaintShine.cs, so the game shows the same. */
function embossed(shader, relief, tiled) {
  shader.uniforms.paintRelief = relief;
  shader.fragmentShader = shader.fragmentShader
    .replace('#include <common>', '#include <common>\nuniform sampler2D paintRelief;')
    .replace('#include <map_fragment>', '#include <map_fragment>\n  vec4 reliefHere = texture2D(paintRelief, vMapUv);\n  float bareHere = max(0.0, reliefHere.b * 255.0 - 128.0) / 127.0, dullHere = max(0.0, 128.0 - reliefHere.b * 255.0) / 128.0;')
    .replace('#include <metalnessmap_fragment>', `#include <metalnessmap_fragment>
  metalnessFactor = mix(metalnessFactor, 0.92, bareHere);
  roughnessFactor = 1.0 - mix(1.0 - roughnessFactor, 0.66, bareHere) * (1.0 - 0.75 * dullHere);`)
    .replace('#include <normal_fragment_maps>', `${tiled ? '#include <normal_fragment_maps>' : ''}
  vec3 reliefN = vec3((reliefHere.xy * 255.0 - 128.0) / 127.0, 0.0);
  reliefN.z = sqrt(max(0.0, 1.0 - dot(reliefN.xy, reliefN.xy)));
  normal = normalize(getTangentFrame(- vViewPosition, normal, vMapUv) * reliefN);`);
}

/** How many openings can be cut out of the drawn plane at once: the cockpit's and the weapon bays'. */
export const MAX_CUTS = 8;

/** The boxes nothing is drawn in, in the plane's own space, shared by every material they are cut out of: fill `low` and `high` (and `narrows`: a box can narrow behind and ahead of two places along it, by so much a side for every metre), set `count`; `into` takes the world to that space (while the plane flies). */
export function cutBoxes() {
  const corners = () => ({ value: Array.from({ length: MAX_CUTS }, () => new THREE.Vector3()) });
  return { low: corners(), high: corners(), narrows: { value: Array.from({ length: MAX_CUTS }, () => new THREE.Vector4(-1e6, 1e6, 0, 0)) }, count: { value: 0 }, into: { value: new THREE.Matrix4() } };
}

const cuttable = new WeakSet();     // (a copy of a material doesn't take its shader change with it, so it isn't in here either)
/** Leaves the parts of whatever this material draws that lie in one of the boxes out. */
export function cutOut(material, boxes) {
  if (cuttable.has(material)) return;
  cuttable.add(material);
  const change = material.onBeforeCompile, key = material.customProgramCacheKey;
  material.onBeforeCompile = function (shader, renderer) {
    change.call(this, shader, renderer);
    shader.uniforms.cutLow = boxes.low; shader.uniforms.cutHigh = boxes.high; shader.uniforms.cutNarrows = boxes.narrows; shader.uniforms.cutCount = boxes.count; shader.uniforms.cutInto = boxes.into;
    shader.vertexShader = shader.vertexShader.replace('#include <common>', '#include <common>\nuniform mat4 cutInto;\nvarying vec3 vCutAt;')
      .replace('#include <project_vertex>', '#include <project_vertex>\n  vCutAt = (cutInto * modelMatrix * vec4(transformed, 1.0)).xyz;');
    shader.fragmentShader = shader.fragmentShader
      .replace('#include <common>', `#include <common>\nuniform vec3 cutLow[${MAX_CUTS}];\nuniform vec3 cutHigh[${MAX_CUTS}];\nuniform vec4 cutNarrows[${MAX_CUTS}];\nuniform int cutCount;\nvarying vec3 vCutAt;`)
      .replace('#include <clipping_planes_fragment>', `#include <clipping_planes_fragment>
  for (int i = 0; i < ${MAX_CUTS}; i++) if (i < cutCount && all(greaterThan(vCutAt, cutLow[i])) && all(lessThan(vCutAt, cutHigh[i]))
    && abs(vCutAt.x - 0.5 * (cutLow[i].x + cutHigh[i].x)) < 0.5 * (cutHigh[i].x - cutLow[i].x) - max(0.0, cutNarrows[i].x - vCutAt.z) * cutNarrows[i].z - max(0.0, vCutAt.z - cutNarrows[i].y) * cutNarrows[i].w) discard;`);
  };
  material.customProgramCacheKey = function () { return `${key.call(this)}|cut`; };
  material.needsUpdate = true;
}

/**
 * Splits a mesh into flat-shaded corners with smooth normals across gentle bends (less than 50 degrees, as the game's
 * DesignVisuals), and skin coordinates in metres: along the plane and across, looking from the side each face turns to most.
 * `toPlane` places a point of the mesh in the plane, so parts line up; `plain` leaves the skin detail out.
 */
export function skinGeometry(source, { toPlane = null, plain = false, pictures = null } = {}) {
  const src = source.getAttribute('position').array, idx = source.index ? source.index.array : null;
  const corners = idx ? idx.length : src.length / 3, tris = corners / 3 | 0;
  const pos = new Float32Array(tris * 9), nor = new Float32Array(tris * 9), uv = new Float32Array(tris * 6);
  const face = new Float32Array(tris * 3), unit = new Float32Array(tris * 3);
  for (let i = 0; i < tris * 3; i++) { const s = (idx ? idx[i] : i) * 3; pos[i * 3] = src[s]; pos[i * 3 + 1] = src[s + 1]; pos[i * 3 + 2] = src[s + 2]; }
  for (let t = 0; t < tris; t++) {
    const o = t * 9;
    const ax = pos[o + 3] - pos[o], ay = pos[o + 4] - pos[o + 1], az = pos[o + 5] - pos[o + 2];
    const bx = pos[o + 6] - pos[o], by = pos[o + 7] - pos[o + 1], bz = pos[o + 8] - pos[o + 2];
    const x = ay * bz - az * by, y = az * bx - ax * bz, z = ax * by - ay * bx, l = Math.sqrt(x * x + y * y + z * z);
    face[t * 3] = x; face[t * 3 + 1] = y; face[t * 3 + 2] = z;
    if (l > 1e-12) { unit[t * 3] = x / l; unit[t * 3 + 1] = y / l; unit[t * 3 + 2] = z / l; }
  }
  // Corners at the same point (to half a millimetre), as chains in a hash table.
  const size = 1 << Math.ceil(Math.log2(Math.max(16, tris * 6))), head = new Int32Array(size).fill(-1), next = new Int32Array(tris * 3);
  const kx = new Int32Array(tris * 3), ky = new Int32Array(tris * 3), kz = new Int32Array(tris * 3);
  const slot = i => ((kx[i] * 73856093) ^ (ky[i] * 19349663) ^ (kz[i] * 83492791)) & (size - 1);
  for (let i = 0; i < tris * 3; i++) {
    kx[i] = Math.round(pos[i * 3] * 2000); ky[i] = Math.round(pos[i * 3 + 1] * 2000); kz[i] = Math.round(pos[i * 3 + 2] * 2000);
    const s = slot(i); next[i] = head[s]; head[s] = i;
  }
  for (let i = 0; i < tris * 3; i++) {
    const t = (i / 3 | 0) * 3, ux = unit[t], uy = unit[t + 1], uz = unit[t + 2];
    let x = 0, y = 0, z = 0;
    for (let j = head[slot(i)]; j >= 0; j = next[j]) {
      if (kx[j] !== kx[i] || ky[j] !== ky[i] || kz[j] !== kz[i]) continue;
      const q = (j / 3 | 0) * 3;
      if (unit[q] * ux + unit[q + 1] * uy + unit[q + 2] * uz >= CREASE) { x += face[q]; y += face[q + 1]; z += face[q + 2]; }
    }
    const l = Math.sqrt(x * x + y * y + z * z);
    if (l > 1e-12) { nor[i * 3] = x / l; nor[i * 3 + 1] = y / l; nor[i * 3 + 2] = z / l; } else { nor[i * 3] = ux; nor[i * 3 + 1] = uy || 1; nor[i * 3 + 2] = uz; }
  }
  if (plain) uv.fill(PLAIN_AT); else metres(pos, uv, toPlane);
  const g = new THREE.BufferGeometry();
  g.setAttribute('position', new THREE.BufferAttribute(pos, 3));
  g.setAttribute('normal', new THREE.BufferAttribute(nor, 3));
  g.setAttribute('uv', new THREE.BufferAttribute(uv, 2));
  if (pictures) g.setAttribute('uv1', new THREE.BufferAttribute(Float32Array.from(pictures), 2));   // (corner by corner, as the triangles are listed)
  for (const gr of source.groups || []) g.addGroup(gr.start, gr.count, gr.materialIndex);
  g.userData = { ...source.userData };
  return g;
}

/** Metres along the plane and across each face, for corners listed triangle by triangle. */
function metres(pos, uv, toPlane) {
  const at = p => (toPlane ? toPlane(p) : p);
  for (let t = 0; t < uv.length / 6; t++) {
    const o = t * 9, p = [0, 3, 6].map(k => at([pos[o + k], pos[o + k + 1], pos[o + k + 2]]));
    const a = p[1].map((v, k) => v - p[0][k]), b = p[2].map((v, k) => v - p[0][k]);
    const x = Math.abs(a[1] * b[2] - a[2] * b[1]), y = Math.abs(a[2] * b[0] - a[0] * b[2]), z = Math.abs(a[0] * b[1] - a[1] * b[0]);
    for (let k = 0; k < 3; k++) {
      uv[t * 6 + k * 2] = z > 2 * Math.max(x, y) ? p[k][1] : p[k][2];
      uv[t * 6 + k * 2 + 1] = z > 2 * Math.max(x, y) ? p[k][0] : x > y ? p[k][1] : p[k][0];
    }
  }
}

/** On a part without places of its own on its material's pictures they repeat every so many metres (MaterialDef.PictureM). */
export const PICTURE_M = 2;

/** Gives the drawn pieces of a part that need them such places. */
export function tilePictures(root) {
  root.traverse(o => {
    if (!o.isMesh || !o.geometry || o.geometry.attributes.uv1 || ![].concat(o.material).some(m => m.userData.pictured)) return;
    const { position, uv } = o.geometry.attributes, at = new Float32Array(position.count * 2), v = new THREE.Vector3();
    if (o.geometry.index) { if (uv) at.set(uv.array.subarray(0, at.length)); }      // (wing pieces come with theirs in metres)
    else { if (o.matrixAutoUpdate) o.updateMatrix(); metres(position.array, at, p => v.set(p[0], p[1], p[2]).applyMatrix4(o.matrix).toArray()); }
    o.geometry.setAttribute('uv1', new THREE.BufferAttribute(at.map(x => x / PICTURE_M), 2));
  });
}

/** Corner-to-corner size of a mesh's points. */
export function sizeOf(points) {
  const lo = [Infinity, Infinity, Infinity], hi = [-Infinity, -Infinity, -Infinity];
  for (let i = 0; i < points.length; i++) { const k = i % 3, v = points[i]; if (v < lo[k]) lo[k] = v; if (v > hi[k]) hi[k] = v; }
  return points.length ? Math.hypot(hi[0] - lo[0], hi[1] - lo[1], hi[2] - lo[2]) : 0;
}

/** A soft sky and ground for the paint, metal and glass to reflect. */
export function skyEnvironment(renderer) {
  const scene = new THREE.Scene();
  const sky = new THREE.Mesh(new THREE.SphereGeometry(50, 48, 24), new THREE.ShaderMaterial({
    side: THREE.BackSide, depthWrite: false,
    vertexShader: 'varying vec3 d; void main() { d = normalize(position); gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0); }',
    fragmentShader: `varying vec3 d; void main() {
      vec3 n = normalize(d);
      vec3 up = mix(vec3(0.95, 0.97, 1.0), vec3(0.32, 0.44, 0.62), pow(max(n.y, 0.0), 0.55));
      vec3 down = mix(vec3(0.55, 0.53, 0.50), vec3(0.16, 0.16, 0.17), pow(max(-n.y, 0.0), 0.4));
      vec3 c = mix(down, up, smoothstep(-0.03, 0.03, n.y));
      float s = max(dot(n, normalize(vec3(-0.45, 0.75, 0.5))), 0.0);
      c += vec3(1.0, 0.95, 0.86) * (pow(s, 24.0) * 1.2 + smoothstep(0.985, 0.995, s) * 14.0);
      gl_FragColor = vec4(c, 1.0); }`,
  }));
  scene.add(sky);
  const p = new THREE.PMREMGenerator(renderer);
  const env = p.fromScene(scene, 0.02).texture;
  p.dispose(); sky.geometry.dispose(); sky.material.dispose();
  return env;
}
