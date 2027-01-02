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
        public BayDoorsDef? BayDoors { get; set; }
        public bool ShouldSerializeBayDoors() => BayDoors != null && BayDoors.Any();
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
        /// <summary>Fuel tanks the player placed; empty when the fuel sits where the app puts it (in the wings).</summary>
        public List<FuelTankDef> Tanks { get; set; } = new List<FuelTankDef>();
        public bool ShouldSerializeTanks() => Tanks != null && Tanks.Count > 0;
        public bool ShouldSerializeMunitions() => Munitions != null && Munitions.Count > 0;
        /// <summary>Pictures on the skin (roundels, numbers, nose art); their images are in the .oplane's decals folder.</summary>
        public List<DecalDef> Decals { get; set; } = new List<DecalDef>();
        public bool ShouldSerializeDecals() => Decals != null && Decals.Count > 0;
        /// <summary>One picture with everything painted on the bodies, laid on them by their meshes' <see cref="MeshData.Uvs"/>. Kept with the decals' pictures; null when nothing is painted.</summary>
        public string? PaintSheet { get; set; }
        /// <summary>
        /// A second picture laid like <see cref="PaintSheet"/>, or null: red and green are the skin's bumps (a normal map's x and y, green up), blue its shine
        /// (128 the paint's own, up to 255 bare metal, down to 0 dull with soot and dirt).
        /// </summary>
        public string? PaintRelief { get; set; }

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
        /// <summary>The g its wing takes before it breaks off; null for the usual joints, which no pull breaks.</summary>
        public double? HoldsG { get; set; }
        public bool ShouldSerializeHoldsG() => HoldsG.HasValue;
        /// <summary>For a stretch between two points of a wing: the mean chord of that whole wing, in metres. Every stretch lifts a
        /// quarter of it ahead of its own middle, so a point that changes nothing leaves the lift where it was. Null for a wing in one piece.</summary>
        public double? WholeChordM { get; set; }
        public bool ShouldSerializeWholeChordM() => WholeChordM.HasValue;
        /// <summary>The builder's name for the wing it belongs to, and its side (1 right, -1 left, 0 a wing that is there once); not in the file.</summary>
        [Newtonsoft.Json.JsonIgnore] public string? ItemId { get; set; }
        [Newtonsoft.Json.JsonIgnore] public int Side { get; set; }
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
        /// <summary>The builder's name for it while the plane is made (<c>SurfaceSpec.Id</c>); not in the file.</summary>
        [Newtonsoft.Json.JsonIgnore] public string? ItemId { get; set; }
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
        /// <summary>Jets made in the engine builder: what they are made from; null for all others.</summary>
        public Engines.JetDesign? Design { get; set; }
        private Engines.JetDesign? _tableOf;
        private Engines.JetEngine? _made;
        /// <summary>The engine its design makes (worked out once); null for engines without one.</summary>
        internal Engines.JetEngine? Made()
        {
            if (Design == null || Type == Physics.EngineCurves.Ramjet || Type == Physics.EngineCurves.Rocket || PowerKw > 0) return null;
            if (!ReferenceEquals(_tableOf, Design)) { _made = Engines.JetEngine.For(Design); _tableOf = Design; }
            return _made;
        }
        /// <summary>Propeller engines made in the engine builder: what they are made from; null for all others.</summary>
        public Engines.PropDesign? PropDesign { get; set; }
        /// <summary>The propeller engine its design makes; null for engines without one.</summary>
        internal Engines.PropEngine? MadeProp()
        {
            if (PropDesign == null || !(PowerKw > 0) || !(Type ?? "").EndsWith("prop", System.StringComparison.Ordinal)) return null;
            if (!ReferenceEquals(_propOf, PropDesign)) { _madeProp = Engines.PropEngine.For(PropDesign); _propOf = PropDesign; }
            return _madeProp!.PowerKw > 0 ? _madeProp : null;
        }
        private Engines.PropDesign? _propOf;
        private Engines.PropEngine? _madeProp;
        /// <summary>Ramjets and rockets made in the engine builder: what they are made from; null for all others.</summary>
        public Engines.RamDesign? RamDesign { get; set; }
        public Engines.RocketDesign? RocketDesign { get; set; }
        internal Engines.RamEngine? MadeRam()
        {
            if (RamDesign == null || Type != Physics.EngineCurves.Ramjet) return null;
            if (!ReferenceEquals(_ramOf, RamDesign)) { _madeRam = new Engines.RamEngine(RamDesign); _ramOf = RamDesign; }
            return _madeRam!.BestN > 0 ? _madeRam : null;
        }
        internal Engines.RocketEngine? MadeRocket()
        {
            if (RocketDesign == null || Type != Physics.EngineCurves.Rocket) return null;
            if (!ReferenceEquals(_rocketOf, RocketDesign)) { _madeRocket = new Engines.RocketEngine(RocketDesign); _rocketOf = RocketDesign; }
            return _madeRocket!.ThrustN(0) > 0 ? _madeRocket : null;
        }
        private Engines.RamDesign? _ramOf;
        private Engines.RamEngine? _madeRam;
        private Engines.RocketDesign? _rocketOf;
        private Engines.RocketEngine? _madeRocket;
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
    /// turning opposite ways (coaxial, tandem or side by side), or more of them, cancel each other's torque instead.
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
        /// <summary>How its head and blades look; null: what fits the rotor.</summary>
        public RotorLook? Look { get; set; }
        public bool ShouldSerializeLook() => Look != null;
    }

    /// <summary>How a rotor's head and blades look (<see cref="Builder.RotorMesh"/>). It changes nothing about how the rotor flies.</summary>
    public sealed class RotorLook
    {
        public const string Auto = "auto", Hinged = "hinged", Plates = "plates", Seesaw = "seesaw", Cap = "cap", None = "none";
        public const string Square = "square", Swept = "swept", Rounded = "rounded", Wide = "wide";

        /// <summary>auto, hinged (arms with hinges, dampers and links), plates (two star-shaped plates), seesaw (two blades on one bar) or cap (under a smooth cover).</summary>
        public string Head { get; set; } = Auto;
        /// <summary>auto: a tall mast gets a fairing in the plane's paint; none: it stands bare.</summary>
        public string Fairing { get; set; } = Auto;
        /// <summary>Where the blades begin (% of the radius).</summary>
        public double RootCutPct { get; set; } = 18;
        /// <summary>A blade's width at its tip (% of its chord).</summary>
        public double TipChordPct { get; set; } = 100;
        /// <summary>The blades' ends: square, swept, rounded or wide (a paddle).</summary>
        public string Tip { get; set; } = Swept;
        /// <summary>How far the resting blades hang (degrees from the hub to the tip).</summary>
        public double DroopDeg { get; set; } = 3;
        /// <summary>The blades turned by this many degrees at rest. Two rotors whose discs overlap are set half a blade's gap apart.</summary>
        public double StartDeg { get; set; }
        /// <summary>Colours (red, green, blue, 0 to 1); null: nearly black blades, no painted tips.</summary>
        public double[]? BladeColor { get; set; }
        public double[]? TipColor { get; set; }
    }

    public sealed class GearDef
    {
        public int? SourcePartId { get; set; }
        /// <summary>Where the strut is mounted (aircraft space).</summary>
        public double[] Position { get; set; } = new double[3];
        public double StrutLength { get; set; }
        public double Travel { get; set; }
        public double WheelRadius { get; set; }
        /// <summary>How much nearer to the plane's middle the leg's top sits than its wheel (m); saved only when it leans.</summary>
        public double LegInM { get; set; }
        public bool ShouldSerializeLegInM() => LegInM != 0;
        /// <summary>How many wheels the leg stands on (1, 2, 4 or 6); 0: not said. How it looks outside the game: in the game the legs are the stock plane's.</summary>
        public int Wheels { get; set; }
        public bool ShouldSerializeWheels() => Wheels > 0;
        /// <summary>Where a leg's wheels stand about its foot: how far to the side and how far ahead (m), and how wide a tyre is. One pair for each axle.</summary>
        public static (double Side, double[] Axles, double Width) WheelPlaces(int wheels, double radius)
            => wheels >= 6 ? (radius * 0.52, new[] { radius * 2.16, 0, -radius * 2.16 }, radius * 0.62) : wheels >= 4 ? (radius * 0.52, new[] { radius * 1.1, -radius * 1.1 }, radius * 0.62)
                : wheels >= 2 ? (radius * 0.42, new[] { 0.0 }, radius * 0.5) : (0, new[] { 0.0 }, radius * 0.62);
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

        /// <summary>A second seat behind the first, as in a trainer; null for one seat.</summary>
        public RearSeatDef? RearSeat { get; set; }

        /// <summary>The eye of whoever sits behind the pilot; null with one seat.</summary>
        public double[]? RearEye()
        {
            if (RearSeat == null) return null;
            var e = EyeOrDefault(); var r = RearSeat.Within();
            return new[] { e[0], e[1] + r.UpM, e[2] - r.BehindM };
        }

        /// <summary>A copy with only what counts (settings at their defaults are left out).</summary>
        public CockpitDef Clone() => new CockpitDef
        {
            Position = (double[])(Position ?? new double[3]).Clone(), Eye = Eye != null ? (double[])Eye.Clone() : null, OwnView = OwnView, Open = Open == true ? true : (bool?)null,
            Hud = Hud == HudNone ? HudNone : null, Hmd = Hmd == false ? false : (bool?)null, Stock = Stock?.Any() == true ? Stock.Clone() : null,
            Canopy = Canopy?.Clone(), RearSeat = RearSeat?.Within(),
        };

        /// <summary>The eye position to use.</summary>
        public double[] EyeOrDefault() => Eye != null && Eye.Length == 3 ? Eye : new[] { Position[0], Position[1] + 0.7, Position[2] };
    }

    /// <summary>The place of the second seat, measured from the pilot's eye to the eye behind it.</summary>
    public sealed class RearSeatDef
    {
        /// <summary>How far behind: nearer than this the second panel would stand in the front seat.</summary>
        public const double Nearest = 1.35, Furthest = 2.4;
        public double BehindM { get; set; } = 1.4;
        /// <summary>How much higher the one behind sits, to see over the one in front.</summary>
        public double UpM { get; set; } = 0.2;
        public RearSeatDef Within() => new RearSeatDef { BehindM = Clamp(BehindM, Nearest, Furthest, 1.4), UpM = Clamp(UpM, 0, 0.5, 0.2) };
        private static double Clamp(double v, double lo, double hi, double usual) => double.IsNaN(v) ? usual : System.Math.Max(lo, System.Math.Min(hi, v));
    }

    /// <summary>How big a fitted canopy is, measured from the pilot's eye, and how many bows stand in it.</summary>
    public sealed class CanopyDef
    {
        public double AheadM { get; set; } = 1.12;
        public double BehindM { get; set; } = 1.40;
        public double WidthM { get; set; } = 0.76;
        public double AboveM { get; set; } = 0.24;
        /// <summary>0: one piece of glass; 1: a bow behind the seat (with two seats: between them); 2: one ahead of the panel's sides too; 3: with two seats, one behind the second.</summary>
        public int Bows { get; set; } = 2;
        /// <summary>How wide the frame's rails and bows are, metres; null: slim tubes.</summary>
        public double? FrameM { get; set; }
        /// <summary>How wide the bows of a broad frame are, metres; null: a good half of the rails, so the pilot sees past them.</summary>
        public double? BowM { get; set; }
        /// <summary>How wide the middle mirror on a broad frame is, metres, the two beside it in proportion; 0: no mirrors; null: 0.16.</summary>
        public double? MirrorM { get; set; }
        /// <summary>How long the solid fairing behind the glass is, metres: the glass ends at a frame, and the plane's own paint runs on from there. Null: glass to the very end.</summary>
        public double? TailM { get; set; }
        public CanopyDef Clone() => (CanopyDef)MemberwiseClone();
        public CanopyDef Within() => new CanopyDef
        {
            AheadM = Clamp(AheadM, 0.6, 3), BehindM = Clamp(BehindM, 0.6, 5), WidthM = Clamp(WidthM, 0.4, 2), AboveM = Clamp(AboveM, 0.12, 0.8), Bows = Bows < 0 ? 0 : Bows > 3 ? 3 : Bows,
            FrameM = FrameM is double f && !double.IsNaN(f) ? Clamp(f, 0.02, 0.12) : (double?)null,
            BowM = BowM is double b && !double.IsNaN(b) ? Clamp(b, 0.015, 0.12) : (double?)null,
            MirrorM = MirrorM is double w && !double.IsNaN(w) ? w < 0.05 ? 0 : Clamp(w, 0.06, 0.24) : (double?)null,
            TailM = TailM is double t && t > 0.05 ? Clamp(t, 0.1, Clamp(BehindM, 0.6, 5) * 0.7) : (double?)null,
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

    /// <summary>How the weapon bays look: how their doors end at the front and back, and the colour inside. One for the whole plane.</summary>
    public sealed class BayDoorsDef
    {
        public const string Straight = "straight", Pointed = "pointed", Saw = "saw";
        public string Ends { get; set; } = Straight;
        /// <summary>How deep the point or the teeth are (m), and how many teeth over the width of both doors.</summary>
        public double DeepM { get; set; } = 0.15;
        public int Teeth { get; set; } = 4;
        /// <summary>Red, green, blue (0 to 1) of the bay's walls and the doors' inner faces; null: nearly white, as in the stock planes.</summary>
        public double[]? Color { get; set; }
        public bool ShouldSerializeDeepM() => TeethOf() > 0;
        public bool ShouldSerializeTeeth() => Ends == Saw;
        public bool Any() => TeethOf() > 0 || Color != null && Color.Length >= 3;
        /// <summary>The points each end really has: 0 when it is straight.</summary>
        public int TeethOf() => Ends == Pointed ? 1 : Ends == Saw ? System.Math.Max(2, System.Math.Min(8, Teeth)) : 0;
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
        /// <summary>Plate of their own for the cockpit, the engines and the wings; null for what <see cref="Armor"/> gives them.</summary>
        public string? Cockpit { get; set; }
        public string? Engines { get; set; }
        public string? Wings { get; set; }
        public bool ShouldSerializeCockpit() => !string.IsNullOrEmpty(Cockpit);
        public bool ShouldSerializeEngines() => !string.IsNullOrEmpty(Engines);
        public bool ShouldSerializeWings() => !string.IsNullOrEmpty(Wings);
        public bool Any() => AnyPlate() || SelfSealing == true;
        public bool AnyPlate() => !string.IsNullOrEmpty(Armor) || ShouldSerializeCockpit() || ShouldSerializeEngines() || ShouldSerializeWings();

        /// <summary>The game's armour number for one area, or null where it stays the stock plane's. The wings get half of the plane's plate, or all of their own.</summary>
        public double? At(string area)
        {
            string? own = area == nameof(Cockpit) ? Cockpit : area == nameof(Engines) ? Engines : area == nameof(Wings) ? Wings : null;
            if (!string.IsNullOrEmpty(own)) return Pierce(own);
            return string.IsNullOrEmpty(Armor) ? (double?)null : area == nameof(Wings) ? 12 + 0.5 * (Pierce(Armor) - 12) : Pierce(Armor);
        }

        /// <summary>What all the plate weighs: a cockpit tub is a sixth of plating the whole plane, the engines a quarter, the wings (at their half) a fifth.</summary>
        public double PlateKg(double planeKg)
        {
            double whole = ArmorKg(Armor, planeKg);
            if (!ShouldSerializeCockpit() && !ShouldSerializeEngines() && !ShouldSerializeWings()) return whole;
            double Part(string? own, double share, double more = 1) => share * (string.IsNullOrEmpty(own) ? whole : more * ArmorKg(own, planeKg));
            return Part(Cockpit, 1 / 6.0) + Part(Engines, 0.25) + Part(Wings, 0.2, 2) + (1 - 1 / 6.0 - 0.45) * whole;
        }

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
        /// <summary>The fastest it rolls, stick all the way over (degrees a second); null for what suits a plane of its g limit.</summary>
        public double? RollRateDps { get; set; }
        /// <summary>How quickly the nose, the roll and the rudder answer: 1 as usual, 2 twice as quick (0.4 to 2.5).</summary>
        public double? PitchAnswer { get; set; }
        public double? RollAnswer { get; set; }
        public double? YawAnswer { get; set; }
        /// <summary>Spreads the stick's movements over this many seconds (0 to 1).</summary>
        public double? StickSmoothingS { get; set; }
        /// <summary>The flight computer's share in moving the nose: 1 (or null) it flies, 0 the stick moves the surfaces itself.</summary>
        public double? Computer { get; set; }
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
        /// <summary>Where each vertex lies on its material's own pictures (two numbers each, up from the bottom left; past 0..1 the picture repeats); null for meshes without.</summary>
        public float[]? PictureUvs { get; set; }
        public bool ShouldSerializePictureUvs() => PictureUvs != null;
        /// <summary>Farther than this from the picture's corner a place on it can't be right.</summary>
        public const float MaxPictureUv = 10000;
        /// <summary>Whether <see cref="PictureUvs"/> is there and whole.</summary>
        public bool HasPictureUvs() => PictureUvs != null && PictureUvs.Length == Vertices.Length / 3 * 2;
        /// <summary>How it moves in flight; null for a piece that sits still.</summary>
        public MotionDef? Motion { get; set; }
        public bool ShouldSerializeMotion() => Motion != null;
        public const string Interior = "interior";
        /// <summary>A model that is the look of a wing, a control surface or a landing gear leg (<see cref="Covers"/>).</summary>
        public const string Cover = "cover";
        /// <summary>Which part it is the look of; only with the role "cover".</summary>
        public CoverDef? Covers { get; set; }
        public bool ShouldSerializeCovers() => Covers != null;
        /// <summary>Whether it is part of the body the air flows around: not the cockpit's inside, and not the look of a part that is counted itself.</summary>
        public bool IsBody() => Role != Interior && Role != Cover;
        /// <summary>A jump jet's nozzle, which swings down (<see cref="HoverNozzleDef.MeshIndex"/>).</summary>
        public const string Hover = "hover";

        /// <summary>
        /// The same mesh, smaller in a file: corners in the same place (on the plane, on the paint sheet and on a picture) are one, and places are whole tenths of a
        /// millimetre (hundredths for the cockpit's small parts). The triangles and their order stay. The game works out the shading from where corners are, so it looks the same.
        /// </summary>
        public MeshData Packed()
        {
            int n = Vertices.Length / 3; if (Triangles.Length == 0 || Uvs != null && Uvs.Length != n * 2 || PictureUvs != null && PictureUvs.Length != n * 2) return this;
            double fine = Role == Interior ? 1e5 : 1e4;
            float P(float v) => (float)(System.Math.Round(v * fine) / fine + 0.0); float S(float v) => (float)(System.Math.Round(v * 1e5) / 1e5 + 0.0);
            var known = new Dictionary<(float, float, float, float, float, float, float), int>(); var tri = new int[Triangles.Length];
            var v3 = new List<float>(); var uv = Uvs == null ? null : new List<float>(); var on = PictureUvs == null ? null : new List<float>();
            for (int i = 0; i < tri.Length; i++)
            {
                int c = Triangles[i]; var k = (P(Vertices[c * 3]), P(Vertices[c * 3 + 1]), P(Vertices[c * 3 + 2]), Uvs == null ? 0 : S(Uvs[c * 2]), Uvs == null ? 0 : S(Uvs[c * 2 + 1]), PictureUvs == null ? 0 : S(PictureUvs[c * 2]), PictureUvs == null ? 0 : S(PictureUvs[c * 2 + 1]));
                if (!known.TryGetValue(k, out int at))
                {
                    known[k] = at = known.Count; v3.Add(k.Item1); v3.Add(k.Item2); v3.Add(k.Item3);
                    uv?.Add(k.Item4); uv?.Add(k.Item5); on?.Add(k.Item6); on?.Add(k.Item7);
                }
                tri[i] = at;
            }
            var m = (MeshData)MemberwiseClone(); m.Vertices = v3.ToArray(); m.Triangles = tri; m.Uvs = uv?.ToArray(); m.PictureUvs = on?.ToArray();
            return m;
        }
    }

    /// <summary>
    /// The part a mesh is the look of, by its place in the design's list: a wing panel (all of it that doesn't move, or one of its
    /// control surfaces) or a landing gear leg. The game draws the mesh there instead of the part's own skin.
    /// </summary>
    public sealed class CoverDef
    {
        public int? Wing { get; set; }
        /// <summary>The panel's control surface; null for the panel itself and its fixed strips.</summary>
        public int? Surface { get; set; }
        public int? Gear { get; set; }

        /// <summary>The wing pieces that are drawn by a model: (panel, control surface), -1 for the panel with its fixed strips.</summary>
        public static HashSet<(int wing, int surface)> Worn(IEnumerable<MeshData> meshes)
            => new HashSet<(int, int)>(meshes.Where(m => m.Role == MeshData.Cover && m.Covers?.Wing != null).Select(m => (m.Covers!.Wing!.Value, m.Covers.Surface ?? -1)));

        /// <summary>Whether a wing's strip is drawn by a model: a moving one by its own piece, a fixed one with the panel.</summary>
        public static bool Wears(HashSet<(int wing, int surface)> worn, WingPanel w, int wing, int surface)
        {
            var s = w.Surfaces[surface];
            bool moves = !(w.Inputs != null && w.Inputs.Count > 0) && s.Role != "fixed" && s.Inputs != null && s.Inputs.Count > 0;
            return worn.Contains((wing, moves ? surface : -1));
        }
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
