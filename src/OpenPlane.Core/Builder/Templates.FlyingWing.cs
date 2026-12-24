using System.Collections.Generic;
using OpenPlane.Core.Design;

namespace OpenPlane.Core.Builder
{
    public static partial class Templates
    {
        /// <summary>
        /// A tailless flying wing (the OP-5 Swift): a blended centre body, a 33° swept wing with elevons, split rudders at the
        /// tips for yaw (red, OpenPlane's tail colour, as it has no tail), two buried jets breathing over the top, two internal
        /// bays. On its own airframe it flies tailless; on the default path it rides on its stock plane.
        /// </summary>
        public static PlaneSpec FlyingWing()
        {
            var s = new PlaneSpec { Name = "Flying wing", Paint = new PaintDef { BaseColor = new[] { 0.30, 0.32, 0.35, 1 }, Smoothness = 0.35 } };
            s.Materials.Add(new MaterialDef { Id = "tail", Name = "Tail red", Color = new[] { 1.0, 0.27, 0.22, 1.0 }, Metallic = 0.05, Smoothness = 0.45 });
            // The centre body: wide and flat, the cockpit hump at the front, the engines' humps behind it.
            s.Fuselages.Add(new FuselageSpec
            {
                Id = "body", Name = "Centre body", Sides = 32,
                Rings = new List<FuselageRing>
                {
                    Ring(7.4, -0.10, 0.00, 0.00, 1.0),
                    Ring(6.6, -0.05, 1.20, 0.55, 0.7),
                    Ring(5.0, 0.05, 2.40, 1.05, 0.5),
                    Ring(3.0, 0.10, 3.30, 1.35, 0.4),
                    Ring(0.5, 0.10, 3.60, 1.30, 0.4),
                    Ring(-2.0, 0.05, 3.40, 1.00, 0.5),
                    Ring(-4.0, 0.00, 3.20, 0.62, 0.6),
                    Ring(-5.6, 0.00, 3.05, 0.34, 0.7),
                    Ring(-7.0, 0.00, 2.95, 0.08, 0.9),
                },
            });
            // One hump a side over its engine: a wide, flat intake on top of the body and the exhaust over the tail, hidden from below.
            s.Fuselages.Add(new FuselageSpec
            {
                Id = "hump", Name = "Engine hump", Sides = 28, Mirror = true, Position = new[] { 0.95, 0, 0 }, OpenNose = 1.2, OpenTail = 0.5,
                Rings = new List<FuselageRing>
                {
                    Ring(1.5, 0.64, 1.10, 0.52, 0.5),
                    Ring(0.6, 0.54, 1.22, 0.86, 0.6),
                    Ring(-0.6, 0.42, 1.24, 1.08, 0.75),
                    Ring(-1.8, 0.36, 1.20, 1.06, 0.8),
                    Ring(-3.0, 0.33, 1.06, 1.00, 1.0),
                },
            });
            s.Wings.Add(new WingSpec
            {
                Id = "wing1", Name = "Wing", Root = new[] { 1.5, 0.0, 1.6 }, Span = 9.0, RootChord = 9.0, TipChord = 1.5,
                SweepDeg = 33, DihedralDeg = 1.5, IncidenceDeg = 1.0, TwistDeg = -3, Mirror = true, ThicknessRatio = 0.09,
                Surfaces = new List<SurfaceSpec>
                {
                    // Elevons along the trailing edge (pitch and roll); the split rudders outboard of them yaw it by drag.
                    new SurfaceSpec { Type = "elevon", FromPct = 8, ToPct = 45, ChordPct = 22 },
                    new SurfaceSpec { Type = "elevon", FromPct = 46, ToPct = 76, ChordPct = 24 },
                    new SurfaceSpec { Type = "split-rudder", FromPct = 78, ToPct = 97, ChordPct = 30, MaterialId = "tail" },
                },
            });
            foreach (var x in new[] { 0.95, -0.95 })
                s.Engines.Add(new EngineSpec { Id = x > 0 ? "eng1" : "eng2", Name = "Turbofan", Type = EngineSpec.Jet, ThrustKn = 42, AfterburnerKn = 0, DiameterM = 0.95, Position = new[] { x, 0.35, -1.4 } });
            s.Cockpit = new CockpitDef { Position = new[] { 0, 0.45, 5.0 } };
            s.Hardpoints.Add(new HardpointSpec { Id = "bay1", Name = "Bay, left", Position = new[] { -0.75, -0.45, 0.6 }, Mirror = false, Internal = true, Allows = new List<string> { "missile-ground", "bomb", "missile-radar" } });
            s.Hardpoints.Add(new HardpointSpec { Id = "bay2", Name = "Bay, right", Position = new[] { 0.75, -0.45, 0.6 }, Mirror = false, Internal = true, Allows = new List<string> { "missile-ground", "bomb", "missile-radar" } });
            s.Sensors = new SensorSet { Radar = true, RadarWarning = true, Countermeasures = true, TargetingPod = true };
            s.Handling = new HandlingDef { GLimit = 6, AoaLimitDeg = 20 };
            AddCockpitKit(s, CockpitKits.Glass);
            s.Gear = GearPlacer.AutoPlace(s);
            return s;
        }
    }
}
