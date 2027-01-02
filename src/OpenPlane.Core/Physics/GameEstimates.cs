using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenPlane.Core.Physics
{
    /// <summary>
    /// Numbers both the app (to tell players what will happen) and the mod (to set the plane up in the game) use, so the two
    /// always agree.
    /// </summary>
    public static class GameEstimates
    {
        /// <summary>
        /// The most steering (0 to 1) the game's pilot may use on the ground at this speed (m/s), so that the sideways pull stays under what the plane's stance
        /// takes (<paramref name="safePull"/>, m/s2). A wheel turned by a leads the plane round at speed * tan(a) / wheelbase: at 30 m/s a short plane takes a
        /// hundredth of its lock, at walking pace all of it. (An early Kite with its main wheels 1.2 m apart tipped at 2.5 m/s2: turning off at 31 m/s it fell on its wing, and at
        /// 11 m/s, where the limit used to end, it leaned onto its wing tip.)
        /// </summary>
        /// <param name="wheelBase">From the steered wheel to the main wheels (m).</param>
        /// <param name="lockDeg">How far the steered wheel turns.</param>
        public static double GroundSteer(double speed, double safePull, double wheelBase, double lockDeg)
        {
            if (speed < 0.5 || safePull <= 0 || wheelBase <= 0 || lockDeg <= 0) return 1;
            return System.Math.Min(1, System.Math.Atan(safePull * wheelBase / (speed * speed)) * 180 / System.Math.PI / lockDeg);
        }

        /// <summary>
        /// The least "pitch reach" a plane gets in the game: how hard its pitch controls can turn it compared with how hard it
        /// resists, as Nuclear Option's flight model sees it. Every plane in the in-game tests that ended at 1.5 or more flew and
        /// took off; the two that ended near 0.6 dived and couldn't lift their nose.
        /// </summary>
        public const double MinPitchReach = 1.5;

        /// <summary>
        /// The most pitch reach a plane gets with its weapons on: more, and its controls throw the nose about faster than the game's
        /// fly-by-wire can catch it. Every plane at 1.9 or less flew; the jump jet, at 6.7 and 8.6 once its missiles had moved its
        /// balance point 0.2 m back, tumbled in every flight. The game's own planes go up to 3.3.
        /// </summary>
        public const double MaxPitchReach = 2.0, MostStockPitchReach = 3.3;

        /// <summary>One way of loading the plane: its pitch stiffness, its controls and their share of the stiffness (area times
        /// distance behind the balance point, m3), and the most reach it may have.</summary>
        public readonly struct PitchLoad
        {
            public readonly double Stiffness, Control, ControlStiffness, MostReach;
            public PitchLoad(double stiffness, double control, double controlStiffness, double mostReach)
            { Stiffness = stiffness; Control = control; ControlStiffness = controlStiffness; MostReach = mostReach; }
        }

        /// <summary>
        /// What keeps a plane steady in pitch however it is loaded: how far its fixed lift moves back (m), and how much larger its pitch
        /// controls get so it can still lift its nose empty (a reach of 1 or more). (0, 1) when every load is steady as it is.
        /// </summary>
        /// <param name="empty">The plane without weapons.</param>
        /// <param name="fixedAreaM2">The lifting area that can move back (no control surfaces or flaps).</param>
        public static (double BackM, double Controls) Steady(PitchLoad empty, IReadOnlyCollection<PitchLoad> loads, double fixedAreaM2, double mostBackM)
        {
            if (!(fixedAreaM2 > 0) || loads.Count == 0) return (0, 1);
            double Need(double k) => loads.Max(l => System.Math.Max(0, k * System.Math.Max(0, l.Control) / l.MostReach - (l.Stiffness + (k - 1) * l.ControlStiffness)));
            if (Need(1) <= 0) return (0, 1);
            double Empty(double k) { double s = empty.Stiffness + (k - 1) * empty.ControlStiffness + Need(k); return s > 1e-6 ? k * empty.Control / s : double.PositiveInfinity; }
            double best = 1;
            for (double k = 1; k <= 2.501; k += 0.05)
            {
                if (Need(k) > mostBackM * fixedAreaM2) continue;
                if (Empty(k) >= 1) { best = k; break; }
                if (Empty(k) > Empty(best) + 1e-6) best = k;
            }
            return (System.Math.Min(mostBackM, Need(best) / fixedAreaM2), System.Math.Round(best, 2));
        }

        /// <summary>The most of its pitch controls' strength, just after take-off, a plane may need to hold its engines' push.</summary>
        public const double ThrustShare = 0.35;

        /// <summary>
        /// How far above or below the balance point the engines may push before holding that takes more than
        /// <see cref="ThrustShare"/> of the pitch controls' strength at 1.15 times the stall speed. In the game a tail surface gives a
        /// lift coefficient of about 0.045 a degree, at most 0.9.
        /// </summary>
        /// <param name="controlM3">The pitch controls' area times their distance from the balance point (m3).</param>
        public static double ThrustArmM(double thrustN, double controlM3, double travelDeg, double stallSpeedMs)
        {
            if (!(thrustN > 0) || !(stallSpeedMs > 0) || double.IsInfinity(stallSpeedMs) || double.IsNaN(controlM3)) return double.PositiveInfinity;
            double v = 1.15 * stallSpeedMs, q = 0.5 * FlightModel.SeaLevelDensity * v * v;
            double lift = System.Math.Min(0.9, 0.045 * System.Math.Max(0, travelDeg));
            return ThrustShare * q * System.Math.Max(0, controlM3) * lift / thrustN;
        }

        /// <summary>The fastest a propeller's twist may roll a plane that has just left the ground (degrees a second).</summary>
        public const double TwistRollDegS = 8;

        /// <summary>
        /// How fast the propellers' twist rolls the plane at 1.15 times its stall speed with the stick held still (degrees a second): the twist against
        /// the damping of its wings. The game's own pilots leave the ailerons alone until they are 3 m up, so a light plane with a strong engine tips over.
        /// </summary>
        /// <param name="twistNm">The shafts' twist added up, those turning the other way taken off (N m).</param>
        public static double TwistRoll(double twistNm, double wingAreaM2, double spanM, double stallSpeedMs)
        {
            if (!(System.Math.Abs(twistNm) > 0) || !(wingAreaM2 > 0) || !(spanM > 0) || !(stallSpeedMs > 0) || double.IsInfinity(stallSpeedMs)) return 0;
            const double damping = 0.45;
            return System.Math.Abs(twistNm) / (FlightModel.SeaLevelDensity * 1.15 * stallSpeedMs * wingAreaM2 * spanM * spanM * damping / 4) * 180 / System.Math.PI;
        }

        /// <summary>The takeoff runways of Nuclear Option's Heartland map (longest at each airbase, metres), as the mod measured them.</summary>
        public static readonly (string Name, double LengthM)[] HeartlandRunways =
        {
            ("the assault carrier", 158), ("the fleet carrier", 211), ("highway strip 2", 834), ("highway strip 1", 889),
            ("the city airstrip", 1199), ("the desert airbase", 1306), ("the naval base", 1907), ("the city airbase", 2006),
            ("the mountain airbase", 2310), ("Boscali North", 2416),
        };

        /// <summary>Readable names for the Heartland airbases the game knows by id.</summary>
        public static string AirbaseName(string id)
        {
            switch (id)
            {
                case "airbase_desert1": return "the desert airbase";
                case "airbase_mountains": return "the mountain airbase";
                case "airbase_city": return "the city airbase";
                case "airbase_boscali_north": return "Boscali North";
                case "highwaystrip1": return "highway strip 1";
                case "highwaystrip2": return "highway strip 2";
                case "airstrip_city2": return "the city airstrip";
                case "navalbase": return "the naval base";
                case "FleetCarrier1": return "the fleet carrier";
                case "AssaultCarrier1": return "the assault carrier";
                default: return id;
            }
        }

        /// <summary>The stock planes' own takeoff distance setting (m): the game never offers a plane at a shorter runway.</summary>
        public static double StockTakeoffDistanceM(string? donor)
        {
            // (The game's AircraftParameters, 0.35.3; 0: it lifts off from where it stands.)
            switch (donor)
            {
                case "COIN": case "SmallFighter1": case "VTOLTrainer1": return 100;
                case "EW1": return 150;
                case "trainer": return 300;
                case "CAS1": return 500;
                case "CargoJet1": return 900;
                case "QuadVTOL1": case "AttackHelo1": case "UtilityHelo1": return 0;
                default: return 1200;
            }
        }

        /// <summary>The longest takeoff runway in the game (Boscali North on Heartland).</summary>
        public static double LongestRunwayM => HeartlandRunways.Max(r => r.LengthM);

        /// <summary>A design's own takeoff run (m); none when it lifts off straight up, full.</summary>
        public static double OwnRunM(FlightReport r)
            => r.HoverLiftKg > 0 && r.HoverLiftKg >= r.GrossMassKg ? 0
             : r.OnPropellers ? System.Math.Max(RunwayNeededM(r.StallSpeedMs, r.ThrustToWeight), PropRunM(r.GrossMassKg, r.WingAreaM2, r.ThrustToWeight))
             : RunwayNeededM(r.StallSpeedMs, r.ThrustToWeight);

        /// <summary>
        /// The speed (m/s) at which a propeller plane's nose should come up: there it flies with its nose about 9 degrees high. Measured in
        /// the game: with the nose up sooner, a light plane hangs on its propeller a metre above the runway, gets no faster and tips over.
        /// </summary>
        public static double PropRotateMs(double massKg, double wingAreaM2)
            => massKg > 0 && wingAreaM2 > 0 ? System.Math.Sqrt(2 * massKg * FlightModel.Gravity / (FlightModel.SeaLevelDensity * wingAreaM2 * 0.70)) : 0;

        /// <summary>
        /// What lowered wheels add to a plane's drag (m2 of full flow), by the rule of Mair and Birdsall (Aircraft Performance) with half again
        /// for a light plane's bare legs: it grows a little slower than the weight.
        /// </summary>
        public static double WheelDragM2(double grossMassKg) => grossMassKg > 0 ? 1.5 * 5.81e-5 * FlightModel.Gravity * System.Math.Pow(grossMassKg, 0.785) : 0;

        /// <summary>
        /// The most drag lowered wheels may add to a jet in the game (the game's own figure, whatever its unit): 1.3 times what the stock plane's add for its weight.
        /// Real wheels add far less, but the game's pilot brakes with them on the way down: with true ones the jets came in 5 to 19 m/s too fast.
        /// </summary>
        public static double MostJetWheelDrag(double stockAdds, double stockEmptyKg, double emptyKg)
            => stockAdds > 0 && stockEmptyKg > 0 && emptyKg > 0 ? 1.3 * stockAdds * emptyKg / stockEmptyKg : 0;

        /// <summary>A propeller plane's run (m) to that speed, with half again for climbing over the end. Its push fades as it gets faster:
        /// over the whole run about 55 % of what it pulls standing still was left, measured in the game.</summary>
        public static double PropRunM(double massKg, double wingAreaM2, double thrustToWeight)
        {
            double v = PropRotateMs(massKg, wingAreaM2);
            if (!(v > 0) || !(thrustToWeight > 0)) return 0;
            return 1.5 * v * v / (2 * 0.55 * FlightModel.Gravity * System.Math.Max(0.02, thrustToWeight - 0.03));
        }

        /// <summary>The runway the game will want for a design: its own takeoff run, but never less than its stock plane's setting.</summary>
        public static double RunwayInGameM(string? donor, double stallSpeedMs, double thrustToWeight)
            => System.Math.Max(StockTakeoffDistanceM(donor), RunwayNeededM(stallSpeedMs, thrustToWeight));

        /// <summary>
        /// Runway a plane needs to take off: the ground roll to 1.15 times its stall speed, accelerating with its thrust per
        /// weight less rolling friction and drag (85 %), plus half again for rotating and climbing over the end. 0 when unknown.
        /// </summary>
        public static double RunwayNeededM(double stallSpeedMs, double thrustToWeight)
        {
            if (!(stallSpeedMs > 0) || !(thrustToWeight > 0) || double.IsInfinity(stallSpeedMs)) return 0;
            double v = 1.15 * stallSpeedMs;
            double a = 0.85 * FlightModel.Gravity * System.Math.Max(0.02, thrustToWeight - 0.03);
            return 1.5 * v * v / (2 * a);
        }

        /// <summary>
        /// The extra thrust (N) a plane needs to take off within 60 % of the game's longest runway; 0 when its own is enough.
        /// </summary>
        public static double ThrustShortfallN(double stallSpeedMs, double massKg, double thrustN)
        {
            if (!(stallSpeedMs > 0) || !(massKg > 0) || double.IsInfinity(stallSpeedMs) || double.IsInfinity(massKg)) return 0;
            double v = 1.15 * stallSpeedMs, a = 1.5 * v * v / (2 * 0.6 * LongestRunwayM);
            double need = (a / (0.85 * FlightModel.Gravity) + 0.03) * massKg * FlightModel.Gravity;
            return System.Math.Max(0, need - thrustN);
        }

        /// <summary>
        /// The game's airbrake setting for a panel of this size opened this far: the game's drag is setting x air density x speed
        /// squared, a flat plate's half its drag coefficient (1.17 sin a, of which sin a is drag) times its area.
        /// </summary>
        public static double AirbrakeDrag(double areaM2, double openDeg)
        {
            if (!(areaM2 > 0) || !(openDeg > 0)) return 0;
            double s = System.Math.Sin(System.Math.Min(90, openDeg) * System.Math.PI / 180);
            return 0.5 * 1.17 * s * s * areaM2;
        }

        /// <summary>
        /// What a plane costs in the game (millions), by a rule fitted to its own planes: weight, how small it is on radar and how
        /// fast it is. It gives each fixed-wing stock plane its price within a third (Cricket 11.5, Revoker 65, Ifrit 126, Alkyon 390).
        /// </summary>
        public static double PriceM(double emptyKg, double radarM2, double topSpeedMs, bool helicopter = false)
        {
            if (!(emptyKg > 0) || double.IsInfinity(emptyKg)) return 0;
            double t = System.Math.Max(0.3, emptyKg / 1000), r = System.Math.Min(40, System.Math.Max(0.001, radarM2));
            double kmh = System.Math.Min(1800, System.Math.Max(200, double.IsNaN(topSpeedMs) ? 0 : topSpeedMs * 3.6));
            double m = 2.31 * System.Math.Pow(t, 0.856) * System.Math.Pow(r, -0.098) * System.Math.Exp(0.741 * kmh / 1000) * (helicopter ? 1.2 : 1);
            return m < 100 ? System.Math.Round(m, 1) : System.Math.Round(m);
        }

        /// <summary>The rank the game's own planes of that price ask for (0 for the cheapest, 6 for the dearest).</summary>
        public static int RankFor(double priceM)
            => priceM < 15 ? 0 : priceM < 33 ? 1 : priceM < 50 ? 2 : priceM < 100 ? 3 : priceM < 200 ? 4 : priceM < 320 ? 5 : 6;

        /// <summary>A design's price and rank in the game: its own settings, or worked out.</summary>
        public static (double priceM, int rank) PriceAndRank(Design.AircraftDesign d, FlightReport flight, SignatureEstimate seen)
        {
            double speed = flight.Performance?.TopSpeedMs ?? flight.Hover?.TopSpeedMs ?? 0;
            double price = d.Game?.PriceM is double p && p > 0 ? System.Math.Min(5000, p) : PriceM(flight.EmptyMassKg, seen.MeanM2, speed, flight.Hover != null);
            int rank = d.Game?.Rank is int r ? System.Math.Max(0, System.Math.Min(6, r)) : RankFor(price);
            return (price, rank);
        }

        /// <summary>
        /// What the plane is good at, 0 to 1, on the scale of the game's own planes: a fighter there is 1 against aircraft, 0.46
        /// against the ground and 0.33 against radars, an attack plane 0.3 and 0.8, a bomber 0 and 1. From the weapons the
        /// stations take, the guns, and how well the plane fights: its thrust for its weight and the g it may pull.
        /// </summary>
        public static (double air, double ground, double radar) Role(Design.AircraftDesign d, FlightReport flight)
        {
            bool Takes(params string[] kinds) => d.Hardpoints.Any(h => h.Allows != null && h.Allows.Any(a => kinds.Contains(a)));
            bool gun = d.Guns.Count > 0 || Takes("gun-pod");
            double Share(double v, double from, double to) => System.Math.Max(0, System.Math.Min(1, (v - from) / (to - from)));
            double g = d.Handling.GLimit > 0 ? d.Handling.GLimit : 9;
            double agile = flight.Hover != null ? 0 : System.Math.Min(Share(flight.ThrustToWeight, 0.3, 0.65), Share(g, 4.5, 7));
            double air = Takes("missile-radar") ? 1 : Takes("missile-ir") ? 0.9 : gun ? 0.5 : 0;
            double ground = Takes("missile-ground", "bomb", "rockets") ? 1 : gun ? 0.5 : 0;
            return (System.Math.Round(air * (0.3 + 0.7 * agile), 3), System.Math.Round(ground * (0.9 - 0.444 * agile), 3), Takes("missile-ground") && agile > 0.5 ? 0.328 : 0);
        }

        /// <summary>
        /// The throttle the game's AI cruises and joins its landing pattern with. Since game 0.35 a stock plane does that without
        /// its afterburner, on plenty of dry thrust; a design with weak engines of its own then can't hold its speed in a turn
        /// (the HG-II slowed from 160 to 80 m/s and fell). So a design gets the stock plane's thrust for its weight: the
        /// lowest throttle from the stock setting up that gives it, or full throttle. Players set their own throttle.
        /// </summary>
        public static double CruiseThrottle(double stockCruise, JetPlant stock, double stockKg, JetPlant ours, double ourKg)
        {
            if (!(stockKg > 0) || !(ourKg > 0) || double.IsInfinity(stockKg) || double.IsInfinity(ourKg)) return stockCruise;
            if (!(stockCruise >= 0) || !(stockCruise < 1) || !stock.HasEngines || !ours.HasEngines) return stockCruise;
            double want = stock.ThrustAt(stockCruise) / stockKg * ourKg;
            const int steps = 400;
            for (int i = 0; i < steps; i++)
            {
                double t = stockCruise + (1 - stockCruise) * i / steps;
                if (ours.ThrustAt(t) >= want) return t;
            }
            return 1;
        }

        /// <summary>Which Heartland airbases can launch a plane needing <paramref name="runwayM"/> of runway, in plain words.</summary>
        public static string WhereItCanTakeOff(double runwayM)
        {
            if (runwayM <= 0) return "";
            var ok = HeartlandRunways.Where(r => r.LengthM >= runwayM).Select(r => r.Name).ToList();
            var no = HeartlandRunways.Where(r => r.LengthM < runwayM).Select(r => r.Name).ToList();
            if (ok.Count == 0) return "No runway in the game is that long, so no airbase offers it; it can only start in the air.";
            if (no.Count == 0) return "Every airbase on the Heartland map can launch it, carriers included.";
            return $"On the Heartland map {ok.Count} of {HeartlandRunways.Length} airbases can launch it; too short: {string.Join(", ", no)}.";
        }
    }
}
