using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;

namespace OpenPlane.Core.Builder
{
    /// <summary>
    /// The body of a plane's own weapon: a turned shell with its joints, seeker window or radome, marking rings, fins with their
    /// drive housings, carriage lugs, cable duct and nozzle. The nose points along +z and the middle of its length is the origin.
    /// </summary>
    public static class MunitionMesh
    {
        /// <summary>What a triangle is made of (<see cref="MeshData.TriangleMaterials"/>).</summary>
        public const int Skin = 0, Nose = 1, WarheadRing = 2, MotorRing = 3, Dark = 4, Fins = 5;

        public static List<MaterialDef> Materials(MunitionDef m)
        {
            var c = m.Color; bool glass = m.Nose == "dome" || m.Nose == "flat";
            MaterialDef Paint(string name, double r, double g, double b, double metal, double smooth) => new MaterialDef { Name = name, Kind = MaterialDef.Paint, Color = new[] { r, g, b, 1 }, Metallic = metal, Smoothness = smooth, Skin = OpenPlane.Core.Skin.SkinTexture.Smooth };
            return new List<MaterialDef>
            {
                Paint("Weapon", c[0], c[1], c[2], 0.1, 0.45),
                glass ? Paint("Seeker", 0.05, 0.06, 0.08, 0.2, 0.95) : Paint("Radome", c[0] * 0.75 + 0.12, c[1] * 0.75 + 0.12, c[2] * 0.72 + 0.10, 0, 0.55),
                Paint("Yellow", 0.85, 0.66, 0.08, 0, 0.4), Paint("Brown", 0.36, 0.22, 0.12, 0, 0.4), Paint("Dark metal", 0.10, 0.10, 0.11, 0.7, 0.35),
                Paint("Weapon fins", c[0] * 0.86, c[1] * 0.86, c[2] * 0.86, 0.25, 0.4),
            };
        }

        /// <param name="carried">Hanging under the plane: its wings lie folded along the body.</param>
        public static MeshData Build(MunitionDef def, bool carried = false, int sides = 28)
        {
            var m = def.Clone().Tidy();
            var b = new SolidMesh(Dark);
            double R = m.DiameterM / 2, L = m.LengthM, front = L / 2, noseL = System.Math.Min(m.NoseLength * m.DiameterM, L * 0.45);
            bool bomb = m.Kind == MunitionDef.Bomb || m.Kind == MunitionDef.Glide;

            // The turned shell, from the nose back: place along z, radius, and what the wall up to the next ring is made of.
            var rings = new List<(double z, double r, int mat)>();
            void Ring(double z, double r, int mat) => rings.Add((z, r, mat));
            if (m.Nose == "dome")
            {
                double ball = System.Math.Min(0.72 * R, noseL * 0.8);
                for (int i = 1; i <= 7; i++) { double a = i / 7.0 * System.Math.PI / 2 * 0.96; Ring(front - ball * (1 - System.Math.Cos(a)), ball * System.Math.Sin(a), i < 7 ? Nose : Dark); }
                double z0 = rings[rings.Count - 1].z;
                Ring(z0 - 0.004, ball * 1.06, Skin);
                for (int i = 1; i <= 6; i++) { double t = i / 6.0; Ring(z0 - 0.004 - (noseL - ball) * t, ball * 1.06 + (R - ball * 1.06) * System.Math.Sin(t * System.Math.PI / 2), Skin); }
            }
            else if (m.Nose == "flat")
            {
                Ring(front, R * 0.62, Nose); Ring(front - 0.002, R * 0.64, Dark); Ring(front - 0.012, R * 0.70, Skin);
                for (int i = 1; i <= 6; i++) { double t = i / 6.0; Ring(front - 0.012 - noseL * t, R * (0.70 + 0.30 * System.Math.Sin(t * System.Math.PI / 2)), Skin); }
            }
            else
            {
                bool cone = m.Nose == "cone";
                for (int i = 1; i <= 12; i++)
                {
                    double t = System.Math.Pow(i / 12.0, 1.4), rho = (R * R + noseL * noseL) / (2 * R), back = noseL * (1 - t);
                    double r = cone ? R * t : System.Math.Sqrt(System.Math.Max(0, rho * rho - back * back)) + R - rho;
                    Ring(front - noseL * t, System.Math.Max(r, 0.004), i < 12 ? Nose : Skin);
                }
            }

            // Joints between its sections, as fine grooves, and the marking rings.
            double tail = -L / 2, straight = front - noseL, boat = bomb ? System.Math.Min(1.5 * m.DiameterM, L * 0.3) : 0, back0 = tail + boat;
            void Groove(double z) { double w = System.Math.Max(0.0022, R * 0.02); Ring(z + w, R, Dark); Ring(z + w * 0.6, R * 0.982, Dark); Ring(z - w * 0.6, R * 0.982, Dark); Ring(z - w, R, Skin); }
            void Band(double z, double w, int mat) { Ring(z + w / 2, R * 1.0015, mat); Ring(z - w / 2, R * 1.0015, Skin); }
            double run = straight - back0, band = System.Math.Min(0.05, run * 0.05);
            Groove(straight - 0.01 - R * 0.1);
            if (run > 0.4)
            {
                if (m.Bands) Band(straight - run * 0.14, band, WarheadRing);
                Groove(straight - run * 0.24);
                Groove(straight - run * 0.42);
                if (m.Bands && m.FuelKg > 0 && m.Kind != MunitionDef.Cruise) Band(straight - run * 0.48, band, MotorRing);
                if (!bomb) Groove(back0 + System.Math.Min(m.FinChordM * 1.25, run * 0.35) + 0.02);
            }
            if (bomb)
            {
                Ring(back0, R, Skin);
                for (int i = 1; i <= 5; i++) { double t = i / 5.0; Ring(back0 - boat * t, R * (1 - 0.52 * t * t), i < 5 ? Skin : Dark); }
                Ring(tail, R * 0.36, Dark);
            }
            else
            {
                Ring(tail + 0.012, R, Dark); Ring(tail, R * 0.93, Dark); Ring(tail, R * 0.68, Dark);
                double deep = System.Math.Min(1.6 * R, L * 0.1);
                Ring(tail + deep * 0.75, R * 0.30, Dark); Ring(tail + deep, R * 0.24, Dark);
            }
            b.Lathe(rings, sides);

            // Tail fins and the small fins ahead, in a cross that clears the rail; a housing for the drive at each root.
            double[] cross = { 45, 135, 225, 315 };
            double hull(double z) => bomb && z < back0 ? R * (1 - 0.52 * System.Math.Pow((back0 - z) / System.Math.Max(1e-6, boat), 2)) : R;
            double finHalf = m.FinSpanM / 2;
            if (finHalf > R * 1.02)
                foreach (var a in cross)
                {
                    double lead = tail + (bomb ? 0.01 : 0.03) + m.FinChordM, root = hull(lead - m.FinChordM) * 0.92;
                    b.Fin(a, lead, m.FinChordM, m.FinChordM * 0.55, m.FinSweepDeg, root, finHalf, System.Math.Max(0.006, 0.035 * m.FinChordM), Fins);
                    if (!bomb && m.CanardSpanM <= m.DiameterM) b.Housing(a, lead - m.FinChordM * 0.5, m.FinChordM * 0.8, R, R * 0.16, R * 0.34, Skin);
                }
            if (m.CanardSpanM / 2 > R * 1.02)
                foreach (var a in cross)
                {
                    double lead = straight - (m.Kind == MunitionDef.Heat ? 0.05 + R : run * 0.30);
                    b.Fin(a, lead, m.CanardChordM, m.CanardChordM * 0.45, 50, R * 0.92, m.CanardSpanM / 2, System.Math.Max(0.005, 0.045 * m.CanardChordM), Fins);
                    b.Housing(a, lead - m.CanardChordM * 0.55, m.CanardChordM * 0.8, R, R * 0.12, R * 0.3, Skin);
                }
            if (m.WingSpanM / 2 > R * 1.02 && carried)
            {
                // One above the other on the back, swung round to lie along it.
                double half = System.Math.Min(m.WingSpanM / 2, L * 0.62), thick = 0.09 * m.WingChordM, lead = System.Math.Min(front - L * 0.30, half * 0.6 + 0.05);
                double y = m.Kind == MunitionDef.Glide ? R : -R;
                foreach (var i in new[] { 0, 1 }) b.Box((i - 0.5) * 0.25 * m.WingChordM, y + System.Math.Sign(y) * thick * (0.35 + i * 1.05), lead - half / 2, m.WingChordM, thick, half, Fins);
            }
            else if (m.WingSpanM / 2 > R * 1.02)
                foreach (var a in new[] { 0.0, 180.0 })
                    b.Fin(a, front - L * 0.40, m.WingChordM, m.WingChordM * 0.8, 12, R * 0.80, m.WingSpanM / 2, 0.11 * m.WingChordM, Fins, R * (m.Kind == MunitionDef.Glide ? 0.55 : 0.2));

            // The cable duct along one side, and the lugs it hangs by.
            if (!bomb && run > 0.6) b.Box(R * 1.0, 0, straight - run * 0.45, R * 0.14 + 0.006, R * 0.36, run * 0.62, Skin);
            if (R > 0.05)
                foreach (var z in new[] { 0.178, -0.178 }) b.Box(0, R + 0.010, z, 0.022, 0.034, 0.05, Dark);
            // A jet's intake under the belly.
            if (m.Kind == MunitionDef.Cruise)
            {
                b.Box(0, -R * 1.02, tail + L * 0.30, R * 0.95, R * 0.42, L * 0.20, Skin);
                b.Box(0, -R * 1.04, tail + L * 0.40 + 0.003, R * 0.78, R * 0.28, 0.008, Dark);
            }
            return b.ToMesh("weapon");
        }
    }
}
