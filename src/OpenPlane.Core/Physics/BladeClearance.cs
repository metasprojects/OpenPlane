using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;

namespace OpenPlane.Core.Physics
{
    /// <summary>
    /// Main rotors whose discs overlap (front and back, or side by side): they turn opposite ways at the same speed, geared together, and one is set
    /// half a blade's gap further round, so a blade of one always passes between two of the other.
    /// </summary>
    public static class BladeClearance
    {
        /// <summary>The least distance between a blade of one rotor and a blade of the other over a whole turn (m); null when they can't come near each
        /// other. Blades count as stiff and straight at their resting set; rotors that don't turn in step can meet anywhere, so those are tried in every position.</summary>
        public static double? Gap(RotorDef a, RotorDef b)
        {
            var A = Vec3.FromArray(a.Position); var B = Vec3.FromArray(b.Position); double ra = a.RadiusM, rb = b.RadiusM;
            double flat = System.Math.Sqrt((A.X - B.X) * (A.X - B.X) + (A.Z - B.Z) * (A.Z - B.Z));
            if (flat > ra + rb + 1 || flat < 0.5 * System.Math.Min(ra, rb)) return null;   // (on one mast: one above the other, not beside it)
            bool step = a.Direction != b.Direction && System.Math.Abs(a.Rpm - b.Rpm) < 0.5;
            double least = double.MaxValue; int na = RotorMesh.Blades(a), nb = RotorMesh.Blades(b);
            for (int k = 0; k < 360; k += 2)
                foreach (double off in step ? new[] { 0.0 } : Enumerable.Range(0, 30).Select(i => i * 12.0))
                    for (int i = 0; i < na; i++) for (int j = 0; j < nb; j++)
                        least = System.Math.Min(least, Between(Blade(a, i, k), Blade(b, j, k + off)) - 0.5 * (a.ChordM + b.ChordM));
            return least;
        }

        /// <summary>A blade's middle line with the rotor turned by some degrees: from its root to its tip.</summary>
        private static (Vec3 from, Vec3 to) Blade(RotorDef r, int i, double turned)
        {
            var (x, y, _) = RotorMesh.Frame(r); double q = RotorMesh.Angle(r, i) + RotorMesh.Sense(r) * turned * System.Math.PI / 180;
            var out_ = x * System.Math.Cos(q) + y * System.Math.Sin(q); var hub = Vec3.FromArray(r.Position);
            return (hub + out_ * (0.1 * r.RadiusM), hub + out_ * r.RadiusM);
        }

        /// <summary>How close two straight lines come.</summary>
        private static double Between((Vec3 from, Vec3 to) p, (Vec3 from, Vec3 to) q)
        {
            Vec3 u = p.to - p.from, v = q.to - q.from, w = p.from - q.from; double a = Vec3.Dot(u, u), b = Vec3.Dot(u, v), c = Vec3.Dot(v, v), d = Vec3.Dot(u, w), e = Vec3.Dot(v, w), D = a * c - b * b;
            double Clip(double t) => System.Math.Max(0, System.Math.Min(1, t));
            double s = D < 1e-9 ? 0 : Clip((b * e - c * d) / D), t2 = Clip((b * s + e) / c); s = Clip((b * t2 - d) / a);
            return (w + u * s - v * t2).Length;
        }

        public static IEnumerable<FlightCheck> Checks(AircraftDesign d)
        {
            var mains = d.Rotors.Where(r => r != null && r.Role == RotorDef.Main && r.Position?.Length == 3).ToList();
            for (int i = 0; i < mains.Count; i++)
                for (int j = i + 1; j < mains.Count; j++)
                {
                    if (!(Gap(mains[i], mains[j]) is double gap) || gap >= 0.25) continue;
                    yield return new FlightCheck { Level = CheckLevel.Warning, Message = $"The blades of \"{mains[i].Title ?? "one rotor"}\" and \"{mains[j].Title ?? "the other"}\" would meet: their discs overlap. Give both the same speed and blade count, opposite turning, and set the \"Blades turned by\" of one {180.0 / RotorMesh.Blades(mains[j]):0}° further; or move them apart." };
                }
        }
    }
}
