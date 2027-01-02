using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;
using OpenPlane.Core.Physics;

namespace OpenPlane.Core.Builder.Models
{
    using Math = System.Math;

    /// <summary>
    /// Everything the flight inside the app needs to know about a plane, in metres, kilograms, seconds and radians: the same sums as the FlightGear file
    /// (<see cref="FlightGearData"/>). Places are the plane's own: x right, y up, z forward.
    /// </summary>
    public sealed class FlightNumbers
    {
        public string Name { get; set; } = "";
        public double Area { get; set; }
        public double Span { get; set; }
        public double Chord { get; set; }
        public double Length { get; set; }
        public double EmptyKg { get; set; }
        public double FuelKg { get; set; }
        /// <summary>Balance point empty (y, z), the tank's place and the neutral point's z.</summary>
        public double[] Empty { get; set; } = new double[2];
        public double[] Tank { get; set; } = new double[2];
        public double Neutral { get; set; }
        /// <summary>Roll, pitch and yaw (kg m²).</summary>
        public double[] Inertia { get; set; } = new double[3];
        public double[] Eye { get; set; } = new double[3];

        public double LiftSlope { get; set; }
        public double LiftAtZero { get; set; }
        public double MostLift { get; set; }
        /// <summary>The angle the flight computer lets it go to.</summary>
        public double AlphaLimit { get; set; }
        public double[][] Lift { get; set; } = new double[0][];
        public double[][] StallDrag { get; set; } = new double[0][];
        /// <summary>Drag of the skin and the shock, by Mach number.</summary>
        public double[][] SkinDrag { get; set; } = new double[0][];
        public double DragOfLift { get; set; }
        public double GearDrag { get; set; }
        public double FlapLift { get; set; }
        public double FlapDrag { get; set; }
        public double FlapPitch { get; set; }
        public double BrakeDrag { get; set; }
        public double SideSlope { get; set; }
        public double PitchAtZero { get; set; }
        public double PitchPower { get; set; }
        public double PitchLift { get; set; }
        public double PitchDamping { get; set; }
        public double RollPower { get; set; }
        public double RollDamping { get; set; }
        public double RollFromSlip { get; set; }
        public double RollFromYaw { get; set; }
        public double YawPower { get; set; }
        public double YawSide { get; set; }
        public double YawDamping { get; set; }
        public double YawFromSlip { get; set; }
        public double YawFromRoll { get; set; }

        public double GMost { get; set; }
        /// <summary>The fastest roll the computer gives (radians a second), and how quickly the plane answers.</summary>
        public double RollRate { get; set; }
        public double Quick { get; set; }
        /// <summary>The design's own feel (<see cref="StickFeel"/>): nose, roll and rudder times this quick, the stick smoothed over so many seconds, the computer's share.</summary>
        public double[] Answer { get; set; } = { 1, 1, 1 };
        public double Smoothing { get; set; }
        public double Computer { get; set; } = 1;
        /// <summary>The g at which its first wing breaks off; 0 for wings no pull breaks.</summary>
        public double Holds { get; set; }

        public double[] Heights { get; set; } = new double[0];
        public List<FlightEngine> Engines { get; set; } = new List<FlightEngine>();
        public List<FlightWheel> Wheels { get; set; } = new List<FlightWheel>();
        /// <summary>Every wing, tailplane and fin by itself, to take out of the sums when it is shot off.</summary>
        public List<FlightSurface> Surfaces { get; set; } = new List<FlightSurface>();
        /// <summary>What touches the ground when it goes wrong: nose, tail, belly, wing tips.</summary>
        public double[][] Corners { get; set; } = new double[0][];
        public bool WheelsUp { get; set; }
        /// <summary>What it carries: a weapon for each station that has one, and its guns. None of it is in the weights above, except the guns.</summary>
        public List<FlightStore> Stores { get; set; } = new List<FlightStore>();
        public List<FlightGun> Guns { get; set; } = new List<FlightGun>();
        /// <summary>What the app's own numbers panel says, to check the flight against.</summary>
        public Dictionary<string, double> Expected { get; set; } = new Dictionary<string, double>();
    }

    /// <summary>One engine: thrust (N) and fuel (kg/s) by speed (rows, Mach) and height (columns).</summary>
    public sealed class FlightEngine
    {
        public string Name { get; set; } = "";
        public double[] At { get; set; } = new double[3];
        /// <summary>Where its flame starts, and how wide its nozzle is (m); none for a propeller.</summary>
        public double[]? Nozzle { get; set; }
        public double NozzleRadius { get; set; }
        public double[] Machs { get; set; } = new double[0];
        public double[][] Dry { get; set; } = new double[0][];
        public double[][]? Wet { get; set; }
        public double[][] DryFuel { get; set; } = new double[0][];
        public double[][]? WetFuel { get; set; }
        /// <summary>Seconds from idle to nearly full.</summary>
        public double Spool { get; set; }
        /// <summary>What it still gives with the throttle closed; a rocket and a ramjet go out.</summary>
        public double Idle { get; set; }
        public bool Prop { get; set; }
        public string Kind { get; set; } = "";
    }

    /// <summary>A wing, tailplane or fin on one side: what it adds to the plane's lift and turning, in the body's axes (forward, right, down) round the neutral point.</summary>
    public sealed class FlightSurface
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        /// <summary>1 right, -1 left, 0 there once.</summary>
        public int Side { get; set; }
        /// <summary>What it takes up, and the middle of its root and of its tip, in the plane's axes.</summary>
        public double[] Min { get; set; } = new double[3];
        public double[] Max { get; set; } = new double[3];
        public double[] Root { get; set; } = new double[3];
        public double[] Tip { get; set; } = new double[3];
        /// <summary>The g at which it breaks off; 0 when no pull breaks it.</summary>
        public double Holds { get; set; }
        /// <summary>One row for each panel: the way it faces (3), where its lift sits (3), lift for a radian on the wing's area, the share of the wind's angle it meets.</summary>
        public double[][] Plates { get; set; } = new double[0][];
        public List<FlightControl> Controls { get; set; } = new List<FlightControl>();
    }

    /// <summary>What a control on such a piece does when the stick is all the way (nose up, right wing down, nose right) or the flaps are: force and turning.</summary>
    public sealed class FlightControl
    {
        public string Axis { get; set; } = "";
        public double[] Force { get; set; } = new double[3];
        public double[] Turn { get; set; } = new double[3];
    }

    public sealed class FlightWheel
    {
        /// <summary>The bottom of the wheel with no weight on it.</summary>
        public double[] At { get; set; } = new double[3];
        public double Spring { get; set; }
        public double Damping { get; set; }
        public double Rolling { get; set; }
        public bool Steers { get; set; }
        public bool Brakes { get; set; }
    }

    public sealed partial class FlightGearData
    {
        /// <summary>The same plane as numbers, for the flight inside the app.</summary>
        public FlightNumbers Numbers(IList<MeshData>? meshes = null)
        {
            var com = Vec3.FromArray(_r.CenterOfMass); double m = _r.GrossMassKg, g = FlightModel.Gravity, stall = StallAngle;
            var fuel = _r.MassBreakdown.FirstOrDefault(i => i.Name == "Fuel"); var tank = fuel != null ? Vec3.FromArray(fuel.Position) : com;
            var empty = _r.FuelMassKg > 0 && _r.EmptyMassKg > 0 ? (com * m - tank * _r.FuelMassKg) / _r.EmptyMassKg : com;
            if (_d.Handling?.AoaLimitDeg > 0) stall = Math.Min(stall, _d.Handling.AoaLimitDeg * Math.PI / 180);
            double[][] Rows(IEnumerable<(double x, double y)> rows) => rows.Select(r => new[] { r.x, r.y }).ToArray();
            var eye = Vec3.FromArray(_d.Cockpit?.Eye ?? _d.Cockpit?.Position ?? _r.CenterOfMass);
            var n = new FlightNumbers
            {
                Name = _d.Name, Area = Area, Span = Span, Chord = Chord, Length = LengthM, EmptyKg = _r.EmptyMassKg, FuelKg = _r.FuelMassKg,
                Empty = new[] { empty.Y, empty.Z }, Tank = new[] { tank.Y, tank.Z }, Neutral = _r.NeutralPointZ, Inertia = new[] { RollInertia, PitchInertia, YawInertia }, Eye = new[] { eye.X, eye.Y, eye.Z },
                LiftSlope = LiftSlope, LiftAtZero = LiftAtZero, MostLift = MostLift, AlphaLimit = stall, Lift = Rows(Lift()), StallDrag = Rows(StallDrag(_p.InducedDragFactor)),
                SkinDrag = Rows(new[] { 0, 0.85, 0.9, 0.95, 1, 1.05, 1.1, 1.2, 1.4, 1.7, 2, 2.5, 3, 4, 5 }.Select(x => (x, _p.ZeroLiftDrag + _p.ShockDragPeak * Performance.ShockShare(x)))),
                DragOfLift = _p.InducedDragFactor, GearDrag = GearDrag(), FlapLift = FlapLift, FlapDrag = FlapDrag, FlapPitch = FlapPitch, BrakeDrag = BrakeDrag > 0 ? BrakeDrag : 0.03, SideSlope = SideSlope,
                PitchAtZero = PitchAtZero, PitchPower = Math.Max(0.02, PitchPower), PitchLift = PitchLift, PitchDamping = PitchDamping, RollPower = Math.Max(0.004, RollPower), RollDamping = RollDamping,
                RollFromSlip = RollFromSlip, RollFromYaw = RollFromYaw, YawPower = Math.Max(0.002, YawPower), YawSide = YawSide, YawDamping = YawDamping, YawFromSlip = YawFromSlip, YawFromRoll = YawFromRoll,
                GMost = GMost, RollRate = RollRate, Answer = StickFeel.Answer(_d.Handling), Smoothing = StickFeel.Smoothing(_d.Handling), Computer = StickFeel.Computer(_d.Handling), Holds = WingStrength.First(_d.Wings), Quick = Math.Max(0.8, Math.Min(3, 2.5 * Math.Sqrt(15 / Math.Max(LengthM, Span)))), Heights = Heights,
                WheelsUp = _d.Gear.Any(w => w.Retractable && !w.Skid),
            };
            var exits = EngineExits.Find(_d, meshes ?? new List<MeshData>());
            foreach (var e in _d.Engines.Where(e => e.MaxThrustN > 0 || e.PowerKw > 0))
            {
                if (e.ThrustDirection.Length == 3 && Math.Abs(Vec3.FromArray(e.ThrustDirection).Normalized.Z) < 0.5) continue;
                var machs = IsProp(e) ? PropMachs : Machs; bool wet = e.AfterburnerThrustN > e.MaxThrustN;
                double[][] By(System.Func<double, double, double> of) => machs.Select(x => Heights.Select(h => { double v = of(x, h); return double.IsNaN(v) || double.IsInfinity(v) ? 0 : v; }).ToArray()).ToArray();
                double Push(double x, double h, bool ab) => Performance.ThrustOf(e, x * Performance.Atmosphere(h).a, h, ab);
                double Burns(double x, double h, bool ab) => EngineCurves.IsElectric(e) ? 0 : IsProp(e) ? Performance.FuelOf(e, Push(x, h, false), x * Performance.Atmosphere(h).a, h, 1) : Performance.FullFuel(e, x, h, ab);
                bool goesOut = e.Type == EngineCurves.Rocket || e.Type == EngineCurves.Ramjet;
                var exit = exits.FirstOrDefault(x => x.Engine == _d.Engines.IndexOf(e));
                n.Engines.Add(new FlightEngine
                {
                    Nozzle = exit?.Position, NozzleRadius = exit?.RadiusM ?? 0,
                    Name = e.Title ?? "", Kind = e.Type ?? "", At = e.Position.ToArray(), Machs = machs, Prop = IsProp(e), Idle = goesOut ? 0 : 0.04, Spool = goesOut ? 0.4 : IsProp(e) ? 1.2 : e.Made()?.SpoolS ?? 4,
                    Dry = By((x, h) => Push(x, h, false)), Wet = wet ? By((x, h) => Push(x, h, true)) : null, DryFuel = By((x, h) => Burns(x, h, false)), WetFuel = wet ? By((x, h) => Burns(x, h, true)) : null,
                });
            }
            var wheels = _d.Gear.ToList(); double front = wheels.Count > 0 ? wheels.Max(w => w.Position[2]) : 0, back = wheels.Count > 0 ? wheels.Min(w => w.Position[2]) : 0;
            foreach (var w in wheels)
            {
                bool ahead = w.Position[2] > com.Z; int same = wheels.Count(o => (o.Position[2] > com.Z) == ahead);
                double share = front - back < 0.3 ? 1.0 / wheels.Count : Math.Max(0.05, Math.Min(0.95, ahead ? (com.Z - back) / (front - back) : (front - com.Z) / (front - back))) / same;
                double sink = Math.Max(0.04, Math.Min(0.15, (w.Travel > 0 ? w.Travel : 0.25) * 0.3)), spring = share * m * g / sink;
                n.Wheels.Add(new FlightWheel { At = new[] { w.Position[0], w.Position[1] - w.StrutLength - w.WheelRadius - sink, w.Position[2] }, Spring = spring, Damping = 0.9 * Math.Sqrt(spring * share * m), Rolling = w.Skid ? 0.4 : 0.02,
                    Steers = w.Steerable && !w.Skid, Brakes = !w.Skid && w.Brakes && !w.Steerable });
            }
            n.Surfaces = Pieces(); n.Stores = Hung(); n.Guns = FixedGuns();
            var corners = new List<double[]>(); var tips = _d.Wings.Where(DesignStats.IsHorizontal).SelectMany(w => new[] { w.TipLeading, w.TipTrailing }).ToList();
            foreach (var b in _d.Fuselages.OrderByDescending(x => x.FrontalArea).Take(1))
            {
                double y = (b.BoundsMin[1] + b.BoundsMax[1]) / 2;
                corners.Add(new[] { 0, y, b.BoundsMax[2] }); corners.Add(new[] { 0, y, b.BoundsMin[2] }); corners.Add(new[] { 0, b.BoundsMin[1], com.Z });
            }
            if (tips.Count > 0) { corners.Add(tips.OrderBy(t => t[0]).First().ToArray()); corners.Add(tips.OrderBy(t => -t[0]).First().ToArray()); }
            n.Corners = corners.ToArray();
            n.Expected = new Dictionary<string, double>
            {
                ["top_low"] = _p.TopSpeedSeaLevelMs, ["top"] = _p.TopSpeedMs, ["top_at"] = _p.TopSpeedAltitudeM, ["climb"] = _p.ClimbRateMs, ["climb_speed"] = _p.BestClimbSpeedMs,
                ["turn"] = _p.SustainedTurnDegS, ["turn_speed"] = _p.SustainedTurnSpeedMs, ["quick_turn"] = _p.InstantTurnDegS, ["corner"] = _p.CornerSpeedMs, ["stall"] = _r.SlowestMs,
                ["run"] = GameEstimates.OwnRunM(_r), ["range_km"] = _p.RangeKm, ["range_speed"] = _p.RangeSpeedMs, ["range_at"] = _p.RangeAltitudeM,
            };
            return n;
        }

        private List<FlightSurface> Pieces()
        {
            var all = new List<FlightSurface>();
            foreach (var one in _plates.GroupBy(p => (Id: p.Panel.ItemId ?? p.Panel.Name, p.Panel.Side)))
            {
                var panels = one.Select(p => p.Panel).ToList(); var first = panels[0];
                var points = panels.SelectMany(w => new[] { w.RootLeading, w.RootTrailing, w.TipLeading, w.TipTrailing }.Concat(w.Surfaces.SelectMany(s => new[] { s.RootLeading, s.RootTrailing, s.TipLeading, s.TipTrailing }))).ToList();
                var root = (Vec3.FromArray(first.RootLeading) + Vec3.FromArray(first.RootTrailing)) / 2;
                all.Add(new FlightSurface
                {
                    Id = one.Key.Id, Side = one.Key.Side, Name = Plain(first.Name), Root = root.ToArray(), Tip = panels.Select(w => (Vec3.FromArray(w.TipLeading) + Vec3.FromArray(w.TipTrailing)) / 2).OrderByDescending(t => Vec3.Distance(t, root)).First().ToArray(),
                    Min = Enumerable.Range(0, 3).Select(i => points.Min(p => p[i])).ToArray(), Max = Enumerable.Range(0, 3).Select(i => points.Max(p => p[i])).ToArray(),
                    Plates = one.Select(p => new[] { p.Normal.X, p.Normal.Y, p.Normal.Z, p.At.X, p.At.Y, p.At.Z, p.Area * p.Slope / Area, p.Efficiency }).ToArray(),
                    Holds = WingStrength.First(panels), Controls = _moves.Where(m => panels.Contains(m.Panel)).Select(m => new FlightControl { Axis = m.Axis, Force = m.Force.ToArray(), Turn = m.Turn.ToArray() }).ToList(),
                });
            }
            return all;
        }

        private static string Plain(string name) => name.EndsWith(" (left)", System.StringComparison.Ordinal) ? name.Substring(0, name.Length - 7) : name.EndsWith(" (right)", System.StringComparison.Ordinal) ? name.Substring(0, name.Length - 8) : name;
    }
}
