using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;

namespace OpenPlane.Core.Physics
{
    public enum CheckLevel { Good, Note, Warning, Problem }

    public sealed class FlightCheck
    {
        public CheckLevel Level { get; set; }
        public string Message { get; set; } = "";
        public override string ToString() => $"[{Level}] {Message}";
    }

    public sealed class MassItem
    {
        public string Name { get; set; } = "";
        public double Kg { get; set; }
        public double[] Position { get; set; } = new double[3];
    }

    /// <summary>The engines' push at full power as one: where it acts, which way, how hard, and how far above the balance point it passes.</summary>
    public sealed class EnginePush
    {
        public double[] At { get; set; } = new double[3];
        public double[] Way { get; set; } = new double[] { 0, 0, 1 };
        public double Newtons { get; set; }
        public double AboveM { get; set; }

        /// <summary>Null when nothing pushes it forward (a helicopter's engines turn its rotor, lift jets hold it up).</summary>
        public static EnginePush? Of(AircraftDesign d, Vec3 balance)
        {
            var all = d.Engines.Where(e => !Helicopter.IsShaft(e)).Select(e => (at: Vec3.FromArray(e.Position), way: Vec3.FromArray(e.ThrustDirection).Normalized, n: System.Math.Max(e.MaxThrustN, e.AfterburnerThrustN)))
                .Where(e => e.n > 0 && e.way.Z > 0.7).ToList();
            double sum = all.Sum(e => e.n); if (!(sum > 0)) return null;
            var at = all.Aggregate(Vec3.Zero, (a, e) => a + e.at * e.n) / sum; var way = all.Aggregate(Vec3.Zero, (a, e) => a + e.way * e.n).Normalized;
            double above = all.Sum(e => ((e.at.Y - balance.Y) * e.way.Z - (e.at.Z - balance.Z) * e.way.Y) * e.n) / sum;
            return new EnginePush { At = at.ToArray(), Way = way.ToArray(), Newtons = System.Math.Round(sum), AboveM = System.Math.Round(above, 3) };
        }
    }

    /// <summary>Everything the builder shows about how a design will fly. Estimates, not a simulation.</summary>
    public sealed class FlightReport
    {
        public double EmptyMassKg { get; set; }
        public double FuelMassKg { get; set; }
        public double GrossMassKg { get; set; }
        public double[] CenterOfMass { get; set; } = new double[3];
        /// <summary>Neutral point (pitch stability) as a z position along the nose axis.</summary>
        public double NeutralPointZ { get; set; }
        public double MeanChordM { get; set; }
        /// <summary>(neutral point behind centre of mass) / mean chord, in percent. Positive is stable.</summary>
        public double StaticMarginPercent { get; set; }
        /// <summary>Where it balances along the body with empty tanks, and where the fuel sits.</summary>
        public double EmptyBalanceZ { get; set; }
        public double[] FuelAt { get; set; } = new double[3];
        /// <summary>
        /// The same margin as Nuclear Option's flight model sees it: every lifting part pulls in proportion to its area at its
        /// quarter chord, with no downwash, so tails count fully. This is what the plane does in the game before OpenPlane's
        /// automatic pitch balancing.
        /// </summary>
        public double GameMarginPercent { get; set; }
        /// <summary>
        /// How hard the pitch controls can turn the plane compared with how hard it resists, in the game's flight model (pitch
        /// control area times its arm, over the stability of all the lifting area). Infinity when the plane is neutral or unstable.
        /// See <see cref="GameEstimates.MinPitchReach"/>.
        /// </summary>
        public double PitchReach { get; set; } = double.PositiveInfinity;
        /// <summary>The same with a usual load of weapons on its stations, and how far that moves the balance point (m, forward positive).</summary>
        public double LoadedPitchReach { get; set; }
        public double WeaponsMoveBalanceM { get; set; }
        /// <summary>Runway needed to take off, in metres (<see cref="GameEstimates.RunwayNeededM"/>).</summary>
        public double RunwayNeededM { get; set; }
        public string Stability { get; set; } = "";
        public double WingAreaM2 { get; set; }
        public double SpanM { get; set; }
        public double AspectRatio { get; set; }
        public double WingLoadingKgM2 { get; set; }
        public double ThrustToWeight { get; set; }
        public double StallSpeedMs { get; set; }
        /// <summary>The most it lifts straight up on its swivelling nozzles or tilting propellers (kg, with some control left); 0 when it can't hover.</summary>
        public double HoverLiftKg { get; set; }
        /// <summary>Every engine turns a propeller, so its push fades as it gets faster.</summary>
        public bool OnPropellers { get; set; }
        /// <summary>Planes with nothing but ramjets: the booster that pushes them off the runway and up to speed (N).</summary>
        public double BoosterN { get; set; }
        /// <summary>The most lift its wings give, flaps up (a lift coefficient): 1.3 for plain sections, more with camber, less with sharp noses.</summary>
        public double MostLift { get; set; } = 1.3;
        /// <summary>The most lift the flight computer lets it reach: <see cref="MostLift"/>, less where an angle limit stops it earlier.</summary>
        public double ReachLift { get; set; } = 1.3;
        /// <summary>The slowest it flies level, fully fuelled, with what its flight computer allows.</summary>
        public double SlowestMs { get; set; }
        public double StallSpeedKnots => StallSpeedMs * 1.94384;
        /// <summary>Skin in the air (body plus both sides of every wing), the base of the drag estimate.</summary>
        public double WettedAreaM2 { get; set; }
        /// <summary>Top speed, climb, ceiling and turns (estimated by the Performance class).</summary>
        public PerformanceEstimate? Performance { get; set; }
        /// <summary>The area rule: the plane's area along its length and the shock drag that makes; null for helicopters and bodiless planes.</summary>
        public AreaRule? Area { get; set; }
        /// <summary>The plane's own missiles and bombs: weight, speed, reach and price; null when it has none.</summary>
        public List<MunitionReport>? Munitions { get; set; }
        /// <summary>For a helicopter: hover power, hover ceiling, top speed and its rotors' numbers (instead of Performance).</summary>
        public HoverEstimate? Hover { get; set; }
        /// <summary>A jump jet's nozzles, for the builder's picture.</summary>
        public List<HoverNozzleDef>? HoverNozzles { get; set; }
        /// <summary>Where its tilting propellers turn (<see cref="EngineDef.TiltPivot"/>); null when none do.</summary>
        public List<double[]>? TiltPivots { get; set; }
        /// <summary>The open cockpit cut into the body and its tub; null when the skin is whole.</summary>
        public OpenPlane.Core.Skin.CockpitOpening? CockpitOpening { get; set; }
        /// <summary>Where the stock plane's cockpit it brings over comes to be; null without one.</summary>
        public OpenPlane.Core.Skin.StockCockpitShape? StockCockpit { get; set; }
        /// <summary>What the pilot sees from the seat; null without a cockpit of its own.</summary>
        public CockpitSight? Sight { get; set; }
        public List<MassItem> MassBreakdown { get; set; } = new List<MassItem>();
        /// <summary>Null when no engine pushes it forward.</summary>
        public EnginePush? Push { get; set; }
        /// <summary>
        /// How each wing panel lifts in this model (by index into <see cref="AircraftDesign.Wings"/>): its whole wing's aspect
        /// ratio and lift slope, and the share of its lift left after the main wing's downwash. The game mod builds planes'
        /// own airframes from these, so the plane in the game lifts as this model says.
        /// </summary>
        public List<WingAero> WingAero { get; set; } = new List<WingAero>();
        /// <summary>The main wing's aspect ratio (span squared over area), for the downwash it makes.</summary>
        public double MainAspectRatio { get; set; }
        public List<FlightCheck> Checks { get; set; } = new List<FlightCheck>();
        public bool HasProblems => Checks.Any(c => c.Level == CheckLevel.Problem);
    }

    /// <summary>
    /// Quick estimates from the shape: weight, balance, pitch stability, stall speed and power, with plain warnings.
    /// Methods: panels joined into whole wings, lift slope per wing from its aspect ratio (Helmbold), tail downwash factor 0.6,
    /// area-based structure weights placed where each part is.
    /// Shared by the app (live readouts) and the mod (mass and balance in the game).
    /// </summary>
    /// <summary>How one wing panel lifts (see <see cref="FlightReport.WingAero"/>).</summary>
    public sealed class WingAero
    {
        public int Wing { get; set; }
        public int Group { get; set; }
        public bool Main { get; set; }
        public double AspectRatio { get; set; }
        /// <summary>Lift slope per radian (Helmbold, from the whole wing's aspect ratio).</summary>
        public double LiftSlope { get; set; }
        /// <summary>Its area with its flaps, ailerons and slats, which a wing panel's own four corners leave out.</summary>
        public double Area { get; set; }
        /// <summary>Where its lift acts, a quarter of the chord behind the front edge (x, y, z).</summary>
        public double[] LiftAt { get; set; } = new double[3];
        /// <summary>1, or 0.6 for a horizontal panel in the main wing's downwash (a tail).</summary>
        public double Efficiency { get; set; } = 1;
    }

    public static class FlightModel
    {
        public const double SeaLevelDensity = 1.225;
        public const double Gravity = 9.81;

        private sealed class Lifter
        {
            public WingPanel Panel = null!;
            public double Area, LiftSlope, Efficiency = 1, AspectRatio;
            public Vec3 Centroid, AeroCenter;
            public double SpanX, MeanChord;
            public bool Horizontal;
            /// <summary>Share of the panel's lift that acts in pitch (up.y squared: 1 for a flat wing, 0 for a fin, 0.5 for a 45° V-tail).</summary>
            public double PitchShare = 1;
            public int Group;
        }

        /// <summary>Joins panels into whole wings: a panel whose tip edge meets another's root edge, and mirror twins.</summary>
        private static int[] GroupPanels(List<Lifter> list)
        {
            var parent = Enumerable.Range(0, list.Count).ToArray();
            int Find(int i) { while (parent[i] != i) i = parent[i] = parent[parent[i]]; return i; }
            void Union(int a, int b) { a = Find(a); b = Find(b); if (a != b) parent[b] = a; }
            const double tol = 0.03;
            bool Near(double[] a, double[] b) => Vec3.Distance(Vec3.FromArray(a), Vec3.FromArray(b)) < tol;
            bool Mirror(double[] a, double[] b) => System.Math.Abs(a[0] + b[0]) < tol && System.Math.Abs(a[1] - b[1]) < tol && System.Math.Abs(a[2] - b[2]) < tol;
            for (int i = 0; i < list.Count; i++)
                for (int j = i + 1; j < list.Count; j++)
                {
                    var p = list[i].Panel; var q = list[j].Panel;
                    if (list[i].Horizontal != list[j].Horizontal) continue;
                    bool chained = (Near(p.TipLeading, q.RootLeading) && Near(p.TipTrailing, q.RootTrailing))
                                || (Near(q.TipLeading, p.RootLeading) && Near(q.TipTrailing, p.RootTrailing))
                                || (Near(p.RootLeading, q.RootLeading) && Near(p.RootTrailing, q.RootTrailing));
                    bool twins = Mirror(p.RootLeading, q.RootLeading) && Mirror(p.TipLeading, q.TipLeading) && Mirror(p.TipTrailing, q.TipTrailing);
                    if (chained || twins) Union(i, j);
                }
            // Wings interrupted by a body (a centre section between two fuselages, a wing through a nacelle): horizontal panels
            // in line across a gap of up to 2 m, at about the same height, that overlap fore and aft by half a chord.
            (double lo, double hi) Range(WingPanel p, int axis) => (
                new[] { p.RootLeading[axis], p.RootTrailing[axis], p.TipLeading[axis], p.TipTrailing[axis] }.Min(),
                new[] { p.RootLeading[axis], p.RootTrailing[axis], p.TipLeading[axis], p.TipTrailing[axis] }.Max());
            for (int i = 0; i < list.Count; i++)
                for (int j = i + 1; j < list.Count; j++)
                {
                    if (!list[i].Horizontal || !list[j].Horizontal || Find(i) == Find(j)) continue;
                    var p = list[i].Panel; var q = list[j].Panel;
                    var (px0, px1) = Range(p, 0); var (qx0, qx1) = Range(q, 0);
                    double gap = System.Math.Max(qx0 - px1, px0 - qx1);
                    if (gap > 2.0) continue;
                    var (pz0, pz1) = Range(p, 2); var (qz0, qz1) = Range(q, 2);
                    double overlap = System.Math.Min(pz1, qz1) - System.Math.Max(pz0, qz0);
                    double chord = System.Math.Min(list[i].MeanChord, list[j].MeanChord);
                    if (overlap < 0.5 * chord) continue;
                    if (System.Math.Abs(list[i].Centroid.Y - list[j].Centroid.Y) > 1.0) continue;
                    Union(i, j);
                }
            return Enumerable.Range(0, list.Count).Select(Find).ToArray();
        }

        public static FlightReport Analyze(AircraftDesign d, IList<MeshData> meshes)
        {
            var r = new FlightReport();
            var stats = DesignStats.Compute(d, meshes); // never the stored stats: they are not authoritative
            r.SpanM = stats.SpanM;

            // ---- lifting surfaces
            var lifters = new List<Lifter>();
            Lifter? Lift(WingPanel w)
            {
                var quads = new List<(double[] rl, double[] rt, double[] tt, double[] tl)> { (w.RootLeading, w.RootTrailing, w.TipTrailing, w.TipLeading) };
                quads.AddRange(w.Surfaces.Select(s => (s.RootLeading, s.RootTrailing, s.TipTrailing, s.TipLeading)));
                double area = 0; Vec3 weighted = Vec3.Zero, exact = Vec3.Zero;
                foreach (var q in quads)
                {
                    double a = DesignStats.QuadArea(q.rl, q.rt, q.tt, q.tl);
                    var c = (Vec3.FromArray(q.rl) + Vec3.FromArray(q.rt) + Vec3.FromArray(q.tt) + Vec3.FromArray(q.tl)) / 4;
                    area += a; weighted += c * a;
                    // The middle of the area itself, as the game has it (OwnAirframe.QuadAreaCentroid): on a tapered wing it lies further in than the corners' average.
                    Vec3 p0 = Vec3.FromArray(q.rl), p1 = Vec3.FromArray(q.rt), p2 = Vec3.FromArray(q.tt), p3 = Vec3.FromArray(q.tl);
                    double a1 = Vec3.Cross(p1 - p0, p2 - p0).Length / 2, a2 = Vec3.Cross(p2 - p0, p3 - p0).Length / 2;
                    exact += a1 + a2 > 1e-9 ? ((p0 + p1 + p2) / 3 * a1 + (p0 + p2 + p3) / 3 * a2) / (a1 + a2) * a : c * a;
                }
                if (area < 1e-6) return null;
                var centroid = exact / area;   // what a wing weighs sits there too, as in the game
                var rootMid = Vec3.Lerp(Vec3.FromArray(w.RootLeading), Vec3.FromArray(w.RootTrailing), 0.5);
                var tipMid = Vec3.Lerp(Vec3.FromArray(w.TipLeading), Vec3.FromArray(w.TipTrailing), 0.5);
                double spanLen = System.Math.Max(0.05, Vec3.Distance(rootMid, tipMid));
                double meanChord = area / spanLen;
                // Each panel usually has a mirrored twin, so its aspect ratio is that of the pair.
                double ar = (2 * spanLen) * (2 * spanLen) / (2 * area);
                double upY = Vec3.FromArray(w.Up).Normalized.Y;
                return new Lifter
                {
                    Panel = w,
                    Area = area,
                    Centroid = centroid,
                    AeroCenter = centroid + new Vec3(0, 0, 0.25 * (w.WholeChordM ?? meanChord)),   // quarter chord ahead of mid-chord (z is forward)
                    LiftSlope = Helmbold(ar),
                    SpanX = System.Math.Abs(tipMid.X - rootMid.X),
                    MeanChord = meanChord,
                    Horizontal = DesignStats.IsHorizontal(w),
                    PitchShare = upY * upY,
                };
            }
            foreach (var w in d.Wings) if (Lift(w) is Lifter l) lifters.Add(l);
            // The two lengths of a folding wing lift and weigh where the wing does in one piece.
            foreach (var (i, o, whole) in WingFold.Cuts(d.Wings))
            {
                if (d.Wings[i].WholeChordM != null) continue;
                var (a, b, all) = (lifters.Find(l => l.Panel == d.Wings[i]), lifters.Find(l => l.Panel == d.Wings[o]), Lift(whole));
                if (a == null || b == null || all == null) continue;
                double area = a.Area + b.Area;
                var middle = all.Centroid - (a.Centroid * a.Area + b.Centroid * b.Area) / area;
                var lift = all.AeroCenter - (a.AeroCenter * a.Area + b.AeroCenter * b.Area) / area;
                a.Centroid += middle; b.Centroid += middle; a.AeroCenter += lift; b.AeroCenter += lift;
            }
            // Flyout builders cut wings into many panels; each panel's lift slope comes from its whole wing's aspect ratio.
            var groupOf = GroupPanels(lifters);
            for (int i = 0; i < lifters.Count; i++) lifters[i].Group = groupOf[i];
            foreach (var g in lifters.GroupBy(l => l.Group))
            {
                var corners = g.SelectMany(l => new[] { l.Panel.RootLeading, l.Panel.RootTrailing, l.Panel.TipLeading, l.Panel.TipTrailing }).ToList();
                bool flat = g.First().Horizontal;
                double lo = corners.Min(c => flat ? c[0] : c[1]), hi = corners.Max(c => flat ? c[0] : c[1]);
                double span = System.Math.Max(0.05, hi - lo), area = g.Sum(l => l.Area);
                // A wing on one side only (a single fin, or a half wing without its twin) behaves like half of a wing twice as wide.
                bool oneSided = flat ? (lo > -0.05 || hi < 0.05) : true;
                double ar = oneSided ? 2 * span * span / area : span * span / area;
                double slope = Helmbold(ar);
                foreach (var l in g) { l.LiftSlope = slope; l.AspectRatio = ar; }
            }
            double slopeOfAll = 0; var horizontal = lifters.Where(l => l.Horizontal).ToList();
            // The main wing: the largest group of joined horizontal panels.
            var mainGroup = horizontal.GroupBy(l => l.Group).OrderByDescending(g => g.Sum(l => l.Area)).FirstOrDefault()?.ToList() ?? new List<Lifter>();
            r.WingAreaM2 = horizontal.Sum(l => l.Area);
            if (r.WingAreaM2 > 0) r.MostLift = System.Math.Round(1.3 + horizontal.Sum(l => l.Area * (l.Panel.Section?.MoreLift() ?? 0)) / r.WingAreaM2, 3);

            // ---- mass estimate
            var items = new List<MassItem>();
            var cockpit = d.Cockpit != null ? Vec3.FromArray(d.Cockpit.Position) : Vec3.Zero;
            double finArea = lifters.Where(l => !l.Horizontal).Sum(l => l.Area);
            // Each wing's weight where that wing is (main wing, tail and canards separately).
            foreach (var g in horizontal.GroupBy(l => l.Group))
            {
                var list = g.ToList();
                items.Add(Item(list == mainGroup || g.Key == (mainGroup.FirstOrDefault()?.Group ?? -1) ? "Main wing" : "Tail and other wings", 32 * list.Sum(l => l.Area * WingStrength.Weight(l.Panel.HoldsG, d.Handling)), Centroid(list)));
            }
            if (finArea > 0) items.Add(Item("Fins", 26 * lifters.Where(l => !l.Horizontal).Sum(l => l.Area * WingStrength.Weight(l.Panel.HoldsG, d.Handling)), Centroid(lifters.Where(l => !l.Horizontal).ToList())));

            bool heli = d.IsHelicopter();
            double fuselageKg = 0; var fuselageCenter = cockpit;
            if (meshes.Count > 0 && d.Fuselages.Count > 0)
            {
                double wetted = 0; var c = Vec3.Zero;
                // Interior pieces (seats, panels) are inside the body: they add neither skin nor drag.
                foreach (var m in meshes) { if (!m.IsBody()) continue; var (a, cen) = MeshAreaCentroid(m); wetted += a; c += cen * a; }
                if (wetted > 0)
                {
                    fuselageCenter = c / wetted;
                    if (heli) fuselageCenter = CabinCentre(meshes) ?? fuselageCenter;
                    // Cap overlapping and internal pieces: no more than twice a simple tube of the plane's length and largest section.
                    double frontal = d.Fuselages.Where(f => f.MeshIndex < 0 || f.MeshIndex >= meshes.Count || meshes[f.MeshIndex].IsBody()).Select(f => f.FrontalArea).DefaultIfEmpty(0).Max();
                    double diameter = System.Math.Sqrt(4 * System.Math.Max(frontal, 0.05) / System.Math.PI);
                    double tube = System.Math.PI * diameter * System.Math.Max(stats.LengthM, 1) * 0.8;
                    fuselageKg = 18 * System.Math.Min(wetted, 2 * tube);
                    items.Add(Item("Fuselage", fuselageKg, fuselageCenter));
                }
            }

            double engineKg = 0;
            foreach (var e in d.Engines)
            {
                // Jets: thrust-based for modern engines, face-area-based for early ones (Jumo 004 ~745 kg, F404 ~1,036 kg).
                // Pistons ~0.9 kg per kW with their gear; turboprops ~0.3 (a PT6A of 820 kW is ~260 kg); electric ~0.5 with batteries elsewhere.
                // Turboshafts (helicopters): ~0.15 kg per kW (a T700 of 1,400 kW is about 210 kg).
                double kg = e.Made() is { } made ? made.WeightKg * (e.MaxThrustN / made.Ground.ThrustN)
                    : e.MadeProp() is { } prop ? prop.WeightKg * (e.PowerKw!.Value / prop.PowerKw) * (prop.D.WaterCooled ? 1.35 : 1.15) + 12 * prop.D.Blades * System.Math.Pow(prop.D.PropM / 2, 2)   // with radiator, oil, mounts and propeller
                    : e.MadeRam() is { } ram ? ram.WeightKg * (e.MaxThrustN / ram.BestN) : e.MadeRocket() is { } rocket ? rocket.WeightKg * (e.MaxThrustN / rocket.ThrustN(0)) : e.Type == EngineCurves.Rocket ? 8e-3 * e.MaxThrustN
                    : Helicopter.IsShaft(e) ? 0.15 * (e.PowerKw ?? 0)
                    : e.Type == "piston-prop" || e.Type == "electric-prop" || e.Type == "turboprop"
                    ? (e.Type == "turboprop" ? 0.3 : e.Type == "electric-prop" ? 0.5 : 0.9) * (e.PowerKw ?? e.MaxThrustN / 25) + 30 * (e.PropDiameterM ?? 2)
                    : e.Type == EngineCurves.Ramjet ? 0.006 * e.MaxThrustN      // a tube without a turbine
                    : e.Type == "turbojet"
                        ? System.Math.Max(0.018 * System.Math.Max(e.MaxThrustN, e.AfterburnerThrustN / 1.55), 1300 * System.Math.Pow(e.DiameterM, 2))
                        : 0.018 * System.Math.Max(e.MaxThrustN, e.AfterburnerThrustN / 1.55);   // fans: light for their size
                engineKg += kg;
                items.Add(Item("Engine" + (e.Title != null ? " " + e.Title : ""), kg, Vec3.FromArray(e.Position)));
            }

            // Helicopters: rotor blades and hubs where each rotor is, and the main gearbox under the main rotor.
            if (heli)
            {
                foreach (var rotor in d.Rotors)
                    items.Add(Item("Rotor: " + (rotor.Title ?? rotor.Role), Helicopter.RotorKg(rotor), Vec3.FromArray(rotor.Position)));
                var hub = d.Rotors.First(x => x.Role == RotorDef.Main);
                items.Add(Item("Transmission", Helicopter.TransmissionKg(d.Engines.Where(Helicopter.IsShaft).Sum(e => e.PowerKw ?? 0)), Vec3.FromArray(hub.Position) - new Vec3(0, 0.6, 0)));
            }

            // Guns and their ammunition (a 30 mm cannon with its rounds is about 110 kg).
            foreach (var gun in d.Guns)
                if (gun.CaliberMm > 0 && !Turrets.Is(gun)) items.Add(Item($"Gun ({gun.CaliberMm:0.#} mm)", (2.0 * gun.CaliberMm + 50) * System.Math.Max(1, gun.Barrels > 2 ? 2 : 1), Vec3.FromArray(gun.Position)));

            double structure = items.Sum(i => i.Kg);
            items.Add(Item("Cockpit and systems", 250 + 0.04 * structure, d.Cockpit != null ? cockpit : fuselageCenter));
            if (d.Gear.Count > 0)
            {
                var gearCenter = d.Gear.Select(g => Vec3.FromArray(g.Position)).Aggregate(Vec3.Zero, (a, b) => a + b) / d.Gear.Count;
                items.Add(Item("Landing gear", 0.035 * structure + 15 * d.Gear.Count, gearCenter));
            }

            // Real airframes get heavier faster than their size: the simple area estimate times (size / 324 m²)^0.6, where size is
            // the body skin plus both sides of every wing.
            double size = fuselageKg / 18 + 2 * (r.WingAreaM2 + finArea);
            double sizeFactor = size > 0 ? System.Math.Min(2.0, System.Math.Max(0.5, System.Math.Pow(size / 324, 0.6))) : 1;
            foreach (var i in items)
                if (!i.Name.StartsWith("Engine", StringComparison.Ordinal) && !i.Name.StartsWith("Gun", StringComparison.Ordinal)
                    && !i.Name.StartsWith("Rotor", StringComparison.Ordinal) && i.Name != "Transmission") i.Kg = System.Math.Round(i.Kg * sizeFactor, 1);

            // A stronger engine needs a stronger airframe, bigger pumps, tanks and cooling, and flies with more systems: 3 kg for
            // every 100 N of jet thrust (afterburner included), 0.9 kg per kW of propeller power. With it the Me 262, the stock KR-67
            // and AB-4 land within 5 % of their real empty weight and the He 162 and Ta 183 within 20 %; a fighter the size of a
            // Gripen no longer weighs less than half of one. It sits at the balance point of the rest, so it moves no balance.
            double power = d.Engines.Where(e => !Helicopter.IsShaft(e) && e.Type != EngineCurves.Ramjet)
                .Sum(e => e.Type.EndsWith("prop", StringComparison.Ordinal) ? 0.9 * (e.PowerKw ?? e.MaxThrustN / 25) : 0.03 * System.Math.Max(e.MaxThrustN, e.AfterburnerThrustN));
            double soFar = items.Sum(i => i.Kg);
            if (power > 0 && soFar > 0)
                items.Add(Item("Strength and systems for the engines' power", power,
                    items.Aggregate(Vec3.Zero, (sum, i) => sum + Vec3.FromArray(i.Position) * i.Kg) / soFar));

            // Stealth fittings and armour come on top of a typed-in empty weight: they are never free.
            int bare = items.Count;
            if (d.Stealth != null && d.Stealth.Any())
            {
                double coating = StealthDef.CoatingKgPerM2(d.Stealth.Coating) * (fuselageKg / 18 + 2.04 * (r.WingAreaM2 + finArea));
                double engines = items.Where(i => i.Name.StartsWith("Engine", StringComparison.Ordinal)).Sum(i => i.Kg);
                items.Add(Item("Stealth coating and fittings", coating + engines * d.Stealth.FittingsShare(), fuselageCenter));
            }
            if (d.Protection != null && d.Protection.Any())
            {
                double plate = d.Protection.PlateKg(items.Sum(i => i.Kg));
                if (plate > 0) items.Add(Item("Armour", plate, fuselageCenter));
                if (d.Protection.SelfSealing == true) items.Add(Item("Self-sealing tanks", 0.05 * (d.Mass.FuelKg > 0 ? d.Mass.FuelKg : 0.3 * items.Sum(i => i.Kg)), fuselageCenter));
            }

            double extras = items.Skip(bare).Sum(i => i.Kg), estimatedEmpty = items.Take(bare).Sum(i => i.Kg);
            double empty = (d.Mass.EmptyKg > 0 ? d.Mass.EmptyKg : estimatedEmpty) + extras;
            if (d.Mass.EmptyKg > 0 && estimatedEmpty > 0)
                foreach (var i in items.Take(bare)) i.Kg *= d.Mass.EmptyKg / estimatedEmpty;

            bool props = d.Engines.Count > 0 && d.Engines.All(e => e.Type.EndsWith("prop", StringComparison.Ordinal));
            var placed = FuelTanks.Sum(d.Tanks);
            double fuel = placed?.Kg ?? (d.Mass.FuelKg > 0 ? d.Mass.FuelKg : empty * (heli ? 0.22 : props ? 0.18 : 0.35));
            var tankPanels = horizontal.Where(l => l.Panel.FuelTank).ToList();
            // A helicopter's tanks sit under its mast, so it stays level as they empty (its largest "wing" is the tailplane).
            var fuelAt = placed != null ? Vec3.FromArray(placed.Value.At) : tankPanels.Count > 0 ? Centroid(tankPanels)
                : heli ? new Vec3(0, fuselageCenter.Y, d.Rotors.Where(x => x.Role == RotorDef.Main).Average(x => x.Position[2]))
                : mainGroup.Count > 0 ? Centroid(mainGroup) : fuselageCenter;
            items.Add(Item("Fuel", fuel, fuelAt));

            r.EmptyMassKg = System.Math.Round(empty);
            r.FuelMassKg = System.Math.Round(fuel);
            r.GrossMassKg = r.EmptyMassKg + r.FuelMassKg;
            r.MassBreakdown = items;

            var com = d.Mass.CenterOfMass != null
                ? Vec3.FromArray(d.Mass.CenterOfMass)
                : items.Aggregate(Vec3.Zero, (a, i) => a + Vec3.FromArray(i.Position) * i.Kg) / System.Math.Max(1e-9, items.Sum(i => i.Kg));
            r.CenterOfMass = com.ToArray();
            // As the tanks empty, the balance point goes from here to where the empty plane balances.
            var bare0 = r.EmptyMassKg > 0 ? (com * r.GrossMassKg - fuelAt * r.FuelMassKg) / r.EmptyMassKg : com;
            r.EmptyBalanceZ = bare0.Z; r.FuelAt = fuelAt.ToArray();
            r.Push = EnginePush.Of(d, com);
            r.HoverNozzles = d.HoverNozzles;
            if (TiltRotors.Any(d)) r.TiltPivots = d.Engines.Where(e => e.TiltPivot != null).Select(e => e.TiltPivot!).ToList();
            r.CockpitOpening = OpenPlane.Core.Skin.CockpitOpening.Plan(d, meshes);
            r.StockCockpit = OpenPlane.Core.Skin.StockCockpitShape.Plan(d, meshes);

            // ---- pitch stability (neutral point)
            if (horizontal.Count > 0)
            {
                var mainSet = mainGroup.Count > 0 ? mainGroup : horizontal;
                double mainArea = mainSet.Sum(l => l.Area);
                double mainSpan = System.Math.Max(0.1, mainSet.SelectMany(l => new[] { l.Panel.RootLeading[0], l.Panel.TipLeading[0], l.Panel.RootTrailing[0], l.Panel.TipTrailing[0] }).DefaultIfEmpty(0).Max()
                                                  - mainSet.SelectMany(l => new[] { l.Panel.RootLeading[0], l.Panel.TipLeading[0], l.Panel.RootTrailing[0], l.Panel.TipTrailing[0] }).DefaultIfEmpty(0).Min());
                if (mainSet.All(l => l.Centroid.X > -0.05) || mainSet.All(l => l.Centroid.X < 0.05)) mainSpan *= 2;   // one side drawn
                r.MeanChordM = mainArea / mainSpan;
                double mainAcZ = mainSet.Sum(l => l.AeroCenter.Z * l.Area) / System.Math.Max(1e-9, mainArea);
                // Wings well behind the main wing (tails) sit in its downwash; the outer lengths of a swept main wing don't.
                foreach (var l in horizontal)
                    l.Efficiency = !mainSet.Contains(l) && l.AeroCenter.Z < mainAcZ - 1.0 * r.MeanChordM ? 0.6 : 1.0;
                double num = horizontal.Sum(l => l.LiftSlope * l.Efficiency * l.PitchShare * l.Area * l.AeroCenter.Z);
                double den = horizontal.Sum(l => l.LiftSlope * l.Efficiency * l.PitchShare * l.Area);
                r.NeutralPointZ = num / System.Math.Max(1e-9, den);
                // The game's rule: lift in proportion to area at the quarter chord, no downwash (PlaneBuilder.MeasurePitch).
                double gameDen = lifters.Sum(l => l.PitchShare * l.Area);
                double gameNp = lifters.Sum(l => l.PitchShare * l.Area * l.AeroCenter.Z) / System.Math.Max(1e-9, gameDen);
                r.GameMarginPercent = 100 * (com.Z - gameNp) / System.Math.Max(0.1, r.MeanChordM);
                // Pitch reach as the game sees it: pitch control area (elevators, elevons, all-moving tails) times its arm, over the
                // stiffness of all the lifting area about the centre of gravity.
                double stiffness = lifters.Sum(l => l.PitchShare * l.Area * (com.Z - l.AeroCenter.Z));
                double control = 0;
                foreach (var l in lifters)
                {
                    var w = l.Panel;
                    if ((w.Inputs ?? new List<InputLink>()).Any(i => i.Axis == "pitch"))
                        control += l.PitchShare * l.Area * System.Math.Abs(com.Z - l.AeroCenter.Z);
                    foreach (var sf in w.Surfaces.Where(sf => sf.Inputs.Any(i => i.Axis == "pitch")))
                    {
                        double a = DesignStats.QuadArea(sf.RootLeading, sf.RootTrailing, sf.TipTrailing, sf.TipLeading);
                        double z = (sf.RootLeading[2] + sf.RootTrailing[2] + sf.TipTrailing[2] + sf.TipLeading[2]) / 4;
                        control += l.PitchShare * a * System.Math.Abs(com.Z - z);
                    }
                }
                r.PitchReach = stiffness > 1e-6 ? control / stiffness : double.PositiveInfinity;
                // With its weapons on: a usual load is about a tenth of the plane's weight, shared by its stations.
                if (d.Hardpoints.Count > 0 && stiffness > 1e-6 && r.GrossMassKg > 0)
                {
                    double load = 0.1 * r.GrossMassKg, at = d.Hardpoints.Average(h => h.Position[2]);
                    r.WeaponsMoveBalanceM = (at - com.Z) * load / (r.GrossMassKg + load);
                    double left = stiffness + r.WeaponsMoveBalanceM * lifters.Sum(l => l.PitchShare * l.Area);
                    r.LoadedPitchReach = left > 1e-6 ? control / left : double.PositiveInfinity;
                }
                // The fuselage pushes the neutral point forward (Munk moment): dCm/da = Kf w^2 L / (S c), Kf ~ 0.3 per radian (conservative; tune against in-game flight).
                if (d.Fuselages.Count > 0)
                {
                    var body = d.Fuselages.OrderByDescending(f => f.FrontalArea).First();
                    double width = System.Math.Sqrt(4 * body.FrontalArea / System.Math.PI);
                    double length = body.BoundsMax[2] - body.BoundsMin[2];
                    double cla = den / System.Math.Max(0.01, r.WingAreaM2);
                    double dcm = 0.3 * width * width * length / (System.Math.Max(0.01, r.WingAreaM2) * System.Math.Max(0.1, r.MeanChordM));
                    r.NeutralPointZ += dcm / System.Math.Max(0.5, cla) * r.MeanChordM;
                }
                slopeOfAll = den / System.Math.Max(0.01, r.WingAreaM2);
                r.StaticMarginPercent = 100 * (com.Z - r.NeutralPointZ) / System.Math.Max(0.1, r.MeanChordM);
                r.AspectRatio = r.SpanM * r.SpanM / System.Math.Max(0.01, r.WingAreaM2);
                r.MainAspectRatio = mainSpan * mainSpan / System.Math.Max(0.01, mainArea);
            }
            var mainPanels = new HashSet<WingPanel>(mainGroup.Select(l => l.Panel));
            foreach (var l in lifters)
                r.WingAero.Add(new WingAero
                {
                    Wing = d.Wings.IndexOf(l.Panel), Group = l.Group, Main = mainPanels.Contains(l.Panel),
                    AspectRatio = System.Math.Round(l.AspectRatio, 3), LiftSlope = System.Math.Round(l.LiftSlope, 4), Efficiency = l.Efficiency,
                    Area = l.Area, LiftAt = new[] { l.AeroCenter.X, l.AeroCenter.Y, l.AeroCenter.Z },
                });

            r.WingLoadingKgM2 = r.WingAreaM2 > 0 ? r.GrossMassKg / r.WingAreaM2 : 0;
            double thrust = d.Engines.Where(e => e.Type != EngineCurves.Ramjet).Sum(e => System.Math.Max(e.MaxThrustN, e.AfterburnerThrustN));
            r.BoosterN = EngineCurves.BoosterN(d.Engines, r.GrossMassKg);
            thrust += r.BoosterN;
            r.ThrustToWeight = r.GrossMassKg > 0 ? thrust / (r.GrossMassKg * Gravity) : 0;
            r.StallSpeedMs = r.WingAreaM2 > 0 ? System.Math.Sqrt(2 * r.GrossMassKg * Gravity / (SeaLevelDensity * r.WingAreaM2 * r.MostLift)) : 0;
            r.ReachLift = r.MostLift;
            if (d.Handling?.AoaLimitDeg > 0 && slopeOfAll > 0)
            {
                // The lift curve bends over between 80 % of the stall angle and the stall (OwnAirframe: Cl).
                double share = slopeOfAll * d.Handling.AoaLimitDeg * System.Math.PI / 180 / r.MostLift, t = (System.Math.Min(1, share) - 0.8) / 0.2;
                r.ReachLift = System.Math.Max(0.2, r.MostLift * (share <= 0.8 ? share : 0.8 + 0.2 * (t + t * t - t * t * t)));
            }
            r.SlowestMs = r.StallSpeedMs * System.Math.Sqrt(r.MostLift / r.ReachLift);
            r.HoverLiftKg = System.Math.Round(TiltRotors.Any(d) ? TiltRotors.LiftN(d) / (Gravity * TiltRotors.LiftMargin)
                : HoverJets.Any(d) && d.HoverNozzles?.Count > 2 ? d.Engines.Where(HoverJets.Hovers).Sum(e => e.MaxThrustN) / (Gravity * HoverJets.LiftMargin) : 0);
            r.OnPropellers = d.Engines.Count > 0 && d.Engines.All(e => (e.Type ?? "").EndsWith("prop", StringComparison.Ordinal));
            r.RunwayNeededM = System.Math.Round(System.Math.Max(GameEstimates.StockTakeoffDistanceM(d.Donor), GameEstimates.OwnRunM(r)));
            // Skin in the air: the body (as capped for its weight) and both sides of every wing and fin.
            r.WettedAreaM2 = System.Math.Round(fuselageKg / 18 + 2.04 * lifters.Sum(l => l.Area), 1);
            if (heli)
            {
                r.Hover = Helicopter.Estimate(d, r, fuselageKg / 18);
                // Hanging from its rotor, it leans until the balance point is under the mast. One main rotor (or a coaxial pair) only.
                var masts = d.Rotors.Where(x => x.Role == RotorDef.Main).ToList();
                double off = com.Z - masts.Average(x => x.Position[2]);
                if (masts.Max(x => x.Position[2]) - masts.Min(x => x.Position[2]) < 1 && System.Math.Abs(off) > Helicopter.MastReachM)
                    r.Checks.Add(new FlightCheck { Level = CheckLevel.Warning, Message = $"Its balance point is {System.Math.Abs(off):0.0} m {(off > 0 ? "ahead of" : "behind")} the main rotor's mast, " +
                        $"so it would hang nose {(off > 0 ? "down" : "up")}. " + (r.Hover.Layout == RotorPair.SideBySide ? "Move the rotors (or the weight) until they are level with each other."
                            : "In the game the rotor is moved over it; move the rotor (or the weight) in the builder to choose where it sits.") });
                r.Checks.AddRange(Helicopter.Checks(d, r.Hover, new[] { com.X, com.Y, com.Z }));
                r.Checks.AddRange(BladeClearance.Checks(d));
                r.Stability = "Helicopter";
                r.RunwayNeededM = 0;
                if (d.Cockpit == null) r.Checks.Add(new FlightCheck { Level = CheckLevel.Problem, Message = "There's no cockpit. Add one." });
                if (d.Gear.Count == 0) r.Checks.Add(new FlightCheck { Level = CheckLevel.Warning, Message = "No skids or wheels, so it can only start in the air. Add landing gear or skids." });
                if (d.Hardpoints.Count == 0 && d.Guns.Count == 0) r.Checks.Add(new FlightCheck { Level = CheckLevel.Note, Message = "No guns or hardpoints: an unarmed helicopter (fine for transport)." });
            }
            else
            {
                r.Area = AreaRule.Of(d, meshes);
                r.Performance = Performance.Estimate(d, r, r.WettedAreaM2);
                AddChecks(d, r, lifters, meshes);
            }
            if (d.Munitions.Count > 0)
            {
                r.Munitions = d.Munitions.Select(Munitions.Of).ToList();
                foreach (var m in r.Munitions) foreach (var tip in m.Tips) r.Checks.Add(new FlightCheck { Level = CheckLevel.Note, Message = $"\"{m.Name}\": {tip}" });
            }
            if (r.BoosterN > 0)
                r.Checks.Add(new FlightCheck { Level = CheckLevel.Warning, Message = $"Ramjets give no thrust standing still and need about Mach 1 to work well. With nothing else to take off with, it gets a {r.BoosterN / 1000:0} kN booster until then; a turbojet or turbofan beside them does it properly." });
            foreach (var note in OpenPlane.Core.Builder.CockpitKits.Checks(d)) r.Checks.Add(new FlightCheck { Level = CheckLevel.Note, Message = note });
            if (r.StockCockpit != null) r.Checks.AddRange(r.StockCockpit.Checks());
            if (CockpitView.Blocked(d, meshes))
                r.Checks.Add(new FlightCheck { Level = CheckLevel.Warning, Message =
                    "From the pilot's eye the body's skin blocks the view ahead and above, so in the game the cockpit view would be the inside of the hull. " +
                    "Move the eye up (Cockpit, Pilot's eye), or make that part of the body glass." });
            else
            {
                r.Sight = CockpitSight.Look(d, meshes, r.CockpitOpening, r.StockCockpit);
                if (r.Sight != null) r.Checks.AddRange(r.Sight.Checks(d));
            }
            return r;
        }

        private static void AddChecks(AircraftDesign d, FlightReport r, List<Lifter> lifters, IList<MeshData> meshes)
        {
            void Add(CheckLevel l, string m) => r.Checks.Add(new FlightCheck { Level = l, Message = m });

            // How far it can pitch up on its main wheels before its tail touches: takeoff needs about 8 to 10 degrees.
            double? rotation = RotationAngleDeg(d, meshes);
            if (rotation.HasValue && rotation.Value < 8)
                Add(rotation.Value < 6 ? CheckLevel.Problem : CheckLevel.Warning,
                    $"On its wheels it can only pitch up {rotation.Value:0} degrees before its tail touches the ground; taking off needs about 8 to 10. Make the main landing gear legs longer, or move the main wheels back.");

            // Wheels too far behind the balance point for its controls to lever the nose up over them.
            var nose = NoseLift.Of(d, r);
            if (nose != null && nose.Stuck)
                Add(CheckLevel.Warning, $"Its last wheels stand {nose.BehindM:0.0} m behind its balance point, and its pitch controls can't lift the nose over them: it would run on with its nose down " +
                    $"until it flies off flat, several times further down the runway than it should need. Put no wheels more than about {nose.MostBehindM:0.0} m behind the balance point, or make the elevator bigger or further back.");

            // Wheels so close together, or a nose wheel so close to the balance point, that it falls onto a wingtip in the first turn on the ground.
            if (OpenPlane.Core.Builder.GearPlacer.TipOver(d, r.CenterOfMass) is double tip && tip > OpenPlane.Core.Builder.GearPlacer.MostTipOverDeg)
                Add(tip > 72 ? CheckLevel.Problem : CheckLevel.Warning, "It tips over on the ground: its landing gear stands too close together for how high the plane sits, so it falls onto a wingtip when it turns or runs. " +
                    "Put the main wheels further apart and the nose wheel further forward, or make the legs shorter.");

            if (r.WingAreaM2 <= 0) { Add(CheckLevel.Problem, "There are no wings, so the plane can't fly. Add a wing."); r.Stability = "No wings"; }
            else
            {
                double sm = r.StaticMarginPercent, gm = r.GameMarginPercent;
                // A converted Flyout plane flies in Flyout; its weight here is an estimate, so a strange balance is more likely the
                // estimate than the plane. In the game OpenPlane balances very stiff and very unstable planes automatically.
                bool imported = d.Origin?.Source == "flyout";
                string fixHint = " To change it yourself: move weight forward (or the wings back) for more stability, the other way for less.";
                if (sm < -10)
                {
                    r.Stability = "Very unstable";
                    if (imported)
                        Add(CheckLevel.Warning, $"By OpenPlane's weight estimate the centre of gravity is behind the neutral point ({sm:0}% of a wing chord). The estimate may be off (Flyout files don't store weights). In the game OpenPlane moves the lift back if needed so the autopilot can hold it." + fixHint);
                    else
                        Add(CheckLevel.Problem, $"The centre of gravity is far behind the neutral point ({sm:0}% of a wing chord), so the plane would flip. In the game OpenPlane moves the lift back so it can fly, but it won't handle as designed. Move weight forward, move the wings back, or make the tail bigger.");
                }
                else if (sm < -0.5) { r.Stability = "Unstable"; Add(CheckLevel.Warning, $"Slightly unstable ({sm:0}%). Fly-by-wire can hold it, like a modern fighter, but it will be twitchy. Move weight forward or the wings back to fix it."); }
                else if (sm < 3) { r.Stability = "Neutral"; Add(CheckLevel.Note, $"Almost neutral in pitch ({sm:0}%): very agile, needs a steady hand."); }
                else if (sm <= 25) { r.Stability = "Stable"; Add(CheckLevel.Good, $"Stable in pitch ({sm:0}% static margin)."); }
                else
                {
                    r.Stability = "Very stable";
                    Add(imported ? CheckLevel.Note : CheckLevel.Warning, $"Very stable ({sm:0}%): slow to pitch up and hard to rotate on takeoff. In the game OpenPlane moves the lift forward or enlarges the elevator if needed so it can still lift its nose." + fixHint);
                }
                // Nuclear Option has no downwash, so tails work harder there than in Flyout or real life.
                if (gm > sm + 15 && gm > 30)
                    Add(CheckLevel.Note, $"In Nuclear Option's flight model the tail works harder, so this plane is stiffer in pitch there ({gm:0}% margin). OpenPlane rebalances it when the game loads it.");
            }

            // Pitch control strong enough for the game (OpenPlane makes up the difference in the game, but then the plane flies
            // less like its design).
            if (r.WingAreaM2 > 0 && !double.IsInfinity(r.PitchReach) && r.PitchReach < GameEstimates.MinPitchReach)
            {
                if (r.PitchReach < 0.4)
                    Add(CheckLevel.Warning, $"The elevator is small for how stable this plane is (pitch reach {r.PitchReach:0.0}; the game needs about {GameEstimates.MinPitchReach:0.0} to lift its nose on takeoff). In the game OpenPlane moves the lift forward or enlarges the elevator a lot to make up for it, so it won't fly quite as designed. To fix it yourself: enlarge the elevator, move the wing forward, or move weight back while the plane stays stable.");
                else
                    Add(CheckLevel.Note, $"In the game OpenPlane adjusts its pitch balance a little so it can lift its nose on takeoff (pitch reach {r.PitchReach:0.0}; the game needs about {GameEstimates.MinPitchReach:0.0}). A bigger elevator, the wing a little further forward, or weight moved back (the balance point, while the plane stays stable) makes that unnecessary.");
            }

            // Weapons behind the balance point take its steadiness away (the jump jet of the in-game tests tumbled because of it).
            if (r.WingAreaM2 > 0 && r.WeaponsMoveBalanceM < -0.02 && r.LoadedPitchReach > GameEstimates.MaxPitchReach && r.LoadedPitchReach > r.PitchReach)
                Add(CheckLevel.Note, $"Its weapons hang behind its balance point and move that point about {-100 * r.WeaponsMoveBalanceM:0} cm back, which leaves it touchy in pitch. In the game OpenPlane moves its lift back to make up for it. Weapon stations further forward make this unnecessary.");

            // Runway: where the game offers it.
            if (r.RunwayNeededM > 0)
            {
                string where = GameEstimates.WhereItCanTakeOff(r.RunwayNeededM);
                // Two different numbers: what this plane needs, and what the game asks of every plane built on the same stock plane.
                double own = GameEstimates.OwnRunM(r);
                if (r.RunwayNeededM > GameEstimates.LongestRunwayM)
                    Add(CheckLevel.Warning, $"It needs about {r.RunwayNeededM:0} m of runway to take off. {where} More thrust, less weight or more wing area shortens its takeoff run.");
                else if (own < r.RunwayNeededM - 1)
                    Add(CheckLevel.Note, (own > 0 ? $"It needs about {own:0} m of runway to take off itself" : "It lifts off without a runway") + $", but the game offers it only where there are {r.RunwayNeededM:0} m: that is its stock plane's own setting. {where}");
                else
                    Add(CheckLevel.Note, $"It needs about {r.RunwayNeededM:0} m of runway to take off. {where} The game offers it wherever its stock plane is offered, at airbases with a long enough runway.");
            }

            var roles = d.Wings.SelectMany(w => (w.Inputs ?? new List<InputLink>()).Concat(w.Surfaces.SelectMany(s => s.Inputs))).Select(i => i.Axis).ToList();
            if (!roles.Contains("pitch")) Add(CheckLevel.Problem, "Nothing controls pitch. Add an elevator (or elevons) to the tail.");
            if (!roles.Contains("roll")) Add(CheckLevel.Problem, "Nothing controls roll. Add ailerons (or elevons) to the wings.");
            if (!roles.Contains("yaw")) Add(CheckLevel.Warning, "Nothing controls yaw. Add a rudder to the fin.");
            bool splitRudders = d.Wings.Any(w => w.Surfaces.Any(s => s.Role == SplitRudder.Role && s.Inputs.Any(i => i.Axis == "yaw")));
            if (!lifters.Any(l => !l.Horizontal) && !d.Wings.Any(w => System.Math.Abs(w.Up[0]) > 0.5))
            {
                if (splitRudders)
                    Add(CheckLevel.Note, "A flying wing: its split rudders steer it and the game's fly-by-wire keeps its nose straight. On its own airframe (Settings, Experimental) it flies tailless; otherwise it flies on the stock plane's tail.");
                else
                    Add(CheckLevel.Warning, "There's no fin, so the plane may slide sideways or spin. Add a vertical fin, or split rudders at the wingtips (flying wings).");
            }

            var swing = d.Wings.FirstOrDefault(w => w.Swing != null);
            if (swing != null)
                Add(CheckLevel.Note, $"Swing wings: they sweep from {SwingWing.LeadingEdgeSweepDeg(swing):0}° to {SwingWing.LeadingEdgeSweepDeg(SwingWing.Swept(swing, 1)):0}° " +
                    (swing.Swing!.Mode == SwingDef.Manual ? "when the pilot sweeps them" : $"between Mach {swing.Swing.ForwardMach:0.0#} and {swing.Swing.SweptMach:0.0#}") +
                    ". These estimates are for the wings forward. In the game they sweep on the plane's own airframe (Settings, Experimental).");
            if (WingFold.FoldedWidth(d) is double folded)
            {
                double open = 2 * d.Wings.SelectMany(w => new[] { w.TipLeading, w.TipTrailing, w.RootLeading }).Max(q => System.Math.Abs(q[0]));
                Add(CheckLevel.Note, $"Folding wings: {open:0.0} m wide, {folded:0.0} m with them folded. In the game they fold when it's parked with its engines off, on the plane's own airframe (Settings, Experimental).");
            }
            r.Checks.AddRange(HoverJets.Checks(d, r));
            r.Checks.AddRange(TiltRotors.Checks(d, r));
            if (TiltRotors.Any(d) && !string.IsNullOrEmpty(d.Donor) && d.Donor != Builder.DonorPicker.TiltKey)
                Add(CheckLevel.Warning, "Tilting propellers need the game's tilt-wing underneath: set the stock plane it's built on to automatic, or they stay pointed forward.");
            if (HoverJets.Any(d) && !string.IsNullOrEmpty(d.Donor) && d.Donor != Builder.DonorPicker.HoverKey)
                Add(CheckLevel.Warning, "Hovering needs the game's jump jet underneath: set the stock plane it's built on to automatic, or its nozzles stay pointed back.");
            if (Builder.DonorPicker.IsStock(d.Donor ?? ""))
            {
                bool props = Builder.DonorPicker.HasPropellers(d.Donor!);
                // (A plane with propellers gets jets of its own beside them in the game; one with jets gets no propellers yet.)
                var pushing = d.Engines.Where(e => !Helicopter.IsShaft(e)).ToList();
                bool anyProp = pushing.Any(e => e.Type.EndsWith("prop", StringComparison.Ordinal));
                if (props ? pushing.Count > 0 && !anyProp : anyProp)
                    Add(CheckLevel.Warning, $"It's built on the game's {Builder.DonorPicker.NameOf(d.Donor!)}, which has {(props ? "propellers" : "jets")}: its {(props ? "jets" : "propellers")} won't push in the game. Set the stock plane it's built on to automatic.");
            }
            var turrets = d.Guns.Where(Turrets.Is).ToList();
            double turretKg = turrets.Sum(g => Turrets.Find(g.Turret)?.MassKg ?? 300);
            if (turrets.Count > 0 && r.MeanChordM > 0 && r.GrossMassKg > 0)
            {
                double back = r.CenterOfMass[2] - (r.CenterOfMass[2] * r.GrossMassKg + turrets.Sum(g => g.Position[2] * (Turrets.Find(g.Turret)?.MassKg ?? 300))) / (r.GrossMassKg + turretKg);
                if (back > 0.05 * r.MeanChordM)
                    Add(CheckLevel.Warning, $"Its turrets weigh {turretKg:#,0} kg and move the balance point {back:0.00} m back when it's loaded, which makes it less stable. Put them nearer the wing, or move the wing back a little.");
            }
            if (turrets.Any(g => Turrets.Find(g.Turret)?.Heavy == true) && r.GrossMassKg < 18000)
                Add(CheckLevel.Warning, "A gunship cannon or laser turret weighs up to several tonnes with its rounds. On a plane this light it upsets the balance; use a smaller turret or a bigger plane.");
            else if (turrets.Count > 0)
                Add(CheckLevel.Note, $"{(turrets.Count == 1 ? "Its turret isn't" : "Its turrets aren't")} counted in this weight: like bombs and missiles, the game adds {(turrets.Count == 1 ? "it" : "them")} when the plane is loaded.");
            if (d.Engines.Count == 0) Add(CheckLevel.Problem, "There's no engine. Add one.");
            else if (r.ThrustToWeight < 0.2) Add(CheckLevel.Warning, $"Underpowered: thrust is {r.ThrustToWeight:0.00} of the plane's weight. Takeoffs will be long. Add thrust or lose weight.");
            if (d.Gear.Count == 0) Add(CheckLevel.Warning, "There's no landing gear; the plane can only start in the air.");
            else if (d.Gear.Count < 3) Add(CheckLevel.Warning, "Fewer than three wheels: the plane may tip over on the ground.");
            if (d.Cockpit == null) Add(CheckLevel.Problem, "There's no cockpit. Add one.");
            if (d.Hardpoints.Count == 0)
                Add(CheckLevel.Note, "No hardpoints: in the game it carries only its guns. Add hardpoints where bombs and missiles should hang.");

            if (r.WingLoadingKgM2 > 750) Add(CheckLevel.Warning, $"High wing loading ({r.WingLoadingKgM2:0} kg/m²): fast takeoffs and wide turns. Bigger wings help.");
            if (r.StallSpeedKnots > 175) Add(CheckLevel.Warning, $"Stall speed is high (about {r.StallSpeedKnots:0} kt). Bigger wings or flaps help.");

            // Left/right balance of lifting area.
            double moment = lifters.Sum(l => l.Area * l.Centroid.X), arm = lifters.Sum(l => l.Area * System.Math.Abs(l.Centroid.X));
            if (arm > 0 && System.Math.Abs(moment) / arm > 0.05)
                Add(CheckLevel.Warning, "The left and right sides don't match, so the plane will roll on its own. Turn on mirroring or match the wings.");
        }

        /// <summary>Lift slope per radian of a wing with aspect ratio <paramref name="ar"/> (Helmbold).</summary>
        private static double Helmbold(double ar) => 2 * System.Math.PI * ar / (2 + System.Math.Sqrt(ar * ar + 4));

        /// <summary>
        /// The angle the plane can pitch up about its main wheels (the rearmost wheels' contact line) before any part of it
        /// behind them reaches the ground; null without landing gear.
        /// </summary>
        public static double? RotationAngleDeg(AircraftDesign d, IList<MeshData> meshes)
        {
            if (d.Gear.Count < 2) return null;
            var contacts = d.Gear.Select(g => (z: g.Position[2], y: g.Position[1] - g.StrutLength - g.WheelRadius)).ToList();
            double mainZ = contacts.Min(c => c.z) + 1e-6;
            double groundY = contacts.Where(c => c.z <= mainZ + 0.5).Select(c => c.y).DefaultIfEmpty(contacts.Min(c => c.y)).Min();
            var pts = new List<(double z, double y)>();
            foreach (var m in meshes)
                for (int i = 0; i + 2 < m.Vertices.Length; i += 3) pts.Add((m.Vertices[i + 2], m.Vertices[i + 1]));
            foreach (var w in d.Wings)
                foreach (var p in new[] { w.RootLeading, w.RootTrailing, w.TipLeading, w.TipTrailing }.Concat(w.Surfaces.SelectMany(s => new[] { s.RootTrailing, s.TipTrailing })))
                    pts.Add((p[2], p[1]));
            double best = 90;
            foreach (var (z, y) in pts)
            {
                double back = mainZ - z;
                if (back < 0.3) continue;
                double up = y - groundY;
                best = System.Math.Min(best, System.Math.Atan2(System.Math.Max(0, up), back) * 180 / System.Math.PI);
            }
            return best;
        }

        private static MassItem Item(string name, double kg, Vec3 at) => new MassItem { Name = name, Kg = System.Math.Round(kg, 1), Position = at.ToArray() };

        private static Vec3 Centroid(List<Lifter> list)
        {
            double a = list.Sum(l => l.Area);
            return a > 0 ? list.Aggregate(Vec3.Zero, (s, l) => s + l.Centroid * l.Area) / a : Vec3.Zero;
        }

        /// <summary>
        /// Where a helicopter's body weighs: skin counted by how wide the body is there. Floor, doors, seats and glass are in the cabin,
        /// and the long tail boom is a thin tube; counted alike, the boom put the balance point metres behind the mast.
        /// </summary>
        private static Vec3? CabinCentre(IList<MeshData> meshes)
        {
            double total = 0; var c = Vec3.Zero;
            foreach (var m in meshes)
            {
                if (!m.IsBody()) continue;
                var v = m.Vertices; var t = m.Triangles;
                for (int i = 0; i + 2 < t.Length; i += 3)
                {
                    var a = new Vec3(v[t[i] * 3], v[t[i] * 3 + 1], v[t[i] * 3 + 2]);
                    var b = new Vec3(v[t[i + 1] * 3], v[t[i + 1] * 3 + 1], v[t[i + 1] * 3 + 2]);
                    var e = new Vec3(v[t[i + 2] * 3], v[t[i + 2] * 3 + 1], v[t[i + 2] * 3 + 2]);
                    var mid = (a + b + e) / 3;
                    double w = Vec3.Cross(b - a, e - a).Length * System.Math.Abs(mid.X);
                    total += w; c += mid * w;
                }
            }
            return total > 1e-6 ? c / total : (Vec3?)null;
        }

        private static (double area, Vec3 centroid) MeshAreaCentroid(MeshData m)
        {
            var v = m.Vertices; var t = m.Triangles;
            double total = 0; var c = Vec3.Zero;
            for (int i = 0; i + 2 < t.Length; i += 3)
            {
                var a = new Vec3(v[t[i] * 3], v[t[i] * 3 + 1], v[t[i] * 3 + 2]);
                var b = new Vec3(v[t[i + 1] * 3], v[t[i + 1] * 3 + 1], v[t[i + 1] * 3 + 2]);
                var cc = new Vec3(v[t[i + 2] * 3], v[t[i + 2] * 3 + 1], v[t[i + 2] * 3 + 2]);
                double area = Vec3.Cross(b - a, cc - a).Length / 2;
                total += area; c += (a + b + cc) / 3 * area;
            }
            return total > 0 ? (total, c / total) : (0, Vec3.Zero);
        }
    }
}
