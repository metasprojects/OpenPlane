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
        private static readonly string[] StarterShapes = { "panel", "seat", "seat-back" };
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
            // The kit put in before goes, and so do the templates' starter panel, dials and box seat; the canopy and the plane's own
            // parts stay.
            s.Shapes.RemoveAll(x => x?.Id != null && (x.Id.StartsWith(IdPrefix, System.StringComparison.Ordinal) || (x.Interior && StarterShapes.Contains(x.Id))));
            s.Instruments.RemoveAll(x => x?.Id != null && (x.Id.StartsWith(IdPrefix, System.StringComparison.Ordinal) || StarterDials.Contains(x.Id)));
            s.Cockpit.Open = true;
            var eye = s.Cockpit.EyeOrDefault();
            double[] At(double dx, double dy, double dz) => new[] { eye[0] + dx, eye[1] + dy, eye[2] + dz };
            var f = new CockpitFittings(s, eye);
            // The pipes and the canopy's lever run along the tub's walls, wherever the body's width puts them. The panel and the
            // consoles are as wide as the kit's, or as the body lets them be.
            var room = new CockpitRoom(s, eye);
            double wall = System.Math.Min(Wall(s), room.Half(-0.50, -0.42, -0.44, 0.50) + CockpitRoom.Skin);
            double Fit(double half, double low, double high, double face) => System.Math.Max(0.55, System.Math.Min(1, room.Half(low, high, face - 0.02, face + 0.05) / half));
            // A console between the seat and the wall: where its middle is, and how wide.
            (double x, double w) Beside(double x, double w, double y)
            {
                double outer = System.Math.Min(x + w / 2, room.Half(y - 0.18, y + 0.02, -0.28, 0.46)), inner = System.Math.Min(x - w / 2, outer - 0.10);
                return ((outer + inner) / 2, outer - inner);
            }
            void Ins(string id, string name, string k, string? reads, double[] pos, double size, double min = 0, double max = 1, List<string>? pages = null, double[]? rot = null)
                => s.Instruments.Add(new InstrumentDef
                {
                    Id = IdPrefix + id, Name = name, Kind = k, Reads = reads, Position = pos, Rotation = rot ?? Facing, Size = size,
                    Min = min, Max = max, MinDeg = 30, MaxDeg = 330, Pages = pages,
                });
            // The gear handle in its plate, with a green light for each leg.
            void Gear(double x, double y, double face)
            {
                f.PanelSwitches(x, y, face, 0.075, 0.075, 0, 0, false);
                Ins("gear", "Gear lever", "lever", "gear", At(x - 0.018, y, face - 0.004), 0.06);
                Ins("gear-n", "Nose gear light", "warning", "gear", At(x + 0.018, y + 0.017, face - 0.006), 0.010);
                Ins("gear-l", "Left gear light", "warning", "gear", At(x + 0.007, y - 0.010, face - 0.006), 0.010);
                Ins("gear-r", "Right gear light", "warning", "gear", At(x + 0.029, y - 0.010, face - 0.006), 0.010);
            }
            // A panel made smaller shrinks towards its top edge, 11 cm below the eye. The head-up display's glass keeps its size and its
            // height, so that straight ahead stays on it and its posts stay out of the way.
            double GlassAt(double below, double k) => (0.112 + below) / k - 0.112;
            // Levers stand up from the floor or console: an instrument that isn't turned looks straight up. (Kits before 0.2.4 laid
            // them flat, pointing at the pilot.)
            var up = new double[] { 0, 0, 0, 1 };
            switch (kind)
            {
                case AnalogJet:
                {
                    const double face = 0.615, z = 0.606;
                    double k = Fit(0.36, -0.44, -0.18, face);
                    var (side, width) = Beside(0.325, 0.17, -0.55);
                    f.BeginPanel();
                    f.Board(-0.112, -0.475, face, 0.36, CockpitFittings.Grey);
                    void Dial(string id, string name, string k, string? reads, double x, double y, double size, double min = 0, double max = 1)
                    {
                        f.DialPlate(x, y, face, size);
                        Ins(id, name, k, reads, At(x, y, z), size, min, max);
                    }
                    Dial("airspeed", "Airspeed", "gauge", "airspeed", -0.19, -0.24, 0.075, 0, 1000);
                    Dial("horizon", "Artificial horizon", "attitude", null, 0, -0.235, 0.09);
                    Dial("altimeter", "Altimeter", "gauge", "altitude", 0.19, -0.24, 0.075, 0, 10000);
                    Dial("vsi", "Climb rate", "gauge", "vertical-speed", 0.19, -0.345, 0.065, -60, 60);
                    Dial("compass", "Compass", "compass", "heading", 0, -0.35, 0.065);
                    Dial("rpm", "Engine speed", "gauge", "rpm", -0.19, -0.345, 0.065, 0, 110);
                    Dial("aoa", "Angle of attack", "gauge", "aoa", -0.10, -0.297, 0.045, -10, 30);
                    Dial("g", "G meter", "gauge", "g", 0.10, -0.297, 0.045, -4, 10);
                    Dial("ralt", "Radar altitude", "gauge", "radar-altitude", 0.10, -0.38, 0.045, 0, 1000);
                    Dial("clock", "Clock", "gauge", "clock", -0.10, -0.38, 0.045, 0, 12);
                    s.Instruments[s.Instruments.Count - 1].MinDeg = 0; s.Instruments[s.Instruments.Count - 1].MaxDeg = 360;
                    Dial("fuel", "Fuel", "gauge", "fuel", -0.28, -0.30, 0.05, 0, 1);
                    f.Bezel(0.30, -0.385, face, 0.09);
                    Ins("radar", "Radar screen", "screen", "tactical", At(0.30, -0.385, 0.61), 0.09);
                    f.PanelSwitches(0.29, -0.265, face, 0.09, 0.075, 4, 2, true);
                    f.PanelSwitches(0.0, -0.445, face, 0.20, 0.038, 8, 1, false);
                    Ins("warn-missile", "Missile warning", "warning", "missile", At(-0.09, -0.131, 0.484), 0.022);
                    Ins("warn-master", "Master caution", "warning", "master", At(0.09, -0.131, 0.484), 0.022);
                    Ins("warn-fuel", "Low fuel", "warning", "fuel-low", At(-0.28, -0.252, 0.609), 0.016);
                    double glass = GlassAt(-0.045, k);
                    f.HudStand(glass, 0.53, 0.13 / k, -0.106);
                    Ins("hud", "Head-up display", "hud", null, At(0, glass, 0.53), 0.13 / k);
                    Gear(-0.29, -0.40, face);
                    f.EndPanel(k, -0.112, face);
                    f.Console(-side, -0.55, width, 0.46, -0.28, "tgskn");
                    f.Console(side, -0.55, width, 0.46, -0.28, "tnkg-");
                    f.Pedestal(-0.58, 0.60, 0.17, 0.20);
                    f.Pedals(-0.80, 0.68);
                    f.Seat(14, true);
                    f.WallLines(wall - 0.02, -0.42, 0.50, -0.45, true);
                    Ins("stick", "Stick", "lever", "stick", At(0, -0.86, 0.30), 0.36, rot: up);
                    Ins("throttle", "Throttle", "lever", "throttle", At(-side, -0.545, 0.09), 0.13, rot: up);
                    break;
                }
                case Glass:
                {
                    const double face = 0.615;
                    double k = Fit(0.375, -0.44, -0.18, face);
                    var (side, width) = Beside(0.325, 0.17, -0.55);
                    f.BeginPanel();
                    f.Board(-0.112, -0.475, face, 0.375, CockpitFittings.Black);
                    void Screen(string id, string name, double x, string page, params string[] pages)
                    {
                        f.Bezel(x, -0.30, face, 0.18);
                        Ins(id, name, "screen", page, At(x, -0.30, 0.61), 0.18, pages: pages.ToList());
                    }
                    Screen("mfd-l", "Left screen", -0.22, "tactical", "tactical", "camera", "threat");
                    Screen("mfd-c", "Centre screen", 0, "flight", "flight", "nav");
                    Screen("mfd-r", "Right screen", 0.22, "engine", "engine", "fuel", "weapons");
                    f.DialPlate(-0.05, -0.437, face, 0.05); f.DialPlate(0.035, -0.437, face, 0.05);
                    Ins("standby-att", "Standby horizon", "attitude", null, At(-0.05, -0.437, 0.606), 0.05);
                    Ins("standby-asi", "Standby airspeed", "gauge", "airspeed", At(0.035, -0.437, 0.606), 0.05, 0, 1000);
                    Ins("warn-missile", "Missile warning", "warning", "missile", At(-0.12, -0.131, 0.484), 0.022);
                    Ins("warn-master", "Master caution", "warning", "master", At(0.12, -0.131, 0.484), 0.022);
                    Ins("warn-stall", "Stall warning", "warning", "stall", At(-0.115, -0.425, 0.609), 0.016);
                    Ins("warn-fuel", "Low fuel", "warning", "fuel-low", At(-0.115, -0.45, 0.609), 0.016);
                    f.UpFrontPanel(-0.176, 0.565);
                    double glass = GlassAt(-0.04, k);
                    f.HudStand(glass, 0.53, 0.15 / k, -0.106);
                    Ins("hud", "Head-up display", "hud", null, At(0, glass, 0.53), 0.15 / k);
                    Gear(-0.28, -0.435, face);
                    f.PanelSwitches(0.135, -0.437, face, 0.09, 0.055, 4, 2, true);
                    f.PanelSwitches(0.27, -0.437, face, 0.13, 0.055, 6, 2, false);
                    f.EndPanel(k, -0.112, face);
                    f.Console(-side, -0.55, width, 0.46, -0.28, "tgskn");
                    f.Console(side, -0.55, width, 0.46, -0.28, "nk-an");
                    f.Pedestal(-0.58, 0.60, 0.17, 0.20);
                    f.Pedals(-0.80, 0.68);
                    f.Seat(18, true);
                    f.WallLines(wall - 0.02, -0.42, 0.50, -0.45, true);
                    Ins("stick", "Side stick", "lever", "stick", At(side, -0.545, 0.10), 0.14, rot: up);
                    Ins("throttle", "Throttle", "lever", "throttle", At(-side, -0.545, 0.09), 0.14, rot: up);
                    break;
                }
                case Helicopter:
                {
                    const double face = 0.675, z = 0.666;
                    double k = Fit(0.46, -0.52, -0.32, face);
                    var (side, width) = Beside(0.36, 0.18, -0.60);
                    f.BeginPanel();
                    f.Board(-0.265, -0.55, face, 0.46, CockpitFittings.Black);
                    f.Bezel(-0.12, -0.40, face, 0.18); f.Bezel(0.12, -0.40, face, 0.18);
                    Ins("mfd-l", "Flight screen", "screen", "flight", At(-0.12, -0.40, 0.67), 0.18, pages: new List<string> { "flight", "nav" });
                    Ins("mfd-r", "Mission screen", "screen", "camera", At(0.12, -0.40, 0.67), 0.18, pages: new List<string> { "camera", "tactical", "threat", "weapons" });
                    void Dial(string id, string name, string reads, double x, double y, double size, double min, double max)
                    {
                        f.DialPlate(x, y, face, size);
                        Ins(id, name, "gauge", reads, At(x, y, z), size, min, max);
                    }
                    Dial("rpm", "Rotor speed", "rpm", -0.29, -0.375, 0.065, 0, 110);
                    Dial("asi", "Airspeed", "airspeed", -0.29, -0.47, 0.065, 0, 400);
                    Dial("ralt", "Radar altitude", "radar-altitude", 0.29, -0.375, 0.065, 0, 500);
                    Dial("fuel", "Fuel", "fuel", 0.29, -0.47, 0.065, 0, 1);
                    Dial("vsi", "Climb rate", "vertical-speed", 0.38, -0.42, 0.055, -20, 20);
                    f.PanelSwitches(-0.39, -0.43, face, 0.075, 0.11, 3, 3, true);
                    f.PanelSwitches(0, -0.518, face, 0.30, 0.04, 10, 1, false);
                    Ins("warn-missile", "Missile warning", "warning", "missile", At(-0.06, -0.284, 0.544), 0.022);
                    Ins("warn-master", "Master caution", "warning", "master", At(0.06, -0.284, 0.544), 0.022);
                    Ins("warn-fuel", "Low fuel", "warning", "fuel-low", At(0.355, -0.50, 0.669), 0.016);
                    f.EndPanel(k, -0.265, face);
                    f.Console(side, -0.60, width, 0.55, -0.28, "ntkgk");
                    f.Pedestal(-0.64, 0.66, 0.17, 0.18);
                    f.Pedals(-0.84, 0.70);
                    f.Seat(10, false);
                    f.WallLines(wall - 0.02, -0.48, 0.50, -0.45, false);
                    Ins("cyclic", "Cyclic", "lever", "stick", At(0, -0.88, 0.28), 0.42, rot: up);
                    Ins("collective", "Collective", "lever", "throttle", At(-0.29, -0.84, -0.10), 0.36, rot: new[] { 0.4617, 0, 0, 0.8870 });
                    // A pilot who sits to one side has another next to them, if the cabin reaches that far: the panel goes on across, with
                    // a seat and controls of its own behind it, and where there is room for them a screen and two dials.
                    double off = System.Math.Abs(eye[0]);
                    if (off < 0.18 || room.Side(-0.50, 0.30, -System.Math.Sign(eye[0])) < 2 * off + 0.22) break;
                    f.Beside(-2 * eye[0], () =>
                    {
                        f.BeginPanel();
                        f.Board(-0.265, -0.55, face, 0.46, CockpitFittings.Black);
                        if (off >= 0.34)
                        {
                            f.Bezel(0, -0.40, face, 0.18);
                            Ins("mfd-2", "Copilot's screen", "screen", "flight", At(0, -0.40, 0.67), 0.18, pages: new List<string> { "flight", "nav" });
                            Dial("asi-2", "Copilot's airspeed", "airspeed", -0.17, -0.42, 0.065, 0, 400);
                            Dial("ralt-2", "Copilot's radar altitude", "radar-altitude", 0.17, -0.42, 0.065, 0, 500);
                            f.PanelSwitches(0, -0.518, face, 0.30, 0.04, 10, 1, false);
                        }
                        f.EndPanel(k, -0.265, face);
                        f.Seat(10, false);
                        f.Pedals(-0.84, 0.70);
                        Ins("cyclic-2", "Copilot's cyclic", "lever", "stick", At(0, -0.88, 0.28), 0.42, rot: up);
                    });
                    // What is left between the two panels: a plain piece full of switches.
                    double gap = off / k - 0.46;
                    if (gap < 0.02) break;
                    f.Beside(-eye[0], () =>
                    {
                        f.BeginPanel();
                        f.Board(-0.265, -0.55, face, gap + 0.01, CockpitFittings.Black, level: true);
                        if (gap > 0.05) f.PanelSwitches(0, -0.45, face, 2 * gap - 0.02, 0.15, System.Math.Max(2, (int)(2 * gap / 0.032)), 5, true);
                        f.EndPanel(k, -0.265, face);
                    });
                    break;
                }
            }
            f.Finish(IdPrefix);
            CockpitRoom.Trim(s);
            if (kind == Helicopter) { s.Cockpit.Hud = CockpitDef.HudNone; }
            else if (s.Cockpit.Hud == CockpitDef.HudNone) s.Cockpit.Hud = null;
            return true;
        }

        /// <summary>How far to the side of the pilot the cockpit's wall is: the tub cut into this body (CockpitOpening), or a usual one's.</summary>
        private static double Wall(PlaneSpec s)
        {
            var bare = new PlaneSpec { Name = s.Name, Fuselages = s.Fuselages, Materials = s.Materials, Cockpit = s.Cockpit, Shapes = s.Shapes.Where(x => x != null && !x.Interior).ToList() };
            var g = DesignGenerator.Generate(bare);
            return Skin.CockpitOpening.Plan(g.Design, g.Meshes)?.TubHalf ?? 0.435;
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
