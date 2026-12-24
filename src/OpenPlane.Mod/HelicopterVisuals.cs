using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using UnityEngine;

namespace OpenPlane.Mod
{
    /// <summary>
    /// What a helicopter design has that the stock one can't show: its skids, the mast under its rotor and its own tail rotor.
    /// (The main rotors are the stock one's pieces, set out as designed; see <see cref="RotorLooks"/>.)
    /// </summary>
    internal static class HelicopterVisuals
    {
        internal const string Mast = "OpenPlane mast";
        /// <summary>How far under the rotor's hub the mast starts in the design, as the builder draws it (m).</summary>
        internal const float MastFoot = 0.6f;

        /// <summary>The renderers of the stock rotor that show close up: hubs in the stock paint, blades.</summary>
        internal static HashSet<Renderer> Rotor(GameObject prefab)
        {
            var under = new HashSet<Renderer>(prefab.GetComponentsInChildren<RotorShaft>(true).Where(s => s != null)
                .SelectMany(s => (s.hubRotator != null ? s.hubRotator : s.transform).GetComponentsInChildren<MeshRenderer>(true)));
            foreach (var g in prefab.GetComponentsInChildren<LODGroup>(true))
            {
                var levels = g.GetLODs();
                if (levels == null || levels.Length == 0) continue;
                var near = new HashSet<Renderer>((levels[0].renderers ?? new Renderer[0]).Where(r => r != null));
                foreach (var far in levels.Skip(1).SelectMany(l => l.renderers ?? new Renderer[0])) if (far != null && !near.Contains(far)) under.Remove(far);
            }
            return under;
        }

        internal static void Add(GameObject prefab, Transform visual, AircraftDesign design, List<double[][]?> legTops, List<OpenPlane.Core.Skin.Seats.Mast?> masts, List<Renderer> hubs, DesignVisuals.MaterialFactory mats, List<string> notes)
        {
            var metal = mats.Solid(new Color(0.2f, 0.21f, 0.22f), 0.5f, 0.45f);
            var blade = mats.Solid(new Color(0.09f, 0.095f, 0.1f), 0.1f, 0.35f);
            GameObject Piece(Transform on, string name, Mesh mesh, Material m, Vector3 at)
            {
                var go = new GameObject(name);
                go.transform.SetParent(on, false);
                go.transform.localPosition = at;
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                go.AddComponent<MeshRenderer>().sharedMaterial = m;
                return go;
            }

            // The rotor's hub in dark metal: without the stock paint it came out bright white.
            foreach (var h in hubs) h.sharedMaterials = h.sharedMaterials.Select(_ => metal).ToArray();

            int skids = 0;
            for (int i = 0; i < design.Gear.Count && i < legTops.Count; i++)
            {
                var g = design.Gear[i]; var tops = legTops[i];
                if (tops == null) continue;
                Vector3 Foot(double[] top) => new Vector3(0, -(float)g.StrutLength, (float)(top[2] - g.Position[2]));
                float legs = Mathf.Max(0.05f, (float)g.StrutLength), r = Mathf.Max(0.02f, (float)g.WheelRadius), half = Mathf.Max(0.5f, (float)g.SkidLengthM) / 2;
                var skid = Piece(visual, "OpenPlane skid", Rods(
                    (new Vector3(0, -legs, -half), new Vector3(0, -legs, half), r),
                    // The front end curls up; the legs lean in to the body.
                    (new Vector3(0, -legs, half), new Vector3(0, -legs + 0.18f, half + 0.24f), r),
                    (V(tops[0]) - V(g.Position), Foot(tops[0]), r * 0.8f),
                    (V(tops[1]) - V(g.Position), Foot(tops[1]), r * 0.8f)), metal, V(g.Position));
                if (skid != null) skids++;
            }

            var mains = RotorLooks.Mains(design);
            // One metre tall, standing on the skin under its hub; the rotor step stretches it to where the hub ends up. A tall one gets a
            // fairing in the plane's paint, as on any helicopter with a rotor high over its tail.
            var c = design.Paint?.BaseColor ?? new[] { 0.6, 0.6, 0.6 };
            var paint = mats.Solid(new Color((float)c[0] * 0.95f, (float)c[1] * 0.95f, (float)c[2] * 0.95f), 0.1f, 0.4f);
            int faired = 0;
            for (int i = 0; i < mains.Count; i++)
            {
                var seat = i < masts.Count ? masts[i] : null;
                float r = Mathf.Clamp((float)mains[i].RadiusM * 0.014f, 0.06f, 0.16f);
                var at = V(mains[i].Position);
                at.y = seat != null ? (float)seat.FootY : at.y - MastFoot;
                var mast = Piece(visual, Mast + " " + (i + 1), Rods((Vector3.zero, Vector3.up, r)), metal, at);
                if (seat == null || !(seat.FairingM > 0) || mast == null) continue;
                float half = (float)seat.FairingM;
                Piece(mast.transform, "OpenPlane mast fairing", Fairing(half, Mathf.Max(r * 1.6f, half * 0.45f), 0.8f), paint, Vector3.zero);
                faired++;
            }

            int tails = 0;
            foreach (var r in design.Rotors.Where(r => r != null && (r.Role == RotorDef.Tail || r.Role == RotorDef.Fan)))
            {
                float radius = Mathf.Max(0.1f, (float)r.RadiusM), chord = Mathf.Max(0.03f, (float)r.ChordM);
                int n = Mathf.Clamp(r.Blades, 2, 13);
                var hub = new GameObject("OpenPlane tail rotor").transform;
                hub.SetParent(visual, false);
                hub.localPosition = V(r.Position);
                // The blades turn about local z, which points out of the side it pushes to.
                hub.localRotation = Quaternion.LookRotation(r.Axis != null && r.Axis.Length == 3 && Mathf.Abs((float)r.Axis[0]) > 0.3f ? V(r.Axis).normalized : Vector3.right, Vector3.up);
                var turning = new GameObject("blades").transform;
                turning.SetParent(hub, false);
                for (int i = 0; i < n; i++)
                {
                    var b = Piece(turning, "OpenPlane blade", Box(new Vector3(radius * 0.92f, chord, Mathf.Max(0.012f, chord * 0.12f))), blade, Vector3.zero);
                    var turn = Quaternion.AngleAxis(360f * i / n, Vector3.forward);
                    b.transform.localPosition = turn * new Vector3(radius * 0.54f, 0, 0);
                    b.transform.localRotation = turn * Quaternion.AngleAxis(12f, Vector3.right);
                }
                Piece(turning, "OpenPlane tail hub", Rods((new Vector3(0, 0, -0.06f), new Vector3(0, 0, 0.06f), Mathf.Max(0.05f, radius * 0.1f))), metal, Vector3.zero);
                if (r.Role == RotorDef.Fan) Piece(hub, "OpenPlane fan ring", Ring(radius * 1.06f, Mathf.Max(0.05f, radius * 0.12f)), metal, Vector3.zero);
                turning.gameObject.AddComponent<TailSpinner>();
                tails++;
            }
            // The stock fans' blades go (they still push): the design draws its own tail rotor, or has none there.
            int stock = 0;
            foreach (var f in prefab.GetComponentsInChildren<DuctedFan>(true).Where(f => f != null && f.rotator != null))
                foreach (var m in f.rotator.GetComponentsInChildren<MeshFilter>(true)) { m.sharedMesh = Nothing; stock++; }
            notes.Add($"{skids} skids, {tails} tail rotors and {mains.Count} masts drawn ({faired} faired); {stock} stock fans hidden");
        }

        private static readonly Mesh Nothing = new Mesh { name = "openplane-nothing" };

        private static Vector3 V(double[] p) => new Vector3((float)p[0], (float)p[1], (float)p[2]);

        /// <summary>A mast's fairing: an oval tower, half as long at its top, closed there. <paramref name="tall"/> is its share of the mast.</summary>
        private static Mesh Fairing(float halfLength, float halfWidth, float tall)
        {
            const int n = 28, rings = 6;
            var v = new List<Vector3>(); var t = new List<int>(); var uv = new List<Vector2>();
            for (int k = 0; k <= rings; k++)
            {
                float u = (float)k / rings, s = Mathf.Lerp(1f, 0.5f, u) + 0.12f * (1f - u) * (1f - u) + (k == rings ? -0.1f : 0f), y = tall * (k == rings ? 1.015f : u);
                for (int i = 0; i <= n; i++)
                {
                    float a = 2 * Mathf.PI * i / n;
                    v.Add(new Vector3(Mathf.Sin(a) * halfWidth * s, y, Mathf.Cos(a) * halfLength * s));
                    uv.Add(new Vector2((float)i / n, u));
                }
            }
            for (int k = 0; k < rings; k++)
                for (int i = 0; i < n; i++)
                {
                    int a = k * (n + 1) + i, b = a + 1, c = a + n + 1, d = c + 1;
                    t.AddRange(new[] { a, b, c, b, d, c });
                }
            int top = v.Count;
            v.Add(new Vector3(0, tall * 1.02f, 0)); uv.Add(new Vector2(0.5f, 1));
            for (int i = 0; i < n; i++) t.AddRange(new[] { top, rings * (n + 1) + i, rings * (n + 1) + i + 1 });
            var m = new Mesh { name = "openplane-mast-fairing" };
            m.SetVertices(v); m.SetUVs(0, uv); m.SetTriangles(t, 0);
            m.RecalculateNormals(); m.RecalculateTangents(); m.RecalculateBounds();
            return m;
        }

        private static Mesh Primitive(PrimitiveType kind)
        {
            var go = GameObject.CreatePrimitive(kind);
            var mesh = UnityEngine.Object.Instantiate(go.GetComponent<MeshFilter>().sharedMesh);
            UnityEngine.Object.DestroyImmediate(go);
            return mesh;
        }

        private static Mesh Box(Vector3 size)
        {
            var mesh = Primitive(PrimitiveType.Cube);
            mesh.vertices = mesh.vertices.Select(v => Vector3.Scale(v, size)).ToArray();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>Round bars from one point to another, in one mesh.</summary>
        internal static Mesh Rods(params (Vector3 from, Vector3 to, float radius)[] bars)
        {
            var one = Primitive(PrimitiveType.Cylinder);   // 2 m tall, 0.5 m in radius
            var all = new CombineInstance[bars.Length];
            for (int i = 0; i < bars.Length; i++)
            {
                var (from, to, radius) = bars[i];
                all[i] = new CombineInstance
                {
                    mesh = one,
                    transform = Matrix4x4.TRS((from + to) / 2, Quaternion.FromToRotation(Vector3.up, to - from), new Vector3(2 * radius, Vector3.Distance(from, to) / 2, 2 * radius)),
                };
            }
            var mesh = new Mesh { name = "openplane-rods" };
            mesh.CombineMeshes(all, true, true);
            UnityEngine.Object.DestroyImmediate(one);
            return mesh;
        }

        /// <summary>A ring around local z.</summary>
        private static Mesh Ring(float radius, float thick)
        {
            const int around = 40, tube = 12;
            var v = new Vector3[around * tube]; var n = new Vector3[around * tube]; var t = new List<int>();
            for (int i = 0; i < around; i++)
                for (int j = 0; j < tube; j++)
                {
                    float a = 2 * Mathf.PI * i / around, b = 2 * Mathf.PI * j / tube;
                    var o = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0);
                    n[i * tube + j] = o * Mathf.Cos(b) + Vector3.forward * Mathf.Sin(b);
                    v[i * tube + j] = o * radius + n[i * tube + j] * thick;
                    int p = i * tube + j, q = i * tube + (j + 1) % tube, r = (i + 1) % around * tube + j, s = (i + 1) % around * tube + (j + 1) % tube;
                    t.AddRange(new[] { p, r, q, q, r, s });
                }
            var mesh = new Mesh { name = "openplane-ring", vertices = v, normals = n };
            mesh.SetTriangles(t, 0);
            mesh.RecalculateBounds();
            return mesh;
        }
    }

    /// <summary>Turns the design's tail rotor with the stock one (which does the pushing).</summary>
    internal sealed class TailSpinner : MonoBehaviour
    {
        private Aircraft? _plane;
        private DuctedFan? _fan;

        private void Start() { _plane = LivePlane.Of(this); }

        private void LateUpdate()
        {
            if (_plane == null) return;
            if (_fan == null)
            {
                _fan = LivePlane.All<DuctedFan>(_plane).OrderByDescending(f => f.rotorShaft != null).FirstOrDefault();
                if (_fan == null) { enabled = false; return; }
            }
            // Past a few hundred turns a minute the eye can't follow it; faster only flickers.
            transform.Rotate(0, 0, Mathf.Min(_fan.rpm, 900f) * 6f * Time.deltaTime, Space.Self);
        }
    }
}
