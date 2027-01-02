using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Flyout;
using Xunit;

namespace OpenPlane.Core.Tests
{
    /// <summary>A plane with every option set to something unusual keeps all of it: in its file, and reopened from the finished plane alone.</summary>
    public class KeptTests
    {
        private static ShapeSpec Box(string id, double x, double y, double z, double size, MotionDef? motion = null, bool mirror = false)
        {
            double h = size / 2;
            return new ShapeSpec
            {
                Id = id, Name = id, Position = new[] { x, y, z }, Mirror = mirror, Motion = motion, Source = "box",
                Vertices = new List<double[]> { new[] { -h, -h, -h }, new[] { h, -h, -h }, new[] { h, h, -h }, new[] { -h, h, -h }, new[] { -h, -h, h }, new[] { h, -h, h }, new[] { h, h, h }, new[] { -h, h, h } },
                Faces = new List<int[]> { new[] { 0, 3, 2, 1 }, new[] { 4, 5, 6, 7 }, new[] { 0, 1, 5, 4 }, new[] { 2, 3, 7, 6 }, new[] { 1, 2, 6, 5 }, new[] { 0, 4, 7, 3 } },
            };
        }

        private static PlaneSpec Everything()
        {
            var s = Templates.StrikeFighter();
            s.Id = "11111111-2222-3333-4444-555555555555"; s.Name = "Everything"; s.Author = "Tester"; s.Description = "All of it.";
            s.Sensors = new SensorSet { Own = true, Radar = true, RadarRangeKm = 83, RadarAngleDeg = 47, Irst = true, TargetingPod = true, RadarWarning = true, Countermeasures = true, Flares = 77, Jammer = true };
            s.Stealth = new StealthDef { Coating = StealthDef.Partial, HiddenIntakes = true, ShieldedExhaust = true };
            s.Protection = new ProtectionDef { Armor = ProtectionDef.Medium, SelfSealing = true, Cockpit = ProtectionDef.Heavy, Engines = ProtectionDef.Light, Wings = ProtectionDef.None };
            s.Game = new GameDef { PriceM = 41, Rank = 3 };
            s.Handling.GLimit = 7.5; s.Handling.AoaLimitDeg = 24; s.Handling.RollRateDps = 210; s.Handling.PitchAnswer = 1.4; s.Handling.RollAnswer = 0.8; s.Handling.YawAnswer = 1.2; s.Handling.StickSmoothingS = 0.15; s.Handling.Computer = 0.6;
            s.Cockpit!.Open = true; s.Cockpit.Hud = CockpitDef.HudNone; s.Cockpit.Hmd = false;
            s.Cockpit.Stock = new StockCockpitDef { Plane = "Fighter1", Scale = 0.9, Shift = new[] { 0, 0.04, -0.02 }, Interior = false, Dials = false };
            s.Paint.Skin = "riveted"; s.Paint.Wear = 40;
            s.Tanks.Add(new TankSpec { Id = "tank1", Name = "Fuel tank 1", Position = new[] { 0, 0.1, 1.5 }, Kg = 1800 }); s.Tanks.Add(new TankSpec { Id = "tank2", Name = "Fuel tank 2", Position = new[] { 2.6, 0, -1.8 }, Mirror = true, Kg = 900 });
            s.Loadout = new LoadoutDef { Never = new List<string> { WeaponKinds.NeverKinds[0] } };
            var wing = s.Wings.First(w => !w.Vertical && w.Mirror);
            wing.HoldsG = 12.5;
            wing.Section = new WingSection { Camber = 0.03, CamberAt = 0.35, Reflex = 0.01, Sharp = true, TipThickness = 0.05 };
            wing.Swing = new SwingDef { Pivot = new[] { 1.7, 0, -1 }, SweptDeg = 33, Mode = SwingDef.Manual, ForwardMach = 0.5, SweptMach = 1.1 };
            s.Wings.Add(new WingSpec { Id = "stub", Name = "Stub wing", Root = new[] { 0.5, 0.6, 4 }, Span = 1.5, RootChord = 1, TipChord = 0.6, Fold = new FoldDef { At = 0.55, AngleDeg = 95 } });
            foreach (var e in s.Engines) { e.VectoringDeg = 17; e.VectoringYaw = true; }
            foreach (var g in s.Gear.Where(g => g.Mirror)) { g.LegInM = 0.3; g.Wheels = 4; }
            s.Hardpoints[0].Internal = true; s.Hardpoints.Last().Allows = new List<string> { WeaponKinds.IrMissile };
            s.Guns.Add(new GunSpec { Id = "turret", Turret = Turrets.All[1].Key, CaliberMm = 20, Position = new double[] { 0, -1, 4 } });
            s.Guns.Add(new GunSpec { Id = "hidden", HideBarrel = true, CaliberMm = 27, Position = new[] { 0.6, 0.2, 3 }, Mirror = true });
            s.Munitions = new List<MunitionDef> { new MunitionDef { Id = "mun1", Name = "Dart", Kind = MunitionDef.Radar, LengthM = 3.6, SustainShare = 0.4, SustainS = 9, GLimit = 33, Nose = "cone", CanardSpanM = 0.4 } };
            s.Hardpoints.Last().Carries = null;
            s.Instruments.Add(new InstrumentDef
            {
                Id = "own-page", Name = "Own page", Kind = "screen", Reads = InstrumentDef.OwnPage, Pages = new List<string> { InstrumentDef.OwnPage, "nav" }, Position = new[] { 0.3, 0.8, 5 },
                Readouts = new List<ReadoutDef> { new ReadoutDef { Reads = "rpm", X = 0.25, Y = -0.5, Size = 0.2, Bar = true, Bare = true } },
            });
            s.Openings.Add(new OpeningSpec { Id = "row", Name = "Row", Kind = OpeningSpec.Glass, Position = new[] { 0.9, 0.1, 1 }, RotationDeg = 5, WidthM = 0.2, HeightM = 0.31, Corners = 0.4, Taper = 0.2, Lean = -0.1, FrameM = 0.01, DepthM = 0.2, Ribs = true, Count = 3, SpacingM = 0.4, Mirror = true, FrameMaterialId = s.Materials.FirstOrDefault()?.Id });
            s.Shapes.Add(Box("door", 1.2, -1.2, 2, 0.4, new MotionDef { Driver = MotionDef.Gear, Pivot = new[] { 1.4, -1.0, 2 }, Axis = new double[] { 0, 0, 1 }, Amount = 85, From = 0.1, To = 0.6, Seconds = 1.5 }, mirror: true));
            s.Shapes.Add(Box("lamp", 1.25, -1.5, 2, 0.1, new MotionDef { Driver = MotionDef.None, AttachedTo = "door" }, mirror: true));
            s.Shapes.Add(Box("dish", 0, 1.6, -3, 0.5, new MotionDef { Driver = MotionDef.Spin, Pivot = new[] { 0, 1.6, -3 }, Axis = new double[] { 0, 1, 0 }, Amount = 30 }));
            var made = Box("made", 0, 1.2, -2, 0.3);
            made.Recipe = new ShapeRecipe
            {
                Vertices = made.Vertices.ToList(), Faces = made.Faces.ToList(),
                Round = new RoundStep { WidthM = 0.013, Steps = 3, Edges = new List<int[]> { new[] { 0, 1 }, new[] { 5, 6 } } },
                Copies = new CopiesStep { Kind = "ring", Count = 7, SpacingM = 0.21, Along = "round", Degrees = 270, Around = "engine:e1", Follow = false, Places = new List<double[]> { new[] { 0.1, 0.2, 0.3, 0, 0, 0.6, 0.8 } } },
            };
            s.Shapes.Add(made);
            var pipe = Box("pipe", 0.4, 1.1, -1, 0.2);
            pipe.Recipe = new ShapeRecipe { Pipe = new PipeStep { Points = new List<double[]> { new double[] { 0, 0, 0 }, new[] { 0.1, 0, -0.7 } }, Ups = new List<double[]> { new double[] { 0, 1, 0 }, new[] { 0.6, 0.8, 0 } }, WidthM = 0.05, HeightM = 0.011, Sides = 4, Curved = false } };
            s.Shapes.Add(pipe);
            return s;
        }

        private static string Text(PlaneSpec s)
        {
            var j = JObject.Parse(OplanePackage.ToJson(s));
            foreach (var k in new[] { "design_hash", "id", "format" }) j.Remove(k);
            return j.ToString();
        }

        [Fact]
        public void EveryOptionIsInTheFile()
        {
            var spec = Everything();
            var made = DesignGenerator.Generate(spec, new List<MeshData>());
            Assert.DoesNotContain(made.Notes, n => n.Level == "warning" && n.Message.Contains("left out"));
            var path = Path.Combine(Path.GetTempPath(), "kept-" + System.Guid.NewGuid().ToString("N") + ".oplane");
            try
            {
                BuilderPackage.Write(path, spec, made);
                var back = BuilderPackage.Read(path);
                Assert.True(back.FromBuilderData, back.Note);
                var kept = back.Spec.Shapes.Single(x => x.Id == "made").Recipe!;
                Assert.Equal((3, 2, 7, 270.0, "engine:e1", false), (kept.Round!.Steps, kept.Round.Edges!.Count, kept.Copies!.Count, kept.Copies.Degrees, kept.Copies.Around, kept.Copies.Follow));
                Assert.Equal((2, 4, false), (back.Spec.Shapes.Single(x => x.Id == "pipe").Recipe!.Pipe!.Points.Count, back.Spec.Shapes.Single(x => x.Id == "pipe").Recipe!.Pipe!.Sides, back.Spec.Shapes.Single(x => x.Id == "pipe").Recipe!.Pipe!.Curved));
                Assert.Equal(Text(BuilderPackage.Bake(spec, made)), Text(back.Spec));
                // And it makes the same plane again.
                Assert.Equal(OplanePackage.ToJson(made.Design.Wings), OplanePackage.ToJson(DesignGenerator.Generate(back.Spec, back.SourceMeshes).Design.Wings));
            }
            finally { File.Delete(path); }
        }

        [Fact]
        public void AFinishedPlaneReopensWithAllOfIt()
        {
            var one = DesignGenerator.Generate(Everything(), new List<MeshData>());
            var spec = SpecFromDesign.Create(BuilderJson.Clone(one.Design), one.Meshes);
            var two = DesignGenerator.Generate(spec, one.Meshes);
            JToken Part(object? o) => o == null ? JValue.CreateNull() : JToken.Parse(OplanePackage.ToJson(o));
            foreach (var (what, a, b) in new (string, object?, object?)[]
            {
                ("sensors", one.Design.Sensors, two.Design.Sensors), ("stealth", one.Design.Stealth, two.Design.Stealth), ("protection", one.Design.Protection, two.Design.Protection),
                ("game", one.Design.Game, two.Design.Game), ("handling", one.Design.Handling, two.Design.Handling), ("cockpit", one.Design.Cockpit, two.Design.Cockpit),
                ("paint", one.Design.Paint, two.Design.Paint), ("loadout", one.Design.Loadout, two.Design.Loadout), ("munitions", one.Design.Munitions, two.Design.Munitions),
            })
                Assert.True(JToken.DeepEquals(Part(a), Part(b)), what + ":\n" + Part(a) + "\n" + Part(b));
            // Parts may come back in another order.
            List<string> Set<T>(IEnumerable<T> items) => items.Select(i => { var j = (JObject)Part(i); foreach (var k in new[] { "name", "title", "id", "estimated" }) j.Remove(k); return j.ToString(); }).OrderBy(x => x, System.StringComparer.Ordinal).ToList();
            Assert.Equal(Set(one.Design.Engines), Set(two.Design.Engines));
            Assert.Equal(Set(one.Design.Guns), Set(two.Design.Guns));
            Assert.Equal(Set(one.Design.Hardpoints), Set(two.Design.Hardpoints));
            Assert.Equal(Set(one.Design.Gear), Set(two.Design.Gear));
            Assert.Equal(Set(one.Design.Instruments), Set(two.Design.Instruments));
            Assert.Equal(one.Design.Wings.Count, two.Design.Wings.Count);
            Assert.Equal(one.Design.Wings.Count(w => w.Swing != null), two.Design.Wings.Count(w => w.Swing != null));
            Assert.Equal(one.Design.Wings.Count(w => w.FoldDeg != null), two.Design.Wings.Count(w => w.FoldDeg != null));
            Assert.Equal(one.Design.Wings.Count(w => w.Section != null), two.Design.Wings.Count(w => w.Section != null));
            Assert.True(one.Design.Wings.Any(w => w.Swing != null) && one.Design.Wings.Any(w => w.FoldDeg != null) && one.Design.Wings.Any(w => w.Section != null));
            // Every moving piece still moves the same way, and hangs on a piece of the same name.
            string Moves(GeneratedPlane p) => string.Join("\n", p.Meshes.Where(m => m.Motion != null).Select(m =>
            {
                var j = (JObject)Part(m.Motion); j.Remove("parent_mesh");
                return m.Name + (m.Motion!.ParentMesh is int on ? " on " + p.Meshes[on].Name : "") + " " + j.ToString(Newtonsoft.Json.Formatting.None);
            }).OrderBy(x => x, System.StringComparer.Ordinal));
            Assert.True(one.Meshes.Count(m => m.Motion != null) >= 5);
            Assert.Equal(Moves(one), Moves(two));
        }

        [Theory]
        [InlineData("heli-scout")]
        [InlineData("heli-attack")]
        [InlineData("heli-transport")]
        [InlineData("heli-utility")]
        public void AFinishedHelicopterKeepsItsRotorsAndSkids(string id)
        {
            var one = DesignGenerator.Generate(Templates.FindHelicopter(id)!.Create(), new List<MeshData>());
            var spec = SpecFromDesign.Create(BuilderJson.Clone(one.Design), one.Meshes);
            var two = DesignGenerator.Generate(spec, one.Meshes);
            Assert.NotEmpty(one.Design.Rotors);
            Assert.Equal(OplanePackage.ToJson(one.Design.Rotors), OplanePackage.ToJson(two.Design.Rotors));
            Assert.Equal(one.Design.Gear.Count(g => g.Skid), two.Design.Gear.Count(g => g.Skid));
            Assert.Equal(one.Design.Gear.Sum(g => g.SkidLengthM), two.Design.Gear.Sum(g => g.SkidLengthM), 6);
            Assert.Equal(one.Design.Donor, two.Design.Donor);
        }
    }
}
