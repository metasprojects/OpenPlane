using System.Collections.Generic;
using OpenPlane.Core.Design;

namespace OpenPlane.Core.Builder
{
    public static partial class Templates
    {
        /// <summary>
        /// An assault tilt-rotor: a high wing with a propeller nacelle on each tip that tilts up to hover and forward to fly, an H-tail, an
        /// internal bay and stations on the body's sides, clear of the propellers. Built on the game's tilt-wing.
        /// </summary>
        public static PlaneSpec TiltRotor()
        {
            var s = new PlaneSpec { Name = "Tilt-rotor", Paint = new PaintDef { BaseColor = new[] { 0.37, 0.39, 0.36, 1 }, Smoothness = 0.3 } };
            s.Fuselages.Add(new FuselageSpec
            {
                Id = "fus1", Name = "Fuselage", Sides = 28,
                Rings = new List<FuselageRing>
                {
                    Ring(6.90, -0.38, 0.00, 0.00, 1.0),
                    Ring(6.55, -0.36, 0.72, 0.60, 1.0),
                    Ring(5.60, -0.22, 1.35, 1.22, 0.85),
                    Ring(4.20, 0.00, 1.75, 1.72, 0.6),
                    Ring(2.60, 0.08, 2.00, 1.95, 0.5),
                    Ring(-1.80, 0.08, 2.00, 1.95, 0.5),
                    Ring(-4.00, 0.34, 1.45, 1.45, 0.6),
                    Ring(-6.20, 0.66, 0.75, 0.85, 0.8),
                    Ring(-7.20, 0.78, 0.30, 0.42, 1.0),
                },
            });
            // The wing's root fairing on the roof, and a sponson each side for the main wheels.
            s.Fuselages.Add(new FuselageSpec
            {
                Id = "roof", Name = "Wing fairing", Sides = 24,
                Rings = new List<FuselageRing>
                {
                    Ring(3.20, 0.98, 0.50, 0.10, 1.0),
                    Ring(2.40, 1.08, 1.45, 0.60, 0.7),
                    Ring(-0.20, 1.08, 1.45, 0.60, 0.7),
                    Ring(-1.90, 0.96, 0.60, 0.16, 1.0),
                },
            });
            // One nacelle at each wingtip: it tilts with its propeller. The engine breathes in under the spinner and out at the back.
            s.Fuselages.Add(new FuselageSpec
            {
                Id = "nacelle", Name = "Nacelle", Sides = 28, Mirror = true, Tilts = true, Position = new[] { 5.95, 1.34, 0.8 }, OpenTail = 0.5,
                Rings = new List<FuselageRing>
                {
                    Ring(2.30, 0.00, 0.62, 0.62, 1.0),
                    Ring(2.00, -0.03, 0.82, 0.92, 0.95),
                    Ring(1.10, -0.08, 1.00, 1.24, 0.8),
                    Ring(-0.40, -0.08, 1.00, 1.24, 0.8),
                    Ring(-1.50, -0.02, 0.84, 0.98, 0.9),
                    Ring(-2.10, 0.02, 0.62, 0.66, 1.0),
                },
            });
            s.Wings.Add(new WingSpec
            {
                Id = "wing1", Name = "Wing", Root = new[] { 0.5, 1.20, 2.15 }, Span = 5.2, RootChord = 2.45, TipChord = 2.15,
                SweepDeg = -4, DihedralDeg = 1.5, IncidenceDeg = 2.0, Mirror = true, ThicknessRatio = 0.17,
                Section = new WingSection { Camber = 0.03, CamberAt = 0.4 },
                Surfaces = new List<SurfaceSpec>
                {
                    new SurfaceSpec { Type = "flap", FromPct = 6, ToPct = 48, ChordPct = 26 },
                    new SurfaceSpec { Type = "aileron", FromPct = 50, ToPct = 88, ChordPct = 26 },
                },
            });
            s.Wings.Add(new WingSpec
            {
                Id = "wing2", Name = "Tailplane", Root = new[] { 0.15, 0.95, -5.45 }, Span = 1.95, RootChord = 1.35, TipChord = 1.2,
                SweepDeg = 4, Mirror = true, ThicknessRatio = 0.1,
                Surfaces = new List<SurfaceSpec> { new SurfaceSpec { Type = "elevator", FromPct = 4, ToPct = 94, ChordPct = 42 } },
            });
            s.Wings.Add(new WingSpec
            {
                Id = "wing3", Name = "Fins", Root = new[] { 2.12, 0.35, -5.35 }, Span = 1.9, RootChord = 1.70, TipChord = 1.05,
                SweepDeg = 18, Vertical = true, Mirror = true, ThicknessRatio = 0.1,
                Surfaces = new List<SurfaceSpec> { new SurfaceSpec { Type = "rudder", FromPct = 4, ToPct = 96, ChordPct = 34 } },
            });
            s.Engines.Add(new EngineSpec
            {
                Id = "eng1", Name = "Tilting turboprop", Type = EngineSpec.Prop, Variant = "turboprop", PowerKw = 1550, PropDiameterM = 7.8, DiameterM = 0.8,
                Position = new[] { 5.95, 1.34, 3.35 }, Mirror = true, Hover = true,
            });
            s.Cockpit = new CockpitDef { Position = new[] { 0, 0.72, 4.05 } };
            s.Hardpoints.Add(new HardpointSpec { Id = "hp1", Name = "Side station", Position = new[] { 1.28, -0.55, 0.9 }, Mirror = true, Allows = new List<string> { "missile-ground", "rockets", "bomb" } });
            s.Hardpoints.Add(new HardpointSpec { Id = "bay1", Name = "Belly bay", Position = new[] { 0, -0.55, -0.4 }, Mirror = false, Internal = true, Allows = new List<string> { "bomb", "missile-ground" } });
            s.Sensors = new SensorSet { RadarWarning = true, Countermeasures = true, TargetingPod = true };
            s.Handling = new HandlingDef { GLimit = 4 };
            AddCockpitKit(s, CockpitKits.Glass);
            RedTail(s, "wing3");
            s.Gear = GearPlacer.AutoPlace(s);
            return s;
        }
    }
}
