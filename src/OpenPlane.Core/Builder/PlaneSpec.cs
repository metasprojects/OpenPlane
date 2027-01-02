using System.Collections.Generic;
using OpenPlane.Core.Design;

namespace OpenPlane.Core.Builder
{
    // The builder's own description of a plane: the numbers a player edits (wing span, chords, fuselage rings, ...).
    // DesignGenerator turns it into an AircraftDesign plus meshes. It is saved as builder.json inside the .oplane file
    // so the plane reopens with the same editable parts; the game only reads aircraft.json and meshes.json.
    // Units and axes are the same as the design: metres, degrees, Unity axes (x right, y up, z forward).

    /// <summary>An editable plane. Saved as builder.json inside a .oplane file.</summary>
    public sealed class PlaneSpec
    {
        public const string CurrentFormat = "openplane-builder/2";
        public const string FormatV1 = "openplane-builder/1";

        public string Format { get; set; } = CurrentFormat;
        /// <summary>The plane's stable id (aircraft.json "id"), kept across saves; new for copies. Null until first saved.</summary>
        public string? Id { get; set; }
        public string Name { get; set; } = "Untitled plane";
        public string Author { get; set; } = "";
        public string? Description { get; set; }
        public DesignOrigin? Origin { get; set; }

        /// <summary>"auto" (picked from the plane's engines and size) or a stock Nuclear Option aircraft key.</summary>
        public string Donor { get; set; } = DonorPicker.Auto;

        public List<FuselageSpec> Fuselages { get; set; } = new List<FuselageSpec>();
        public List<WingSpec> Wings { get; set; } = new List<WingSpec>();
        public List<EngineSpec> Engines { get; set; } = new List<EngineSpec>();
        public List<GearSpec> Gear { get; set; } = new List<GearSpec>();
        public List<HardpointSpec> Hardpoints { get; set; } = new List<HardpointSpec>();
        public List<GunSpec> Guns { get; set; } = new List<GunSpec>();
        /// <summary>Free-form body parts (canopies, intakes, pods, fairings). Saved as fuselage meshes, so they count as body.</summary>
        public List<ShapeSpec> Shapes { get; set; } = new List<ShapeSpec>();
        /// <summary>A helicopter's rotors (see <see cref="RotorSpec"/>). Left out of the file while empty.</summary>
        public List<RotorSpec> Rotors { get; set; } = new List<RotorSpec>();
        public bool ShouldSerializeRotors() => Rotors != null && Rotors.Count > 0;
        /// <summary>Blueprint pictures shown behind the plane in the builder. Builder-only; the game never sees them.</summary>
        public List<ReferenceImageSpec> References { get; set; } = new List<ReferenceImageSpec>();
        /// <summary>What the builder's view hides or locks. Viewport-only; never changes the design.</summary>
        public EditorState Editor { get; set; } = new EditorState();
        public CockpitDef? Cockpit { get; set; }
        public SensorSet Sensors { get; set; } = new SensorSet();
        public StealthDef? Stealth { get; set; }
        public BayDoorsDef? BayDoors { get; set; }
        public bool ShouldSerializeBayDoors() => BayDoors != null && BayDoors.Any();
        public bool ShouldSerializeStealth() => Stealth != null && Stealth.Any();
        public ProtectionDef? Protection { get; set; }
        public bool ShouldSerializeProtection() => Protection != null && Protection.Any();
        public GameDef? Game { get; set; }
        public bool ShouldSerializeGame() => Game != null && Game.Any();
        public HandlingDef Handling { get; set; } = new HandlingDef();
        public MassDef Mass { get; set; } = new MassDef();
        public PaintDef Paint { get; set; } = new PaintDef();
        public LoadoutDef? Loadout { get; set; }
        public bool ShouldSerializeLoadout() => Loadout != null && Loadout.HasRules();
        /// <summary>The plane's own missiles and bombs; a hardpoint carries one by its id.</summary>
        public List<MunitionDef> Munitions { get; set; } = new List<MunitionDef>();
        /// <summary>Fuel tanks placed by hand; none when the app puts the fuel into the wings.</summary>
        public List<TankSpec> Tanks { get; set; } = new List<TankSpec>();
        public bool ShouldSerializeTanks() => Tanks != null && Tanks.Count > 0;
        public bool ShouldSerializeMunitions() => Munitions != null && Munitions.Count > 0;
        public List<DecalSpec> Decals { get; set; } = new List<DecalSpec>();
        public bool ShouldSerializeDecals() => Decals != null && Decals.Count > 0;
        /// <summary>Windows and holes, cut out of the bodies' skin.</summary>
        public List<OpeningSpec> Openings { get; set; } = new List<OpeningSpec>();
        public bool ShouldSerializeOpenings() => Openings != null && Openings.Count > 0;
        /// <summary>The picture with what was painted on the bodies (<see cref="AircraftDesign.PaintSheet"/>).</summary>
        public string? PaintSheet { get; set; }
        /// <summary>The bumps and the shine of the paint (<see cref="AircraftDesign.PaintRelief"/>).</summary>
        public string? PaintRelief { get; set; }
        /// <summary>What the paint sheet was put together from, the lowest first; null for a sheet that is one layer. Builder-only.</summary>
        public List<PaintLayerSpec>? PaintLayers { get; set; }
        /// <summary>The plane's palette: paints, glass and lights. Parts pick one by its id.</summary>
        public List<MaterialDef> Materials { get; set; } = new List<MaterialDef>();
        public List<InstrumentDef> Instruments { get; set; } = new List<InstrumentDef>();
        public List<LightDef> Lights { get; set; } = new List<LightDef>();
        public bool ShouldSerializeMaterials() => Materials != null && Materials.Count > 0;
        public bool ShouldSerializeInstruments() => Instruments != null && Instruments.Count > 0;
        public bool ShouldSerializeLights() => Lights != null && Lights.Count > 0;

        /// <summary>SHA-1 of the aircraft.json this spec produced when saved; used to spot files changed by other tools.</summary>
        public string? DesignHash { get; set; }

        /// <summary>True for builder data this version can open (format 1 or 2).</summary>
        public static bool IsKnownFormat(string? format) => format == CurrentFormat || format == FormatV1;

        /// <summary>
        /// Brings a spec read from an older builder.json (or a draft) up to the current format: v1 becomes v2 (it has no
        /// shapes, references or editor state; every other v2 field defaults to v1's behaviour) and missing lists are filled.
        /// </summary>
        public static PlaneSpec Upgrade(PlaneSpec s)
        {
            if (s.Format == FormatV1 || string.IsNullOrEmpty(s.Format)) s.Format = CurrentFormat;
            s.Fuselages ??= new List<FuselageSpec>();
            s.Wings ??= new List<WingSpec>();
            s.Engines ??= new List<EngineSpec>();
            s.Gear ??= new List<GearSpec>();
            s.Hardpoints ??= new List<HardpointSpec>();
            s.Guns ??= new List<GunSpec>();
            s.Munitions ??= new List<MunitionDef>();
            s.Tanks ??= new List<TankSpec>();
            s.Shapes ??= new List<ShapeSpec>();
            s.References ??= new List<ReferenceImageSpec>();
            s.Editor ??= new EditorState();
            s.Materials ??= new List<MaterialDef>();
            s.Instruments ??= new List<InstrumentDef>();
            s.Lights ??= new List<LightDef>();
            s.Editor.Hidden ??= new List<string>();
            s.Editor.Locked ??= new List<string>();
            foreach (var f in s.Fuselages) { f.RotationDeg ??= new double[3]; f.Rings ??= new List<FuselageRing>(); }
            foreach (var w in s.Wings) w.Surfaces ??= new List<SurfaceSpec>();
            foreach (var sh in s.Shapes)
            {
                sh.Position ??= new double[3]; sh.RotationDeg ??= new double[3]; sh.Scale ??= new double[] { 1, 1, 1 };
                sh.Vertices ??= new List<double[]>(); sh.Faces ??= new List<int[]>();
            }
            return s;
        }
    }

    /// <summary>A fuselage: either a loft through rings the player edits, or a fixed mesh (from a converted plane).</summary>
    public sealed class FuselageSpec
    {
        public const string LoftKind = "loft";
        public const string MeshKind = "mesh";

        public string Id { get; set; } = "";
        public string Name { get; set; } = "Fuselage";
        /// <summary>"loft" (rings) or "mesh" (a fixed shape).</summary>
        public string Kind { get; set; } = LoftKind;
        /// <summary>Offset of the whole body (aircraft space). Ring positions are relative to it.</summary>
        public double[] Position { get; set; } = new double[3];
        /// <summary>Also build a copy on the other side (x mirrored). Ignored when the body sits on the centre line.</summary>
        public bool Mirror { get; set; }

        /// <summary>Loft rings, nose first. At least two are needed.</summary>
        public List<FuselageRing> Rings { get; set; } = new List<FuselageRing>();
        /// <summary>Points around each ring (8 to 64).</summary>
        public int Sides { get; set; } = 24;

        /// <summary>
        /// Turn of the whole body: Euler degrees in Unity's order (about z, then x, then y). A loft turns about
        /// <see cref="Position"/>, a fixed mesh about the centre of its bounds.
        /// </summary>
        public double[] RotationDeg { get; set; } = new double[3];
        /// <summary>Loft only: smoothing along the body (0 to 3). Each level doubles the rings along a Catmull-Rom curve.</summary>
        public int Smooth { get; set; }
        /// <summary>
        /// Loft only: the smoothing goes by the real distances between the rings and never swells past them (a straight tube stays straight).
        /// False is the plain curve of planes made before 0.6.
        /// </summary>
        public bool Fair { get; set; }
        public bool ShouldSerializeFair() => Fair;
        /// <summary>Loft only: how far (m) the nose end is open, for an air intake; 0 is closed.</summary>
        public double OpenNose { get; set; }
        /// <summary>Loft only: how far (m) the tail end is open, for a jet's nozzle; 0 is closed.</summary>
        public double OpenTail { get; set; }
        public bool ShouldSerializeOpenNose() => OpenNose > 0;
        public bool ShouldSerializeOpenTail() => OpenTail > 0;
        /// <summary>Tilts up with the propellers to hover (a tilting engine's nacelle).</summary>
        public bool Tilts { get; set; }
        /// <summary>A fixed body only: how it moves (<see cref="ShapeSpec.Motion"/>), kept from a finished plane.</summary>
        public MotionDef? Motion { get; set; }
        public bool ShouldSerializeTilts() => Tilts;

        /// <summary>Mesh kind: index into the plane's source meshes.</summary>
        public int MeshIndex { get; set; }
        /// <summary>Mesh kind: uniform scale about the mesh's centre.</summary>
        public double Scale { get; set; } = 1;
        /// <summary>Mesh kind: frontal area of the unscaled mesh (m^2), kept from the conversion.</summary>
        public double SourceFrontalArea { get; set; }
        public double SkinThickness { get; set; }
        /// <summary>Palette material id; null keeps the plane's paint (or, for a converted body, its own materials).</summary>
        public string? MaterialId { get; set; }
        /// <summary>Its place on the paint sheet, once painted (a fixed body that came with paint has places of its own instead).</summary>
        public PaintArea? PaintArea { get; set; }
        /// <summary>A cockpit interior piece: seen from the cockpit, never counted as body for drag or weight.</summary>
        public bool Interior { get; set; }
        public bool ShouldSerializeInterior() => Interior;
        public int? SourcePartId { get; set; }
    }

    /// <summary>One cross-section of a lofted fuselage.</summary>
    public sealed class FuselageRing
    {
        /// <summary>Station along the nose axis (m, forward is positive).</summary>
        public double Z { get; set; }
        /// <summary>Vertical offset of the ring's centre (m).</summary>
        public double Y { get; set; }
        public double Width { get; set; } = 1;
        public double Height { get; set; } = 1;
        /// <summary>1 is round (an ellipse), 0 is a rounded box.</summary>
        public double Roundness { get; set; } = 1;
        /// <summary>
        /// A custom cross-section: one [dx, dy, dz] offset per point from the ring's centre (0, Y, Z) in the fuselage's own
        /// space, in the order of <see cref="FuselageLoft.RingPoints"/> (point 0 at the top, then towards +x). Null keeps the
        /// superellipse made from Width, Height and Roundness.
        /// </summary>
        public List<double[]>? Points { get; set; }
        /// <summary>The numbers <see cref="Points"/> were made from when the section has blended shoulders (sections.js); null for any other.</summary>
        public RingShoulders? Shoulders { get; set; }
        /// <summary>The edge the builder gave the body's tail end (openends.js); <see cref="Points"/> hold it already. Null: cut straight.</summary>
        public RingEdge? Edge { get; set; }
        public bool ShouldSerializeEdge() => Edge != null;
        /// <summary>The smoothing along the body stops here and starts anew: an edge you can see, such as a nozzle's rim or a step.</summary>
        public bool Sharp { get; set; }
        public bool ShouldSerializeSharp() => Sharp;
    }

    /// <summary>A tail end that runs out to a point or into teeth, as on a flat nozzle. Only the builder reads it.</summary>
    public sealed class RingEdge
    {
        /// <summary>"pointed" or "saw".</summary>
        public string Kind { get; set; } = "pointed";
        /// <summary>How far the points reach back, metres.</summary>
        public double Deep { get; set; }
        public int Teeth { get; set; } = 3;
    }

    /// <summary>A body that runs out into a thin edge on both sides. The builder makes the ring's points from it; the game reads only those.</summary>
    public sealed class RingShoulders
    {
        /// <summary>The body's share of the ring's width.</summary>
        public double Body { get; set; } = 0.55;
        /// <summary>Where the edge lies: -1 the ring's bottom, 1 its top.</summary>
        public double Edge { get; set; } = 0.15;
        /// <summary>How thick the edge is where it meets the body, as a share of the height.</summary>
        public double Thick { get; set; } = 0.14;
    }

    /// <summary>A wing, tailplane or fin. Either made from a few numbers ("wing") or kept as exact panels ("panels").</summary>
    public sealed class WingSpec
    {
        public const string WingKind = "wing";
        public const string PanelsKind = "panels";

        public string Id { get; set; } = "";
        public string Name { get; set; } = "Wing";
        public string Kind { get; set; } = WingKind;
        /// <summary>Build a matching left twin (x mirrored).</summary>
        public bool Mirror { get; set; } = true;

        /// <summary>Wing kind: the root's leading-edge point (aircraft space).</summary>
        public double[] Root { get; set; } = new double[3];
        /// <summary>Wing kind: length from root to tip of one panel (m).</summary>
        public double Span { get; set; } = 4;
        public double RootChord { get; set; } = 2;
        public double TipChord { get; set; } = 1;
        /// <summary>Sweep of the leading edge (degrees, positive sweeps the tip back).</summary>
        public double SweepDeg { get; set; }
        /// <summary>Upward tilt of the panel (degrees). For a fin it's the cant: how far it leans outwards from vertical.</summary>
        public double DihedralDeg { get; set; }
        /// <summary>Nose-up angle of the panel's chord (degrees).</summary>
        public double IncidenceDeg { get; set; }
        /// <summary>True for a fin (the panel stands up instead of reaching sideways).</summary>
        public bool Vertical { get; set; }
        public double ThicknessRatio { get; set; } = 0.12;
        /// <summary>The section's camber, nose and tip thickness; null is the plain symmetric one.</summary>
        public WingSection? Section { get; set; }
        /// <summary>Twist of the tip against the root (degrees; positive turns the tip nose-up, negative is washout).</summary>
        public double TwistDeg { get; set; }
        /// <summary>Wing kind: points along the span with their own depth, sweep, height, twist and section; null for one straight line from root to tip.</summary>
        public List<WingStation>? Stations { get; set; }
        public bool ShouldSerializeStations() => Stations != null && Stations.Count > 0;
        /// <summary>With <see cref="Stations"/>: the edges run through the points in a curve instead of straight from one to the next.</summary>
        public bool Curved { get; set; }
        public bool ShouldSerializeCurved() => Curved;
        public List<SurfaceSpec> Surfaces { get; set; } = new List<SurfaceSpec>();
        /// <summary>A swing wing (variable sweep); its pivot is on the right side, in aircraft space. Null for a fixed wing.</summary>
        public SwingDef? Swing { get; set; }
        /// <summary>Wing kind: the outer part folds up when the plane is parked. Null for a wing in one piece; a swing wing or an all-moving one doesn't fold.</summary>
        public FoldDef? Fold { get; set; }
        public bool ShouldSerializeFold() => Fold != null;
        /// <summary>Wing kind, with tilting propellers: the wing tilts up with them from this share of its span outwards (0: all of it). Null: it stays put.</summary>
        public double? TiltFrom { get; set; }
        public bool ShouldSerializeTiltFrom() => TiltFrom.HasValue;
        /// <summary>
        /// Wing kind: the whole panel turns (an all-moving tail or stabilator, an all-moving V-tail, a turning fin), driven like
        /// a control surface of this type, with its travel, speed and inputs. Its From, To, Chord and Edge are ignored. Null
        /// for a fixed panel. Hinged strips in <see cref="Surfaces"/> still work on a moving panel.
        /// </summary>
        public SurfaceSpec? Moving { get; set; }
        public bool ShouldSerializeMoving() => Moving != null;
        /// <summary>The g it takes before it breaks off; null for the usual joints, which no pull breaks.</summary>
        public double? HoldsG { get; set; }
        public bool ShouldSerializeHoldsG() => HoldsG.HasValue;
        /// <summary>Palette material id; null is the plane's paint.</summary>
        public string? MaterialId { get; set; }

        /// <summary>Wing kind: its place on the paint sheet, once painted (panels kind keeps one for each panel).</summary>
        public PaintArea? PaintArea { get; set; }

        /// <summary>Panels kind: exact panels in aircraft space (the right-hand side when mirrored).</summary>
        public List<WingPanel> Panels { get; set; } = new List<WingPanel>();
        /// <summary>Panels kind: move (m).</summary>
        public double[] Offset { get; set; } = new double[3];
        /// <summary>Panels kind: uniform scale about the panels' centre.</summary>
        public double Scale { get; set; } = 1;
    }

    /// <summary>A control surface strip along a wing's trailing (or leading) edge.</summary>
    public sealed class SurfaceSpec
    {
        /// <summary>Only when a model part is its look (<see cref="CoversSpec.Surface"/>).</summary>
        public string? Id { get; set; }
        /// <summary>aileron, flap, elevator, rudder, elevon, flaperon, ruddervator, airbrake, slat, split-rudder or none.</summary>
        public string Type { get; set; } = "aileron";
        /// <summary>"trailing" or "leading" (slats are always on the leading edge).</summary>
        public string Edge { get; set; } = "trailing";
        /// <summary>Travel override (degrees); null uses the type's default.</summary>
        public double? MinDeg { get; set; }
        public double? MaxDeg { get; set; }
        public double? ServoDegPerSec { get; set; }
        /// <summary>Input override: gains as they apply to a panel on the +x side (its mirrored twin flips roll and yaw).
        /// Null uses the type's default inputs.</summary>
        public List<InputLink>? Inputs { get; set; }
        /// <summary>Where it starts and ends along the span (0 root, 100 tip).</summary>
        /// <summary>Palette material id; null uses the wing's.</summary>
        public string? MaterialId { get; set; }
        public double FromPct { get; set; } = 50;
        public double ToPct { get; set; } = 95;
        /// <summary>How much of the wing's chord it takes (percent).</summary>
        public double ChordPct { get; set; } = 25;
    }

    public sealed class EngineSpec
    {
        public const string Jet = "jet";
        public const string Prop = "prop";
        /// <summary>A turboshaft: it drives a helicopter's rotors with <see cref="PowerKw"/> and gives no thrust itself.</summary>
        public const string Shaft = "shaft";

        public string Id { get; set; } = "";
        public string Name { get; set; } = "Engine";
        /// <summary>"jet", "prop" or "shaft".</summary>
        public string Type { get; set; } = Jet;
        /// <summary>The design's engine type for converted engines (turbofan, turbojet, ...); null picks one from Type.</summary>
        public string? SourceType { get; set; }
        /// <summary>turbojet, turbofan, ramjet, piston or electric; null keeps <see cref="Type"/> and SourceType.</summary>
        public string? Variant { get; set; }
        public const string SizingThrust = "thrust";
        public const string SizingDesigned = "designed";
        /// <summary>"thrust": typed in. "designed": jets work it out from the diameter and turbine temperature.</summary>
        public string Sizing { get; set; } = SizingThrust;
        /// <summary>Designed jets: turbine inlet temperature (K).</summary>
        public double TurbineTempK { get; set; } = 1400;
        /// <summary>Jets made in the engine builder: what they are made from. Thrust and size then follow from it (<see cref="Engines.JetEngine"/>).</summary>
        public Engines.JetDesign? Design { get; set; }
        /// <summary>The easy answers that design came from; null once a part was changed by hand.</summary>
        public Engines.JetAsk? DesignAsk { get; set; }
        /// <summary>Propeller engines made in the engine builder: what they and their propeller are made from. Power, size and thrust then follow from it (<see cref="Engines.PropEngine"/>).</summary>
        public Engines.PropDesign? PropDesign { get; set; }
        /// <summary>The easy answers that design came from; null once a part was changed by hand.</summary>
        public Engines.PropAsk? PropAsk { get; set; }
        /// <summary>Ramjets and rockets made in the engine builder (<see cref="Engines.RamEngine"/>, <see cref="Engines.RocketEngine"/>).</summary>
        public Engines.RamDesign? RamDesign { get; set; }
        public Engines.RocketDesign? RocketDesign { get; set; }
        /// <summary>The easy answers they came from; null once changed part by part.</summary>
        public Engines.RamAsk? RamAsk { get; set; }
        public Engines.RocketAsk? RocketAsk { get; set; }
        /// <summary>Designed jets: has an afterburner (55 % more thrust).</summary>
        public bool Afterburner { get; set; }
        public string? Title { get; set; }
        public double[] Position { get; set; } = new double[3];
        public bool Mirror { get; set; }
        /// <summary>Jet: dry thrust (kN).</summary>
        public double ThrustKn { get; set; } = 40;
        /// <summary>Jet: thrust with afterburner (kN); 0 means no afterburner.</summary>
        public double AfterburnerKn { get; set; }
        /// <summary>Jet: how far the nozzle turns with the stick (degrees, 0 = fixed); null leaves the stock plane's.</summary>
        public double? VectoringDeg { get; set; }
        /// <summary>Jet: the nozzle turns sideways too.</summary>
        public bool? VectoringYaw { get; set; }
        /// <summary>Jet: its nozzles swing down to hover and take off short. Prop: it tilts up to hover.</summary>
        public bool? Hover { get; set; }
        /// <summary>Jet: engine diameter (m).</summary>
        public double DiameterM { get; set; } = 0.9;
        /// <summary>Prop: engine power (kW).</summary>
        public double PowerKw { get; set; } = 600;
        /// <summary>Prop: propeller diameter (m).</summary>
        public double PropDiameterM { get; set; } = 2.4;
        /// <summary>True when the thrust numbers are estimates (converted planes) rather than typed by the player.</summary>
        public bool Estimated { get; set; }
        public int? SourcePartId { get; set; }
    }

    public sealed class GearSpec
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "Landing gear";
        /// <summary>nose, main, tail, skid (a helicopter skid: a tube on two legs) or other.</summary>
        public string Kind { get; set; } = "main";
        /// <summary>Skids: the tube's length (m).</summary>
        public double SkidLengthM { get; set; } = 3;
        public bool ShouldSerializeSkidLengthM() => Kind == "skid";
        /// <summary>Where the strut is mounted (aircraft space).</summary>
        public double[] Position { get; set; } = new double[3];
        public bool Mirror { get; set; } = true;
        /// <summary>Mount to wheel axle (m).</summary>
        public double StrutLength { get; set; } = 1;
        public double WheelRadius { get; set; } = 0.3;
        public double Travel { get; set; } = 0.2;
        /// <summary>How much nearer to the plane's middle the leg's top sits than its wheel (m): a leg that leans out of the body. The wheel stays under Position.</summary>
        public double LegInM { get; set; }
        public bool ShouldSerializeLegInM() => LegInM != 0;
        /// <summary>How many wheels the leg stands on: 1, 2 side by side, 4 or 6 in pairs on a beam. 0: as its size asks for (a big nose leg has two).</summary>
        public int Wheels { get; set; }
        public bool ShouldSerializeWheels() => Wheels > 0;
        public bool Steerable { get; set; }
        public bool Brakes { get; set; } = true;
        public bool Retractable { get; set; } = true;
        public int? SourcePartId { get; set; }
    }

    /// <summary>
    /// A rotor in the builder: a main rotor, or a tail rotor, ducted fan or NOTAR tail that cancels its torque. The
    /// design gets the same numbers (<see cref="RotorDef"/>); the axis comes from tilt angles so it is easy to edit.
    /// </summary>
    public sealed class RotorSpec
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "Main rotor";
        /// <summary>main, tail, fan or notar.</summary>
        public string Role { get; set; } = RotorDef.Main;
        /// <summary>The hub (aircraft space).</summary>
        public double[] Position { get; set; } = new double[] { 0, 2.5, 0 };
        /// <summary>Main rotor: forward tilt of the mast (degrees). Tail rotors and fans push sideways; NOTAR too.</summary>
        public double TiltDeg { get; set; }
        /// <summary>Tail rotors and fans: true to push to the left (the right side's mirror).</summary>
        public bool PushLeft { get; set; }
        public double RadiusM { get; set; } = 7;
        public int Blades { get; set; } = 4;
        public double ChordM { get; set; } = 0.5;
        public double Rpm { get; set; } = 290;
        /// <summary>ccw or cw, seen from above (main) or from the side it pushes away from (tail).</summary>
        public string Direction { get; set; } = "ccw";
        public double CollectiveMaxDeg { get; set; } = 14;
        public double CyclicDeg { get; set; } = 10;
        /// <summary>Palette material for the blades; null: nearly black, or the look's own colour.</summary>
        public string? Material { get; set; }
        /// <summary>How its head and blades look; null: what fits the rotor.</summary>
        public RotorLook? Look { get; set; }
        public bool ShouldSerializeLook() => Look != null;
    }

    /// <summary>A fuel tank: <see cref="Kg"/> on each side when it is mirrored.</summary>
    public sealed class TankSpec
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "Fuel tank";
        public double[] Position { get; set; } = new double[3];
        public bool Mirror { get; set; }
        public double Kg { get; set; } = 500;
        /// <summary>How it is drawn: block, long (along the body) or flat (in a wing). Its size follows from the fuel.</summary>
        public string Form { get; set; } = "block";
    }

    public sealed class HardpointSpec
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "Hardpoint";
        public double[] Position { get; set; } = new double[3];
        public double[] Rotation { get; set; } = new double[] { 0, 0, 0, 1 };
        public bool Mirror { get; set; } = true;
        /// <summary>missile-ir, missile-radar, missile-ground, bomb, rockets (also tank, gun-pod from conversions).</summary>
        public List<string> Allows { get; set; } = new List<string>();
        /// <summary>The plane's own weapon it is loaded with from the start (a <see cref="MunitionDef.Id"/>); null for the game's.</summary>
        public string? Carries { get; set; }
        public bool ShouldSerializeCarries() => !string.IsNullOrEmpty(Carries);
        public bool Internal { get; set; }
        public string OriginalPayload { get; set; } = "empty";
        public int? SourcePartId { get; set; }
    }

    /// <summary>A picture on the skin, as the builder edits it (the design gets a <see cref="DecalDef"/> per side).</summary>
    public sealed class DecalSpec
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "Decal";
        /// <summary>The picture: &lt;sha1&gt;.png or .jpg (decals/ in the .oplane).</summary>
        public string Image { get; set; } = "";
        public double[] Position { get; set; } = new double[3];
        /// <summary>The way it faces, out of the skin.</summary>
        public double[] Normal { get; set; } = new double[] { 1, 0, 0 };
        /// <summary>Turned about its normal (degrees); 0 has its top towards the sky, or towards the nose on a flat top or bottom.</summary>
        public double RotationDeg { get; set; }
        public double WidthM { get; set; } = 1;
        public double HeightM { get; set; } = 1;
        public double DepthM { get; set; } = 0.5;
        public double Opacity { get; set; } = 1;
        /// <summary>A copy on the other side of the plane.</summary>
        public bool Mirror { get; set; }
        /// <summary>The copy reads the same way (numbers, text); off makes it a mirror image (nose art pointing forward on both sides).</summary>
        public bool ReadSame { get; set; } = true;
        public bool FlipX { get; set; }
    }

    /// <summary>
    /// A window or a hole in the skin, or a row of them (<see cref="Skin.SkinOpenings"/>). It is cut out of every body and shape
    /// it lies on, along its outline.
    /// </summary>
    public sealed class OpeningSpec
    {
        /// <summary>A dark pane, as a window looks from outside; see-through glass; or an opening.</summary>
        public const string Window = "window", Glass = "glass", Hole = "hole";
        public static readonly string[] Kinds = { Window, Glass, Hole };

        public string Id { get; set; } = "";
        public string Name { get; set; } = "Window";
        public string Kind { get; set; } = Window;
        /// <summary>Its middle, on or near the skin; the first of a row, which runs back from there.</summary>
        public double[] Position { get; set; } = new double[3];
        /// <summary>The way it faces, out of the skin.</summary>
        public double[] Normal { get; set; } = new double[] { 1, 0, 0 };
        /// <summary>Turned about its normal (degrees), as <see cref="DecalSpec.RotationDeg"/>.</summary>
        public double RotationDeg { get; set; }
        public double WidthM { get; set; } = 0.26;
        public double HeightM { get; set; } = 0.36;
        /// <summary>How round its corners are: 0 square, 1 as round as they go (a circle when it is as wide as it is high).</summary>
        public double Corners { get; set; } = 0.7;
        /// <summary>Narrower at the top (above 0, up to 0.7) or at the bottom (below 0).</summary>
        public double Taper { get; set; }
        /// <summary>Its top leaning to its right (above 0, up to 1: 45 degrees) or left.</summary>
        public double Lean { get; set; }
        /// <summary>Its top and bottom run out to a point in the middle, so deep (m) and within its height: a stealth jet's wheel doors. 0: straight.</summary>
        public double PointM { get; set; }
        /// <summary>How wide the raised frame round it is (m); 0 has none.</summary>
        public double FrameM { get; set; } = 0.025;
        /// <summary>A hole's depth (m). Glass: how far behind it a dark wall closes it off; 0 looks into the plane.</summary>
        public double DepthM { get; set; }
        /// <summary>A hole's floor and walls carry ribs, as a wheel well's do.</summary>
        public bool Ribs { get; set; }
        /// <summary>A hole's doors, cut from the skin over it: 0 none, 1 or 2. They open with the landing gear (<see cref="Skin.SkinOpenings.Leaves"/>).</summary>
        public int Doors { get; set; }
        /// <summary>How many in a row, and how far apart their middles are (m).</summary>
        public int Count { get; set; } = 1;
        public double SpacingM { get; set; } = 0.5;
        /// <summary>The same on the other side of the plane.</summary>
        public bool Mirror { get; set; }
        /// <summary>Palette material of the pane, or of a hole's inside; null: dark glass, the palette's glass, or a dark inside.</summary>
        public string? MaterialId { get; set; }
        /// <summary>Palette material of the frame; null: the skin's own.</summary>
        public string? FrameMaterialId { get; set; }
        public bool ShouldSerializeTaper() => Taper != 0;
        public bool ShouldSerializeLean() => Lean != 0;
        public bool ShouldSerializePointM() => PointM != 0;
        public bool ShouldSerializeDepthM() => DepthM != 0;
        public bool ShouldSerializeRibs() => Ribs;
        public bool ShouldSerializeDoors() => Doors != 0;
        public bool ShouldSerializeCount() => Count != 1;
        public bool ShouldSerializeSpacingM() => Count != 1;
    }

    public sealed class GunSpec
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "Gun";
        public double[] Position { get; set; } = new double[3];
        public double[] Direction { get; set; } = new double[] { 0, 0, 1 };
        public bool Mirror { get; set; }
        public double CaliberMm { get; set; } = 20;
        public double RoundsPerMinute { get; set; } = 6000;
        public double MuzzleVelocity { get; set; } = 1050;
        public int Barrels { get; set; } = 1;
        public bool HideBarrel { get; set; }
        public bool ShouldSerializeHideBarrel() => HideBarrel;
        /// <summary>One of the game's turrets (<see cref="Turrets"/>) instead of a fixed gun; null: fixed.</summary>
        public string? Turret { get; set; }
        public int? SourcePartId { get; set; }
    }

    /// <summary>A free-form body part: a polygon mesh in its own space, moved, turned and scaled into the plane.</summary>
    public sealed class ShapeSpec
    {
        public const string Skin = "skin";
        public const string Glass = "glass";
        public const int MaxSubdivision = 3;

        public string Id { get; set; } = "";
        public string Name { get; set; } = "Shape";
        public double[] Position { get; set; } = new double[3];
        /// <summary>Euler degrees in Unity's order (about z, then x, then y).</summary>
        public double[] RotationDeg { get; set; } = new double[3];
        public double[] Scale { get; set; } = new double[] { 1, 1, 1 };
        /// <summary>Also build a copy on the other side (x mirrored), unless the shape is its own mirror image.</summary>
        public bool Mirror { get; set; }
        /// <summary>"skin" or "glass" (glass is drawn as skin in the game for now).</summary>
        public string Material { get; set; } = Skin;
        /// <summary>Palette material id; when set it wins over <see cref="Material"/>.</summary>
        public string? MaterialId { get; set; }
        /// <summary>A cockpit interior piece (seat, panel, stick): seen from the cockpit, never counted as body for drag or weight.</summary>
        public bool Interior { get; set; }
        public bool ShouldSerializeInterior() => Interior;
        /// <summary>Its place on the paint sheet, once painted.</summary>
        public PaintArea? PaintArea { get; set; }
        /// <summary>How it moves in flight (a gear door, an opening canopy, a radar dish); null for a shape that sits still.</summary>
        public MotionDef? Motion { get; set; }
        /// <summary>Catmull-Clark smoothing levels (0 to 3), applied to the saved plane too.</summary>
        public int Subdivision { get; set; }
        /// <summary>Corners in the shape's own space.</summary>
        public List<double[]> Vertices { get; set; } = new List<double[]>();
        /// <summary>Polygons (three or more corner indices), wound so cross(b - a, c - a) at the first corner points out of the shape.</summary>
        public List<int[]> Faces { get; set; } = new List<int[]>();
        /// <summary>Where it came from: box, cylinder, sphere, cone, capsule, obj or mesh.</summary>
        public string? Source { get; set; }
        public int? SourcePartId { get; set; }
        /// <summary>How the corners and faces were made (rounded edges, copies, a pipe along points), so the builder can change it later. Null for an ordinary shape.</summary>
        public ShapeRecipe? Recipe { get; set; }
        /// <summary>For a part with more than one material or with pictures: the palette materials its faces use (null: the plane's paint).
        /// <see cref="MaterialId"/> wins over them all.</summary>
        public List<string?>? MaterialIds { get; set; }
        /// <summary>Per face, which of <see cref="MaterialIds"/>.</summary>
        public List<int>? FaceMaterials { get; set; }
        /// <summary>Per face, where its corners lie on the material's pictures (two numbers a corner, up from the bottom left); null for a face without.</summary>
        public List<double[]?>? FaceUvs { get; set; }
        /// <summary>The model file it came from, which the plane file keeps whole.</summary>
        public ModelRef? ModelRef { get; set; }
        /// <summary>The working part this shape is the look of; null for a shape of its own (and as good as null once that part is gone).</summary>
        public CoversSpec? Covers { get; set; }

        /// <summary>A copy that shares the lists.</summary>
        public ShapeSpec Copy() => (ShapeSpec)MemberwiseClone();
    }

    /// <summary>
    /// What a model part is the look of: a wing, tail or fin (cut where it folds and around its control surfaces), one control surface
    /// of it, or a landing gear leg. That part does the flying and isn't drawn itself; the shape adds no weight and no drag.
    /// </summary>
    public sealed class CoversSpec
    {
        /// <summary>The wing's or the leg's id.</summary>
        public string Part { get; set; } = "";
        /// <summary>A control surface of that wing (<see cref="SurfaceSpec.Id"/>), for a flap or rudder that is a model part of its own.</summary>
        public string? Surface { get; set; }
    }

    /// <summary>A part of a model file kept in the plane file (models/&lt;file&gt;), at its full detail.</summary>
    public sealed class ModelRef
    {
        /// <summary>&lt;40 hex digits&gt;.glb, .gltf, .obj, .stl, .fbx or .zip (a model with its files).</summary>
        public string File { get; set; } = "";
        /// <summary>The part in the file; -1 for the whole model as one.</summary>
        public int Node { get; set; } = -1;
        /// <summary>How the file was read: its units, which way is up and where its nose points.</summary>
        public string Units { get; set; } = "auto";
        public string Up { get; set; } = "auto";
        public string Forward { get; set; } = "auto";
        /// <summary>The model file's own name, for the player.</summary>
        public string? Name { get; set; }
        /// <summary>Metres to one unit of the file, as it came in, and the point of the model that is the plane's middle (null: the file's own).</summary>
        public double? Scale { get; set; }
        public double[]? Middle { get; set; }
        /// <summary>The kinds of faults that were mended on the way in.</summary>
        public List<string>? Fix { get; set; }
        /// <summary>For parts that came in as one: the file's parts in it.</summary>
        public List<int>? Nodes { get; set; }
        /// <summary>The most triangles it was given, when it had more.</summary>
        public int? Limit { get; set; }
        /// <summary>Where it came in, and a mark of its corners and faces then: what is different now, the player did.</summary>
        public double[]? At { get; set; }
        public string? Print { get; set; }
    }

    /// <summary>
    /// The steps a shape was made in, kept for the builder. <see cref="ShapeSpec.Vertices"/> and <see cref="ShapeSpec.Faces"/> already hold the
    /// result, which is all the plane is made from.
    /// </summary>
    public sealed class ShapeRecipe
    {
        /// <summary>The piece before the other steps, in the shape's own space; null for a pipe.</summary>
        public List<double[]>? Vertices { get; set; }
        public List<int[]>? Faces { get; set; }
        /// <summary>The piece's faces' materials and places on their pictures, as on the shape itself.</summary>
        public List<int>? FaceMaterials { get; set; }
        public List<double[]?>? FaceUvs { get; set; }
        public PipeStep? Pipe { get; set; }
        public RoundStep? Round { get; set; }
        public CopiesStep? Copies { get; set; }
    }

    /// <summary>A pipe, wire or flat strip along points.</summary>
    public sealed class PipeStep
    {
        public List<double[]> Points { get; set; } = new List<double[]>();
        /// <summary>Per point, the way out of the skin there: a strip's flat side faces it.</summary>
        public List<double[]>? Ups { get; set; }
        public double WidthM { get; set; } = 0.03;
        public double HeightM { get; set; } = 0.03;
        public int Sides { get; set; } = 10;
        /// <summary>A smooth line through the points, or straight pieces between them.</summary>
        public bool Curved { get; set; } = true;
    }

    /// <summary>Rounded edges.</summary>
    public sealed class RoundStep
    {
        public double WidthM { get; set; } = 0.02;
        public int Steps { get; set; } = 2;
        /// <summary>Pairs of the piece's corners; null rounds every sharp edge.</summary>
        public List<int[]>? Edges { get; set; }
    }

    /// <summary>Copies in a row or a ring.</summary>
    public sealed class CopiesStep
    {
        /// <summary>"row" or "ring".</summary>
        public string Kind { get; set; } = "row";
        /// <summary>How many there are, the piece itself included.</summary>
        public int Count { get; set; } = 2;
        public double SpacingM { get; set; }
        /// <summary>The way a row runs: back, forward, out, in, up, down or round (about the body).</summary>
        public string? Along { get; set; }
        /// <summary>How much of the full round a ring covers.</summary>
        public double Degrees { get; set; } = 360;
        /// <summary>The part a ring goes about, as "kind:id"; null for the one it stands on.</summary>
        public string? Around { get; set; }
        /// <summary>The copies stand on the skin and turn with it.</summary>
        public bool Follow { get; set; } = true;
        /// <summary>Where each copy is from the piece, in metres in the shape's own turned frame: x, y, z and a quaternion.</summary>
        public List<double[]>? Places { get; set; }
    }

    /// <summary>One layer of the paint: its picture has the paint sheet's own layout, so every layer fits the plane.</summary>
    public sealed class PaintLayerSpec
    {
        public const int Most = 10;
        public string Id { get; set; } = "";
        public string Name { get; set; } = "Paint";
        /// <summary>"paint" covers what is under it, "shade" makes it darker or lighter (200 leaves it as it is), "lines" shades with its red and cuts into the skin as deep as its blue.</summary>
        public string Kind { get; set; } = "paint";
        /// <summary>Which of the app's own drawings it is: "lines", "wear", "chips", "letters"; null for the player's own.</summary>
        public string? Made { get; set; }
        /// <summary>"metal": what is painted on it shines like bare metal.</summary>
        public string? Finish { get; set; }
        public double Opacity { get; set; } = 1;
        public bool Hidden { get; set; }
        public bool ShouldSerializeHidden() => Hidden;
        /// <summary>layers/&lt;sha1&gt;.png in the .oplane; null while nothing is on it.</summary>
        public string? Picture { get; set; }
    }

    /// <summary>A blueprint picture placed behind one of the flat views (builder-only, never in the game).</summary>
    public sealed class ReferenceImageSpec
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "Reference";
        /// <summary>The picture's file inside the .oplane: references/&lt;sha1&gt;.png, .jpg or .webp.</summary>
        public string Image { get; set; } = "";
        /// <summary>"top", "side" or "front".</summary>
        public string View { get; set; } = "top";
        /// <summary>Centre in the view's plane (m): top (x, z), side (z, y), front (x, y).</summary>
        public double[] Center { get; set; } = new double[2];
        /// <summary>Width of the picture in metres; its height follows the picture's shape.</summary>
        public double WidthM { get; set; } = 10;
        public double RotationDeg { get; set; }
        public double Opacity { get; set; } = 0.5;
        public bool Visible { get; set; } = true;
        public bool Locked { get; set; }
    }

    /// <summary>The builder view's own state: parts hidden or locked, as "kind:id" keys. Never changes the design.</summary>
    public sealed class EditorState
    {
        public List<string> Hidden { get; set; } = new List<string>();
        public List<string> Locked { get; set; } = new List<string>();
        /// <summary>The guide "Your first plane" while it runs: its step and what was picked, so a plane closed halfway goes on where it was. Null: no guide.</summary>
        public Dictionary<string, string>? Guide { get; set; }
    }

    /// <summary>Something the builder wants the player to know about a part (not a flight check).</summary>
    public sealed class BuilderNote
    {
        /// <summary>"note" or "warning".</summary>
        public string Level { get; set; } = "note";
        public string Message { get; set; } = "";
        /// <summary>The part the note is about, when there is one.</summary>
        public string? ItemId { get; set; }
        /// <summary>What the builder's "Fix it" does about it, when it can, and by how much.</summary>
        public string? Fix { get; set; }
        public double? By { get; set; }
        public const string WiderIntakes = "intakes";
        /// <summary>Fixes of <see cref="PartChecks"/>: move <see cref="Items"/> by <see cref="Move"/>; put an engine <see cref="By"/> m wide, or a gun, at <see cref="At"/>; give the part <see cref="Motion"/>; let a station carry something.</summary>
        public const string MoveTo = "move", AddEngine = "engine", AddGun = "gun", Hinge = "hinge", AllowWeapons = "allow";
        public List<string>? Items { get; set; }
        public double[]? Move { get; set; }
        public double[]? At { get; set; }
        public MotionDef? Motion { get; set; }
    }
}
