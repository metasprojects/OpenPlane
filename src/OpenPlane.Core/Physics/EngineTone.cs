using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;

namespace OpenPlane.Core.Physics
{
    /// <summary>How a plane's engines sound beside the stock ones whose recordings they use: smaller ones higher, bigger ones lower, a propeller by how often its blades come round.</summary>
    public static class EngineTone
    {
        private static double In(double v, double a, double b) => double.IsNaN(v) || double.IsInfinity(v) ? 1 : System.Math.Max(a, System.Math.Min(b, v));

        /// <summary>Jets: a fan half as wide turns twice as fast; half of that is heard, so that no engine turns into a mosquito.</summary>
        public static double Jet(IEnumerable<EngineDef> ours, double stockThrustN, int stockCount)
        {
            var jets = ours.Where(e => EngineExits.IsJet(e) && e.Type != EngineCurves.Ramjet && e.Type != EngineCurves.Rocket && e.MaxThrustN > 0).ToList(); if (jets.Count == 0 || !(stockThrustN > 0) || stockCount < 1) return 1;
            double one = jets.Average(e => e.MaxThrustN), stock = stockThrustN / stockCount;
            // (width goes with the root of the thrust, and the pitch with the root of the width)
            return In(System.Math.Pow(stock / one, 0.25), 0.72, 1.5);
        }

        /// <summary>Whether anything spins in there: ramjets and rockets only roar.</summary>
        public static bool Whines(IEnumerable<EngineDef> ours) => ours.Any(e => e.MaxThrustN > 0 && (e.Type == "turbofan" || e.Type == "turbojet"));

        /// <summary>The roar behind: a rocket's is deep, a small jet's lighter.</summary>
        public static double Roar(IEnumerable<EngineDef> ours, double stockThrustN, int stockCount)
        {
            var jets = ours.Where(e => EngineExits.IsJet(e) && e.MaxThrustN > 0).ToList(); if (jets.Count == 0) return 1;
            double most = jets.Max(e => e.MaxThrustN), rocket = jets.Where(e => e.Type == EngineCurves.Rocket).Sum(e => e.MaxThrustN) / jets.Sum(e => e.MaxThrustN), size = stockThrustN > 0 && stockCount > 0 ? System.Math.Pow(stockThrustN / stockCount / most, 0.12) : 1;
            return In(size, 0.8, 1.25) * (1 - 0.22 * rocket);
        }

        /// <summary>A designed propeller: how often a blade comes round, beside the stock one's.</summary>
        public static double Prop(EngineDef e, double stockTurnsPerS, int stockBlades)
        {
            if (e.MadeProp() is not { } made || !(stockTurnsPerS > 0) || stockBlades < 1) return 1;
            return In(System.Math.Sqrt(made.PropRpm / 60 * made.D.Blades / (stockTurnsPerS * stockBlades)), 0.6, 1.5);
        }
    }
}
