using System.Collections.Generic;
using System.Linq;

namespace OpenPlane.Core.Physics
{
    /// <summary>Rules for putting a design's surfaces onto the stock plane's parts in the game.</summary>
    public static class LiftMatch
    {
        /// <summary>
        /// Which moving surfaces steer the plane's nose up and down: those with at least a third of the strongest one's pull. They belong on stock parts
        /// that move with the stick's pitch, however near another one is. (A tail that also rolls went onto the stock flaps of a short jet, which left it
        /// without pitch control: it flew, but dropped its nose on the way in to land.)
        /// </summary>
        /// <param name="pieces">For each surface: degrees it turns for a full pull, its area (m²), and how far it sits from the centre of gravity (m).</param>
        public static bool[] SteersPitch(IEnumerable<(double degrees, double area, double arm)> pieces)
        {
            var pull = pieces.Select(p => System.Math.Abs(p.degrees * p.area * p.arm)).Select(v => double.IsNaN(v) || double.IsInfinity(v) ? 0 : v).ToList();
            double most = pull.DefaultIfEmpty(0).Max();
            return pull.Select(v => v > 1e-6 && v >= most / 3).ToArray();
        }
    }
}
