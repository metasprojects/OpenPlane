using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;

namespace OpenPlane.Core.Skin
{
    /// <summary>Where a helicopter's skids are held: each stands on two legs that lean in to the belly above it, however far that is.</summary>
    public static class Skids
    {
        /// <summary>The legs stand this far in front of and behind a skid's middle, as a share of its length.</summary>
        public const double LegAt = 0.3;
        private const double MostM = 1.6, StepM = 0.04, SinkM = 0.04;

        /// <summary>For each of the design's gear legs: null, or for a skid the tops of its front and rear legs, in design space.</summary>
        public static List<double[][]?> Tops(AircraftDesign d, IList<MeshData> meshes)
        {
            var body = meshes.Where(m => m.Role == null && m.Motion == null).ToList();
            return d.Gear.Select(g =>
            {
                if (g == null || !g.Skid || g.Position == null || g.Position.Length != 3) return null;
                double reach = LegAt * System.Math.Max(0.5, g.SkidLengthM);
                return new[] { Top(body, g, g.Position[2] + reach), Top(body, g, g.Position[2] - reach) };
            }).ToList();
        }

        private static double[] Top(List<MeshData> body, GearDef g, double z)
        {
            double x = g.Position[0], foot = g.Position[1] - g.StrutLength, out_ = System.Math.Abs(x);
            // How wide the body is over the leg; the leg meets it at a little over half of that, where its belly is still low.
            for (double w = out_; w > 0.02; w -= StepM)
                if (Belly(body, System.Math.Sign(x) * w, foot, z) != null)
                {
                    double at = System.Math.Sign(x) * System.Math.Min(w, System.Math.Max(0.6 * w, w - 0.5));
                    if (Belly(body, at, foot, z) is double h) return new[] { at, h + SinkM, z };
                    break;
                }
            // No body over it: a short leg leaning in.
            return new[] { x - System.Math.Sign(x) * System.Math.Min(0.35, out_ * 0.4), g.Position[1] + 0.05, z };
        }

        /// <summary>The lowest skin over a place, no higher than <see cref="MostM"/> above it.</summary>
        private static double? Belly(List<MeshData> body, double x, double y, double z)
        {
            var over = Seats.Heights(body, x, z).Where(h => h > y && h < y + MostM).ToList();
            return over.Count > 0 ? over.Min() : (double?)null;
        }
    }
}
