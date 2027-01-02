using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;
using OpenPlane.Core.Skin;

namespace OpenPlane.Core.Builder.Models
{
    /// <summary>
    /// Simple closed shapes around a plane for other programs' collision checks: long bodies in slices, wings by panel, each without a
    /// dent (convex), as game engines want them. Their names end in "-convcolonly", which Godot turns into collision shapes by itself.
    /// </summary>
    public static class CollisionModel
    {
        public const string Suffix = "-convcolonly";
        private const int MostParts = 14, MostSlices = 6, Ways = 42;

        public static ModelScene Of(AircraftDesign d, IList<MeshData> meshes)
        {
            var s = new ModelScene(); s.Nodes.Add(new ModelNode { Name = (string.IsNullOrWhiteSpace(d.Name) ? "Plane" : d.Name) + " collision" }); var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void Put(string name, IEnumerable<Vec3> points)
            {
                var hull = Around(points.Select(PlaneModel.Out)); if (hull == null) return;
                string made = name; for (int n = 2; !names.Add(made); n++) made = $"{name} {n}";
                s.Nodes.Add(new ModelNode { Name = made + Suffix, Parent = 0, Mesh = hull });
            }
            var kept = new List<(Vec3 min, Vec3 max)>();
            foreach (var (m, p) in meshes.Where(m => m.IsBody() && m.Role != MeshData.Hover && m.Covers == null).Select(m => (m, PaintUnwrap.Points(m))).Where(x => x.Item2.Length > 3).OrderByDescending(x => Size(x.Item2)))
            {
                var (min, max) = Box(p); var e = max - min;
                if (e.Length < 0.6 || kept.Count >= MostParts) continue;
                // What lies inside a bigger part (a panel, a light, a nozzle's petals) needs no shape of its own.
                if (kept.Any(k => min.X > k.min.X - 0.05 && min.Y > k.min.Y - 0.05 && min.Z > k.min.Z - 0.05 && max.X < k.max.X + 0.05 && max.Y < k.max.Y + 0.05 && max.Z < k.max.Z + 0.05)) continue;
                kept.Add((min, max)); string name = string.IsNullOrWhiteSpace(m.Name) ? "Body" : m.Name.Trim();
                int slices = (int)System.Math.Max(1, System.Math.Min(MostSlices, System.Math.Round(e.Z / 2.5)));
                for (int i = 0; i < slices; i++) Put(name, Slab(p, m.Triangles, min.Z + e.Z * i / slices, min.Z + e.Z * (i + 1) / slices));
            }
            var shapes = WingShape.Of(d);
            for (int i = 0; i < d.Wings.Count; i++)
            {
                var skins = new[] { shapes[i].Panel() }.Concat(d.Wings[i].Surfaces.Select(f => shapes[i].Surface(f, false)));
                Put(string.IsNullOrWhiteSpace(d.Wings[i].Name) ? "Wing" : d.Wings[i].Name.Trim(), skins.SelectMany(k => Enumerable.Range(0, k.Positions.Count / 3).Select(k.P)));
            }
            // Its wheels (or skids), as they are with the gear down, so it stands on them.
            foreach (var g in d.Gear.Where(g => g.WheelRadius > 0))
            {
                var hub = Vec3.FromArray(g.Position); double half = g.Skid ? System.Math.Max(0.3, g.SkidLengthM) / 2 : g.WheelRadius * 0.28; if (!g.Skid) hub -= Vec3.Up * g.StrutLength;
                Put(g.Skid ? "Skid" : "Wheel", Enumerable.Range(0, 32).Select(i =>
                {
                    double a = i / 2 * System.Math.PI / 8, side = i % 2 == 0 ? -half : half, up = -System.Math.Cos(a) * g.WheelRadius, along = System.Math.Sin(a) * g.WheelRadius;
                    return hub + (g.Skid ? new Vec3(along, up, side) : new Vec3(side, up, along));
                }));
            }
            return s;
        }

        private static double Size(Vec3[] p) { var (a, b) = Box(p); var e = b - a; return (e.X + 0.01) * (e.Y + 0.01) * (e.Z + 0.01); }
        private static (Vec3 min, Vec3 max) Box(Vec3[] p) { Vec3 a = p[0], b = p[0]; foreach (var q in p) { a = Vec3.Min(a, q); b = Vec3.Max(b, q); } return (a, b); }

        /// <summary>The points of a shape between two cuts, with where its edges cross them.</summary>
        private static IEnumerable<Vec3> Slab(Vec3[] p, int[] t, double z0, double z1)
        {
            for (int i = 0; i + 2 < t.Length; i += 3)
                for (int k = 0; k < 3; k++)
                {
                    Vec3 a = p[t[i + k]], b = p[t[i + (k + 1) % 3]];
                    if (a.Z >= z0 && a.Z <= z1) yield return a;
                    foreach (double z in new[] { z0, z1 }) if ((a.Z - z) * (b.Z - z) < 0) yield return Vec3.Lerp(a, b, (z - a.Z) / (b.Z - a.Z));
                }
        }

        /// <summary>A closed shape without dents around points, with no more corners than <see cref="Ways"/>; null when they lie flat.</summary>
        public static ModelMesh? Around(IEnumerable<Vec3> points)
        {
            var all = points.ToList(); if (all.Count < 4) return null;
            // The farthest points in directions spread evenly round a ball.
            var p = new List<Vec3>();
            for (int i = 0; i < Ways; i++)
            {
                double y = 1 - 2 * (i + 0.5) / Ways, r = System.Math.Sqrt(1 - y * y), a = i * 2.399963229728653; var way = new Vec3(r * System.Math.Cos(a), y, r * System.Math.Sin(a));
                var far = all[0]; double best = double.NegativeInfinity; foreach (var q in all) { double at = Vec3.Dot(q, way); if (at > best) { best = at; far = q; } }
                if (p.All(q => (q - far).LengthSquared > 1e-8)) p.Add(far);
            }
            if (p.Count < 4) return null;
            double size = p.Max(q => (q - p[0]).Length), close = size * 1e-5;
            int i1 = Far(p, q => (q - p[0]).Length); int i2 = Far(p, q => Vec3.Cross(p[i1] - p[0], q - p[0]).Length); var n0 = Vec3.Cross(p[i1] - p[0], p[i2] - p[0]); if (n0.Length < close * size) return null;
            n0 = n0.Normalized; int i3 = Far(p, q => System.Math.Abs(Vec3.Dot(n0, q - p[0]))); if (System.Math.Abs(Vec3.Dot(n0, p[i3] - p[0])) < size * 1e-4) return null;
            var faces = new List<int[]>(); var mid = (p[0] + p[i1] + p[i2] + p[i3]) / 4;
            void Face(int a, int b, int c) { faces.Add(Vec3.Dot(Vec3.Cross(p[b] - p[a], p[c] - p[a]), p[a] - mid) > 0 ? new[] { a, b, c } : new[] { a, c, b }); }
            Face(0, i1, i2); Face(0, i1, i3); Face(0, i2, i3); Face(i1, i2, i3);
            for (int i = 0; i < p.Count; i++)
            {
                if (i == 0 || i == i1 || i == i2 || i == i3) continue;
                var seen = faces.Where(f => Vec3.Dot(Vec3.Cross(p[f[1]] - p[f[0]], p[f[2]] - p[f[0]]).Normalized, p[i] - p[f[0]]) > close).ToList(); if (seen.Count == 0) continue;
                // The rim of what the point sees: edges whose other side it doesn't see.
                var edges = new HashSet<(int, int)>(seen.SelectMany(f => new[] { (f[0], f[1]), (f[1], f[2]), (f[2], f[0]) }));
                foreach (var f in seen) faces.Remove(f);
                foreach (var (a, b) in edges) if (!edges.Contains((b, a))) faces.Add(new[] { a, b, i });
            }
            var used = faces.SelectMany(f => f).Distinct().ToList(); var at2 = used.Select((v, k) => (v, k)).ToDictionary(x => x.v, x => x.k);
            var made = new ModelMesh { Points = used.Select(k => p[k]).ToList() };
            foreach (var f in faces) made.AddFace(f.Select(k => at2[k]).ToArray(), null, -1);
            return made;
        }

        private static int Far(List<Vec3> p, Func<Vec3, double> how) { int at = 0; double best = double.NegativeInfinity; for (int i = 0; i < p.Count; i++) { double v = how(p[i]); if (v > best) { best = v; at = i; } } return at; }
    }
}
