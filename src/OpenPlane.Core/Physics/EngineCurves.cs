using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;

namespace OpenPlane.Core.Physics
{
    /// <summary>
    /// What an engine gives and burns away from the runway: ramjets by speed, electric motors from a battery. The app's estimates
    /// and the mod use the same curves.
    /// </summary>
    public static class EngineCurves
    {
        public const string Ramjet = "ramjet";
        /// <summary>A rocket engine: carries its own oxygen, so it pulls at any height and speed.</summary>
        public const string Rocket = "rocket";
        /// <summary>A solid booster for planes that have nothing but ramjets (never in a design, only in the sums).</summary>
        public const string Booster = "booster";

        /// <summary>The share of its thrust an engine gives at a speed (Mach): 1 for everything but ramjets and boosters.</summary>
        public static double Share(string? type, double mach)
        {
            if (type == Ramjet)
            {
                if (mach > 3.5) return System.Math.Max(0, 1 - (mach - 3.5) / 2);
                double x = System.Math.Max(0, System.Math.Min(1, (mach - 0.5) / 2));
                return x * x * (3 - 2 * x);
            }
            if (type == Booster) return System.Math.Max(0, System.Math.Min(1, (1.6 - mach) / 0.4));
            return 1;
        }

        /// <summary>The booster's thrust (N) for a plane whose engines are all ramjets; 0 for every other plane.</summary>
        public static double BoosterN(IEnumerable<EngineDef> engines, double grossKg)
        {
            var pushing = engines.Where(e => e != null && (e.MaxThrustN > 0 || e.PowerKw > 0)).ToList();
            return pushing.Count > 0 && pushing.All(e => e.Type == Ramjet) ? System.Math.Round(0.6 * grossKg * 9.81) : 0;
        }

        /// <summary>Electric motors: a battery holds 0.25 kWh a kilogram and gives 90 % of it to the propeller shaft. The plane's fuel is its battery.</summary>
        public const double BatteryKgPerJoule = 1 / (0.25 * 0.9 * 3.6e6);
        /// <summary>
        /// What the game's turbine needs to give the power of propeller engines from the engine builder at every height: the game takes the thin air's share off itself,
        /// so it is given back here. Kilometres and factors; null when none of the plane's engines comes from the builder.
        /// </summary>
        public static (double Km, double Factor)[]? PowerByHeight(OpenPlane.Core.Design.AircraftDesign d, System.Func<double, double> density)
        {
            var all = d.Engines.Where(e => (e.PowerKw ?? 0) > 0).ToList(); if (!all.Any(e => e.MadeProp() != null)) return null;
            double most = all.Sum(e => e.PowerKw!.Value), ground = density(0);
            // (an engine beside them without a design of its own keeps the game's way: as its air thins)
            return Enumerable.Range(0, 21).Select(km =>
            {
                double h = km * 1000, air = System.Math.Max(0.03, density(h) / ground);
                return ((double)km, all.Sum(e => e.MadeProp() is { } made ? e.PowerKw!.Value * made.At(h, 0).Kw / made.PowerKw / air : e.PowerKw!.Value) / most);
            }).ToArray();
        }

        /// <summary>What those engines burn at full power on the ground (kg/s), the ones without a design left out.</summary>
        public static double DesignedFuel(OpenPlane.Core.Design.AircraftDesign d) => d.Engines.Sum(e => e.MadeProp() is { } made ? made.FuelKgS * e.PowerKw!.Value / made.PowerKw : 0);

        public static bool IsElectric(EngineDef e) => e != null && e.Type == "electric-prop";

        /// <summary>Fuel a jet burns for a newton of thrust, or a propeller engine for a watt (kg a second).</summary>
        /// <param name="fighter">A turbofan with an afterburner: little air goes past its core, so it burns more than an airliner's even without it.</param>
        public static double Burn(string? type, double mach, bool afterburner, bool fighter = false)
        {
            switch (type)
            {
                case Booster: return 0;     // its propellant isn't the plane's fuel
                case Rocket: return 4.5e-4;
                case Ramjet: return 5.5e-5 * (mach < 2.5 ? 1 + 0.5 * (2.5 - mach) : 1);
                case "turbofan": return afterburner ? 5.4e-5 : fighter ? 2.3e-5 * (1 + 0.3 * mach) : 1.7e-5 * (1 + 0.4 * mach);
                case "electric-prop": return BatteryKgPerJoule;
                case "turboprop": return 8.6e-8;
                case "piston-prop": return 7.6e-8;
                default: return afterburner ? 5.6e-5 : 2.4e-5 * (1 + 0.2 * mach);
            }
        }
    }
}
