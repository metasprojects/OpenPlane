using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace OpenPlane.Core.Design
{
    /// <summary>
    /// One thing on a screen page or head-up display the player lays out: a number, a word, a bar or (head-up display only) a symbol that
    /// lies over the world outside.
    /// </summary>
    public sealed class ReadoutDef
    {
        /// <summary>What it shows (<see cref="Readouts.All"/>).</summary>
        public string Reads { get; set; } = "airspeed";
        /// <summary>Its middle, across: -1 at the left edge as the pilot sees it, 1 at the right.</summary>
        public double X { get; set; }
        /// <summary>Its middle, up: -1 at the bottom edge, 1 at the top.</summary>
        public double Y { get; set; }
        /// <summary>How high its letters are, as a share of the screen's height.</summary>
        public double Size { get; set; } = Readouts.UsualSize;
        /// <summary>A bar that fills up beside its name, for shares (throttle, fuel, engine speed).</summary>
        public bool Bar { get; set; }
        /// <summary>Only the number, without its name.</summary>
        public bool Bare { get; set; }

        public ReadoutDef Clone() => new ReadoutDef { Reads = Reads, X = X, Y = Y, Size = Size, Bar = Bar, Bare = Bare };
    }

    /// <summary>What a page of the player's own can show, and how each value is written. The builder writes them the same (readouts.js).</summary>
    public static class Readouts
    {
        public const int Max = 24;
        public const double UsualSize = 0.11, Smallest = 0.04, Biggest = 0.5;

        /// <summary>Numbers: the name in front, the digits, what the plane's own unit is multiplied by, and what stands behind.</summary>
        private static readonly Dictionary<string, (string Name, string Digits, double Times, string After)> Numbers = new Dictionary<string, (string, string, double, string)>
        {
            ["airspeed"] = ("SPD", "0", 1, " KM/H"),
            ["airspeed-kt"] = ("SPD", "0", 0.539957, " KT"),
            ["mach"] = ("MACH", "0.00", 1, ""),
            ["altitude"] = ("ALT", "0", 1, " M"),
            ["altitude-ft"] = ("ALT", "0", 3.28084, " FT"),
            ["radar-altitude"] = ("RALT", "0", 1, " M"),
            ["radar-altitude-ft"] = ("RALT", "0", 3.28084, " FT"),
            ["vertical-speed"] = ("CLIMB", "+0;-0;0", 1, " M/S"),
            ["heading"] = ("HDG", "000", 1, ""),
            ["g"] = ("G", "0.0", 1, ""),
            ["aoa"] = ("AOA", "0", 1, ""),
            ["throttle"] = ("THR", "0", 100, "%"),
            ["rpm"] = ("RPM", "0", 1, "%"),
            ["fuel"] = ("FUEL", "0", 100, "%"),
            ["missiles"] = ("MSL", "0", 1, ""),
        };
        /// <summary>Words the plane says itself.</summary>
        public static readonly string[] Words = { "weapon", "ammo", "gear", "warning", "clock" };
        /// <summary>Head-up display only: where the nose points, where the plane goes, and the horizon. Their place comes from the world outside.</summary>
        public static readonly string[] Symbols = { "sight", "path", "horizon" };
        /// <summary>Shares, which can also be a bar: the value that fills it.</summary>
        public static readonly Dictionary<string, double> Full = new Dictionary<string, double> { ["throttle"] = 1, ["fuel"] = 1, ["rpm"] = 100 };

        public static readonly string[] All = Numbers.Keys.Concat(Words).Concat(Symbols).ToArray();

        public static bool IsNumber(string? reads) => reads != null && Numbers.ContainsKey(reads);
        public static bool IsSymbol(string? reads) => System.Array.IndexOf(Symbols, reads) >= 0;
        public static string NameOf(string reads) => Numbers.TryGetValue(reads, out var n) ? n.Name : "";

        /// <summary>A number as it is written, for example "SPD 742 KM/H" ("742" when it is bare).</summary>
        public static string Text(string reads, double value, bool bare)
        {
            if (!Numbers.TryGetValue(reads, out var n) || double.IsNaN(value) || double.IsInfinity(value)) return "";
            double v = value * n.Times;
            if (reads == "heading") v = (System.Math.Round(v, System.MidpointRounding.AwayFromZero) % 360 + 360) % 360;
            else if (reads == "aoa" || reads == "vertical-speed" || reads == "g" || n.Digits == "0")
                v = System.Math.Round(v, n.Digits == "0.0" ? 1 : 0, System.MidpointRounding.AwayFromZero) + 0.0;   // no "-0"
            var digits = v.ToString(n.Digits, CultureInfo.InvariantCulture);
            if (digits.StartsWith("-") && digits.Trim('-', '0', '.').Length == 0) digits = digits.Substring(1);
            return bare ? digits : $"{n.Name} {digits}{n.After}";
        }

        /// <summary>The readouts of an instrument that make sense there, in order; empty when it has none.</summary>
        public static List<ReadoutDef> For(InstrumentDef n)
        {
            var list = new List<ReadoutDef>();
            if (n.Readouts == null || (n.Kind != "screen" && n.Kind != "hud")) return list;
            foreach (var r in n.Readouts)
            {
                if (r == null || list.Count >= Max || System.Array.IndexOf(All, r.Reads) < 0 || (IsSymbol(r.Reads) && n.Kind != "hud")) continue;
                var c = r.Clone();
                c.X = Within(c.X, -1, 1, 0); c.Y = Within(c.Y, -1, 1, 0); c.Size = Within(c.Size, Smallest, Biggest, UsualSize);
                if (!Full.ContainsKey(c.Reads)) c.Bar = false;
                list.Add(c);
            }
            return list;
        }

        private static double Within(double v, double lo, double hi, double otherwise)
            => double.IsNaN(v) || double.IsInfinity(v) ? otherwise : System.Math.Min(hi, System.Math.Max(lo, v));
    }
}
