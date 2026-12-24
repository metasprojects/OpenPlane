using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using UnityEngine;

namespace OpenPlane.Mod
{
    // The faces of the round dials: ring, scale, coloured bands, numbers and needle. Each dial is a handful of objects (its marks
    // are one mesh), in the instrument's frame: the face looks along +z, 12 o'clock is +y and the pilot's right is -x.
    internal static partial class DesignVisuals
    {
        /// <summary>
        /// Which way something faces, however small it is. Unity's own "normalized" gives nothing at all below 0.00001, and the cross product of a
        /// triangle a few millimetres across is smaller than that: such parts had no facing, the game's lighting then divided by zero, and its glow
        /// spread the broken points over half the cockpit (the dials' rims, seen on 2026-12-23).
        /// </summary>
        internal static Vector3 Facing(Vector3 v, Vector3 otherwise)
        {
            double l = System.Math.Sqrt((double)v.x * v.x + (double)v.y * v.y + (double)v.z * v.z);
            return l > 1e-18 ? new Vector3((float)(v.x / l), (float)(v.y / l), (float)(v.z / l)) : otherwise;
        }

        /// <summary>Triangles with sharp edges, each with its own corners.</summary>
        internal static Mesh FlatMesh(MeshData m)
        {
            var v = new List<Vector3>(m.Triangles.Length); var n = new List<Vector3>(m.Triangles.Length);
            for (int i = 0; i + 2 < m.Triangles.Length; i += 3)
            {
                Vector3 P(int k) => new Vector3(m.Vertices[m.Triangles[i + k] * 3], m.Vertices[m.Triangles[i + k] * 3 + 1], m.Vertices[m.Triangles[i + k] * 3 + 2]);
                Vector3 a = P(0), b = P(1), c = P(2);
                var up = Facing(Vector3.Cross(b - a, c - a), Vector3.up);
                v.Add(a); v.Add(b); v.Add(c); n.Add(up); n.Add(up); n.Add(up);
            }
            return Finish(v, n, "openplane-part");
        }

        private static Mesh Finish(List<Vector3> v, List<Vector3> n, string name)
        {
            var mesh = new Mesh { name = name };
            mesh.SetVertices(v); mesh.SetNormals(n); mesh.SetTriangles(Enumerable.Range(0, v.Count).ToList(), 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>A point on the face, clockwise from 12 o'clock as the pilot sees it.</summary>
        private static Vector3 Around(float deg, float r, float z) => new Vector3(-Mathf.Sin(deg * Mathf.Deg2Rad) * r, Mathf.Cos(deg * Mathf.Deg2Rad) * r, z);

        private static void Quad(List<Vector3> v, List<Vector3> n, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            var up = Facing(Vector3.Cross(b - a, c - a), Vector3.up);
            foreach (var p in new[] { a, b, c, a, c, d }) { v.Add(p); n.Add(up); }
        }

        /// <summary>The dial's raised ring: up from the panel, over a rounded lip and down to the face.</summary>
        private static Mesh DialRing(float r)
        {
            var v = new List<Vector3>(); var n = new List<Vector3>();
            var profile = new[] { (r * 1.14f, -0.004f), (r * 1.13f, 0.0022f), (r * 1.08f, 0.0036f), (r * 1.02f, 0.003f), (r * 0.985f, -0.002f) };
            const int seg = 40;
            for (int s = 0; s < seg; s++)
                for (int k = 0; k + 1 < profile.Length; k++)
                {
                    float a = 360f * s / seg, b = 360f * (s + 1) / seg;
                    // Wound to face out and towards the pilot.
                    Quad(v, n, Around(a, profile[k + 1].Item1, profile[k + 1].Item2), Around(a, profile[k].Item1, profile[k].Item2),
                               Around(b, profile[k].Item1, profile[k].Item2), Around(b, profile[k + 1].Item1, profile[k + 1].Item2));
                }
            // Turned the right way round whichever way the maths above came out.
            if (n.Count > 0 && Vector3.Dot(n[6 * 2], Vector3.forward) < 0)
                for (int i = 0; i + 2 < v.Count; i += 3) { (v[i + 1], v[i + 2]) = (v[i + 2], v[i + 1]); n[i] = -n[i]; n[i + 1] = -n[i + 1]; n[i + 2] = -n[i + 2]; }
            return Finish(v, n, "openplane-ring");
        }

        /// <summary>A needle with a point and a short tail.</summary>
        private static Mesh NeedleMesh(float r)
        {
            var v = new List<Vector3>(); var n = new List<Vector3>();
            float w = r * 0.045f, z = 0.002f;   // (2 mm between layers: see CockpitDisplays)
            void Flat(params Vector2[] p)
            {
                for (int k = 1; k + 1 < p.Length; k++)
                {
                    Vector2 a = p[0], b = p[k], c = p[k + 1];
                    if ((b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x) < 0) (b, c) = (c, b);
                    foreach (var q in new[] { a, b, c }) { v.Add(new Vector3(q.x, q.y, z)); n.Add(Vector3.forward); }
                }
            }
            Flat(new Vector2(-w, 0), new Vector2(w, 0), new Vector2(w * 0.7f, r * 0.66f), new Vector2(0, r * 0.84f), new Vector2(-w * 0.7f, r * 0.66f));
            Flat(new Vector2(-w * 1.5f, -r * 0.24f), new Vector2(w * 1.5f, -r * 0.24f), new Vector2(w, 0), new Vector2(-w, 0));
            return Finish(v, n, "openplane-needle");
        }

        /// <summary>The marks, bands and numbers of a gauge, or a compass's rose.</summary>
        private static void DrawScale(Transform root, InstrumentDef ins, float r, bool compass, MaterialFactory mats, Material marks)
        {
            var v = new List<Vector3>(); var n = new List<Vector3>();
            var text = root.gameObject.AddComponent<DialText>();
            void Tick(float deg, bool major)
            {
                float outer = r * 0.93f, inner = r * (major ? 0.78f : 0.85f), half = r * (major ? 0.022f : 0.012f);
                Vector3 side = Around(deg + 90f, half, 0);
                Vector3 a = Around(deg, outer, 0), b = Around(deg, inner, 0);
                var up = Vector3.Cross((b + side) - (a + side), (b - side) - (a + side)).z;
                if (up > 0) Quad(v, n, a + side, b + side, b - side, a - side); else Quad(v, n, a - side, b - side, b + side, a + side);
            }
            if (compass)
            {
                for (int d = 0; d < 360; d += 10) Tick(d, d % 30 == 0);
                foreach (var (d, s) in new[] { (0, "N"), (90, "E"), (180, "S"), (270, "W") }) text.Add(Around(d, r * 0.60f, 0), s, r * 0.27f);
            }
            else
            {
                var scale = DialScale.Of(ins);
                float Deg(double at) => Mathf.Lerp((float)ins.MinDeg, (float)ins.MaxDeg, (float)at);
                foreach (var m in scale.Marks)
                {
                    Tick(Deg(m.At), m.Label != null);
                    if (m.Label != null) text.Add(Around(Deg(m.At), r * (m.Label.Length > 2 ? 0.58f : 0.61f), 0), m.Label, r * (m.Label.Length > 2 ? 0.19f : 0.23f));
                }
                foreach (var band in scale.Bands)
                {
                    var bv = new List<Vector3>(); var bn = new List<Vector3>();
                    float from = Deg(band.From), to = Deg(band.To);
                    int steps = Mathf.Max(1, Mathf.CeilToInt(Mathf.Abs(to - from) / 6f));
                    for (int i = 0; i < steps; i++)
                    {
                        float a = Mathf.Lerp(from, to, i / (float)steps), b = Mathf.Lerp(from, to, (i + 1) / (float)steps);
                        Vector3 ao = Around(a, r * 0.985f, 0), bo = Around(b, r * 0.985f, 0), ai = Around(a, r * 0.94f, 0), bi = Around(b, r * 0.94f, 0);
                        if (Vector3.Cross(ai - ao, bi - ao).z > 0) Quad(bv, bn, ao, ai, bi, bo); else Quad(bv, bn, bo, bi, ai, ao);
                    }
                    var colour = band.Colour == "green" ? new Color(0.2f, 0.85f, 0.3f) : band.Colour == "amber" ? new Color(1f, 0.68f, 0.1f) : new Color(1f, 0.16f, 0.1f);
                    Part(root, "band " + band.Colour, Finish(bv, bn, "openplane-band"), mats.Glow(colour, 1.1f), Vector3.zero, Quaternion.identity);
                }
                bool full = Mathf.Abs(Mathf.Abs((float)(ins.MaxDeg - ins.MinDeg)) - 360f) < 0.5f;
                if (scale.Title.Length > 0) text.Add(new Vector3(0, full ? -r * 0.28f : -r * 0.42f, 0), scale.Title, r * 0.15f);
                if (scale.Times.Length > 0) text.Add(new Vector3(0, r * 0.30f, 0), scale.Times, r * 0.13f);
            }
            if (v.Count > 0) Part(root, "marks", Finish(v, n, "openplane-marks"), marks, Vector3.zero, Quaternion.identity);
        }
    }

    /// <summary>
    /// The words and numbers on a dial. Made once the player sits in the plane: other planes' cockpits are never read, and text
    /// can't be set up on the inactive copy the mod builds planes from.
    /// </summary>
    internal sealed class DialText : MonoBehaviour
    {
        [SerializeField] private List<Vector3> _at = new List<Vector3>();
        [SerializeField] private List<string> _words = new List<string>();
        [SerializeField] private List<float> _height = new List<float>();
        private Aircraft? _aircraft;
        private float _next;

        internal void Add(Vector3 at, string words, float height) { _at.Add(at); _words.Add(words); _height.Add(height); }

        private void Start() { _aircraft = LivePlane.Of(this); _next = Time.time + Random.value * 0.5f; }

        private void Update()
        {
            if (Time.time < _next) return;
            _next = Time.time + 0.5f;
            if (_aircraft == null || !GameManager.IsLocalAircraft(_aircraft)) return;
            enabled = false;
            var colour = new Color(0.93f, 0.93f, 0.85f);
            try
            {
                for (int i = 0; i < _words.Count; i++)
                {
                    var t = DesignVisuals.MakeText(transform, "number " + _words[i], _at[i].x, _at[i].y, _height[i], _height[i] * 6f, colour, _words[i]);
                    if (t != null) t.transform.localPosition = new Vector3(_at[i].x, _at[i].y, 0);
                }
            }
            catch (System.Exception e) { Plugin.Log.LogInfo("Dial numbers skipped: " + e.Message); }
        }
    }
}
