using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;

namespace OpenPlane.Core.Builder
{
    /// <summary>The second pilot of a flight deck, next to the first: the glass cockpit's panel goes on across, with screens, a seat and controls of its own.</summary>
    internal static class CockpitCopilot
    {
        /// <summary>A pilot this far or further to one side has another beside them, if the cabin reaches that far.</summary>
        private const double Aside = 0.30;

        /// <param name="k">What the first panel is scaled by.</param>
        /// <param name="face">Where its face is, forward of the eye.</param>
        /// <param name="console">How far the consoles' middles are from the pilot's, and how wide they are.</param>
        /// <returns>Whether there is one.</returns>
        public static bool Glass(PlaneSpec s, CockpitFittings f, CockpitRoom room, double[] eye, string tag, double k, double face, (double x, double w) console)
        {
            double off = System.Math.Abs(eye[0]); int to = -System.Math.Sign(eye[0]);
            if (off < Aside || room.Side(-0.40, 0.30, to) < 2 * off + 0.30) return false;
            void Ins(string id, string name, string kind, string? reads, double x, double y, double z, double size, double max = 1, params string[] pages)
                => s.Instruments.Add(new InstrumentDef
                {
                    Id = tag + id, Name = name, Kind = kind, Reads = reads, Position = new[] { eye[0] + x, eye[1] + y, eye[2] + z }, Rotation = kind == "lever" ? new double[] { 0, 0, 0, 1 } : new[] { -0.7071, 0, 0, 0.7071 },
                    Size = size, Min = 0, Max = max, MinDeg = 30, MaxDeg = 330, Pages = pages.Length > 0 ? pages.ToList() : null,
                });
            f.Beside(-2 * eye[0], () =>
            {
                f.BeginPanel();
                f.Board(-0.112, -0.475, face, 0.375, CockpitFittings.Black);
                foreach (var (id, name, x, pages) in new[] { ("mfd-l2", "Copilot's left screen", -0.22, new[] { "nav", "flight" }), ("mfd-c2", "Copilot's centre screen", 0.0, new[] { "flight", "nav" }), ("mfd-r2", "Copilot's right screen", 0.22, new[] { "weapons", "fuel", "engine" }) })
                {
                    f.Bezel(x, -0.30, face, 0.18);
                    Ins(id, name, "screen", pages[0], x, -0.30, 0.61, 0.18, 1, pages);
                }
                f.DialPlate(-0.05, -0.437, face, 0.05); f.DialPlate(0.035, -0.437, face, 0.05);
                Ins("standby-att-2", "Copilot's standby horizon", "attitude", null, -0.05, -0.437, 0.606, 0.05);
                Ins("standby-asi-2", "Copilot's standby airspeed", "gauge", "airspeed", 0.035, -0.437, 0.606, 0.05, 1000);
                f.PanelSwitches(-0.24, -0.437, face, 0.15, 0.055, 7, 2, true);
                f.PanelSwitches(0.20, -0.437, face, 0.22, 0.055, 9, 2, false);
                f.EndPanel(k, -0.112, face);
                f.Console(-console.x, -0.55, console.w, 0.46, -0.28, to > 0 ? "tkgnk" : "nk-an");
                f.Console(console.x, -0.55, console.w, 0.46, -0.28, to > 0 ? "nk-an" : "tkgnk");
                f.Pedestal(-0.58, 0.60, 0.17, 0.20);
                f.Pedals(-0.80, 0.68);
                f.Seat(18, true);
                Ins("stick-2", "Copilot's side stick", "lever", "stick", console.x, -0.545, 0.10, 0.14);
            });
            // What is left between the two panels: a plain piece, with switches where there is room.
            double gap = off / k - 0.375;
            if (gap < 0.005) return true;
            f.Beside(-eye[0], () =>
            {
                f.BeginPanel();
                f.Board(-0.112, -0.475, face, gap + 0.01, CockpitFittings.Black, level: true);
                if (gap > 0.05) f.PanelSwitches(0, -0.30, face, 2 * gap - 0.02, 0.15, System.Math.Max(2, (int)(2 * gap / 0.032)), 5, true);
                f.EndPanel(k, -0.112, face);
            });
            return true;
        }
    }
}
