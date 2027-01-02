using System.Collections.Generic;
using System.Linq;

namespace OpenPlane.Core.Physics
{
    /// <summary>
    /// Which piece of a plane's own airframe hangs on which. A wing with a step in its edge has a strip a hand wide between two
    /// big pieces. Hung in a row, the whole outer wing pulls on a strip of 2 kg, and the game's joints jump: the Kite lost its
    /// wing at 2 g that way, after holding 9. So a heavy piece never hangs on a light one: it goes onto the piece behind it, and
    /// the light one rides along.
    /// </summary>
    public static class PieceLinks
    {
        /// <summary>A piece with less than this share of the area beyond it is too light to carry it.</summary>
        public const double LightShare = 0.2;

        /// <param name="parent">What each piece hangs on: its place in the list, or -1 for the body.</param>
        /// <param name="area">Each piece's own area (its weight goes with it).</param>
        /// <param name="panel">The fixed wing panels; control surfaces stay where they are.</param>
        /// <param name="hinged">Pieces on a hinge of their own (swing wings, folding wings): what hangs on them has to turn with them.</param>
        /// <returns>What each piece hangs on now.</returns>
        public static int[] Steady(IReadOnlyList<int> parent, IReadOnlyList<double> area, IReadOnlyList<bool> panel, IReadOnlyList<bool> hinged)
        {
            var on = parent.ToArray();
            int n = on.Length;
            double With(int i, int depth) => depth > n ? 0 : area[i] + Enumerable.Range(0, n).Where(c => on[c] == i).Sum(c => With(c, depth + 1));
            // Every step takes one panel off a piece that is too light and none ever comes back to it, so this ends.
            for (int round = 0; round < n * n; round++)
            {
                bool moved = false;
                for (int i = 0; i < n && !moved; i++)
                {
                    if (!panel[i] || hinged[i]) continue;
                    var heavy = Enumerable.Range(0, n).Where(c => on[c] == i && panel[c] && area[i] < LightShare * With(c, 0)).OrderByDescending(c => With(c, 0)).ToList();
                    if (heavy.Count == 0) continue;
                    if (on[i] >= 0) { foreach (int c in heavy) on[c] = on[i]; moved = true; continue; }
                    // The light piece is the innermost: the wing goes onto the body itself and takes the piece along.
                    if (hinged[heavy[0]]) continue;
                    foreach (int c in Enumerable.Range(0, n).Where(c => on[c] == i && panel[c]).ToList()) on[c] = heavy[0];
                    on[heavy[0]] = -1;
                    on[i] = heavy[0];
                    moved = true;
                }
                if (!moved) break;
            }
            return on;
        }
    }
}
