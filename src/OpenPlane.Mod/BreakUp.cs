using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using OpenPlane.Core.Physics;
using UnityEngine;

namespace OpenPlane.Mod
{
    /// <summary>
    /// How a design breaks and burns. Its body is drawn in one piece on the plane's root, but the game takes a plane apart: at the
    /// first break the drawing is cut up, and each piece goes with the game part it lies on (each bit of skin with exactly one).
    /// Its own paint darkens with the damage of the part it is on, as the game's own skin does.
    /// </summary>
    internal sealed class BreakUp : MonoBehaviour
    {
        // Public, so that Unity carries them over to the planes spawned from the prefab.
        public Transform? Visual;
        public MeshRenderer? HullInside;
        public Material? Skin;
        /// <summary>Never shown (the wings of a plane on its own airframe, drawn piece by piece instead): not part of a wreck either.</summary>
        public List<MeshRenderer> Unused = new List<MeshRenderer>();

        private sealed class Piece
        {
            public UnitPart Part = null!;
            public BreakLines.Box Box;
            public Vector3 At; public Quaternion Turn;      // the drawing, seen from the part at rest
            public readonly List<Renderer> Shown = new List<Renderer>();
            public float Burn = -1f;
            public bool Takes, Gone;
        }

        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor"), PlainColor = Shader.PropertyToID("_Color"), Emission = Shader.PropertyToID("_EmissionColor"), HitPoints = Shader.PropertyToID("_HitPoints");
        private static readonly AccessTools.FieldRef<UnitPart, bool> Fragmented = AccessTools.FieldRefAccess<UnitPart, bool>("fragmented");
        private static readonly AccessTools.FieldRef<UnitPart, GameObject[]> Falls = AccessTools.FieldRefAccess<UnitPart, GameObject[]>("disintegrateObjects");
        private static readonly AccessTools.FieldRef<UnitPart, DamageMaterial> Damage = AccessTools.FieldRefAccess<UnitPart, DamageMaterial>("damageMaterial");
        private readonly List<Piece> _pieces = new List<Piece>();
        private Piece? _body;
        private bool _broke, _cut, _hurt;
        internal string Report = "whole";

        internal static void Fit(GameObject prefab, Aircraft aircraft, Material? skin, List<string> notes)
        {
            var visual = prefab.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "OpenPlane Visual");
            if (visual == null) return;
            var b = aircraft.gameObject.AddComponent<BreakUp>();
            b.Visual = visual; b.Skin = skin;
            b.HullInside = prefab.GetComponentsInChildren<MeshRenderer>(true).FirstOrDefault(r => r.name == "OpenPlane Hull Inside");
            b.Unused = visual.GetComponentsInChildren<MeshRenderer>(true).Where(r => !r.enabled).ToList();
            notes.Add("breaks up along the game's parts, paint burns with them");
        }

        private void Start()
        {
            var plane = GetComponent<Aircraft>();
            if (Visual == null || plane == null || plane.partLookup == null) return;
            try
            {
                foreach (var part in plane.partLookup.Where(p => p != null).Distinct().ToList())
                {
                    var p = new Piece { Part = part, At = part.transform.InverseTransformPoint(Visual.position), Turn = Quaternion.Inverse(part.transform.rotation) * Visual.rotation };
                    // A wing piece of the design's own airframe has its own drawing on it already; gear and hinged surfaces aren't body.
                    bool drawn = part.transform.Cast<Transform>().Any(t => t.name.StartsWith("OpenPlane drawn ", StringComparison.Ordinal));
                    if (part is AeroPart && !drawn && BoxOf(part) is BreakLines.Box box) { p.Box = box; p.Takes = true; }
                    foreach (var r in part.GetComponentsInChildren<MeshRenderer>(true))
                        if (Ours(r) && r.GetComponentInParent<UnitPart>(true) == part) p.Shown.Add(r);
                    _pieces.Add(p);
                    if (part.gameObject == gameObject) _body = p;
                    part.OnDetach += Broke;
                    part.onApplyDamage += Hurt;
                }
                if (_body == null) _body = _pieces.FirstOrDefault(p => p.Part == plane.cockpit) ?? _pieces.FirstOrDefault();
                foreach (var r in Visual.GetComponentsInChildren<MeshRenderer>(true)) if (_body != null && !_body.Shown.Contains(r)) _body.Shown.Add(r);
            }
            catch (Exception e) { Plugin.Log.LogWarning("Break-up: " + e.Message); _pieces.Clear(); }
        }

        private void OnDestroy()
        {
            foreach (var p in _pieces) if (p.Part != null) { p.Part.OnDetach -= Broke; p.Part.onApplyDamage -= Hurt; }
        }

        private void Broke(UnitPart part) { _broke = _hurt = true; }
        private void Hurt(UnitPart.OnApplyDamage damage) { _hurt = true; }

        private void LateUpdate()
        {
            if (!_hurt) return;
            _hurt = false;
            try
            {
                if (_broke) { _broke = false; TakeApart(); }
                BurnAll();
            }
            catch (Exception e) { Plugin.Log.LogWarning("Break-up: " + e.Message); }
        }

        private bool Ours(Renderer r)
        {
            for (var t = r.transform; t != null && t != transform; t = t.parent)
                if (t.name.StartsWith("OpenPlane", StringComparison.Ordinal)) return !t.name.StartsWith("OpenPlane flame", StringComparison.Ordinal) && !t.name.StartsWith("OpenPlane glow", StringComparison.Ordinal);
            return false;
        }

        /// <summary>The part's hit shape at rest, along the drawing's axes.</summary>
        private BreakLines.Box? BoxOf(UnitPart part)
        {
            bool any = false; var b = new Bounds();
            foreach (var c in part.GetComponentsInChildren<Collider>(true))
            {
                if (!c.enabled || c.isTrigger || c is WheelCollider || c.GetComponentInParent<UnitPart>(true) != part) continue;
                Bounds own;
                if (c is MeshCollider m) { if (m.sharedMesh == null) continue; own = m.sharedMesh.bounds; }
                else if (c is BoxCollider x) own = new Bounds(x.center, x.size);
                else if (c is CapsuleCollider u) own = new Bounds(u.center, Vector3.one * Mathf.Max(u.height, u.radius * 2));
                else if (c is SphereCollider s) own = new Bounds(s.center, Vector3.one * s.radius * 2);
                else continue;
                for (int i = 0; i < 8; i++)
                {
                    var corner = own.center + Vector3.Scale(own.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1));
                    var at = Visual!.InverseTransformPoint(c.transform.TransformPoint(corner));
                    if (!any) { b = new Bounds(at, Vector3.zero); any = true; } else b.Encapsulate(at);
                }
            }
            if (!any) return null;
            return new BreakLines.Box(b.center.x, b.center.y, b.center.z, b.extents.x, b.extents.y, b.extents.z);
        }

        /// <summary>The first break: every drawing of the body cut up by part. Pieces of parts still on the plane stay on it.</summary>
        private void TakeApart()
        {
            var takers = _pieces.Where(p => p.Takes && p.Part != null).ToList();
            if (takers.Count == 0 || Visual == null || _body == null) return;
            if (!_cut)
            {
                if (!takers.Any(p => p.Part.IsDetached())) return;      // a wing or a wheel came off: the body is whole
                _cut = true;
                var boxes = takers.Select(p => p.Box).ToList();
                int before = 0, after = 0, made = 0;
                var whole = Visual.Cast<Transform>().ToList();
                foreach (var t in whole)
                {
                    var r = t.GetComponent<MeshRenderer>(); var f = t.GetComponent<MeshFilter>();
                    if (r != null && Unused.Contains(r)) continue;
                    if (r != null && f != null && f.sharedMesh != null && t.childCount == 0 && f.sharedMesh.isReadable) { made += Cut(r, f, boxes, takers, t, ref before, ref after); continue; }
                    // A hinged piece, an engine, a lamp: all of it goes with one part.
                    var shown = t.GetComponentsInChildren<Renderer>(true).FirstOrDefault(x => x.enabled);
                    var c = Visual.InverseTransformPoint(shown != null ? shown.bounds.center : t.position);
                    var to = takers[BreakLines.Owner(boxes, c.x, c.y, c.z)];
                    foreach (var x in t.GetComponentsInChildren<Renderer>(true)) { _body.Shown.Remove(x); to.Shown.Add(x); }
                    Hang(t, to, t.localPosition, t.localRotation);
                }
                // The hull's dark inside hung on the cockpit as a whole: a second, black plane flew off with it.
                if (HullInside != null && HullInside.GetComponent<MeshFilter>() is MeshFilter inside && inside.sharedMesh != null)
                    made += Cut(HullInside, inside, boxes, takers, null, ref before, ref after);
                Report = $"{made} pieces on {takers.Count(p => p.Shown.Count > 0)} parts, {before} -> {after} triangles";
                Plugin.Log.LogInfo("Break-up: " + Report);
            }
            foreach (var p in takers)
            {
                if (p.Gone || !p.Part.IsDetached()) continue;
                p.Gone = true;
                foreach (var r in p.Shown.ToList())
                    if (r != null && r.transform.IsChildOf(Visual)) { var top = r.transform; while (top.parent != Visual && top.parent != null) top = top.parent; Hang(top, p, top.localPosition, top.localRotation); }
            }
        }

        /// <summary>Hangs a piece of the drawing on a part that has left; one of a part still in place stays on the plane.</summary>
        private void Hang(Transform t, Piece to, Vector3 at, Quaternion turn)
        {
            if (to.Part.gameObject == gameObject || !to.Part.IsDetached()) return;
            t.SetParent(to.Part.transform, false);
            t.localPosition = to.At + to.Turn * at;
            t.localRotation = to.Turn * turn;
        }

        private int Cut(MeshRenderer r, MeshFilter f, List<BreakLines.Box> boxes, List<Piece> takers, Transform? place, ref int before, ref int after)
        {
            var mesh = f.sharedMesh;
            var v = mesh.vertices; var n = mesh.normals; var uv = mesh.uv; var tan = mesh.tangents; var col = mesh.colors32;
            var at = place != null ? place.localPosition : Vector3.zero; var turn = place != null ? place.localRotation : Quaternion.identity;
            int subs = mesh.subMeshCount;
            var bins = new Dictionary<int, List<int>[]>();
            for (int s = 0; s < subs; s++)
            {
                var t = mesh.GetTriangles(s);
                before += t.Length / 3;
                for (int i = 0; i + 2 < t.Length; i += 3)
                {
                    var c = at + turn * ((v[t[i]] + v[t[i + 1]] + v[t[i + 2]]) / 3f);
                    int o = BreakLines.Owner(boxes, c.x, c.y, c.z);
                    if (!bins.TryGetValue(o, out var by)) bins[o] = by = Enumerable.Range(0, subs).Select(_ => new List<int>()).ToArray();
                    by[s].Add(t[i]); by[s].Add(t[i + 1]); by[s].Add(t[i + 2]);
                }
            }
            var materials = r.sharedMaterials;
            foreach (var bin in bins)
            {
                var map = new Dictionary<int, int>(); var pick = new List<int>();
                var kept = Enumerable.Range(0, subs).Where(s => bin.Value[s].Count > 0).ToList();
                foreach (int s in kept)
                    for (int i = 0; i < bin.Value[s].Count; i++)
                    {
                        int old = bin.Value[s][i];
                        if (!map.TryGetValue(old, out int now)) { map[old] = now = pick.Count; pick.Add(old); }
                        bin.Value[s][i] = now;
                    }
                var m = new Mesh { name = mesh.name + " piece" };
                if (pick.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                m.vertices = pick.Select(i => v[i]).ToArray();
                if (n.Length == v.Length) m.normals = pick.Select(i => n[i]).ToArray();
                if (uv.Length == v.Length) m.uv = pick.Select(i => uv[i]).ToArray();
                if (tan.Length == v.Length) m.tangents = pick.Select(i => tan[i]).ToArray();
                if (col.Length == v.Length) m.colors32 = pick.Select(i => col[i]).ToArray();
                m.subMeshCount = kept.Count;
                for (int k = 0; k < kept.Count; k++) { m.SetTriangles(bin.Value[kept[k]], k); after += bin.Value[kept[k]].Count / 3; }
                m.RecalculateBounds();
                var go = new GameObject(r.name + " piece");
                go.transform.SetParent(Visual, false);
                go.transform.localPosition = at; go.transform.localRotation = turn;
                go.AddComponent<MeshFilter>().sharedMesh = m;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterials = kept.Select(s => materials[Mathf.Min(s, materials.Length - 1)]).ToArray();
                mr.shadowCastingMode = r.shadowCastingMode; mr.receiveShadows = r.receiveShadows;
                var to = takers[bin.Key];
                to.Shown.Add(mr);
                Hang(go.transform, to, at, turn);
                // In the stock livery the game shades the damage itself.
                if (Skin != null && r.sharedMaterials.All(x => x != null && x.shader == Skin.shader) && Damage(to.Part)?.renderers is List<Renderer> shaded) { shaded.Add(mr); mr.material.SetFloat(HitPoints, to.Part.hitPoints); }
            }
            _body!.Shown.Remove(r);
            foreach (var p in _pieces) p.Shown.Remove(r);
            f.sharedMesh = null;      // (switched on and off by the cockpit view, so not by "enabled")
            return bins.Count;
        }

        /// <summary>Own paint, glass and lamps darken with their part; a part that falls to bits takes its skin with it.</summary>
        private void BurnAll()
        {
            var live = _pieces.Where(p => p.Part != null && p.Shown.Count > 0).ToList();
            if (live.Count == 0) return;
            float all = _cut ? live.Average(p => (float)BreakLines.Burn(p.Part.hitPoints)) : 0f;
            var block = new MaterialPropertyBlock();
            foreach (var p in live)
            {
                // A wreck burns as a whole: no clean panel beside a black one.
                float burn = Mathf.Max((float)BreakLines.Burn(p.Part.hitPoints), 0.8f * all);
                bool fell = Fragmented(p.Part) && p.Part.gameObject != gameObject && (Falls(p.Part)?.Contains(p.Part.gameObject) ?? false);
                if (fell) { foreach (var r in p.Shown) if (r != null) r.forceRenderingOff = true; continue; }
                if (Mathf.Abs(burn - p.Burn) < 0.01f) continue;
                p.Burn = burn;
                float left = Mathf.Lerp(1f, 0.09f, burn);
                foreach (var r in p.Shown)
                {
                    if (r == null) continue;
                    var ms = r.sharedMaterials;
                    for (int i = 0; i < ms.Length; i++)
                    {
                        var m = ms[i];
                        if (m == null || Skin != null && m.shader == Skin.shader) continue;
                        int id = m.HasProperty(BaseColor) ? BaseColor : m.HasProperty(PlainColor) ? PlainColor : 0;
                        if (id == 0) continue;
                        r.GetPropertyBlock(block, i);
                        var c = m.GetColor(id); block.SetColor(id, new Color(c.r * left, c.g * left, c.b * left, c.a));
                        if (m.HasProperty(Emission)) block.SetColor(Emission, m.GetColor(Emission) * (burn > 0.4f ? 0f : 1f));
                        r.SetPropertyBlock(block, i);
                        block.Clear();
                    }
                }
            }
        }
    }

    /// <summary>A hook that is only drawn: out of sight while the game's working hook hangs in its place.</summary>
    internal sealed class DrawnHook : MonoBehaviour
    {
        private Aircraft? _plane;
        private float _next;

        private void Start() { _plane = LivePlane.Of(this); }

        private void LateUpdate()
        {
            if (_plane == null || Time.time < _next) return;
            _next = Time.time + 1f;
            bool working = LivePlane.All<TailHook>(_plane).Any(h => h != null && h.gameObject.activeInHierarchy);
            foreach (var r in GetComponentsInChildren<Renderer>(true)) r.forceRenderingOff = working;
        }
    }

    /// <summary>The hot inside of a design's nozzle: as bright as the game lights its own.</summary>
    internal sealed class NozzleGlow : MonoBehaviour
    {
        public Renderer? Source;
        private static readonly int Emission = Shader.PropertyToID("_EmissionColor"), Tint = Shader.PropertyToID("_BaseColor");
        // The game lights its own with 50 on full burner.
        private const float Brightest = 2.6f, StockFull = 50f;
        private MeshRenderer? _own;
        private Material? _material;

        private void Start() { _own = GetComponent<MeshRenderer>(); _material = _own.material; }
        private void OnDestroy() { if (_material != null) Destroy(_material); }

        private void LateUpdate()
        {
            if (_own == null || _material == null) return;
            var lit = Source != null && Source.sharedMaterial != null ? Source.sharedMaterial.GetColor(Emission) : Color.black;
            bool on = lit.maxColorComponent > 0.02f && Source!.gameObject.activeInHierarchy;
            if (_own.enabled != on) _own.enabled = on;
            if (!on) return;
            float k = Brightest * Mathf.Sqrt(Mathf.Clamp01(lit.maxColorComponent / StockFull));
            if (_material.HasProperty(Tint)) _material.SetColor(Tint, new Color(k, k, k, 1));
            else _material.SetColor(Emission, lit);
        }

        /// <summary>Light by itself, whatever the sun does: the hot picture as it is, times how hard the engine burns.</summary>
        internal static Material HeatMaterial(Material stock, Texture2D heat)
        {
            var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            var m = shader != null ? new Material(shader) : new Material(stock);
            m.name = "OpenPlane nozzle heat";
            foreach (string map in new[] { "_BaseMap", "_MainTex", "_EmissionMap" }) if (m.HasProperty(map)) m.SetTexture(map, heat);
            if (shader == null) return m;
            foreach (var (name, value) in new[] { ("_Surface", 0f), ("_ZWrite", 1f), ("_Cull", 0f), ("_AlphaClip", 0f), ("_SrcBlend", 1f), ("_DstBlend", 0f) }) if (m.HasProperty(name)) m.SetFloat(name, value);
            m.renderQueue = 2000;
            return m;
        }

        /// <summary>A cup inside a nozzle, open to the back (-z), one across; its picture runs from the rim (v 0) to the bottom's middle (v 1).</summary>
        internal static Mesh Cup()
        {
            const int n = 32;
            var rings = new[] { (r: 0.88f, z: 0.12f, v: 0f), (r: 0.84f, z: 0.55f, v: 0.35f), (r: 0.80f, z: 1.0f, v: 0.7f), (r: 0.45f, z: 1.06f, v: 0.85f), (r: 0f, z: 1.1f, v: 1f) };
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var t = new List<int>();
            foreach (var ring in rings)
                for (int i = 0; i <= n; i++) { float a = 2 * Mathf.PI * i / n; v.Add(new Vector3(ring.r * Mathf.Cos(a), ring.r * Mathf.Sin(a), ring.z)); uv.Add(new Vector2((float)i / n, ring.v)); }
            for (int k = 0; k + 1 < rings.Length; k++)
                for (int i = 0; i < n; i++)
                {
                    int a = k * (n + 1) + i, b = a + n + 1;
                    t.AddRange(new[] { a, b, a + 1, a + 1, b, b + 1 });
                }
            var m = new Mesh { name = "nozzle glow (OpenPlane)" };
            m.SetVertices(v); m.SetUVs(0, uv); m.SetTriangles(t, 0);
            m.RecalculateNormals(); m.RecalculateTangents(); m.RecalculateBounds();
            // Seen from behind, looking in.
            if (m.normals[(n + 1) * 3].z > 0) { t.Reverse(); m.SetTriangles(t, 0); m.RecalculateNormals(); m.RecalculateTangents(); }
            return m;
        }

        /// <summary>White-hot at the bottom, orange along the wall, dull red at the rim.</summary>
        internal static Texture2D Heat()
        {
            var stops = new[] { new Color(0.10f, 0.015f, 0f), new Color(0.55f, 0.12f, 0.02f), new Color(1f, 0.42f, 0.10f), new Color(1f, 0.80f, 0.50f) };
            var tex = new Texture2D(1, 64, TextureFormat.RGBA32, false) { name = "nozzle heat (OpenPlane)", wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < 64; y++) { float s = y / 63f * (stops.Length - 1); int k = Mathf.Min(stops.Length - 2, (int)s); tex.SetPixel(0, y, Color.Lerp(stops[k], stops[k + 1], s - k)); }
            tex.Apply(false, true);
            return tex;
        }
    }
}
