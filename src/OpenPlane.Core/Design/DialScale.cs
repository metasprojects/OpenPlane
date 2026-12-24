using System.Collections.Generic;
using System.Globalization;

namespace OpenPlane.Core.Design
{
    /// <summary>
    /// The scale on a dial's face: its marks, the numbers at the long ones, the title and the coloured bands. The game draws it and
    /// the builder's view draws the same (see dialScale in instruments.js).
    /// </summary>
    public sealed class DialScale
    {
        public sealed class Mark
        {
            /// <summary>Where on the scale, 0 at its start and 1 at its end.</summary>
            public double At;
            /// <summary>The number beside it; null for a short mark.</summary>
            public string? Label;
        }

        public sealed class Band { public double From, To; public string Colour = "red"; }

        public double Lo, Hi = 1;
        public readonly List<Mark> Marks = new List<Mark>();
        public readonly List<Band> Bands = new List<Band>();
        /// <summary>What it shows and in what ("ALT M"), and what to multiply the numbers by ("x1000"), or "".</summary>
        public string Title = "", Times = "";

        /// <summary>What a reading goes from and to when the dial's maker left it at 0 to 1.</summary>
        public static (double lo, double hi) Natural(string? reads) => reads switch
        {
            "airspeed" => (0, 1000), "altitude" => (0, 10000), "radar-altitude" => (0, 1000), "vertical-speed" => (-50, 50),
            "rpm" => (0, 110), "g" => (-3, 9), "aoa" => (-10, 30), "heading" => (0, 360), "clock" => (0, 12), _ => (0, 1),
        };

        public static DialScale Of(InstrumentDef ins)
        {
            string reads = ins.Reads ?? "airspeed";
            var s = new DialScale { Lo = ins.Min, Hi = ins.Max };
            if (System.Math.Abs(s.Hi - s.Lo) <= 1.0001 && reads != "throttle" && reads != "fuel") (s.Lo, s.Hi) = Natural(reads);
            s.Title = reads switch
            {
                "airspeed" => "KM/H", "altitude" => "ALT M", "radar-altitude" => "RADAR M", "vertical-speed" => "CLIMB M/S", "rpm" => "RPM %",
                "fuel" => "FUEL", "throttle" => "THROTTLE", "g" => "G", "aoa" => "AOA", "heading" => "HDG", _ => "",
            };
            double range = s.Hi - s.Lo;
            if (!(range > 1e-9) || double.IsInfinity(range)) return s;
            if (reads == "fuel" && s.Lo == 0 && System.Math.Abs(s.Hi - 1) < 1e-9)
            {
                var words = new[] { "E", "1/4", "1/2", "3/4", "F" };
                for (int i = 0; i <= 16; i++) s.Marks.Add(new Mark { At = i / 16.0, Label = i % 4 == 0 ? words[i / 4] : null });
            }
            else
            {
                double step = 1;
                for (int e = -3; e <= 7; e++)
                {
                    bool found = false;
                    foreach (int lead in new[] { 1, 2, 5 })
                    {
                        step = lead * System.Math.Pow(10, e);
                        if (range / step <= 7.001) { found = true; break; }
                    }
                    if (found) break;
                }
                double top = System.Math.Max(System.Math.Abs(s.Lo), System.Math.Abs(s.Hi)), by = top >= 5000 ? 1000 : top >= 1000 ? 100 : 1;
                if (reads == "throttle" && top <= 1.0001) by = 0.01;
                if (by > 1) s.Times = "x" + by.ToString("0", CultureInfo.InvariantCulture);
                double lead1 = step / System.Math.Pow(10, System.Math.Floor(System.Math.Log10(step) + 1e-9));
                int parts = System.Math.Abs(lead1 - 2) < 0.01 ? 4 : 5;
                double fine = step / parts;
                bool round = System.Math.Abs(System.Math.Abs(ins.MaxDeg - ins.MinDeg) - 360) < 0.5;
                for (long k = (long)System.Math.Ceiling(s.Lo / fine - 1e-6); k * fine <= s.Hi + fine * 1e-6; k++)
                {
                    double v = k * fine;
                    // Round a full circle the start and the end are one mark: the end's number stands there.
                    bool major = k % parts == 0 && !(round && System.Math.Abs(v - s.Lo) < fine * 1e-3);
                    s.Marks.Add(new Mark { At = (v - s.Lo) / range, Label = major ? (v / by).ToString("0.##", CultureInfo.InvariantCulture) : null });
                }
            }
            void B(double from, double to, string colour)
            {
                double a = System.Math.Max(0, (from - s.Lo) / range), b = System.Math.Min(1, (to - s.Lo) / range);
                if (b - a > 0.004) s.Bands.Add(new Band { From = a, To = b, Colour = colour });
            }
            switch (reads)
            {
                case "rpm": B(60, 95, "green"); B(95, 100, "amber"); B(100, s.Hi, "red"); break;
                case "fuel": B(s.Lo, 0.15, "red"); B(0.15, 0.3, "amber"); break;
                case "aoa": B(14, 18, "amber"); B(18, s.Hi, "red"); break;
                case "g": B(s.Lo, -2, "red"); B(8, s.Hi, "red"); break;
                case "radar-altitude": B(s.Lo, s.Hi * 0.06, "amber"); break;
            }
            return s;
        }
    }
}
