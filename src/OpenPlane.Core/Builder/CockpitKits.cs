using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;

namespace OpenPlane.Core.Builder
{
    /// <summary>
    /// Ready-made cockpit interiors placed around the pilot's eye: an analog jet (round dials, a small radar screen, a centre
    /// stick), a glass cockpit (three big screens with pages, a side stick), a strike fighter (square screens round a keypad, a map between the knees, a side stick) and a helicopter cockpit (a wide low panel,
    /// cyclic and collective). Each replaces the kit put in before (its parts have ids starting "ck-"); the pilot's seat,
    /// canopy and anything else stay.
    /// </summary>
    public static class CockpitKits
    {
        public const string AnalogJet = "analog-jet";
        public const string Glass = "glass";
        public const string StrikeFighter = "strike";
        public const string Helicopter = "helicopter";
        public static readonly string[] All = { AnalogJet, Glass, StrikeFighter, Helicopter };
        public const string IdPrefix = "ck-";
        /// <summary>The templates' starter dials (Templates.AddCockpitKit), replaced by any kit.</summary>
        private static readonly string[] StarterShapes = { "panel", "seat", "seat-back" };
        private static readonly string[] StarterDials = { "airspeed", "horizon", "altimeter", "compass" };

        /// <summary>Faces the pilot (the dial's face turned up from the floor to look back at the eye).</summary>
        private static readonly double[] Facing = { -0.7071, 0, 0, 0.7071 };

        public static string Label(string kind) => kind switch
        {
            AnalogJet => "Analog jet", Glass => "Glass cockpit", StrikeFighter => "Strike fighter", Helicopter => "Helicopter", _ => kind,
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
            var opening = Opening(s);
            Fill(s, kind, s.Cockpit.EyeOrDefault(), opening, false);
            // Whoever sits behind has a panel, a seat and controls of their own (no head-up display: the front seat is in the way).
            if (s.Cockpit.RearEye() is { } rear) Fill(s, kind, rear, opening, true);
            FitPages(s);
            CockpitRoom.Trim(s);
            if (kind == Helicopter) { s.Cockpit.Hud = CockpitDef.HudNone; }
            else if (s.Cockpit.Hud == CockpitDef.HudNone) s.Cockpit.Hud = null;
            return true;
        }

        /// <summary>
        /// The kit's screens show what the plane has: with sensors of its own and no radar there is no radar page (the map instead), no camera
        /// page without a targeting laser, no threat page without a warning receiver, and no weapons page on a plane that carries none.
        /// </summary>
        private static void FitPages(PlaneSpec s)
        {
            var has = s.Sensors ?? new SensorSet(); bool own = has.Own == true, armed = s.Guns.Count > 0 || s.Hardpoints.Count > 0;
            bool Useful(string page) => page switch { "tactical" => !own || has.Radar, "camera" => !own || has.TargetingPod, "threat" => !own || has.RadarWarning, "weapons" => armed, _ => true };
            var kit = s.Instruments.Where(i => i?.Id != null && i.Id.StartsWith(IdPrefix, System.StringComparison.Ordinal)).ToList();
            foreach (var seat in kit.Where(i => i.Kind == "screen" && i.Reads != null).GroupBy(i => (rear: i.Id!.StartsWith(IdPrefix + "2-", System.StringComparison.Ordinal), copilot: i.Id.EndsWith("2", System.StringComparison.Ordinal))))
            {
                // Two screens of one seat don't start with the same page.
                var first = new HashSet<string>(seat.Where(i => Useful(i.Reads!)).Select(i => i.Reads!));
                foreach (var i in seat)
                {
                    var left = i.AllPages().Where(Useful).Distinct().ToList();
                    if (Useful(i.Reads!)) { if (i.Pages != null) i.Pages = left; continue; }
                    var spare = new[] { "nav", "engine", "fuel", "flight" }.Where(p => !first.Contains(p)).ToList();
                    if (i.Reads == "tactical" || !left.Any(p => !first.Contains(p))) left.InsertRange(0, spare.Take(left.Count == 0 ? 2 : 1));
                    left = left.Distinct().OrderBy(p => first.Contains(p) ? 1 : 0).ToList();
                    if (left.Count == 0) left.Add("nav");
                    first.Add(left[0]); i.Reads = left[0]; if (i.Pages != null) i.Pages = left;
                    string was = i.Name ?? ""; int colon = was.IndexOf(':'); if (colon > 0) was = was.Substring(0, colon);
                    i.Name = left[0] == "nav" ? was.Replace("Radar", "Map").Replace("radar", "map") : was.Replace("Radar screen", "Screen").Replace("radar screen", "screen");
                }
            }
            foreach (var i in kit.Where(i => i.Kind == "lever" && i.Reads == "radar" && !Useful("tactical"))) { i.Reads = "assist"; i.Name = (i.Name ?? "").Replace("Radar", "Flight assist").Replace("radar", "flight assist"); }
        }

        /// <summary>The kit's screens matched to the plane's sensors and weapons again, after those changed. False when none of the kits is in place.</summary>
        public static bool Pages(PlaneSpec s)
        {
            if (s.Cockpit == null || KindIn(s) is not { } kind) return false;
            var fresh = new PlaneSpec { Name = s.Name, Fuselages = s.Fuselages, Materials = s.Materials.ToList(), Cockpit = s.Cockpit.Clone(), Shapes = s.Shapes.ToList(), Sensors = s.Sensors, Guns = s.Guns, Hardpoints = s.Hardpoints };
            if (!Apply(fresh, kind)) return false;
            foreach (var i in s.Instruments.Where(i => i?.Id != null && (i.Kind == "screen" || i.Kind == "lever")))
                if (fresh.Instruments.FirstOrDefault(x => x.Id == i.Id && x.Kind == i.Kind) is { } now) { i.Reads = now.Reads; i.Pages = now.Pages; i.Name = now.Name; }
            return true;
        }

        private static string? KindIn(PlaneSpec s)
        {
            bool Has(string id) => s.Instruments.Any(x => x?.Id == IdPrefix + id);
            return Has("ddi-l") ? StrikeFighter : Has("mfd-c") ? Glass : Has("mfd-l") && Has("mfd-r") ? Helicopter : Has("radar") && Has("rpm") ? AnalogJet : null;
        }

        /// <summary>One seat's panel, consoles, seat and controls about its eye.</summary>
        private static void Fill(PlaneSpec s, string kind, double[] eye, Skin.CockpitOpening? opening, bool second)
        {
            string tag = second ? IdPrefix + "2-" : IdPrefix; bool two = s.Cockpit!.RearSeat != null;      // (seats one behind the other stand up straighter, or the second panel is in the first headrest)
            double[] At(double dx, double dy, double dz) => new[] { eye[0] + dx, eye[1] + dy, eye[2] + dz };
            var f = new CockpitFittings(s, eye, second ? "Rear " : "");
            // The pipes and the canopy's lever run along the tub's walls, wherever the body's width puts them. The panel and the
            // consoles are as wide as the kit's, or as the body lets them be.
            var room = new CockpitRoom(s, eye);
            // The lines on the walls keep under the sill, which follows the body's slope.
            System.Func<double, double> Under(double y) => dz => System.Math.Min(y, opening == null ? y : opening.SideSill(eye[2] + dz) - eye[1] - 0.10);
            double wall = System.Math.Min(opening?.TubHalf ?? 0.435, room.Half(-0.50, -0.42, -0.44, 0.50) + CockpitRoom.Skin);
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
                    Id = tag + id, Name = second ? "Rear " + char.ToLowerInvariant(name[0]) + name.Substring(1) : name, Kind = k, Reads = reads, Position = pos, Rotation = rot ?? Facing, Size = size,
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
                    if (!second) f.HudStand(glass, 0.53, 0.13 / k, -0.106);
                    if (!second) Ins("hud", "Head-up display", "hud", null, At(0, glass, 0.53), 0.13 / k);
                    Gear(-0.29, -0.40, face);
                    f.EndPanel(k, -0.112, face);
                    if (opening != null) f.Cowl(room, opening, wall, -0.112, -0.475, face, 0.36, 0.36, k, 0.036, 0.075, CockpitFittings.ShieldDrop, !second);
                    f.Console(-side, -0.55, width, 0.46, -0.28, "tgskn");
                    f.Console(side, -0.55, width, 0.46, -0.28, "tnkg-");
                    f.Pedestal(-0.58, 0.60, 0.17, 0.20);
                    f.Pedals(-0.80, 0.68);
                    f.Seat(14, true);
                    f.WallLines(wall - 0.02, Under(-0.42), 0.50, -0.45, true);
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
                    if (!second) f.HudStand(glass, 0.53, 0.15 / k, -0.106);
                    if (!second) Ins("hud", "Head-up display", "hud", null, At(0, glass, 0.53), 0.15 / k);
                    Gear(-0.28, -0.435, face);
                    f.PanelSwitches(0.135, -0.437, face, 0.09, 0.055, 4, 2, true);
                    f.PanelSwitches(0.27, -0.437, face, 0.13, 0.055, 6, 2, false);
                    f.EndPanel(k, -0.112, face);
                    if (opening != null) f.Cowl(room, opening, wall, -0.112, -0.475, face, 0.375, 0.375, k, 0.036, 0.075, CockpitFittings.ShieldDrop, !second);
                    f.Console(-side, -0.55, width, 0.46, -0.28, "tgskn");
                    f.Console(side, -0.55, width, 0.46, -0.28, "nk-an");
                    f.Pedestal(-0.58, 0.60, 0.17, 0.20);
                    f.Pedals(-0.80, 0.68);
                    f.Seat(two ? 14 : 18, true);
                    f.WallLines(wall - 0.02, Under(-0.42), 0.50, -0.45, true);
                    Ins("stick", "Side stick", "lever", "stick", At(side, -0.545, 0.10), 0.14, rot: up);
                    Ins("throttle", "Throttle", "lever", "throttle", At(-side, -0.545, 0.09), 0.14, rot: up);
                    if (!two) CockpitCopilot.Glass(s, f, room, eye, tag, k, face, (side, width));
                    break;
                }
                case StrikeFighter:
                {
                    // Two square screens under a hood that wraps round them, the keypad between, the map below it between the knees, the
                    // engine page and jettison keys on its left, the standby dials on its right. A side stick leaves the map in view.
                    const double face = 0.615, glassZ = 0.603, top = -0.112;
                    double k = Fit(0.375, -0.44, -0.18, face);
                    var (side, width) = Beside(0.325, 0.17, -0.55);
                    f.BeginPanel();
                    f.HoodedBoard(top, -0.368, -0.560, face, 0.375, 0.300);
                    void Screen(string id, string name, double x, double y, double size, params string[] pages)
                    {
                        f.KeyedBezel(x, y, face, size);
                        Ins(id, name, "screen", pages[0], At(x, y, glassZ), size, pages: pages.ToList());
                        s.Instruments[s.Instruments.Count - 1].Aspect = 1;
                    }
                    Screen("ddi-l", "Left screen: weapons", -0.186, -0.274, 0.128, "weapons", "threat", "flight");
                    Screen("ddi-r", "Right screen: targeting camera", 0.186, -0.274, 0.128, "camera", "flight", "engine");
                    Screen("mpcd", "Centre screen: map and radar", 0, -0.452, 0.150, "tactical", "nav");
                    f.Keypad(0, -0.253, face, 0.158, 0.150);
                    Ins("ufc", "Readout over the keypad", "screen", "own", At(0, -0.200, 0.584), 0.132);
                    s.Instruments[s.Instruments.Count - 1].Aspect = 0.2;
                    s.Instruments[s.Instruments.Count - 1].Readouts = new List<ReadoutDef> { new ReadoutDef { Reads = "radar-altitude-ft", X = -0.38, Y = 0, Size = 0.44 }, new ReadoutDef { Reads = "clock", X = 0.62, Y = 0, Size = 0.5 } };
                    f.Knobs(0, -0.349, face, 0.150, "BRT", "VOL", "COM", "SYM");
                    // Left: engines and fuel, then the round buttons.
                    f.Bezel(-0.198, -0.424, face, 0.112);
                    Ins("ifei", "Engine and fuel screen", "screen", "engine", At(-0.198, -0.424, 0.608), 0.112, pages: new List<string> { "engine", "fuel" });
                    f.Buttons(-0.198, -0.516, face, 0.168, "FIRE", "L", "CTR", "R", "TIPS");
                    // Right: the standby dials and the small threat screen.
                    void Dial(string id, string name, string kind2, string? reads, double x, double y, double size, double max = 1)
                    { f.DialPlate(x, y, face, size); Ins(id, name, kind2, reads, At(x, y, 0.606), size, 0, max); }
                    Dial("standby-att", "Standby horizon", "attitude", null, 0.140, -0.405, 0.056);
                    Dial("standby-asi", "Standby airspeed", "gauge", "airspeed", 0.146, -0.482, 0.054, 1500);
                    Dial("standby-alt", "Standby altimeter", "gauge", "altitude", 0.222, -0.482, 0.054, 15000);
                    f.Bezel(0.226, -0.404, face, 0.074);
                    Ins("rwr", "Threat screen", "screen", "threat", At(0.226, -0.404, 0.608), 0.074);
                    f.Knobs(0.198, -0.541, face, 0.168, "RWR", "ALT", "CAGE", "LTS");
                    f.ArmPanel(-0.325, -0.316, face); f.HandlePanel(0.325, -0.316, face, live: true);
                    Ins("sw-engine", "Engine switch", "lever", "engine", At(0.305, -0.280, face - 0.004), 0.022);
                    Ins("sw-radar", "Radar switch", "lever", "radar", At(0.305, -0.312, face - 0.004), 0.022);
                    Ins("sw-lights", "Light switch", "lever", "lights", At(0.305, -0.344, face - 0.004), 0.022);
                    // Fire and caution lights along the hood's edge, over the screens.
                    Ins("warn-missile", "Missile warning", "warning", "missile", At(-0.112, -0.140, 0.526), 0.017);
                    Ins("warn-stall", "Stall warning", "warning", "stall", At(-0.136, -0.140, 0.526), 0.014);
                    Ins("warn-master", "Master caution", "warning", "master", At(0.112, -0.140, 0.526), 0.017);
                    Ins("warn-fuel", "Low fuel", "warning", "fuel-low", At(0.136, -0.140, 0.526), 0.014);
                    double glass = GlassAt(-0.035, k);
                    if (!second) f.StrutHud(glass, 0.545, 0.16 / k, -0.110);
                    if (!second) Ins("hud", "Head-up display", "hud", null, At(0, glass, 0.545), 0.16 / k);
                    Gear(-0.262, -0.345, face);
                    f.EndPanel(k, top, face);
                    if (opening != null) f.Cowl(room, opening, wall, top, -0.560, face, 0.375, 0.300, k, 0.032, 0.060, CockpitFittings.HoodDrop, !second);
                    f.Console(-side, -0.55, width, 0.46, -0.28, "gtksnkt", "EXT LT", "FLAPS", "FUEL", "", "COMM 1", "OXYGEN", "ENG START");
                    f.Console(side, -0.55, width, 0.46, -0.28, "tkn-ank", "ELEC", "ECS", "NAV", "", "", "SENSOR", "INT LT");
                    f.Pedestal(-0.655, 0.60, 0.17, 0.18);
                    f.Pedals(-0.80, 0.68);
                    f.Seat(two ? 14 : 24, true);
                    f.WallLines(wall - 0.02, Under(-0.42), 0.50, -0.45, true);
                    f.WallPanels(wall - 0.012, Under(-0.46), 0.44, -0.30);
                    Ins("stick", "Side stick", "lever", "stick", At(side, -0.545, 0.09), 0.14, rot: up);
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
                    f.WallLines(wall - 0.02, Under(-0.48), 0.50, -0.45, false);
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
            f.Finish(tag);
        }

        /// <summary>How far the body's edge lies below the eye in the fighters this was measured on: about the pilot's shoulder.</summary>
        public const double SillBelowEye = 0.33, SillTooLow = 0.42;

        /// <summary>
        /// Seats the pilot as in a real fighter, the body's edge at the shoulder: the eye and the seat move up or down, the cockpit
        /// kit is put in again and the canopy fitted again. Null when it can't, else how far the pilot went up (m).
        /// </summary>
        public static double? Seat(PlaneSpec s)
        {
            if (s.Cockpit == null) return null;
            s.Cockpit.Open = true;
            var eye = s.Cockpit.EyeOrDefault(); double from = eye[1];
            // (The skin's edge moves as the opening does, so look again from the new place.)
            for (int i = 0; i < 3; i++)
            {
                if (!(Opening(s) is { } o)) return null;
                double by = o.SideSill(eye[2]) + SillBelowEye - eye[1];
                if (System.Math.Abs(by) < 0.005) break;
                eye = new[] { eye[0], System.Math.Round(eye[1] + by, 3), eye[2] };
                if (s.Cockpit.Position != null) s.Cockpit.Position = new[] { s.Cockpit.Position[0], System.Math.Round(s.Cockpit.Position[1] + by, 3), s.Cockpit.Position[2] };
                s.Cockpit.Eye = eye;
            }
            double up = eye[1] - from;
            Refit(s, up);
            return up;
        }

        /// <summary>The canopy and the kit made again where the seats are now. <paramref name="up"/>: how far the pilot went up, for a cockpit of the player's own parts.</summary>
        public static void Refit(PlaneSpec s, double up = 0)
        {
            if (s.Cockpit == null) return;
            var eye = s.Cockpit.EyeOrDefault();
            string? kind = KindIn(s); if (kind == Helicopter) kind = null;
            if (kind == null && up != 0)
            {
                // Any other cockpit goes along as it is: what lies inside, near the pilot.
                bool Near(double[]? p) => p != null && System.Math.Abs(p[0] - eye[0]) < 1.2 && System.Math.Abs(p[2] - eye[2]) < 1.6;
                foreach (var x in s.Shapes.Where(x => x != null && x.Interior && Near(x.Position))) x.Position = new[] { x.Position[0], x.Position[1] + up, x.Position[2] };
                foreach (var x in s.Instruments.Where(x => Near(x?.Position))) x.Position = new[] { x.Position[0], x.Position[1] + up, x.Position[2] };
            }
            if (s.Shapes.Any(x => x?.Id == CanopyFit.GlassId)) CanopyFit.Apply(s);
            if (kind != null) Apply(s, kind);
        }

        /// <summary>The cockpit cut into this body: its walls and sills; null when there is no body to open.</summary>
        private static Skin.CockpitOpening? Opening(PlaneSpec s)
        {
            var bare = new PlaneSpec { Name = s.Name, Fuselages = s.Fuselages, Materials = s.Materials, Cockpit = s.Cockpit, Shapes = s.Shapes.Where(x => x != null && !x.Interior).ToList() };
            var g = DesignGenerator.Generate(bare);
            return Skin.CockpitOpening.Plan(g.Design, g.Meshes);
        }

        /// <summary>The cockpit checks: what the interior can do in the game, and what it's missing.</summary>
        public static List<string> Checks(AircraftDesign d)
        {
            var notes = new List<string>();
            if (d.Cockpit == null) return notes;
            var eye = d.Cockpit.EyeOrDefault();
            var ins = d.Instruments ?? new List<InstrumentDef>();
            var second = d.Cockpit.RearEye();
            double Dist(double[] p) => second != null && p[2] < eye[2] - 0.35 ? From(second, p) : From(eye, p);
            double From(double[] eye, double[] p) => System.Math.Sqrt((p[0] - eye[0]) * (p[0] - eye[0]) + (p[1] - eye[1]) * (p[1] - eye[1]) + (p[2] - eye[2]) * (p[2] - eye[2]));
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
