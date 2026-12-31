using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;

namespace OpenPlane.Core.Builder
{
    /// <summary>
    /// The cockpit kits' fittings one at a time, for a panel of the player's own: made about the point where they are set down, facing
    /// back at the pilot (-z), so that the builder can put them on any face.
    /// </summary>
    public static class CockpitPieces
    {
        /// <summary>The most characters a piece's text can have.</summary>
        public const int MaxText = 60;

        /// <summary>Every kind there is.</summary>
        public static readonly IReadOnlyList<string> All = new[] { "words", "placard", "frame", "keypad", "knobs", "buttons", "switches", "keys", "arming", "handles", "stripes" };

        /// <summary>The kinds that carry the player's own words; the rows take one name for each knob or button, apart by commas.</summary>
        public static bool TakesText(string kind) => kind == "words" || kind == "placard" || kind == "knobs" || kind == "buttons";

        /// <summary>One piece as interior shapes about the origin, with the materials they use; null for a kind there isn't, or no letters to draw.</summary>
        /// <param name="id">What its shapes' ids start with.</param>
        public static PlaneSpec? Make(string kind, string? text, string id)
        {
            if (!All.Contains(kind)) return null;
            text = (text ?? "").Trim();
            if (text.Length > MaxText) text = text.Substring(0, MaxText);
            if (TakesText(kind) && !KitMesh.CanWrite(text)) return null;
            var s = new PlaneSpec(); s.Shapes.Clear(); s.Materials.Clear(); s.Instruments.Clear();
            var f = new CockpitFittings(s, new double[] { 0, 0, 0 });
            var names = text.Split(',').Select(n => n.Trim()).Where(n => n.Length > 0).Take(8).ToArray();
            // Wide enough for the longest name under each one.
            double Row(double least) => System.Math.Max(least, names.Max(n => n.Length) * 0.0040) * names.Length + 0.012;
            switch (kind)
            {
                case "words": f.Say(text, 0, 0, 0.0016, 0.008); break;
                case "placard": f.Placard(text, 0.0065); break;
                case "frame": f.KeyedBezel(0, 0, 0, 0.15); break;
                case "keypad": f.Keypad(0, 0, 0, 0.158, 0.150); break;
                case "knobs": f.Knobs(0, 0, 0, Row(0.034), names); break;
                case "buttons": f.Buttons(0, 0, 0, Row(0.030), names); break;
                case "switches": f.PanelSwitches(0, 0, 0, 0.09, 0.055, 4, 2, true); break;
                case "keys": f.PanelSwitches(0, 0, 0, 0.13, 0.055, 6, 2, false); break;
                case "arming": f.ArmPanel(0, 0, 0); break;
                case "handles": f.HandlePanel(0, 0, 0); break;
                case "stripes": f.Hazard(0, 0, 0, 0.09, 0.03); break;
            }
            f.Finish(id + "-");
            return s;
        }
    }
}
