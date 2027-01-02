using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using Xunit;
using Xunit.Abstractions;

namespace OpenPlane.Core.Tests
{
    public class PartChecksTests
    {
        private readonly ITestOutputHelper _out;
        public PartChecksTests(ITestOutputHelper o) { _out = o; }

        private static List<BuilderNote> Check(PlaneSpec s, IList<MeshData>? source = null)
        {
            var g = DesignGenerator.Generate(s, source ?? new List<MeshData>());
            return PartChecks.Run(s, g, FlightModel.Analyze(g.Design, g.Meshes).CenterOfMass[2]);
        }

        /// <summary>What the builder's Fix button does (build.js, noteFix).</summary>
        private static void Fix(PlaneSpec s, BuilderNote n)
        {
            void By(double[] p) { for (int i = 0; i < 3; i++) p[i] += n.Move![i]; }
            switch (n.Fix)
            {
                case BuilderNote.MoveTo:
                    foreach (string id in n.Items!)
                    {
                        foreach (var x in s.Fuselages.Where(x => x.Id == id)) By(x.Position);
                        foreach (var x in s.Shapes.Where(x => x.Id == id)) { By(x.Position); if (x.Motion != null) By(x.Motion.Pivot); }
                        foreach (var x in s.Wings.Where(x => x.Id == id)) By(x.Root);
                        foreach (var x in s.Engines.Where(x => x.Id == id)) By(x.Position);
                        foreach (var x in s.Gear.Where(x => x.Id == id)) By(x.Position);
                        foreach (var x in s.Hardpoints.Where(x => x.Id == id)) By(x.Position);
                        foreach (var x in s.Guns.Where(x => x.Id == id)) By(x.Position);
                    }
                    break;
                case BuilderNote.AddEngine: s.Engines.Add(new EngineSpec { Id = "new", Name = "Jet engine", Type = EngineSpec.Jet, ThrustKn = 40, DiameterM = n.By!.Value, Position = n.At! }); break;
                case BuilderNote.AddGun: s.Guns.Add(new GunSpec { Id = "new", Name = "Cannon", CaliberMm = 20, Position = n.At! }); break;
                case BuilderNote.Hinge: s.Shapes.First(x => x.Id == n.ItemId).Motion = n.Motion; break;
                case BuilderNote.AllowWeapons: s.Hardpoints.First(x => x.Id == n.ItemId).Allows = new List<string> { "missile-ir" }; break;
                default: Assert.Fail("no fix for: " + n.Message); break;
            }
        }

        /// <summary>The plane is clean, then says this one thing about this part; its Fix makes it clean again.</summary>
        private void Mends(PlaneSpec s, System.Action<PlaneSpec> harm, string id, string says, string level = "warning")
        {
            Assert.Empty(Check(s).Select(n => n.Message)); harm(s);
            var found = Check(s); foreach (var n in found) _out.WriteLine($"{n.ItemId}: {n.Message} -> {n.Fix} {string.Join(" ", n.Move ?? n.At ?? new double[0])}");
            var note = Assert.Single(found); Assert.Equal(id, note.ItemId); Assert.Contains(says, note.Message); Assert.Equal(level, note.Level);
            Fix(s, note); Assert.Empty(Check(s).Select(n => n.Message));
        }

        private static ShapeSpec Box(string id, string name, double x, double y, double z, double w, double h, double l) => new ShapeSpec
        {
            Id = id, Name = name, Position = new[] { x, y, z },
            Vertices = new[] { (-1, -1, -1), (1, -1, -1), (1, 1, -1), (-1, 1, -1), (-1, -1, 1), (1, -1, 1), (1, 1, 1), (-1, 1, 1) }.Select(c => new[] { c.Item1 * w / 2, c.Item2 * h / 2, c.Item3 * l / 2 }).ToList(),
            Faces = new List<int[]> { new[] { 0, 3, 2, 1 }, new[] { 4, 5, 6, 7 }, new[] { 0, 1, 5, 4 }, new[] { 3, 7, 6, 2 }, new[] { 0, 4, 7, 3 }, new[] { 1, 2, 6, 5 } },
        };

        [Fact]
        public void TheFinishedPlanesAreClean()
        {
            var planes = Templates.All.Concat(Templates.Helicopters).Select(t => (t.Name, Spec: t.Create())).Concat(new[] { ("sample trainer", Templates.Trainer()), ("sample fighter", Templates.Fighter()) }).ToList();
            var all = new List<string>();
            foreach (var (name, spec) in planes)
            {
                var g = DesignGenerator.Generate(spec, new List<MeshData>()); double z = FlightModel.Analyze(g.Design, g.Meshes).CenterOfMass[2];
                var t = System.Diagnostics.Stopwatch.StartNew(); var notes = PartChecks.Run(spec, g, z); t.Stop();
                _out.WriteLine($"PLANE {name}: {g.Meshes.Sum(m => m.Triangles.Length / 3)} triangles, {spec.Shapes.Count} shapes, {t.ElapsedMilliseconds} ms, {(notes.Count == 0 ? "clean" : notes.Count + " notes")}");
                foreach (var n in notes) { _out.WriteLine($"   {n.ItemId}: {n.Message} -> {n.Fix} {string.Join(" ", n.Move ?? n.At ?? new double[0])}"); all.Add(name + ": " + n.Message); }
            }
            Assert.Empty(all);
        }

        /// <summary>The drawn-up bomber (only used where the finished file is missing) has a fin that stands off its body: a right alarm.</summary>
        [Fact] public void TheSampleBombersFinIsFound() { var s = Templates.Bomber(); var n = Assert.Single(Check(s)); Assert.Equal("wing3", n.ItemId); Assert.Contains("gap of 18 cm", n.Message); Fix(s, n); Assert.Empty(Check(s)); }
        [Fact] public void AFloatingFinComesBack() => Mends(Templates.Fighter(), s => s.Wings.First(w => w.Id == "wing3").Root[1] += 2, "wing3", "hangs in the air");
        [Fact] public void ATailplaneWithAGapIsClosed() => Mends(Templates.Fighter(), s => { var w = s.Wings.First(x => x.Id == "wing2"); for (int i = 0; i < 40 && Check(s).Count == 0; i++) w.Root[0] += 0.1; }, "wing2", "gap of");
        [Fact] public void ALoosePieceIsSetOnTheBody() => Mends(Templates.Fighter(), s => s.Shapes.Add(Box("s1", "Aerial", 0, 1.6, 0, 0.05, 0.4, 0.3)), "s1", "hangs in the air");
        [Fact] public void ALoosePairIsSetOnTheBody() { var b = Box("s1", "Scoop", 1.1, 0.1, 1, 0.3, 0.3, 1); b.Mirror = true; Mends(Templates.Fighter(), s => s.Shapes.Add(b), "s1", "gap of"); }

        [Fact]
        public void PartsOnALoosePartGoWithIt()
            => Mends(Templates.Fighter(), s => { s.Shapes.Add(Box("s1", "Mast", 0, 2, 0, 0.1, 1, 0.3)); s.Shapes.Add(Box("s2", "Cap", 0, 2.55, 0, 0.05, 0.1, 0.1)); }, "s1", "1 more part");

        /// <summary>Private test craft, when there are any: what the checks say about planes converted from Flyout (a list to read, not a pass mark).</summary>
        [Fact]
        public void WhatTheySayAboutConvertedPlanes()
        {
            var dir = new DirectoryInfo(System.AppContext.BaseDirectory); while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "samples-private", "flyout", "craft"))) dir = dir.Parent;
            if (dir == null) { _out.WriteLine("samples-private not found; skipped."); return; }
            foreach (var folder in Directory.GetFiles(Path.Combine(dir.FullName, "samples-private", "flyout", "craft"), "data.txt", SearchOption.AllDirectories).Select(f => Path.GetDirectoryName(f)!).Take(14))
            {
                try
                {
                    var made = OpenPlane.Core.Flyout.FlyoutConverter.Convert(OpenPlane.Core.Flyout.FlyoutCraft.Load(folder)); var spec = PlaneSpec.Upgrade(SpecFromDesign.Create(made.Design, made.Meshes));
                    var t = System.Diagnostics.Stopwatch.StartNew(); var notes = Check(spec, made.Meshes);
                    _out.WriteLine($"PLANE converted {Path.GetFileName(folder)}: {spec.Fuselages.Count} bodies, {spec.Shapes.Count} shapes, {t.ElapsedMilliseconds} ms, {notes.Count} notes"); foreach (var n in notes) _out.WriteLine($"   {n.ItemId}: {n.Message} -> {n.Fix} {string.Join(" ", n.Move ?? n.At ?? new double[0])}");
                }
                catch (System.Exception e) { _out.WriteLine($"PLANE converted {Path.GetFileName(folder)}: not converted ({e.GetType().Name} {e.Message})"); }
            }
        }

        [Fact] public void AGunFarOffIsMoved() => Mends(Templates.Fighter(), s => s.Guns[0].Position[1] += 2, "gun1", "hangs in the air");
        [Fact] public void AStationFarOffIsMoved() => Mends(Templates.Fighter(), s => s.Hardpoints.First(h => h.Id == "hp3").Position[1] -= 2, "hp3", "hangs in the air");
        [Fact] public void AnInsideStationOutsideIsMoved() => Mends(Templates.Fighter(), s => { var h = s.Hardpoints.First(x => x.Id == "hp3"); h.Internal = true; h.Position = new[] { 2.0, -2.5, 0 }; }, "hp3", "set to be inside");
        [Fact] public void ANozzleGetsItsEngine() => Mends(Templates.Fighter(), s => s.Engines.Clear(), "fus1", "no engine in front of it");
        [Theory, InlineData("fighter"), InlineData("bomber"), InlineData("strike")]
        public void AFinishedPlaneWithoutItsEngineSaysSo(string id)
        {
            var s = Templates.Find(id)!.Create(); int twins = s.Engines.Count; var had = s.Engines[0]; s.Engines.Clear();
            var found = Check(s); foreach (var n in found) _out.WriteLine($"{id} {n.ItemId}: {n.Message} -> {n.Fix} {n.By} {string.Join(" ", n.At ?? n.Move ?? new double[0])}; it had {twins} {had.Name} {had.DiameterM} at {string.Join(" ", had.Position)}");
            Assert.NotEmpty(found); Assert.All(found, n => Assert.Equal(BuilderNote.AddEngine, n.Fix));
        }
        [Fact] public void ADrawnGunGetsAGun() => Mends(Templates.Fighter(), s => { s.Guns.Clear(); s.Shapes.Add(Box("s1", "Gun mouth", 0.5, 0.4, 3.6, 0.2, 0.2, 0.5)); }, "s1", "nothing fires");
        [Fact] public void AHookAtTheNoseGoesToTheTail() => Mends(Templates.Fighter(), s => s.Shapes.Add(Box("s1", "Arrestor hook", 0, -0.5, 3, 0.1, 0.12, 1.5)), "s1", "can't work where it is", "note");

        [Fact]
        public void AStationWithoutWeaponsHasAFix()
        {
            var s = Templates.Fighter(); s.Hardpoints[0].Allows.Clear();
            var n = Assert.Single(DesignGenerator.Generate(s, new List<MeshData>()).Notes.Where(x => x.Message.Contains("doesn't allow any weapons"))); Assert.Equal(BuilderNote.AllowWeapons, n.Fix);
            Fix(s, n); Assert.DoesNotContain(DesignGenerator.Generate(s, new List<MeshData>()).Notes, x => x.Message.Contains("doesn't allow any weapons"));
        }

        private static ShapeSpec Flap(MotionDef m) { var b = Box("s1", "Brake", 0, 0.66, -1, 0.6, 0.04, 1.2); b.Motion = m; return b; }
        private static MotionDef Turn(double amount, double y = 0.66, double z = -0.4, string? on = null) => new MotionDef { Driver = MotionDef.Airbrake, Pivot = new[] { 0, y, z }, Axis = new double[] { 1, 0, 0 }, Amount = amount, AttachedTo = on };

        [Fact] public void AGoodHingeIsLeftAlone() { var s = Templates.Fighter(); s.Shapes.Add(Flap(Turn(50))); Assert.Empty(Check(s).Select(n => n.Message)); }
        [Fact] public void AHingeIntoTheBodyIsTurnedRound() => Mends(Templates.Fighter(), s => s.Shapes.Add(Flap(Turn(-50))), "s1", "swings into the plane");
        [Fact] public void AHingeFarAwayIsBroughtBack() => Mends(Templates.Fighter(), s => s.Shapes.Add(Flap(Turn(20, 9, 5))), "s1", "away from it");
        [Fact] public void AHingeOnAMissingPartIsFreed() => Mends(Templates.Fighter(), s => s.Shapes.Add(Flap(Turn(50, on: "gone"))), "s1", "isn't there any more");
        [Fact] public void AHingeThatTurnsByNothingTurns() => Mends(Templates.Fighter(), s => s.Shapes.Add(Flap(Turn(0))), "s1", "by nothing at all");
    }
}
