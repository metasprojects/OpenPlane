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
        /// <summary>The solid fairing behind the glass, when it has one.</summary>
        public const string TailId = "canopy-tail";
        private const string OldFrameId = "canopy-bows";

        /// <summary>The plane's skin as triangles: its bodies and shapes, without glass and cockpit pieces.</summary>
        public static List<MeshData> Skin(PlaneSpec s)
        {
            bool Glass(ShapeSpec x) => x.Material == ShapeSpec.Glass || s.Materials.Any(m => m.Id == x.MaterialId && m.Kind == MaterialDef.Glass);
            var bare = new PlaneSpec
            {
                Name = s.Name, Fuselages = s.Fuselages, Materials = s.Materials, Paint = s.Paint,
                Shapes = s.Shapes.Where(x => x != null && !x.Interior && x.Id != TailId && !Glass(x)).ToList(),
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
            // With a second seat behind, the glass runs on over it and is highest there.
            var second = s.Cockpit.RearEye(); double behindM = second == null ? 0 : ez - second[2];
            // A pilot well to one side sits in a cockpit for two: its glass spans the body.
            double cx = System.Math.Abs(ex) > 0.12 ? 0 : ex, want = System.Math.Abs(ex - cx) + size.WidthM / 2;
            var skin = Near(Skin(s), cx, ez, 1.2, System.Math.Max(size.AheadM, size.BehindM + behindM) + 0.6);
            double? H(double x, double z) => CockpitOpening.HighestAt(skin, x, z, ey + 0.6);
            var under = H(cx + 0.003, ez);
            if (under == null || under > ey - 0.02 || under < ey - 1.1) return false;
            double rim = under.Value;

            // As wide as the pilot needs, but on top of the body: its sides may fall off by a hand at most. (Glass over two seats
            // side by side comes further down the cabin's sides, or its bow would run across the pilot's view.)
            double wide = 0, fall = System.Math.Abs(ex - cx) > 0.12 ? 0.55 : 0.22;
            for (double x = 0.05; x <= want + 1e-6; x += 0.01)
            {
                bool holds = new[] { -0.35, 0.0, 0.35 }.All(dz => H(cx - x, ez + dz) is double l && H(cx + x, ez + dz) is double r && System.Math.Min(l, r) > rim - fall)
                    && (second == null || new[] { -0.35, 0.0, 0.35 }.All(dz => H(cx - x, second[2] + dz) is double l && H(cx + x, second[2] + dz) is double r && System.Math.Min(l, r) > (H(cx + 0.003, second[2] + dz) ?? rim) - fall));
                if (!holds) break;
                wide = x;
            }
            if (wide < 0.18) return false;
            double Reach(double length, int way)
            {
                while (length > 0.7 && H(cx + 0.003, ez + way * length) == null) length -= 0.05;
                return length;
            }
            double front = Reach(size.AheadM, 1), back = Reach(size.BehindM + behindM, -1), peak = ez + 0.10, tall = ey + size.AboveM - rim;

            // The outline: (z, share of the width, height of its top line) from the windscreen's foot back to the tail of the fairing.
            var line = new List<(double z, double w, double y)>();
            const int ahead = 10, behind = 14, around = 28;
            double Top(double z) => H(cx + 0.003, z) ?? rim;
            // Over two seats one curve climbs from the windscreen's foot, past the first helmet, to its highest place over the second.
            double high = (second == null ? ey : second[1]) + size.AboveM, peak2 = second == null ? peak : second[2] + 0.05;
            double Sweep(double z)
            {
                double low = Top(ez + front), to = ez + front - peak2, share = System.Math.Max(0.002, high - ey - size.AboveM) / System.Math.Max(0.05, high - low);
                double bend = System.Math.Max(1.6, System.Math.Min(6, System.Math.Log(share) / System.Math.Log((peak - peak2) / to)));
                return high - (high - low) * System.Math.Pow(System.Math.Max(0, (z - peak2) / to), bend);
            }
            for (int i = ahead; i >= 1; i--)
            {
                double t = System.Math.Sin(System.Math.PI / 2 * i / ahead);
                double z = peak + (ez + front - peak) * t;
                line.Add((z, System.Math.Pow(System.Math.Max(0, 1 - t * t), 0.40), second == null ? Top(z) + tall * System.Math.Pow(System.Math.Cos(System.Math.PI / 2 * System.Math.Pow(t, 1.15)), 0.85) : Sweep(z)));
            }
            const int between = 9;
            for (int i = 0; second != null && i < between; i++) { double z = peak + (peak2 - peak) * i / between; line.Add((z, 1, Sweep(z))); }
            // Behind the seats one curve falls to the back's own top where the canopy ends, and leaves it there at the back's own slope.
            // (It keeps to itself whatever the body does underneath: measured from the body, it dips where a low deck ends at a high back.)
            double tip = ez - back, long2 = peak2 - tip, endTop = Top(tip), steep = 0;
            if (H(cx + 0.003, tip - 0.25) is double after) steep = System.Math.Max(0, System.Math.Min((endTop - after) / 0.25, (high - endTop) / long2));
            double Share(double z) => System.Math.Max(0, System.Math.Min(1, (peak2 - z) / long2));
            double Fall(double z) { double t = Share(z), f = System.Math.Pow(1 - t * t, 1.25); return (endTop + steep * (z - tip)) * (1 - f) + high * f; }

            // A solid end runs into a back that stands up behind the seat: glass and end together narrow to that back's width.
            // On a low flat deck they close to a rounded point instead.
            double? Least(double x, double z) => H(cx - x, z) is double l && H(cx + x, z) is double r ? System.Math.Min(l, r) : (double?)null;
            double level = Least(wide, second == null ? ez : second[2]) ?? rim - 0.1, backs = 0;
            if (size.TailM != null && endTop - level > 0.15) for (double x = 0.02; x <= wide + 1e-6 && Least(x, tip) > level + 0.2 * (endTop - level); x += 0.005) backs = x;
            bool runs = backs > 0.06;
            double Width(double z)
            {
                double t = Share(z);
                if (!runs) return System.Math.Pow(1 - t * t, 0.42);
                double w = 1 - (1 - backs / wide) * t * t * (3 - 2 * t);
                while (w > 0.3 && !(Least(wide * w, z) > rim - fall - 0.1)) w -= 0.02;
                return w;
            }
            for (int i = 0; i <= behind; i++) { double z = peak2 - long2 * System.Math.Sin(System.Math.PI / 2 * i / behind); line.Add((z, Width(z), Fall(z))); }

            // With a solid tail the glass ends at a section of its own, where the end frame stands.
            int end = line.Count - 1;
            if (size.TailM is double solid)
            {
                double z = tip + System.Math.Min(solid, (second == null ? back : size.BehindM) * 0.7);
                end = line.FindIndex(l => l.z < z + 0.02); if (line[end].z > z - 0.02) line.RemoveAt(end);
                line.Insert(end, (z, Width(z), Fall(z)));
                if (runs)
                {
                    const int steps = 16; line.RemoveRange(end + 1, line.Count - end - 1);
                    for (int i = 1; i <= steps; i++) { double at = z - (z - tip) * i / steps; line.Add((at, Width(at), Fall(at))); }
                    line.Add((tip - 0.004, Width(tip), Fall(tip)));      // (the lip at its rear edge, see Joined)
                }
            }
            // The top line never dips: it stays over the body, and where that stands higher the glass ahead of it does too.
            double floor = double.NegativeInfinity;
            for (int i = line.Count - 1; i >= 0 && line[i].z <= peak2 + 1e-9; i--)
            {
                floor = System.Math.Max(floor, System.Math.Max(line[i].y, Top(line[i].z) + 0.006));
                if (endTop < high) line[i] = (line[i].z, line[i].w, floor);
            }

            // Each section springs from the skin on both sides and rises over the body's own top there.
            double last = rim;
            var glass = new ShapeSpec { Id = GlassId, Name = "Canopy", MaterialId = Material(s, "glass"), Source = "mesh" };
            var foot = new List<double[]>();
            var mid = new[] { cx, rim, ez };
            double[] Section(double z, double w, double y, double angle, double inset)
            {
                double top = H(cx + 0.003, z) ?? last; last = top;
                double side = System.Math.Min(H(cx - w, z) ?? top - 0.1, H(cx + w, z) ?? top - 0.1);
                double foots = System.Math.Min(side, top) - 0.010, crown = System.Math.Max(y, top + 0.006);
                return new[] { cx + (w - inset) * Pow(System.Math.Cos(angle), 0.84), foots + (crown - inset - foots) * Pow(System.Math.Sin(angle), 0.76), z };
            }
            double seam = Least(System.Math.Max(0.012, wide * line[end].w), line[end].z) ?? level;
            // A solid end that runs into the back starts as the glass's last section and lies down on the body's own, its sides first and its top line last.
            // It stays a few millimetres over the skin like a real fairing and ends in a small lip that dips under it, at the sides and behind: one
            // clean edge all round. (Two surfaces that run into each other at no angle meet in a ragged line.)
            const double proud = 0.005;
            double Ease(double t) { t = System.Math.Max(0, System.Math.Min(1, t)); return t * t * (3 - 2 * t); }
            double[] Joined(double z, double w, double y, double angle, double u)
            {
                double low = System.Math.Min(seam, Least(w, z) ?? seam) - 0.010, px = w * Pow(System.Math.Cos(angle), 0.84), py = (y - low) * Pow(System.Math.Sin(angle), 0.76);
                bool In(double k) => H(cx + px * k, z) is double top && top > low + py * k;
                double a = 1; while (a > 0 && !In(a)) a -= 0.02;
                if (a > 0 && a < 1) { double b = a + 0.02; for (int i = 0; i < 12; i++) { double c = (a + b) / 2; if (In(c)) a = c; else b = c; } }
                double reach = System.Math.Sqrt(px * px + py * py), skin = a, sin = System.Math.Pow(System.Math.Abs(System.Math.Sin(angle)), 6);
                double crest = System.Math.Max(0, y - proud - Top(z)) * sin;      // the top line comes down by itself
                skin += crest / System.Math.Max(0.02, reach);
                double share = Ease(u) * (1 - sin) + Ease((u - 0.6) / 0.4) * sin, scale = 1 + (skin - 1) * share;
                double at = low + py * scale;
                if (H(cx + px * scale, z) is double under2) at = System.Math.Max(at + (under2 + proud + crest - at) * share, under2 - 0.02 + (0.02 + proud) * Ease(u * 3));
                return new[] { cx + px * scale, at, z };
            }
            List<double[]> JoinedRow(double z, double w, double y, double u)
            {
                bool lip = u > 1 + 1e-9; if (lip) { z = tip; u = 1; }
                var ring = Enumerable.Range(0, around + 1).Select(k => Joined(z, w, y, System.Math.PI * k / around, u)).ToList();
                // Its feet draw in under the points beside them, so the edge along its sides is as steep as the one behind.
                foreach (var (k, beside, side) in new[] { (0, 1, 1), (around, around - 1, -1) })
                {
                    double x = ring[beside][0] + side * 0.003, y2 = (H(ring[beside][0], z) ?? ring[beside][1]) - 0.012;
                    ring[k][0] += (x - ring[k][0]) * Ease(u); ring[k][1] += (y2 - ring[k][1]) * Ease(u);
                }
                if (lip) foreach (var p in ring) { p[1] = System.Math.Min(p[1], (H(p[0], z) ?? p[1]) - 0.012); p[2] = tip - 0.004; }
                return ring;
            }
            for (int i = 0; i < line.Count; i++)
            {
                var (z, w, y) = line[i];
                double half = System.Math.Max(0.012, wide * w); var joined = runs && i > end ? JoinedRow(z, half, y, (line[end].z - z) / (line[end].z - tip)) : null;
                for (int k = 0; k <= around; k++)
                {
                    double angle = System.Math.PI * k / around;
                    var p = joined?[k] ?? Section(z, half, y, angle, 0);
                    glass.Vertices.Add(new[] { Round(p[0] - mid[0]), Round(p[1] - mid[1]), Round(p[2] - mid[2]) });
                }
                foot.Add(new[] { half, (glass.Vertices[glass.Vertices.Count - 1][1] + glass.Vertices[glass.Vertices.Count - 1 - around][1]) / 2, z - mid[2] });
            }
            int row = around + 1;
            for (int i = 0; i + 1 < line.Count; i++)
                for (int k = 0; k < around; k++) glass.Faces.Add(new[] { (i + 1) * row + k, (i + 1) * row + k + 1, i * row + k + 1, i * row + k });
            glass.Position = mid.Select(Round).ToArray();
            ShapeSpec? tail = null;
            if (end < line.Count - 1)
            {
                // The rows behind the end frame, closed towards the pilot, underneath and at the end.
                tail = new ShapeSpec { Id = TailId, Name = "Canopy tail", Source = "mesh", Position = glass.Position.ToArray(), Vertices = glass.Vertices.Skip(end * row).ToList() };
                tail.Faces.AddRange(glass.Faces.Skip(end * around).Select(f => f.Select(v => v - end * row).ToArray()));
                int rows = line.Count - end, rear = (rows - 1) * row;
                for (int k = 1; k < around; k++) { tail.Faces.Add(new[] { 0, k, k + 1 }); tail.Faces.Add(new[] { rear, rear + k + 1, rear + k }); }
                for (int i = 0; i + 1 < rows; i++) tail.Faces.Add(new[] { i * row, i * row + around, (i + 1) * row + around, (i + 1) * row });
                glass.Vertices.RemoveRange((end + 1) * row, glass.Vertices.Count - (end + 1) * row); glass.Faces.RemoveRange(end * around, glass.Faces.Count - end * around);
                foot.RemoveRange(end + 1, foot.Count - end - 1);
            }

            // The frame: a rail round the glass's edge, and a bow ahead of the panel's sides and one behind the seat, from rail to rail.
            // (Over two seats the first bow stands between them, behind the front headrest; a third can stand behind the second.)
            var bows = (second == null ? new[] { -0.46, 0.50 } : new[] { 0.70 - behindM, 0.50, -behindM - 0.46 }).Take(size.Bows).ToArray();
            var frame = new KitMesh();
            var mirrors = new KitMesh();
            if (size.FrameM is double broad)
            {
                // The bows are slimmer than the rails and stand in them: their feet go down past the rail's top on both sides.
                double bow = size.BowM ?? broad * 0.55, deep = System.Math.Max(0.010, System.Math.Min(0.024, bow * 0.45));
                // Broad flat rails and bows, with the grips the pilot pulls themself up by and three mirrors on the bow ahead.
                foreach (int side in new[] { -1, 1 })
                    frame.Loft(foot.Select(f => new[] { new Vec3(side * (f[0] + 0.007), f[1] - 0.012, f[2]), new Vec3(side * (f[0] + 0.004), f[1] + broad * 0.62, f[2]), new Vec3(side * System.Math.Max(0.001, f[0] - 0.020), f[1] + broad * 0.62, f[2]), new Vec3(side * System.Math.Max(0.001, f[0] - 0.024), f[1] - 0.012, f[2]) }).ToList());
                foreach (double dz in bows.Concat(tail == null ? new double[0] : new[] { line[end].z - ez - 0.0001 }))
                {
                    double z = ez + dz; int at = line.FindIndex(l => l.z <= z);
                    if (at <= 0) continue;
                    double k = (line[at - 1].z - z) / (line[at - 1].z - line[at].z);
                    double w = wide * (line[at - 1].w + k * (line[at].w - line[at - 1].w)), y = line[at - 1].y + k * (line[at].y - line[at - 1].y);
                    Vec3 At(double angle, double inset, double along) { last = rim; var p = Section(z, w, y, angle, inset); return new Vec3(p[0] - mid[0], p[1] - mid[1], p[2] - mid[2] + along); }
                    frame.Loft(Enumerable.Range(0, 41).Select(i => System.Math.PI * i / 40).Select(a => new[] { At(a, -0.003, -bow / 2), At(a, -0.003, bow / 2), At(a, deep, bow / 2 - 0.004), At(a, deep, 0.004 - bow / 2) }).ToList());
                    if (dz < 0) continue;
                    foreach (double side in new[] { -1.0, 1.0 })
                    {
                        var path = new[] { (0.62, deep - 0.004), (0.58, deep + 0.036), (0.38, deep + 0.036), (0.34, deep - 0.004) }.Select(g => At(System.Math.PI / 2 - side * (System.Math.PI / 2 - g.Item1), g.Item2, 0)).Select(q => new[] { q.X, q.Y, q.Z }).ToArray();
                        frame.Tube(0.0070, 10, path);
                    }
                    double seen = (size.MirrorM ?? 0.16) / 0.16;      // (the mirrors' size)
                    if (seen > 0) foreach (var (a, sx) in new[] { (System.Math.PI / 2, 0.16 * seen), (0.98, 0.10 * seen), (System.Math.PI - 0.98, 0.10 * seen) })
                    {
                        var q = At(a, deep + 0.026, -bow * 0.5 - 0.008); double roll = (a - System.Math.PI / 2) * 180 / System.Math.PI * 0.75;
                        frame.Box(q.X, q.Y, q.Z, sx, 0.050 * seen, 0.014, 0.005, roll: roll);
                        mirrors.Box(q.X, q.Y, q.Z - 0.008, sx - 0.012, 0.050 * seen - 0.012, 0.003, roll: roll);
                    }
                }
            }
            else foreach (int side in new[] { -1, 1 })
                frame.Tube(0.013, 8, foot.Select(f => new[] { side * f[0], f[1] + 0.012, f[2] }).ToArray());
            foreach (double dz in bows.Take(size.FrameM == null ? bows.Length : 0).Concat(tail == null || size.FrameM != null ? new double[0] : new[] { line[end].z - ez - 0.0001 }))
            {
                double z = ez + dz;
                int at = line.FindIndex(l => l.z <= z);
                if (at <= 0) continue;
                double k = (line[at - 1].z - z) / (line[at - 1].z - line[at].z);
                double w = wide * (line[at - 1].w + k * (line[at].w - line[at - 1].w)), y = line[at - 1].y + k * (line[at].y - line[at - 1].y);
                last = rim;
                frame.Tube(0.014, 10, Enumerable.Range(0, 37).Select(i => Section(z, w, y, System.Math.PI * i / 36, 0.008)).Select(p => new[] { p[0] - mid[0], p[1] - mid[1], p[2] - mid[2] }).ToArray());
            }

            int place = s.Shapes.FindIndex(x => x?.Id == GlassId);
            // A painted solid end keeps its paint and its material when it is fitted again.
            if (tail != null && s.Shapes.FirstOrDefault(x => x?.Id == TailId) is ShapeSpec had) { tail.PaintArea = had.PaintArea; tail.Material = had.Material; tail.MaterialId = had.MaterialId; }
            s.Shapes.RemoveAll(x => x?.Id == GlassId || x?.Id == FrameId || x?.Id == MirrorsId || x?.Id == OldFrameId || x?.Id == TailId);
            s.Shapes.InsertRange(place < 0 ? 0 : System.Math.Min(place, s.Shapes.Count), new[] { glass, frame.ToShape(FrameId, "Canopy frame", glass.Position, Material(s, "cockpit")) });
            if (tail != null) s.Shapes.Insert(s.Shapes.FindIndex(x => x?.Id == FrameId) + 1, tail);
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
            // A long one over two seats lifts off to the right, as on real trainers.
            if (s.Cockpit?.RearSeat != null)
            {
                double side = glass.Vertices.Max(v => v[0]);
                glass.Motion = new MotionDef { Driver = MotionDef.Canopy, Axis = new double[] { 0, 0, 1 }, Amount = -70, Seconds = 3, Pivot = new[] { Round(glass.Position[0] + side), Round(glass.Position[1] + low + (high - low) * 0.1), Round(glass.Position[2]) } };
            }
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
