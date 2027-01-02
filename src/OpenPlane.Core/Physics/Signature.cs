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
        /// <summary>What the weapons outside add (one on each outside station), from every side; and how far off the plane is seen with them.</summary>
        public double StoresM2 { get; set; }
        public double ArmedFrontRangeKm { get; set; }
        public double ArmedSideRangeKm { get; set; }
        public double ArmedRearRangeKm { get; set; }
        /// <summary>What open weapon bays and lowered (folding) gear add at most, in square metres.</summary>
        public double BaysOpenM2 { get; set; }
        public double GearDownM2 { get; set; }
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

        private struct Facet { public Vec3 C, N, A, B, D; public double Area, Skin; public string Part; }

        /// <summary>How far off a radar sees a plane this size: range x 2 x size^0.25, at most twice its range (the game's rule).</summary>
        public static double DetectionKm(double m2, double radarKm = 50) => System.Math.Min(2 * radarKm, 2 * radarKm * System.Math.Pow(System.Math.Max(0, m2), 0.25));

        public static SignatureEstimate Estimate(AircraftDesign d, IList<MeshData> meshes)
        {
            var stealth = d.Stealth ?? new StealthDef();
            bool coated = StealthDef.CoatingFactor(stealth.Coating) < 1;
            var set = Collect(d, meshes);
            var r = new SignatureEstimate();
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

            r.StoresM2 = StoresOf(d);
            r.ArmedFrontRangeKm = Round(DetectionKm(r.FrontM2 + r.StoresM2), 1); r.ArmedSideRangeKm = Round(DetectionKm(r.SideM2 + r.StoresM2), 1); r.ArmedRearRangeKm = Round(DetectionKm(r.RearM2 + r.StoresM2), 1);
            r.BaysOpenM2 = System.Math.Min(MostBayM2, WeaponBay.Plan(d, meshes).Sum(b => System.Math.Max(0, b.X1 - b.X0) * System.Math.Max(0, b.Z1 - b.Z0)) * BayM2);
            r.GearDownM2 = d.Gear.Count(g => g.Retractable) * LegM2;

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

        /// <summary>
        /// What the game's own weapons add outside: a missile 0.005 m², a bomb of 250 kg 0.05 m². The game
        /// adds each weapon that hangs there; the builder counts one a station, the smallest kind the station takes.
        /// </summary>
        private const double MissileM2 = 0.005, BombM2 = 0.05;
        /// <summary>OpenPlane's own: an open bay by its opening, and each folding leg while it is down.</summary>
        private const double BayM2 = 0.01, MostBayM2 = 0.1, LegM2 = 0.02;

        /// <summary>Square metres the weapons outside add with one on each station (0 when all are inside).</summary>
        public static double StoresOf(AircraftDesign d)
        {
            double sum = 0;
            foreach (var h in d.Hardpoints)
            {
                if (h.Internal) continue;
                var own = h.Carries == null ? null : d.Munitions.FirstOrDefault(m => m.Id == h.Carries);
                IEnumerable<string> kinds = own != null ? new[] { own.StationKind } : (IEnumerable<string>)h.Allows;
                if (!kinds.Any()) continue;
                sum += kinds.Any(k => k == WeaponKinds.IrMissile || k == WeaponKinds.RadarMissile || k == WeaponKinds.GroundMissile) ? MissileM2 : BombM2;
            }
            return sum;
        }

        /// <summary>
        /// What open bays (0 to 1) and lowered gear add, seen from a direction in the plane's own axes (towards the radar). Both hang
        /// under the belly: a radar below or beside sees them in full, one ahead sees less of a bay, one well above nothing.
        /// </summary>
        public static double OpenedM2(SignatureEstimate s, double x, double y, double z, double bays, bool gearDown)
        {
            double len = System.Math.Sqrt(x * x + y * y + z * z);
            if (s == null || !(len > 0)) return 0;
            double up = y / len, side = System.Math.Abs(x) / len;
            double under = System.Math.Max(0, System.Math.Min(1, (0.3 - up) / 0.5));
            double bay = under * System.Math.Max(0.25 + 0.75 * side, System.Math.Min(1, System.Math.Max(0, -up) * 2));
            return s.BaysOpenM2 * System.Math.Max(0, System.Math.Min(1, bays)) * bay + (gearDown ? s.GearDownM2 * under : 0);
        }

        /// <summary>Every outside facet of the plane, with its skin and the part it belongs to.</summary>
        private static Facet[] Collect(AircraftDesign d, IList<MeshData> meshes)
        {
            var stealth = d.Stealth ?? new StealthDef();
            double coat = StealthDef.CoatingFactor(stealth.Coating);
            bool coated = coat < 1;
            var facets = new List<Facet>();
            void Add(Vec3 a, Vec3 b, Vec3 c, double skin, string part)
            {
                var n = Vec3.Cross(b - a, c - a);
                double len = n.Length;
                if (len < 1e-9 || double.IsNaN(len) || double.IsInfinity(len)) return;
                facets.Add(new Facet { A = a, B = b, D = c, C = (a + b + c) / 3, N = n / len, Area = len / 2, Skin = skin, Part = part });
            }
            foreach (var m in meshes)
            {
                if (!m.IsBody()) continue;   // (a wing under a model counts as the wing)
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
                    Add(P(a), P(b), P(c), skin, m.Name);
                }
            }
            var shapes = WingShape.Of(d);
            for (int i = 0; i < d.Wings.Count; i++)
            {
                var pieces = new List<SkinMesh> { shapes[i].Panel() };
                pieces.AddRange(d.Wings[i].Surfaces.Select(s => shapes[i].Surface(s, true)));
                foreach (var m in pieces)
                    for (int t = 0; t + 2 < m.Triangles.Count; t += 3) Add(m.P(m.Triangles[t]), m.P(m.Triangles[t + 1]), m.P(m.Triangles[t + 2]), coat, string.IsNullOrEmpty(d.Wings[i].Name) ? "Wing" : d.Wings[i].Name);
            }
            return facets.ToArray();
        }

        private static (Vec3 min, Vec3 max) Box(Facet[] set)
        {
            var min = Vec3.Zero; var max = Vec3.Zero;
            if (set.Length > 0) { min = max = set[0].C; foreach (var f in set) { min = Vec3.Min(min, Vec3.Min(f.A, Vec3.Min(f.B, f.D))); max = Vec3.Max(max, Vec3.Max(f.A, Vec3.Max(f.B, f.D))); } }
            return (min, max);
        }

        /// <summary>Degrees between the directions of <see cref="Around"/>.</summary>
        public const double FineStep = 2.5;

        /// <summary>
        /// The square metres seen level all the way round, nose to tail, every <see cref="FineStep"/> degrees: the spikes as they are,
        /// for the builder's plot. The game goes by <see cref="Estimate"/>, which evens them out.
        /// </summary>
        public static double[] Around(AircraftDesign d, IList<MeshData> meshes)
        {
            var set = Collect(d, meshes); var (min, max) = Box(set); var stealth = d.Stealth ?? new StealthDef();
            var all = new double[(int)(180 / FineStep) + 1];
            Parallel.For(0, all.Length, i =>
            {
                var u = Direction(i * FineStep, 0);
                all[i] = Clamp((Facets(set, min, max, u) + Engines(d, stealth, u, out _)) * Scale);
            });
            return all;
        }

        /// <summary>The parts that send most back towards one direction (degrees from the nose, and up), biggest first, with their share of it all.</summary>
        public static List<(string part, double share)> Hot(AircraftDesign d, IList<MeshData> meshes, double azimuth, double elevation = 0)
        {
            var set = Collect(d, meshes); var (min, max) = Box(set);
            var each = new double[set.Length]; var u = Direction(System.Math.Max(0, System.Math.Min(180, azimuth)), System.Math.Max(-90, System.Math.Min(90, elevation)));
            Facets(set, min, max, u, each);
            Engines(d, d.Stealth ?? new StealthDef(), u, out var engines);
            double nozzles = Engines(d, d.Stealth ?? new StealthDef(), u, out _) - engines.Sum(e => e.Item2);
            var parts = set.Select((f, i) => (f.Part, each[i])).GroupBy(x => x.Part).Select(g => (g.Key, g.Sum(x => x.Item2))).Concat(engines).Append(("the engine nozzles", nozzles)).ToList();
            double total = parts.Sum(x => x.Item2);
            return total > 0 ? parts.Where(x => x.Item2 > 0.01 * total).OrderByDescending(x => x.Item2).ThenBy(x => x.Item1, System.StringComparer.Ordinal).Select(x => (x.Item1, x.Item2 / total)).ToList() : new List<(string, double)>();
        }

        /// <summary>The outside skin these sums go by: nine numbers a triangle, the part each belongs to, and the parts' names.</summary>
        public static (float[] corners, int[] part, List<string> parts) Skin(AircraftDesign d, IList<MeshData> meshes)
        {
            var set = Collect(d, meshes); var v = new float[set.Length * 9]; var part = new int[set.Length]; var names = new List<string>(); var at = new Dictionary<string, int>();
            for (int i = 0; i < set.Length; i++)
            {
                var f = set[i]; int k = i * 9;
                foreach (var p in new[] { f.A, f.B, f.D }) { v[k++] = (float)p.X; v[k++] = (float)p.Y; v[k++] = (float)p.Z; }
                if (!at.TryGetValue(f.Part ?? "", out int n)) { at[f.Part ?? ""] = n = names.Count; names.Add(f.Part ?? ""); }
                part[i] = n;
            }
            return (v, part, names);
        }

        /// <summary>What each triangle of <see cref="Skin"/> sends back towards a radar in this direction (m²), in the same order.</summary>
        public static float[] Flashes(AircraftDesign d, IList<MeshData> meshes, double azimuth, double elevation = 0)
        {
            var set = Collect(d, meshes); var (min, max) = Box(set); var each = new double[set.Length];
            Facets(set, min, max, Direction(System.Math.Max(0, System.Math.Min(180, azimuth)), System.Math.Max(-90, System.Math.Min(90, elevation))), each);
            return each.Select(x => (float)(x * Scale)).ToArray();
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

        /// <summary>How wide the plane is: its span, or its body's width without wings (a transport helicopter).</summary>
        public static double WidthM(DesignStatsResult? s)
        {
            if (s == null) return 0;
            return s.SpanM > 0 ? s.SpanM : s.BoundsMin?.Length == 3 && s.BoundsMax?.Length == 3 ? System.Math.Max(0, s.BoundsMax[0] - s.BoundsMin[0]) : 0;
        }

        /// <summary>How far off the plane is seen by eye, from its size and how its paint stands out against the sky (fitted to the stock planes).</summary>
        public static double VisibleRange(AircraftDesign d)
        {
            double span = WidthM(d.Stats), length = d.Stats?.LengthM ?? 0;
            if (!(span > 0) || !(length > 0)) return 0;
            var c = d.Paint?.BaseColor;
            double light = c != null && c.Length >= 3 ? 0.3 * c[0] + 0.59 * c[1] + 0.11 * c[2] : 0.55;
            // Mid greys melt into the sky; white, black and polished metal stand out.
            double contrast = 0.88 + 0.5 * System.Math.Min(0.5, System.Math.Abs(light - 0.55)) + 0.15 * System.Math.Max(0, System.Math.Min(1, d.Paint?.Metallic ?? 0));
            return Round(System.Math.Max(1200, System.Math.Min(12000, 560 * System.Math.Pow(span * length, 0.35) * contrast)), 0);
        }

        private static double Facets(Facet[] set, Vec3 min, Vec3 max, Vec3 u, double[]? each = null)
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
            for (int n = 0; n < set.Length; n++)
            {
                var f = set[n];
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
                double back = f.Area * f.Skin * seen * (Flash * System.Math.Exp(-off * off) + Floor * cos * cos);
                sum += back;
                if (each != null) each[n] = back;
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
