using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;

namespace OpenPlane.Core.Physics
{
    /// <summary>One of the game's own weapons that a plane's own weapon can be built on, with the numbers that compare the two.</summary>
    public sealed class StockMunition
    {
        public string Label = "", Kind = "";
        /// <summary>Its racks in the game (WeaponMount keys): one or two under a pylon, one or two in a bay. Null where the game has none.</summary>
        public string Single = "";
        public string? Double, Bay, BayDouble;
        public double MassKg, LengthM, DiameterM, SpanM, FinAreaM2, DragAreaM2, BlastKg, Pierce, RangeM, PriceM, GLimit;
        /// <summary>Thrust (N), time (s) and fuel (kg) of each stage.</summary>
        public (double thrust, double burn, double fuel)[] Motors = new (double, double, double)[0];
    }

    /// <summary>What a plane's own weapon weighs, reaches and costs.</summary>
    public sealed class MunitionReport
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Kind { get; set; } = "";
        /// <summary>The game's weapon it is built on: its seeker, fuse, smoke and sound.</summary>
        public string BasedOn { get; set; } = "";
        public double MassKg { get; set; }
        /// <summary>What went in: the warhead and fuel asked for, or less when the body is too small.</summary>
        public double WarheadKg { get; set; }
        public double FuelKg { get; set; }
        /// <summary>How much warhead and fuel the body has room for (kg).</summary>
        public double RoomKg { get; set; }
        public bool Fits { get; set; } = true;
        /// <summary>From 5 km up at 900 km/h: the fastest it gets (m/s) and how far it reaches (km).</summary>
        public double TopSpeed { get; set; }
        public double RangeKm { get; set; }
        /// <summary>Its flight from there: km flown, speed (m/s), seconds, the hardest turn it still manages (g). Empty for a bomb.</summary>
        public List<double[]> Path { get; set; } = new List<double[]>();
        /// <summary>How far away a target running straight away at 900 km/h may be for it to still catch up.</summary>
        public double ChaseKm { get; set; }
        public double GLimit { get; set; }
        public double Blast { get; set; }
        public double Pierce { get; set; }
        /// <summary>Each (millions, the game's money).</summary>
        public double PriceM { get; set; }
        public double FinAreaM2 { get; set; }
        public double DragAreaM2 { get; set; }
        public List<string> Tips { get; set; } = new List<string>();
        [Newtonsoft.Json.JsonIgnore] public StockMunition Stock = Munitions.Stock[0];
        [Newtonsoft.Json.JsonIgnore] public (double thrust, double burn, double fuel)[] Motors = new (double, double, double)[0];
    }

    /// <summary>
    /// Works out a plane's own weapon from its size: weight from its skin, seeker, warhead and fuel; speed and reach by flying it
    /// step by step, set against the stock weapon it is built on flown the same way.
    /// </summary>
    public static class Munitions
    {
        /// <summary>Push from a kilogram of fuel (N s): a solid rocket, and a small jet that breathes air.</summary>
        private const double Rocket = 2250, Jet = 10500;
        private const double LaunchSpeed = 250, LaunchHeight = 5000;

        /// <summary>The stock weapons, measured in game version 0.35.</summary>
        public static readonly StockMunition[] Stock =
        {
            new StockMunition { Label = "MMR-S3", Kind = MunitionDef.Heat, Single = "AAM1_single", Double = "AAM1_double", Bay = "AAM1_single_internal", BayDouble = "AAM1_double_internal",
                MassKg = 100, LengthM = 2.9, DiameterM = 0.15, SpanM = 0.5, FinAreaM2 = 0.3, DragAreaM2 = 0.0114, BlastKg = 11, Pierce = 400, RangeM = 15000, PriceM = 0.36, GLimit = 80, Motors = new[] { (21000.0, 4.0, 40.0) } },
            new StockMunition { Label = "IRM-S2", Kind = MunitionDef.Heat, Single = "AAM3_single", Double = "AAM3_double", Bay = "AAM3_single_internal", BayDouble = "AAM3_double_internal",
                MassKg = 60, LengthM = 2.5, DiameterM = 0.13, SpanM = 0.34, FinAreaM2 = 0.15, DragAreaM2 = 0.0087, BlastKg = 6.5, Pierce = 400, RangeM = 10000, PriceM = 0.18, GLimit = 60, Motors = new[] { (18000.0, 2.0, 25.0) } },
            new StockMunition { Label = "IRM-S1", Kind = MunitionDef.Heat, Single = "IRMS1_single", Double = "IRMS1_double", MassKg = 10, LengthM = 1.5, DiameterM = 0.08, SpanM = 0.14, FinAreaM2 = 0.02,
                DragAreaM2 = 0.0022, BlastKg = 3, Pierce = 400, RangeM = 5000, PriceM = 0.04, GLimit = 20, Motors = new[] { (2750.0, 2.0, 4.0) } },
            new StockMunition { Label = "AAM-29 Scythe", Kind = MunitionDef.Radar, Single = "AAM2_single", Double = "AAM2_double", Bay = "AAM2_single_internal", BayDouble = "AAM2_double_internal",
                MassKg = 160, LengthM = 3.5, DiameterM = 0.18, SpanM = 0.56, FinAreaM2 = 0.5, DragAreaM2 = 0.0115, BlastKg = 19, Pierce = 400, RangeM = 35000, PriceM = 0.89, GLimit = 30, Motors = new[] { (30000.0, 2.0, 30.0), (14000.0, 6.0, 30.0) } },
            new StockMunition { Label = "AAM-36 Scimitar", Kind = MunitionDef.Radar, Single = "AAM4_single", Double = "AAM4_double", Bay = "AAM4_single_internal", BayDouble = "AAM4_double_internal",
                MassKg = 200, LengthM = 3.7, DiameterM = 0.2, SpanM = 0.7, FinAreaM2 = 0.5, DragAreaM2 = 0.018, BlastKg = 25, Pierce = 400, RangeM = 100000, PriceM = 2.1, GLimit = 30, Motors = new[] { (15000.0, 3.0, 15.0), (8500.0, 60.0, 50.0) } },
            new StockMunition { Label = "ARAD-45", Kind = MunitionDef.AntiRadar, Single = "ARM2_single", Bay = "ARM2_single_internal", MassKg = 180, LengthM = 2.9, DiameterM = 0.22, SpanM = 0.6, FinAreaM2 = 0.5,
                DragAreaM2 = 0.0315, BlastKg = 32, Pierce = 0, RangeM = 25000, PriceM = 0.39, GLimit = 20, Motors = new[] { (20000.0, 7.0, 68.0) } },
            new StockMunition { Label = "ARAD-116", Kind = MunitionDef.AntiRadar, Single = "ARM1_single", Double = "ARM1_double", BayDouble = "ARM1_internalx2", MassKg = 400, LengthM = 4.4, DiameterM = 0.26, SpanM = 0.9, FinAreaM2 = 0.5,
                DragAreaM2 = 0.013, BlastKg = 70, Pierce = 0, RangeM = 60000, PriceM = 0.68, GLimit = 20, Motors = new[] { (50000.0, 2.0, 30.0), (23000.0, 10.0, 120.0) } },
            new StockMunition { Label = "AGM-48", Kind = MunitionDef.Ground, Single = "AGM1_single", Double = "AGM1_double", Bay = "AGM1_single_internal", BayDouble = "AGM1_double_internal_inline",
                MassKg = 50, LengthM = 1.7, DiameterM = 0.18, SpanM = 0.4, FinAreaM2 = 0.1, DragAreaM2 = 0.0068, BlastKg = 9, Pierce = 1550, RangeM = 10000, PriceM = 0.07, GLimit = 20, Motors = new[] { (4000.0, 3.5, 20.0) } },
            new StockMunition { Label = "AGM-68", Kind = MunitionDef.Ground, Single = "AGM_heavy_single", Double = "AGM_heavyx2", Bay = "AGM_heavy_internal", BayDouble = "AGM_heavy_internalx2",
                MassKg = 250, LengthM = 2.5, DiameterM = 0.3, SpanM = 0.72, FinAreaM2 = 0.5, DragAreaM2 = 0.0345, BlastKg = 130, Pierce = 2500, RangeM = 15000, PriceM = 0.12, GLimit = 20, Motors = new[] { (22000.0, 3.5, 100.0) } },
            new StockMunition { Label = "AGM-99", Kind = MunitionDef.Cruise, Single = "AShM2_single", Double = "AShM2_double", Bay = "AShM2_internal_single", BayDouble = "AShM2_internalx2_stack",
                MassKg = 450, LengthM = 3.8, DiameterM = 0.35, SpanM = 0.7, FinAreaM2 = 2.5, DragAreaM2 = 0.06, BlastKg = 250, Pierce = 150, RangeM = 100000, PriceM = 1.25, GLimit = 0, Motors = new[] { (3600.0, 300.0, 100.0) } },
            new StockMunition { Label = "PAB-80LR", Kind = MunitionDef.Glide, Single = "bomb_glide1_single", Double = "bomb_glide1_double", MassKg = 125, LengthM = 2.0, DiameterM = 0.2, SpanM = 0.4, FinAreaM2 = 0.5,
                DragAreaM2 = 0.0085, BlastKg = 80, Pierce = 0, RangeM = 10000, PriceM = 0.06, GLimit = 0 },
            new StockMunition { Label = "PAB-250LR", Kind = MunitionDef.Glide, Single = "bomb_250_glide_single", Double = "bomb_250_glide_double", Bay = "bomb_250_glide_internal", BayDouble = "bomb_250_glide_internalx2",
                MassKg = 270, LengthM = 2.25, DiameterM = 0.28, SpanM = 0.4, FinAreaM2 = 1.0, DragAreaM2 = 0.017, BlastKg = 200, Pierce = 350, RangeM = 10000, PriceM = 0.105, GLimit = 0 },
            new StockMunition { Label = "PAB-250", Kind = MunitionDef.Bomb, Single = "bomb_250_single", Bay = "bomb_250_internal", BayDouble = "bomb_250_internalx2", MassKg = 250, LengthM = 2.25, DiameterM = 0.28, SpanM = 0.4,
                FinAreaM2 = 0.2, DragAreaM2 = 0.0096, BlastKg = 200, Pierce = 350, RangeM = 5000, PriceM = 0.015, GLimit = 0 },
            new StockMunition { Label = "PAB-125", Kind = MunitionDef.Bomb, Single = "bomb_125_single", Double = "bomb_125_double", BayDouble = "bomb_125_internalx2", MassKg = 125, LengthM = 1.75, DiameterM = 0.22, SpanM = 0.3,
                FinAreaM2 = 0.1, DragAreaM2 = 0.0048, BlastKg = 100, Pierce = 200, RangeM = 4000, PriceM = 0.01, GLimit = 0 },
            new StockMunition { Label = "GPO-500", Kind = MunitionDef.Bomb, Single = "bomb_500_single", Double = "bomb_500_double", Bay = "bomb_500_internal", BayDouble = "bomb_500_internalx2", MassKg = 500, LengthM = 2.7, DiameterM = 0.38,
                SpanM = 0.55, FinAreaM2 = 0.5, DragAreaM2 = 0.024, BlastKg = 400, Pierce = 500, RangeM = 5000, PriceM = 0.02, GLimit = 0 },
            new StockMunition { Label = "GPO-2P Auger", Kind = MunitionDef.Bomb, Single = "bomb_penetrator1_mount", BayDouble = "bomb_penetrator1_internalx2", MassKg = 1000, LengthM = 4.6, DiameterM = 0.45, SpanM = 0.7,
                FinAreaM2 = 1.0, DragAreaM2 = 0.048, BlastKg = 800, Pierce = 3000, RangeM = 5000, PriceM = 0.15, GLimit = 0 },
        };

        /// <summary>The stock weapon of the same kind nearest in weight (a heavy piercing bomb is built on the bunker buster).</summary>
        public static StockMunition Nearest(string kind, double massKg, bool piercing = false)
        {
            var same = Stock.Where(s => s.Kind == kind).ToList();
            if (same.Count == 0) same = Stock.Where(s => s.Kind == MunitionDef.Heat).ToList();
            if (kind == MunitionDef.Bomb) same = same.Where(s => (s.Pierce > 1000) == (piercing && massKg > 400)).ToList();
            return same.OrderBy(s => System.Math.Abs(System.Math.Log(s.MassKg / System.Math.Max(1, massKg)))).First();
        }

        public static double Density(double heightM) => 1.225 * System.Math.Pow(System.Math.Max(0.05, 1 - 2.25577e-5 * heightM), 4.2559);

        /// <summary>Panels outside the body, both pairs seen from above (m2).</summary>
        private static double Panels(double spanM, double chordM, double bodyM, double taper) => System.Math.Max(0, spanM - bodyM) * chordM * taper;

        public static MunitionReport Of(MunitionDef def)
        {
            var m = def.Clone().Tidy();
            double d = m.DiameterM, L = m.LengthM, front = System.Math.PI / 4 * d * d;
            var r = new MunitionReport { Id = m.Id, Name = m.Name, Kind = m.Kind };

            // Room: the body less its walls and what sits in the nose. Explosive and solid fuel both weigh about 1.7 kg a litre.
            double volume = front * (L - 0.45 * m.NoseLength * d);
            bool jet = m.Kind == MunitionDef.Cruise;
            double seeker = m.Kind == MunitionDef.Bomb ? 0.35 * d : m.Kind == MunitionDef.Glide ? 0.6 * d : 0.12 + 1.1 * d;
            double room = System.Math.Max(0, 0.82 * volume - front * seeker) * (jet ? 1150 : 1700);
            double asked = m.WarheadKg + m.FuelKg, k = asked > room ? room / asked : 1;
            r.Fits = k > 0.999; r.RoomKg = room; r.WarheadKg = m.WarheadKg * k; r.FuelKg = m.FuelKg * k;

            // Weight: skin (thicker for hard turns), fins, seeker, warhead, fuel.
            double fins = Panels(m.FinSpanM, m.FinChordM, d, 0.8), canards = Panels(m.CanardSpanM, m.CanardChordM, d, 0.75), wings = Panels(m.WingSpanM, m.WingChordM, d, 0.85);
            double skin = System.Math.PI * d * L * (m.Unpowered ? 13 : 12) * (0.8 + m.GLimit / 150) * (0.35 + 0.65 * System.Math.Min(1, d / 0.15));
            double head = m.Kind == MunitionDef.Bomb ? 4 + 25 * front : m.Kind == MunitionDef.Glide ? 8 + 60 * front : m.Kind == MunitionDef.Heat ? 0.6 + 690 * front : m.Kind == MunitionDef.Radar ? 8 + 700 * front : 6 + 300 * front;
            r.MassKg = skin + head + (2 * fins + 2 * canards) * 14 + wings * 22 + (jet ? 45 : 0) + r.WarheadKg + r.FuelKg;
            r.GLimit = m.GLimit;
            var s = r.Stock = Nearest(m.Kind, r.MassKg, m.Piercing);
            r.BasedOn = s.Label;

            // Lift and drag.
            r.FinAreaM2 = fins + canards + wings + 0.4 * L * d;
            double blunt = m.Nose == "flat" ? 0.35 : m.Nose == "dome" ? 0.10 : 0;
            double nose = 0.24 + blunt + 0.30 * System.Math.Pow(System.Math.Max(0, 1 - m.NoseLength / 2.5), 2);
            r.DragAreaM2 = front * nose + 0.012 * (fins + canards + wings);

            // The motor: what the fuel gives, over the time asked for.
            double push = jet ? Jet : Rocket;
            bool two = !m.Unpowered && m.SustainShare > 0.02 && m.SustainS > 0.5;
            double later = two ? r.FuelKg * m.SustainShare : 0, first = r.FuelKg - later;
            r.Motors = r.FuelKg <= 0 ? new (double, double, double)[0]
                     : two ? new[] { (push * first / m.BurnS, m.BurnS, first), (push * later / m.SustainS, m.SustainS, later) }
                     : new[] { (push * first / m.BurnS, m.BurnS, first) };

            double reach, stock;
            if (m.Unpowered)
            {
                reach = Fall(r.FinAreaM2, r.DragAreaM2, r.MassKg); stock = Fall(s.FinAreaM2, s.DragAreaM2, s.MassKg);
                r.TopSpeed = 0;
            }
            else
            {
                var flown = new List<double[]>();
                (reach, r.TopSpeed) = Fly(r.MassKg, r.Motors, r.FinAreaM2, r.DragAreaM2, flown);
                r.Path = flown;
                stock = Fly(s.MassKg, s.Motors, s.FinAreaM2, s.DragAreaM2).reach;
            }
            // The seeker sets how far it is any use: a heat seeker built huge still has to see its target.
            double most = m.Kind == MunitionDef.Heat ? 2 : m.Unpowered ? 4 : 2.5;
            r.RangeKm = s.RangeM * System.Math.Max(0.1, System.Math.Min(most, stock > 0 ? reach / stock : 1)) / 1000;

            if (r.Path.Count > 0)
            {
                // The game counts reach by the stock weapon it is set against: the drawn flight ends there too.
                double fit = reach > 0 ? r.RangeKm * 1000 / reach : 1;
                foreach (var p in r.Path) { p[0] = System.Math.Round(p[0] * fit / 1000, 3); p[1] = System.Math.Round(p[1], 1); p[2] = System.Math.Round(p[2] * fit, 2); p[3] = System.Math.Round(System.Math.Min(m.GLimit, p[3]), 1); }
                r.ChaseKm = System.Math.Round(System.Math.Min(r.RangeKm, r.Path.Max(p => p[0] - LaunchSpeed * p[2] / 1000)), 2);
            }
            r.Blast = r.WarheadKg * (m.Piercing ? 0.75 : 1);
            r.Pierce = m.Piercing ? System.Math.Min(4000, 900 * System.Math.Pow(r.WarheadKg, 0.25)) : s.Kind == MunitionDef.Heat || s.Kind == MunitionDef.Radar ? 400 : System.Math.Min(500, 25 * System.Math.Sqrt(r.WarheadKg));
            r.PriceM = s.PriceM * System.Math.Pow(r.MassKg / s.MassKg, 0.6) * System.Math.Pow(System.Math.Max(0.2, r.RangeKm * 1000 / s.RangeM), 0.35)
                       * (s.GLimit > 0 ? System.Math.Pow(System.Math.Max(0.3, m.GLimit / s.GLimit), 0.25) : 1);

            if (!r.Fits) r.Tips.Add($"Too much for this body: there's room for about {room:0} kg of warhead and fuel, so it carries {r.WarheadKg:0.#} kg of warhead" + (r.FuelKg > 0 ? $" and {r.FuelKg:0.#} kg of fuel." : "."));
            double pull = 0.5 * Density(LaunchHeight) * System.Math.Pow(m.Unpowered || jet ? 250 : System.Math.Max(300, 0.7 * r.TopSpeed), 2) * r.FinAreaM2 / (r.MassKg * 9.81);
            if (pull < m.GLimit * 0.6) r.Tips.Add($"Its fins are too small for {m.GLimit:0} g: it can turn at about {pull:0} g. Make them bigger or the weapon lighter.");
            if (fins < 0.08 * L * d) r.Tips.Add("Its tail fins hardly reach outside the body, so it will wander. Make them wider.");
            if (jet && r.TopSpeed < 180) r.Tips.Add("Its jet is too weak to hold its speed. Shorten the burn or add fuel.");
            if (!m.Unpowered && !jet && r.TopSpeed < 400) r.Tips.Add("It stays slow for a missile. Add fuel or shorten the burn.");
            return r;
        }

        /// <summary>Flies it level from 5 km at 250 m/s until it is slower than 200 m/s: how far it got and its top speed.</summary>
        private static (double reach, double top) Fly(double mass, (double thrust, double burn, double fuel)[] motors, double area, double dragArea, List<double[]>? path = null)
        {
            double next = 0, rho = Density(LaunchHeight), v = LaunchSpeed, x = 0, t = 0, top = v, dt = 0.05, left = motors.Sum(q => q.burn);
            while (t < 1500)
            {
                double at = t, thrust = 0;
                foreach (var q in motors) { if (at < q.burn) { thrust = q.thrust; mass -= q.fuel / q.burn * dt; break; } at -= q.burn; }
                // Drag: its own, more past the speed of sound, and what holding itself up costs.
                double mach = v / 320, own = dragArea * (mach < 0.9 ? 1 : mach < 1.1 ? 1 + 2 * (mach - 0.9) : 1.4);
                double q0 = 0.5 * rho * v * v, cl = mass * 9.81 / (q0 * area);
                v += (thrust - q0 * (own + area * 0.35 * cl * cl)) / mass * dt;
                x += v * dt; t += dt; top = System.Math.Max(top, v);
                if (path != null && t >= next) { path.Add(new[] { x, v, t, 0.5 * rho * v * v * area / (mass * 9.81) }); next = t + System.Math.Max(0.5, t / 25); }
                if (v < 200 && t > left) break;
                if (v < 80) break;
                if (t > 30) dt = 0.25;
            }
            path?.Add(new[] { x, v, t, 0.5 * rho * v * v * area / (mass * 9.81) });
            return (x, top);
        }

        /// <summary>How far it carries when let go at 5 km and 250 m/s: its glide, or for a plain bomb hardly more than its fall.</summary>
        private static double Fall(double area, double dragArea, double mass)
        {
            double glide = System.Math.Max(0.5, System.Math.Min(12, 0.5 * System.Math.Sqrt(area / System.Math.Max(1e-4, dragArea))));
            // A light body on big wings flies slower and loses less; a dense one falls more like a stone.
            double load = mass * 9.81 / System.Math.Max(0.02, area);
            return LaunchSpeed * System.Math.Sqrt(2 * LaunchHeight / 9.81) * 0.5 + LaunchHeight * glide * System.Math.Min(1, 6000 / load);
        }
    }
}
