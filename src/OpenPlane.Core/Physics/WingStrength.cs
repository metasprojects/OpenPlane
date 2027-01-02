using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;

namespace OpenPlane.Core.Physics
{
    using Math = System.Math;

    /// <summary>How many g a wing takes before it breaks, and what that costs in weight.</summary>
    public static class WingStrength
    {
        public const double Least = 2, Most = 30;

        /// <summary>The g limit a plane is built round, and what its wings are made for: half as much again, as real ones are.</summary>
        public static double Limit(HandlingDef? h) => h != null && h.GLimit > 0 ? h.GLimit : 9;
        public static double Usual(HandlingDef? h) => 1.5 * Limit(h);

        public static double? Clean(double? holds) => holds > 0 && !double.IsInfinity(holds.Value) ? Math.Max(Least, Math.Min(Most, holds.Value)) : (double?)null;

        /// <summary>The wing's weight against one made for the usual load (wing weight goes with about the 0.55th power of the load it is built for).</summary>
        public static double Weight(double? holds, HandlingDef? h) => Clean(holds) is double g ? Math.Pow(g / Usual(h), 0.55) : 1;

        /// <summary>The g at which the first wing goes, or 0 when none has a number of its own (it then never breaks from pulling).</summary>
        public static double First(IEnumerable<WingPanel> wings) => wings.Where(w => Math.Abs(w.Up[1]) > 0.5).Select(w => Clean(w.HoldsG)).Where(g => g != null).Select(g => g!.Value).DefaultIfEmpty(0).Min();
    }
}
