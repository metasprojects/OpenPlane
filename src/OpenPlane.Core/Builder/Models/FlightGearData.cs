using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security;
using System.Text;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;
using OpenPlane.Core.Physics;

namespace OpenPlane.Core.Builder.Models
{
    using Math = System.Math;

    /// <summary>
    /// The plane's flight data as JSBSim reads it, the flight model FlightGear uses: balance, wheels, engines, lift, drag and
    /// controls, from the same sums as the app's own numbers. A small flight computer comes with it, because planes built for
    /// the game may be balanced so that nobody could hold them by hand.
    /// </summary>
    /// <remarks>
    /// Sums are done in the axes of the body: x forward, y to the right, z down. The plane has x right, y up, z forward;
    /// JSBSim's files have x backward, y right, z up.
    /// </remarks>
    public sealed partial class FlightGearData
    {
        public string Id { get; private set; } = "";
        /// <summary>The files and what is in them; engines are in <c>Engines/</c>.</summary>
        public List<(string Path, string Text)> Files { get; } = new List<(string, string)>();
        public List<string> Notes { get; } = new List<string>();

        // ---- what the plane does in the air (coefficients on the wing's area; angles in radians)
        public double Area { get; private set; }
        public double Span { get; private set; }
        public double Chord { get; private set; }
        public double LiftSlope { get; private set; }
        public double LiftAtZero { get; private set; }
        public double MostLift { get; private set; }
        public double SideSlope, PitchAtZero, RollFromSlip, YawFromSlip, RollDamping, PitchDamping, YawDamping, RollFromYaw, YawFromRoll;
        /// <summary>What full stick back, stick right and right pedal do: a moment (always the way that helps) and the lift or side force that comes with it.</summary>
        public double PitchPower, PitchLift, RollPower, YawPower, YawSide, FlapLift, FlapDrag, FlapPitch, BrakeDrag;
        public double RollInertia, PitchInertia, YawInertia, LengthM;

        private readonly AircraftDesign _d; private readonly FlightReport _r; private readonly PerformanceEstimate _p;
        private Vec3 _ref;

        private FlightGearData(AircraftDesign d, FlightReport r) { _d = d; _r = r; _p = r.Performance!; }

        /// <summary>Why this plane can't be flown there, or null.</summary>
        public static string? WhyNot(AircraftDesign d) =>
            d.IsHelicopter() ? "FlightGear export works for planes with wings; helicopters aren't possible yet." :
            d.Wings.Count == 0 || !d.Wings.Any(DesignStats.IsHorizontal) ? "This plane has no wings, so FlightGear couldn't fly it." : null;

        public static FlightGearData Of(AircraftDesign d, IList<MeshData> meshes, string id)
        {
            if (WhyNot(d) is string no) throw new InvalidOperationException(no);
            var r = FlightModel.Analyze(d, meshes);
            var f = new FlightGearData(d, r) { Id = id, LengthM = Math.Max(2, DesignStats.Compute(d, meshes).LengthM) };
            f.Air(); f.Controls(); f.Inertia();
            f.Write();
            return f;
        }

        /// <summary>A vector of the plane in the axes of the body.</summary>
        private static Vec3 Body(Vec3 p) => new Vec3(p.Z, p.X, -p.Y);

        private sealed class Plate { public WingPanel Panel = null!; public double Area, Slope, Efficiency; public Vec3 Normal, At; }

        private Plate? PlateOf(WingPanel w, WingAero aero)
        {
            Vec3 a = Vec3.FromArray(w.RootLeading), b = Vec3.FromArray(w.RootTrailing), c = Vec3.FromArray(w.TipTrailing), e = Vec3.FromArray(w.TipLeading);
            if (aero.Area < 1e-6) return null;
            var up = Vec3.FromArray(w.Up); var n = Vec3.Cross(e - b, c - a);
            n = n.Length < 1e-9 ? up.Normalized : (Vec3.Dot(n, up) < 0 ? -n : n).Normalized;
            // Twist turns the panel nose up about its span: the wind meets it at that much more.
            double twist = (w.RootTwistDeg + w.TipTwistDeg) / 2 * Math.PI / 180;
            if (Math.Abs(twist) > 1e-6) n = (n - Vec3.Forward * Math.Tan(twist)).Normalized;
            return new Plate { Panel = w, Area = aero.Area, Slope = aero.LiftSlope, Efficiency = aero.Efficiency, Normal = Body(n), At = Body(Vec3.FromArray(aero.LiftAt)) - _ref };
        }

        private List<Plate> _plates = new List<Plate>();
        /// <summary>What each control does by itself, turned the way that helps.</summary>
        private readonly List<(WingPanel Panel, string Axis, Vec3 Force, Vec3 Turn)> _moves = new List<(WingPanel, string, Vec3, Vec3)>();

        private void Air()
        {
            Area = Math.Max(0.1, _r.WingAreaM2); Span = Math.Max(0.5, _r.SpanM); Chord = Math.Max(0.1, _r.MeanChordM);
            _ref = Body(new Vec3(0, _r.CenterOfMass[1], _r.NeutralPointZ));
            foreach (var w in _r.WingAero) if (PlateOf(_d.Wings[w.Wing], w) is Plate p) _plates.Add(p);
            // Force and moment on every plate for a small change of the wind (speed 1), added up. Moments are about the neutral point.
            (Vec3 force, Vec3 moment) Sum(Func<Plate, double> angle)
            {
                Vec3 f = Vec3.Zero, m = Vec3.Zero;
                foreach (var p in _plates) { var one = p.Normal * (p.Area * p.Slope * angle(p)); f += one; m += Vec3.Cross(p.At, one); }
                return (f / Area, m / Area);
            }
            (Vec3 force, Vec3 moment) Turning(Vec3 rate) => Sum(p => -Vec3.Dot(Vec3.Cross(rate, p.At), p.Normal));
            var rest = Sum(p => -p.Normal.X * (p.Normal.Z * p.Normal.Z > 0.25 ? 1 : 0));   // (fins that lean in or out don't count)
            LiftAtZero = -rest.force.Z; PitchAtZero = rest.moment.Y / Chord;
            LiftSlope = Math.Max(0.5, -Sum(p => -p.Normal.Z * p.Efficiency).force.Z);
            var slip = Sum(p => -p.Normal.Y);
            SideSlope = slip.force.Y; RollFromSlip = slip.moment.X / Span; YawFromSlip = slip.moment.Z / Span;
            if (_d.Fuselages.Count > 0)
            {
                // The body turns its nose away from the wind sideways as it does up and down (FlightModel, Munk).
                var body = _d.Fuselages.OrderByDescending(x => x.FrontalArea).First();
                double wide = Math.Sqrt(4 * body.FrontalArea / Math.PI), length = body.BoundsMax[2] - body.BoundsMin[2];
                YawFromSlip -= 0.3 * wide * wide * length / (Area * Span);
                SideSlope -= 0.6 * body.FrontalArea / Area;
            }
            // Rates as JSBSim has them: a turn of 1 is 2V/span (or 2V/chord) a second.
            var roll = Turning(new Vec3(2 / Span, 0, 0)); var pitch = Turning(new Vec3(0, 2 / Chord, 0)); var yaw = Turning(new Vec3(0, 0, 2 / Span));
            RollDamping = Math.Min(-0.05, roll.moment.X / Span); YawFromRoll = roll.moment.Z / Span;
            PitchDamping = Math.Min(-1, pitch.moment.Y / Chord);
            YawDamping = Math.Min(-0.02, yaw.moment.Z / Span); RollFromYaw = yaw.moment.X / Span;
            MostLift = Math.Max(0.6, _r.MostLift);
        }

        /// <summary>The share of a wing's lift that a flap of this share of its chord moves (thin wings).</summary>
        public static double FlapShare(double chordShare)
        {
            double t = Math.Acos(Math.Max(-1, Math.Min(1, 2 * chordShare - 1)));
            return 1 - (t - Math.Sin(t)) / Math.PI;
        }

        /// <summary>Radians that count when a flap goes this far: past 15 degrees the air no longer follows all the way.</summary>
        private static double Counts(double degrees) => (Math.Min(degrees, 15) + 0.4 * Math.Max(0, Math.Min(degrees, 45) - 15)) * Math.PI / 180;

        private void Controls()
        {
            void Use(string axis, Plate p, Vec3 at, double area, double share, double degrees, string role)
            {
                double force = area * p.Slope * share * Counts(degrees) / Area;
                var push = p.Normal * force; var turn = Vec3.Cross(at, push);
                void Keep(Vec3 f, Vec3 t) => _moves.Add((p.Panel, axis, f, t));
                switch (axis)
                {
                    case "pitch": PitchPower += Math.Abs(turn.Y) / Chord; PitchLift += (turn.Y < 0 ? 1 : -1) * push.Z; Keep(push * (turn.Y < 0 ? -1 : 1), turn * (turn.Y < 0 ? -1 : 1)); break;   // lift that comes with nose up: down at the tail
                    case "roll": RollPower += Math.Abs(turn.X) / Span; Keep(push * (turn.X < 0 ? -1 : 1), turn * (turn.X < 0 ? -1 : 1)); break;
                    case "yaw":
                        if (role == "split-rudder") { double swing = 1.2 * area * 0.3 * Math.Sin(degrees * Math.PI / 180) * Math.Abs(at.Y) / Area; YawPower += swing / Span; Keep(Vec3.Zero, new Vec3(0, 0, swing)); break; }
                        YawPower += Math.Abs(turn.Z) / Span; YawSide += (turn.Z < 0 ? -1 : 1) * push.Y; Keep(push * (turn.Z < 0 ? -1 : 1), turn * (turn.Z < 0 ? -1 : 1)); break;
                    case "flaps":
                        if (role == "slat" || p.Normal.Z * p.Normal.Z < 0.5) break;
                        var up = new Vec3(0, 0, -Math.Abs(push.Z)); var nod = Vec3.Cross(at, up); Keep(up, nod); FlapLift += Math.Abs(push.Z); FlapPitch += nod.Y / Chord; FlapDrag += 0.9 * area * 0.3 * Math.Pow(Math.Sin(degrees * Math.PI / 180), 2) / Area; break;
                    case "brake": BrakeDrag += 1.2 * area * 0.4 * Math.Sin(Math.Min(90, degrees) * Math.PI / 180) / Area; break;
                }
            }
            foreach (var p in _plates)
            {
                foreach (var i in p.Panel.Inputs ?? new List<InputLink>()) Use(i.Axis, p, p.At, p.Area, 1, Degrees(i, p.Panel.MinDeg, p.Panel.MaxDeg), "all-moving");
                foreach (var s in p.Panel.Surfaces)
                {
                    Vec3 root = (Vec3.FromArray(s.RootLeading) + Vec3.FromArray(s.RootTrailing)) / 2, tip = (Vec3.FromArray(s.TipLeading) + Vec3.FromArray(s.TipTrailing)) / 2;
                    double wide = Vec3.Distance(root, tip), strip = DesignStats.SurfaceArea(s) / Math.Max(0.01, wide), chord = strip + ChordAt(p.Panel, (root + tip) / 2);
                    double share = Math.Max(0.02, Math.Min(1, strip / Math.Max(0.05, chord)));
                    // The lift it makes sits near the middle of the wing in front of it, a little ahead of the strip.
                    var at = Body((root + tip) / 2 + Vec3.Forward * (0.35 * chord * (1 - share) * (s.Edge == "leading" ? -1 : 1))) - _ref;
                    foreach (var i in s.Inputs) Use(i.Axis, p, at, wide * chord, FlapShare(share), Degrees(i, s.MinDeg, s.MaxDeg), s.Role);
                }
            }
        }

        private static double Degrees(InputLink i, double min, double max)
        {
            double most = Math.Max(Math.Abs(min), Math.Abs(max));
            return Math.Min(Math.Abs(i.Gain), most > 0 ? most : 45);
        }

        /// <summary>How long the panel is from front to back at a place along its span, without the flap there.</summary>
        private static double ChordAt(WingPanel w, Vec3 at)
        {
            Vec3 a = Vec3.FromArray(w.RootLeading), b = Vec3.FromArray(w.RootTrailing), c = Vec3.FromArray(w.TipTrailing), e = Vec3.FromArray(w.TipLeading);
            Vec3 root = (a + b) / 2, along = (c + e) / 2 - root;
            along = new Vec3(along.X, along.Y, 0);
            double t = Vec3.Dot(at - root, along) / Math.Max(1e-9, Vec3.Dot(along, along));
            t = Math.Max(0, Math.Min(1, t));
            return Vec3.Distance(Vec3.Lerp(a, e, t), Vec3.Lerp(b, c, t));
        }

        /// <summary>How hard the plane is to turn, from its size and weight and how real planes spread theirs (Raymer's radii of gyration).</summary>
        private void Inertia()
        {
            bool prop = _d.Engines.Any(IsProp); double m = _r.EmptyMassKg;
            double x = prop ? 0.25 : 0.23, y = 0.38, z = prop ? 0.39 : 0.5;
            RollInertia = m * Math.Pow(Span * x / 2, 2); PitchInertia = m * Math.Pow(LengthM * y / 2, 2); YawInertia = m * Math.Pow((Span + LengthM) / 2 * z / 2, 2);
        }

        private static bool IsProp(EngineDef e) => (e.Type ?? "").EndsWith("prop", StringComparison.Ordinal);

        // ---- writing

        private static string N(double v) => (Math.Abs(v) < 1e-9 ? 0 : v).ToString("0.######", CultureInfo.InvariantCulture);
        private static string X(string s) => SecurityElement.Escape(s) ?? "";
        private static string At(string tag, Vec3 p) => $"<location {tag}unit=\"M\"> <x> {N(-p.Z)} </x> <y> {N(p.X)} </y> <z> {N(p.Y)} </z> </location>";
        private const double SlugFt2 = 0.737562149, Lbs = 2.20462262, Ft = 3.2808399;

        /// <summary>How fast the plane may roll (radians a second): what a pilot of its kind asks for.</summary>
        private double RollRate => StickFeel.RollRate(_d.Handling, GMost);
        private double GMost => _p.GLimit > 0 ? _p.GLimit : 9;
        /// <summary>The angle the wing lets go at, from the lift it has to give.</summary>
        public double StallAngle => (MostLift - LiftAtZero) / LiftSlope;

        private void Write()
        {
            var s = new StringBuilder();
            void L(string line) => s.Append(line).Append('\n');
            L("<?xml version=\"1.0\"?>");
            L($"<fdm_config name=\"{X(_d.Name)}\" version=\"2.0\" release=\"BETA\">");
            L(" <fileheader>");
            if (!string.IsNullOrWhiteSpace(_d.Author)) L($"  <author>{X(_d.Author)}</author>");
            L("  <description>Written by OpenPlane from the plane's shape. Lift, drag, thrust and fuel are the app's own numbers.</description>");
            L(" </fileheader>");
            Metrics(L); Wheels(L); Propulsion(L); FlightControl(L); Aerodynamics(L);
            L("</fdm_config>");
            Files.Insert(0, (Id + ".xml", s.ToString()));
        }

        private void Metrics(Action<string> L)
        {
            var com = Vec3.FromArray(_r.CenterOfMass); var eye = Vec3.FromArray(_d.Cockpit?.Eye ?? _d.Cockpit?.Position ?? _r.CenterOfMass);
            L(" <metrics>");
            L($"  <wingarea unit=\"M2\"> {N(Area)} </wingarea>"); L($"  <wingspan unit=\"M\"> {N(Span)} </wingspan>"); L($"  <chord unit=\"M\"> {N(Chord)} </chord>");
            L("  " + At("name=\"AERORP\" ", new Vec3(0, com.Y, _r.NeutralPointZ))); L("  " + At("name=\"EYEPOINT\" ", eye)); L("  " + At("name=\"VRP\" ", Vec3.Zero));
            L(" </metrics>");
            // The fuel is a tank of its own; the empty plane's balance is what is left without it.
            var fuel = _r.MassBreakdown.FirstOrDefault(i => i.Name == "Fuel"); var fuelAt = fuel != null ? Vec3.FromArray(fuel.Position) : com;
            _tank = new Vec3(0, fuelAt.Y, fuelAt.Z);
            var empty = _r.FuelMassKg > 0 && _r.EmptyMassKg > 0 ? (com * _r.GrossMassKg - _tank * _r.FuelMassKg) / _r.EmptyMassKg : com;
            L(" <mass_balance>");
            L($"  <ixx unit=\"KG*M2\"> {N(RollInertia)} </ixx>"); L($"  <iyy unit=\"KG*M2\"> {N(PitchInertia)} </iyy>"); L($"  <izz unit=\"KG*M2\"> {N(YawInertia)} </izz>");
            L("  <ixz unit=\"KG*M2\"> 0 </ixz>"); L($"  <emptywt unit=\"KG\"> {N(_r.EmptyMassKg)} </emptywt>");
            L("  " + At("name=\"CG\" ", new Vec3(0, empty.Y, empty.Z)));
            L(" </mass_balance>");
        }
        private Vec3 _tank;

        private void Wheels(Action<string> L)
        {
            L(" <ground_reactions>");
            var com = Vec3.FromArray(_r.CenterOfMass); double m = _r.GrossMassKg, g = FlightModel.Gravity;
            var wheels = _d.Gear.ToList();
            double front = wheels.Count > 0 ? wheels.Max(w => w.Position[2]) : 0, back = wheels.Count > 0 ? wheels.Min(w => w.Position[2]) : 0;
            foreach (var (w, i) in wheels.Select((w, i) => (w, i)))
            {
                // Its share of the weight: by the lever to the wheels in front of and behind the balance point.
                bool ahead = w.Position[2] > com.Z; var same = wheels.Count(o => (o.Position[2] > com.Z) == ahead);
                double share = front - back < 0.3 ? 1.0 / wheels.Count : Math.Max(0.05, Math.Min(0.95, ahead ? (com.Z - back) / (front - back) : (front - com.Z) / (front - back))) / same;
                double load = share * m * g, sink = Math.Max(0.04, Math.Min(0.15, (w.Travel > 0 ? w.Travel : 0.25) * 0.3)), spring = load / sink;
                double bottom = w.Position[1] - w.StrutLength - w.WheelRadius - sink;   // standing, it is where the picture has it
                bool steers = w.Steerable && !w.Skid;
                L($"  <contact type=\"BOGEY\" name=\"{(w.Skid ? "SKID" : steers ? "NOSE" : "WHEEL")}_{i}\">");
                L("   " + At("", new Vec3(w.Position[0], bottom, w.Position[2])));
                L($"   <static_friction> 0.8 </static_friction> <dynamic_friction> 0.5 </dynamic_friction> <rolling_friction> {(w.Skid ? "0.4" : "0.02")} </rolling_friction>");
                L($"   <spring_coeff unit=\"N/M\"> {N(spring)} </spring_coeff> <damping_coeff unit=\"N/M/SEC\"> {N(0.9 * Math.Sqrt(spring * share * m))} </damping_coeff>");
                L($"   <max_steer unit=\"DEG\"> {(steers ? "45" : "0")} </max_steer> <brake_group> {(steers || w.Skid || !w.Brakes ? "NONE" : w.Position[0] < -0.05 ? "LEFT" : w.Position[0] > 0.05 ? "RIGHT" : "CENTER")} </brake_group>");
                L($"   <retractable> {(w.Retractable && !w.Skid ? 1 : 0)} </retractable>");
                L("  </contact>");
            }
            // What touches when it goes wrong: nose, tail, belly and wing tips.
            double hard = m * g / 0.05; var tips = _d.Wings.Where(DesignStats.IsHorizontal).SelectMany(w => new[] { w.TipLeading, w.TipTrailing }).ToList();
            var points = new List<(string, Vec3)>();
            foreach (var b in _d.Fuselages.OrderByDescending(x => x.FrontalArea).Take(1))
            {
                double y = (b.BoundsMin[1] + b.BoundsMax[1]) / 2;
                points.Add(("NOSE_TIP", new Vec3(0, y, b.BoundsMax[2]))); points.Add(("TAIL", new Vec3(0, y, b.BoundsMin[2]))); points.Add(("BELLY", new Vec3(0, b.BoundsMin[1], com.Z)));
            }
            if (tips.Count > 0) { points.Add(("LEFT_TIP", Vec3.FromArray(tips.OrderBy(t => t[0]).First()))); points.Add(("RIGHT_TIP", Vec3.FromArray(tips.OrderBy(t => -t[0]).First()))); }
            foreach (var (name, p) in points)
            {
                L($"  <contact type=\"STRUCTURE\" name=\"{name}\">"); L("   " + At("", p));
                L($"   <static_friction> 0.6 </static_friction> <dynamic_friction> 0.4 </dynamic_friction> <spring_coeff unit=\"N/M\"> {N(hard)} </spring_coeff> <damping_coeff unit=\"N/M/SEC\"> {N(0.7 * Math.Sqrt(hard * m))} </damping_coeff>");
                L("  </contact>");
            }
            L(" </ground_reactions>");
            if (wheels.Count == 0) Notes.Add("The plane has no wheels, so in FlightGear it has to start in the air.");
        }

        private static readonly double[] Machs = { 0, 0.2, 0.4, 0.6, 0.8, 1, 1.2, 1.4, 1.6, 1.8, 2, 2.4, 2.8, 3.2, 3.6, 4, 5 };
        private static readonly double[] PropMachs = { 0, 0.05, 0.1, 0.15, 0.2, 0.25, 0.3, 0.4, 0.5, 0.6, 0.7, 0.8 };
        private static readonly double[] Heights = { 0, 2000, 4000, 6000, 8000, 10000, 12000, 15000, 18000, 21000 };

        private void Propulsion(Action<string> L)
        {
            var made = new Dictionary<string, string>(); int lifts = 0, props = 0;
            L(" <propulsion>");
            foreach (var e in _d.Engines.Where(e => e.MaxThrustN > 0 || e.PowerKw > 0))
            {
                if (e.ThrustDirection.Length == 3 && Math.Abs(Vec3.FromArray(e.ThrustDirection).Normalized.Z) < 0.5) { lifts++; continue; }
                if (IsProp(e)) props++;
                string key = $"{e.Type}|{e.MaxThrustN}|{e.AfterburnerThrustN}|{e.PowerKw}|{e.PropDiameterM}";
                if (!made.TryGetValue(key, out var file)) { made[key] = file = Id + "-engine" + (made.Count > 0 ? "-" + (made.Count + 1) : ""); Files.Add(("Engines/" + file + ".xml", Engine(e, file))); }
                _engines.Add(file);
                L($"  <engine file=\"{file}\"> <feed>0</feed>"); L("   <thruster file=\"direct\"> " + At("", Vec3.FromArray(e.Position)) + " <orient unit=\"DEG\"> <pitch> 0 </pitch> <roll> 0 </roll> <yaw> 0 </yaw> </orient> </thruster>"); L("  </engine>");
            }
            if (made.Count > 0) Files.Add(("Engines/direct.xml", "<?xml version=\"1.0\"?>\n<direct name=\"Direct\">\n</direct>\n"));
            double fuel = Math.Max(1, _r.FuelMassKg);
            L("  <tank type=\"FUEL\" number=\"0\"> " + At("", _tank) + $" <capacity unit=\"KG\"> {N(fuel)} </capacity> <contents unit=\"KG\"> {N(_r.FuelMassKg)} </contents> <type> JET-A </type> </tank>");
            L(" </propulsion>");
            if (lifts > 0 || _d.Engines.Any(e => e.Hover == true || e.TiltPivot != null) || _d.HoverNozzles?.Count > 0) Notes.Add("Hovering isn't in the FlightGear version: there the plane takes off and lands like any other.");
            if (props > 0) Notes.Add("The propeller's pull is right, but FlightGear shows its engine's instruments like a jet's.");
        }

        private readonly Dictionary<string, string> _fuelBack = new Dictionary<string, string>(); private readonly List<string> _engines = new List<string>();

        private string Engine(EngineDef e, string name)
        {
            var machs = IsProp(e) ? PropMachs : Machs; double full = Performance.ThrustOf(e, 0, 0, false); bool burner = e.AfterburnerThrustN > e.MaxThrustN;
            // A ramjet has nothing standing still: count from what it gives at its best.
            double most = machs.Max(m => Performance.ThrustOf(e, m * Performance.Atmosphere(0).a, 0, false)); if (full < 0.5 * most) full = most;
            double wet = burner ? e.AfterburnerThrustN : full; const double idle = 0.04;
            var s = new StringBuilder();
            string Table(Func<double, double, double> value)
            {
                var t = new StringBuilder("   <table>\n    <independentVar lookup=\"row\">velocities/mach</independentVar>\n    <independentVar lookup=\"column\">position/h-sl-meters</independentVar>\n    <tableData>\n          ");
                foreach (var h in Heights) t.Append(N(h).PadLeft(8));
                foreach (var m in machs) { t.Append("\n     ").Append(N(m).PadLeft(5)); foreach (var h in Heights) t.Append(Math.Round(value(m, h), 4).ToString("0.0000", CultureInfo.InvariantCulture).PadLeft(8)); }
                return t.Append("\n    </tableData>\n   </table>\n").ToString();
            }
            double Share(double m, double h, bool ab) => Performance.ThrustOf(e, m * Performance.Atmosphere(h).a, h, ab) / (ab ? wet : full);
            // Pounds an hour for a pound of thrust, by speed and height (JSBSim takes a table as it is; only a plain number gets its own corrections).
            double PerN(double m, double h, bool ab)
            {
                double v = m * Performance.Atmosphere(h).a, t = Performance.ThrustOf(e, v, h, ab);
                if (EngineCurves.IsElectric(e)) return 0;   // a battery weighs the same empty
                if (e.Made() is { } made) return made.Table.Thrust(m, h, ab) > 1 ? made.Table.Fuel(m, h, ab) / made.Table.Thrust(m, h, ab) : 0;
                if (e.MadeProp() is { } prop) return t > 1 ? prop.At(h, v).Fuel * (e.PowerKw!.Value / prop.PowerKw) / t : 0;
                if (e.MadeRam() != null || e.MadeRocket() != null) return t > 1 ? Performance.FullFuel(e, m, h, false) / t : 0;
                if (!IsProp(e)) return EngineCurves.Burn(e.Type, m, ab, burner);
                double sigma = Performance.Atmosphere(h).rho / FlightModel.SeaLevelDensity, lapse = e.Type == "turboprop" ? Math.Pow(sigma, 0.7) : Math.Max(0, 1.132 * sigma - 0.132);
                return t > 1 ? EngineCurves.Burn(e.Type, m, ab) * (e.PowerKw ?? 0) * 1000 * lapse / t : 0;
            }
            string Burn(bool ab)
            {
                return Table((m, h) => PerN(m, h, ab) * 3600 * 9.80665);
            }
            s.Append($"<?xml version=\"1.0\"?>\n<!-- {X(e.Title ?? name)}, written by OpenPlane: thrust and fuel are the app's own numbers. -->\n<turbine_engine name=\"{name}\">\n");
            s.Append($" <milthrust unit=\"N\"> {N(full)} </milthrust>\n"); if (burner) s.Append($" <maxthrust unit=\"N\"> {N(wet)} </maxthrust>\n");
            s.Append($" <bypassratio> {(e.Design != null ? N(e.Design.Bypass) : burner ? "0.4" : e.Type == "turbofan" ? "4" : "0")} </bypassratio>\n <tsfc>\n{Burn(false)} </tsfc>\n"); if (burner) s.Append($" <atsfc>\n{Burn(true)} </atsfc>\n");
            // JSBSim lets a jet engine burn no less than this (pounds an hour), a guess for big ones; a small one gets the rest back into its tank.
            double least = 107 * Math.Pow(full / 4.4482216, 0.2), most0 = full / 4.4482216 * PerN(0, 0, false) * 3600 * 9.80665;
            if (least > 0.25 * most0) _fuelBack[name] = $"<max> <value>0</value> <difference> <property>propulsion/engine[#]/fuel-flow-rate-pps</property> <max> <value>{N(0.08 * most0 / 3600)}</value> <quotient> <product> <property>propulsion/engine[#]/thrust-lbs</property>\n{Burn(false)} </product> <value>3600</value> </quotient> </max> </difference> </max>";
            s.Append($" <idlen1> 30 </idlen1>\n <idlen2> 60 </idlen2>\n <maxn1> 100 </maxn1>\n <maxn2> 100 </maxn2>\n <augmented> {(burner ? 1 : 0)} </augmented>\n <augmethod> 1 </augmethod>\n <injected> 0 </injected>\n");
            s.Append(" <function name=\"IdleThrust\">\n").Append(Table((m, h) => idle * Share(m, h, false))).Append(" </function>\n");
            s.Append(" <function name=\"MilThrust\">\n").Append(Table((m, h) => { double k = Share(m, h, false); return (k - idle * k) / (1 - idle * k); })).Append(" </function>\n");
            if (burner) s.Append(" <function name=\"AugThrust\">\n").Append(Table((m, h) => Share(m, h, true))).Append(" </function>\n");
            return s.Append("</turbine_engine>\n").ToString();
        }

        private void FlightControl(Action<string> L)
        {
            // How quickly it answers: small planes fast, big ones slowly.
            double w = Math.Max(0.8, Math.Min(3, 2.5 * Math.Sqrt(15 / Math.Max(LengthM, Span)))), stall = StallAngle;
            // The design's own feel: how much quicker the nose, the roll and the rudder answer than usual, and the computer's share.
            var answer = StickFeel.Answer(_d.Handling); double wp = w * answer[0], wr = w * answer[1], wy = w * answer[2], share = StickFeel.Computer(_d.Handling);
            if (_d.Handling?.AoaLimitDeg > 0) stall = Math.Min(stall, _d.Handling.AoaLimitDeg * Math.PI / 180);
            string P(string p) => $"<property>{p}</property>"; string V(double v) => $"<value>{N(v)}</value>";
            string Sum(params string[] a) => "<sum>" + string.Concat(a) + "</sum>"; string Mul(params string[] a) => "<product>" + string.Concat(a) + "</product>";
            string Div(string a, string b) => "<quotient>" + a + b + "</quotient>"; string Less(params string[] a) => "<difference>" + string.Concat(a) + "</difference>";
            string Max(string a, string b) => "<max>" + a + b + "</max>"; string Min(string a, string b) => "<min>" + a + b + "</min>";
            void F(string name, string body, double? lo = null, double? hi = null)
            {
                L($"   <fcs_function name=\"{name}\"> <function> {body} </function>" + (lo != null ? $" <clipto> <min> {N(lo.Value)} </min> <max> {N(hi!.Value)} </max> </clipto>" : "") + " </fcs_function>");
            }
            string force = Max(Mul(P("aero/qbar-psf"), P("metrics/Sw-sqft")), V(1));   // pounds for a coefficient of 1
            L(" <flight_control name=\"FCS\">");
            L("  <channel name=\"On the ground\">");
            L("   <switch name=\"fcs/flying\"> <default value=\"1\"/> <test logic=\"OR\" value=\"0\"> gear/wow eq 1 </test> </switch>");
            L("  </channel>");

            L("  <!-- Stick back asks for more g, up to the plane's limit or the angle its wing lets go at. Hands off, it holds its path. -->");
            L("  <channel name=\"Pitch\">");
            F("fcs/stick-back", Mul(V(-1), Sum(P("fcs/elevator-cmd-norm"), P("fcs/pitch-trim-cmd-norm"))), -1, 1);
            // Hands off it keeps the path it had when the stick was let go, in a turn too (up to 60 degrees of bank).
            L("   <switch name=\"fcs/path-held-rad\"> <default value=\"fcs/path-held-rad\"/> <test logic=\"OR\" value=\"flight-path/gamma-rad\"> \n     fcs/stick-back gt 0.03\n     fcs/stick-back lt -0.03\n     fcs/flying eq 0\n     simulation/sim-time-sec lt 0.5\n    </test> </switch>");
            F("fcs/path-g", Mul(V(0.08), P("velocities/vt-fps"), Less(P("fcs/path-held-rad"), P("flight-path/gamma-rad"))), -0.4, 0.4);
            F("fcs/level-g", Sum(P("fcs/path-g"), Mul("<cos>" + P("flight-path/gamma-rad") + "</cos>", "<table> <independentVar lookup=\"row\">attitude/phi-rad</independentVar> <tableData>\n     -3.1416 -1\n     -2.0944 -0.5\n     -1.5708 0\n     -1.3 1.05\n     -1.0472 2\n     -0.7854 1.4142\n     -0.5236 1.1547\n     -0.2618 1.0353\n     0 1\n     0.2618 1.0353\n     0.5236 1.1547\n     0.7854 1.4142\n     1.0472 2\n     1.3 1.05\n     1.5708 0\n     2.0944 -0.5\n     3.1416 -1\n    </tableData> </table>")));
            F("fcs/wanted-g", Sum(P("fcs/level-g"), Mul(Max(P("fcs/stick-back"), V(0)), Less(V(GMost), P("fcs/level-g"))), Mul(Min(P("fcs/stick-back"), V(0)), Sum(V(GMost / 3), P("fcs/level-g")))));
            L("   <lag_filter name=\"fcs/pitch-slow\"> <input>fcs/pitch-pos-norm</input> <c1> 2 </c1> </lag_filter>");
            F("fcs/wanted-alpha-rad", Div(Less(Div(Mul(P("fcs/wanted-g"), P("inertia/weight-lbs")), force), V(LiftAtZero), Mul(V(FlapLift), P("fcs/flap-pos-norm")), Mul(V(PitchLift), P("fcs/pitch-slow"))), V(LiftSlope)), -0.6 * stall, 0.97 * stall);
            // The turn that angle really gives: at low speed the wing can't make the g that was asked for.
            F("fcs/given-g", Div(Mul(force, Sum(V(LiftAtZero), Mul(V(LiftSlope), P("fcs/wanted-alpha-rad")), Mul(V(FlapLift), P("fcs/flap-pos-norm")), Mul(V(PitchLift), P("fcs/pitch-slow")))), P("inertia/weight-lbs")));
            F("fcs/wanted-q-rad_sec", Div(Mul(V(32.174), Less(P("fcs/given-g"), Mul("<cos>" + P("flight-path/gamma-rad") + "</cos>", "<cos>" + P("attitude/phi-rad") + "</cos>"))), Max(P("velocities/vt-fps"), V(60))));
            // How far the balance point is ahead of the neutral point, in wing chords. What the plane does by itself to come back is left to it
            // (a control that has to move first would only be late); only what runs away is held. The stiffer it is, the more its swinging is damped.
            F("fcs/margin", Div(Less(V(-_r.NeutralPointZ * Ft * 12), P("inertia/cg-x-in")), Mul(V(12), P("metrics/cbarw-ft"))));
            F("fcs/pitch-damp", Min(V(15), Mul(V(1.6), $"<pow> {Sum(V(wp * wp), Div(Mul(Max(P("fcs/margin"), V(0)), V(LiftSlope), force, P("metrics/cbarw-ft")), P("inertia/iyy-slugs_ft2")))} {V(0.5)} </pow>")));
            F("fcs/pitch-accel", Less(Mul(V(wp * wp), Less(P("fcs/wanted-alpha-rad"), P("aero/alpha-rad"))), Mul(P("fcs/pitch-damp"), Less(P("velocities/q-aero-rad_sec"), P("fcs/wanted-q-rad_sec")))));
            // The push of the tail that gives that turn, after what the wing, the turning itself and the engines already do.
            F("fcs/pitch-wanted", Div(Less(Div(Less(Mul(P("inertia/iyy-slugs_ft2"), P("fcs/pitch-accel")), P("moments/m-prop-lbsft")), Mul(force, P("metrics/cbarw-ft"))),
                V(PitchAtZero), Mul(V(FlapPitch), P("fcs/flap-pos-norm")), Mul(V(PitchDamping), P("aero/ci2vel"), P("velocities/q-aero-rad_sec")),
                Mul(V(-1), Max(P("fcs/margin"), V(0)), Sum(V(LiftAtZero), Mul(V(LiftSlope), P("fcs/wanted-alpha-rad")))), Mul(V(-1), Min(P("fcs/margin"), V(0)), P("aero/coefficient/wing-lift"))), V(Math.Max(0.02, PitchPower))), -1, 1);
            if (share < 1) F("fcs/pitch-shared", Sum(Mul(V(share), P("fcs/pitch-wanted")), Mul(V(1 - share), P("fcs/stick-back"))), -1, 1);
            L($"   <switch name=\"fcs/pitch-asked\"> <default value=\"fcs/stick-back\"/> <test value=\"{(share < 1 ? "fcs/pitch-shared" : "fcs/pitch-wanted")}\"> fcs/flying eq 1 </test> </switch>");
            L("   <lag_filter name=\"fcs/pitch-pos-norm\"> <input>fcs/pitch-asked</input> <c1> 25 </c1> <clipto> <min> -1 </min> <max> 1 </max> </clipto> </lag_filter>");
            L("   <pure_gain name=\"fcs/elevator-out\"> <input>fcs/pitch-pos-norm</input> <gain> -1 </gain> <output>fcs/elevator-pos-norm</output> </pure_gain>");
            L("  </channel>");

            L("  <channel name=\"Roll\">");
            F("fcs/stick-right", Sum(P("fcs/aileron-cmd-norm"), P("fcs/roll-trim-cmd-norm")), -1, 1);
            F("fcs/roll-wanted", Div(Less(Div(Mul(P("inertia/ixx-slugs_ft2"), V(1.6 * wr), Less(Mul(V(RollRate), P("fcs/stick-right")), P("velocities/p-aero-rad_sec"))), Mul(force, P("metrics/bw-ft"))),
                Mul(V(RollDamping * RollRate), P("aero/bi2vel"), P("fcs/stick-right")), Mul(V(RollFromSlip), P("aero/beta-rad")), Mul(V(RollFromYaw), P("aero/bi2vel"), P("velocities/r-aero-rad_sec"))), V(Math.Max(0.004, RollPower))), -1, 1);
            L("   <switch name=\"fcs/roll-asked\"> <default value=\"fcs/stick-right\"/> <test value=\"fcs/roll-wanted\"> fcs/flying eq 1 </test> </switch>");
            L("   <lag_filter name=\"fcs/roll-pos-norm\"> <input>fcs/roll-asked</input> <c1> 25 </c1> <clipto> <min> -1 </min> <max> 1 </max> </clipto> <output>fcs/right-aileron-pos-norm</output> </lag_filter>");
            L("   <pure_gain name=\"fcs/aileron-out\"> <input>fcs/roll-pos-norm</input> <gain> 1 </gain> <output>fcs/left-aileron-pos-norm</output> </pure_gain>");
            L("  </channel>");

            L("  <!-- FlightGear gives minus the pedal here. Feet off, the flight computer keeps the nose in the wind. -->");
            L("  <channel name=\"Yaw\">");
            F("fcs/pedal-right", Mul(V(-1), Sum(P("fcs/rudder-cmd-norm"), P("fcs/yaw-trim-cmd-norm"))), -1, 1);
            double comesBack = Math.Max(0, YawFromSlip), runsAway = Math.Min(0, YawFromSlip);
            F("fcs/yaw-damp", Min(V(8), Mul(V(1.4), $"<pow> {Sum(V(wy * wy), Div(Mul(V(comesBack), force, P("metrics/bw-ft")), P("inertia/izz-slugs_ft2")))} {V(0.5)} </pow>")));
            F("fcs/yaw-accel", Sum(Mul(V(wy * wy), Sum(P("aero/beta-rad"), Mul(V(0.14), P("fcs/pedal-right")))), Mul(P("fcs/yaw-damp"), P("aero/betadot-rad_sec"))));
            F("fcs/yaw-wanted", Div(Less(Div(Mul(P("inertia/izz-slugs_ft2"), P("fcs/yaw-accel")), Mul(force, P("metrics/bw-ft"))),
                Mul(V(-0.14 * comesBack), P("fcs/pedal-right")), Mul(V(runsAway), P("aero/beta-rad")), Mul(V(YawDamping), P("aero/bi2vel"), P("velocities/r-aero-rad_sec")), Mul(V(YawFromRoll), P("aero/bi2vel"), P("velocities/p-aero-rad_sec"))), V(Math.Max(0.004, YawPower))), -1, 1);
            L("   <switch name=\"fcs/yaw-asked\"> <default value=\"fcs/pedal-right\"/> <test value=\"fcs/yaw-wanted\"> fcs/flying eq 1 </test> </switch>");
            L("   <lag_filter name=\"fcs/yaw-pos-norm\"> <input>fcs/yaw-asked</input> <c1> 25 </c1> <clipto> <min> -1 </min> <max> 1 </max> </clipto> </lag_filter>");
            L("   <pure_gain name=\"fcs/rudder-out\"> <input>fcs/yaw-pos-norm</input> <gain> -1 </gain> <output>fcs/rudder-pos-norm</output> </pure_gain>");
            L("  </channel>");

            L("  <channel name=\"Flaps, wheels and airbrake\">");
            void Slow(string name, string from, string to, double seconds) => L($"   <kinematic name=\"{name}\"> <input>{from}</input> <traverse> <setting> <position> 0 </position> <time> 0 </time> </setting> <setting> <position> 1 </position> <time> {N(seconds)} </time> </setting> </traverse> <output>{to}</output> </kinematic>");
            Slow("fcs/flaps-move", "fcs/flap-cmd-norm", "fcs/flap-pos-norm", 4);
            if (_d.Gear.Any(g => g.Retractable && !g.Skid)) Slow("gear/gear-move", "gear/gear-cmd-norm", "gear/gear-pos-norm", 5);
            Slow("fcs/airbrake-move", "fcs/speedbrake-cmd-norm", "fcs/speedbrake-pos-norm", 1.5);
            L("  </channel>");
            var back = _engines.Select((e, i) => _fuelBack.TryGetValue(e, out var f) ? f.Replace("#", i.ToString(CultureInfo.InvariantCulture)) : null).Where(f => f != null).ToArray();
            if (back.Length > 0)
            {
                L("  <!-- JSBSim's jet engines never burn less than a big one does idling; what a small one doesn't need goes back into the tank. -->");
                L("  <channel name=\"Fuel\">"); F("fcs/fuel-back-pps", back.Length > 1 ? Sum(back!) : back[0]!); L("   <pure_gain name=\"fcs/fuel-back\"> <input>fcs/fuel-back-pps</input> <gain> 1 </gain> <output>propulsion/tank[0]/external-flow-rate-pps</output> </pure_gain>"); L("  </channel>");
            }
            L(" </flight_control>");
        }

        private void Aerodynamics(Action<string> L)
        {
            string P(string p) => $"<property>{p}</property>"; string V(double v) => $"<value>{N(v)}</value>";
            string Force(params string[] by) => "<product>" + P("aero/qbar-psf") + P("metrics/Sw-sqft") + string.Concat(by) + "</product>";
            void F(string name, string what, string body) => L($"   <function name=\"aero/coefficient/{name}\"> <description> {what} </description> {body} </function>");
            string Table(string by, IEnumerable<(double x, double y)> rows) => $"<table> <independentVar lookup=\"row\">{by}</independentVar> <tableData>\n" + string.Join("\n", rows.Select(r => $"     {N(r.x)}  {N(r.y)}")) + "\n    </tableData> </table>";
            double cd0 = _p.ZeroLiftDrag, k = _p.InducedDragFactor;
            L(" <aerodynamics>");
            L("  <!-- Lift of the wings by the angle to the wind: straight up to the stall, then a flat plate's. -->");
            F("wing-lift", "Lift coefficient of the wings", Table("aero/alpha-rad", Lift()));
            F("all-lift", "Lift coefficient with flaps and controls", $"<sum> {P("aero/coefficient/wing-lift")} <product> {V(FlapLift)} {P("fcs/flap-pos-norm")} </product> <product> {V(PitchLift)} {P("fcs/pitch-pos-norm")} </product> </sum>");
            L("  <axis name=\"LIFT\">"); F("lift", "Lift", Force(P("aero/coefficient/all-lift"))); L("  </axis>");
            L("  <axis name=\"DRAG\">");
            F("drag-skin", "Skin and shape, and the shock near the speed of sound", Force(Table("velocities/mach", new[] { 0, 0.85, 0.9, 0.95, 1, 1.05, 1.1, 1.2, 1.4, 1.7, 2, 2.5, 3, 4, 5 }.Select(m => (m, cd0 + _p.ShockDragPeak * Performance.ShockShare(m))))));
            F("drag-lift", "The price of lift", Force(V(k), P("aero/coefficient/all-lift"), P("aero/coefficient/all-lift")));
            F("drag-stall", "Air that has let go of the wing", Force(Table("aero/alpha-rad", StallDrag(k))));
            F("drag-slip", "Flying sideways", Force(V(1.0), P("aero/beta-rad"), P("aero/beta-rad")));
            F("drag-gear", "Wheels out", Force(V(GearDrag()), P(_d.Gear.Any(g => g.Retractable && !g.Skid) ? "gear/gear-pos-norm" : "gear/gear-cmd-norm")));
            F("drag-flaps", "Flaps", Force(V(FlapDrag), P("fcs/flap-pos-norm")));
            F("drag-brake", "Airbrake", Force(V(BrakeDrag > 0 ? BrakeDrag : 0.03), P("fcs/speedbrake-pos-norm")));
            L("  </axis>");
            L("  <axis name=\"SIDE\">"); F("side-slip", "Side force of the fins and body", Force(V(SideSlope), P("aero/beta-rad"))); F("side-rudder", "Side force of the rudder", Force(V(YawSide), P("fcs/yaw-pos-norm"))); L("  </axis>");
            string b = P("metrics/bw-ft"), c = P("metrics/cbarw-ft"), pp = P("aero/bi2vel") + P("velocities/p-aero-rad_sec"), qq = P("aero/ci2vel") + P("velocities/q-aero-rad_sec"), rr = P("aero/bi2vel") + P("velocities/r-aero-rad_sec");
            L("  <axis name=\"ROLL\">");
            F("roll-slip", "Rolls away from a wind from the side", Force(b, V(RollFromSlip), P("aero/beta-rad"))); F("roll-damp", "Resists rolling", Force(b, V(RollDamping), pp)); F("roll-yaw", "Rolls when it yaws", Force(b, V(RollFromYaw), rr)); F("roll-stick", "Stick right", Force(b, V(RollPower), P("fcs/roll-pos-norm")));
            L("  </axis>");
            L("  <!-- About the neutral point, so the angle to the wind alone turns nothing: the lift there and the balance point do. -->");
            L("  <axis name=\"PITCH\">");
            F("pitch-zero", "From the wings' own angles", Force(c, V(PitchAtZero))); F("pitch-damp", "Resists pitching", Force(c, V(PitchDamping), qq)); F("pitch-stick", "Stick back", Force(c, V(PitchPower), P("fcs/pitch-pos-norm"))); F("pitch-flaps", "Flaps", Force(c, V(FlapPitch), P("fcs/flap-pos-norm")));
            L("  </axis>");
            L("  <axis name=\"YAW\">");
            F("yaw-slip", "Turns into the wind", Force(b, V(YawFromSlip), P("aero/beta-rad"))); F("yaw-damp", "Resists yawing", Force(b, V(YawDamping), rr)); F("yaw-roll", "Yaws when it rolls", Force(b, V(YawFromRoll), pp)); F("yaw-pedal", "Right pedal", Force(b, V(YawPower), P("fcs/yaw-pos-norm")));
            L("  </axis>");
            L(" </aerodynamics>");
        }

        private double GearDrag() => _d.Gear.Sum(g => 1.0 * (2 * g.WheelRadius * 0.4 * g.WheelRadius + 0.12 * g.StrutLength)) / Area;

        private IEnumerable<(double, double)> Lift()
        {
            double up = StallAngle, down = (-0.8 * MostLift - LiftAtZero) / LiftSlope, r = Math.PI / 180;
            double Plate(double a) => 1.05 * Math.Sin(2 * a);
            for (double a = -180; a < down / r - 12; a += 15) yield return (a * r, Plate(a * r));
            yield return (down - 10 * r, Plate(down - 10 * r));
            yield return (down, -0.8 * MostLift);
            yield return (0, LiftAtZero);
            yield return (up * 0.9, LiftAtZero + LiftSlope * up * 0.9);
            yield return (up, MostLift * 0.985);
            yield return (up + 4 * r, MostLift * 0.9);
            yield return (up + 14 * r, Math.Min(MostLift * 0.9, Math.Max(0.75, Plate(up + 14 * r))));
            for (double a = Math.Ceiling((up / r + 18) / 15) * 15; a <= 180; a += 15) yield return (a * r, Plate(a * r));
        }

        private IEnumerable<(double, double)> StallDrag(double k)
        {
            double up = StallAngle, down = (0.8 * MostLift + LiftAtZero) / LiftSlope, r = Math.PI / 180;
            double Extra(double a) => Math.Max(0, 1.9 * Math.Pow(Math.Sin(a), 2) - k * Math.Pow(1.05 * Math.Sin(2 * a), 2));
            for (double a = -180; a < -down / r - 12; a += 15) yield return (a * r, Extra(a * r));
            yield return (-down - 10 * r, Extra(-down - 10 * r)); yield return (-down, 0); yield return (up, 0); yield return (up + 14 * r, Extra(up + 14 * r));
            for (double a = Math.Ceiling((up / r + 18) / 15) * 15; a <= 180; a += 15) yield return (a * r, Extra(a * r));
        }
    }
}
