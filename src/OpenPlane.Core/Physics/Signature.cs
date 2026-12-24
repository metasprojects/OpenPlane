using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;
using OpenPlane.Core.Skin;

namespace OpenPlane.Core.Physics
{
    /// <summary>How well a plane is seen: by radar from each side, by heat seekers and by eye.</summary>
    public sealed class SignatureEstimate
    {
        /// <summary>Radar cross-section in the game's own square metres (its planes go from 0.001 to 20).</summary>
        public double FrontM2 { get; set; }
        public double SideM2 { get; set; }
        public double RearM2 { get; set; }
        /// <summary>All round, near the level: what the game shows as the plane's radar size.</summary>
        public double MeanM2 { get; set; }
        /// <summary>How far off a stock fighter's radar (50 km class) sees it, without ground clutter.</summary>
        public double FrontRangeKm { get; set; }
        public double SideRangeKm { get; set; }
        public double RearRangeKm { get; set; }
        /// <summary>Square metres by direction: [from below, level, from above][0 = nose, then every 15 degrees round to 12 = tail].</summary>
        public double[][] ByDirection { get; set; } = new double[0][];
        /// <summary>What adds most to the radar return from the front, in plain words, biggest first.</summary>
        public List<string> FrontCauses { get; set; } = new List<string>();
        /// <summary>Engine heat against the same engines with open nozzles (1 = open).</summary>
        public double HeatFactor { get; set; } = 1;
        /// <summary>How far off a pilot can see it (m), as the game counts it.</summary>
        public double VisibleRangeM { get; set; }
    }

    /// <summary>
    /// Radar cross-section from the plane's real shape. Every outside facet that a radar can see (hidden ones are left out)
    /// sends back a strong flash when it faces the radar and almost nothing when it's slanted away, so swept edges, canted fins
    /// and flat faceted bodies come out small and slab sides, round bodies, upright fins and open engine faces big. The size is
    /// set to the game's scale: an ordinary light plane is about 0.5 m², its stealth jets 0.001 to 0.01.
    /// Directions average by how far off the plane is seen (the fourth root), as the game's radars work.
    /// </summary>
    public static class Signature
    {
        public const int Azimuths = 13;
        public const double AzimuthStep = 15;
        public static readonly double[] Elevations = { -25, 0, 25 };
        /// <summary>The least and most a plane can have. The best stock stealth jets have 0.001.</summary>
        public const double MinM2 = 0.0006, MaxM2 = 40;
        /// <summary>From raw facet sums to the game's square metres (fitted with the starter planes and converted real ones).</summary>
        private const double Scale = 0.06;
        /// <summary>A facet's flash: how bright, and how many degrees wide.</summary>
        private const double Flash = 120, FlashWidth = 4.5, Floor = 0.006;
        private const int Looks = 4, LooksWhenBig = 2, BigFacets = 40000;
        private const int Grid = 72;

        private struct Facet { public Vec3 C, N, A, B, D; public double Area, Skin; }

        /// <summary>How far off a radar sees a plane this size: range x 2 x size^0.25, at most twice its range (the game's rule).</summary>
        public static double DetectionKm(double m2, double radarKm = 50) => System.Math.Min(2 * radarKm, 2 * radarKm * System.Math.Pow(System.Math.Max(0, m2), 0.25));

        public static SignatureEstimate Estimate(AircraftDesign d, IList<MeshData> meshes)
        {
            var stealth = d.Stealth ?? new StealthDef();
            double coat = StealthDef.CoatingFactor(stealth.Coating);
            bool coated = coat < 1;
            var facets = new List<Facet>();
            void Add(Vec3 a, Vec3 b, Vec3 c, double skin)
            {
                var n = Vec3.Cross(b - a, c - a);
                double len = n.Length;
                if (len < 1e-9 || double.IsNaN(len) || double.IsInfinity(len)) return;
                facets.Add(new Facet { A = a, B = b, D = c, C = (a + b + c) / 3, N = n / len, Area = len / 2, Skin = skin });
            }
            foreach (var m in meshes)
            {
                if (m.Role == MeshData.Interior) continue;
                Vec3 P(int i) => new Vec3(m.Vertices[i * 3], m.Vertices[i * 3 + 1], m.Vertices[i * 3 + 2]);
                int tris = m.Triangles.Length / 3;
                for (int t = 0; t < tris; t++)
                {
                    int slot = t < m.TriangleMaterials.Length ? m.TriangleMaterials[t] : 0;
                    // Clear glass lets the radar in: seat, pilot and panel corners send it straight back. A coated plane's canopy has a metal film.
                    double skin = DesignMaterials.ForSlot(d, m, slot).Kind == MaterialDef.Glass ? (coated ? coat : 1.6) : coat;
                    int a = m.Triangles[t * 3], b = m.Triangles[t * 3 + 1], c = m.Triangles[t * 3 + 2];
                    int most = m.Vertices.Length / 3;
                    if (a < 0 || b < 0 || c < 0 || a >= most || b >= most || c >= most) continue;
                    Add(P(a), P(b), P(c), skin);
                }
            }
            var shapes = WingShape.Of(d);
            for (int i = 0; i < d.Wings.Count; i++)
            {
                var pieces = new List<SkinMesh> { shapes[i].Panel() };
                pieces.AddRange(d.Wings[i].Surfaces.Select(s => shapes[i].Surface(s, true)));
                foreach (var m in pieces)
                    for (int t = 0; t + 2 < m.Triangles.Count; t += 3) Add(m.P(m.Triangles[t]), m.P(m.Triangles[t + 1]), m.P(m.Triangles[t + 2]), coat);
            }

            var r = new SignatureEstimate();
            var set = facets.ToArray();
            var body = new double[Elevations.Length][];
            var other = new double[Elevations.Length][];
            for (int e = 0; e < Elevations.Length; e++) { body[e] = new double[Azimuths]; other[e] = new double[Azimuths]; }
            var min = Vec3.Zero; var max = Vec3.Zero;
            if (set.Length > 0) { min = max = set[0].C; foreach (var f in set) { min = Vec3.Min(min, Vec3.Min(f.A, Vec3.Min(f.B, f.D))); max = Vec3.Max(max, Vec3.Max(f.A, Vec3.Max(f.B, f.D))); } }
            int looks = set.Length > BigFacets ? LooksWhenBig : Looks;
            // Four directions per step, a few degrees apart both ways, so one lucky (or unlucky) angle doesn't decide it.
            Parallel.For(0, Elevations.Length * Azimuths * looks, job =>
            {
                int e = job / (Azimuths * looks), az = job / looks % Azimuths, look = job % looks;
                double angle = System.Math.Max(0, System.Math.Min(180, az * AzimuthStep + (look - (looks - 1) / 2.0) * AzimuthStep / looks));
                double sigma = Facets(set, min, max, Direction(angle, Elevations[e] + (look % 2 == 0 ? -1 : 1) * (look < 2 ? 3 : 7)));
                lock (body[e]) body[e][az] += Root(sigma) / looks;
            });
            for (int e = 0; e < Elevations.Length; e++)
                for (int a = 0; a < Azimuths; a++)
                {
                    body[e][a] = Fourth(body[e][a]);
                    other[e][a] = Engines(d, stealth, Direction(a * AzimuthStep, Elevations[e]), out _);
                }

            r.ByDirection = Elevations.Select((_, e) => Enumerable.Range(0, Azimuths).Select(a => Clamp((body[e][a] + other[e][a]) * Scale)).ToArray()).ToArray();
            r.FrontM2 = Mean(r.ByDirection, 0, 3); r.SideM2 = Mean(r.ByDirection, 4, 8); r.RearM2 = Mean(r.ByDirection, 9, 12);
            r.MeanM2 = Mean(r.ByDirection, 0, Azimuths - 1);
            r.FrontRangeKm = Round(DetectionKm(r.FrontM2), 1); r.SideRangeKm = Round(DetectionKm(r.SideM2), 1); r.RearRangeKm = Round(DetectionKm(r.RearM2), 1);

            // Why the front is as big as it is.
            double Front(double[][] t) => Mean(t, 0, 3);
            Engines(d, stealth, Direction(10, 0), out var parts);
            var causes = new List<(string, double)> { (coated ? "the shape of the body and wings" : "bare skin: the shape of the body and wings with no coating", Front(body)) };
            causes.AddRange(parts);
            r.FrontCauses = causes.Where(c => c.Item2 > 0.08 * causes.Sum(x => x.Item2)).OrderByDescending(c => c.Item2).Select(c => c.Item1).ToList();

            r.HeatFactor = stealth.ShieldedExhaust ? 0.45 : 1;
            r.VisibleRangeM = VisibleRange(d);
            return r;
        }

        /// <summary>The square metres seen from a direction given in the plane's own axes (x right, y up, z ahead; towards the radar).</summary>
        public static double At(double[][] byDirection, double x, double y, double z)
        {
            double len = System.Math.Sqrt(x * x + y * y + z * z);
            if (byDirection == null || byDirection.Length != Elevations.Length || !(len > 0)) return 0;
            double el = System.Math.Asin(System.Math.Max(-1, System.Math.Min(1, y / len))) * 180 / System.Math.PI;
            double az = System.Math.Atan2(System.Math.Abs(x), z) * 180 / System.Math.PI / AzimuthStep;
            int a0 = System.Math.Max(0, System.Math.Min(Azimuths - 2, (int)az)); double fa = System.Math.Max(0, System.Math.Min(1, az - a0));
            double level = System.Math.Max(0, System.Math.Min(Elevations.Length - 1.0001, (el - Elevations[0]) / (Elevations[1] - Elevations[0])));
            int e0 = (int)level; double fe = level - e0;
            double V(int e, int a) => Root(byDirection[e][a]);
            return Fourth((V(e0, a0) * (1 - fa) + V(e0, a0 + 1) * fa) * (1 - fe) + (V(e0 + 1, a0) * (1 - fa) + V(e0 + 1, a0 + 1) * fa) * fe);
        }

        /// <summary>How far off the plane is seen by eye, from its size and how its paint stands out against the sky (fitted to the stock planes).</summary>
        public static double VisibleRange(AircraftDesign d)
        {
            double span = d.Stats?.SpanM ?? 0, length = d.Stats?.LengthM ?? 0;
            if (!(span > 0) || !(length > 0)) return 0;
            var c = d.Paint?.BaseColor;
            double light = c != null && c.Length >= 3 ? 0.3 * c[0] + 0.59 * c[1] + 0.11 * c[2] : 0.55;
            // Mid greys melt into the sky; white, black and polished metal stand out.
            double contrast = 0.88 + 0.5 * System.Math.Min(0.5, System.Math.Abs(light - 0.55)) + 0.15 * System.Math.Max(0, System.Math.Min(1, d.Paint?.Metallic ?? 0));
            return Round(System.Math.Max(1200, System.Math.Min(12000, 560 * System.Math.Pow(span * length, 0.35) * contrast)), 0);
        }

        private static double Facets(Facet[] set, Vec3 min, Vec3 max, Vec3 u)
        {
            // A small depth picture from the radar's side, so what lies behind other skin doesn't count.
            var right = System.Math.Abs(u.Y) > 0.95 ? Vec3.Right : Vec3.Cross(Vec3.Up, u).Normalized;
            var up = Vec3.Cross(u, right);
            var centre = (min + max) / 2;
            double size = System.Math.Max(0.5, (max - min).Length), cell = size / Grid;
            var depth = new double[Grid * Grid];
            for (int i = 0; i < depth.Length; i++) depth[i] = double.NegativeInfinity;
            (double x, double y, double z) On(Vec3 p) { var q = p - centre; return (Vec3.Dot(q, right) / cell + Grid / 2.0, Vec3.Dot(q, up) / cell + Grid / 2.0, Vec3.Dot(q, u)); }
            foreach (var f in set)
            {
                if (Vec3.Dot(f.N, u) <= 0.02) continue;
                var a = On(f.A); var b = On(f.B); var c = On(f.D);
                double den = (b.y - c.y) * (a.x - c.x) + (c.x - b.x) * (a.y - c.y);
                int x0 = (int)System.Math.Max(0, System.Math.Min(a.x, System.Math.Min(b.x, c.x))), x1 = (int)System.Math.Min(Grid - 1, System.Math.Max(a.x, System.Math.Max(b.x, c.x)));
                int y0 = (int)System.Math.Max(0, System.Math.Min(a.y, System.Math.Min(b.y, c.y))), y1 = (int)System.Math.Min(Grid - 1, System.Math.Max(a.y, System.Math.Max(b.y, c.y)));
                if (System.Math.Abs(den) < 1e-9 || (x1 - x0 <= 1 && y1 - y0 <= 1))
                {
                    var m = On(f.C); int k = Cell(m.y) * Grid + Cell(m.x);
                    if (m.z > depth[k]) depth[k] = m.z;
                    continue;
                }
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        double px = x + 0.5, py = y + 0.5;
                        double wa = ((b.y - c.y) * (px - c.x) + (c.x - b.x) * (py - c.y)) / den, wb = ((c.y - a.y) * (px - c.x) + (a.x - c.x) * (py - c.y)) / den, wc = 1 - wa - wb;
                        if (wa < -0.001 || wb < -0.001 || wc < -0.001) continue;
                        double z = wa * a.z + wb * b.z + wc * c.z;
                        if (z > depth[y * Grid + x]) depth[y * Grid + x] = z;
                    }
            }
            double sum = 0, slack = 2.2 * cell;
            foreach (var f in set)
            {
                double cos = Vec3.Dot(f.N, u);
                if (cos <= 0.02) continue;
                double seen = 0;
                for (int s = 0; s < 4; s++)
                {
                    var p = On(s == 0 ? f.C : Vec3.Lerp(f.C, s == 1 ? f.A : s == 2 ? f.B : f.D, 0.6));
                    if (p.z >= depth[Cell(p.y) * Grid + Cell(p.x)] - slack - cell * System.Math.Sqrt(1 - cos * cos) / cos * 0.7) seen += 0.25;
                }
                if (seen <= 0) continue;
                double off = System.Math.Acos(System.Math.Min(1, cos)) * 180 / System.Math.PI / FlashWidth;
                sum += f.Area * f.Skin * seen * (Flash * System.Math.Exp(-off * off) + Floor * cos * cos);
            }
            return sum;
        }

        private static int Cell(double v) => v < 0 ? 0 : v >= Grid ? Grid - 1 : (int)v;

        /// <summary>Engine faces seen up the intakes or nozzles, and propellers.</summary>
        private static double Engines(AircraftDesign d, StealthDef stealth, Vec3 u, out List<(string, double)> parts)
        {
            double fans = 0, nozzles = 0, props = 0;
            foreach (var e in d.Engines)
            {
                var along = Vec3.FromArray(e.ThrustDirection).Normalized;
                double cos = Vec3.Dot(along, u);
                if (e.PropDiameterM > 0) props += 0.55 * e.PropDiameterM.Value * cos * cos;
                if (!(e.DiameterM > 0) || e.PowerKw > 0) continue;
                double face = System.Math.PI / 4 * e.DiameterM * e.DiameterM;
                // Radar waves run up the duct and come back within about 50 degrees of straight on.
                double into = System.Math.Pow(System.Math.Max(0, System.Math.Abs(cos)), 3);
                if (cos > 0) fans += 2.6 * face * into * (stealth.HiddenIntakes ? 0.004 : 1);
                else nozzles += 2.6 * face * into * (stealth.ShieldedExhaust ? 0.01 : 1);
            }
            foreach (var rotor in d.Rotors) props += 0.12 * System.Math.Max(0, rotor.RadiusM);
            parts = new List<(string, double)> { ("the engine faces, seen up the intakes", fans), ("the propeller", props) };
            return fans + nozzles + props;
        }

        private static Vec3 Direction(double azDeg, double elDeg)
        {
            double a = azDeg * System.Math.PI / 180, e = elDeg * System.Math.PI / 180;
            return new Vec3(System.Math.Sin(a) * System.Math.Cos(e), System.Math.Sin(e), System.Math.Cos(a) * System.Math.Cos(e));
        }

        private static double Root(double v) => System.Math.Sqrt(System.Math.Sqrt(System.Math.Max(0, v)));
        private static double Fourth(double v) => v * v * v * v;
        private static double Clamp(double v) => double.IsNaN(v) ? MinM2 : System.Math.Max(MinM2, System.Math.Min(MaxM2, v));
        private static double Round(double v, int digits) => System.Math.Round(v, digits);
        /// <summary>The mean over directions first..last; level flight counts twice as much as from above or below.</summary>
        private static double Mean(double[][] t, int first, int last)
        {
            double sum = 0, weight = 0;
            for (int e = 0; e < t.Length; e++)
                for (int a = first; a <= last; a++) { double w = Elevations[e] == 0 ? 2 : 1; sum += w * Root(t[e][a]); weight += w; }
            return weight > 0 ? Fourth(sum / weight) : 0;
        }
    }
}
