using System.Collections.Generic;
using OpenPlane.Core.Design;

namespace OpenPlane.Core.Builder
{
    public static partial class Templates
    {
        /// <summary>
        /// Helicopter templates for the 0.3 helicopter update: a light scout on skids, a utility helicopter with a
        /// ducted-fan tail and an armed attack helicopter with a tail rotor and stub wings, all built on the SAH-46 Chicane
        /// (the game's other helicopter has two rotors on one mast and no tail rotor). Not in <see cref="All"/> until the builder draws rotors and the mod flies helicopters.
        /// Numbers are real-world shaped: tip speeds near 210 m/s, disc loadings 180 to 400 N/m².
        /// </summary>
        public static readonly IReadOnlyList<PlaneTemplate> Helicopters = new List<PlaneTemplate>
        {
            new PlaneTemplate("heli-scout", "Light helicopter", "A light scout on skids: one engine, a two-blade rotor and a tail rotor. Nimble and cheap.", LightHelicopter),
            new PlaneTemplate("heli-utility", "Utility helicopter", "A twin-engine utility helicopter with a four-blade rotor and a ducted-fan tail, for troops and cargo.", UtilityHelicopter),
            PlaneTemplate.Finished("heli-attack", "Attack helicopter", "A tandem-seat attack helicopter: twin engines, a chin cannon and stub wings with four pylons.", AttackHelicopter),
            PlaneTemplate.Finished("heli-transport", "Transport helicopter", "A big transport with two rotors, one at each end, a long cabin between them, a ramp at the back and four legs.", UtilityHelicopter),
        };

        public static PlaneTemplate? FindHelicopter(string id) => System.Linq.Enumerable.FirstOrDefault(Helicopters, t => t.Id == id);

        private static GearSpec Skid(double x, double y, double z, double length) => new GearSpec
        {
            Id = "skid", Name = "Skids", Kind = "skid", Position = new[] { x, y, z }, Mirror = true, StrutLength = 0.45,
            WheelRadius = 0.05, SkidLengthM = length, Retractable = false, Brakes = false, Travel = 0.05,
        };

        public static PlaneSpec LightHelicopter()
        {
            var s = new PlaneSpec { Name = "Light helicopter", Paint = new PaintDef { BaseColor = new[] { 0.20, 0.24, 0.20, 1 } } };
            s.Fuselages.Add(new FuselageSpec
            {
                Id = "fus1", Name = "Cabin and boom", Sides = 24,
                Rings = new List<FuselageRing>
                {
                    Ring(2.30, -0.10, 0.40, 0.50, 1.0),
                    Ring(1.90, 0.00, 1.32, 1.35, 0.7),
                    Ring(0.60, 0.05, 1.52, 1.55, 0.6),
                    Ring(-0.90, 0.10, 1.20, 1.40, 0.75),
                    Ring(-1.60, 0.40, 0.40, 0.45, 0.9),
                    Ring(-6.40, 0.55, 0.20, 0.25, 0.9),
                },
            });
            s.Wings.Add(new WingSpec { Id = "fin", Name = "Fin", Root = new[] { 0, 0.6, -6.0 }, Span = 1.0, RootChord = 0.7, TipChord = 0.4, SweepDeg = 35, Vertical = true, Mirror = false });
            s.Wings.Add(new WingSpec { Id = "hstab", Name = "Stabiliser", Root = new[] { 0.1, 0.5, -5.0 }, Span = 0.8, RootChord = 0.45, TipChord = 0.35, Mirror = true });
            s.Engines.Add(new EngineSpec { Id = "eng1", Name = "Turboshaft", Type = EngineSpec.Shaft, PowerKw = 300, Position = new[] { 0, 0.85, -0.8 } });
            s.Rotors.Add(new RotorSpec { Id = "main", Name = "Main rotor", Role = RotorDef.Main, Position = new[] { 0, 1.55, 0 }, RadiusM = 5.0, Blades = 2, ChordM = 0.33, Rpm = 394, Direction = "ccw" });
            s.Rotors.Add(new RotorSpec { Id = "tail", Name = "Tail rotor", Role = RotorDef.Tail, Position = new[] { 0.2, 0.8, -6.35 }, RadiusM = 0.8, Blades = 2, ChordM = 0.12, Rpm = 2550, Direction = "ccw" });
            s.Cockpit = new CockpitDef { Position = new[] { 0.22, 0.12, 0.9 } };
            s.Gear.Add(Skid(0.95, -0.95, 0.1, 2.6));
            s.Mass = new MassDef { EmptyKg = 760, FuelKg = 280 };
            AddCockpitKit(s, CockpitKits.Helicopter);
            return s;
        }

        public static PlaneSpec UtilityHelicopter()
        {
            var s = new PlaneSpec { Name = "Utility helicopter", Paint = new PaintDef { BaseColor = new[] { 0.32, 0.35, 0.30, 1 } } };
            s.Fuselages.Add(new FuselageSpec
            {
                Id = "fus1", Name = "Cabin and boom", Sides = 24,
                Rings = new List<FuselageRing>
                {
                    Ring(4.60, -0.20, 0.50, 0.60, 1.0),
                    Ring(4.10, 0.00, 1.80, 1.70, 0.7),
                    Ring(2.60, 0.10, 2.30, 2.10, 0.55),
                    Ring(-1.80, 0.10, 2.30, 2.10, 0.55),
                    Ring(-3.00, 0.50, 1.20, 1.10, 0.7),
                    Ring(-8.40, 0.90, 0.45, 0.55, 0.8),
                    Ring(-9.60, 1.10, 0.40, 1.40, 0.8),
                },
            });
            s.Wings.Add(new WingSpec { Id = "hstab", Name = "Stabiliser", Root = new[] { 0.2, 0.9, -8.0 }, Span = 2.0, RootChord = 0.9, TipChord = 0.7, Mirror = true });
            s.Engines.Add(new EngineSpec { Id = "eng1", Name = "Turboshaft", Type = EngineSpec.Shaft, PowerKw = 1300, Position = new[] { 0.7, 1.35, -0.6 }, Mirror = true });
            s.Rotors.Add(new RotorSpec { Id = "main", Name = "Main rotor", Role = RotorDef.Main, Position = new[] { 0, 2.35, 0.2 }, TiltDeg = 3, RadiusM = 8.0, Blades = 4, ChordM = 0.53, Rpm = 258, Direction = "ccw" });
            s.Rotors.Add(new RotorSpec { Id = "fan", Name = "Ducted fan", Role = RotorDef.Fan, Position = new[] { 0, 1.05, -9.55 }, RadiusM = 0.9, Blades = 10, ChordM = 0.12, Rpm = 2700, Direction = "ccw" });
            s.Cockpit = new CockpitDef { Position = new[] { 0.42, 0.45, 2.95 } };
            s.Gear.Add(new GearSpec { Id = "main", Name = "Main wheels", Kind = "main", Position = new[] { 1.12, -0.18, 0.9 }, Mirror = true, StrutLength = 1.17, WheelRadius = 0.35, Retractable = false });
            s.Mass = new MassDef { EmptyKg = 4900, FuelKg = 1100 };
            s.Gear.Add(new GearSpec { Id = "tail", Name = "Tail wheel", Kind = "tail", Position = new[] { 0, 0.45, -6.8 }, Mirror = false, StrutLength = 1.25, WheelRadius = 0.2, Steerable = true, Brakes = false, Retractable = false });
            AddCockpitKit(s, CockpitKits.Helicopter);
            return s;
        }

        public static PlaneSpec AttackHelicopter()
        {
            var s = new PlaneSpec { Name = "Attack helicopter", Paint = new PaintDef { BaseColor = new[] { 0.27, 0.30, 0.24, 1 } } };
            s.Fuselages.Add(new FuselageSpec
            {
                Id = "fus1", Name = "Fuselage", Sides = 24,
                Rings = new List<FuselageRing>
                {
                    Ring(5.20, -0.30, 0.40, 0.50, 1.0),
                    Ring(4.70, -0.05, 0.95, 1.20, 0.75),
                    Ring(2.40, 0.15, 1.10, 1.70, 0.6),
                    Ring(-0.80, 0.20, 1.40, 1.60, 0.6),
                    Ring(-2.20, 0.40, 0.90, 1.00, 0.7),
                    Ring(-8.10, 0.80, 0.40, 0.55, 0.8),
                    Ring(-8.90, 1.10, 0.30, 1.50, 0.8),
                },
            });
            s.Wings.Add(new WingSpec { Id = "stub", Name = "Stub wing", Root = new[] { 0.65, 0.15, -0.2 }, Span = 1.8, RootChord = 1.3, TipChord = 1.0, SweepDeg = 5, DihedralDeg = -4, Mirror = true });
            s.Wings.Add(new WingSpec { Id = "hstab", Name = "Stabilator", Root = new[] { 0.15, 0.6, -7.9 }, Span = 1.6, RootChord = 0.8, TipChord = 0.6, Mirror = true });
            s.Engines.Add(new EngineSpec { Id = "eng1", Name = "Turboshaft", Type = EngineSpec.Shaft, PowerKw = 1250, Position = new[] { 0.75, 0.9, -0.6 }, Mirror = true });
            s.Rotors.Add(new RotorSpec { Id = "main", Name = "Main rotor", Role = RotorDef.Main, Position = new[] { 0, 2.1, 0 }, TiltDeg = 4, RadiusM = 7.3, Blades = 4, ChordM = 0.53, Rpm = 289, Direction = "ccw" });
            s.Rotors.Add(new RotorSpec { Id = "tail", Name = "Tail rotor", Role = RotorDef.Tail, Position = new[] { 0.3, 1.6, -8.95 }, RadiusM = 1.5, Blades = 4, ChordM = 0.25, Rpm = 1400, Direction = "ccw" });
            s.Cockpit = new CockpitDef { Position = new[] { 0, 0.55, 3.3 } };
            s.Guns.Add(new GunSpec { Id = "gun", Name = "Chin cannon", Position = new[] { 0, -0.75, 3.6 }, CaliberMm = 30 });
            s.Hardpoints.Add(new HardpointSpec { Id = "hp1", Name = "Inner pylon", Position = new[] { 1.3, -0.1, -0.2 }, Mirror = true, Allows = new List<string> { "rockets", "missile-ground", "missile-ir" } });
            s.Hardpoints.Add(new HardpointSpec { Id = "hp2", Name = "Outer pylon", Position = new[] { 2.2, -0.15, -0.2 }, Mirror = true, Allows = new List<string> { "rockets", "missile-ground", "missile-ir" } });
            s.Gear.Add(new GearSpec { Id = "main", Name = "Main wheels", Kind = "main", Position = new[] { 1.0, -0.4, 2.0 }, Mirror = true, StrutLength = 0.9, WheelRadius = 0.32, Retractable = false });
            s.Mass = new MassDef { EmptyKg = 5200, FuelKg = 1150 };
            s.Gear.Add(new GearSpec { Id = "tail", Name = "Tail wheel", Kind = "tail", Position = new[] { 0, 0.47, -7.4 }, Mirror = false, StrutLength = 0.87, WheelRadius = 0.18, Steerable = true, Brakes = false, Retractable = false });
            AddCockpitKit(s, CockpitKits.Helicopter);
            return s;
        }
    }
}
