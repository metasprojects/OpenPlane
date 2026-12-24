using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;
using OpenPlane.Core.Physics;

namespace OpenPlane.Core.Skin
{
    /// <summary>
    /// Where a stock plane's cockpit comes to be in this plane: the line along its sills and the top of its panel, its screens and
    /// its sticks, for the builder's outline and to say when it doesn't fit the body. These are a few measurements from that
    /// plane's pilot's eye; the cockpit itself is only ever taken from the player's own game, by the mod.
    /// </summary>
    public sealed class StockCockpitShape
    {
        /// <summary>From behind the pilot's left, ahead over the panel and back on the right (design space, metres).</summary>
        public List<double[]> Rim { get; } = new List<double[]>();
        /// <summary>Each screen's corners: bottom left, bottom right, top right, top left as the pilot sees them.</summary>
        public List<double[][]> Screens { get; } = new List<double[][]>();
        /// <summary>The top of each stick.</summary>
        public List<double[]> Sticks { get; } = new List<double[]>();
        /// <summary>How far the sills come out through the body's sides (m); 0 when they fit.</summary>
        public double OutM { get; private set; }
        /// <summary>The size (<see cref="StockCockpitDef.Scale"/>) at which it would fit; null when it does, or no size allowed would.</summary>
        public double? FitScale { get; private set; }
        /// <summary>The top of its panel stands above the body with no glass over it.</summary>
        public bool PanelInTheOpen { get; private set; }

        private sealed class Of
        {
            /// <summary>From the pilot to the middle of the cabin (m).</summary>
            public readonly double Mid;
            public readonly double[] Rim, Screens, Sticks;
            public Of(double mid, double[] rim, double[] screens, double[] sticks) { Mid = mid; Rim = rim; Screens = screens; Sticks = sticks; }
        }

        // From the pilot's eye (right, up, ahead). Rim: its left half as x, y, z. Screens: x, y, z of the middle, width, height, tilt back
        // in degrees. Sticks: x, y, z of the top.
        private static readonly Dictionary<string, Of> Known = new Dictionary<string, Of>(StringComparer.OrdinalIgnoreCase)
        {
            ["UtilityHelo1"] = new Of(0.49,
                new[] { -0.66, -0.64, -0.25, -0.66, -0.64, 0, -0.6, -0.65, 0.35, -0.4, -0.51, 0.51, -0.24, -0.42, 0.86, -0.13, -0.2, 0.87, 0.1, -0.19, 0.9, 0.49, -0.18, 0.92 },
                new[] { 0.17, -0.3, 0.91, 0.28, 0.2, 6,  0.81, -0.3, 0.91, 0.28, 0.2, 6,  -0.05, -0.37, 0.91, 0.13, 0.28, 6,  1.03, -0.37, 0.91, 0.13, 0.28, 6,  0.41, -0.35, 0.91, 0.15, 0.2, 6,  0.57, -0.35, 0.91, 0.15, 0.2, 6,  0.25, -0.46, 0.9, 0.13, 0.09, 6,  0.73, -0.46, 0.9, 0.13, 0.09, 6 },
                new[] { 0.04, -0.4, 0.61, 0.94, -0.4, 0.61 }),
            ["Fighter1"] = new Of(0,
                new[] { -0.58, -0.31, -0.33, -0.58, -0.34, -0.06, -0.57, -0.36, 0.18, -0.57, -0.38, 0.39, -0.53, -0.4, 0.63, -0.48, -0.4, 0.77, -0.4, -0.28, 0.91, -0.27, -0.19, 0.94, 0, -0.2, 0.94 },
                new[] { 0, -0.31, 0.93, 0.52, 0.19, 21,  0, -0.47, 0.88, 0.16, 0.11, 20,  0, -0.58, 0.78, 0.14, 0.12, 61 },
                new[] { 0.36, -0.34, 0.45 }),
            ["EW1"] = new Of(0.37,
                new[] { -0.64, -0.24, -0.37, -0.62, -0.28, -0.07, -0.61, -0.31, 0.2, -0.58, -0.34, 0.39, -0.42, -0.24, 0.5, -0.32, -0.15, 0.71, 0, -0.13, 0.76, 0.37, -0.12, 0.78 },
                new[] { -0.13, -0.26, 0.74, 0.31, 0.21, 27,  0.86, -0.26, 0.74, 0.31, 0.21, 27,  0.55, -0.25, 0.79, 0.24, 0.2, 27,  0.19, -0.25, 0.79, 0.24, 0.2, 27,  0.5, -0.39, 0.72, 0.15, 0.11, 26,  -0.2, -0.4, 0.67, 0.15, 0.11, 27,  0.94, -0.4, 0.67, 0.15, 0.11, 27,  0.23, -0.39, 0.72, 0.15, 0.11, 26,  1.07, -0.39, 0.68, 0.09, 0.14, 27 },
                new[] { -0.07, -0.37, 0.56, 0.8, -0.37, 0.56 }),
            ["AttackHelo1"] = new Of(0,
                new[] { -0.56, -0.02, -0.32, -0.64, -0.2, -0.07, -0.66, -0.38, 0.21, -0.6, -0.37, 0.36, -0.47, -0.34, 0.56, -0.36, -0.29, 0.58, -0.26, -0.11, 0.59, -0.17, -0.1, 0.58, 0, -0.09, 0.58 },
                new[] { 0, -0.22, 0.65, 0.33, 0.16, 15,  -0.24, -0.36, 0.61, 0.11, 0.18, 15,  0.24, -0.36, 0.61, 0.11, 0.18, 15,  0.4, -0.53, 0.52, 0.1, 0.13, 39 },
                new[] { 0.38, -0.36, 0.28 }),
            ["Darkreach"] = new Of(0.49,
                new[] { -0.59, 0.05, -0.3, -0.59, 0.02, 0.02, -0.57, -0.05, 0.33, -0.53, -0.15, 0.63, -0.5, -0.22, 0.86, -0.31, -0.18, 0.86, 0, -0.12, 0.87, 0.49, -0.12, 0.88 },
                new[] { 0.9, -0.29, 0.88, 0.34, 0.21, 18,  0.08, -0.29, 0.88, 0.34, 0.21, 18,  -0.47, -0.48, 0.81, 0.13, 0.23, 18,  1.46, -0.48, 0.81, 0.13, 0.23, 18,  0.38, -0.29, 0.88, 0.13, 0.22, 18,  0.61, -0.29, 0.88, 0.13, 0.22, 18,  -0.24, -0.34, 0.86, 0.19, 0.12, 18,  1.22, -0.34, 0.86, 0.19, 0.12, 18 },
                new[] { -0.04, -0.32, 0.55, 1.03, -0.32, 0.55 }),
            ["QuadVTOL1"] = new Of(0.67,
                new[] { -0.74, -0.65, -0.29, -0.71, -0.68, 0, -0.65, -0.65, 0.24, -0.52, -0.44, 0.62, -0.2, -0.4, 0.88, 0.08, -0.24, 0.88, 0.16, -0.17, 0.86, 0.67, -0.16, 0.85 },
                new[] { 0.3, -0.31, 0.92, 0.3, 0.2, 11,  0.67, -0.31, 0.92, 0.3, 0.2, 11,  1.04, -0.31, 0.92, 0.3, 0.2, 11,  0.39, -0.49, 0.89, 0.16, 0.08, 11,  0.56, -0.49, 0.89, 0.16, 0.08, 11,  0.74, -0.49, 0.89, 0.16, 0.08, 11,  0.91, -0.49, 0.89, 0.16, 0.08, 11,  0.67, -0.65, 0.71, 0.09, 0.12, 68 },
                new double[0]),
            ["FastBomber1"] = new Of(0.42,
                new[] { -0.66, -0.45, -0.38, -0.62, -0.45, 0, -0.6, -0.42, 0.35, -0.56, -0.35, 0.67, -0.5, -0.36, 0.86, -0.38, -0.23, 0.85, -0.25, -0.14, 0.87, 0, -0.15, 0.94, 0.42, -0.1, 0.93 },
                new[] { 0.02, -0.31, 0.92, 0.54, 0.23, 7,  0.89, -0.31, 0.92, 0.39, 0.23, 7,  0.49, -0.28, 0.93, 0.31, 0.18, 7,  0.42, -0.6, 0.77, 0.14, 0.18, 79,  0.42, -0.15, 0.94, 0.5, 0.04, 7,  0.38, -0.48, 0.9, 0.1, 0.18, 7,  -0.3, -0.37, 0.92, 0.07, 0.11, 7,  1.14, -0.37, 0.92, 0.07, 0.11, 7 },
                new[] { 0.02, -0.34, 0.69, 0.83, -0.34, 0.69 }),
            ["VTOLTrainer1"] = new Of(0,
                new[] { -0.43, -0.11, -0.25, -0.42, -0.15, -0.04, -0.4, -0.19, 0.13, -0.39, -0.22, 0.26, -0.36, -0.26, 0.43, -0.35, -0.29, 0.55, -0.29, -0.21, 0.66, -0.19, -0.1, 0.67, 0, -0.09, 0.66 },
                new[] { 0, -0.19, 0.69, 0.41, 0.14, 3,  0.16, -0.34, 0.68, 0.07, 0.08, 3,  -0.16, -0.34, 0.68, 0.07, 0.08, 3 },
                new[] { 0, -0.32, 0.54 }),
            ["COIN"] = new Of(0,
                new[] { -0.33, -0.43, -0.19, -0.38, -0.43, -0.04, -0.38, -0.46, 0.12, -0.37, -0.47, 0.25, -0.37, -0.5, 0.44, -0.36, -0.51, 0.57, -0.31, -0.32, 0.69, -0.2, -0.2, 0.68, 0, -0.15, 0.67 },
                new[] { 0, -0.26, 0.69, 0.23, 0.14, 7,  -0.23, -0.43, 0.66, 0.08, 0.11, 28,  0.05, -0.43, 0.67, 0.06, 0.08, 28,  -0.06, -0.43, 0.67, 0.06, 0.08, 28 },
                new[] { 0, -0.41, 0.46 }),
            ["SmallFighter1"] = new Of(0,
                new[] { -0.71, -0.42, -0.41, -0.72, -0.59, -0.08, -0.64, -0.65, 0.21, -0.57, -0.64, 0.39, -0.6, -0.63, 0.72, -0.56, -0.63, 0.89, -0.3, -0.16, 0.67, -0.19, -0.11, 0.68, 0, -0.12, 0.67 },
                new[] { 0, -0.26, 0.8, 0.47, 0.17, 12,  0.11, -0.46, 0.75, 0.13, 0.1, 12,  -0.11, -0.46, 0.75, 0.13, 0.1, 12 },
                new[] { 0.41, -0.45, 0.41 }),
            ["trainer"] = new Of(0,
                new[] { -0.49, -0.2, -0.28, -0.48, -0.25, -0.05, -0.48, -0.28, 0.15, -0.46, -0.31, 0.31, -0.44, -0.33, 0.52, -0.41, -0.36, 0.66, -0.32, -0.32, 0.72, -0.22, -0.17, 0.76, 0, -0.15, 0.77 },
                new[] { 0, -0.23, 0.75, 0.4, 0.14, 20,  0.32, -0.42, 0.68, 0.08, 0.1, 21,  0.02, -0.42, 0.68, 0.06, 0.06, 20 },
                new[] { 0.36, -0.34, 0.36 }),
            ["Multirole1"] = new Of(0,
                new[] { -0.38, -0.23, -0.22, -0.4, -0.29, -0.04, -0.4, -0.34, 0.13, -0.41, -0.39, 0.28, -0.39, -0.38, 0.47, -0.37, -0.34, 0.59, -0.3, -0.21, 0.67, -0.2, -0.14, 0.69, 0, -0.15, 0.69 },
                new[] { 0, -0.25, 0.69, 0.37, 0.18, 18,  0, -0.41, 0.63, 0.14, 0.12, 18,  0.18, -0.4, 0.64, 0.15, 0.07, 18,  0.24, -0.27, 0.68, 0.08, 0.05, 18 },
                new[] { 0.29, -0.28, 0.33 }),
            ["CAS1"] = new Of(0,
                new[] { -0.5, -0.15, -0.29, -0.52, -0.2, -0.06, -0.5, -0.25, 0.16, -0.5, -0.28, 0.34, -0.51, -0.26, 0.61, -0.4, -0.21, 0.63, -0.29, -0.16, 0.65, -0.19, -0.15, 0.65, 0, -0.13, 0.66 },
                new[] { 0, -0.24, 0.69, 0.49, 0.17, 15,  -0.23, -0.44, 0.64, 0.14, 0.14, 15,  0.23, -0.44, 0.64, 0.14, 0.14, 15 },
                new[] { 0, -0.36, 0.47 }),
        };

        public static bool Knows(string? plane) => plane != null && Known.ContainsKey(plane.Trim());

        /// <summary>The outline of the stock cockpit this plane brings over; null when it brings none, or one that hasn't been measured.</summary>
        public static StockCockpitShape? Plan(AircraftDesign d, IList<MeshData>? meshes)
        {
            var want = d.Cockpit?.Stock;
            if (want == null || !want.Any() || want.Interior == false || d.Cockpit!.OwnView == false || !Known.TryGetValue(want.Plane.Trim(), out var of)) return null;
            var eye = Vec3.FromArray(d.Cockpit.EyeOrDefault()) + Vec3.FromArray(want.ShiftOrDefault());
            var s = Place(of, eye, want.ScaleOrDefault());
            if (meshes == null || meshes.Count == 0) return s;
            var body = Near(meshes, eye);
            (s.OutM, s.PanelInTheOpen) = Fits(s.Rim, body, eye, of.Mid, want.ScaleOrDefault());
            if (s.OutM <= Slack && !s.PanelInTheOpen) return s;
            // The largest size at which both are right, or else the largest whose sides are inside.
            for (double k = System.Math.Floor(want.ScaleOrDefault() * 20 - 0.01) / 20; k > StockCockpitDef.MinScale - 0.01; k -= 0.05)
            {
                var (over, open) = Fits(Place(of, eye, k).Rim, body, eye, of.Mid, k);
                if (over > Slack) continue;
                if (s.FitScale == null && s.OutM > Slack) s.FitScale = System.Math.Round(k, 2);
                if (open) continue;
                s.FitScale = System.Math.Round(k, 2);
                break;
            }
            return s;
        }

        private const double Slack = 0.03;

        private static StockCockpitShape Place(Of of, Vec3 eye, double scale)
        {
            double[] At(double x, double y, double z) => (eye + new Vec3(x, y, z) * scale).ToArray();
            var s = new StockCockpitShape();
            int n = of.Rim.Length / 3;
            for (int i = 0; i < n; i++) s.Rim.Add(At(of.Rim[i * 3], of.Rim[i * 3 + 1], of.Rim[i * 3 + 2]));
            for (int i = n - 1; i >= 0; i--)
                if (System.Math.Abs(of.Rim[i * 3] - of.Mid) > 0.01) s.Rim.Add(At(2 * of.Mid - of.Rim[i * 3], of.Rim[i * 3 + 1], of.Rim[i * 3 + 2]));
            for (int i = 0; i + 5 < of.Screens.Length; i += 6)
            {
                double x = of.Screens[i], y = of.Screens[i + 1], z = of.Screens[i + 2], w = of.Screens[i + 3] / 2, h = of.Screens[i + 4] / 2, tilt = of.Screens[i + 5] * System.Math.PI / 180;
                double up = h * System.Math.Cos(tilt), on = h * System.Math.Sin(tilt);
                s.Screens.Add(new[] { At(x - w, y - up, z - on), At(x + w, y - up, z - on), At(x + w, y + up, z + on), At(x - w, y + up, z + on) });
            }
            for (int i = 0; i + 2 < of.Sticks.Length; i += 3) s.Sticks.Add(At(of.Sticks[i], of.Sticks[i + 1], of.Sticks[i + 2]));
            return s;
        }

        /// <summary>The body's triangles round the cockpit, its glass included.</summary>
        private static List<Vec3[]> Near(IList<MeshData> meshes, Vec3 eye)
        {
            var near = new List<Vec3[]>();
            foreach (var m in meshes)
            {
                if (m.Role != null || m.Vertices == null || m.Triangles == null) continue;
                var v = m.Vertices; var t = m.Triangles;
                for (int i = 0; i + 2 < t.Length; i += 3)
                {
                    Vec3 P(int c) => new Vec3(v[c * 3], v[c * 3 + 1], v[c * 3 + 2]);
                    Vec3 a = P(t[i]), b = P(t[i + 1]), c1 = P(t[i + 2]);
                    if (System.Math.Min(a.Z, System.Math.Min(b.Z, c1.Z)) > eye.Z + 1.8 || System.Math.Max(a.Z, System.Math.Max(b.Z, c1.Z)) < eye.Z - 1) continue;
                    near.Add(new[] { a, b, c1 });
                }
            }
            return near;
        }

        /// <summary>How far its sides are outside the body (m), and whether the top of its panel is in the open.</summary>
        private static (double Out, bool Open) Fits(List<double[]> rim, List<Vec3[]> body, Vec3 eye, double mid, double scale)
        {
            // (A wing or a nacelle beside the cockpit is no body: only what is close counts.)
            double Far(Vec3 from, Vec3 dir)
            {
                double far = 0;
                foreach (var t in body)
                {
                    double hit = CockpitView.Hit(from, dir, t[0], t[1], t[2]);
                    if (hit > far && hit < 1.6 * scale) far = hit;
                }
                return far;
            }
            double middle = eye.X + mid * scale, most = 0;
            foreach (var p in rim)
            {
                double side = p[0] - middle;
                // The sides only: ahead, the panel is under the nose or the windscreen.
                if (System.Math.Abs(side) < 0.3 * scale || p[2] - eye.Z > 0.62 * scale) continue;
                most = System.Math.Max(most, System.Math.Abs(side) - Far(new Vec3(middle, p[1], p[2]), new Vec3(side > 0 ? 1 : -1, 0, 0)));
            }
            var top = rim.Where(p => p[2] > eye.Z + 0.3 * scale).OrderBy(p => System.Math.Abs(p[0] - eye.X)).First();
            return (most, Far(new Vec3(eye.X, top[1] + 0.01, top[2] - 0.05 * scale), Vec3.Up) <= 0);
        }

        /// <summary>What to tell the builder about it.</summary>
        public IEnumerable<FlightCheck> Checks()
        {
            if (OutM > Slack)
                yield return new FlightCheck { Level = CheckLevel.Warning, Message = $"The stock cockpit is wider than the body: its sides come out by {OutM * 100:0} cm. "
                    + (FitScale is double f ? $"Set its Size to {f:0.00} (Cockpit, A stock plane's cockpit): from the seat it looks the same. Or make the body wider there." : "Make the body wider there, or bring over a smaller plane's cockpit.") };
            if (PanelInTheOpen)
                yield return new FlightCheck { Level = CheckLevel.Warning, Message = "The stock cockpit's panel stands above the body with no glass over it. Move the pilot back or down, or fit a canopy (Cockpit, Fit a canopy)." };
        }
    }
}
