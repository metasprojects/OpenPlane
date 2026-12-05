using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;

namespace OpenPlane.Core.Builder
{
    /// <summary>
    /// Ready-made cockpit interiors placed around the pilot's eye: an analog jet (round dials, a small radar screen, a centre
    /// stick), a glass cockpit (three big screens with pages, a side stick) and a helicopter cockpit (a wide low panel,
    /// cyclic and collective). Each replaces the kit put in before (its parts have ids starting "ck-"); the pilot's seat,
    /// canopy and anything else stay.
    /// </summary>
    public static class CockpitKits
    {
        public const string AnalogJet = "analog-jet";
        public const string Glass = "glass";
        public const string Helicopter = "helicopter";
        public static readonly string[] All = { AnalogJet, Glass, Helicopter };
        public const string IdPrefix = "ck-";
        /// <summary>The templates' starter dials (Templates.AddCockpitKit), replaced by any kit.</summary>
        private static readonly string[] StarterDials = { "airspeed", "horizon", "altimeter", "compass" };

        /// <summary>Faces the pilot (the dial's face turned up from the floor to look back at the eye).</summary>
        private static readonly double[] Facing = { -0.7071, 0, 0, 0.7071 };

        public static string Label(string kind) => kind switch
        {
            AnalogJet => "Analog jet", Glass => "Glass cockpit", Helicopter => "Helicopter", _ => kind,
        };

        /// <summary>Puts a kit in the plane's cockpit. Returns false when the plane has no cockpit or the kit is unknown.</summary>
        public static bool Apply(PlaneSpec s, string kind)
        {
            if (s.Cockpit == null || !All.Contains(kind)) return false;
            // The kit put in before goes, and so does the templates' starter panel (its panel and four dials); the seat, the
            // canopy and the plane's own parts stay.
            s.Shapes.RemoveAll(x => x?.Id != null && (x.Id.StartsWith(IdPrefix, System.StringComparison.Ordinal) || x.Id == "panel"));
            s.Instruments.RemoveAll(x => x?.Id != null && (x.Id.StartsWith(IdPrefix, System.StringComparison.Ordinal) || StarterDials.Contains(x.Id)));
            if (!s.Materials.Any(m => m.Id == "cockpit"))
                s.Materials.Add(new MaterialDef { Id = "cockpit", Name = "Cockpit grey", Color = new[] { 0.17, 0.18, 0.19, 1.0 }, Metallic = 0.1, Smoothness = 0.35 });
            if (!s.Materials.Any(m => m.Id == "ck-black"))
                s.Materials.Add(new MaterialDef { Id = "ck-black", Name = "Panel black", Color = new[] { 0.05, 0.05, 0.055, 1.0 }, Metallic = 0.05, Smoothness = 0.25 });
            var eye = s.Cockpit.EyeOrDefault();
            double[] At(double dx, double dy, double dz) => new[] { eye[0] + dx, eye[1] + dy, eye[2] + dz };
            void Box(string id, string name, double[] size, double[] pos, string material = "cockpit")
            {
                var sh = ShapeMesh.NewPrimitiveShape("box", size);
                sh.Id = IdPrefix + id; sh.Name = name; sh.Position = pos; sh.MaterialId = material; sh.Interior = true;
                s.Shapes.Add(sh);
            }
            void Ins(string id, string name, string k, string? reads, double[] pos, double size, double min = 0, double max = 1, List<string>? pages = null, double[]? rot = null)
                => s.Instruments.Add(new InstrumentDef
                {
                    Id = IdPrefix + id, Name = name, Kind = k, Reads = reads, Position = pos, Rotation = rot ?? Facing, Size = size,
                    Min = min, Max = max, MinDeg = 30, MaxDeg = 330, Pages = pages,
                });
            // Levers stand up from the floor or console (their stem along +z turned to point up).
            var up = new[] { -0.7071, 0, 0, 0.7071 };
            switch (kind)
            {
                case AnalogJet:
                    Box("panel", "Instrument panel", new[] { 0.66, 0.30, 0.05 }, At(0, -0.30, 0.64));
                    Box("glare", "Glare shield", new[] { 0.62, 0.04, 0.16 }, At(0, -0.13, 0.58));
                    Box("console-l", "Left console", new[] { 0.16, 0.08, 0.60 }, At(-0.32, -0.62, 0.05));
                    Box("console-r", "Right console", new[] { 0.16, 0.08, 0.60 }, At(0.32, -0.62, 0.05));
                    Ins("airspeed", "Airspeed", "gauge", "airspeed", At(-0.19, -0.24, 0.61), 0.075, 0, 1000);
                    Ins("horizon", "Artificial horizon", "attitude", null, At(0, -0.24, 0.61), 0.09);
                    Ins("altimeter", "Altimeter", "gauge", "altitude", At(0.19, -0.24, 0.61), 0.075, 0, 10000);
                    Ins("vsi", "Climb rate", "gauge", "vertical-speed", At(0.19, -0.35, 0.61), 0.065, -60, 60);
                    Ins("compass", "Compass", "compass", "heading", At(0, -0.36, 0.61), 0.065);
                    Ins("rpm", "Engine speed", "gauge", "rpm", At(-0.19, -0.35, 0.61), 0.065, 0, 110);
                    Ins("fuel", "Fuel", "gauge", "fuel", At(-0.28, -0.42, 0.60), 0.05, 0, 1);
                    Ins("radar", "Radar screen", "screen", "tactical", At(0.30, -0.40, 0.60), 0.11);
                    Ins("warn-missile", "Missile warning", "warning", "missile", At(-0.07, -0.135, 0.575), 0.03);
                    Ins("warn-master", "Master caution", "warning", "master", At(0.07, -0.135, 0.575), 0.03);
                    Ins("warn-fuel", "Low fuel", "warning", "fuel-low", At(-0.28, -0.35, 0.61), 0.025);
                    Ins("hud", "Head-up display", "hud", null, At(0, -0.06, 0.52), 0.13);
                    Ins("stick", "Stick", "lever", "stick", At(0, -0.75, 0.32), 0.34, rot: up);
                    Ins("throttle", "Throttle", "lever", "throttle", At(-0.30, -0.58, 0.05), 0.16, rot: up);
                    Ins("gear", "Gear lever", "lever", "gear", At(-0.28, -0.40, 0.58), 0.08);
                    break;
                case Glass:
                    Box("panel", "Instrument panel", new[] { 0.72, 0.30, 0.05 }, At(0, -0.31, 0.64), "ck-black");
                    Box("glare", "Glare shield", new[] { 0.68, 0.04, 0.16 }, At(0, -0.13, 0.58));
                    Box("console-l", "Left console", new[] { 0.17, 0.10, 0.62 }, At(-0.33, -0.60, 0.05));
                    Box("console-r", "Right console", new[] { 0.17, 0.10, 0.62 }, At(0.33, -0.60, 0.05));
                    Ins("mfd-l", "Left screen", "screen", "tactical", At(-0.22, -0.30, 0.61), 0.18, pages: new List<string> { "tactical", "camera", "threat" });
                    Ins("mfd-c", "Centre screen", "screen", "flight", At(0, -0.30, 0.61), 0.18, pages: new List<string> { "flight", "nav" });
                    Ins("mfd-r", "Right screen", "screen", "engine", At(0.22, -0.30, 0.61), 0.18, pages: new List<string> { "engine", "fuel", "weapons" });
                    Ins("standby-att", "Standby horizon", "attitude", null, At(-0.05, -0.43, 0.60), 0.05);
                    Ins("standby-asi", "Standby airspeed", "gauge", "airspeed", At(0.05, -0.43, 0.60), 0.045, 0, 1000);
                    Ins("warn-missile", "Missile warning", "warning", "missile", At(-0.09, -0.135, 0.575), 0.03);
                    Ins("warn-master", "Master caution", "warning", "master", At(0.09, -0.135, 0.575), 0.03);
                    Ins("warn-stall", "Stall warning", "warning", "stall", At(-0.15, -0.43, 0.60), 0.025);
                    Ins("warn-fuel", "Low fuel", "warning", "fuel-low", At(0.15, -0.43, 0.60), 0.025);
                    Ins("hud", "Head-up display", "hud", null, At(0, -0.06, 0.52), 0.15);
                    Ins("stick", "Side stick", "lever", "stick", At(0.33, -0.50, 0.12), 0.14, rot: up);
                    Ins("throttle", "Throttle", "lever", "throttle", At(-0.33, -0.50, 0.08), 0.14, rot: up);
                    Ins("gear", "Gear lever", "lever", "gear", At(-0.32, -0.38, 0.60), 0.08);
                    break;
                case Helicopter:
                    Box("panel", "Instrument panel", new[] { 0.90, 0.26, 0.05 }, At(0, -0.42, 0.70), "ck-black");
                    Box("glare", "Glare shield", new[] { 0.86, 0.04, 0.14 }, At(0, -0.28, 0.66));
                    Box("pedestal", "Centre pedestal", new[] { 0.20, 0.30, 0.50 }, At(0.45, -0.68, 0.35));
                    Ins("mfd-l", "Flight screen", "screen", "flight", At(-0.18, -0.42, 0.67), 0.18, pages: new List<string> { "flight", "nav" });
                    Ins("mfd-r", "Mission screen", "screen", "camera", At(0.18, -0.42, 0.67), 0.18, pages: new List<string> { "camera", "tactical", "threat", "weapons" });
                    Ins("rpm", "Rotor speed", "gauge", "rpm", At(-0.38, -0.40, 0.67), 0.06, 0, 110);
                    Ins("ralt", "Radar altitude", "gauge", "radar-altitude", At(0.38, -0.40, 0.67), 0.06, 0, 500);
                    Ins("asi", "Airspeed", "gauge", "airspeed", At(-0.38, -0.49, 0.67), 0.05, 0, 400);
                    Ins("fuel", "Fuel", "gauge", "fuel", At(0.38, -0.49, 0.67), 0.05, 0, 1);
                    Ins("warn-missile", "Missile warning", "warning", "missile", At(-0.06, -0.29, 0.65), 0.03);
                    Ins("warn-master", "Master caution", "warning", "master", At(0.06, -0.29, 0.65), 0.03);
                    Ins("warn-fuel", "Low fuel", "warning", "fuel-low", At(0, -0.53, 0.66), 0.025);
                    Ins("cyclic", "Cyclic", "lever", "stick", At(0, -0.82, 0.30), 0.42, rot: up);
                    Ins("collective", "Collective", "lever", "throttle", At(-0.30, -0.66, 0.05), 0.30, rot: new[] { -0.5, 0, 0, 0.866 });
                    break;
            }
            if (kind == Helicopter) { s.Cockpit.Hud = CockpitDef.HudNone; }
            else if (s.Cockpit.Hud == CockpitDef.HudNone) s.Cockpit.Hud = null;
            return true;
        }

        /// <summary>The cockpit checks: what the interior can do in the game, and what it's missing.</summary>
        public static List<string> Checks(AircraftDesign d)
        {
            var notes = new List<string>();
            if (d.Cockpit == null) return notes;
            var eye = d.Cockpit.EyeOrDefault();
            var ins = d.Instruments ?? new List<InstrumentDef>();
            double Dist(double[] p) => System.Math.Sqrt((p[0] - eye[0]) * (p[0] - eye[0]) + (p[1] - eye[1]) * (p[1] - eye[1]) + (p[2] - eye[2]) * (p[2] - eye[2]));
            int far = ins.Count(i => i.Kind != "mirror" && Dist(i.Position) > 1.6);
            if (far > 0) notes.Add($"{far} instrument{(far == 1 ? " is" : "s are")} more than 1.6 m from the pilot's eye, out of reach and hard to read.");
            var pages = ins.Where(i => i.Kind == "screen").SelectMany(i => i.AllPages()).ToList();
            if ((pages.Contains("tactical") || pages.Contains("camera")) && !(d.Sensors.Radar || d.Sensors.TargetingPod))
                notes.Add("A screen shows the radar or the targeting camera: in the game it shows the stock plane's own radar and camera picture (the stock plane needs them).");
            if (ins.Count(i => i.Kind != "hud" && i.Kind != "mirror") == 0)
                notes.Add("The cockpit has no instruments. Cockpit kits (in the cockpit's properties) put a full panel in, or add gauges and screens.");
            else if (!ins.Any(i => i.Kind == "warning" && (i.Reads == "missile" || i.Reads == "master")))
                notes.Add("No missile warning light in the cockpit: the game's missile warning sound still plays.");
            if (d.Cockpit.Hud == CockpitDef.HudNone && d.Guns.Count > 0)
                notes.Add("No head-up display: the game's HUD, with its gun and weapon symbols, is hidden in this plane.");
            return notes;
        }
    }
}
