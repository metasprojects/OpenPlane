using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using UnityEngine;
using Object = UnityEngine.Object;

namespace OpenPlane.Mod
{
    /// <summary>
    /// OpenPlane 0.2 preview, "own airframe": the design's wings, tail and control surfaces become parts of the plane in the
    /// game, the way the game builds its own planes. Each panel and each moving surface is an <see cref="AeroPart"/> with its
    /// own area, lift direction, lift point, weight, hit box and joint; each moving surface turns about the design's hinge
    /// with the design's travel and speed (a <see cref="ControlSurface"/> of its own). The stock plane keeps its body parts
    /// (cockpit, engines, landing gear, weapons and systems), which no longer lift.
    /// </summary>
    internal static partial class PlaneBuilder
    {
        /// <summary>Bumped when what an own airframe is changes, so players on different builds don't share a lobby.</summary>
        internal const int OwnAirframeVersion = 13;

        /// <summary>What a part's joint asks for to be a fixed one, as stiff as the solver goes: from 20 on the game makes a sprung
        /// hinge of it instead (its flexing wings), which twists and lets go.</summary>
        internal const int FixedJointSteps = 19;

        /// <summary>Longest wing piece (m along the span): longer panels become segments chained root to tip, as the game's
        /// own wings are (one 13 m, 1.4 t piece on a light body part shook the Heron apart on the ground).</summary>
        private const float MaxSegmentSpan = 3.5f;

        /// <summary>Planes that were built on their own airframe.</summary>
        internal static readonly HashSet<AircraftDefinition> OwnAirframe = new HashSet<AircraftDefinition>();

        /// <summary>Planes on their own airframe: half-width of their wings and fins at each height (m, from the plane's root; add its
        /// spawn height for the height above the floor), for hangars.</summary>
        internal static readonly Dictionary<AircraftDefinition, List<(float half, float h)>> Outline = new Dictionary<AircraftDefinition, List<(float half, float h)>>();

        /// <summary>Whether the Experimental/OwnAirframe setting picks this plane ("all", or parts of plane names).</summary>
        internal static bool WantsOwnAirframe(AircraftDesign design)
        {
            var v = (Plugin.OwnAirframe?.Value ?? "").Trim();
            if (v.Length == 0 || v.Equals("off", StringComparison.OrdinalIgnoreCase)) return false;
            if (v.Equals("all", StringComparison.OrdinalIgnoreCase)) return true;
            return v.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0)
                    .Any(s => (design.Name ?? "").IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0 || string.Equals(design.Id, s, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>A piece of the design that becomes a part: a wing panel (with its fixed strips) or a moving surface.</summary>
        private sealed class OwnPart
        {
            public string Key = "", Name = "";
            public int Wing, Surface = -1;
            public bool Vertical;
            /// <summary>Design space: root leading, root trailing, tip trailing, tip leading.</summary>
            public readonly List<Vector3[]> Quads = new List<Vector3[]>();
            /// <summary>Each quad's palette key (DesignVisuals), to draw the piece on its own part.</summary>
            public readonly List<int> QuadKeys = new List<int>();
            public void AddQuad(Vector3[] q, int key) { Quads.Add(q); QuadKeys.Add(key); }
            public Vector3 Up = Vector3.up;
            /// <summary>Its planform area (weight, hit box) and the area it lifts with: a moving surface lifts with the share of
            /// its wing section its deflection works on (flap theory), taken from the panel in front of it.</summary>
            public double Area, LiftArea;
            public bool Leading;
            /// <summary>Design space: the planform's centre (its centre of mass) and where its lift acts.</summary>
            public Vector3 Centroid, LiftPoint;
            /// <summary>Design space: the part's pivot (root chord middle for a panel, hinge middle for a surface).</summary>
            public Vector3 Origin;
            public float Thickness;
            public double Mass;
            /// <summary>Fuel this piece carries when full (kg): the design's tanks, or its main wing (as the app's flight model has it).</summary>
            public double FuelKg;
            /// <summary>The heaviest stores its weapon stations may carry (kg): its joint holds them too.</summary>
            public double StoresKg;
            /// <summary>A swing wing's inner piece: it turns on <see cref="SwingAnchor"/>, which sits on <see cref="SwingHolder"/>.</summary>
            public bool SwingRoot;
            /// <summary>A folding wing's outer part: its first piece, on a hinge of the same kind.</summary>
            public bool FoldRoot;
            public Transform? SwingAnchor;
            public AeroPart? SwingHolder;
            /// <summary>What its joint must hold (N and Nm).</summary>
            public double JointForce, JointTorque;
            public OwnPart? Parent;
            public readonly Dictionary<string, double> Gains = new Dictionary<string, double>();
            public double Travel, Servo;
            public bool Moving;
            /// <summary>A split rudder: its yaw opens an upper and a lower half apart (the game's split surface) instead of turning it.</summary>
            public bool Split;
            public ControlSurface? Control;
            public Vector3 HingeA, HingeB;
            /// <summary>How its whole wing lifts (FlightReport.WingAero): wing group, main wing, aspect ratio, lift slope, downwash.</summary>
            public int Group = -1;
            public bool Main;
            public double AspectRatio, LiftSlope, Efficiency = 1, ThicknessRatio = 0.1;
            public WingSection? Section;
            public AeroPart? Part;
            public Transform? Lift, Hinge, Hinge2, Downwash;
        }

        private sealed class OwnPlan
        {
            public readonly List<OwnPart> Parts = new List<OwnPart>();
            public double Mass;
            public Vector3 MassMoment;
            /// <summary>The design's own tanks in its body (design space, kg when full): they go to the stock body parts round them.</summary>
            public readonly List<(Vector3 At, double Kg)> BodyFuel = new List<(Vector3, double)>();
            /// <summary>Stock parts that stop mattering (DeadStockParts), decided before anything changes the copy.</summary>
            public HashSet<AeroPart> Dead = new HashSet<AeroPart>();
        }

        private static Vector3 V3(double[] p) => new Vector3((float)p[0], (float)p[1], (float)p[2]);

        private static (double area, Vector3 centroid) QuadAreaCentroid(Vector3[] q)
        {
            double a1 = Vector3.Cross(q[1] - q[0], q[2] - q[0]).magnitude / 2, a2 = Vector3.Cross(q[2] - q[0], q[3] - q[0]).magnitude / 2;
            double a = a1 + a2;
            var c = a > 1e-9 ? ((q[0] + q[1] + q[2]) / 3 * (float)a1 + (q[0] + q[2] + q[3]) / 3 * (float)a2) / (float)a : (q[0] + q[1] + q[2] + q[3]) / 4;
            return (a, c);
        }

        private static void AddGain(Dictionary<string, double> gains, string axis, double gain)
        {
            if (string.IsNullOrEmpty(axis) || double.IsNaN(gain) || double.IsInfinity(gain)) return;
            gains[axis] = gains.TryGetValue(axis, out var g) ? g + gain : gain;
        }

        /// <summary>Which pieces become parts, where they lift and what they weigh (from the app's own mass estimate).</summary>
        private static OwnPlan MakeOwnPlan(AircraftDesign design, FlightReport flight)
        {
            var plan = new OwnPlan();
            bool Supported(string axis) => axis == "pitch" || axis == "roll" || axis == "yaw" || axis == "flaps";
            // The two lengths of a cut wing (folding, or tilting outside): the mean chord of the wing in one piece.
            var wholeChord = new Dictionary<int, float>();
            foreach (var (inner, outer, one) in WingFold.Cuts(design.Wings))
            {
                Vector3 rl = V3(one.RootLeading), rt = V3(one.RootTrailing), tl = V3(one.TipLeading), tt = V3(one.TipTrailing);
                double all = QuadAreaCentroid(new[] { rl, rt, tt, tl }).area
                    + one.Surfaces.Sum(s => QuadAreaCentroid(new[] { V3(s.RootLeading), V3(s.RootTrailing), V3(s.TipTrailing), V3(s.TipLeading) }).area);
                wholeChord[inner] = wholeChord[outer] = (float)(all / Mathf.Max(0.05f, Vector3.Distance((rl + rt) / 2, (tl + tt) / 2)));
            }
            // The stretches between a wing's points bring theirs along.
            for (int i = 0; i < design.Wings.Count; i++) if (design.Wings[i].WholeChordM is double chord) wholeChord[i] = (float)chord;
            for (int wi = 0; wi < design.Wings.Count; wi++)
            {
                var w = design.Wings[wi];
                var up = V3(w.Up);
                if (!(up.sqrMagnitude > 1e-6f)) up = Vector3.up;
                up.Normalize();
                bool vertical = !DesignStats.IsHorizontal(w);
                bool whole = w.Inputs != null && w.Inputs.Count > 0;
                var panel = new OwnPart { Key = $"w{wi}", Name = string.IsNullOrEmpty(w.Name) ? $"wing {wi}" : w.Name, Wing = wi, Vertical = vertical, Up = up };
                int wk = w.Material ?? DesignVisuals.PaintKey;
                panel.AddQuad(new[] { V3(w.RootLeading), V3(w.RootTrailing), V3(w.TipTrailing), V3(w.TipLeading) }, wk);
                panel.Origin = (V3(w.RootLeading) + V3(w.RootTrailing)) / 2;
                if (whole)
                {
                    foreach (var i in w.Inputs!) if (Supported(i.Axis)) AddGain(panel.Gains, i.Axis, i.Gain);
                    panel.Travel = Math.Max(Math.Abs(w.MinDeg), Math.Abs(w.MaxDeg));
                    panel.Servo = w.ServoDegPerSec;
                    panel.Moving = true;
                    // As drawn (DesignVisuals): an all-moving panel turns about its quarter-chord line.
                    panel.HingeA = Vector3.Lerp(V3(w.RootLeading), V3(w.RootTrailing), 0.25f);
                    panel.HingeB = Vector3.Lerp(V3(w.TipLeading), V3(w.TipTrailing), 0.25f);
                }
                var pieces = new List<OwnPart> { panel };
                for (int si = 0; si < w.Surfaces.Count; si++)
                {
                    var s = w.Surfaces[si];
                    var q = new[] { V3(s.RootLeading), V3(s.RootTrailing), V3(s.TipTrailing), V3(s.TipLeading) };
                    // As drawn: a strip with controls turns on its own (about its edge against the wing); fixed strips are wing.
                    bool moving = !whole && s.Role != "fixed" && s.Inputs != null && s.Inputs.Count > 0 && QuadAreaCentroid(q).area >= 0.01;
                    if (!moving) { panel.AddQuad(q, s.Material ?? wk); continue; }
                    bool lead = s.Edge == "leading";
                    var sp = new OwnPart
                    {
                        Key = $"w{wi}s{si}", Name = $"{panel.Name} {s.Role}", Wing = wi, Surface = si, Vertical = vertical, Up = up, Parent = panel, Moving = true, Leading = lead,
                        HingeA = lead ? q[1] : q[0], HingeB = lead ? q[2] : q[3],
                        Travel = Math.Max(Math.Abs(s.MinDeg), Math.Abs(s.MaxDeg)), Servo = s.ServoDegPerSec,
                        Split = s.Role == SplitRudder.Role,
                    };
                    sp.AddQuad(q, s.Material ?? wk);
                    sp.Origin = (sp.HingeA + sp.HingeB) / 2;
                    foreach (var i in s.Inputs!) if (Supported(i.Axis)) AddGain(sp.Gains, i.Axis, i.Gain);
                    pieces.Add(sp);
                }
                // Long panels: segments chained root to tip; fixed strips and moving surfaces go with the segment they sit on.
                var rootMid0 = Vector3.Lerp(V3(w.RootLeading), V3(w.RootTrailing), 0.5f);
                var tipMid0 = Vector3.Lerp(V3(w.TipLeading), V3(w.TipTrailing), 0.5f);
                int nseg = whole ? 1 : Mathf.Clamp(Mathf.CeilToInt(Vector3.Distance(rootMid0, tipMid0) / MaxSegmentSpan), 1, 6);
                if (nseg > 1)
                {
                    var q0 = panel.Quads[0];
                    var strips = panel.Quads.Skip(1).Zip(panel.QuadKeys.Skip(1), (q, k) => (q, k)).ToList();
                    var segments = new List<OwnPart>();
                    Vector3 L(float t) => Vector3.Lerp(q0[0], q0[3], t);
                    Vector3 T(float t) => Vector3.Lerp(q0[1], q0[2], t);
                    for (int k = 0; k < nseg; k++)
                    {
                        float s0 = k / (float)nseg, s1 = (k + 1) / (float)nseg;
                        var seg = new OwnPart
                        {
                            Key = k == 0 ? panel.Key : $"{panel.Key}k{k}", Name = $"{panel.Name} {k + 1}/{nseg}", Wing = wi, Vertical = vertical, Up = up,
                            Parent = k == 0 ? null : segments[k - 1],
                        };
                        seg.AddQuad(new[] { L(s0), T(s0), T(s1), L(s1) }, panel.QuadKeys[0]);
                        segments.Add(seg);
                    }
                    var axis = tipMid0 - rootMid0;
                    int SegmentOf(Vector3 c) => Mathf.Clamp((int)(Mathf.Clamp01(Vector3.Dot(c - rootMid0, axis) / Mathf.Max(1e-6f, axis.sqrMagnitude)) * nseg), 0, nseg - 1);
                    foreach (var (strip, key) in strips) segments[SegmentOf(QuadAreaCentroid(strip).centroid)].AddQuad(strip, key);
                    foreach (var sp in pieces.Where(x => x.Parent == panel)) sp.Parent = segments[SegmentOf(QuadAreaCentroid(sp.Quads[0]).centroid)];
                    pieces.Remove(panel);
                    pieces.InsertRange(0, segments);
                }
                var wa = flight.WingAero.FirstOrDefault(x => x.Wing == wi);
                foreach (var p in pieces)
                {
                    p.ThicknessRatio = w.ThicknessRatio > 0 ? w.ThicknessRatio : 0.1;
                    if (!vertical) p.Section = w.Section;
                    if (wa == null) continue;
                    p.Group = wa.Group; p.Main = wa.Main; p.AspectRatio = wa.AspectRatio; p.LiftSlope = wa.LiftSlope; p.Efficiency = wa.Efficiency;
                }
                double area = 0;
                foreach (var p in pieces)
                {
                    double pa = 0; var pc = Vector3.zero;
                    foreach (var q in p.Quads) { var (a, c) = QuadAreaCentroid(q); pa += a; pc += c * (float)a; }
                    p.Area = pa;
                    p.Centroid = pa > 1e-9 ? pc / (float)pa : p.Origin;
                    area += pa;
                }
                if (area < 1e-3) continue;
                var rootMid = Vector3.Lerp(V3(w.RootLeading), V3(w.RootTrailing), 0.5f);
                var tipMid = Vector3.Lerp(V3(w.TipLeading), V3(w.TipTrailing), 0.5f);
                float meanChord = (float)(area / Mathf.Max(0.05f, Vector3.Distance(rootMid, tipMid)));
                float thick = Mathf.Max(0.04f, (float)(w.ThicknessRatio > 0 ? w.ThicknessRatio : 0.1) * meanChord);
                // A panel piece too small to carry anything: what hangs on it hangs on its own parent instead.
                foreach (var small in pieces.Where(x => x.Surface < 0 && x.Area < 1e-3).ToList())
                {
                    foreach (var p in pieces) if (p.Parent == small) p.Parent = small.Parent;
                    pieces.Remove(small);
                }
                foreach (var p in pieces)
                {
                    // Every piece lifts a quarter of its whole wing's mean chord ahead of its own centre, so together they lift at
                    // the wing's quarter chord, as the app's flight model has it (FlightModel: centroid + a quarter chord). The two
                    // lengths of a cut wing use the mean chord of the wing in one piece.
                    p.LiftPoint = p.Centroid + new Vector3(0, 0, 0.25f * (wholeChord.TryGetValue(wi, out float all) ? all : meanChord));
                    p.Thickness = p.Surface >= 0 ? Mathf.Max(0.03f, thick * 0.5f) : thick;
                    p.LiftArea = p.Area;
                }
                // A hinged surface turns the lift of its whole wing section, not only its own strip: per degree, as much as the
                // section turned by tau degrees (thin-airfoil flap theory from its share of the chord, times 0.85 for real
                // hinges), so it lifts with tau/cf of its own area, the rest taken from the panel in front of it (its lift moving
                // with that area, so the wing's lift in level flight stays where it was). A 35 % elevator then does about what
                // 60 % of its tail turned would; on its own strip only it had a third of that, and stalled early.
                foreach (var sp in pieces.Where(x => x.Surface >= 0 && x.Parent != null && pieces.Contains(x.Parent)))
                {
                    var q = sp.Quads[0];
                    float sSpan = Vector3.Distance((q[0] + q[1]) / 2, (q[3] + q[2]) / 2);
                    if (!(sSpan > 0.05f) || !(meanChord > 0.05f)) continue;
                    double cf = Math.Max(0.05, Math.Min(0.9, sp.Area / sSpan / meanChord));
                    double theta = Math.Acos(2 * cf - 1);
                    double tau = 0.85 * (1 - (theta - Math.Sin(theta)) / Math.PI);
                    var par = sp.Parent!;
                    double moved = Math.Max(0, Math.Min(tau / cf * sp.Area - sp.Area, 0.8 * par.LiftArea));
                    if (!(moved > 1e-4)) continue;
                    sp.LiftPoint = (sp.LiftPoint * (float)sp.LiftArea + par.LiftPoint * (float)moved) / (float)(sp.LiftArea + moved);
                    sp.LiftArea += moved;
                    par.LiftArea -= moved;
                }
                foreach (var p in pieces)
                {
                    // The part's pivot (its joint) sits on its inboard edge, level with its lift point fore and aft; its centre of
                    // mass is pinned to its lift point. Lift then bends the piece on its joint but can't twist it (lift ahead of
                    // the pivot twisted the Heron's and Lanner's wings up until they tore off: the game's joints are slightly
                    // soft), and the joint stays close to what it hangs on.
                    var a = p.Quads[0][0]; var b = p.Quads[0][1];
                    float u = Mathf.Abs(a.z - b.z) > 1e-4f ? Mathf.Clamp01((a.z - p.LiftPoint.z) / (a.z - b.z)) : 0.5f;
                    p.Origin = Vector3.Lerp(a, b, u);
                    if (p.Area >= 1e-3) plan.Parts.Add(p);
                }
            }

            // Panels joined root to tip (Flyout builders cut a wing into many panels) hang on each other, inner to outer, as the
            // game's own wings do: each panel's first piece hangs on the last piece of the panel whose tip edge its root edge meets.
            OwnPart? First(int wi) => plan.Parts.Where(x => x.Wing == wi && x.Surface < 0).OrderBy(x => x.Key.Length).ThenBy(x => x.Key).FirstOrDefault();
            OwnPart? Last(int wi) => plan.Parts.Where(x => x.Wing == wi && x.Surface < 0).OrderByDescending(x => x.Key.Length).ThenByDescending(x => x.Key).FirstOrDefault();
            bool Near(double[] a, double[] b) => Vector3.Distance(V3(a), V3(b)) < 0.05f;
            for (int wi = 0; wi < design.Wings.Count; wi++)
            {
                var w = design.Wings[wi];
                var first = First(wi);
                if (first == null || first.Parent != null) continue;
                for (int wj = 0; wj < design.Wings.Count; wj++)
                {
                    if (wj == wi) continue;
                    var o = design.Wings[wj];
                    if (!(Near(w.RootLeading, o.TipLeading) && Near(w.RootTrailing, o.TipTrailing))) continue;
                    var last = Last(wj);
                    if (last == null) continue;
                    bool cycle = false;
                    for (var q = last; q != null; q = q.Parent) if (q.Wing == wi) { cycle = true; break; }
                    if (!cycle) first.Parent = last;
                    break;
                }
            }

            FindSwingRoots(plan, design);
            FindFoldRoots(plan, design);
            // A heavy piece never hangs on a light one (the strip a step in the wing's edge leaves): see PieceLinks.
            var links = PieceLinks.Steady(plan.Parts.Select(p => p.Parent == null ? -1 : plan.Parts.IndexOf(p.Parent)).ToList(), plan.Parts.Select(p => p.Area).ToList(),
                plan.Parts.Select(p => p.Surface < 0 && !p.Moving).ToList(), plan.Parts.Select(p => p.SwingRoot || p.FoldRoot).ToList());
            for (int i = 0; i < links.Length; i++) plan.Parts[i].Parent = links[i] < 0 ? null : plan.Parts[links[i]];

            // Weight: the app's estimate for the wings (kg per m2 of each kind), where each piece is.
            double hArea = plan.Parts.Where(p => !p.Vertical).Sum(p => p.Area), vArea = plan.Parts.Where(p => p.Vertical).Sum(p => p.Area);
            double hKg = flight.MassBreakdown.Where(i => i.Name == "Main wing" || i.Name == "Tail and other wings").Sum(i => i.Kg);
            double vKg = flight.MassBreakdown.Where(i => i.Name == "Fins").Sum(i => i.Kg);
            double hRho = hArea > 0 && hKg > 0 ? hKg / hArea : 32, vRho = vArea > 0 && vKg > 0 ? vKg / vArea : 26;
            foreach (var p in plan.Parts) p.Mass = Math.Max(2, p.Area * (p.Vertical ? vRho : hRho));
            // Never more than 60 % of the plane: the stock body parts carry the rest (engines, cockpit, gear, fuel tanks).
            double total = plan.Parts.Sum(p => p.Mass), cap = 0.6 * Math.Max(1, flight.EmptyMassKg);
            if (total > cap) foreach (var p in plan.Parts) p.Mass *= cap / total;
            foreach (var p in plan.Parts) { plan.Mass += p.Mass; plan.MassMoment += p.LiftPoint * (float)p.Mass; }

            // Tanks the player placed: one in a wing fills the piece of that wing round it, one in the body waits for the body parts.
            if (FuelTanks.Sum(design.Tanks) != null && flight.FuelMassKg > 0)
            {
                foreach (var t in design.Tanks.Where(t => t.Kg > 0))
                {
                    int wing = FuelTanks.WingOf(design, t); var at = V3(t.Position);
                    var piece = wing < 0 ? null : plan.Parts.Where(p => !p.Moving && !p.Vertical && p.Wing == wing).OrderBy(p => (p.Centroid - at).sqrMagnitude).FirstOrDefault();
                    if (piece != null) piece.FuelKg += t.Kg; else plan.BodyFuel.Add((at, t.Kg));
                }
                return plan;
            }
            // Fuel in the design's own tanks: the panels marked as tanks, else the main wing, by area (as FlightModel places it).
            var tankWings = new HashSet<int>(Enumerable.Range(0, design.Wings.Count).Where(i => design.Wings[i].FuelTank));
            var fuelParts = plan.Parts.Where(p => !p.Moving && !p.Vertical && (tankWings.Count > 0 ? tankWings.Contains(p.Wing) : p.Main)).ToList();
            double fuelArea = fuelParts.Sum(p => p.Area);
            if (fuelArea > 0 && flight.FuelMassKg > 0)
                foreach (var p in fuelParts) p.FuelKg = flight.FuelMassKg * p.Area / fuelArea;
            return plan;
        }

        /// <summary>
        /// How far the design moves against the stock plane so the whole plane balances where the design does. The stock body
        /// parts are made lighter by the weight of the design's own parts (all by the same factor, so their own balance point stays
        /// the stock plane's); the design's parts sit where the design has them, which moves the plane's balance point unless the
        /// design moves by (sum of m_i (p_i - cg)) / (M - m).
        /// </summary>
        private static Vector3 OwnOffsetCorrection(OwnPlan plan, FlightReport flight, Vector3 bodyShift, List<string> notes)
        {
            double m = flight.EmptyMassKg;
            if (!(m > 0) || !(plan.Mass > 0) || plan.Mass >= m) return Vector3.zero;
            var cg = V3(flight.CenterOfMass);
            // The stock body parts carry the rest of the weight, balanced where they balance (bodyShift: from the stock plane's
            // centre of gravity to theirs; the stock wings and tail no longer weigh anything).
            // The fuel in the design's own tanks moves with the design too (full tanks, as the design's balance point has them).
            var fuelMoment = plan.Parts.Aggregate(Vector3.zero, (acc, p) => acc + (p.LiftPoint - cg) * (float)p.FuelKg) + plan.BodyFuel.Aggregate(Vector3.zero, (acc, f) => acc + (f.At - cg) * (float)f.Kg);
            var d = bodyShift + (plan.MassMoment - cg * (float)plan.Mass + fuelMoment) / (float)(m - plan.Mass);
            d.x = 0;
            if (!Finite(d)) return Vector3.zero;
            notes.Add($"own airframe plan: {plan.Parts.Count} parts, {plan.Mass:0} kg, design moved {d.y:0.00} m up and {d.z:0.00} m forward against the stock plane");
            return d;
        }

        /// <summary>
        /// The stock parts that stop mattering on a plane with its own airframe: lifting parts (wings, tail, control surfaces,
        /// flaps) that carry no system (landing gear, engine, propeller, pilot, cockpit, weapons, radar, canopy). They keep their
        /// joints but weigh next to nothing and have no hit box: bullets hit the design's own wings where the design has them.
        /// </summary>
        internal static HashSet<AeroPart> DeadStockParts(GameObject prefab)
        {
            var root = prefab.GetComponent<AeroPart>();
            var stations = new HashSet<Transform>();
            var wm = prefab.GetComponentInChildren<WeaponManager>(true);
            if (wm?.hardpointSets != null)
                foreach (var set in wm.hardpointSets)
                    if (set?.hardpoints != null && set.weaponOptions != null && set.weaponOptions.Any(x => x != null))
                        foreach (var hp in set.hardpoints) if (hp?.transform != null) stations.Add(hp.transform);
            bool Hosts(AeroPart p)
            {
                foreach (var c in p.GetComponentsInChildren<Component>(true))
                {
                    if (c == null || c.GetComponentInParent<UnitPart>(true) != p) continue;
                    if (c is LandingGear || c is Turbojet || c is TurbineEngine || c is Turbofan || c is JetNozzle || c is ConstantSpeedProp || c is PropFan
                        || c is Pilot || c is Cockpit || c is WeaponManager || c is TargetDetector || c is Canopy || c is ControlsFilter || c is Autopilot
                        || c is Weapon || c is RadarJammer || c is LaserDesignator || c is TargetCam || c is FuelTank
                        || c is FlareEjector || c is PowerSupply || c is NavLights || c is VaporEffect || c is Airbrake)
                        return true;
                    if (c is Transform t && stations.Contains(t)) return true;
                }
                return false;
            }
            var controls = new HashSet<AeroPart>(prefab.GetComponentsInChildren<ControlSurface>(true).Select(c => c.attachedSurface as AeroPart).Where(x => x != null)!);
            var flaps = FlapParts(prefab);
            var dead = new HashSet<AeroPart>();
            foreach (var p in prefab.GetComponentsInChildren<AeroPart>(true))
            {
                if (p == null || p == root || Hosts(p)) continue;
                // Lifting parts: control surfaces, flaps, and parts lifting more than they drag (wings, tails, fins).
                if (controls.Contains(p) || flaps.Contains(p) || p.wingArea > 0.25f && p.wingArea > 4 * p.dragArea) dead.Add(p);
            }
            return dead;
        }

        /// <summary>The size of a part's own hit boxes, in its own space (the colliders of parts hanging on it not counted).</summary>
        private static Vector3 LocalBox(UnitPart p)
        {
            var b = new Bounds(); bool any = false;
            foreach (var c in p.GetComponentsInChildren<Collider>(true))
            {
                if (c == null || c.isTrigger || c.GetComponentInParent<UnitPart>(true) != p) continue;
                Bounds lb;
                switch (c)
                {
                    case BoxCollider box: lb = new Bounds(box.center, box.size); break;
                    case MeshCollider mc when mc.sharedMesh != null: lb = mc.sharedMesh.bounds; break;
                    case SphereCollider sp: lb = new Bounds(sp.center, Vector3.one * sp.radius * 2); break;
                    case CapsuleCollider cap: lb = new Bounds(cap.center, Vector3.one * Mathf.Max(cap.height, cap.radius * 2)); break;
                    default: continue;
                }
                for (int i = 0; i < 8; i++)
                {
                    var corner = lb.center + Vector3.Scale(lb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var q = p.transform.InverseTransformPoint(c.transform.TransformPoint(corner));
                    if (!any) { b = new Bounds(q, Vector3.zero); any = true; } else b.Encapsulate(q);
                }
            }
            return any ? b.size : Vector3.one;
        }

        /// <summary>From the stock plane's centre of gravity to its body parts' (the parts that keep their weight).</summary>
        internal static Vector3 BodyShift(GameObject prefab, HashSet<AeroPart> dead, Vector3 donorCg)
        {
            var root = prefab.transform;
            double total = 0; var sum = Vector3.zero;
            foreach (var p in prefab.GetComponentsInChildren<UnitPart>(true))
            {
                if (!(p.mass > 0) || p is AeroPart a && dead.Contains(a)) continue;
                sum += PartCentre(root, p) * p.mass; total += p.mass;
            }
            return total > 0 ? sum / (float)total - donorCg : Vector3.zero;
        }

        private static void BuildOwnAirframe(AircraftDefinition def, GameObject prefab, Aircraft aircraft, AircraftDesign design, FlightReport flight, OwnPlan plan,
                                             Func<double[], Vector3> toRoot, Vector3 cg, StockAeroSet? stockAero, Dictionary<string, Transform> movingPieces, List<string> notes)
        {
            var root = prefab.transform;
            var donorParams = _donorParams;
            var rootPart = prefab.GetComponent<AeroPart>();
            if (rootPart == null) throw new InvalidOperationException("the stock plane's root isn't a lifting part");
            if (plan.Parts.Count == 0) throw new InvalidOperationException("the design has no wings");
            var offset = toRoot(new double[3]);
            Vector3 R(Vector3 d) => d + offset;                         // design space -> root space
            Vector3 W(Vector3 d) => root.TransformPoint(R(d));          // design space -> world

            var donorParts = prefab.GetComponentsInChildren<AeroPart>(true).Where(p => p != null).ToList();
            float StockArea(AeroPart p) => stockAero != null && stockAero.Parts.TryGetValue(p, out var s) ? s.Area : p.wingArea;
            var stockControls = prefab.GetComponentsInChildren<ControlSurface>(true)
                .Where(c => c != null && c.attachedSurface is AeroPart && c.visibleMesh != null).ToList();
            var controlParts = new HashSet<AeroPart>(stockControls.Select(c => (AeroPart)c.attachedSurface));
            var wingTemplate = donorParts.Where(p => p != rootPart && !controlParts.Contains(p)).OrderByDescending(StockArea).FirstOrDefault() ?? rootPart;
            var surfaceTemplate = donorParts.Where(controlParts.Contains).OrderByDescending(StockArea).FirstOrDefault() ?? wingTemplate;
            var jointSound = (wingTemplate.joints ?? new PartJoint[0]).Where(j => j != null).Select(j => j.breakSound).FirstOrDefault(s => s != null);

            // Which way each control input turns the stock plane: the torque of its control surfaces per unit of input, as the
            // game makes it (a surface's lift frame turns about its visible mesh's x axis by input x range).
            var axes = new Dictionary<string, Vector3>();
            foreach (var axis in new[] { "pitch", "roll", "yaw" })
            {
                var sum = Vector3.zero;
                foreach (var cs in stockControls)
                {
                    if (cs.flap) continue;
                    float range = axis == "pitch" ? cs.pitchRange : axis == "roll" ? cs.rollRange : cs.yawRange;
                    if (Mathf.Abs(range) < 0.01f) continue;
                    var p = (AeroPart)cs.attachedSurface;
                    var lf = p.liftNormal != null ? p.liftNormal : p.transform;
                    var r = root.InverseTransformDirection(cs.visibleMesh.transform.right);
                    var u = root.InverseTransformDirection(lf.up);
                    var f = root.InverseTransformDirection(lf.forward);
                    float dAlpha = Vector3.Dot(Vector3.Cross(r, f), u);
                    sum += Mathf.Max(0.1f, StockArea(p)) * range * dAlpha * Vector3.Cross(PartCentre(root, p) - cg, u);
                }
                axes[axis] = sum.sqrMagnitude > 1e-8f ? sum.normalized : Vector3.zero;
            }

            Quaternion LiftFrame(Vector3 up)
            {
                var u = up.normalized;
                var f = Vector3.ProjectOnPlane(Vector3.forward, u);
                if (f.sqrMagnitude < 1e-4f) f = Vector3.ProjectOnPlane(Vector3.up, u);
                return root.rotation * Quaternion.LookRotation(f.normalized, u);
            }
            // A hinge frame: x along the hinge, y the surface's lift direction, z forward (z must point forward: the game reads
            // the angle of attack in this frame).
            Quaternion HingeFrame(Vector3 a, Vector3 b, Vector3 up)
            {
                var r = b - a;
                if (r.sqrMagnitude < 1e-6f) return LiftFrame(up);
                r.Normalize();
                var u = Vector3.ProjectOnPlane(up, r);
                if (u.sqrMagnitude < 1e-4f) return LiftFrame(up);
                u.Normalize();
                var f = Vector3.Cross(r, u);
                if (Vector3.Dot(f, Vector3.forward) < 0) f = -f;
                return root.rotation * Quaternion.LookRotation(f, u);
            }

            // Each wing gets an airfoil of its own (lift slope from its aspect ratio, stall from its thickness, induced drag),
            // so it lifts in the game as the app's flight model says (the stock airfoils are for the stock wings).
            var ps = def.aircraftParameters;
            var airfoilOf = new Dictionary<int, int>();
            var airfoilCurve = new Dictionary<int, AnimationCurve>();
            if (ps != null && ps != donorParams)
            {
                var list = (ps.airfoils ?? new Airfoil[0]).ToList();
                foreach (var g in plan.Parts.Where(p => p.Group >= 0 && p.LiftSlope > 0).GroupBy(p => p.Group))
                {
                    double area = g.Sum(p => p.Area);
                    double t = g.Sum(p => p.ThicknessRatio * p.Area) / Math.Max(1e-6, area);
                    var first = g.First();
                    var foil = OwnAirfoil($"OpenPlane {design.Name} wing {g.Key}", first.LiftSlope, Math.Max(0.5, first.AspectRatio), t,
                        g.Sum(p => (p.Section?.ZeroLiftAngle() ?? 0) * p.Area) / Math.Max(1e-6, area), g.Sum(p => (p.Section?.MoreLift() ?? 0) * p.Area) / Math.Max(1e-6, area));
                    airfoilOf[g.Key] = list.Count;
                    airfoilCurve[g.Key] = foil.liftCoef;
                    list.Add(foil);
                }
                ps.airfoils = list.ToArray();
            }

            // A piece that hangs on no piece of its own is jointed to the nearest stock part heavy enough to hold it (the tail to
            // the rear body, not to the nose): short joints from heavy enough parts are what keeps the game's joints steady.
            var flapParts = FlapParts(prefab);
            // Never a stock part that goes dead (it weighs next to nothing: the Wren's tail on the stock tailplane flipped it at spawn).
            var holders = donorParts.Where(p => p.mass > 0 && !controlParts.Contains(p) && !flapParts.Contains(p) && !plan.Dead.Contains(p)).ToList();
            bool UnderPart(OwnPart x, OwnPart top) { for (var q = x; q != null; q = q.Parent) if (q == top) return true; return false; }
            AeroPart Holder(OwnPart op)
            {
                double hanging = plan.Parts.Where(x => UnderPart(x, op)).Sum(x => x.Mass);
                var at = R(op.Origin);
                return holders.Where(p => p.mass >= 0.3 * hanging).OrderBy(p => (PartCentre(root, p) - at).sqrMagnitude).FirstOrDefault() ?? rootPart;
            }

            var created = new List<GameObject>();
            var built = new List<OwnPart>();
            var controlLog = new List<string>();
            try
            {
                int Depth(OwnPart x) { int d = 0; for (var q = x.Parent; q != null; q = q.Parent) d++; return d; }
                foreach (var op in plan.Parts.OrderBy(Depth))
                {
                    var parentPart = op.Parent?.Part != null ? op.Parent.Part : Holder(op);
                    var template = op.Surface >= 0 ? surfaceTemplate : wingTemplate;
                    var go = new GameObject("OpenPlane " + op.Name);
                    created.Add(go);
                    go.layer = template.gameObject.layer;
                    go.transform.SetParent(parentPart.transform, false);
                    go.transform.SetPositionAndRotation(W(op.Origin), op.Surface >= 0 ? HingeFrame(op.HingeA, op.HingeB, op.Up) : LiftFrame(op.Up));

                    // Hit boxes: each piece's own planform as a slab of its thickness, on the part itself (bullets and blasts find
                    // the part through the collider's own object).
                    foreach (var q in op.Quads)
                    {
                        if (QuadAreaCentroid(q).area < 1e-3) continue;
                        var mc = go.AddComponent<MeshCollider>();
                        mc.sharedMesh = SlabMesh(q.Select(W).ToArray(), root.TransformDirection(op.Up), op.Thickness, go.transform);
                        mc.convex = true;
                    }

                    var ap = go.AddComponent<AeroPart>();
                    CopyDamage(template, ap);
                    ap.parentUnit = aircraft;
                    ap.mass = (float)op.Mass;
                    ap.wingArea = (float)op.LiftArea;
                    ap.dragArea = 0;
                    ap.streamlining = 0;
                    ap.airfoil = airfoilOf.TryGetValue(op.Group, out var foilIndex) ? foilIndex : wingTemplate.airfoil;
                    ap.buoyancy = wingTemplate.buoyancy;
                    ap.airflowChanneling = 0;
                    ap.joints = new[] { new PartJoint { connectedPart = parentPart, solverIterations = FixedJointSteps, breakSound = jointSound } };
                    if (op.SwingRoot)
                    {
                        // A swing wing hangs on its hinge alone (FitSwingWings).
                        var pivot = V3(design.Wings[op.Wing].Swing!.Pivot);
                        ap.joints = new PartJoint[0];
                        op.SwingHolder = parentPart;
                        op.SwingAnchor = SwingMount(parentPart, root, W(new Vector3(pivot.x, op.Origin.y, pivot.z)), pivot.x >= 0);
                    }

                    if (op.FoldRoot)
                    {
                        // So does a folding wing's outer part (FitFoldingWings).
                        ap.joints = new PartJoint[0];
                        op.SwingHolder = parentPart;
                        op.SwingAnchor = FoldMount(parentPart, root, design.Wings[op.Wing], W);
                    }

                    // Its lift frame: the part itself, or the hinge a control turns (two nested hinges for a flap that also
                    // takes the controls, a flaperon: each control surface turns its own). A tail in the main wing's downwash
                    // has a frame of its own in between, which the runtime helper turns down by the downwash angle.
                    Transform lift = go.transform;
                    if (op.Efficiency < 0.99 && !op.Vertical && airfoilCurve.Count > 0)
                    {
                        var dw = new GameObject("downwash").transform;
                        dw.SetParent(go.transform, false);
                        op.Downwash = dw;
                        lift = dw;
                    }
                    if (op.Moving)
                    {
                        var hinge = new GameObject("hinge").transform;
                        hinge.SetParent(lift, false);
                        op.Hinge = hinge;
                        bool flaps = op.Gains.ContainsKey("flaps"), other = op.Gains.Keys.Any(k => k != "flaps");
                        // A slat droops the other way to a flap. The game's flap travel only works with a positive range (with a
                        // negative one the Lanner's slats flicked between up and down every physics step), so its hinge turns the
                        // other way round instead, and a frame inside turns back for the lift.
                        bool slat = flaps && op.Leading;
                        hinge.SetPositionAndRotation(W((op.HingeA + op.HingeB) / 2), HingeFrame(op.HingeA, op.HingeB, op.Up) * (slat ? Quaternion.Euler(0, 180, 0) : Quaternion.identity));
                        lift = hinge;
                        if (slat)
                        {
                            var back = new GameObject("hinge (slat)").transform;
                            back.SetParent(hinge, false);
                            back.localRotation = Quaternion.Euler(0, 180, 0);
                            lift = back;
                        }
                        if (flaps)
                            controlLog.Add(AddOwnControl(go, ap, hinge, op, true, axes, root, R(op.LiftPoint), cg));
                        if (other)
                        {
                            if (flaps)
                            {
                                var inner = new GameObject("hinge (controls)").transform;
                                inner.SetParent(hinge, false);
                                op.Hinge2 = inner;
                                lift = inner;
                            }
                            controlLog.Add(AddOwnControl(go, ap, lift, op, false, axes, root, R(op.LiftPoint), cg));
                        }
                    }
                    ap.liftNormal = lift;
                    // The game puts a part's lift at its centre of mass plus this offset; the runtime helper pins the centre of mass
                    // to the part's pivot, its lift point.
                    ap.centerOfLift = Vector3.zero;
                    // The same point for the game itself, which since 0.35 makes the bodies anew each time a plane goes from its
                    // simple to its full physics (and balances the whole plane by these markers in simple physics).
                    MarkCentre(ap, W(op.LiftPoint));
                    op.Part = ap;
                    op.Lift = lift;
                    built.Add(op);
                }

                HangStores(prefab, plan, built, donorParts, offset, notes);

                // Joints strong enough, with margin: each carries its own piece and everything hanging on it. A piece's air load
                // is the larger of its share of the lift at the g limit and what it makes at top speed (a moving surface fully
                // deflected: 0.8 of its lifting area's dynamic pressure; a fixed piece 0.3); plus its own weight at the g limit;
                // times 3. (Sized by share alone, the Kite's and Heron's ailerons tore off at 200 m/s.)
                float n = Mathf.Max(6f, (float)design.Handling.GLimit, def.aircraftParameters != null ? def.aircraftParameters.aircraftGLimit : 0f);
                double weight = Math.Max(flight.GrossMassKg, def.mass) * 9.81;
                double liftArea = built.Where(p => !p.Vertical).Sum(p => p.LiftArea);
                if (!(liftArea > 0)) liftArea = built.Sum(p => p.LiftArea);
                double vmax = def.aircraftInfo != null && def.aircraftInfo.maxSpeed > 0 ? def.aircraftInfo.maxSpeed / 3.6 : 300;
                double qmax = 0.5 * 1.225 * Math.Pow(Math.Max(120, Math.Min(340, vmax)), 2);
                double Load(OwnPart p) => 3 * (Math.Max(p.Vertical ? 0 : n * weight * p.LiftArea / liftArea, qmax * p.LiftArea * (p.Moving ? 0.8 : 0.3)) + n * 9.81 * (p.Mass + p.FuelKg + p.StoresKg));
                bool Under(OwnPart x, OwnPart top) { for (var q = x; q != null; q = q.Parent) if (q == top) return true; return false; }
                var held = new HashSet<string>();
                foreach (var op in built)
                {
                    var origin = op.Part!.transform.position;
                    double force = 0, torque = 0;
                    foreach (var q in built.Where(x => Under(x, op)))
                    {
                        double l = Load(q);
                        force += l;
                        torque += l * Math.Max(0.3, (W(q.LiftPoint) - origin).magnitude);
                    }
                    // A wing with a number of its own breaks there: what its joints feel is the lift less the wing's own weight, with a tenth for the jolts.
                    if (!op.Moving && WingStrength.Clean(design.Wings[op.Wing].HoldsG) is double holds)
                    {
                        force = 0; torque = 0;
                        foreach (var q in built.Where(x => Under(x, op)))
                        {
                            double lift = holds * weight * q.LiftArea / liftArea, l = 1.1 * Math.Max(0.3 * lift, lift - holds * 9.81 * (q.Mass + q.FuelKg + q.StoresKg));
                            force += l; torque += l * Math.Max(0.3, (W(q.LiftPoint) - origin).magnitude);
                        }
                        held.Add($"{design.Wings[op.Wing].Name} {holds:0.#} g");
                    }
                    op.JointForce = force; op.JointTorque = torque;
                    if (op.SwingRoot || op.FoldRoot) continue;
                    var j = op.Part.joints[0];
                    // The game multiplies both by 10 when it makes the joint (AeroPart.CreateJoints).
                    j.breakForce = (float)(force / 10);
                    j.breakTorque = (float)(torque / 10);
                }
                if (held.Count > 0) notes.Add("wings that break: " + string.Join(", ", held));
            }
            catch
            {
                // Nothing half-built stays: the plane flies on the stock airframe as OpenPlane 0.1 set it up.
                foreach (var go in created) if (go != null) Object.DestroyImmediate(go);
                throw;
            }

            // The stock wings, tail and control surfaces weigh next to nothing and have no hit box now; the stock body parts give up
            // the weight the design's parts carry (all by the same factor, so they balance where they did); no stock part lifts.
            var dead = plan.Dead;
            var bodyParts = donorParts.Where(p => !dead.Contains(p)).ToList();
            // Each stock part's centre of mass and size before its hit boxes change: the runtime helper keeps its centre of mass
            // and gives it the inertia of that box (a part with no hit box left would get a tiny default inertia and shake).
            var touched = donorParts.ToList();
            var touchedCom = touched.Select(p => p.transform.InverseTransformPoint(PartCentreWorld(p))).ToArray();
            var touchedBox = touched.Select(LocalBox).ToArray();
            for (int i = 0; i < touched.Count; i++) MarkCentre(touched[i], touched[i].transform.TransformPoint(touchedCom[i]));
            float donorSum = donorParts.Sum(p => Mathf.Max(0, p.mass));
            float own = (float)built.Sum(p => p.Mass);
            float bodySum = bodyParts.Sum(p => Mathf.Max(0, p.mass));
            const float deadKg = 1f;
            float k = bodySum > 0 && donorSum - own - dead.Count * deadKg > 0 ? (donorSum - own - dead.Count * deadKg) / bodySum : 1f;
            foreach (var p in bodyParts) p.mass *= k;
            foreach (var p in dead) p.mass = deadKg;
            foreach (var g in prefab.GetComponentsInChildren<LandingGear>(true)) g.mass *= k;
            foreach (var rb in prefab.GetComponentsInChildren<Rigidbody>(true)) rb.mass *= k;
            // No stock hit box stays where the design has its own shape: every stock part's colliders go (except the landing
            // gear's, the pilots', the canopies' and triggers); the design's wing slabs and body slices are the plane's hit boxes
            // and what touches the ground. (Stock wings kept for their fuel tanks or stations still caught the rounds meant for
            // the design's wings.)
            int deadColliders = 0;
            foreach (var p in donorParts)
                foreach (var c in p.GetComponentsInChildren<Collider>(true))
                    if (c != null && c.enabled && !c.isTrigger && c.GetComponentInParent<UnitPart>(true) == p && c.GetComponentInParent<LandingGear>(true) == null
                        && c.GetComponentInParent<Pilot>(true) == null && c.GetComponentInParent<Canopy>(true) == null)
                    { c.enabled = false; deadColliders++; }
            // The stock wings' drag goes with their lift. The game's drag is the parts' drag areas plus each wing's area times its
            // airfoil's drag coefficient; the stock airfoils carry much more drag at no lift than the design's own wings (the
            // Lanner, on its own wings, ran away to 535 m/s at full throttle near the ground, against the stock plane's 380). The
            // stock body parts make up the difference, so the plane keeps the drag it had (the app's estimate, set earlier).
            float Cd0(AeroPart a)
            {
                var foils = ps?.airfoils;
                return foils != null && a.airfoil >= 0 && a.airfoil < foils.Length && foils[a.airfoil]?.dragCoef != null
                    ? Mathf.Max(0, foils[a.airfoil].dragCoef.Evaluate(0)) : 0f;
            }
            // The game counts a square metre of drag area as half a square metre of wing times its drag coefficient.
            float Body(AeroPart p) => 0.5f * Mathf.Max(0, p.dragArea);
            float dragBefore = donorParts.Sum(p => Body(p) + Mathf.Max(0, p.wingArea) * Cd0(p));
            float stockLift = 0;
            foreach (var p in donorParts) { stockLift += Mathf.Max(0, p.wingArea); p.wingArea = 0; }
            float ownDrag = built.Where(b => b.Part != null).Sum(b => Mathf.Max(0, b.Part!.wingArea) * Cd0(b.Part!) + Body(b.Part!));
            float bodyDrag = donorParts.Sum(Body);
            if (bodyDrag > 0.01f && dragBefore > ownDrag + bodyDrag)
            {
                float f = Mathf.Min(6f, (dragBefore - ownDrag) / bodyDrag);
                // A leg that comes down sets its part's drag to a figure of its own: it keeps adding what it added.
                foreach (var g in prefab.GetComponentsInChildren<LandingGear>(true))
                    if (g.attachedPart is AeroPart on && donorParts.Contains(on)) PlaneSystems.Set(g, "extendedDrag", (float)PlaneSystems.Get(g, "extendedDrag")! + on.dragArea * (f - 1f));
                foreach (var p in donorParts) p.dragArea *= f;
                notes.Add($"own airframe drag: body drag x{f:0.00} to keep the plane's {dragBefore:0.00} m2 (own wings {ownDrag:0.00} m2)");
            }
            // The stock joints now carry the design's wings and tail as well: three times as strong.
            foreach (var p in donorParts)
                foreach (var j in p.joints ?? new PartJoint[0])
                    if (j != null) { j.breakForce *= 3; j.breakTorque *= 3; }
            foreach (var h in prefab.GetComponentsInChildren<HighLiftDevice>(true)) h.deployedArea = 0;

            // The drawn control surfaces turn with their own hinges now (not with the stock surfaces): each rides on its part
            // and copies its hinges' turn (not the downwash frame's, which is only aerodynamics).
            int linked = 0, splitDrawn = 0;
            foreach (var op in built.Where(o => o.Moving))
                if (movingPieces.TryGetValue(op.Key, out var pivot) && pivot != null)
                {
                    foreach (var f in pivot.GetComponents<SurfaceFollower>()) Object.DestroyImmediate(f);
                    var partT = op.Part!.transform;
                    pivot.SetParent(partT, true);
                    if (op.Hinge != null)
                    {
                        var follow = pivot.gameObject.AddComponent<SurfaceFollower>();
                        follow.Stock = op.Hinge;
                        follow.StockRest = op.Hinge.localRotation;
                        follow.Stock2 = op.Hinge2;
                        follow.Stock2Rest = op.Hinge2 != null ? op.Hinge2.localRotation : Quaternion.identity;
                        follow.Axis = Quaternion.Inverse(partT.rotation) * op.Hinge.right;
                        follow.Sign = 1f;
                    }
                    if (op.Split && op.Control != null && op.Control.maxSplit > 0 && SplitHalves(pivot, op.Hinge != null ? op.Hinge.right : pivot.right, op.Control)) splitDrawn++;
                    linked++;
                }
            // Without its halves the game leaves a split surface out of the plane: no yaw, no braking. Never pass over that quietly.
            foreach (var op in built.Where(o => o.Control != null && o.Control.maxSplit > 0 && (o.Control.splitUpper == null || o.Control.splitLower == null)))
            {
                op.Control!.maxSplit = 0;
                notes.Add($"split rudder {op.Name} has no halves: it doesn't work");
                Plugin.Log.LogWarning($"{design.Name}: the split rudder {op.Name} could not be split, so it can't yaw the plane.");
            }

            // The fuel goes into the design's own tanks: each fuel piece gets a tank (leaks and fires as the stock tanks do), the stock
            // tanks are emptied. The plane then balances where the design does, full or nearly empty.
            var stockTanks = prefab.GetComponentsInChildren<FuelTank>(true).Where(t => t != null).ToList();
            double stockFuel = stockTanks.Sum(t => (double)Mathf.Max(0, t.fuelCapacity));
            var bodyFuel = new Dictionary<AeroPart, double>();
            foreach (var (at, kg) in plan.BodyFuel)
            {
                // Between the two body parts in front of and behind it, so that it weighs where the design has it.
                var here = W(at); float Along(AeroPart p) => root.InverseTransformPoint(PartCentreWorld(p)).z; float z = root.InverseTransformPoint(here).z;
                var ahead = bodyParts.Where(p => Along(p) >= z).OrderBy(Along).FirstOrDefault(); var behind = bodyParts.Where(p => Along(p) < z).OrderByDescending(Along).FirstOrDefault();
                void Give(AeroPart? p, double much) { if (p != null && much > 0.5) bodyFuel[p] = (bodyFuel.TryGetValue(p, out var had) ? had : 0) + much; }
                if (ahead == null || behind == null) { Give(ahead ?? behind, kg); continue; }
                double share = Mathf.Clamp01((z - Along(behind)) / Mathf.Max(0.01f, Along(ahead) - Along(behind)));
                Give(ahead, kg * share); Give(behind, kg * (1 - share));
            }
            double ownFuel = built.Sum(b => b.FuelKg) + bodyFuel.Values.Sum();
            int tanks = 0;
            if (stockTanks.Count > 0 && stockFuel > 0 && ownFuel > 0)
            {
                var template = stockTanks.OrderByDescending(t => t.fuelCapacity).First();
                foreach (var t in stockTanks) t.fuelCapacity = 0;
                foreach (var (part, kg) in built.Where(x => x.FuelKg > 0).Select(b => (b.Part!, b.FuelKg)).Concat(bodyFuel.Select(p => (p.Key, p.Value))))
                {
                    // One tank a part: the game tells its tanks apart by the part they are in.
                    var t = part.GetComponent<FuelTank>(); if (t != null) { t.fuelCapacity = (float)(stockFuel * kg / ownFuel); tanks++; continue; }
                    t = part.gameObject.AddComponent<FuelTank>();
                    t.fuelCapacity = (float)(stockFuel * kg / ownFuel);
                    t.part = part;
                    t.connectedTanks = new FuelTank[0];
                    t.leakThreshold = template.leakThreshold; t.leakPerHP = template.leakPerHP; t.maxLeakRate = template.maxLeakRate;
                    t.ruptureGMin = template.ruptureGMin; t.ruptureGMax = template.ruptureGMax;
                    t.ignitionGMin = template.ignitionGMin; t.ignitionGMax = template.ignitionGMax;
                    t.ignitionPierceMin = template.ignitionPierceMin; t.ignitionPierceMax = template.ignitionPierceMax;
                    t.ignitionBlastMin = template.ignitionBlastMin; t.ignitionBlastMax = template.ignitionBlastMax;
                    t.fireIntensity = template.fireIntensity; t.leakEffect = template.leakEffect; t.fireEffect = template.fireEffect; t.fireball = template.fireball;
                    tanks++;
                }
            }

            // Each wing piece is drawn on its own part, so a piece that breaks off takes its looks with it.
            int drawnPieces = 0;
            if (_drawn != null && _drawn.Visual != null && _drawn.Materials != null)
            {
                foreach (var b in built.Where(x => !x.Moving))
                {
                    List<MeshData>? cover = null;
                    if (DesignVisuals.WearsModel(b.Wing))
                    {
                        var row = built.Where(x => !x.Moving && x.Wing == b.Wing).ToList(); var w = design.Wings[b.Wing];
                        cover = DesignVisuals.CoverPieces(b.Wing, row.IndexOf(b), row.Count, (V3(w.RootLeading) + V3(w.RootTrailing)) / 2, (V3(w.TipLeading) + V3(w.TipTrailing)) / 2);
                    }
                    var g = cover != null ? DesignVisuals.CoverGroup(cover, $"{design.Name} {b.Name} (OpenPlane)")
                        : DesignVisuals.WingPieces(b.Wing, b.Quads.Zip(b.QuadKeys, (q, key) => (q, key)), $"{design.Name} {b.Name} (OpenPlane)");
                    if (g.Mesh == null) continue;
                    var go = new GameObject("OpenPlane drawn " + b.Name);
                    go.transform.SetParent(_drawn.Visual, false);
                    go.AddComponent<MeshFilter>().sharedMesh = g.Mesh;
                    var mr = go.AddComponent<MeshRenderer>();
                    mr.sharedMaterials = g.Keys.Select(key => _drawn.Materials.For(design, key, _drawn.StockLivery, false)).ToArray();
                    go.transform.SetParent(b.Part!.transform, true);
                    if (_drawn.Skin != null && mr.sharedMaterials.All(m => m == _drawn.Skin)) b.Part.damageMaterial.renderers.Add(mr);
                    if (_drawn.Paint != null)
                    {
                        var painted = cover != null ? PaintOn(cover, Vector3.zero) : PaintOn(DesignVisuals.WingPiecePaint(design.Wings[b.Wing], b.Wing, b.Quads), Vector3.zero);
                        foreach (var layer in PaintLayers(b.Name, painted, _drawn.Visual, _drawn.Paint, _drawn.PaintLines, true)) layer.transform.SetParent(b.Part.transform, true);
                    }
                    drawnPieces++;
                }
                if (drawnPieces > 0) foreach (var r in _drawn.Wings) if (r != null) r.enabled = false;
                // Decals on a wing, tail or fin piece ride on that piece (they break off with it); the rest stay on the body.
                int decalsOn = 0;
                foreach (var t in _drawn.Visual.Cast<Transform>().ToList())
                {
                    if (!t.name.StartsWith("OpenPlane Decal ", StringComparison.Ordinal)) continue;
                    var mesh = t.GetComponent<MeshFilter>()?.sharedMesh;
                    if (mesh == null) continue;
                    var c = mesh.bounds.center;   // design space: the decal's mesh is built there, under the visual's offset
                    var piece = built.FirstOrDefault(b => !b.Moving && b.Part != null && b.Quads.Any(q => OnQuad(q, b.Up, c, 0.4f)));
                    if (piece == null) continue;
                    t.SetParent(piece.Part!.transform, true);
                    decalsOn++;
                }
                if (decalsOn > 0) notes.Add($"own airframe: {decalsOn} decals ride on their wing pieces");
            }

            RideOnWings(prefab, built, offset, notes);

            // The design's body gets hit boxes of its own: slices along its length, each on the nearest stock body part (hits near
            // the cockpit damage the cockpit's part, near the engines the engines'). Stock body hit boxes that stick out of the
            // design's shape go.
            int slices = BodyHitBoxes(root, offset, bodyParts);

            var rt = prefab.GetComponent<OwnAirframeRuntime>() ?? prefab.AddComponent<OwnAirframeRuntime>();
            rt.BodyParts = touched.ToArray();
            rt.BodyCom = touchedCom;
            rt.BodyBox = touchedBox;
            rt.Parts = built.Select(b => b.Part!).ToArray();
            rt.LocalCom = built.Select(b => b.Part!.transform.InverseTransformPoint(W(b.LiftPoint))).ToArray();
            // Downwash: the main wing's lift coefficient (from its airfoil at its angle of attack) turns the tails' frames down
            // by 2 CL / (pi AR), reaching the tail after the air has flown from the wing to it.
            var mainParts = built.Where(b => b.Main && b.Surface < 0 && !b.Moving && airfoilCurve.ContainsKey(b.Group)).ToList();
            var tails = built.Where(b => b.Downwash != null).ToList();
            if (mainParts.Count > 0 && tails.Count > 0)
            {
                rt.MainWing = mainParts.Select(b => b.Part!).ToArray();
                rt.MainLift = airfoilCurve[mainParts[0].Group];
                rt.MainAspectRatio = (float)Math.Max(1, flight.MainAspectRatio > 0 ? flight.MainAspectRatio : mainParts[0].AspectRatio);
                rt.Tails = tails.Select(b => b.Downwash!).ToArray();
                rt.TailVertical = tails.Select(b => Mathf.Abs(b.Up.y)).ToArray();
                float mainZ = (float)(mainParts.Sum(b => b.LiftPoint.z * b.Area) / mainParts.Sum(b => b.Area));
                float tailZ = (float)(tails.Sum(b => b.LiftPoint.z * b.Area) / tails.Sum(b => b.Area));
                rt.TailArm = Mathf.Max(0.5f, mainZ - tailZ);
            }
            OwnAirframe.Add(def);
            // Its outline for the hangars: how far out its wings and fins reach at each height.
            var outline = new Dictionary<int, (float half, float h)>();
            foreach (var b in built)
                foreach (var q in b.Quads)
                    foreach (var c in q)
                    {
                        var r = R(c);
                        float h = r.y;
                        int band = Mathf.RoundToInt(h / 0.25f);
                        if (!outline.TryGetValue(band, out var o) || Mathf.Abs(r.x) > o.half) outline[band] = (Mathf.Abs(r.x), h);
                    }
            Outline[def] = outline.Values.OrderBy(o => o.h).ToList();
            try { NormalizeControlPower(def, prefab, built, R, airfoilCurve, notes); }
            catch (Exception e) { notes.Add("control tuning FAILED: " + e.Message); Plugin.Log.LogWarning($"PlaneBuilder control tuning: {e}"); }

            FitSwingWings(def, prefab, aircraft, design, flight, built, W, jointSound, notes);
            FitFoldingWings(prefab, design, built, W, jointSound, notes);

            notes.Add($"own fuel: {stockFuel:0} kg in {tanks} tanks of its own (the {stockTanks.Count} stock tanks emptied)");
            notes.Add($"own airframe structure: {dead.Count} stock lifting parts dead, {deadColliders} stock hit boxes off, {bodyParts.Count} body parts x{k:0.00}, " +
                      $"{drawnPieces} wing pieces drawn on their parts, {slices} body hit boxes");
            notes.Add($"own airframe: {airfoilOf.Count} own airfoils, {tails.Count} tail pieces in downwash (main aspect ratio {rt.MainAspectRatio:0.0}, arm {rt.TailArm:0.0} m); {built.Count} parts ({built.Sum(b => b.Area):0.0} m2, {own:0} kg; stock lift {stockLift:0.0} m2 switched off, stock parts x{k:0.00}), " +
                      $"{linked} drawn surfaces on their hinges ({splitDrawn} split), templates {wingTemplate.name}/{surfaceTemplate.name} (airfoil {wingTemplate.airfoil}), " +
                      $"stock axes pitch {Fmt(axes["pitch"])} roll {Fmt(axes["roll"])} yaw {Fmt(axes["yaw"])}; controls [{string.Join("; ", controlLog.Where(s => s.Length > 0))}]");
            foreach (var b in built)
                Plugin.Log.LogInfo($"  {design.Name} part {b.Name}: {b.Area:0.00} m2, {b.Mass:0} kg, wing {b.Group}{(b.Main ? " main" : "")} AR {b.AspectRatio:0.0} slope {b.LiftSlope:0.00}/rad{(b.Downwash != null ? " in downwash" : "")}, lifts with {b.LiftArea:0.00} m2 at {Fmt(R(b.LiftPoint))}, pivot {Fmt(R(b.Origin))}, " +
                                   $"joint {b.JointForce / 1000:0} kN / {b.JointTorque / 1000:0} kNm to {(b.SwingRoot || b.FoldRoot ? b.SwingHolder!.name + (b.FoldRoot ? " (fold)" : " (swing)") : b.Part!.joints[0].connectedPart.name)}");
            Change($"It flies on its own wings, tail and control surfaces (OpenPlane 0.2 preview): {built.Count} parts, each with its own lift, weight, hit box and joint; the {_donorName} only lends its body and systems.");
        }

        /// <summary>
        /// Weapon stations under the design's wings hang on the wing piece above them: they bend, sweep and break off with it.
        /// Any other station the weapons step left on a stock part that is dead now goes to the nearest live body part (on a dead
        /// part, 1 kg and without hit boxes, the store floated off the wing and one fell off the OP-1 Wren).
        /// </summary>
        private static void HangStores(GameObject prefab, OwnPlan plan, List<OwnPart> built, List<AeroPart> donorParts, Vector3 offset, List<string> notes)
        {
            var root = prefab.transform;
            var live = donorParts.Where(p => p != null && !plan.Dead.Contains(p)).ToList();
            int onWing = 0, toBody = 0;
            // The stations are plain data in the weapon manager's sets, not components: they can't be searched for in the prefab.
            foreach (var set in prefab.GetComponentInChildren<WeaponManager>(true)?.hardpointSets ?? new HardpointSet[0])
            {
                if (set?.hardpoints == null) continue;
                var options = set.weaponOptions?.Where(m => m != null).ToList() ?? new List<WeaponMount>();
                bool hook = options.Count > 0 && options.All(m => m.tailHook);
                double kg = options.Select(m => (double)Mathf.Max(m.mass, m.emptyMass + (m.info != null ? m.info.massPerRound * m.ammo : 0f))).DefaultIfEmpty(0).Max();
                foreach (var hp in set.hardpoints)
                {
                    if (hp?.transform == null) continue;
                    var at = root.InverseTransformPoint(hp.transform.position) - offset;   // design space
                    bool bay = hp.bayDoors != null && hp.bayDoors.Length > 0;
                    var wing = bay || hook || options.Count == 0 ? null
                        : built.Where(b => b.Part != null && !b.Moving && !b.Vertical && b.Quads.Any(q => OnQuad(q, b.Up, at, 1.2f)))
                               .OrderBy(b => (b.Centroid - at).sqrMagnitude).FirstOrDefault();
                    UnitPart? target = wing?.Part;
                    if (target == null)
                    {
                        if (!(hp.part is AeroPart on && plan.Dead.Contains(on))) continue;
                        target = live.OrderBy(p => (PartCentre(root, p) - offset - at).sqrMagnitude).FirstOrDefault();
                        if (target == null) continue;
                        toBody++;
                    }
                    else { wing!.StoresKg += Math.Min(kg, 5000); onWing++; }
                    foreach (var r in PylonRenderers(hp))
                        if (!r.transform.IsChildOf(hp.transform) && r.GetComponent<UnitPart>() == null) r.transform.SetParent(target.transform, true);
                    hp.part = target;
                    hp.transform.SetParent(target.transform, true);
                }
            }
            if (onWing + toBody > 0) notes.Add($"own airframe: {onWing} weapon stations hang on their wing pieces, {toBody} moved off dead stock parts onto the body");
        }

        /// <summary>
        /// A wing's airfoil as the game reads it (lift and drag coefficient against the angle of attack in radians, -pi to pi;
        /// the game's angle is negative when the wing lifts, and lift has the coefficient's sign). Attached flow: lift slope from
        /// the whole wing's aspect ratio (Helmbold), easing into a stall at a lift coefficient set by thickness (thin wings stall
        /// earlier); past the stall it falls to about three quarters and then follows a flat plate. Drag: skin and form drag from
        /// thickness plus induced drag CL^2 / (pi e AR); a flat plate's drag once stalled. A cambered wing lifts nothing at
        /// <paramref name="zeroLift"/> (radians, below zero) and lifts more before it stalls, upside down less.
        /// </summary>
        private static Airfoil OwnAirfoil(string name, double liftSlope, double aspectRatio, double thickness, double zeroLift = 0, double moreLift = 0)
        {
            double a0 = Math.Max(1.5, Math.Min(2 * Math.PI, liftSlope));
            double clMax = Math.Max(0.85, Math.Min(1.5, 0.75 + 4.5 * thickness));
            // Short, broad wings (aspect ratio under 4: deltas, strakes) stall later and higher, on their vortex lift.
            clMax = Math.Min(1.6, clMax * (1 + 0.15 * Math.Max(0, 4 - aspectRatio)));
            double clUp = Math.Max(0.5, clMax + moreLift), clDown = Math.Max(0.4, clMax - Math.Max(0, moreLift) * 0.5 + Math.Min(0, moreLift));
            if (zeroLift > 0) (clUp, clDown) = (clDown, clUp);
            double cd0 = 0.006 + 0.04 * Math.Max(0, Math.Min(0.3, thickness));
            double k = 1 / (Math.PI * 0.8 * aspectRatio);
            double Flat(double x) => 1.05 * Math.Sin(2 * x);
            // Its own angle: from where it stops lifting (the game's angle is negative when the wing lifts).
            double From(double x) => Math.Abs(x) > Math.PI / 2 ? x : x + zeroLift * Math.Cos(x);
            double Cl(double x)
            {
                x = From(x);
                double clMax = x < 0 ? clUp : clDown, stall = clMax / a0;
                double ax = Math.Abs(x), s = Math.Sign(x), v;
                double knee = 0.8 * stall;
                if (ax <= knee) v = a0 * ax;
                else if (ax <= stall)
                {
                    // A smooth bend from the straight line at 80 % of the stall angle to CLmax, level at the stall angle.
                    double u = (ax - knee) / (stall - knee);
                    double y0 = a0 * knee, m0 = a0 * (stall - knee);
                    v = y0 + m0 * u + (3 * (clMax - y0) - 2 * m0) * u * u + (m0 - 2 * (clMax - y0)) * u * u * u;
                }
                else if (ax <= stall + 0.1) v = clMax - 0.25 * clMax * (ax - stall) / 0.1;
                else
                {
                    double fade = Math.Max(0, 1 - (ax - stall - 0.1) / 0.3);
                    v = Flat(ax) + (0.75 * clMax - Flat(stall + 0.1)) * fade;
                }
                return s * v;
            }
            double Cd(double x)
            {
                double own = From(x), ax = Math.Abs(own), clMax = own < 0 ? clUp : clDown, stall = clMax / a0;
                double cl = ax <= stall ? Cl(x) : clMax;
                double attached = cd0 + k * cl * cl;
                double plate = cd0 + 1.25 * Math.Pow(Math.Sin(ax), 2);
                return ax <= stall ? attached : Math.Max(attached + (ax - stall) * 0.5, plate);
            }
            AnimationCurve Curve(Func<double, double> f)
            {
                var keys = new List<Keyframe>();
                for (int deg = -180; deg <= 180; deg++)
                {
                    double x = deg * Math.PI / 180, h = 0.25 * Math.PI / 180;
                    float slope = (float)((f(x + h) - f(x - h)) / (2 * h));
                    keys.Add(new Keyframe((float)x, (float)f(x), slope, slope));
                }
                return new AnimationCurve(keys.ToArray());
            }
            return new Airfoil { name = name, liftCoef = Curve(Cl), dragCoef = Curve(Cd) };
        }

        /// <summary>Lift slope (per radian) of an airfoil curve at zero angle of attack; the game's built-in curve without one.</summary>
        private static float Slope(AnimationCurve? c) => c == null ? 9f : Mathf.Max(0.5f, (c.Evaluate(0.05f) - c.Evaluate(-0.05f)) / 0.1f);

        /// <summary>
        /// Keeps the game's fly-by-wire and autopilot in tune with the design's own controls. Their gains are tuned to the stock
        /// plane: how hard a full input turns it on each axis (control torque over inertia). The design's surfaces and weight
        /// differ (the Kite's and Heron's autopilots banged the stick from one side to the other with the design's ailerons), so
        /// each axis's gains are scaled by stock over design, between 0.3 and 3 times.
        /// </summary>
        private static void NormalizeControlPower(AircraftDefinition def, GameObject prefab, List<OwnPart> built, Func<Vector3, Vector3> R,
                                                  Dictionary<int, AnimationCurve> airfoilCurve, List<string> notes)
        {
            var donor = _donorDef;
            if (donor == null || donor.unitPrefab == null) return;
            var axes = new[] { ("pitch", Vector3.right), ("roll", Vector3.forward), ("yaw", Vector3.up) };

            // The stock plane, as it comes (its own prefab is never changed).
            var sRoot = donor.unitPrefab.transform;
            var sParts = donor.unitPrefab.GetComponentsInChildren<AeroPart>(true).Where(x => x != null).ToList();
            var sCg = DonorCg(donor.unitPrefab);
            var sFoils = donor.aircraftParameters != null ? donor.aircraftParameters.airfoils : null;
            float SlopeOf(AeroPart x) => x.airfoil >= 0 && sFoils != null && x.airfoil < sFoils.Length && sFoils[x.airfoil] != null ? Slope(sFoils[x.airfoil].liftCoef) : 9f;
            var sPower = new Dictionary<string, double>();
            foreach (var cs in donor.unitPrefab.GetComponentsInChildren<ControlSurface>(true))
            {
                if (cs == null || cs.flap || !(cs.attachedSurface is AeroPart sp)) continue;
                var lf = sp.liftNormal != null ? sp.liftNormal : sp.transform;
                var torque = Vector3.Cross(PartCentre(sRoot, sp) - sCg, sRoot.InverseTransformDirection(lf.up));
                foreach (var (name, axis) in axes)
                {
                    float range = name == "pitch" ? cs.pitchRange : name == "roll" ? cs.rollRange : cs.yawRange;
                    sPower[name] = (sPower.TryGetValue(name, out var v) ? v : 0) + Mathf.Abs(range) * Mathf.Deg2Rad * SlopeOf(sp) * sp.wingArea * Mathf.Abs(Vector3.Dot(torque, axis));
                }
            }
            double Inertia(IEnumerable<(double m, Vector3 at)> masses, Vector3 cg, Vector3 axis)
                => masses.Sum(x => x.m * (Vector3.ProjectOnPlane(x.at - cg, axis).sqrMagnitude));
            var sMasses = sParts.Where(x => x.mass > 0).Select(x => ((double)x.mass, PartCentre(sRoot, x))).ToList();

            // The plane as built: the stock body parts (lighter now) and the design's own parts at their lift points.
            var root = prefab.transform;
            var ownSet = new HashSet<AeroPart>(built.Select(b => b.Part!));
            var masses = prefab.GetComponentsInChildren<AeroPart>(true).Where(x => x != null && x.mass > 0 && !ownSet.Contains(x))
                               .Select(x => ((double)x.mass, PartCentre(root, x)))
                               .Concat(built.Select(b => (b.Mass, R(b.LiftPoint)))).ToList();
            double total = masses.Sum(x => x.Item1);
            var cg = total > 0 ? masses.Aggregate(Vector3.zero, (a, x) => a + x.Item2 * (float)x.Item1) / (float)total : Vector3.zero;
            var oPower = new Dictionary<string, double>();
            foreach (var b in built)
                foreach (var cs in b.Part!.GetComponents<ControlSurface>())
                {
                    if (cs == null || cs.flap) continue;
                    var torque = Vector3.Cross(R(b.LiftPoint) - cg, root.InverseTransformDirection(cs.visibleMesh.transform.up));
                    float slope = airfoilCurve.TryGetValue(b.Group, out var c) ? Slope(c) : 9f;
                    foreach (var (name, axis) in axes)
                    {
                        float range = name == "pitch" ? cs.pitchRange : name == "roll" ? cs.rollRange : cs.yawRange;
                        oPower[name] = (oPower.TryGetValue(name, out var v) ? v : 0) + Mathf.Abs(range) * Mathf.Deg2Rad * slope * b.LiftArea * Mathf.Abs(Vector3.Dot(torque, axis));
                    }
                }

            var ratio = new Dictionary<string, float>();
            foreach (var (name, axis) in axes)
            {
                double si = Inertia(sMasses, sCg, axis), oi = Inertia(masses, cg, axis);
                double sp = sPower.TryGetValue(name, out var a) ? a : 0, op = oPower.TryGetValue(name, out var b2) ? b2 : 0;
                ratio[name] = si > 0 && oi > 0 && sp > 0 && op > 0 ? Mathf.Clamp((float)((sp / si) / (op / oi)), 0.3f, 3f) : 1f;
            }

            var cf = prefab.GetComponentInChildren<ControlsFilter>(true);
            var fbw = cf == null ? null : HarmonyLib.Traverse.Create(cf).Field("flyByWire").GetValue();
            if (fbw != null)
            {
                var t = HarmonyLib.Traverse.Create(fbw);
                void Scale(string field, float k) { var f = t.Field(field); f.SetValue(f.GetValue<float>() * k); }
                Scale("pFactorFast", ratio["pitch"]); Scale("dFactorFast", ratio["pitch"]); Scale("iFactor", ratio["pitch"]);
                Scale("rollTightness", ratio["roll"]); Scale("yawTightness", ratio["yaw"]);
            }
            // Split rudders mean no fin holds the nose into the wind: the fly-by-wire does it, as on the game's own flying wing.
            double splitPower = 0;
            foreach (var b in built)
                if (b.Control != null && b.Control.maxSplit > 0)
                    splitPower += SplitRudder.Force(b.Control.splitDrag, b.Control.maxSplit, SplitRudder.HoldAirDensity, SplitRudder.HoldSpeed) * Math.Abs(R(b.LiftPoint).x - cg.x) / 2;
            double yawInertia = Inertia(masses, cg, Vector3.up);
            if (splitPower > 0 && yawInertia > 0)
            {
                double accel = splitPower / yawInertia;
                float hold = (float)SplitRudder.NoseHold(accel);
                var f = fbw == null ? null : HarmonyLib.Traverse.Create(fbw).Field("yawWeathervaning");
                if (f != null && f.FieldExists())
                {
                    f.SetValue(Mathf.Max(f.GetValue<float>(), hold));
                    notes.Add($"split rudders: {accel:0.00} rad/s2 of yaw at {SplitRudder.HoldSpeed:0} m/s; the fly-by-wire holds the nose into the wind ({f.GetValue<float>():0.000} per degree of sideslip)");
                }
                else notes.Add("split rudders: no fly-by-wire to hold the nose into the wind");
            }
            var ap = prefab.GetComponentInChildren<AutopilotPlane>(true);
            var ffc = ap == null ? null : HarmonyLib.Traverse.Create(ap).Field("forwardFlightController").GetValue();
            if (ffc != null)
            {
                var t = HarmonyLib.Traverse.Create(ffc);
                void ScalePid(string field, float k)
                {
                    var pid = t.Field(field).GetValue();
                    if (pid == null) return;
                    var f = HarmonyLib.Traverse.Create(pid).Field("PID");
                    f.SetValue(f.GetValue<Vector3>() * k);
                }
                ScalePid("pitchFlightPID", ratio["pitch"]); ScalePid("rollFlightPID", ratio["roll"]); ScalePid("yawFlightPID", ratio["yaw"]);
            }
            notes.Add($"control tuning (stock/design control power over inertia): pitch x{ratio["pitch"]:0.00}, roll x{ratio["roll"]:0.00}, yaw x{ratio["yaw"]:0.00}" +
                      $"{(fbw == null ? " (no fly-by-wire)" : "")}{(ffc == null ? " (no autopilot)" : "")}");
        }

        /// <summary>Hit boxes in the shape of the design's body: slices along its length, each on the nearest of the given parts. Returns how many.</summary>
        private static int BodyHitBoxes(Transform root, Vector3 offset, List<AeroPart> holders)
        {
            if (_drawn?.Body == null || !_drawn.Body.isReadable || holders.Count == 0) return 0;
            var verts = _drawn.Body.vertices.Select(v => v + offset).ToArray();
            if (verts.Length < 8) return 0;
            float zMin = verts.Min(v => v.z), zMax = verts.Max(v => v.z);
            int n = Mathf.Clamp(Mathf.CeilToInt((zMax - zMin) / 2.5f), 1, 10), slices = 0;
            var centres = holders.Select(p => PartCentre(root, p)).ToList();
            for (int i = 0; i < n; i++)
            {
                float z0 = zMin + (zMax - zMin) * i / n, z1 = zMin + (zMax - zMin) * (i + 1) / n;
                var slice = verts.Where(v => v.z >= z0 - 0.05f && v.z <= z1 + 0.05f).ToList();
                if (slice.Count < 6) continue;
                var hull = SliceHull(slice, z0, z1);
                var centre = hull.Aggregate(Vector3.zero, (a, v) => a + v) / hull.Count;
                var holder = holders[Enumerable.Range(0, holders.Count).OrderBy(k => (centres[k] - centre).sqrMagnitude).First()];
                var mesh = new Mesh { name = "OpenPlane body hit box" };
                var local = hull.Select(v => holder.transform.InverseTransformPoint(root.TransformPoint(v))).ToArray();
                mesh.vertices = local;
                var tris = new List<int>();
                for (int t = 1; t + 1 < local.Length; t++) { tris.Add(0); tris.Add(t); tris.Add(t + 1); }
                mesh.triangles = tris.ToArray();
                mesh.RecalculateBounds();
                try { Physics.BakeMesh(mesh.GetInstanceID(), true); } catch { }
                var mc = holder.gameObject.AddComponent<MeshCollider>();
                mc.sharedMesh = mesh;
                mc.convex = true;
                slices++;
            }
            return slices;
        }

        /// <summary>
        /// A helicopter's hit boxes in its own shape. The stock helicopter's stayed at their size and place: a 0.8 t helicopter on the 7.5 t
        /// SAH-46 stood with an unseen belly on the ground, and its AI pilot, who bails out at any damage before take-off, left it there. The
        /// parts keep their weight, centre and inertia (<see cref="OwnAirframeRuntime"/>); wheels, rotors, crew and canopies keep their boxes.
        /// </summary>
        private static void HelicopterHitBoxes(GameObject prefab, Vector3 offset, List<string> notes)
        {
            var root = prefab.transform;
            var parts = prefab.GetComponentsInChildren<AeroPart>(true).ToList();
            var holders = parts.Where(p => p.GetComponentInParent<RotorShaft>(true) == null && p.GetComponent<LandingGear>() == null).ToList();
            if (_drawn?.Body == null || !_drawn.Body.isReadable || holders.Count == 0) { notes.Add("hit boxes: the stock ones kept (no body drawn)"); return; }
            var com = parts.Select(p => p.transform.InverseTransformPoint(PartCentreWorld(p))).ToArray();
            var box = parts.Select(LocalBox).ToArray();
            for (int i = 0; i < parts.Count; i++) MarkCentre(parts[i], parts[i].transform.TransformPoint(com[i]));
            var turning = new HashSet<Transform>(prefab.GetComponentsInChildren<RotorShaft>(true).Where(s => s.hubRotator != null).Select(s => s.hubRotator));
            float before = float.MaxValue;
            var off = new List<Collider>();
            foreach (var p in parts)
                foreach (var c in p.GetComponentsInChildren<Collider>(true))
                    if (c != null && c.enabled && !c.isTrigger && c.GetComponentInParent<UnitPart>(true) == p && c.GetComponentInParent<LandingGear>(true) == null
                        && c.GetComponentInParent<Pilot>(true) == null && c.GetComponentInParent<Canopy>(true) == null && !turning.Any(t => c.transform.IsChildOf(t)))
                        off.Add(c);
            foreach (var p in parts) { var b = p.transform.TransformVector(LocalBox(p)) * 0.5f; before = Mathf.Min(before, PartCentre(root, p).y - Mathf.Abs(root.InverseTransformVector(b).y)); }
            int slices = BodyHitBoxes(root, offset, holders);
            if (slices == 0) { notes.Add("hit boxes: the stock ones kept (none could be made)"); return; }
            foreach (var c in off) c.enabled = false;
            var rt = prefab.GetComponent<OwnAirframeRuntime>() ?? prefab.AddComponent<OwnAirframeRuntime>();
            rt.BodyParts = parts.ToArray(); rt.BodyCom = com; rt.BodyBox = box;
            notes.Add($"hit boxes: {slices} in its own shape down to y {_drawn.Body.bounds.min.y + offset.y:0.00}, {off.Count} stock ones off (down to about {before:0.00})");
        }

        /// <summary>
        /// A slice of the body as a convex hit box: around the slice's centre line, how far the body reaches at 16 angles, at the
        /// slice's two ends (32 points: a bounded hull the physics can always build).
        /// </summary>
        private static List<Vector3> SliceHull(List<Vector3> pts, float z0, float z1)
        {
            var c = pts.Aggregate(Vector3.zero, (a, v) => a + v) / pts.Count;
            var reach = new float[16];
            foreach (var p in pts)
            {
                var d = new Vector2(p.x - c.x, p.y - c.y);
                if (d.sqrMagnitude < 1e-8f) continue;
                int k = Mathf.Clamp((int)((Mathf.Atan2(d.y, d.x) + Mathf.PI) / (2 * Mathf.PI) * 16), 0, 15);
                reach[k] = Mathf.Max(reach[k], d.magnitude);
            }
            float fallback = reach.Where(r => r > 0).DefaultIfEmpty(0.3f).Min();
            var hull = new List<Vector3>();
            foreach (var z in new[] { z0, z1 })
                for (int k = 0; k < 16; k++)
                {
                    float a = (k + 0.5f) / 16 * 2 * Mathf.PI - Mathf.PI;
                    float r = reach[k] > 0 ? reach[k] : fallback;
                    hull.Add(new Vector3(c.x + Mathf.Cos(a) * r, c.y + Mathf.Sin(a) * r, z));
                }
            return hull;
        }

        private static string Fmt(Vector3 v) => $"({v.x:0.00},{v.y:0.00},{v.z:0.00})";

        /// <summary>
        /// A control surface of the design's own: turns its hinge with the design's travel and speed. Flaps go down with the
        /// landing gear, as the game's flaps do. For pitch, roll and yaw, the sign comes from the torque: the surface turns the
        /// way that pitches, rolls or yaws the plane as the stock plane's surfaces do for the same input.
        /// </summary>
        private static string AddOwnControl(GameObject go, AeroPart part, Transform hinge, OwnPart op, bool flap, Dictionary<string, Vector3> axes,
                                            Transform root, Vector3 liftPointRoot, Vector3 cg)
        {
            var cs = go.AddComponent<ControlSurface>();
            cs.attachedSurface = part;
            cs.visibleMesh = hinge.gameObject;
            cs.flap = flap;
            cs.servoSpeed = op.Servo > 0 ? (float)op.Servo : 60f;
            float Travel(string axis) => (float)Math.Min(Math.Abs(op.Gains[axis]), op.Travel > 0 ? op.Travel : double.MaxValue);
            if (flap)
            {
                // The game lowers a flap by -range: a trailing-edge flap's frame turns nose up (more lift); a leading-edge slat's
                // hinge is built turned round, so the same travel droops it (it stalls later instead).
                cs.pitchRange = Travel("flaps");
                return $"{op.Name} flaps {cs.pitchRange:0}";
            }
            var r = root.InverseTransformDirection(hinge.right);
            var u = root.InverseTransformDirection(hinge.up);
            var f = root.InverseTransformDirection(hinge.forward);
            var t = Vector3.Dot(Vector3.Cross(r, f), u) * Vector3.Cross(liftPointRoot - cg, u);
            float Range(string axis)
            {
                if (!op.Gains.ContainsKey(axis)) return 0;
                float travel = Travel(axis);
                var a = axes[axis];
                if (a == Vector3.zero || t.sqrMagnitude < 1e-8f) return Math.Sign(op.Gains[axis]) * travel;
                return (Vector3.Dot(t, a) >= 0 ? 1 : -1) * travel;
            }
            cs.pitchRange = Range("pitch");
            cs.rollRange = Range("roll");
            op.Control = cs;
            if (op.Split && op.Gains.ContainsKey("yaw"))
            {
                // The game's split surface: yaw opens this side's halves apart (and both open at idle throttle, as an airbrake).
                // Its drag pulls this side back, so it opens for the yaw input that turns the plane the way that drag does.
                cs.yawRange = 0;
                cs.maxSplit = Travel("yaw");
                var drag = Vector3.Cross(liftPointRoot - cg, Vector3.back);
                var a = axes["yaw"];
                cs.yawSplitFactor = a == Vector3.zero || drag.sqrMagnitude < 1e-8f ? (liftPointRoot.x >= cg.x ? 1f : -1f) : (Vector3.Dot(drag, a) >= 0 ? 1f : -1f);
                cs.splitDrag = (float)SplitRudder.SplitDrag(op.Area, cs.maxSplit);
                return $"{op.Name} pitch {cs.pitchRange:0} roll {cs.rollRange:0} split {cs.maxSplit:0} (yaw {cs.yawSplitFactor:+0;-0}, drag {cs.splitDrag:0.000}) at {cs.servoSpeed:0} deg/s";
            }
            cs.yawRange = Range("yaw");
            return $"{op.Name} pitch {cs.pitchRange:0} roll {cs.rollRange:0} yaw {cs.yawRange:0} at {cs.servoSpeed:0} deg/s";
        }

        /// <summary>
        /// Draws a split rudder as two halves that open apart: the drawn surface's mesh goes onto an upper and a lower frame, both
        /// turned so their x axis lies along the hinge (the game turns them about it, the upper one way, the lower the other).
        /// </summary>
        private static bool SplitHalves(Transform pivot, Vector3 hingeWorld, ControlSurface cs)
        {
            // The surface's drawing hangs under its pivot (paint and glass apart), it isn't on the pivot itself. Looking for it there
            // found nothing, so no halves were made, and the game leaves a split surface without halves out of the plane: until
            // 0.2.3 the split rudders neither yawed nor braked. The halves are made even with nothing drawn, for the same reason.
            var drawn = pivot.GetComponentsInChildren<MeshRenderer>(true)
                             .Where(r => r != null && r.GetComponent<MeshFilter>() != null && r.GetComponent<MeshFilter>().sharedMesh != null).ToList();
            var axisLocal = Quaternion.Inverse(pivot.rotation) * hingeWorld;
            if (axisLocal.sqrMagnitude < 1e-6f) return false;
            var frame = Quaternion.FromToRotation(Vector3.right, axisLocal.normalized);
            var copies = new List<(MeshRenderer from, MeshRenderer to)>();
            Transform Half(string name)
            {
                var t = new GameObject(name).transform;
                t.SetParent(pivot, false);
                t.localRotation = frame;
                foreach (var r in drawn)
                {
                    var inner = new GameObject(name + " mesh").transform;
                    inner.SetParent(t, false);
                    inner.SetPositionAndRotation(r.transform.position, r.transform.rotation);
                    inner.gameObject.AddComponent<MeshFilter>().sharedMesh = r.GetComponent<MeshFilter>().sharedMesh;
                    var half = inner.gameObject.AddComponent<MeshRenderer>();
                    half.sharedMaterials = r.sharedMaterials;
                    half.shadowCastingMode = r.shadowCastingMode;
                    copies.Add((r, half));
                }
                return t;
            }
            cs.splitUpper = Half("split upper");
            cs.splitLower = Half("split lower");
            // The halves take the whole surface's place wherever the game looks after it (livery, damage, the cockpit view).
            var aircraft = pivot.GetComponentInParent<Aircraft>(true);
            foreach (var (from, to) in copies)
            {
                if (aircraft != null)
                    foreach (var p in aircraft.GetComponentsInChildren<UnitPart>(true))
                        if (p.damageMaterial?.renderers != null && p.damageMaterial.renderers.Contains(from)) p.damageMaterial.renderers.Add(to);
                if (aircraft?.exteriorRenderers != null && Array.IndexOf(aircraft.exteriorRenderers, from) >= 0)
                    aircraft.exteriorRenderers = aircraft.exteriorRenderers.Append(to).ToArray();
            }
            foreach (var r in drawn) r.enabled = false;
            return true;
        }

        /// <summary>
        /// Lamps, the game's navigation lights and the wingtip vapour hang on the wing piece they sit on: they fold, sweep, bend
        /// and break off with it. (They hung on the body, or on a stock wing that is gone, and stayed in the air when a wing folded.)
        /// </summary>
        private static void RideOnWings(GameObject prefab, List<OwnPart> built, Vector3 offset, List<string> notes)
        {
            const float reach = 0.6f;
            var root = prefab.transform;
            var things = prefab.GetComponentsInChildren<Transform>(true)
                .Where(t => t.name.StartsWith("OpenPlane light ", StringComparison.Ordinal) || t.name == "OpenPlane tip vapour").ToList();
            foreach (var nav in prefab.GetComponentsInChildren<NavLights>(true))
                if (PlaneSystems.Get(nav, "navLights") is Array lights)
                    things.AddRange(lights.Cast<object>().Where(l => l != null).SelectMany(l => PlaneSystems.Get(l, "objects") as GameObject[] ?? new GameObject[0])
                                          .Where(o => o != null && o.GetComponentInParent<LandingGear>(true) == null && o.GetComponent<UnitPart>() == null && o != prefab).Select(o => o.transform));
            int on = 0;
            foreach (var t in things.Distinct())
            {
                if (t.GetComponentInChildren<UnitPart>(true) != null) continue;
                var at = root.InverseTransformPoint(t.position) - offset;   // design space
                OwnPart? best = null; float near = reach;
                foreach (var b in built)
                {
                    if (b.Moving || b.Part == null || (Mathf.Abs(at.x) < 0.3f && !b.Vertical)) continue;   // a lamp on the back or belly stays on the body
                    float d = b.Quads.Min(q => QuadDistance(q, b.Up, at));
                    if (d < near) { near = d; best = b; }
                }
                if (best == null) continue;
                t.SetParent(best.Part!.transform, true);
                on++;
            }
            if (on > 0) notes.Add($"own airframe: {on} of {things.Distinct().Count()} lights and vapour points ride on their wing pieces");
        }

        /// <summary>How far a point is from a flat quad (m).</summary>
        private static float QuadDistance(Vector3[] q, Vector3 up, Vector3 p)
        {
            var n = up.sqrMagnitude > 1e-6f ? up.normalized : Vector3.up;
            if (OnQuad(q, up, p, 1000f)) return Mathf.Abs(Vector3.Dot(p - q[0], n));
            float d = float.MaxValue;
            for (int i = 0; i < 4; i++)
            {
                var a = q[i]; var e = q[(i + 1) % 4] - a;
                d = Mathf.Min(d, (p - a - e * Mathf.Clamp01(Vector3.Dot(p - a, e) / Mathf.Max(1e-6f, e.sqrMagnitude))).magnitude);
            }
            return d;
        }

        /// <summary>Is a point on a flat quad: within <paramref name="reach"/> of its plane and inside its outline?</summary>
        private static bool OnQuad(Vector3[] q, Vector3 up, Vector3 p, float reach)
        {
            var n = up.sqrMagnitude > 1e-6f ? up.normalized : Vector3.up;
            if (Mathf.Abs(Vector3.Dot(p - q[0], n)) > reach) return false;
            int sign = 0;
            for (int i = 0; i < 4; i++)
            {
                var a = q[i]; var b = q[(i + 1) % 4];
                float s = Vector3.Dot(Vector3.Cross(b - a, p - a), n);
                if (Mathf.Abs(s) < 1e-6f) continue;
                int si = s > 0 ? 1 : -1;
                if (sign == 0) sign = si; else if (si != sign) return false;
            }
            return sign != 0;
        }

        /// <summary>A flat quad (world points) as a closed slab of <paramref name="thickness"/>, in <paramref name="frame"/>'s space.</summary>
        private static Mesh SlabMesh(Vector3[] quad, Vector3 up, float thickness, Transform frame)
        {
            var h = up.normalized * (thickness / 2);
            var v = new Vector3[8];
            for (int i = 0; i < 4; i++)
            {
                v[i] = frame.InverseTransformPoint(quad[i] + h);
                v[i + 4] = frame.InverseTransformPoint(quad[i] - h);
            }
            var m = new Mesh { name = "OpenPlane hit box" };
            m.vertices = v;
            m.triangles = new[] { 0, 1, 2, 0, 2, 3, 4, 6, 5, 4, 7, 6, 0, 4, 5, 0, 5, 1, 1, 5, 6, 1, 6, 2, 2, 6, 7, 2, 7, 3, 3, 7, 4, 3, 4, 0 };
            m.RecalculateBounds();
            m.RecalculateNormals();
            try { Physics.BakeMesh(m.GetInstanceID(), true); } catch (Exception e) { Plugin.Log.LogWarning("Baking a hit box: " + e.Message); }
            return m;
        }

        private static void MarkCentre(UnitPart part, Vector3 world)
        {
            if (part.CenterOfMass != null || !Finite(world)) return;
            var marker = new GameObject("op_centre").transform;
            marker.SetParent(part.transform, false);
            marker.position = world;
            part.centerOfMass = marker;
        }

        /// <summary>Damage settings for a new part, copied from a stock part of the same kind (new objects: nothing is shared).</summary>
        private static void CopyDamage(UnitPart from, UnitPart to)
        {
            to.criticalPart = false;
            to.hitPoints = 100f;
            var a = from.armorProperties;
            to.armorProperties = a == null ? new ArmorProperties() : new ArmorProperties
            {
                pierceArmor = a.pierceArmor, blastArmor = a.blastArmor, fireArmor = a.fireArmor,
                pierceTolerance = a.pierceTolerance, blastTolerance = a.blastTolerance, fireTolerance = a.fireTolerance, overpressureLimit = a.overpressureLimit,
            };
            to.structuralThreshold = from.structuralThreshold;
            to.integrityThreshold = from.integrityThreshold;
            to.hitSound = from.hitSound;
            to.impactDamage = from.impactDamage == null ? new ImpactDamage() : new ImpactDamage { threshold = from.impactDamage.threshold, multiplier = from.impactDamage.multiplier };
            to.damageMaterial = new DamageMaterial
            {
                threshold = from.damageMaterial?.threshold ?? 0f,
                renderers = new List<Renderer>(),
                indices = from.damageMaterial?.indices?.ToArray() ?? new byte[0],
            };
            to.damageEffects = (from.damageEffects ?? new List<DamageEffect>()).Where(e => e != null).Select(e => new DamageEffect { prefab = e.prefab, threshold = e.threshold }).ToList();
            to.disintegrationEffects = from.disintegrationEffects?.ToArray() ?? new GameObject[0];
            to.disintegrateObjects = new GameObject[0];
        }
    }

    /// <summary>
    /// On a plane with its own airframe: its own parts never collide with the rest of the plane (they overlap the stock body
    /// parts, which are separate rigid bodies up close), each own part's centre of mass is pinned to its pivot (its lift point)
    /// once the game has given it a rigid body of its own, and the tails get the main wing's downwash.
    /// </summary>
    internal sealed class OwnAirframeRuntime : MonoBehaviour
    {
        /// <summary>Half the size of a stock body part (its own hit boxes are off, so the game can't measure it).</summary>
        internal Vector3 HalfSize(UnitPart part)
        {
            int i = System.Array.IndexOf(BodyParts, part as AeroPart);
            return i >= 0 && i < BodyBox.Length ? Vector3.Max(BodyBox[i] / 2, Vector3.one * 0.3f) : Vector3.one * 0.3f;
        }

        public AeroPart[] Parts = new AeroPart[0];
        public Vector3[] LocalCom = new Vector3[0];
        /// <summary>The stock body parts and their centres of mass before the design's body hit boxes went on them.</summary>
        public AeroPart[] BodyParts = new AeroPart[0];
        public Vector3[] BodyCom = new Vector3[0];
        public Vector3[] BodyBox = new Vector3[0];
        private bool[] _bodySet = new bool[0];
        /// <summary>Downwash: the main wing's panels, its lift curve and aspect ratio; the tails' downwash frames.</summary>
        public AeroPart[] MainWing = new AeroPart[0];
        public AnimationCurve? MainLift;
        public float MainAspectRatio = 6f;
        public Transform[] Tails = new Transform[0];
        public float[] TailVertical = new float[0];
        public float TailArm = 4f;
        private float _downwash;

        private Collider[] _own = new Collider[0];
        private readonly HashSet<Collider> _ignored = new HashSet<Collider>();
        private readonly List<Collider> _scratch = new List<Collider>();
        private Unit? _unit;
        private bool[] _comSet = new bool[0];
        private float _nextCheck;
        private float _born = -1f;

        private void Awake()
        {
            _unit = GetComponent<Unit>();
            _own = Parts.Where(p => p != null).SelectMany(p => p.GetComponents<Collider>()).Where(c => c != null).ToArray();
            _comSet = new bool[Parts.Length];
            _bodySet = new bool[BodyParts.Length];
            Ignore(true);
        }

        private void Start()
        {
            Ignore(true);
            if (Plugin.SelfTest != null && Plugin.SelfTest.Value) OwnAirframeDiagnostics.Attach(gameObject);
        }

        private static bool On(Collider c) => c != null && c.enabled && c.gameObject.activeInHierarchy;

        /// <summary>
        /// The main wing's downwash at the tails, 2 CL / (pi AR): its lift coefficient from its own airfoil at its angle of
        /// attack, arriving after the air has flown from the wing to the tail.
        /// </summary>
        private void Downwash()
        {
            if (MainLift == null || MainWing.Length == 0 || Tails.Length == 0) return;
            float cl = 0, speed = 0; int n = 0;
            foreach (var p in MainWing)
            {
                if (p == null || p.rb == null || p.IsDetached()) continue;
                var lf = p.liftNormal != null ? p.liftNormal : p.transform;
                var v = Quaternion.Inverse(lf.rotation) * p.rb.velocity;
                if (v.sqrMagnitude < 1f) continue;
                // The game's angle of attack is negative when the wing lifts; lift has the coefficient's sign.
                cl += -MainLift.Evaluate(Mathf.Atan2(v.y, v.z));
                speed += v.magnitude;
                n++;
            }
            if (n > 0)
            {
                cl /= n; speed /= n;
                float target = Mathf.Clamp(2f * cl / (Mathf.PI * Mathf.Max(1f, MainAspectRatio)) * Mathf.Rad2Deg, -12f, 12f);
                float lag = TailArm / Mathf.Max(20f, speed);
                _downwash += (target - _downwash) * Mathf.Clamp01(Time.fixedDeltaTime / Mathf.Max(Time.fixedDeltaTime, lag));
            }
            else _downwash = 0f;
            for (int i = 0; i < Tails.Length; i++)
                if (Tails[i] != null)
                    Tails[i].localRotation = Quaternion.AngleAxis(_downwash * (i < TailVertical.Length ? TailVertical[i] : 1f), Vector3.right);
        }

        /// <summary>
        /// The plane's own parts never touch the rest of the plane: every collider of the plane (its parts, wherever the full
        /// physics has put them, and what hangs on them, like stores loaded after spawn) is ignored by every own part, and the
        /// own parts by each other. New or re-enabled colliders are picked up each second; <paramref name="all"/> redoes every pair.
        /// </summary>
        private void Ignore(bool all)
        {
            if (all) _ignored.Clear();
            var plane = new HashSet<Collider>();
            _scratch.Clear();
            GetComponentsInChildren(true, _scratch);
            plane.UnionWith(_scratch);
            if (_unit != null && _unit.partLookup != null)
                foreach (var part in _unit.partLookup)
                {
                    if (part == null || part.IsDetached()) continue;
                    _scratch.Clear();
                    part.GetComponentsInChildren(true, _scratch);
                    plane.UnionWith(_scratch);
                }
            var own = _own.Where(On).ToArray();
            _ignored.RemoveWhere(c => !On(c));
            foreach (var c in plane)
            {
                if (!On(c) || _ignored.Contains(c)) continue;
                foreach (var o in own) if (o != c) Physics.IgnoreCollision(o, c, true);
                _ignored.Add(c);
            }
        }

        private void FixedUpdate()
        {
            Downwash();
            bool newRb = false;
            // In simple physics the parts have no bodies of their own; back in full physics they get new ones, pinned again below.
            if (_unit is Aircraft plane && plane.simplePhysics)
            {
                Array.Clear(_comSet, 0, _comSet.Length);
                Array.Clear(_bodySet, 0, _bodySet.Length);
            }
            for (int i = 0; i < Parts.Length && i < _comSet.Length; i++)
            {
                if (_comSet[i]) continue;
                var p = Parts[i];
                if (p == null) { _comSet[i] = true; continue; }
                var rb = p.rb;
                if (rb == null || p.parentUnit == null || rb == p.parentUnit.rb || rb.gameObject != p.gameObject) continue;
                if (i < LocalCom.Length) rb.centerOfMass = LocalCom[i];
                _comSet[i] = true;
                newRb = true;
            }
            for (int i = 0; i < BodyParts.Length && i < _bodySet.Length; i++)
            {
                if (_bodySet[i]) continue;
                var p = BodyParts[i];
                if (p == null) { _bodySet[i] = true; continue; }
                var rb = p.rb;
                // Only in full physics (in the simple physics of distant and remote planes the root carries the whole plane).
                if (rb == null || !(p.parentUnit is Aircraft ac) || ac.simplePhysics || rb.gameObject != p.gameObject) continue;
                if (i < BodyCom.Length) rb.centerOfMass = BodyCom[i];
                if (i < BodyBox.Length)
                {
                    var b = Vector3.Max(BodyBox[i], new Vector3(0.3f, 0.3f, 0.3f));
                    float m = rb.mass / 12f;
                    rb.inertiaTensor = new Vector3(m * (b.y * b.y + b.z * b.z), m * (b.x * b.x + b.z * b.z), m * (b.x * b.x + b.y * b.y));
                    rb.inertiaTensorRotation = Quaternion.identity;
                }
                _bodySet[i] = true;
            }
            // New rigid bodies (full physics), colliders switched on (landing gear) or added (stores): the plane still ignores itself.
            // Every step for the first 3 s (gear colliders come on just after spawn, under the wings), then every second.
            if (newRb || Time.time >= _nextCheck)
            {
                if (_born < 0) _born = Time.time;
                _nextCheck = Time.time + (Time.time - _born < 3f ? 0f : 1f);
                Ignore(newRb);
            }
        }
    }

    /// <summary>
    /// The game measures each part by its first hit box and gets nothing from one that is switched off, as the stock body's are on
    /// a plane with its own airframe. With no height, its air and water forces come out as "not a number" and are dropped: the
    /// body had no drag at all (the Lanner ran to 535 m/s where the stock plane does 380).
    /// </summary>
    [HarmonyPatch(typeof(UnitPart), "Awake")]
    internal static class PartSizePatch
    {
        private static void Postfix(UnitPart __instance)
        {
            try
            {
                if (__instance.collisionExtents.y > 0.01f) return;
                var own = __instance.GetComponentInParent<OwnAirframeRuntime>(true);
                if (own != null) __instance.collisionExtents = own.HalfSize(__instance);
            }
            catch (Exception e) { Plugin.Log.LogWarning("part size skipped: " + e.Message); }
        }
    }
}
