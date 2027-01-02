using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;

namespace OpenPlane.Core.Physics
{
    /// <summary>
    /// A plane's jets when at least one of them came out of the engine builder: how much of their thrust they have left at a speed and height, and what
    /// they burn there. The game's own engines are scaled by these numbers while the plane flies.
    /// </summary>
    public sealed class DesignedJets
    {
        private readonly List<EngineDef> _jets;
        private readonly double _dry, _extra, _fuel, _extraFuel;
        /// <summary>From idle to full power (s), the slowest engine's.</summary>
        public double SpoolS { get; }

        private DesignedJets(List<EngineDef> jets)
        {
            _jets = jets; _dry = jets.Sum(e => e.MaxThrustN); _extra = jets.Sum(e => System.Math.Max(0, e.AfterburnerThrustN - e.MaxThrustN));
            // What ordinary engines of their kind and thrust burn on the runway: the game's own consumption stands for that.
            _fuel = jets.Sum(e => e.MaxThrustN * EngineCurves.Burn(e.Type == EngineCurves.Ramjet || e.Type == EngineCurves.Rocket ? "turbojet" : e.Type, 0, false, Burner(e)));
            _extraFuel = jets.Where(Burner).Sum(e => e.AfterburnerThrustN * EngineCurves.Burn(e.Type, 0, true) - e.MaxThrustN * EngineCurves.Burn(e.Type, 0, false, true));
            SpoolS = jets.Max(e => e.Made()?.SpoolS ?? 0); if (SpoolS <= 0) SpoolS = 1;     // (rockets and ramjets light within a second)
        }

        private static bool Burner(EngineDef e) => e.AfterburnerThrustN > e.MaxThrustN;

        /// <summary>Null when no engine was designed (or there is nothing to scale): the game's own curves are right then.</summary>
        /// <param name="boosterN">The booster of a plane that has nothing but ramjets (<see cref="EngineCurves.BoosterN"/>).</param>
        public static DesignedJets? Of(IEnumerable<EngineDef> jets, double boosterN = 0)
        {
            var list = jets.Where(e => e != null && e.MaxThrustN > 0).ToList();
            if (!list.Any(e => e.Made() != null || e.MadeRam() != null || e.MadeRocket() != null)) return null;
            if (boosterN > 0) list.Add(new EngineDef { Type = EngineCurves.Booster, MaxThrustN = boosterN });
            return new DesignedJets(list);
        }

        private double Sum(double mach, double height, bool wet)
        {
            double v = mach * Performance.Atmosphere(height).a;
            return _jets.Sum(e => Performance.ThrustOf(e, v, height, wet));
        }

        /// <summary>The share of their standing thrust, without afterburners.</summary>
        public double Dry(double mach, double height) => Sum(mach, height, false) / _dry;
        /// <summary>The share of what the afterburners add standing still.</summary>
        public double Extra(double mach, double height) => _extra > 0 ? System.Math.Max(0, Sum(mach, height, true) - Sum(mach, height, false)) / _extra : 0;
        /// <summary>Fuel at full throttle, 1 being what ordinary engines of this thrust burn on the runway.</summary>
        public double Fuel(double mach, double height) => _jets.Sum(e => Performance.FullFuel(e, mach, height, false)) / _fuel;
        /// <summary>The same for what the afterburners add.</summary>
        public double ExtraFuel(double mach, double height) => _extraFuel > 0 ? System.Math.Max(0, _jets.Where(Burner).Sum(e => Performance.FullFuel(e, mach, height, true) - Performance.FullFuel(e, mach, height, false))) / _extraFuel : 0;
    }
}
