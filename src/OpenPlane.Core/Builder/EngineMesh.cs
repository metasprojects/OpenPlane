using System.Collections.Generic;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;

namespace OpenPlane.Core.Builder
{
    /// <summary>
    /// What an engine looks like: a jet's cowl with its lip, intake, fan and nozzle (petals with an afterburner), a ramjet's spike,
    /// a propeller with twisted blades. Thrust points along +z. It never reaches outside the plain casing the engine always had
    /// (its diameter, three times as long), so bodies made round one still cover it.
    /// </summary>
    public static class EngineMesh
    {
        /// <summary>What a triangle is made of (<see cref="Materials"/>).</summary>
        public const int Casing = 0, Lip = 1, Inside = 2, Blades = 3, Petals = 4, Tips = 5, Fittings = 6;

        public static List<MaterialDef> Materials()
        {
            MaterialDef M(string name, double r, double g, double b, double metal, double smooth)
                => new MaterialDef { Name = name, Kind = MaterialDef.Paint, Color = new[] { r, g, b, 1 }, Metallic = metal, Smoothness = smooth, Skin = OpenPlane.Core.Skin.SkinTexture.Smooth };
            return new List<MaterialDef>
            {
                M("Engine casing", 0.36, 0.37, 0.39, 0.6, 0.45), M("Intake lip", 0.72, 0.73, 0.75, 0.9, 0.75), M("Engine inside", 0.055, 0.055, 0.06, 0.2, 0.25),
                M("Engine blades", 0.42, 0.43, 0.46, 0.8, 0.6), M("Nozzle", 0.19, 0.18, 0.175, 0.8, 0.4), M("Blade tips", 0.86, 0.66, 0.08, 0, 0.45), M("Engine fittings", 0.17, 0.17, 0.18, 0.5, 0.4),
            };
        }

        public static bool IsProp(EngineDef e) => e.Type == "piston-prop" || e.Type == "turboprop" || e.Type == "electric-prop" || (e.PropDiameterM ?? 0) > 0;

        /// <summary>The part that stands still; null for a propeller, whose engine sits in the body.</summary>
        public static MeshData? Body(EngineDef e)
        {
            if (e.Type == "rotor" || e.Type == "turboshaft" || IsProp(e)) return null;
            if (e.Type == Physics.EngineCurves.Rocket) return Rocket(e);
            var b = new SolidMesh(Inside);
            double D = Diameter(e), R = D / 2, L = System.Math.Max(1.2, D * 3), front = L / 2, back = -L / 2, w = 0.006 * D;
            bool ram = e.Type == Physics.EngineCurves.Ramjet, burner = !ram && e.AfterburnerThrustN > 0;
            const int sides = 48;
            double nozzle = burner ? 0.62 * D : 0.40 * D, start = back + nozzle, fan = front - 0.5 * D;

            // From the fan forward along the intake, round the lip and back along the casing.
            var wall = new List<(double z, double r, int mat)> { (fan - 0.04 * D, 0.86 * R, Inside), (fan + 0.02 * D, 0.86 * R, Casing), (front - 0.2 * D, 0.845 * R, Casing), (front - 0.07 * D, 0.87 * R, Lip) };
            for (int i = 0; i <= 8; i++) { double a = i / 8.0 * System.Math.PI; wall.Add((front - 0.05 * D + 0.05 * D * System.Math.Sin(a), (0.945 - 0.05 * System.Math.Cos(a)) * R, Lip)); }
            wall.Add((front - 0.09 * D, 0.997 * R, Casing));
            // Widest round the fan, then drawn in, so that what is bolted on to it still fits inside its diameter.
            double Hull(double z)
            {
                double s = (front - 0.09 * D - z) / (front - 0.09 * D - start), neck = System.Math.Min(1, System.Math.Max(0, (s - 0.10) / 0.12)), rear = System.Math.Max(0, (s - 0.3) / 0.7);
                return R * (0.997 - 0.07 * neck * neck * (3 - 2 * neck) - 0.045 * rear * rear);
            }
            foreach (double t in new[] { 0.05, 0.17, 0.30, 0.42, 0.55, 0.68, 0.80, 0.90, 0.97 })
            {
                double z = front - 0.09 * D - t * (front - 0.09 * D - start), r = Hull(z);
                wall.Add((z + w, r, Inside)); wall.Add((z + w * 0.5, r * 0.985, Inside)); wall.Add((z - w * 0.5, r * 0.985, Inside)); wall.Add((z - w, r, t > 0.9 ? Petals : Casing));
            }
            double root = Hull(start), end = 0.84 * R;
            wall.Add((start, root, Petals));
            // The nozzle: a plain one goes on in one piece, a movable one is petals over their seals.
            if (!burner) { wall.Add((back + 0.01 * D, end + 0.012 * R, Petals)); wall.Add((back, end, Petals)); wall.Add((back + 0.012 * D, end - 0.03 * R, Inside)); }
            else { wall.Add((back + 0.03 * D, end * 0.965, Petals)); wall.Add((back + 0.03 * D, end * 0.92, Inside)); }
            double deep = back + (ram ? 1.5 : 1.1) * D;
            wall.Add((start, 0.80 * R, Inside)); wall.Add((deep, 0.72 * R, Inside));
            b.Wall(wall, sides);
            if (burner)
            {
                const int n = 16;
                for (int i = 0; i < n; i++)
                {
                    double a = 2 * System.Math.PI * i / n, half = System.Math.PI / n * 0.80;
                    Vec3 P(double turn, double r, double z) => new Vec3(r * System.Math.Cos(a + turn), r * System.Math.Sin(a + turn), z);
                    double r0 = root * 1.004, r1 = end * 1.0, t = 0.022 * D;
                    b.Loft(new[]
                    {
                        new[] { P(-half, r0 - t, start), P(half, r0 - t, start), P(half, r0, start), P(0, r0 + 0.004 * D, start), P(-half, r0, start) },
                        new[] { P(-half, (r0 + r1) / 2 - t, start - nozzle * 0.5), P(half, (r0 + r1) / 2 - t, start - nozzle * 0.5), P(half, (r0 + r1) / 2 + 0.006 * D, start - nozzle * 0.5), P(0, (r0 + r1) / 2 + 0.012 * D, start - nozzle * 0.5), P(-half, (r0 + r1) / 2 + 0.006 * D, start - nozzle * 0.5) },
                        new[] { P(-half * 0.9, r1 - t, back), P(half * 0.9, r1 - t, back), P(half * 0.9, r1 - t * 0.35, back), P(0, r1 - t * 0.2, back), P(-half * 0.9, r1 - t * 0.35, back) },
                    }, new[] { Petals, Petals });
                }
            }
            // What shows up the nozzle: flame holders, then the turbine with its cone.
            foreach (double r in burner || ram ? new[] { 0.34, 0.56 } : new double[0])
            {
                double z = deep - 0.25 * D, t = 0.022 * D;
                b.Wall(new List<(double, double, int)> { (z + t, r * R, Fittings), (z - t, r * R + t, Fittings), (z - t, r * R - t, Fittings), (z + t, r * R, Fittings) }, 32);
            }
            if (!ram)
            {
                b.Face(deep, 0.72 * R, false, Inside, sides);
                var cone = new List<(double z, double r, int mat)>();
                for (int i = 0; i <= 6; i++) { double t = i / 6.0; cone.Add((deep - 0.34 * D * t, System.Math.Max(0.004, 0.34 * R * System.Math.Sqrt(1 - t * t * 0.98)), Petals)); }
                b.Wall(cone, 24);
                for (int i = 0; i < 24; i++) Blade(b, 2 * System.Math.PI * i / 24, 0.34 * R, 0.72 * R, deep - 0.02 * D, 0.07 * D, 35, 0.006 * D, Petals);
                b.Face(fan - 0.04 * D, 0.86 * R, true, Inside, sides);
            }
            else
            {
                // A ramjet's spike reaches out of its intake no further than the casing, held by three struts.
                var spike = new List<(double z, double r, int mat)>();
                foreach (var (z, r) in new[] { (0.0, 0.004), (0.35, 0.22), (0.55, 0.36), (0.75, 0.44), (1.0, 0.46), (1.35, 0.36), (1.6, 0.16) }) spike.Add((front - z * D, r * R, z < 0.7 ? Lip : Casing));
                b.Lathe(spike, 32);
                foreach (double a in new[] { 90.0, 210, 330 }) Blade(b, a * System.Math.PI / 180, 0.4 * R, 0.86 * R, front - 0.95 * D, 0.35 * D, 90, 0.02 * D, Casing);
                b.Face(deep + 0.02 * D, 0.72 * R, false, Inside, sides);
            }
            // The gearbox and pumps under the casing, and the pipes along it.
            if (!ram)
            {
                double z = front - 0.42 * L;
                b.Box(0, -0.89 * R, z, 0.50 * R, 0.19 * R, 0.62 * D, Fittings);
                b.Housing(242, z - 0.10 * D, 0.32 * D, 0.92 * R, 0.07 * R, 0.24 * R, Casing);
                b.Housing(298, z + 0.05 * D, 0.44 * D, 0.92 * R, 0.07 * R, 0.24 * R, Fittings);
                foreach (var (angle, long_, wide) in new[] { (208.0, 1.05, 0.05), (216.0, 0.80, 0.04), (330.0, 1.10, 0.05), (28.0, 0.90, 0.045), (152.0, 0.70, 0.06) })
                    b.Housing(angle, z - 0.12 * D, long_ * D, 0.92 * R, 0.045 * R, wide * R, Fittings);
            }
            return b.ToMesh("engine");
        }

        /// <summary>A rocket engine: its bell at the back, the chamber with its cooling rings before that, and the pumps with their pipes in front.</summary>
        private static MeshData Rocket(EngineDef e)
        {
            var b = new SolidMesh(Inside); var d = (e.RocketDesign ?? new Engines.RocketDesign()).Sane();
            double D = Diameter(e), L = System.Math.Max(1.2, D * 3), back = -L / 2; int n = d.Chambers; double ring = n == 1 ? 0 : 1, one = n == 1 ? D / 2 : D / 2 / (1 + 1 / System.Math.Sin(System.Math.PI / n)) * 0.98;
            ring = n == 1 ? 0 : D / 2 - one;
            double throat = one / System.Math.Max(1.5, System.Math.Sqrt(d.Bell)), chamber = System.Math.Min(one, throat * 1.9), bell = System.Math.Min(L * 0.45, System.Math.Max(one * 1.1, (one - throat) / 0.27 * 0.8)), body = System.Math.Min(L * 0.3, throat * 5 + 0.05), w = 0.02 * one;
            for (int k = 0; k < n; k++)
            {
                double a = 2 * System.Math.PI * (k + 0.5) / n; var o = new SolidMesh(Inside);
                var wall = new List<(double z, double r, int mat)>(); double join = back + bell, front = join + body;
                // Round the front of the chamber, down its outside, along the bell to its lip and back up the inside.
                wall.Add((front + 0.02 * D, 0.004, Fittings)); wall.Add((front + 0.02 * D, chamber * 0.7, Fittings)); wall.Add((front, chamber, Casing)); wall.Add((join + body * 0.4, chamber, Casing)); wall.Add((join + body * 0.15, throat * 1.25, Casing)); wall.Add((join, throat + w, Petals));
                double Bell(double t) => throat + (one * 0.985 - throat) * (1 - System.Math.Pow(1 - t, 1.75));
                for (int i = 1; i <= 12; i++) { double t = i / 12.0; wall.Add((join - bell * t, Bell(t) + (i == 12 ? 0 : w * 0.6), Petals)); if (i == 4 || i == 8) { wall.Add((join - bell * t - 0.4 * w, Bell(t) + 1.8 * w, Fittings)); wall.Add((join - bell * t - 1.4 * w, Bell(t) + 1.8 * w, Fittings)); wall.Add((join - bell * t - 1.8 * w, Bell(t) + w * 0.6, Petals)); } }
                for (int i = 12; i >= 0; i--) { double t = i / 12.0; wall.Add((join - bell * t + 0.2 * w, System.Math.Max(0.004, Bell(t) - w), Inside)); }
                wall.Add((join + body * 0.2, throat * 0.9, Inside)); wall.Add((join + body * 0.5, chamber * 0.85, Inside)); wall.Add((join + body * 0.9, 0.004, Inside));
                o.Wall(wall, 40); b.Add(o, ring * System.Math.Cos(a), ring * System.Math.Sin(a));
            }
            // The pumps on their shaft and the pipes from them to the chambers.
            double z0 = back + bell + body + 0.05 * D, z1 = System.Math.Min(L / 2, z0 + System.Math.Max(0.35 * D, 0.2)), r = System.Math.Min(D * 0.42, System.Math.Max(chamber, 0.05)), s = z1 - z0;
            b.Lathe(new List<(double z, double r, int mat)> { (z1, 0.004, Fittings), (z1, r * 0.55, Fittings), (z1 - 0.12 * s, r, Casing), (z1 - 0.32 * s, r, Casing), (z1 - 0.38 * s, r * 0.45, Fittings), (z1 - 0.55 * s, r * 0.45, Fittings), (z1 - 0.6 * s, r * 0.85, Casing), (z1 - 0.8 * s, r * 0.85, Casing), (z1 - 0.86 * s, r * 0.3, Fittings), (z0 - 0.04 * D, r * 0.3, Fittings) }, 32);
            foreach (double turn in new[] { 40.0, 140, 220, 320 }) b.Housing(turn, z0 - 0.3 * body, s * 0.7 + 0.3 * body, System.Math.Min(D * 0.42, r * 0.8), 0.12 * r, 0.16 * r, Fittings);
            return b.ToMesh("engine");
        }

        /// <summary>The part that turns with the engine: a jet's fan with its spinner, a propeller's blades. Null when nothing does.</summary>
        public static MeshData? Turning(EngineDef e)
        {
            if (e.Type == "rotor" || e.Type == "turboshaft" || (e.Type == Physics.EngineCurves.Ramjet || e.Type == Physics.EngineCurves.Rocket) && !IsProp(e)) return null;
            var b = new SolidMesh(Inside);
            if (IsProp(e)) { for (int i = 0, n = BladeCount(e); i < n; i++) Prop(b, 2 * System.Math.PI * i / n, PropDiameter(e)); return b.ToMesh("propeller"); }
            double D = Diameter(e), R = D / 2, fan = System.Math.Max(1.2, D * 3) / 2 - 0.5 * D;
            bool big = e.Type == "turbofan"; int count = big ? 20 : 28; double hub = big ? 0.30 : 0.42;
            for (int i = 0; i < count; i++) Blade(b, 2 * System.Math.PI * i / count, hub * R * 0.95, 0.845 * R, fan, (big ? 0.17 : 0.10) * D, 38, 0.007 * D, Blades);
            var nose = new List<(double z, double r, int mat)>();
            for (int i = 1; i <= 8; i++) { double t = i / 8.0; nose.Add((fan + 0.05 * D + (big ? 0.24 : 0.20) * D * (1 - t), hub * R * System.Math.Sqrt(1 - (1 - t) * (1 - t)), i == 3 ? Lip : Fittings)); }
            nose.Add((fan - 0.03 * D, hub * R, Fittings));
            b.Lathe(nose, 28);
            return b.ToMesh("fan");
        }

        /// <summary>A propeller's spinner, from its back plate to its point; null for a jet.</summary>
        public static MeshData? Spinner(EngineDef e)
        {
            if (!IsProp(e)) return null;
            double d = PropDiameter(e), r = 0.085 * d;
            var b = new SolidMesh(Fittings);
            var rings = new List<(double z, double r, int mat)>();
            for (int i = 1; i <= 10; i++) { double t = i / 10.0; rings.Add((0.19 * d * (1 - t) + 0.02 * d, r * System.Math.Pow(1 - System.Math.Pow(1 - t, 1.8), 0.62), Lip)); }
            rings.Add((-0.018 * d, r, Fittings)); rings.Add((-0.022 * d, r * 1.02, Fittings)); rings.Add((-0.03 * d, r * 1.02, Fittings));
            b.Lathe(rings, 32);
            return b.ToMesh("spinner");
        }

        /// <summary>The design's own number; else more power needs more blades: two on a light engine, up to six on a big turboprop.</summary>
        public static int BladeCount(EngineDef e)
        {
            if (e.PropDesign != null) return System.Math.Max(2, System.Math.Min(8, e.PropDesign.Blades));
            double d = PropDiameter(e), load = (e.PowerKw ?? 0) / (d * d);   // kW per square metre of the disc's box
            return load < 40 ? 2 : load < 140 ? 3 : load < 290 ? 4 : load < 420 ? 5 : 6;
        }

        private static double Diameter(EngineDef e) => e.DiameterM > 0 ? System.Math.Min(4, System.Math.Max(0.2, e.DiameterM)) : 0.9;
        private static double PropDiameter(EngineDef e) => System.Math.Min(12, System.Math.Max(0.3, e.PropDiameterM > 0 ? e.PropDiameterM.Value : 2));

        /// <summary>A fan, turbine or strut blade: a thin plate standing out at an angle about z, set at an angle to the disc.</summary>
        private static void Blade(SolidMesh b, double at, double from, double to, double z, double chord, double pitchDeg, double thick, int mat)
        {
            Vec3[] Cut(double r, double c, double pitch)
            {
                double p = pitch * System.Math.PI / 180, cx = System.Math.Cos(p) * c / 2, cz = System.Math.Sin(p) * c / 2, nx = -System.Math.Sin(p) * thick / 2, nz = System.Math.Cos(p) * thick / 2;
                // Turning clockwise seen from behind: at the top the leading edge goes to the right.
                Vec3 P(double x, double zz) => new Vec3(r * System.Math.Cos(at) + x * System.Math.Sin(at), r * System.Math.Sin(at) - x * System.Math.Cos(at), z + zz);
                return new[] { P(cx, cz), P(nx, nz), P(-cx, -cz), P(-nx, -nz) };
            }
            bool still = pitchDeg > 80;
            b.Loft(new[] { Cut(from, chord * 0.8, still ? pitchDeg : pitchDeg + 22), Cut((from + to) / 2, chord, still ? pitchDeg : pitchDeg + 6), Cut(to, chord * 1.02, still ? pitchDeg : pitchDeg - 8) }, new[] { mat, mat });
        }

        private static readonly double[][] PropCuts =
        {   // place along the radius, chord (share of the widest), thickness (share of the chord)
            new[] { 0.13, 0.42, 0.90 }, new[] { 0.22, 0.52, 0.55 }, new[] { 0.34, 0.86, 0.24 }, new[] { 0.48, 1.00, 0.16 }, new[] { 0.62, 0.99, 0.12 },
            new[] { 0.76, 0.90, 0.10 }, new[] { 0.88, 0.74, 0.08 }, new[] { 0.93, 0.63, 0.08 }, new[] { 0.98, 0.42, 0.08 }, new[] { 1.00, 0.16, 0.08 },
        };

        /// <summary>One propeller blade: a cuffed root, twisted so that every part of it meets the air alike, its tip painted.</summary>
        private static void Prop(SolidMesh b, double at, double d)
        {
            var cuts = new List<Vec3[]>(); var mats = new List<int>();
            foreach (var c in PropCuts)
            {
                double r = c[0] * d / 2, chord = c[1] * 0.082 * d, t = c[2] * chord, pitch = System.Math.Min(1.15, System.Math.Atan(0.95 * d / (2 * System.Math.PI * r)));
                double sin = System.Math.Sin(pitch), cos = System.Math.Cos(pitch);
                Vec3 P(double along, double up)   // along the chord towards the leading edge, and out of its forward side
                {
                    double x = along * cos - up * sin, z = along * sin + up * cos;
                    return new Vec3(r * System.Math.Cos(at) + x * System.Math.Sin(at), r * System.Math.Sin(at) - x * System.Math.Cos(at), z);
                }
                cuts.Add(new[]
                {
                    P(0.40 * chord, 0), P(0.33 * chord, 0.40 * t), P(0.12 * chord, 0.62 * t), P(-0.18 * chord, 0.46 * t), P(-0.60 * chord, 0.02 * t),
                    P(-0.18 * chord, -0.26 * t), P(0.12 * chord, -0.36 * t), P(0.33 * chord, -0.26 * t),
                });
                mats.Add(c[0] >= 0.92 ? Tips : Fittings);
            }
            b.Loft(cuts, mats);
        }
    }
}
