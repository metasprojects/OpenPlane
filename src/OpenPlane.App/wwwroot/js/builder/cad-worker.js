// Reads a CAD file beside the page (cad.js starts it and ends it again, which gives its memory back).
const PLACE = new URL('../../vendor/occt/', self.location.href).href;
importScripts(PLACE + 'occt-import-js.js');
self.onmessage = async e => {
  const { kind, bytes, name, how } = e.data;
  try {
    const [{ toGlb, pointsTo }, occt] = await Promise.all([import('./cad.js'), self.occtimportjs({ locateFile: f => PLACE + f, print: () => {} })]);
    const read = occt.ReadFile(kind, new Uint8Array(bytes), how), empty = !read?.meshes?.length;
    // (A BREP file says no unit: CAD programs write millimetres. An IGES file without colours comes out black.)
    const glb = toGlb(read, name, { scale: kind === 'brep' ? 0.001 : 1, blackIsNone: kind === 'iges', others: empty && kind === 'step' ? pointsTo(new TextDecoder().decode(bytes)) : [] }).buffer;
    self.postMessage({ glb }, [glb]);
  } catch (x) { self.postMessage({ error: x instanceof Error && /CAD file/.test(x.message) ? x.message : null }); }
};
