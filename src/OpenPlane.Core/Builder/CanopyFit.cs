using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;
using OpenPlane.Core.Skin;

namespace OpenPlane.Core.Builder
{
    /// <summary>
    /// A canopy made to measure: a teardrop of glass that starts and ends on the body, its edge following the skin, with a frame
    /// along that edge and two bows inside it. Worked out from the body under the pilot's eye, so it fits any plane.
    /// </summary>
    public static class CanopyFit
    {
        public const string GlassId = "canopy", FrameId = "canopy-frame";
        /// <summary>The frames of canopies before this one, replaced with it.</summary>
        public const string MirrorsId = "canopy-mirrors";
        private const string OldFrameId = "canopy-bows";

        /// <summary>The plane's skin as triangles: its bodies and shapes, without glass and cockpit pieces.</summary>
        public static List<MeshData> Skin(PlaneSpec s)
        {
            bool Glass(ShapeSpec x) => x.Material == ShapeSpec.Glass || s.Materials.Any(m => m.Id == x.MaterialId && m.Kind == MaterialDef.Glass);
            var bare = new PlaneSpec
            {
                Name = s.Name, Fuselages = s.Fuselages, Materials = s.Materials, Paint = s.Paint,
                Shapes = s.Shapes.Where(x => x != null && !x.Interior && !Glass(x)).ToList(),
            };
            return DesignGenerator.Generate(bare).Meshes.Where(m => m.Role == null).ToList();
        }

        /// <summary>Only the triangles near a place seen from above, so looking up heights is quick.</summary>
        private static List<MeshData> Near(IEnumerable<MeshData> meshes, double x, double z, double reachX, double reachZ)
        {
            var near = new List<MeshData>();
            foreach (var m in meshes)
            {
                var v = m.Vertices; var t = new List<int>();
                for (int i = 0; i + 2 < m.Triangles.Length; i += 3)
                {
                    bool Out(int axis, double at, double reach)
                    {
                        double a = v[m.Triangles[i] * 3 + axis] - at, b = v[m.Triangles[i + 1] * 3 + axis] - at, c = v[m.Triangles[i + 2] * 3 + axis] - at;
                        return (a > reach && b > reach && c > reach) || (a < -reach && b < -reach && c < -reach);
                    }
                    if (!Out(0, x, reachX) && !Out(2, z, reachZ)) { t.Add(m.Triangles[i]); t.Add(m.Triangles[i + 1]); t.Add(m.Triangles[i + 2]); }
                }
                if (t.Count > 0) near.Add(new MeshData { Vertices = v, Triangles = t.ToArray() });
            }
            return near;
        }

        private static double Pow(double v, double p) => System.Math.Sign(v) * System.Math.Pow(System.Math.Abs(v), p);

        /// <summary>Puts a fitted canopy on the plane in place of the one it has. False when there is no body under the pilot to fit it to.</summary>
        public static bool Apply(PlaneSpec s)
        {
            if (s.Cockpit == null) return false;
            var eye = s.Cockpit.EyeOrDefault();
            double ex = eye[0], ey = eye[1], ez = eye[2];
            var size = (s.Cockpit.Canopy ?? new CanopyDef()).Within();
            // A pilot well to one side sits in a cockpit for two: its glass spans the body.
            double cx = System.Math.Abs(ex) > 0.12 ? 0 : ex, want = System.Math.Abs(ex - cx) + size.WidthM / 2;
            var skin = Near(Skin(s), cx, ez, 1.2, System.Math.Max(size.AheadM, size.BehindM) + 0.6);
            double? H(double x, double z) => CockpitOpening.HighestAt(skin, x, z, ey + 0.6);
            var under = H(cx + 0.003, ez);
            if (under == null || under > ey - 0.02 || under < ey - 1.1) return false;
            double rim = under.Value;

            // As wide as the pilot needs, but on top of the body: its sides may fall off by a hand at most. (Glass over two seats
            // side by side comes further down the cabin's sides, or its bow would run across the pilot's view.)
            double wide = 0, fall = System.Math.Abs(ex - cx) > 0.12 ? 0.55 : 0.22;
            for (double x = 0.05; x <= want + 1e-6; x += 0.01)
            {
                bool holds = new[] { -0.35, 0.0, 0.35 }.All(dz => H(cx - x, ez + dz) is double l && H(cx + x, ez + dz) is double r && System.Math.Min(l, r) > rim - fall);
                if (!holds) break;
                wide = x;
            }
            if (wide < 0.18) return false;
            double Reach(double length, int way)
            {
                while (length > 0.7 && H(cx + 0.003, ez + way * length) == null) length -= 0.05;
                return length;
            }
            double front = Reach(size.AheadM, 1), back = Reach(size.BehindM, -1), peak = ez + 0.10, tall = ey + size.AboveM - rim;

            // The outline: (z, share of the width, share of the height) from the windscreen's foot back to the tail of the fairing.
            var line = new List<(double z, double w, double h)>();
            const int ahead = 10, behind = 14, around = 28;
            for (int i = ahead; i >= 1; i--)
            {
                double t = System.Math.Sin(System.Math.PI / 2 * i / ahead);
                line.Add((peak + (ez + front - peak) * t, System.Math.Pow(System.Math.Max(0, 1 - t * t), 0.40), System.Math.Pow(System.Math.Cos(System.Math.PI / 2 * System.Math.Pow(t, 1.15)), 0.85)));
            }
            for (int i = 0; i <= behind; i++)
            {
                double t = System.Math.Sin(System.Math.PI / 2 * i / behind);
                line.Add((peak - (peak - (ez - back)) * t, System.Math.Pow(System.Math.Max(0, 1 - t * t), 0.42), System.Math.Pow(System.Math.Max(0, 1 - t * t), 1.25)));
            }

            // Each section springs from the skin on both sides and rises over the body's own top there.
            double last = rim;
            var glass = new ShapeSpec { Id = GlassId, Name = "Canopy", MaterialId = Material(s, "glass"), Source = "mesh" };
            var foot = new List<double[]>();
            var mid = new[] { cx, rim, ez };
            double[] Section(double z, double w, double h, double angle, double inset)
            {
                double top = H(cx + 0.003, z) ?? last; last = top;
                double side = System.Math.Min(H(cx - w, z) ?? top - 0.1, H(cx + w, z) ?? top - 0.1);
                double foots = System.Math.Min(side, top) - 0.010, crown = top + System.Math.Max(0.006, tall * h);
                return new[] { cx + (w - inset) * Pow(System.Math.Cos(angle), 0.84), foots + (crown - inset - foots) * Pow(System.Math.Sin(angle), 0.76), z };
            }
            foreach (var (z, w, h) in line)
            {
                double half = System.Math.Max(0.012, wide * w);
                for (int k = 0; k <= around; k++)
                {
                    var p = Section(z, half, h, System.Math.PI * k / around, 0);
                    glass.Vertices.Add(new[] { Round(p[0] - mid[0]), Round(p[1] - mid[1]), Round(p[2] - mid[2]) });
                }
                foot.Add(new[] { half, (glass.Vertices[glass.Vertices.Count - 1][1] + glass.Vertices[glass.Vertices.Count - 1 - around][1]) / 2, z - mid[2] });
            }
            int row = around + 1;
            for (int i = 0; i + 1 < line.Count; i++)
                for (int k = 0; k < around; k++) glass.Faces.Add(new[] { (i + 1) * row + k, (i + 1) * row + k + 1, i * row + k + 1, i * row + k });
            glass.Position = mid.Select(Round).ToArray();

            // The frame: a rail round the glass's edge, and a bow ahead of the panel's sides and one behind the seat, from rail to rail.
            var frame = new KitMesh();
            var mirrors = new KitMesh();
            if (size.FrameM is double broad)
            {
                // The bows are slimmer than the rails and stand in them: their feet go down past the rail's top on both sides.
                double bow = size.BowM ?? broad * 0.55, deep = System.Math.Max(0.010, System.Math.Min(0.024, bow * 0.45));
                // Broad flat rails and bows, with the grips the pilot pulls themself up by and three mirrors on the bow ahead.
                foreach (int side in new[] { -1, 1 })
                    frame.Loft(foot.Select(f => new[] { new Vec3(side * (f[0] + 0.007), f[1] - 0.012, f[2]), new Vec3(side * (f[0] + 0.004), f[1] + broad * 0.62, f[2]), new Vec3(side * System.Math.Max(0.001, f[0] - 0.020), f[1] + broad * 0.62, f[2]), new Vec3(side * System.Math.Max(0.001, f[0] - 0.024), f[1] - 0.012, f[2]) }).ToList());
                foreach (double dz in new[] { -0.46, 0.50 }.Take(size.Bows))
                {
                    double z = ez + dz; int at = line.FindIndex(l => l.z <= z);
                    if (at <= 0) continue;
                    double k = (line[at - 1].z - z) / (line[at - 1].z - line[at].z);
                    double w = wide * (line[at - 1].w + k * (line[at].w - line[at - 1].w)), h = line[at - 1].h + k * (line[at].h - line[at - 1].h);
                    Vec3 At(double angle, double inset, double along) { last = rim; var p = Section(z, w, h, angle, inset); return new Vec3(p[0] - mid[0], p[1] - mid[1], p[2] - mid[2] + along); }
                    frame.Loft(Enumerable.Range(0, 41).Select(i => System.Math.PI * i / 40).Select(a => new[] { At(a, -0.003, -bow / 2), At(a, -0.003, bow / 2), At(a, deep, bow / 2 - 0.004), At(a, deep, 0.004 - bow / 2) }).ToList());
                    if (dz < 0) continue;
                    foreach (double side in new[] { -1.0, 1.0 })
                    {
                        var path = new[] { (0.62, deep - 0.004), (0.58, deep + 0.036), (0.38, deep + 0.036), (0.34, deep - 0.004) }.Select(g => At(System.Math.PI / 2 - side * (System.Math.PI / 2 - g.Item1), g.Item2, 0)).Select(q => new[] { q.X, q.Y, q.Z }).ToArray();
                        frame.Tube(0.0070, 10, path);
                    }
                    foreach (var (a, sx) in new[] { (System.Math.PI / 2, 0.16), (0.98, 0.10), (System.Math.PI - 0.98, 0.10) })
                    {
                        var q = At(a, deep + 0.026, -bow * 0.5 - 0.008); double roll = (a - System.Math.PI / 2) * 180 / System.Math.PI * 0.75;
                        frame.Box(q.X, q.Y, q.Z, sx, 0.050, 0.014, 0.005, roll: roll);
                        mirrors.Box(q.X, q.Y, q.Z - 0.008, sx - 0.012, 0.038, 0.003, roll: roll);
                    }
                }
            }
            else foreach (int side in new[] { -1, 1 })
                frame.Tube(0.013, 8, foot.Select(f => new[] { side * f[0], f[1] + 0.012, f[2] }).ToArray());
            foreach (double dz in new[] { -0.46, 0.50 }.Take(size.FrameM == null ? size.Bows : 0))
            {
                double z = ez + dz;
                int at = line.FindIndex(l => l.z <= z);
                if (at <= 0) continue;
                double k = (line[at - 1].z - z) / (line[at - 1].z - line[at].z);
                double w = wide * (line[at - 1].w + k * (line[at].w - line[at - 1].w)), h = line[at - 1].h + k * (line[at].h - line[at - 1].h);
                last = rim;
                frame.Tube(0.014, 10, Enumerable.Range(0, 37).Select(i => Section(z, w, h, System.Math.PI * i / 36, 0.008)).Select(p => new[] { p[0] - mid[0], p[1] - mid[1], p[2] - mid[2] }).ToArray());
            }

            int place = s.Shapes.FindIndex(x => x?.Id == GlassId);
            s.Shapes.RemoveAll(x => x?.Id == GlassId || x?.Id == FrameId || x?.Id == MirrorsId || x?.Id == OldFrameId);
            s.Shapes.InsertRange(place < 0 ? 0 : System.Math.Min(place, s.Shapes.Count), new[] { glass, frame.ToShape(FrameId, "Canopy frame", glass.Position, Material(s, "cockpit")) });
            if (!mirrors.IsEmpty)
            {
                if (!s.Materials.Any(m => m.Id == "mirror")) s.Materials.Add(new MaterialDef { Id = "mirror", Name = "Mirror", Color = new[] { 0.85, 0.88, 0.90, 1.0 }, Metallic = 1, Smoothness = 0.97 });
                s.Shapes.Insert(s.Shapes.FindIndex(x => x?.Id == FrameId) + 1, mirrors.ToShape(MirrorsId, "Canopy mirrors", glass.Position, "mirror"));
            }
            CockpitRoom.Trim(s);   // a cockpit already in place keeps inside the new glass
            return true;
        }

        /// <summary>Hinges the fitted canopy at its tail, so it stands open when the plane is parked and blows off when the pilot ejects.</summary>
        public static bool Hinge(PlaneSpec s)
        {
            var glass = s.Shapes.FirstOrDefault(x => x?.Id == GlassId && x.Vertices != null && x.Vertices.Count > 0);
            if (glass == null) return false;
            double low = glass.Vertices.Min(v => v[1]), high = glass.Vertices.Max(v => v[1]), back = glass.Vertices.Min(v => v[2]);
            glass.Motion = new MotionDef
            {
                Driver = MotionDef.Canopy, Axis = new double[] { 1, 0, 0 }, Amount = -35, Seconds = 2.5,
                Pivot = new[] { Round(glass.Position[0]), Round(glass.Position[1] + low + (high - low) * 0.1), Round(glass.Position[2] + back) },
            };
            foreach (var frame in s.Shapes.Where(x => x?.Id == FrameId || x?.Id == MirrorsId)) frame.Motion = new MotionDef { Driver = MotionDef.None, AttachedTo = GlassId, Amount = 0 };
            return true;
        }

        private static double Round(double v) => System.Math.Round(v, 5);

        /// <summary>The palette's canopy glass or cockpit grey, added when the plane has none.</summary>
        private static string Material(PlaneSpec s, string id)
        {
            if (!s.Materials.Any(m => m.Id == id))
                s.Materials.Add(id == "glass"
                    ? new MaterialDef { Id = "glass", Name = "Canopy glass", Kind = MaterialDef.Glass, Color = new[] { 0.55, 0.66, 0.74, 0.28 }, Metallic = 0.2, Smoothness = 0.95 }
                    : new MaterialDef { Id = "cockpit", Name = "Cockpit grey", Color = new[] { 0.17, 0.18, 0.19, 1.0 }, Metallic = 0.1, Smoothness = 0.35 });
            return id;
        }
    }
}
