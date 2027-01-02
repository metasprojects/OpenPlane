using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;

namespace OpenPlane.Core.Physics
{
    /// <summary>
    /// The game's own propeller (its ConstantSpeedProp): each blade is one lifting point at three quarters of its length, held at an angle of
    /// attack the throttle sets, which gives way when the engine can't keep the blades at their speed. Worked out here, so the
    /// mod can give a stock plane's propeller the thrust and power of the design's: without that a plane has the stock propeller's pull,
    /// whatever propeller it was drawn with.
    /// </summary>
    public sealed class PropBlades
    {
        public int Blades { get; set; }
        /// <summary>From the hub to the tip (m).</summary>
        public double LengthM { get; set; }
        public double Efficiency { get; set; }
        public double Drag { get; set; }
        public double LimitRpm { get; set; }
        /// <summary>The blades' angle of attack at full throttle (degrees).</summary>
        public double TargetAoaDeg { get; set; }

        private const double Air = 1.225, Deg = System.Math.PI / 180;

        /// <summary>At full throttle, standing still or flying at <paramref name="speedMs"/> at sea level: thrust, the power it takes, how close to its
        /// full speed it turns, and the blades' angle to the air they meet.</summary>
        public (double thrustN, double powerW, double rpmShare, double aoaDeg) Full(double powerW, double speedMs = 0)
        {
            (double t, double p, double a) At(double share)
            {
                double aoa = System.Math.Max(-1, TargetAoaDeg * (1 + System.Math.Min(0, (share - 1) * 10)));
                double v = Speed(share), meets = System.Math.Sqrt(v * v + speedMs * speedMs), comes = System.Math.Atan2(speedMs, v);
                // (Near the speed of sound a blade gives less and drags more.)
                double fast = System.Math.Max(1, (meets - 300) / 30), lift = Lift(aoa, meets) / fast, drag = Blades * Air * meets * meets * Drag * fast;
                return (lift * System.Math.Cos(comes + aoa * Deg) - drag * System.Math.Sin(comes), (lift * System.Math.Sin(comes + aoa * Deg) + drag * System.Math.Cos(comes)) * v, aoa);
            }
            double lo = 0.3, hi = 1;
            if (At(1).p > powerW)
                for (int i = 0; i < 50; i++) { double mid = (lo + hi) / 2; if (At(mid).p > powerW) hi = mid; else lo = mid; }
            else lo = 1;
            var r = At(lo);
            return (r.t, r.p, lo, r.a);
        }

        private double Speed(double share) => 0.75 * LengthM * LimitRpm * 2 * System.Math.PI / 60 * share;
        /// <summary>All blades' lift across the air they meet (N).</summary>
        private double Lift(double aoaDeg, double v) => Air * System.Math.PI * LengthM * LengthM * v * v * 2 * Efficiency * System.Math.Sin(aoaDeg * Deg);

        /// <summary>Metres a second between the places of <see cref="Shares"/>.</summary>
        public const double ShareStepMs = 20;

        /// <summary>
        /// The game's propeller loses its pull faster with speed than a good one does (it was 17 % short of the engine builder's test stand at 100 m/s).
        /// This is how many times its own pull the designs' propellers give at 0, 20, 40 ... m/s, for the mod to add the difference.
        /// </summary>
        public static double[] Shares(IList<PropBlades> game, double powerEachW, IEnumerable<EngineDef> designs, double helpN)
        {
            var props = designs.Where(e => (e.PowerKw ?? 0) > 0).ToList();
            double still = game.Sum(b => b.Full(powerEachW).thrustN); var r = new double[13];
            r[0] = 1;       // (standing still the blades are already set for the design's pull)
            for (int i = 1; i < r.Length; i++)
            {
                double v = i * ShareStepMs, gives = game.Sum(b => b.Full(powerEachW, v).thrustN);
                r[i] = gives < 0.08 * still ? r[i - 1] : System.Math.Max(0.6, System.Math.Min(1.8, (props.Sum(e => Performance.ThrustOf(e, v, 0, true)) + helpN * gives / still) / gives));
            }
            return r;
        }

        /// <summary>
        /// This propeller changed so that it gives <paramref name="wantThrustN"/> for <paramref name="wantPowerW"/> where it gave its own for
        /// <paramref name="powerW"/>. It keeps its size and speed; how steep its blades stand and how much air they take changes.
        /// </summary>
        public PropBlades For(double powerW, double wantThrustN, double wantPowerW)
        {
            var (thrust, used, share, _) = Full(powerW);
            var r = (PropBlades)MemberwiseClone();
            if (!(thrust > 0) || !(used > 0) || !(wantThrustN > 0) || !(wantPowerW > 0)) return r;
            double v = Speed(share), dragPower = Blades * Air * v * v * v * Drag, part = System.Math.Min(0.5, dragPower / used);
            double aoa = System.Math.Atan(wantPowerW * (1 - part) / (wantThrustN * v)) / Deg;
            aoa = System.Math.Max(2, System.Math.Min(14, aoa));
            r.Drag = Drag * wantPowerW / used;
            r.Efficiency = wantThrustN / (Air * System.Math.PI * LengthM * LengthM * v * v * 2 * System.Math.Sin(aoa * Deg) * System.Math.Cos(aoa * Deg));
            r.TargetAoaDeg = aoa / System.Math.Max(0.1, 1 + (share - 1) * 10);
            return r;
        }
    }
}
