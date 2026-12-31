using System.Collections.Generic;
using System.Linq;

namespace OpenPlane.Core.Design
{
    // The .oplane format, version 1. Units: metres, degrees, newtons, kilograms, seconds.
    // Axes follow Unity (x right, y up, z forward). Points are [x, y, z] arrays in aircraft space,
    // rotations are [x, y, z, w] quaternions. Every list may be empty; null means "not known".

    /// <summary>The whole plane. Saved as aircraft.json inside a .oplane file.</summary>
    public sealed class AircraftDesign
    {
        public const string CurrentFormat = "openplane/1";

        public string Format { get; set; } = CurrentFormat;

        /// <summary>
        /// A stable id for this plane (optional): made when the plane is created, kept when it is edited, shared or
        /// imported, and new for copies. The game mod names the plane "op.&lt;id&gt;" (see <see cref="OplanePackage.GameKey"/>).
        /// </summary>
        public string? Id { get; set; }

        public string Name { get; set; } = "Untitled";
        public string Author { get; set; } = "";
        public string? Description { get; set; }

        /// <summary>Where the plane came from (a Flyout craft, or built in OpenPlane).</summary>
        public DesignOrigin? Origin { get; set; }

        /// <summary>
        /// The stock Nuclear Option aircraft (its jsonKey) whose cockpit, instruments, systems and weapon mounts are reused.
        /// The mod falls back to a sensible stock plane if this key does not exist.
        /// </summary>
        public string Donor { get; set; } = "Fighter1";

        public List<WingPanel> Wings { get; set; } = new List<WingPanel>();
        public List<FuselageBody> Fuselages { get; set; } = new List<FuselageBody>();
        public List<EngineDef> Engines { get; set; } = new List<EngineDef>();
        public List<GearDef> Gear { get; set; } = new List<GearDef>();
        public List<HardpointDef> Hardpoints { get; set; } = new List<HardpointDef>();
        public List<GunDef> Guns { get; set; } = new List<GunDef>();
        /// <summary>A jump jet's swivelling nozzles, made from its hovering engines (<see cref="Physics.HoverJets"/>); null for any other plane.</summary>
        public List<HoverNozzleDef>? HoverNozzles { get; set; }
        public CockpitDef? Cockpit { get; set; }
        public SensorSet Sensors { get; set; } = new SensorSet();
        /// <summary>What the plane does to stay unseen, besides its shape; null for nothing.</summary>
        public StealthDef? Stealth { get; set; }
        public bool ShouldSerializeStealth() => Stealth != null && Stealth.Any();
        /// <summary>Armour and tanks that seal themselves; null leaves the stock plane's.</summary>
        public ProtectionDef? Protection { get; set; }
        public bool ShouldSerializeProtection() => Protection != null && Protection.Any();
        /// <summary>Price and rank in the game; null works both out from the plane.</summary>
        public GameDef? Game { get; set; }
        public bool ShouldSerializeGame() => Game != null && Game.Any();
        public HandlingDef Handling { get; set; } = new HandlingDef();
        public MassDef Mass { get; set; } = new MassDef();
        public PaintDef Paint { get; set; } = new PaintDef();
        /// <summary>Plane-wide weapon rules (kinds it never carries); null or empty for none.</summary>
        public LoadoutDef? Loadout { get; set; }
        public bool ShouldSerializeLoadout() => Loadout != null && Loadout.HasRules();
        /// <summary>The plane's own missiles and bombs, each made in the game from the stock weapon nearest it.</summary>
        public List<MunitionDef> Munitions { get; set; } = new List<MunitionDef>();
        public bool ShouldSerializeMunitions() => Munitions != null && Munitions.Count > 0;
        /// <summary>Pictures on the skin (roundels, numbers, nose art); their images are in the .oplane's decals folder.</summary>
        public List<DecalDef> Decals { get; set; } = new List<DecalDef>();
        public bool ShouldSerializeDecals() => Decals != null && Decals.Count > 0;
        /// <summary>One picture with everything painted on the bodies, laid on them by their meshes' <see cref="MeshData.Uvs"/>. Kept with the decals' pictures; null when nothing is painted.</summary>
        public string? PaintSheet { get; set; }

        /// <summary>The plane's materials (paints, glass, lights). Meshes, panels and surfaces point at them by index.</summary>
        public List<MaterialDef> Materials { get; set; } = new List<MaterialDef>();
        /// <summary>Cockpit instruments OpenPlane draws and animates in the game.</summary>
        public List<InstrumentDef> Instruments { get; set; } = new List<InstrumentDef>();
        public List<LightDef> Lights { get; set; } = new List<LightDef>();
        /// <summary>A helicopter's rotors: main rotors, and the tail rotor, ducted fan or NOTAR outlet that cancels their
        /// torque. A design with a main rotor is a helicopter (the mod builds those from 0.3 on).</summary>
        public List<RotorDef> Rotors { get; set; } = new List<RotorDef>();

        // Left out of the file while empty, so planes without them stay exactly as before.
        public bool ShouldSerializeMaterials() => Materials != null && Materials.Count > 0;
        public bool ShouldSerializeInstruments() => Instruments != null && Instruments.Count > 0;
        public bool ShouldSerializeLights() => Lights != null && Lights.Count > 0;
        public bool ShouldSerializeRotors() => Rotors != null && Rotors.Count > 0;

        /// <summary>True for a helicopter: it has a main rotor. (A method, so it is never saved in the file.)</summary>
        public bool IsHelicopter() => Rotors != null && Rotors.Any(r => r != null && r.Role == RotorDef.Main);

        /// <summary>Numbers worked out from the shape (filled in by <see cref="DesignStats"/>); not authoritative input.</summary>
        public DesignStatsResult? Stats { get; set; }
    }

    public sealed class DesignOrigin
    {
        /// <summary>"flyout" or "openplane".</summary>
        public string Source { get; set; } = "openplane";
        public string? CraftName { get; set; }
        /// <summary>The person who built the original. Credit them when sharing.</summary>
        public string? Builder { get; set; }
        public string? SourceVersion { get; set; }
        public string? ConvertedWith { get; set; }
        /// <summary>For a variant: the plane id of the first plane of its family (the one the others were made from).</summary>
        public string? VariantOf { get; set; }
        /// <summary>For a variant: the family's name (the first plane's name when the variant was made), and this variant's
        /// label in it, like "B" or "Night attack".</summary>
        public string? Family { get; set; }
        public string? VariantLabel { get; set; }
    }

    /// <summary>One flat wing panel (also used for tails and fins). Corners are in aircraft space.</summary>
    public sealed class WingPanel
    {
        public string Name { get; set; } = "";
        public int? SourcePartId { get; set; }
        public double[] RootLeading { get; set; } = new double[3];
        public double[] RootTrailing { get; set; } = new double[3];
        public double[] TipLeading { get; set; } = new double[3];
        public double[] TipTrailing { get; set; } = new double[3];
        /// <summary>The panel's lift direction (unit vector, aircraft space).</summary>
        public double[] Up { get; set; } = new double[] { 0, 1, 0 };
        public double RootTwistDeg { get; set; }
        public double TipTwistDeg { get; set; }
        /// <summary>Flyout's four raw thickness numbers (continuous between joined panels; unit not yet confirmed).</summary>
        public double[]? ThicknessRaw { get; set; }
        /// <summary>Thickness as a fraction of chord used for drag and stall estimates.</summary>
        public double ThicknessRatio { get; set; } = 0.10;
        /// <summary>The section's camber, nose and tip thickness; null is the plain symmetric one.</summary>
        public WingSection? Section { get; set; }
        public bool FuelTank { get; set; }
        /// <summary>Palette material (index into <see cref="AircraftDesign.Materials"/>); null is the plane's paint.</summary>
        public int? Material { get; set; }
        public List<SurfaceDef> Surfaces { get; set; } = new List<SurfaceDef>();
        /// <summary>
        /// Controls that turn the whole panel (an all-moving tail, a stabilator, a turning fin). Empty for a fixed panel. In
        /// Flyout these are panels on a hinge joint or surface motor driven by the controls.
        /// </summary>
        public List<InputLink> Inputs { get; set; } = new List<InputLink>();
        /// <summary>Travel of an all-moving panel (degrees), when it has inputs.</summary>
        public double MinDeg { get; set; }
        public double MaxDeg { get; set; }
        /// <summary>How fast an all-moving panel turns (degrees per second); 0 keeps the stock plane's speed.</summary>
        public double ServoDegPerSec { get; set; }

        // A fixed panel (the usual case) writes none of these, so files stay as they were before panels could move.
        public bool ShouldSerializeInputs() => Inputs != null && Inputs.Count > 0;
        public bool ShouldSerializeMinDeg() => ShouldSerializeInputs();
        public bool ShouldSerializeMaxDeg() => ShouldSerializeInputs();
        public bool ShouldSerializeServoDegPerSec() => ShouldSerializeInputs() && ServoDegPerSec > 0;
        /// <summary>A swing wing: the panel sweeps back about a pivot (variable sweep). Null for a fixed wing.</summary>
        public SwingDef? Swing { get; set; }
        /// <summary>A folding wing's outer part: how far it turns up about its root edge when the plane is parked (degrees); null for a panel that doesn't fold.</summary>
        public double? FoldDeg { get; set; }
        public bool ShouldSerializeFoldDeg() => FoldDeg.HasValue;
        /// <summary>A panel that tilts up with the propellers to hover: a point on the line it turns about. Null for a panel that stays put.</summary>
        public double[]? TiltPivot { get; set; }
        public bool ShouldSerializeTiltPivot() => TiltPivot != null;
        /// <summary>The panel's places on the plane's paint sheet; null when nothing is painted on it.</summary>
        public PaintPatch? Paint { get; set; }
    }

    /// <summary>Where a wing panel's (or a strip's) upper side and underside lie on <see cref="AircraftDesign.PaintSheet"/>.</summary>
    public sealed class PaintPatch
    {
        /// <summary>[across at the root, up at the front edge, across at the tip, up at the back edge], 0..1 from the sheet's bottom left; null for a side without paint.</summary>
        public double[]? Top { get; set; }
        public double[]? Under { get; set; }

        public static PaintPatch? Copy(PaintPatch? p) => p == null ? null : new PaintPatch { Top = (double[]?)p.Top?.Clone(), Under = (double[]?)p.Under?.Clone() };
        public static bool Same(PaintPatch? a, PaintPatch? b) => Same(a?.Top, b?.Top) && Same(a?.Under, b?.Under);
        private static bool Same(double[]? a, double[]? b)
        {
            if (a == null || b == null) return a == b;
            for (int i = 0; i < 4; i++) if (System.Math.Abs(a[i] - b[i]) > 1e-6) return false;
            return true;
        }
        /// <summary>Whether a patch from a file can be used: four numbers on the sheet for each side it has.</summary>
        public bool IsUsable()
        {
            foreach (var r in new[] { Top, Under })
            {
                if (r == null) continue;
                if (r.Length != 4) return false;
                foreach (var v in r) if (double.IsNaN(v) || v < 0 || v > 1) return false;
            }
            return Top != null || Under != null;
        }
        /// <summary>The place on the sheet of a point <paramref name="t"/> along the span and <paramref name="f"/> back from the front edge; null on a side without paint.</summary>
        public (double u, double v)? At(double t, double f, bool top)
        {
            var r = top ? Top : Under;
            return r == null ? ((double, double)?)null : (r[0] + (r[2] - r[0]) * t, r[1] + (r[3] - r[1]) * f);
        }
    }

    /// <summary>A control surface, flap or slat attached to a wing panel's edge.</summary>
    public sealed class SurfaceDef
    {
        public int? SourcePartId { get; set; }
        /// <summary>aileron, elevator, rudder, flap, elevon, ruddervator, flaperon, airbrake, slat, split-rudder (yaw by drag: splits
        /// open on one side; flying wings), fixed, other.</summary>
        public string Role { get; set; } = "fixed";
        /// <summary>"trailing" or "leading".</summary>
        public string Edge { get; set; } = "trailing";
        public double[] RootLeading { get; set; } = new double[3];
        public double[] RootTrailing { get; set; } = new double[3];
        public double[] TipLeading { get; set; } = new double[3];
        public double[] TipTrailing { get; set; } = new double[3];
        public double MinDeg { get; set; }
        public double MaxDeg { get; set; }
        public double ServoDegPerSec { get; set; } = 60;
        public List<InputLink> Inputs { get; set; } = new List<InputLink>();
        /// <summary>Palette material; null means the panel's.</summary>
        public int? Material { get; set; }
        /// <summary>The strip's places on the plane's paint sheet; null when nothing is painted on it.</summary>
        public PaintPatch? Paint { get; set; }
    }

    /// <summary>How much a control input moves something: gain is degrees at full input (sign gives direction).</summary>
    public sealed class InputLink
    {
        /// <summary>pitch, roll, yaw, flaps, brake, throttle, gear, or "axisN" for inputs not mapped yet.</summary>
        public string Axis { get; set; } = "";
        public double Gain { get; set; }
    }

    /// <summary>A fuselage or body piece. Its mesh is stored in meshes.json (index <see cref="MeshIndex"/>).</summary>
    public sealed class FuselageBody
    {
        public string Name { get; set; } = "";
        public int? SourcePartId { get; set; }
        public int MeshIndex { get; set; }
        public double[] BoundsMin { get; set; } = new double[3];
        public double[] BoundsMax { get; set; } = new double[3];
        /// <summary>Largest cross-section area seen front-on (m^2), used for drag.</summary>
        public double FrontalArea { get; set; }
        public double WettedArea { get; set; }
        /// <summary>Flyout's skin thickness (m), used for mass estimates.</summary>
        public double SkinThickness { get; set; }
    }

    public sealed class EngineDef
    {
        public int? SourcePartId { get; set; }
        /// <summary>turbofan, turbojet, ramjet (its thrust is the most it gives, near Mach 2.5; none standing still), piston-prop, turboprop, electric-prop, rotor, unknown.</summary>
        public string Type { get; set; } = "unknown";
        public string? Title { get; set; }
        public double[] Position { get; set; } = new double[3];
        /// <summary>Direction the engine pushes the plane (unit vector).</summary>
        public double[] ThrustDirection { get; set; } = new double[] { 0, 0, 1 };
        public double DiameterM { get; set; }
        /// <summary>Sea-level static thrust without afterburner (N). Estimated from the Flyout engine data.</summary>
        public double MaxThrustN { get; set; }
        /// <summary>With afterburner (N); 0 when there is none.</summary>
        public double AfterburnerThrustN { get; set; }
        public double? PowerKw { get; set; }
        public double? PropDiameterM { get; set; }
        /// <summary>Jets: how far the nozzle turns with the stick (degrees, 0 = fixed); null leaves the stock plane's.</summary>
        public double? VectoringDeg { get; set; }
        /// <summary>The nozzle turns sideways too (with the rudder).</summary>
        public bool? VectoringYaw { get; set; }
        /// <summary>
        /// Jets: its nozzles swing down to hover and take off short (<see cref="AircraftDesign.HoverNozzles"/>). Propellers: they tilt up to
        /// hover (<see cref="Physics.TiltRotors"/>). Null: they don't.
        /// </summary>
        public bool? Hover { get; set; }
        /// <summary>A tilting propeller: a point on the line it turns about (the line runs across the plane).</summary>
        public double[]? TiltPivot { get; set; }
        public bool ShouldSerializeTiltPivot() => TiltPivot != null;
        /// <summary>True when the thrust numbers are estimates (always, for converted planes).</summary>
        public bool Estimated { get; set; } = true;
    }

    /// <summary>
    /// A rotor. Main rotors lift and steer a helicopter (the game's own blade-by-blade rotor physics flies them); a tail
    /// rotor, a ducted fan (fenestron) or a NOTAR outlet pushes sideways to cancel the main rotor's torque. Two main rotors
    /// turning opposite ways (coaxial or tandem) cancel each other's torque instead.
    /// </summary>
    public sealed class RotorDef
    {
        public const string Main = "main";
        public const string Tail = "tail";
        public const string Fan = "fan";
        public const string Notar = "notar";
        public static readonly string[] Roles = { Main, Tail, Fan, Notar };

        public string Role { get; set; } = Main;
        public string? Title { get; set; }
        /// <summary>The hub (m). For a NOTAR outlet, where its sideways push comes out.</summary>
        public double[] Position { get; set; } = new double[3];
        /// <summary>The way it pushes, unit vector: up for a main rotor (tilt it a few degrees forward if you like), sideways
        /// for a tail rotor.</summary>
        public double[] Axis { get; set; } = new double[] { 0, 1, 0 };
        /// <summary>Blade tip radius (m); a ducted fan's or NOTAR outlet's radius.</summary>
        public double RadiusM { get; set; } = 7;
        public int Blades { get; set; } = 4;
        /// <summary>Blade chord, its width from leading to trailing edge (m).</summary>
        public double ChordM { get; set; } = 0.5;
        /// <summary>Rotor speed in normal flight (revolutions a minute).</summary>
        public double Rpm { get; set; } = 300;
        /// <summary>"ccw" or "cw", seen looking against the axis (from above, for a main rotor). Most western helicopters'
        /// main rotors turn counter-clockwise from above.</summary>
        public string Direction { get; set; } = "ccw";
        /// <summary>Blade pitch range the collective covers (degrees).</summary>
        public double CollectiveMinDeg { get; set; }
        public double CollectiveMaxDeg { get; set; } = 14;
        /// <summary>How far the cyclic tilts the blades (degrees).</summary>
        public double CyclicDeg { get; set; } = 10;
    }

    public sealed class GearDef
    {
        public int? SourcePartId { get; set; }
        /// <summary>Where the strut is mounted (aircraft space).</summary>
        public double[] Position { get; set; } = new double[3];
        public double StrutLength { get; set; }
        public double Travel { get; set; }
        public double WheelRadius { get; set; }
        public bool Steerable { get; set; }
        public bool Brakes { get; set; }
        public bool Retractable { get; set; } = true;
        /// <summary>A helicopter skid instead of a wheel: Position is the skid's middle, StrutLength the height of its legs,
        /// WheelRadius the tube's radius and SkidLengthM its length. Saved only for skids.</summary>
        public bool Skid { get; set; }
        public double SkidLengthM { get; set; }
        public bool ShouldSerializeSkid() => Skid;
        public bool ShouldSerializeSkidLengthM() => Skid;
    }

    public sealed class HardpointDef
    {
        public int? SourcePartId { get; set; }
        public double[] Position { get; set; } = new double[3];
        public double[] Rotation { get; set; } = new double[] { 0, 0, 0, 1 };
        /// <summary>What hung there in the original: missile, rockets, bomb, tank, gun-pod, empty, other.</summary>
        public string OriginalPayload { get; set; } = "empty";
        /// <summary>Weapon kinds this station may carry in Nuclear Option (chosen from the original payload).</summary>
        public List<string> Allows { get; set; } = new List<string>();
        /// <summary>The plane's own weapon it is loaded with from the start (a <see cref="MunitionDef.Id"/>); null for the game's.</summary>
        public string? Carries { get; set; }
        public bool ShouldSerializeCarries() => !string.IsNullOrEmpty(Carries);
        public bool Internal { get; set; }
    }

    public sealed class GunDef
    {
        public int? SourcePartId { get; set; }
        public double[] Position { get; set; } = new double[3];
        public double[] Direction { get; set; } = new double[] { 0, 0, 1 };
        public double CaliberMm { get; set; }
        public double RoundsPerMinute { get; set; }
        public double MuzzleVelocity { get; set; }
        public int Barrels { get; set; } = 1;
        /// <summary>Hide the gun's barrel from the cockpit view in the game (it still shows from outside and fires).</summary>
        public bool HideBarrel { get; set; }
        public bool ShouldSerializeHideBarrel() => HideBarrel;
        /// <summary>One of the game's turrets (<see cref="Turrets"/>) instead of a fixed gun; null: fixed.</summary>
        public string? Turret { get; set; }
    }

    public sealed class CockpitDef
    {
        public double[] Position { get; set; } = new double[3];
        /// <summary>The pilot's eye (aircraft space); null means 0.7 m above <see cref="Position"/>.</summary>
        public double[]? Eye { get; set; }
        /// <summary>
        /// Fly from this cockpit in the game (the view moves to <see cref="Eye"/> and the plane's own interior shows). False keeps
        /// the stock plane's cockpit view. Null means yes.
        /// </summary>
        public bool? OwnView { get; set; }
        /// <summary>
        /// The body is open under the canopy: the skin round the seat is cut away and a cockpit tub (floor, walls, sill) is built in
        /// its place, see <see cref="Skin.CockpitOpening"/>. Null or false: the skin is whole (all planes before 0.2.4).
        /// </summary>
        public bool? Open { get; set; }
        public const string HudGame = "game";
        public const string HudNone = "none";
        /// <summary>The game's head-up display in this plane: "game" (null) keeps it, "none" hides it (older planes without one).</summary>
        public string? Hud { get; set; }
        /// <summary>The game's helmet display (HMD) in this plane; null means on.</summary>
        public bool? Hmd { get; set; }

        /// <summary>A stock plane's cockpit brought into this one by the mod, from the player's own game; null for none.</summary>
        public StockCockpitDef? Stock { get; set; }

        /// <summary>The size of a fitted canopy (<see cref="OpenPlane.Core.Builder.CanopyFit"/>); null for the usual one.</summary>
        public CanopyDef? Canopy { get; set; }

        /// <summary>A copy with only what counts (settings at their defaults are left out).</summary>
        public CockpitDef Clone() => new CockpitDef
        {
            Position = (double[])(Position ?? new double[3]).Clone(), Eye = Eye != null ? (double[])Eye.Clone() : null, OwnView = OwnView, Open = Open == true ? true : (bool?)null,
            Hud = Hud == HudNone ? HudNone : null, Hmd = Hmd == false ? false : (bool?)null, Stock = Stock?.Any() == true ? Stock.Clone() : null,
            Canopy = Canopy?.Clone(),
        };

        /// <summary>The eye position to use.</summary>
        public double[] EyeOrDefault() => Eye != null && Eye.Length == 3 ? Eye : new[] { Position[0], Position[1] + 0.7, Position[2] };
    }

    /// <summary>How big a fitted canopy is, measured from the pilot's eye, and how many bows stand in it.</summary>
    public sealed class CanopyDef
    {
        public double AheadM { get; set; } = 1.12;
        public double BehindM { get; set; } = 1.40;
        public double WidthM { get; set; } = 0.76;
        public double AboveM { get; set; } = 0.24;
        /// <summary>0: one piece of glass; 1: a bow behind the seat; 2: one ahead of the panel's sides too.</summary>
        public int Bows { get; set; } = 2;
        /// <summary>How wide the frame's rails and bows are, metres; null: slim tubes.</summary>
        public double? FrameM { get; set; }
        /// <summary>How wide the bows of a broad frame are, metres; null: a good half of the rails, so the pilot sees past them.</summary>
        public double? BowM { get; set; }
        public CanopyDef Clone() => (CanopyDef)MemberwiseClone();
        public CanopyDef Within() => new CanopyDef
        {
            AheadM = Clamp(AheadM, 0.6, 3), BehindM = Clamp(BehindM, 0.6, 5), WidthM = Clamp(WidthM, 0.4, 2), AboveM = Clamp(AboveM, 0.12, 0.8), Bows = Bows < 0 ? 0 : Bows > 2 ? 2 : Bows,
            FrameM = FrameM is double f && !double.IsNaN(f) ? Clamp(f, 0.02, 0.12) : (double?)null,
            BowM = BowM is double b && !double.IsNaN(b) ? Clamp(b, 0.015, 0.12) : (double?)null,
        };
        private static double Clamp(double v, double lo, double hi) => double.IsNaN(v) ? lo : v < lo ? lo : v > hi ? hi : v;
    }

    /// <summary>
    /// The cockpit of a stock plane, put where this plane's pilot sees it as that plane's pilot does: its panel with its working
    /// screen, stick, throttle and warning lights, and its head-up display's dials. The mod takes all of it from the player's
    /// own copy of the game while it runs; the plane file only says which plane, how big and where.
    /// </summary>
    public sealed class StockCockpitDef
    {
        public const double MinScale = 0.5, MaxScale = 1.6, MaxShift = 1.0;
        /// <summary>The stock plane's key, such as "Fighter1".</summary>
        public string Plane { get; set; } = "";
        /// <summary>Its size, 1 as it is in that plane (0.5 to 1.6); it grows and shrinks about the pilot's eye, so from the seat it looks the same. Null for 1.</summary>
        public double? Scale { get; set; }
        /// <summary>Metres it is moved (right, up, ahead) from where that plane's pilot has it; null for not at all.</summary>
        public double[]? Shift { get; set; }
        /// <summary>False leaves its panel, seat and stick out: only its screen's page and its head-up dials come over. Null means yes.</summary>
        public bool? Interior { get; set; }
        /// <summary>Its head-up display's dials; false keeps those of the plane underneath. Null means yes.</summary>
        public bool? Dials { get; set; }

        public bool Any() => !string.IsNullOrWhiteSpace(Plane);
        public double ScaleOrDefault() => Scale is double s && !double.IsNaN(s) && !double.IsInfinity(s) ? System.Math.Max(MinScale, System.Math.Min(MaxScale, s)) : 1;
        public double[] ShiftOrDefault()
        {
            var to = new double[3];
            for (int i = 0; Shift != null && i < 3 && i < Shift.Length; i++)
                if (!double.IsNaN(Shift[i])) to[i] = System.Math.Max(-MaxShift, System.Math.Min(MaxShift, Shift[i]));
            return to;
        }
        public StockCockpitDef Clone()
        {
            double s = ScaleOrDefault(); var by = ShiftOrDefault();
            return new StockCockpitDef { Plane = Plane.Trim(), Scale = s == 1 ? (double?)null : s, Shift = by[0] == 0 && by[1] == 0 && by[2] == 0 ? null : by, Interior = Interior == false ? false : (bool?)null, Dials = Dials == false ? false : (bool?)null };
        }
    }

    public sealed class SensorSet
    {
        /// <summary>The plane has the sensors set here. Null or false: the stock plane's (all planes before 0.2.4).</summary>
        public bool? Own { get; set; }
        /// <summary>How far the radar reaches (km, 10 to 150); null for 50, the usual fighter radar.</summary>
        public double? RadarRangeKm { get; set; }
        /// <summary>How far to each side of the nose it looks (degrees, 15 to 180); null for 60.</summary>
        public double? RadarAngleDeg { get; set; }
        /// <summary>How many flares it carries; null for as many as the stock plane.</summary>
        public int? Flares { get; set; }
        public bool Radar { get; set; }
        public bool Irst { get; set; }
        public bool TargetingPod { get; set; }
        public bool RadarWarning { get; set; }
        public bool Countermeasures { get; set; }
        public bool Jammer { get; set; }
    }

    /// <summary>Stealth fittings. The shape does most of it: see <see cref="Physics.Signature"/>.</summary>
    public sealed class StealthDef
    {
        public const string Partial = "partial", Full = "full";
        /// <summary>Radar-absorbing coating: "partial" (edges and joints), "full" (all over, with a metal film on the canopy), or null for none.</summary>
        public string? Coating { get; set; }
        /// <summary>Curved intakes that hide the engine face from radar.</summary>
        public bool HiddenIntakes { get; set; }
        /// <summary>Shielded, cooled nozzles: less than half the heat, and hardly any radar return up the nozzle.</summary>
        public bool ShieldedExhaust { get; set; }

        public bool Any() => Coating == Partial || Coating == Full || HiddenIntakes || ShieldedExhaust;
        public static double CoatingFactor(string? coating) => coating == Full ? 0.03 : coating == Partial ? 0.25 : 1;
        public static double CoatingKgPerM2(string? coating) => coating == Full ? 1.5 : coating == Partial ? 0.4 : 0;
        /// <summary>What the fittings weigh, as a share of the engines' own weight.</summary>
        public double FittingsShare() => (HiddenIntakes ? 0.08 : 0) + (ShieldedExhaust ? 0.10 : 0);
    }

    /// <summary>Fly-by-wire limits. Zero means "use the donor's value".</summary>
    /// <summary>How well the plane takes hits. It all weighs something.</summary>
    public sealed class ProtectionDef
    {
        public const string None = "none", Light = "light", Medium = "medium", Heavy = "heavy";
        /// <summary>Plate round the cockpit, engines and body: none, light, medium or heavy; null for the stock plane's.</summary>
        public string? Armor { get; set; }
        /// <summary>Fuel tanks that close bullet holes: they leak a fifth as fast and catch fire half as easily.</summary>
        public bool? SelfSealing { get; set; }
        public bool Any() => !string.IsNullOrEmpty(Armor) || SelfSealing == true;

        /// <summary>
        /// The game's piercing armour for the body parts (a round weaker than this does nothing). Its own planes: 15 on the
        /// fighters, 30 on the Medusa, 50 to 90 on the Chicane, 70 on the Brawler's body.
        /// </summary>
        public static double Pierce(string? armor) => armor == Heavy ? 70 : armor == Medium ? 45 : armor == Light ? 28 : 12;

        /// <summary>
        /// What the plate weighs on a plane of this weight without it: 70 on a plane of ten tonnes is about 1.1 tonnes, as on the
        /// ground attack planes. The first 15 points are the airframe itself.
        /// </summary>
        public static double ArmorKg(string? armor, double planeKg)
            => string.IsNullOrEmpty(armor) || !(planeKg > 0) ? 0 : System.Math.Max(0, Pierce(armor) - 15) * 0.043 * System.Math.Pow(planeKg, 2.0 / 3);
    }

    /// <summary>What the plane costs in the game's missions; what isn't set is worked out (see <see cref="Physics.GameEstimates.PriceM"/>).</summary>
    public sealed class GameDef
    {
        /// <summary>Price in millions, as the game counts it (its planes go from 11.5 to 390).</summary>
        public double? PriceM { get; set; }
        /// <summary>The rank a player needs to fly it, 0 to 6.</summary>
        public int? Rank { get; set; }
        public bool Any() => PriceM.HasValue || Rank.HasValue;
    }

    public sealed class HandlingDef
    {
        public double GLimit { get; set; }
        public double AoaLimitDeg { get; set; }
        public double[]? FlyoutGain { get; set; }
        public double[]? FlyoutRateDamp { get; set; }
    }

    /// <summary>Mass. Flyout does not store totals, so converted planes leave these at 0 and the mod estimates them.</summary>
    public sealed class MassDef
    {
        public double EmptyKg { get; set; }
        public double FuelKg { get; set; }
        /// <summary>Centre of mass override (aircraft space); null means work it out.</summary>
        public double[]? CenterOfMass { get; set; }
    }

    public sealed class PaintDef
    {
        /// <summary>Base colour as [r, g, b, a] in 0..1.</summary>
        public double[] BaseColor { get; set; } = new double[] { 0.6, 0.62, 0.64, 1 };
        public double Metallic { get; set; }
        public double Smoothness { get; set; } = 0.3;
        /// <summary>Use the stock plane's livery (and Workshop liveries) instead of the plane's own colours.</summary>
        public bool StockLivery { get; set; }
        public bool ShouldSerializeStockLivery() => StockLivery;
        /// <summary>The detail drawn over the paint: "smooth", "panels" (panel lines and hatches), "riveted" (riveted metal
        /// sheet) or "stealth" (few, large panels); null for the usual <see cref="DesignMaterials.DefaultSkin"/>.</summary>
        public string? Skin { get; set; }
        /// <summary>0 factory new, 1 in service, 2 worn; null for in service.</summary>
        public int? Wear { get; set; }
    }

    public sealed class DesignStatsResult
    {
        public double SpanM { get; set; }
        public double LengthM { get; set; }
        public double HeightM { get; set; }
        /// <summary>Area of roughly horizontal lifting panels, including their control surfaces (m^2).</summary>
        public double WingAreaM2 { get; set; }
        /// <summary>Area of roughly vertical panels (fins), including rudders (m^2).</summary>
        public double FinAreaM2 { get; set; }
        public double TotalStaticThrustN { get; set; }
        public double[] BoundsMin { get; set; } = new double[3];
        public double[] BoundsMax { get; set; } = new double[3];
    }

    /// <summary>A triangle mesh in aircraft space. Saved in meshes.json.</summary>
    public sealed class MeshData
    {
        public string Name { get; set; } = "";
        /// <summary>x, y, z for each vertex.</summary>
        public float[] Vertices { get; set; } = new float[0];
        /// <summary>Three vertex indices per triangle, wound so normals point outwards.</summary>
        public int[] Triangles { get; set; } = new int[0];
        /// <summary>A material slot per triangle: an index into <see cref="Materials"/>. Without that table, 0 is the paint and any other slot glass.</summary>
        public int[] TriangleMaterials { get; set; } = new int[0];
        /// <summary>Palette material (index into <see cref="AircraftDesign.Materials"/>) for each slot; null for older files.</summary>
        public int[]? Materials { get; set; }
        /// <summary>"interior" for cockpit interior pieces (seen from inside the cockpit), null for the outside of the plane.</summary>
        public string? Role { get; set; }
        /// <summary>Where each vertex lies on the plane's paint sheet (two numbers each, 0..1, up from the bottom left; below 0 where nothing is painted); null for meshes without paint.</summary>
        public float[]? Uvs { get; set; }
        public bool ShouldSerializeUvs() => Uvs != null;
        /// <summary>How it moves in flight; null for a piece that sits still.</summary>
        public MotionDef? Motion { get; set; }
        public bool ShouldSerializeMotion() => Motion != null;
        public const string Interior = "interior";
        /// <summary>A jump jet's nozzle, which swings down (<see cref="HoverNozzleDef.MeshIndex"/>).</summary>
        public const string Hover = "hover";
    }

    /// <summary>One of a jump jet's nozzles.</summary>
    public sealed class HoverNozzleDef
    {
        /// <summary>Where it swivels (m).</summary>
        public double[] Position { get; set; } = new double[3];
        public double RadiusM { get; set; }
        /// <summary>Its part of the hovering engines' thrust (0..1, all nozzles together 1).</summary>
        public double Share { get; set; }
        /// <summary>One of the pair on the body's sides, in front of the balance point.</summary>
        public bool Front { get; set; }
        public int MeshIndex { get; set; } = -1;
    }
}
