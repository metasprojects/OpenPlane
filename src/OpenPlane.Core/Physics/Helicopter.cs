using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;

namespace OpenPlane.Core.Physics
{
    /// <summary>What a helicopter should do: hover, hover ceiling, top speed and its rotors' health numbers.</summary>
    public sealed class HoverEstimate
    {
        /// <summary>single (one main rotor), coaxial (two stacked, turning opposite ways), tandem (front and back), side by side, "3 rotors" and so on, or none.</summary>
        public string Layout { get; set; } = "none";
        /// <summary>What cancels the main rotor's torque: tail, fan, notar, rotors (a second main rotor) or none.</summary>
        public string AntiTorque { get; set; } = "none";
        public double DiscAreaM2 { get; set; }
        /// <summary>Weight over the main rotors' disc area (N/m²); 150 to 500 is usual.</summary>
        public double DiscLoadingNm2 { get; set; }
        /// <summary>Power to hover out of ground effect at sea level, with the tail rotor and transmission (kW).</summary>
        public double HoverPowerKw { get; set; }
        /// <summary>Shaft power the engines give at sea level (kW).</summary>
        public double PowerKw { get; set; }
        /// <summary>Power over hover power at sea level: under 1 it can't hover.</summary>
        public double PowerMargin { get; set; }
        /// <summary>Highest height it can hover at (out of ground effect).</summary>
        public double HoverCeilingM { get; set; }
        /// <summary>Fastest level speed near the ground, and what stops it: power, retreating blade stall or advancing tip speed.</summary>
        public double TopSpeedMs { get; set; }
        public string TopSpeedLimit { get; set; } = "";
        /// <summary>Best climb straight up from a hover near the ground (m/s).</summary>
        public double VerticalClimbMs { get; set; }
        /// <summary>Blade tip speed (m/s): 190 to 230 is usual.</summary>
        public double TipSpeedMs { get; set; }
        /// <summary>Blade loading, thrust coefficient over solidity: over 0.12 the blades stall early.</summary>
        public double BladeLoading { get; set; }
        /// <summary>Sideways push the tail needs at full power, and what it can give (N).</summary>
        public double TailThrustNeededN { get; set; }
        public double TailThrustN { get; set; }
        /// <summary>The mass used: empty, half the fuel and a 100 kg crew.</summary>
        public double MassKg { get; set; }
        public string Note { get; set; } = "";
    }

    /// <summary>
    /// Helicopter estimates from momentum and blade-element theory: induced power from the disc area (Glauert's forward
    /// flight inflow, induced factor 1.15, 1.16 more for coaxial), blade profile power (drag coefficient 0.01, with the
    /// 4.65 mu² advance-ratio growth), body drag as a flat-plate area (2.5 % of the body's skin plus 0.3 % of the disc, for hub, mast and skids), 10 % more for the tail
    /// rotor and transmission. Turboshafts lose power as density^0.8. Speed limits: retreating blade stall near an advance
    /// ratio of 0.38 and advancing tips at Mach 0.92. The tail rotor gets 15 % of the power (ducted fans give a quarter
    /// more push for it, NOTAR 20 % less). Estimates for comparing designs; the game's own rotor physics flies the real thing.
    /// </summary>
    public static class Helicopter
    {
        /// <summary>How far from the mast the balance point may sit before the stick can't level it well (m); the mod uses it too.</summary>
        public const double MastReachM = 0.35;

        private const double G = FlightModel.Gravity;

        public static bool IsShaft(EngineDef e) => e.Type == "turboshaft";

        /// <summary>Rotor blades and hub (kg): about 26 kg per m² of blade, plus 35 % for the hub; tail rotors and fans half again.</summary>
        public static double RotorKg(RotorDef r)
        {
            double blade = 26 * System.Math.Max(1, r.Blades) * System.Math.Max(0.05, r.ChordM) * System.Math.Max(0.2, r.RadiusM);
            return r.Role == RotorDef.Main ? 1.35 * blade : r.Role == RotorDef.Notar ? 60 + 15 * r.RadiusM : 1.5 * blade;
        }

        /// <summary>Main gearbox and shafts: about 0.35 kg per kW they carry.</summary>
        public static double TransmissionKg(double shaftKw) => 0.35 * shaftKw;

        private static double Omega(RotorDef r) => System.Math.Max(10, r.Rpm) * 2 * System.Math.PI / 60;

        /// <summary>The air the rotors work on: rotors on one mast share the biggest one's disc.</summary>
        private static double MastDiscsM2(IEnumerable<RotorDef> mains)
        {
            var masts = new List<RotorDef>();
            foreach (var m in mains.OrderByDescending(m => m.RadiusM)) if (!masts.Any(o => RotorPair.OneMast(o, m))) masts.Add(m);
            return masts.Sum(m => System.Math.PI * m.RadiusM * m.RadiusM);
        }

        /// <summary>Blades a main rotor flies with in the game, for the number drawn.</summary>
        public static int Blades(int drawn) => System.Math.Max(LeastBlades, System.Math.Min(MostBlades, drawn));
        public const int LeastBlades = 2, MostBlades = 8;

        public static HoverEstimate Estimate(AircraftDesign d, FlightReport r, double bodyWettedM2)
        {
            var h = new HoverEstimate();
            var mains = d.Rotors.Where(x => x.Role == RotorDef.Main).ToList();
            var tails = d.Rotors.Where(x => x.Role != RotorDef.Main).ToList();
            // With half its fuel and a crew of one (100 kg), no weapons or cargo.
            double mass = r.EmptyMassKg + 0.5 * r.FuelMassKg + 100;
            h.MassKg = System.Math.Round(mass);
            double w = mass * G;
            if (mains.Count == 0) { h.Note = "No main rotor."; return h; }

            h.Layout = mains.Count == 1 ? "single" : mains.Count > 2 ? $"{mains.Count} rotors" : RotorPair.Of(mains, new double[3])!.Layout;
            h.AntiTorque = mains.Count > 1 && mains.Select(m => m.Direction).Distinct().Count() > 1 ? "rotors"
                         : tails.Count > 0 ? tails.OrderByDescending(t => t.RadiusM).First().Role : "none";
            // Stacked discs share one area; side by side or front and back, the areas add up.
            double area = h.Layout == "coaxial" ? mains.Max(m => System.Math.PI * m.RadiusM * m.RadiusM) : mains.Count > 2 ? MastDiscsM2(mains) : mains.Sum(m => System.Math.PI * m.RadiusM * m.RadiusM);
            h.DiscAreaM2 = System.Math.Round(area, 1);
            h.DiscLoadingNm2 = System.Math.Round(w / System.Math.Max(0.1, area));
            var main = mains.OrderByDescending(m => m.RadiusM).First();
            double omega = Omega(main), tip = omega * main.RadiusM;
            h.TipSpeedMs = System.Math.Round(tip);
            double solidity = mains.Sum(m => System.Math.Max(1, m.Blades) * System.Math.Max(0.05, m.ChordM) * m.RadiusM) / (System.Math.PI * mains.Sum(m => m.RadiusM * m.RadiusM));
            double kappa = h.Layout == "coaxial" || (mains.Count > 2 && area < 0.6 * mains.Sum(m => System.Math.PI * m.RadiusM * m.RadiusM)) ? 1.15 * 1.16 : 1.15;
            double extra = h.AntiTorque == "rotors" ? 1.05 : 1.10;   // tail rotor and transmission losses
            // Helicopters are draggy: hub, mast, skids and an open cabin (a light helicopter is near 0.9 m², a utility one near 3 m²).
            double flatPlate = 0.025 * System.Math.Max(bodyWettedM2, 1) + 0.003 * area;

            double PowerNeeded(double v, double height)
            {
                var (rho, _) = Performance.Atmosphere(height);
                double vh = System.Math.Sqrt(w / (2 * rho * area));
                // Glauert: vi^4 + v^2 vi^2 = vh^4
                double v2 = v * v;
                double vi = System.Math.Sqrt((-v2 + System.Math.Sqrt(v2 * v2 + 4 * System.Math.Pow(vh, 4))) / 2);
                double mu = v / tip;
                double profile = solidity * 0.01 / 8 * rho * area * tip * tip * tip * (1 + 4.65 * mu * mu);
                double body = 0.5 * rho * flatPlate * v * v * v;
                return extra * (kappa * w * vi + profile + body);
            }
            double shaftKw = d.Engines.Where(IsShaft).Sum(e => e.PowerKw ?? 0);
            double PowerAvailable(double height) => shaftKw * 1000 * System.Math.Pow(Performance.Atmosphere(height).rho / FlightModel.SeaLevelDensity, 0.8);

            double hover = PowerNeeded(0, 0);
            h.HoverPowerKw = System.Math.Round(hover / 1000);
            h.PowerKw = System.Math.Round(shaftKw);
            h.PowerMargin = hover > 0 ? System.Math.Round(PowerAvailable(0) / hover, 2) : 0;
            {
                var (rho0, _) = Performance.Atmosphere(0);
                double ct = w / (rho0 * area * tip * tip);
                h.BladeLoading = System.Math.Round(ct / System.Math.Max(0.01, solidity), 3);
            }
            if (shaftKw > 0)
            {
                for (double height = 0; height <= 12000; height += 100)
                {
                    if (PowerAvailable(height) < PowerNeeded(0, height)) break;
                    h.HoverCeilingM = height;
                }
                if (h.PowerMargin >= 1)
                {
                    var (_, a) = Performance.Atmosphere(0);
                    double stallLimit = 0.38 * tip, machLimit = System.Math.Max(0, 0.92 * a - tip);
                    double top = 0;
                    for (double v = 0; v <= 200; v += 0.5)
                    {
                        if (PowerNeeded(v, 0) > PowerAvailable(0)) break;
                        top = v;
                    }
                    h.TopSpeedMs = System.Math.Round(System.Math.Min(top, System.Math.Min(stallLimit, machLimit)), 1);
                    h.TopSpeedLimit = top <= System.Math.Min(stallLimit, machLimit) ? "power" : stallLimit <= machLimit ? "retreating blade stall" : "advancing blade tips near the speed of sound";
                    // Climbing straight up (momentum theory): P = W (Vc/2 + sqrt(Vc²/4 + vh²)) times the losses, plus profile power.
                    {
                        var (rho0, _) = Performance.Atmosphere(0);
                        double vh = System.Math.Sqrt(w / (2 * rho0 * area));
                        double profile = solidity * 0.01 / 8 * rho0 * area * tip * tip * tip;
                        double vc = 0;
                        while (vc < 40 && extra * (kappa * w * (vc / 2 + System.Math.Sqrt(vc * vc / 4 + vh * vh)) + profile) <= PowerAvailable(0)) vc += 0.1;
                        h.VerticalClimbMs = System.Math.Round(System.Math.Max(0, vc - 0.1), 1);
                    }
                }
            }

            // Torque: at full power the main rotor's reaction torque, against the tail's push times its arm.
            if (h.AntiTorque != "rotors" && tails.Count > 0 && shaftKw > 0)
            {
                var hub = Vec3.FromArray(main.Position);
                var tail = tails.OrderByDescending(t => System.Math.Abs(t.Position[2] - main.Position[2])).First();
                double arm = System.Math.Max(0.5, System.Math.Sqrt(System.Math.Pow(tail.Position[2] - hub.Z, 2) + System.Math.Pow(tail.Position[0] - hub.X, 2)));
                double torque = 0.9 * shaftKw * 1000 / omega;
                h.TailThrustNeededN = System.Math.Round(torque / arm);
                var (rho0, _) = Performance.Atmosphere(0);
                double tailArea = System.Math.PI * tail.RadiusM * tail.RadiusM;
                double tailPower = 0.15 * shaftKw * 1000;
                double thrust = System.Math.Pow(tailPower * 0.65 * System.Math.Sqrt(2 * rho0 * tailArea), 2.0 / 3);
                h.TailThrustN = System.Math.Round(thrust * (tail.Role == RotorDef.Fan ? 1.25 : tail.Role == RotorDef.Notar ? 0.8 : 1));
            }
            h.Note = "Estimates with half fuel, a pilot and no weapons or cargo, for comparing designs; the game's own rotor physics flies the real thing.";
            return h;
        }

        /// <summary>Rounds a built-in gun carries on a lighter helicopter than the one it was made for: as many as its weight allows, 60 at least.</summary>
        public static int Rounds(int stock, double weightRatio)
            => weightRatio >= 0.9 || !(weightRatio > 0) ? stock : System.Math.Min(stock, System.Math.Max(60, (int)System.Math.Round(stock * weightRatio)));

        /// <summary>What three or more main rotors do in the game, in plain words, and whether that is a warning.</summary>
        public static IEnumerable<(bool bad, string text)> SetNotes(IList<RotorDef> mains, IList<double> balance)
        {
            var set = RotorSet.Of(mains, balance);
            if (set == null) yield break;
            yield return (false, $"Its {set.Count} main rotors cancel each other's torque, and each lifts its part of the weight where you placed it ({string.Join(", ", set.Share.Select(s => $"{s * 100:0} %"))}).");
            if (mains.Count > set.Count) yield return (true, $"The biggest {set.Count} of its {mains.Count} main rotors lift; the others turn with them.");
            if (set.OffBalance) yield return (true, "The balance point is not well between its main rotors, so some lift nearly everything and it hangs to one side. Move the rotors or the heavy parts until it sits near their middle.");
            if (set.TurnedBack > 0) yield return (true, $"Its main rotors all turn the same way, so it would spin; in the game {(set.TurnedBack == 1 ? "one of them turns" : set.TurnedBack + " of them turn")} the other way.");
        }

        /// <summary>Plain-language checks for a helicopter.</summary>
        public static IEnumerable<FlightCheck> Checks(AircraftDesign d, HoverEstimate h, IList<double>? balance = null)
        {
            FlightCheck C(CheckLevel l, string m) => new FlightCheck { Level = l, Message = m };
            var mains = d.Rotors.Where(x => x.Role == RotorDef.Main).ToList();
            double shaftKw = d.Engines.Where(IsShaft).Sum(e => e.PowerKw ?? 0);
            if (shaftKw <= 0)
            {
                yield return C(CheckLevel.Problem, "No engine drives the rotor. Add a turboshaft engine (Add, Engine, then pick Turboshaft).");
                yield break;
            }
            if (h.PowerMargin < 1)
                yield return C(CheckLevel.Problem, $"It can't hover: hovering takes about {h.HoverPowerKw:N0} kW and the engines give {h.PowerKw:N0} kW. More power, a bigger rotor or less weight.");
            else if (h.PowerMargin < 1.15)
                yield return C(CheckLevel.Warning, $"It only just hovers ({h.PowerMargin:0.00} times the power it needs near the ground). With weapons or up high it won't. More power or a bigger rotor helps.");
            else
                yield return C(CheckLevel.Good, $"Hovers with {h.PowerMargin:0.00} times the power it needs, up to about {h.HoverCeilingM:N0} m.");

            switch (h.AntiTorque)
            {
                case "none":
                    yield return mains.Count > 1
                        ? C(CheckLevel.Problem, (mains.Count > 2 ? "All its" : "Both") + " main rotors turn the same way, so their torque adds up and it would spin. Make " + (mains.Count > 2 ? "some" : "one") + " turn the other way.")
                        : C(CheckLevel.Problem, "Nothing cancels the main rotor's torque, so it would spin. Add a tail rotor, a ducted fan or a NOTAR tail, or a second main rotor turning the other way.");
                    break;
                case "rotors" when mains.Count > 2:
                    foreach (var (bad, text) in SetNotes(mains, balance ?? new double[] { mains.Average(m => m.Position[0]), 0, mains.Average(m => m.Position[2]) })) yield return C(bad ? CheckLevel.Warning : CheckLevel.Note, text);
                    break;
                case "rotors":
                    var pair = RotorPair.Of(mains, balance ?? new double[] { 0, 0, mains.Average(m => m.Position[2]) })!;
                    yield return C(CheckLevel.Note, $"Its {h.Layout} rotors cancel each other's torque, and each lifts its part of the weight where you placed it" +
                        (pair.Separate ? $" ({pair.Share[0] * 100:0} % the {(pair.Layout == RotorPair.Tandem ? "front" : "left")} one, {pair.Share[1] * 100:0} % the {(pair.Layout == RotorPair.Tandem ? "rear" : "right")} one)." : "."));
                    if (pair.Separate && System.Math.Abs(pair.TrueShare - 0.5) > 0.25)
                        yield return C(CheckLevel.Warning, "The balance point is not well between its two rotors, so one of them lifts nearly everything. Move the rotors or the heavy parts until it sits near the middle.");
                    break;
                default:
                    if (h.TailThrustN > 0 && h.TailThrustN < h.TailThrustNeededN)
                        yield return C(CheckLevel.Warning, $"The {(h.AntiTorque == "fan" ? "ducted fan" : h.AntiTorque == "notar" ? "NOTAR tail" : "tail rotor")} is too small for the main rotor's torque at full power: it pushes about {h.TailThrustN:N0} N where {h.TailThrustNeededN:N0} N is needed, so it would yaw at full power. Make it bigger or move it further back.");
                    if (h.AntiTorque == "notar")
                        yield return C(CheckLevel.Note, "The game has no NOTAR physics: OpenPlane gives it the look and flies it with a hidden ducted fan.");
                    break;
            }
            foreach (var m in mains.Where(m => Blades(m.Blades) != m.Blades).Take(1))
                yield return C(CheckLevel.Note, $"A main rotor flies with {LeastBlades} to {MostBlades} blades in the game: the one with {m.Blades} gets {Blades(m.Blades)}.");
            if (h.TipSpeedMs > 235)
                yield return C(CheckLevel.Warning, $"The blade tips go {h.TipSpeedMs:0} m/s: close to the speed of sound in forward flight, so it will be loud and slow. Lower the RPM or the radius (190 to 230 m/s is usual).");
            else if (h.TipSpeedMs < 150)
                yield return C(CheckLevel.Warning, $"The blade tips only go {h.TipSpeedMs:0} m/s: little stored energy, so a lost engine means a hard landing. Raise the RPM (190 to 230 m/s is usual).");
            if (h.BladeLoading > 0.13)
                yield return C(CheckLevel.Warning, $"The blades are heavily loaded ({h.BladeLoading:0.000}; under 0.12 is comfortable), so they stall early in turns and at speed. More blades, wider blades or more RPM.");
            if (h.DiscLoadingNm2 > 700)
                yield return C(CheckLevel.Warning, $"Small rotor for its weight ({h.DiscLoadingNm2:N0} N/m²; 150 to 500 is usual): strong downwash and thirsty hovering.");
            foreach (var m in mains)
                foreach (var t in d.Rotors.Where(x => x.Role == RotorDef.Tail))
                {
                    double dx = t.Position[0] - m.Position[0], dz = t.Position[2] - m.Position[2];
                    double reach = System.Math.Sqrt(dx * dx + dz * dz);
                    if (reach < m.RadiusM + t.RadiusM && System.Math.Abs(t.Position[1] - m.Position[1]) < t.RadiusM + 0.3)
                        yield return C(CheckLevel.Warning, $"The tail rotor reaches into the main rotor's disc: the blades would strike. Move it back or down, or make one of them smaller.");
                }
            if (h.TopSpeedMs > 0)
                yield return C(CheckLevel.Note, $"Top speed about {h.TopSpeedMs * 3.6:0} km/h near the ground (limited by {h.TopSpeedLimit}).");
        }
    }
}
