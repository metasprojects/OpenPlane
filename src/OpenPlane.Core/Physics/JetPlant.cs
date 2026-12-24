using System.Collections.Generic;
using System.Linq;

namespace OpenPlane.Core.Physics
{
    /// <summary>
    /// The thrust of a plane's jet engines at a throttle setting, as Nuclear Option works it out (Turbojet and JetNozzle):
    /// dry thrust follows the engine's speed, which follows the throttle; each afterburner fades in over its own stretch of
    /// throttle, and only with the engine above 85 % of its top speed.
    /// </summary>
    public sealed class JetPlant
    {
        private sealed class Engine { public double ThrustN, From, To, IdleRpm, MaxRpm; }
        private sealed class Burner { public double ThrustN, From, To; }

        private readonly List<Engine> _engines = new List<Engine>();
        private readonly List<Burner> _burners = new List<Burner>();

        public bool HasEngines => _engines.Count > 0;

        public JetPlant AddEngine(double thrustN, double throttleFrom, double throttleTo, double idleRpm, double maxRpm)
        {
            if (thrustN > 0 && !double.IsInfinity(thrustN) && maxRpm > 0 && idleRpm >= 0 && idleRpm < maxRpm)
                _engines.Add(new Engine { ThrustN = thrustN, From = throttleFrom, To = throttleTo, IdleRpm = idleRpm, MaxRpm = maxRpm });
            return this;
        }

        public JetPlant AddAfterburner(double thrustN, double throttleFrom, double throttleTo)
        {
            if (thrustN > 0 && !double.IsInfinity(thrustN)) _burners.Add(new Burner { ThrustN = thrustN, From = throttleFrom, To = throttleTo });
            return this;
        }

        public double ThrustAt(double throttle)
        {
            double dry = 0, spin = 0;
            foreach (var e in _engines)
            {
                double rpm = e.IdleRpm + (e.MaxRpm - e.IdleRpm) * Ramp(throttle, e.From, e.To);
                dry += e.ThrustN * Clamp01((rpm - 0.85 * e.IdleRpm) / (e.MaxRpm - e.IdleRpm));
                spin = System.Math.Max(spin, rpm / e.MaxRpm);
            }
            return spin > 0.85 ? dry + _burners.Sum(b => b.ThrustN * Ramp(throttle, b.From, b.To)) : dry;
        }

        /// <summary>0 at <paramref name="from"/>, 1 at <paramref name="to"/>; a step when the two are the same.</summary>
        private static double Ramp(double t, double from, double to) => to > from ? Clamp01((t - from) / (to - from)) : t >= from ? 1 : 0;

        private static double Clamp01(double v) => v > 0 ? v < 1 ? v : 1 : 0;
    }
}
