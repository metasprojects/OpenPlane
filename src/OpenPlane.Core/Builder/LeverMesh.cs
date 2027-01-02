using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;

namespace OpenPlane.Core.Builder
{
    /// <summary>
    /// A cockpit lever's shape in its own frame: the stem along +z from its base, 12 o'clock (+y) forward. What it reads and how long
    /// it is say what it is: a centre stick or side stick, a throttle or a helicopter's collective, a gear handle. The builder's view
    /// draws the same (see leverParts in instruments.js).
    /// </summary>
    public static class LeverMesh
    {
        /// <summary>The pieces by finish: "dark", "metal", "light" or "red".</summary>
        public static List<(string key, MeshData mesh)> Build(string? reads, double size)
        {
            double h = System.Math.Max(0.02, size);
            var dark = new KitMesh(); var metal = new KitMesh(); var light = new KitMesh(); var red = new KitMesh();
            if (reads == "stick")
            {
                // A boot at the foot, the stem, and a grip leaning forward with its trigger, buttons and hat.
                double k = System.Math.Min(1, h / 0.14), grip = 0.105 * k, foot = h - grip;
                dark.Round(0, 0, 0.022 * k, 0.034 * k, 0.044 * k, 'z', 0.014 * k, 16);
                if (foot > 0.05) metal.Round(0, 0, foot / 2, 0.0085, foot, 'z', sides: 12);
                dark.Round(0, 0, foot + 0.006 * k, 0.021 * k, 0.012 * k, 'z', 0.019 * k, 14);
                dark.Round(0, 0.004 * k, foot + grip * 0.45, 0.0155 * k, grip * 0.85, 'z', 0.019 * k, 14, tilt: 6);
                dark.Box(0, 0.010 * k, h - 0.006 * k, 0.040 * k, 0.040 * k, 0.026 * k, 0.008 * k, 12);
                red.Box(0, 0.029 * k, h - 0.030 * k, 0.009 * k, 0.007 * k, 0.024 * k, 0.002 * k, 14);
                light.Round(0, 0.004 * k, h + 0.009 * k, 0.0055 * k, 0.008 * k, 'z', 0.0045 * k, 10);
                red.Round(-0.012 * k, -0.004 * k, h + 0.0075 * k, 0.0042 * k, 0.005 * k, 'z', sides: 10);
                light.Round(0.012 * k, -0.004 * k, h + 0.0075 * k, 0.0042 * k, 0.005 * k, 'z', sides: 10);
            }
            else if (reads == "throttle" && h >= 0.25)
            {
                // A collective: a long tube with a twist grip and a switch box at its end.
                metal.Round(0, 0, h * 0.35, 0.011, h * 0.7, 'z', sides: 12);
                dark.Round(0, 0, h * 0.80, 0.0165, h * 0.26, 'z', sides: 14);
                for (int i = 0; i < 5; i++) dark.Round(0, 0, h * (0.70 + 0.05 * i), 0.0185, 0.004, 'z', sides: 14);
                dark.Box(0, 0, h - 0.012, 0.046, 0.046, 0.034, 0.008);
                light.Round(-0.010, 0.008, h + 0.008, 0.004, 0.008, 'z', sides: 8); light.Round(0.010, 0.008, h + 0.008, 0.004, 0.008, 'z', sides: 8);
                red.Round(0, -0.010, h + 0.007, 0.005, 0.006, 'z', sides: 10);
            }
            else if (reads == "throttle")
            {
                // The arm in its slot and a grip across it, with its switches facing the pilot.
                metal.Box(0, 0, h * 0.42, 0.007, 0.024, h * 0.84, 0.002);
                dark.Box(0, 0.002, h - 0.018, 0.072, 0.040, 0.040, 0.012, 10);
                dark.Box(0, 0.020, h - 0.028, 0.066, 0.018, 0.028, 0.006, 18);
                light.Box(-0.018, -0.0195, h - 0.012, 0.010, 0.005, 0.010, 0.0015); light.Box(0, -0.0195, h - 0.012, 0.010, 0.005, 0.010, 0.0015);
                red.Round(0.020, -0.020, h - 0.012, 0.0045, 0.006, 'y', sides: 10);
                light.Round(0.0385, 0, h - 0.016, 0.005, 0.007, 'x', sides: 10);
            }
            else if (System.Array.IndexOf(Design.InstrumentDef.Switches, reads) >= 0)
            {
                // A toggle: a round nut with a short bat, its tip red on the engine's and white on the others.
                double k = System.Math.Min(1.6, h / 0.03);
                dark.Round(0, 0, 0.0015 * k, 0.0085 * k, 0.003 * k, 'z', sides: 16); metal.Round(0, 0, 0.0045 * k, 0.0055 * k, 0.004 * k, 'z', 0.0045 * k, 6);
                metal.Round(0, 0, h * 0.5, 0.0018 * k, h * 0.7, 'z', 0.0028 * k, 10); (reads == "engine" ? red : light).Round(0, 0, h * 0.9, 0.0030 * k, h * 0.2, 'z', 0.0034 * k, 12);
            }
            else if (reads == "gear")
            {
                // A flat arm with a wheel-shaped handle.
                metal.Box(0, 0, h * 0.42, 0.005, 0.009, h * 0.84, 0.001);
                light.Round(0, 0, h - 0.010, 0.0115, 0.010, 'x', sides: 18);
                red.Round(0, 0, h - 0.010, 0.0055, 0.0115, 'x', sides: 12);
            }
            else
            {
                double k = System.Math.Min(1, h / 0.08);
                metal.Round(0, 0, h * 0.45, 0.004 * k, h * 0.9, 'z', sides: 10);
                dark.Round(0, 0, h * 0.94, 0.010 * k, 0.018 * k, 'z', 0.012 * k, 14);
            }
            return new[] { ("dark", dark), ("metal", metal), ("light", light), ("red", red) }.Where(p => !p.Item2.IsEmpty).Select(p => (p.Item1, p.Item2.ToMesh())).ToList();
        }
    }
}
