using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;

namespace OpenPlane.Core.Physics
{
    /// <summary>
    /// Which of the stock plane's landing-gear legs stands under which wheel of the design. Legs on the centre line take centre wheels and
    /// side legs wheels on their side, first those on the same side of the balance point. A pair of side legs with no wheels of their own
    /// (the game's tilt-wing has two nose legs) shares a wheel on the centre line, close together, instead of standing beside the plane, once another pair has its wheels.
    /// </summary>
    public static class GearMatch
    {
        /// <summary>Nearer the centre line than this, a wheel or leg counts as on it (m).</summary>
        public const double Centre = 0.35;

        /// <summary>
        /// How much more weight a nose leg carries when it moves from the stock plane's nose wheel to the design's, closer to the main legs: its spring and
        /// damper grow by this, or it bottoms out and breaks. (The Kite's stands 3.9 m ahead of its main wheels, its stock plane's 7.6 m: twice the load on the
        /// stock spring. It broke at 3.7 m/s down and held at 3.1; by the sum it gives way at 3.3, and at 4.7 like this.) Never less than the stock leg.
        /// </summary>
        public static double NoseLoad(double stockNoseZ, double noseZ, double mainZ)
            => noseZ - mainZ > 0.1 && stockNoseZ > noseZ ? System.Math.Min(3, (stockNoseZ - mainZ) / (noseZ - mainZ)) : 1;
        /// <summary>Half the distance between two legs sharing a centre wheel (m).</summary>
        public const double PairHalf = 0.3;

        public sealed class Pick
        {
            public int Leg { get; set; }
            public int Wheel { get; set; }
            /// <summary>Where the leg goes, sideways: its wheel's place, or beside the centre line for a pair sharing one wheel.</summary>
            public double X { get; set; }
            public bool Shared { get; set; }
        }

        /// <summary>
        /// A leg and a wheel this close along the plane (m) are each other's, also with the balance point between them. The starter trainer's main wheels stood a hand
        /// ahead of it and its stock legs a hand behind: the wheels got two more legs, made like the nose's, and it no longer came off the runway.
        /// </summary>
        public const double Near = 1.5;

        /// <param name="legs">The stock legs' feet, x and z.</param>
        /// <param name="wheels">The design's wheels, x and z.</param>
        /// <param name="balanceZ">The balance point.</param>
        /// <param name="keepEnds">Legs never go to a wheel at the other end of the plane (a nose leg never becomes a tail wheel).</param>
        public static List<Pick> Match(IReadOnlyList<(double x, double z)> legs, IReadOnlyList<(double x, double z)> wheels, double balanceZ, bool keepEnds)
        {
            var picks = new List<Pick>();
            var legFree = legs.Select(_ => true).ToArray();
            var wheelFree = wheels.Select(_ => true).ToArray();
            bool Mid(double x) => System.Math.Abs(x) < Centre;
            bool Ahead(double z) => z >= balanceZ;
            var order = Enumerable.Range(0, legs.Count).OrderBy(i => System.Math.Abs(legs[i].x)).ToList();

            void Take(bool sameEnd)
            {
                foreach (int i in order)
                {
                    if (!legFree[i]) continue;
                    var leg = legs[i];
                    int best = -1; double near = double.MaxValue;
                    for (int k = 0; k < wheels.Count; k++)
                    {
                        var w = wheels[k];
                        if (!wheelFree[k] || Mid(w.x) != Mid(leg.x) || (!Mid(leg.x) && w.x > 0 != leg.x > 0)) continue;
                        if (sameEnd && Ahead(w.z) != Ahead(leg.z) && System.Math.Abs(w.z - leg.z) > Near) continue;
                        double d = (w.x - leg.x) * (w.x - leg.x) + (w.z - leg.z) * (w.z - leg.z);
                        if (d < near) { near = d; best = k; }
                    }
                    if (best < 0) continue;
                    legFree[i] = wheelFree[best] = false;
                    picks.Add(new Pick { Leg = i, Wheel = best, X = wheels[best].x });
                }
            }

            Take(sameEnd: true);
            // Left and right legs side by side, still without a wheel, and a centre wheel at their end of the plane without a leg. Only a
            // second pair: the plane's main legs squeezed under a tail wheel would tip it over.
            bool stands = picks.Any(p => !Mid(legs[p.Leg].x));
            foreach (int i in order.Where(i => stands && legFree[i] && !Mid(legs[i].x) && legs[i].x < 0).ToList())
            {
                int j = order.Where(j => legFree[j] && !Mid(legs[j].x) && legs[j].x > 0 && Ahead(legs[j].z) == Ahead(legs[i].z) && System.Math.Abs(legs[j].z - legs[i].z) < 1.5)
                             .DefaultIfEmpty(-1).First();
                if (j < 0) continue;
                int k = Enumerable.Range(0, wheels.Count).Where(k => wheelFree[k] && Mid(wheels[k].x) && Ahead(wheels[k].z) == Ahead(legs[i].z))
                                  .OrderBy(k => System.Math.Abs(wheels[k].z - legs[i].z)).DefaultIfEmpty(-1).First();
                if (k < 0) continue;
                legFree[i] = legFree[j] = wheelFree[k] = false;
                double half = System.Math.Min(PairHalf, System.Math.Abs(legs[i].x));
                picks.Add(new Pick { Leg = i, Wheel = k, X = wheels[k].x - half, Shared = true });
                picks.Add(new Pick { Leg = j, Wheel = k, X = wheels[k].x + half, Shared = true });
            }
            if (!keepEnds) Take(sameEnd: false);
            return picks;
        }

        /// <summary>Whether two wheels stand on the same side of the plane, or both on its centre line.</summary>
        public static bool SameSide(double a, double b) => (System.Math.Abs(a) < Centre ? 0 : System.Math.Sign(a)) == (System.Math.Abs(b) < Centre ? 0 : System.Math.Sign(b));

        /// <summary>The most legs made on top of the stock plane's.</summary>
        public const int MostCopies = 12;

        /// <summary>
        /// The wheels no stock leg stands under, each with the leg to make another one of: one on the centre line or on the same side, at the same end
        /// of the plane, the nearest. Empty when every wheel has its leg, and when no leg stands at all.
        /// </summary>
        public static List<(int Leg, int Wheel)> Copies(IReadOnlyList<Pick> picks, IReadOnlyList<(double x, double z)> wheels, double balanceZ)
        {
            int Side(double x) => System.Math.Abs(x) < Centre ? 0 : System.Math.Sign(x);
            var taken = new HashSet<int>(picks.Select(p => p.Wheel));
            double Apart(Pick p, int k)
            {
                var (ax, az) = wheels[p.Wheel]; var (bx, bz) = wheels[k];
                double unlike = (Side(ax) == 0) != (Side(bx) == 0) ? 1e6 : Side(ax) != Side(bx) ? 1e5 : 0;
                if (az >= balanceZ != bz >= balanceZ) unlike += 1e4;
                return unlike + (ax - bx) * (ax - bx) + (az - bz) * (az - bz);
            }
            return picks.Count == 0 ? new List<(int, int)>()
                : Enumerable.Range(0, wheels.Count).Where(k => !taken.Contains(k)).Take(MostCopies).Select(k => (picks.OrderBy(p => Apart(p, k)).First().Leg, k)).ToList();
        }

        /// <summary>
        /// How big a copied leg is for a wheel that hangs higher than the one it was copied from, such as a tail wheel: as big as the design's wheel is next to the
        /// game's. (At full size it stood up through the fin of a small triplane.) A leg that helps carry the plane keeps its size.
        /// </summary>
        public static double CopySize(double designRadius, double stockRadius, double higherM)
            => higherM < 0.1 || !(stockRadius > 0) || !(designRadius > 0) ? 1 : System.Math.Max(0.25, System.Math.Min(1, designRadius / stockRadius));

        /// <summary>
        /// The points a design with skids stands on, as wheels for the game's legs: two on the skids and one midway between them at the
        /// other end, so three legs hold it. Wheels stay as they are.
        /// </summary>
        /// <param name="pairInFront">Whether the stock helicopter has its pair of legs in front (and a tail wheel).</param>
        public static List<GearDef> Stands(IEnumerable<GearDef> gear, bool pairInFront)
        {
            var all = gear.Where(g => g != null).ToList();
            var skids = all.Where(g => g.Skid && g.Position != null && g.Position.Length == 3).ToList();
            if (skids.Count == 0) return all;
            var points = all.Where(g => !g.Skid).ToList();
            GearDef At(GearDef g, double x, double z) => new GearDef
            {
                SourcePartId = g.SourcePartId, Position = new[] { x, g.Position[1], z }, StrutLength = g.StrutLength, Travel = g.Travel,
                WheelRadius = System.Math.Max(0.05, g.WheelRadius), Brakes = true, Retractable = false,
            };
            double end = pairInFront ? 1 : -1;
            foreach (var g in skids) points.Add(At(g, g.Position[0], g.Position[2] + end * 0.4 * System.Math.Max(0.5, g.SkidLengthM)));
            var first = skids[0];
            points.Add(At(first, 0, skids.Average(g => g.Position[2] - end * 0.4 * System.Math.Max(0.5, g.SkidLengthM))));
            return points;
        }
    }
}
