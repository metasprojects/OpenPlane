using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;
using OpenPlane.Core.Physics;

namespace OpenPlane.Core.Builder
{
    /// <summary>
    /// Puts tricycle landing gear under a plane: main wheels just behind the centre of gravity (15 degree tip-back
    /// angle), a steerable nose wheel near the nose carrying roughly a tenth of the weight, struts long enough to keep
    /// the body, wings and propeller clear of the ground, and a track wide enough not to tip over.
    /// </summary>
    public static class GearPlacer
    {
        private const double TipBackDeg = 15;
        /// <summary>How far the plane must be able to pitch up about its main wheels before its tail touches (takeoff and landing).</summary>
        public const double RotationDeg = 10;
        /// <summary>The steepest line from the ground beside the wheels up to the centre of gravity that still stands safely in a turn on the ground:
        /// 63 degrees is the usual limit, 54 the one for carrier planes. (At 65 the light fighter fell over turning off the runway at 45 km/h.)</summary>
        public const double TipOverDeg = 54;

        /// <summary>That angle for a nose wheel in the middle and a pair of main wheels: 90 and more tips over standing still.</summary>
        public static double TipOver(double noseZ, double mainZ, double halfTrack, double cgZ, double cgHeight)
        {
            double wheelbase = System.Math.Abs(noseZ - mainZ), diagonal = System.Math.Sqrt(wheelbase * wheelbase + halfTrack * halfTrack);
            if (diagonal < 1e-6) return 90;
            double beside = halfTrack * System.Math.Abs(noseZ - cgZ) / diagonal;
            return System.Math.Atan2(cgHeight, beside) * 180 / System.Math.PI;
        }

        /// <summary>Steeper than this a plane falls over on the ground (the usual limit); <see cref="TipOverDeg"/> is what the placer itself keeps to.</summary>
        public const double MostTipOverDeg = 63;

        /// <summary>
        /// The same angle for a finished design with one wheel in the middle and a pair beside it, at either end. Null where that doesn't describe it: a helicopter,
        /// wheels beside the middle at both ends, or a balance point that doesn't lie between them.
        /// </summary>
        public static double? TipOver(AircraftDesign d, double[] balance)
        {
            if (d.IsHelicopter()) return null;
            var feet = d.Gear.Where(g => g?.Position != null && g.Position.Length == 3 && !g.Skid).ToList();
            var middle = feet.Where(g => System.Math.Abs(g.Position[0]) < 0.15).ToList(); var beside = feet.Where(g => System.Math.Abs(g.Position[0]) >= 0.15).ToList();
            if (middle.Count == 0 || beside.Count < 2) return null;
            double cg = balance[2], half = beside.Max(g => System.Math.Abs(g.Position[0]));
            if (beside.Any(g => g.Position[2] >= cg) && beside.Any(g => g.Position[2] < cg)) return null;
            bool behind = beside[0].Position[2] < cg;
            var ends = middle.Where(g => g.Position[2] >= cg == behind).ToList(); if (ends.Count == 0) return null;
            double one = behind ? ends.Max(g => g.Position[2]) : ends.Min(g => g.Position[2]), pair = behind ? beside.Min(g => g.Position[2]) : beside.Max(g => g.Position[2]);
            double ground = beside.Min(g => g.Position[1] - g.StrutLength - g.WheelRadius);
            return TipOver(one, pair, half, cg, balance[1] - ground);
        }

        public static List<GearSpec> AutoPlace(PlaneSpec spec, IList<MeshData>? sourceMeshes = null)
        {
            var bare = BuilderJson.Clone(spec);
            bare.Gear.Clear();
            var gen = DesignGenerator.Generate(bare, sourceMeshes);
            var d = gen.Design;
            var flight = FlightModel.Analyze(d, gen.Meshes);
            var stats = DesignStats.Compute(d, gen.Meshes);

            var bodyTris = Triangles(gen.Meshes);
            // The bodies alone, without details such as wingtip rails: they say how wide the plane's middle is, and hold the legs.
            var hullTris = bodyTris;
            if (bare.Fuselages.Count > 0 && bare.Shapes.Count > 0)
            {
                bare.Shapes.Clear();
                hullTris = Triangles(DesignGenerator.Generate(bare, sourceMeshes).Meshes);
            }
            var wingTris = new List<(Vec3 a, Vec3 b, Vec3 c)>();
            foreach (var w in d.Wings)
            {
                AddQuad(wingTris, w.RootLeading, w.RootTrailing, w.TipTrailing, w.TipLeading);
                foreach (var s in w.Surfaces) AddQuad(wingTris, s.RootLeading, s.RootTrailing, s.TipTrailing, s.TipLeading);
            }

            var pts = bodyTris.SelectMany(t => new[] { t.a, t.b, t.c }).Concat(wingTris.SelectMany(t => new[] { t.a, t.b, t.c })).ToList();
            if (pts.Count == 0) pts.Add(Vec3.Zero);
            double bottom = pts.Min(p => p.Y);
            foreach (var e in d.Engines)
            {
                double r = (e.PropDiameterM ?? 0) > 0 ? e.PropDiameterM!.Value / 2 : e.DiameterM / 2;
                bottom = System.Math.Min(bottom, e.Position[1] - r);
            }
            double noseZ = pts.Max(p => p.Z), tailZ = pts.Min(p => p.Z);
            double length = System.Math.Max(1, noseZ - tailZ);
            var cg = Vec3.FromArray(flight.CenterOfMass);
            double mac = flight.MeanChordM > 0.1 ? flight.MeanChordM : length * 0.15;

            double clearance = Clamp(0.035 * length, 0.25, 0.6);
            double ground = bottom - clearance;
            double gross = System.Math.Max(500, flight.GrossMassKg);
            double wheel = System.Math.Round(Clamp(0.17 + 0.000012 * gross, 0.2, 0.6), 2);
            double noseWheel = System.Math.Round(System.Math.Max(0.15, wheel * 0.75), 2);

            double hCg = System.Math.Max(0.3, cg.Y - ground);
            double mainZ = cg.Z - System.Math.Max(System.Math.Max(hCg * System.Math.Tan(TipBackDeg * System.Math.PI / 180), 0.12 * mac), 0.2);
            // Long enough legs to rotate: pitched up 10 degrees about the main wheels, nothing behind them may touch the ground
            // (the OP-4 Lanner's tail touched at 5 degrees, short of the 7 or 8 its wing needs to lift off). Then the main wheels
            // move back to keep the tip-back angle with the taller legs.
            double tanRot = System.Math.Tan(RotationDeg * System.Math.PI / 180);
            for (int pass = 0; pass < 2; pass++)
            {
                foreach (var p in pts)
                    if (p.Z < mainZ) ground = System.Math.Min(ground, p.Y - (mainZ - p.Z) * tanRot - 0.1);
                hCg = System.Math.Max(0.3, cg.Y - ground);
                mainZ = cg.Z - System.Math.Max(System.Math.Max(hCg * System.Math.Tan(TipBackDeg * System.Math.PI / 180), 0.12 * mac), 0.2);
            }
            double noseGearZ = System.Math.Min(noseZ - 0.12 * length, mainZ + 11 * (cg.Z - mainZ));
            noseGearZ = System.Math.Max(noseGearZ, cg.Z + 0.12 * length);
            noseGearZ = System.Math.Min(noseGearZ, noseZ - 0.05 * length);

            double halfWidth = SectionHalfWidth(hullTris, mainZ);
            double Stand(double degrees)
            {
                double x = 0.6;
                while (x < 5 && TipOver(noseGearZ, mainZ, x, cg.Z, hCg) > degrees) x += 0.01;
                return x;
            }
            // With the nose wheel close by, more width hardly helps: then no wider than the usual limit asks for.
            double stand = Stand(TipOverDeg);
            if (stand > 0.8 * (noseGearZ - mainZ)) stand = System.Math.Min(stand, System.Math.Max(Stand(TipOverDeg + 6), 0.8 * (noseGearZ - mainZ)));
            double halfTrack = System.Math.Max(stand, 0.85 * halfWidth);
            if (stats.SpanM > 0) halfTrack = System.Math.Min(halfTrack, 0.3 * stats.SpanM);
            halfTrack = System.Math.Round(halfTrack, 2);
            // Out on the wing with a body further in: under that body instead, as long as the plane still stands wide enough.
            double least = System.Math.Min(stand, halfTrack);
            if (LowestHit(hullTris, halfTrack, mainZ) == null)
                for (double x = halfTrack - 0.05; x >= least; x -= 0.05)
                    if (LowestHit(hullTris, x, mainZ) != null) { halfTrack = System.Math.Round(LowestHit(hullTris, x - 0.1, mainZ) != null ? System.Math.Max(least, x - 0.1) : x, 2); break; }

            // Nothing above the wheels out there, neither body nor wing: the widest place that has something to hold the leg.
            bool Held(double x) => LowestHit(hullTris, x, mainZ) != null || LowestHit(wingTris, x, mainZ) != null;
            if (!Held(halfTrack))
                for (double x = halfTrack - 0.05; x >= 0.3; x -= 0.05)
                    if (Held(x)) { halfTrack = System.Math.Round(Held(x - 0.1) ? x - 0.1 : x, 2); break; }

            // Mount each strut a little inside the lowest skin above it (fuselage first, then wing).
            double Mount(double x, double z)
            {
                double? y = LowestHit(hullTris, x, z) ?? LowestHit(bodyTris, x, z) ?? LowestHit(wingTris, x, z);
                return (y ?? cg.Y - 0.3) + 0.05;
            }
            double mainMount = Mount(halfTrack, mainZ), noseMount = Mount(0, noseGearZ);
            double R(double v) => System.Math.Round(v, 2);
            double mainStrut = System.Math.Max(0.2, mainMount - ground - wheel), noseStrut = System.Math.Max(0.2, noseMount - ground - noseWheel);

            return new List<GearSpec>
            {
                new GearSpec
                {
                    Id = "gear-nose", Name = "Nose gear", Kind = "nose", Mirror = false,
                    Position = new[] { 0, R(noseMount), R(noseGearZ) }, StrutLength = R(noseStrut),
                    WheelRadius = noseWheel, Travel = R(0.2 * noseStrut), Steerable = true, Brakes = false, Retractable = true,
                },
                new GearSpec
                {
                    Id = "gear-main", Name = "Main gear", Kind = "main", Mirror = true,
                    Position = new[] { halfTrack, R(mainMount), R(mainZ) }, StrutLength = R(mainStrut),
                    WheelRadius = wheel, Travel = R(0.2 * mainStrut), Steerable = false, Brakes = true, Retractable = true,
                },
            };
        }

        private static List<(Vec3 a, Vec3 b, Vec3 c)> Triangles(IEnumerable<MeshData> meshes)
        {
            var list = new List<(Vec3 a, Vec3 b, Vec3 c)>();
            foreach (var m in meshes)
                for (int i = 0; i + 2 < m.Triangles.Length; i += 3)
                    list.Add((FuselageLoft.Vertex(m.Vertices, m.Triangles[i]), FuselageLoft.Vertex(m.Vertices, m.Triangles[i + 1]), FuselageLoft.Vertex(m.Vertices, m.Triangles[i + 2])));
            return list;
        }

        private static void AddQuad(List<(Vec3, Vec3, Vec3)> list, double[] a, double[] b, double[] c, double[] d)
        {
            Vec3 pa = Vec3.FromArray(a), pb = Vec3.FromArray(b), pc = Vec3.FromArray(c), pd = Vec3.FromArray(d);
            list.Add((pa, pb, pc));
            list.Add((pa, pc, pd));
        }

        /// <summary>The lowest point where a vertical line at (x, z) crosses the triangles, or null.</summary>
        public static double? LowestHit(IEnumerable<(Vec3 a, Vec3 b, Vec3 c)> tris, double x, double z)
        {
            double? best = null;
            foreach (var (a, b, c) in tris)
            {
                double det = (b.X - a.X) * (c.Z - a.Z) - (c.X - a.X) * (b.Z - a.Z);
                if (System.Math.Abs(det) < 1e-12) continue;
                double u = ((x - a.X) * (c.Z - a.Z) - (c.X - a.X) * (z - a.Z)) / det;
                double v = ((b.X - a.X) * (z - a.Z) - (x - a.X) * (b.Z - a.Z)) / det;
                if (u < -1e-9 || v < -1e-9 || u + v > 1 + 1e-9) continue;
                double y = a.Y + u * (b.Y - a.Y) + v * (c.Y - a.Y);
                if (best == null || y < best) best = y;
            }
            return best;
        }

        /// <summary>Half the width of the body where it crosses the plane at station z (0 when nothing crosses).</summary>
        public static double SectionHalfWidth(IEnumerable<(Vec3 a, Vec3 b, Vec3 c)> tris, double z)
        {
            double best = 0;
            foreach (var (a, b, c) in tris)
                foreach (var (p, q) in new[] { (a, b), (b, c), (c, a) })
                {
                    if ((p.Z - z) * (q.Z - z) > 0 || System.Math.Abs(p.Z - q.Z) < 1e-12) continue;
                    double t = (z - p.Z) / (q.Z - p.Z);
                    best = System.Math.Max(best, System.Math.Abs(p.X + t * (q.X - p.X)));
                }
            return best;
        }

        /// <summary>The lowest wheel contact point (y), or null without gear.</summary>
        public static double? GroundLevel(AircraftDesign d)
            => d.Gear.Count == 0 ? (double?)null : d.Gear.Min(g => g.Position[1] - g.StrutLength - g.WheelRadius);

        private static double Clamp(double v, double lo, double hi) => System.Math.Max(lo, System.Math.Min(hi, v));
    }
}
