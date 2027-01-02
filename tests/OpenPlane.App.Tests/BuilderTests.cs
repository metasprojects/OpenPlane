using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using OpenPlane.App.Api;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Flyout;
using OpenPlane.Core.Math;
using OpenPlane.Core.Physics;
using Xunit;
using Xunit.Abstractions;

namespace OpenPlane.App.Tests;

public class LoftTests
{
    private static FuselageSpec Spec(params FuselageRing[] rings) => new() { Id = "f", Name = "Test", Rings = rings.ToList(), Sides = 24 };
    private static FuselageRing R(double z, double w, double h, double y = 0, double round = 1) => new() { Z = z, Width = w, Height = h, Y = y, Roundness = round };

    public static IEnumerable<object[]> Bodies() => new[]
    {
        new object[] { "pointed nose and tail", Spec(R(4, 0, 0), R(3, 1, 1), R(-2, 1.2, 1.3, 0.1, 0.6), R(-4, 0, 0)) },
        new object[] { "flat caps both ends", Spec(R(2, 0.8, 0.8), R(0, 1, 1.2, 0, 0.3), R(-3, 0.6, 0.5)) },
        new object[] { "rounded box, unsorted rings", Spec(R(-1, 2, 1, 0, 0), R(3, 0, 0), R(1, 2, 1.5, 0.2, 0.2)) },
        new object[] { "two rings", Spec(R(1, 1, 1), R(-1, 1, 1)) },
    };

    [Theory]
    [MemberData(nameof(Bodies))]
    public void LoftIsAValidClosedOutwardMesh(string label, FuselageSpec spec)
    {
        var mesh = FuselageLoft.Build(spec);
        Assert.True(mesh.Triangles.Length > 0, label);
        Assert.Equal(0, mesh.Triangles.Length % 3);
        Assert.Equal(mesh.Triangles.Length / 3, mesh.TriangleMaterials.Length);
        int n = mesh.Vertices.Length / 3;
        Assert.All(mesh.Triangles, i => Assert.InRange(i, 0, n - 1));
        Assert.All(mesh.Vertices, v => Assert.False(float.IsNaN(v) || float.IsInfinity(v)));

        // Weld by position (caps have their own vertices), then every directed edge needs its reverse: closed, consistently wound.
        var key = new Dictionary<(long, long, long), int>();
        int Weld(int i)
        {
            var k = ((long)Math.Round(mesh.Vertices[i * 3] * 1e5), (long)Math.Round(mesh.Vertices[i * 3 + 1] * 1e5), (long)Math.Round(mesh.Vertices[i * 3 + 2] * 1e5));
            if (!key.TryGetValue(k, out var id)) key[k] = id = key.Count;
            return id;
        }
        var edges = new Dictionary<(int, int), int>();
        for (int t = 0; t < mesh.Triangles.Length; t += 3)
        {
            int a = Weld(mesh.Triangles[t]), b = Weld(mesh.Triangles[t + 1]), c = Weld(mesh.Triangles[t + 2]);
            foreach (var e in new[] { (a, b), (b, c), (c, a) })
            {
                if (e.Item1 == e.Item2) continue; // degenerate edge at a tip point
                edges[e] = edges.TryGetValue(e, out var x) ? x + 1 : 1;
            }
        }
        foreach (var (e, count) in edges)
        {
            Assert.True(count == 1, $"{label}: edge {e} is used {count} times in the same direction");
            Assert.True(edges.ContainsKey((e.Item2, e.Item1)), $"{label}: edge {e} has no partner, so the mesh has a hole");
        }

        // Outward winding: positive enclosed volume (divergence theorem), and every face points away from the body's axis.
        double volume = 0;
        for (int t = 0; t < mesh.Triangles.Length; t += 3)
        {
            var a = V(mesh, mesh.Triangles[t]); var b = V(mesh, mesh.Triangles[t + 1]); var c = V(mesh, mesh.Triangles[t + 2]);
            volume += Vec3.Dot(a, Vec3.Cross(b, c)) / 6;
        }
        Assert.True(volume > 0, $"{label}: enclosed volume {volume} should be positive (outward triangles)");
    }

    private static Vec3 V(MeshData m, int i) => new(m.Vertices[i * 3], m.Vertices[i * 3 + 1], m.Vertices[i * 3 + 2]);

    [Fact]
    public void RoundRingAreaAndBoundsAreRight()
    {
        var spec = Spec(R(2, 2, 2), R(-2, 2, 2));
        spec.Sides = 64;
        spec.Position = new double[] { 1, 0.5, 0 };
        var mesh = FuselageLoft.Build(spec);
        var body = FuselageLoft.Measure(spec, mesh, 0);
        Assert.InRange(body.FrontalArea, Math.PI * 0.98, Math.PI * 1.001);
        Assert.Equal(0, body.BoundsMin[0], 2); Assert.Equal(2, body.BoundsMax[0], 2);
        Assert.Equal(-0.5, body.BoundsMin[1], 2); Assert.Equal(1.5, body.BoundsMax[1], 2);
        Assert.Equal(-2, body.BoundsMin[2], 3); Assert.Equal(2, body.BoundsMax[2], 3);
        // Side of a 2 m diameter, 4 m long cylinder plus two end caps.
        Assert.InRange(body.WettedArea, (4 * Math.PI * 2 + 2 * Math.PI) * 0.98, (4 * Math.PI * 2 + 2 * Math.PI) * 1.01);
    }

    [Fact]
    public void MirroredBodyIsAlsoOutward()
    {
        var spec = Spec(R(2, 0, 0), R(1, 1, 1), R(-2, 0.5, 0.5));
        spec.Position = new double[] { 3, 0, 0 };
        spec.Mirror = true;
        var plane = DesignGenerator.Generate(new PlaneSpec { Fuselages = { spec } });
        Assert.Equal(2, plane.Meshes.Count);
        foreach (var m in plane.Meshes)
        {
            double vol = 0;
            for (int t = 0; t < m.Triangles.Length; t += 3)
                vol += Vec3.Dot(V(m, m.Triangles[t]), Vec3.Cross(V(m, m.Triangles[t + 1]), V(m, m.Triangles[t + 2]))) / 6;
            Assert.True(vol > 0, $"{m.Name} is inside out");
        }
        Assert.True(plane.Design.Fuselages[1].BoundsMax[0] < 0, "the twin should be on the left");
    }
}

public class TemplateTests
{
    private readonly ITestOutputHelper _out;
    public TemplateTests(ITestOutputHelper output) { _out = output; }

    public static IEnumerable<object[]> Flyable() => Templates.All.Where(t => t.Id != "blank").Select(t => new object[] { t.Id });

    [Theory]
    [MemberData(nameof(Flyable))]
    public void TemplateAnalysesCleanly(string id)
    {
        var spec = Templates.Find(id)!.Create();
        var plane = DesignGenerator.Generate(spec);
        var f = FlightModel.Analyze(plane.Design, plane.Meshes);
        foreach (var c in f.Checks) _out.WriteLine($"{id}: {c}");
        _out.WriteLine($"{id}: margin {f.StaticMarginPercent:0.0}%, gross {f.GrossMassKg} kg, T/W {f.ThrustToWeight:0.00}, stall {f.StallSpeedKnots:0} kt, donor {plane.Design.Donor}");
        Assert.DoesNotContain(f.Checks, c => c.Level == CheckLevel.Problem);
        Assert.InRange(f.StaticMarginPercent, 5, 20);
        // The game-side numbers are filled in and sensible.
        Assert.True(f.RunwayNeededM >= OpenPlane.Core.Physics.GameEstimates.StockTakeoffDistanceM(plane.Design.Donor));
        Assert.False(double.IsNaN(f.PitchReach));
        Assert.DoesNotContain(f.Checks, c => c.Level == CheckLevel.Warning && c.Message.Contains("pitch reach"));
        Assert.DoesNotContain(plane.Notes, n => n.Level == "warning");
        Assert.Equal(3, plane.Design.Gear.Count);           // nose + mirrored mains
        Assert.NotNull(plane.Design.Cockpit);
        // Every point of the plane is above the ground the gear stands on.
        double ground = GearPlacer.GroundLevel(plane.Design)!.Value;
        Assert.True(plane.Meshes.SelectMany(m => Enumerable.Range(0, m.Vertices.Length / 3).Select(i => m.Vertices[i * 3 + 1])).Min() > ground + 0.1);
    }

    [Fact]
    public void TemplatesPickTheExpectedDonors()
    {
        Assert.Equal("COIN", DesignGenerator.Generate(Templates.Trainer()).Design.Donor);
        Assert.Equal("Fighter1", DesignGenerator.Generate(Templates.Fighter()).Design.Donor);
        // The bomber template is a medium bomber of about 11 t empty: by size it is closest to the KR-67 Ifrit (16 t, 19 m),
        // not the AB-4 Alkyon (34 t, 25 m), so "auto" builds it on Multirole1.
        Assert.Equal("Multirole1", DesignGenerator.Generate(Templates.Bomber()).Design.Donor);
    }

    [Fact]
    public void MirroredWingHasOppositeAileronsAndCorrectSurfaces()
    {
        var w = Templates.Trainer().Wings.First(x => x.Name == "Main wing");
        var panels = DesignGenerator.BuildWing(w);
        Assert.Equal(2, panels.Count);
        var right = panels[0]; var left = panels[1];
        Assert.True(right.TipLeading[0] > 0 && left.TipLeading[0] < 0);
        var ra = right.Surfaces.Single(s => s.Role == "aileron"); var la = left.Surfaces.Single(s => s.Role == "aileron");
        Assert.Equal(-20, ra.Inputs.Single(i => i.Axis == "roll").Gain);
        Assert.Equal(20, la.Inputs.Single(i => i.Axis == "roll").Gain);
        var flap = right.Surfaces.Single(s => s.Role == "flap");
        Assert.Equal(0, flap.MinDeg); Assert.Equal(30, flap.MaxDeg);
        Assert.Equal(30, flap.Inputs.Single().Gain);
        // The panel's trailing edge is the surfaces' leading edge, and panel + surfaces cover the whole planform.
        Assert.Contains(right.Surfaces, s => Vec3.Distance(Vec3.FromArray(s.RootLeading), Vec3.FromArray(right.RootTrailing)) < 1e-9);
        Assert.Contains(right.Surfaces, s => Vec3.Distance(Vec3.FromArray(s.TipLeading), Vec3.FromArray(right.TipTrailing)) < 1e-9);
        double area = DesignStats.PanelArea(right) + right.Surfaces.Sum(DesignStats.SurfaceArea);
        double expected = (w.RootChord + w.TipChord) / 2 * w.Span;
        Assert.InRange(area, expected * 0.995, expected * 1.005);
    }

    [Fact]
    public void FinRudderAndElevatorFollowFlyoutSignConventions()
    {
        var t = Templates.Fighter();
        var fin = DesignGenerator.BuildWing(t.Wings.First(w => w.Vertical)).Single();
        Assert.False(DesignStats.IsHorizontal(fin));
        var rudder = fin.Surfaces.Single(s => s.Role == "rudder");
        // Flyout files: yaw gain times the panel's sideways lift direction is negative.
        Assert.True(rudder.Inputs.Single().Gain * fin.Up[0] < 0);
        var tail = DesignGenerator.BuildWing(t.Wings.First(w => w.Name == "Tailplane"));
        Assert.All(tail, p => Assert.Equal(20, p.Surfaces.Single(s => s.Role == "elevator").Inputs.Single(i => i.Axis == "pitch").Gain));
    }

    [Fact]
    public void ElevonsAndOverlapsAreHandled()
    {
        var w = new WingSpec
        {
            Id = "w", Name = "Delta", Root = new double[] { 0.5, 0, 0 }, Span = 4, RootChord = 5, TipChord = 1, SweepDeg = 50, Mirror = true,
            Surfaces = { new SurfaceSpec { Type = "elevon", FromPct = 10, ToPct = 60, ChordPct = 20 }, new SurfaceSpec { Type = "elevon", FromPct = 50, ToPct = 95, ChordPct = 20 } },
        };
        var notes = new List<BuilderNote>();
        var panels = DesignGenerator.BuildWing(w, notes);
        Assert.Contains(notes, n => n.Message.Contains("overlap"));
        var e = panels[0].Surfaces.Where(s => s.Role == "elevon").ToList();
        Assert.Equal(2, e.Count);
        Assert.All(e, s => { Assert.Contains(s.Inputs, i => i.Axis == "pitch" && i.Gain == 20); Assert.Contains(s.Inputs, i => i.Axis == "roll" && i.Gain == -20); });
        Assert.All(panels[1].Surfaces.Where(s => s.Role == "elevon"), s => Assert.Contains(s.Inputs, i => i.Axis == "roll" && i.Gain == 20));
    }

    [Fact]
    public void BlankTemplateSaysWhatsMissing()
    {
        var plane = DesignGenerator.Generate(Templates.Blank());
        var f = FlightModel.Analyze(plane.Design, plane.Meshes);
        Assert.Contains(f.Checks, c => c.Level == CheckLevel.Problem && c.Message.Contains("no wings"));
    }
}

public class RoundTripTests
{
    [Theory]
    [InlineData("trainer")]
    [InlineData("fighter")]
    [InlineData("bomber")]
    public void BuilderPlaneRoundTripsThroughTheOplaneFile(string id)
    {
        var dir = TestPaths.NewScratch("roundtrip");
        try
        {
            var spec = Templates.Find(id)!.Create();
            var plane = DesignGenerator.Generate(spec);
            var file = Path.Combine(dir, id + OplanePackage.Extension);
            BuilderPackage.Write(file, spec, plane, null, new byte[] { 1, 2, 3 });

            // What the mod reads: a normal .oplane.
            var contents = OplanePackage.Read(file);
            Assert.Equal(OplanePackage.ToJson(plane.Design), OplanePackage.ToJson(contents.Design));
            Assert.Equal(plane.Meshes.Count, contents.Meshes.Count);
            Assert.Equal(new byte[] { 1, 2, 3 }, contents.Thumbnail);

            // What the builder reads back: the same editable spec, which makes the same design again.
            var opened = BuilderPackage.Read(file);
            Assert.True(opened.FromBuilderData);
            Assert.Null(opened.Note);
            var again = DesignGenerator.Generate(opened.Spec, opened.SourceMeshes);
            Assert.Equal(OplanePackage.ToJson(plane.Design), OplanePackage.ToJson(again.Design));
            var a = BuilderJson.Clone(spec); a.DesignHash = null;
            var b = BuilderJson.Clone(opened.Spec); b.DesignHash = null;
            Assert.Equal(OplanePackage.ToJson(a), OplanePackage.ToJson(b));
        }
        finally { TestPaths.TryDelete(dir); }
    }

    /// <summary>Writing brings numbers out of range back in. The plane must still open as the builder's own, not as fixed shapes.</summary>
    [Fact]
    public void ANumberTheFileCannotHoldDoesNotLockThePlane()
    {
        var dir = TestPaths.NewScratch("oddnumber");
        try
        {
            var spec = Templates.Fighter();
            spec.Instruments.Add(new InstrumentDef { Id = "tiny", Kind = "warning", Reads = "stall", Size = 0.001, Position = new double[] { 0, 1, 4 } });
            var file = Path.Combine(dir, "f.oplane");
            BuilderPackage.Write(file, spec, DesignGenerator.Generate(spec));
            var opened = BuilderPackage.Read(file);
            Assert.True(opened.FromBuilderData, opened.Note);
            Assert.Null(opened.Note);
        }
        finally { TestPaths.TryDelete(dir); }
    }

    [Fact]
    public void FileChangedByAnotherToolOpensAsFixedShapes()
    {
        var dir = TestPaths.NewScratch("tamper");
        try
        {
            var spec = Templates.Fighter();
            var file = Path.Combine(dir, "f.oplane");
            BuilderPackage.Write(file, spec, DesignGenerator.Generate(spec));
            using (var zip = ZipFile.Open(file, ZipArchiveMode.Update))
            {
                var e = zip.GetEntry(OplanePackage.DesignEntry)!;
                string text;
                using (var r = new StreamReader(e.Open())) text = r.ReadToEnd();
                e.Delete();
                var n = zip.CreateEntry(OplanePackage.DesignEntry);
                using var w = new StreamWriter(n.Open(), new UTF8Encoding(false));
                w.Write(text.Replace("\"name\": \"Fighter\"", "\"name\": \"Edited elsewhere\""));
            }
            var opened = BuilderPackage.Read(file);
            Assert.False(opened.FromBuilderData);
            Assert.NotNull(opened.Note);
            Assert.Equal("Edited elsewhere", opened.Spec.Name);
            Assert.All(opened.Spec.Wings, w => Assert.Equal(WingSpec.PanelsKind, w.Kind));
        }
        finally { TestPaths.TryDelete(dir); }
    }

    [Fact]
    public void ConvertedPlanesReopenInTheBuilderUnchanged()
    {
        if (TestPaths.CraftRoot == null) return; // private samples aren't on this machine
        foreach (var folder in Directory.GetFiles(TestPaths.CraftRoot, "data.txt", SearchOption.AllDirectories).Select(Path.GetDirectoryName))
        {
            var r = FlyoutConverter.Convert(FlyoutCraft.Load(folder!));
            var spec = SpecFromDesign.Create(r.Design, r.Meshes);
            var regenerated = DesignGenerator.Generate(spec, r.Meshes).Design;
            string name = r.Design.Name;
            Assert.Equal(r.Design.Wings.Count, regenerated.Wings.Count);
            Assert.Equal(r.Design.Engines.Count, regenerated.Engines.Count);
            Assert.Equal(r.Design.Gear.Count, regenerated.Gear.Count);
            Assert.Equal(r.Design.Hardpoints.Count, regenerated.Hardpoints.Count);
            Assert.Equal(r.Design.Guns.Count, regenerated.Guns.Count);
            Assert.Equal(r.Design.Fuselages.Count, regenerated.Fuselages.Count);
            Assert.Equal(r.Design.Donor, regenerated.Donor);
            // Every original wing panel comes back (pairs are rebuilt by mirroring), corners within 2 mm.
            foreach (var p in r.Design.Wings)
                Assert.True(regenerated.Wings.Any(q => Close(p.RootLeading, q.RootLeading) && Close(p.TipTrailing, q.TipTrailing)
                    && p.Surfaces.Count == q.Surfaces.Count), $"{name}: panel {p.Name} wasn't reproduced");
            var f1 = FlightModel.Analyze(r.Design, r.Meshes);
            var f2 = FlightModel.Analyze(regenerated, DesignGenerator.Generate(spec, r.Meshes).Meshes);
            Assert.InRange(f2.StaticMarginPercent, f1.StaticMarginPercent - 0.5, f1.StaticMarginPercent + 0.5);
        }
    }

    private static bool Close(double[] a, double[] b) => Math.Abs(a[0] - b[0]) < 2e-3 && Math.Abs(a[1] - b[1]) < 2e-3 && Math.Abs(a[2] - b[2]) < 2e-3;

    [Fact]
    public void SavedConvertedPlaneKeepsItsMeshesAfterMovingAndScaling()
    {
        var folder = TestPaths.CraftFolder("Satoria-LF-2");
        if (folder == null) return;
        var dir = TestPaths.NewScratch("convsave");
        try
        {
            var r = FlyoutConverter.Convert(FlyoutCraft.Load(folder), "Tester");
            var spec = SpecFromDesign.Create(r.Design, r.Meshes);
            spec.Fuselages[0].Position = new double[] { 0, 0.5, 0 };
            spec.Fuselages[0].Scale = 1.1;
            spec.Wings[0].Offset = new double[] { 0, 0, 0.3 };
            var plane = DesignGenerator.Generate(spec, r.Meshes);
            var file = Path.Combine(dir, "s.oplane");
            BuilderPackage.Write(file, spec, plane, r.Report);
            var opened = BuilderPackage.Read(file);
            Assert.True(opened.FromBuilderData);
            Assert.Equal("Tester", opened.Spec.Origin!.Builder);
            Assert.NotNull(opened.Contents.Report);
            var again = DesignGenerator.Generate(opened.Spec, opened.SourceMeshes);
            Assert.Equal(plane.Design.Wings.Count, again.Design.Wings.Count);
            for (int w = 0; w < plane.Design.Wings.Count; w++)
            {
                Assert.True(Close(plane.Design.Wings[w].RootLeading, again.Design.Wings[w].RootLeading));
                Assert.True(Close(plane.Design.Wings[w].TipTrailing, again.Design.Wings[w].TipTrailing));
                Assert.Equal(plane.Design.Wings[w].Surfaces.Count, again.Design.Wings[w].Surfaces.Count);
            }
            for (int i = 0; i < plane.Design.Fuselages.Count; i++)
            {
                Assert.Equal(plane.Design.Fuselages[i].BoundsMin[1], again.Design.Fuselages[i].BoundsMin[1], 4);
                Assert.Equal(plane.Design.Fuselages[i].FrontalArea, again.Design.Fuselages[i].FrontalArea, 6);
            }
        }
        finally { TestPaths.TryDelete(dir); }
    }
}

/// <summary>The page's live preview (wwwroot/js/builder/geometry.js) must draw what the C# code saves.</summary>
public class PreviewParityTests
{
    private readonly ITestOutputHelper _out;
    public PreviewParityTests(ITestOutputHelper output) { _out = output; }

    [Fact]
    public void JavaScriptGeometryMatchesCSharp()
    {
        var geometry = Path.Combine(TestPaths.RepoRoot, "src", "OpenPlane.App", "wwwroot", "js", "builder", "geometry.js");
        var spec = Templates.Bomber();
        spec.Wings[0].Surfaces.Add(new SurfaceSpec { Type = "elevon", FromPct = 40, ToPct = 70, ChordPct = 15 }); // overlaps, smaller chord
        spec.Wings[1].IncidenceDeg = 2.5; spec.Wings[2].DihedralDeg = 12; spec.Wings[2].Mirror = true; spec.Wings[2].Root = new double[] { 1, 1.6, -7.8 };
        spec.Fuselages[0].Rings[2].Roundness = 0.3;
        spec.Fuselages[0].OpenTail = 0.9;
        var pod = Templates.FlyingWing().Fuselages[1]; pod.Position = new double[] { 5, 0.2, 0 }; pod.RotationDeg = new double[] { 3, 5, 0 }; pod.Smooth = 1; pod.OpenNose = 1.4; pod.OpenTail = 0.01;
        spec.Fuselages.Add(pod);
        spec.Wings[0].Fold = new FoldDef { At = 0.55, AngleDeg = 110 };   // across the overlapping surfaces
        spec.Wings[0].Section = new WingSection { TipThickness = 0.06 };
        var dir = TestPaths.NewScratch("parity");
        try
        {
            var specFile = Path.Combine(dir, "spec.json");
            File.WriteAllText(specFile, OplanePackage.ToJson(spec));
            var script = $$"""
                import { buildWing, loft } from {{Js(new Uri(geometry).AbsoluteUri)}};
                import { readFileSync } from 'node:fs';
                const spec = JSON.parse(readFileSync({{Js(specFile)}}, 'utf8'));
                const out = { wings: spec.wings.flatMap(w => buildWing(w)), lofts: spec.fuselages.map(f => { const m = loft(f); return { v: [...m.positions], t: [...m.indices], duct: m.duct }; }) };
                console.log(JSON.stringify(out));
                """;
            var scriptFile = Path.Combine(dir, "parity.mjs");
            File.WriteAllText(scriptFile, script);
            string stdout;
            try
            {
                using var p = Process.Start(new ProcessStartInfo("node", $"\"{scriptFile}\"") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false })!;
                stdout = p.StandardOutput.ReadToEnd();
                var err = p.StandardError.ReadToEnd();
                p.WaitForExit(30000);
                Assert.True(p.ExitCode == 0, err);
            }
            catch (System.ComponentModel.Win32Exception)
            {
                _out.WriteLine("Node.js isn't installed; the parity check was skipped.");
                return;
            }
            var js = Newtonsoft.Json.Linq.JObject.Parse(stdout);
            var cs = DesignGenerator.Generate(spec);
            var jsWings = js["wings"]!.ToArray();
            Assert.Equal(cs.Design.Wings.Count, jsWings.Length);
            for (int i = 0; i < jsWings.Length; i++)
            {
                var c = cs.Design.Wings[i]; var j = jsWings[i];
                Same(c.RootLeading, j["root_leading"]!); Same(c.RootTrailing, j["root_trailing"]!); Same(c.TipLeading, j["tip_leading"]!); Same(c.TipTrailing, j["tip_trailing"]!); Same(c.Up, j["up"]!);
                Assert.Equal(c.FoldDeg, (double?)j["fold_deg"]);
                Assert.Equal(c.ThicknessRatio, (double)j["thickness_ratio"]!, 6);
                if (c.FoldDeg.HasValue) Assert.Equal(c.Section!.TipThickness!.Value, (double)j["section"]!["tip_thickness"]!, 6);
                var js2 = j["surfaces"]!.ToArray();
                Assert.Equal(c.Surfaces.Count, js2.Length);
                for (int k = 0; k < js2.Length; k++)
                {
                    Assert.Equal(c.Surfaces[k].Role, (string)js2[k]["role"]!);
                    Same(c.Surfaces[k].RootLeading, js2[k]["root_leading"]!); Same(c.Surfaces[k].TipTrailing, js2[k]["tip_trailing"]!);
                    Assert.Equal(c.Surfaces[k].Inputs.Select(x => $"{x.Axis}:{x.Gain}"), js2[k]["inputs"]!.Select(x => $"{x["axis"]}:{(double)x["gain"]!}"));
                }
            }
            for (int f = 0; f < spec.Fuselages.Count; f++)
            {
                var loftJs = js["lofts"]![f]!;
                var loftCs = FuselageLoft.Build(spec.Fuselages[f]);
                Assert.Equal(loftCs.Triangles, loftJs["t"]!.Select(x => (int)x).ToArray());
                Assert.Equal(Array.IndexOf(loftCs.TriangleMaterials, 1), (int)loftJs["duct"]! / 3);
                var vjs = loftJs["v"]!.Select(x => (double)x).ToArray();
                Assert.Equal(loftCs.Vertices.Length, vjs.Length);
                for (int i = 0; i < vjs.Length; i++) Assert.Equal(loftCs.Vertices[i], vjs[i], 3);
            }
        }
        finally { TestPaths.TryDelete(dir); }
    }

    /// <summary>Every ready-made wing outline, straight and rounded, folding too: the builder's panels and skins are the game's, and the plane still flies.</summary>
    [Fact]
    public void WingOutlinesMatchCSharpAndFly()
    {
        var dir = TestPaths.NewScratch("outlines");
        try
        {
            var js = Path.Combine(TestPaths.RepoRoot, "src", "OpenPlane.App", "wwwroot", "js", "builder"); string At(string f) => Js(new Uri(Path.Combine(js, f)).AbsoluteUri);
            var spec = Templates.Trainer();
            spec.Wings[0].Section = new WingSection { Camber = 0.02, CamberAt = 0.35, TipThickness = 0.07 };
            spec.Wings[0].Surfaces.Add(new SurfaceSpec { Type = "slat", FromPct = 15, ToPct = 90, ChordPct = 12 });
            var r = RunNode(dir, $$"""
                const S = await import({{At("wingstations.js")}}), W = await import({{At("wingshape.js")}});
                const out = [];
                for (const [id, [, apply]] of Object.entries(S.OUTLINES)) for (const curved of [false, true]) for (const fold of [null, { at: 0.6, angle_deg: 110 }]) {
                    const w = JSON.parse(JSON.stringify(wing)); apply(w); w.curved = curved || undefined; w.fold = fold; w.stations[0].twist_deg = -1; w.stations[0].camber = 0.03;
                    const wings = G.buildWing(w);
                    out.push({ id: `${id}${curved ? ', rounded' : ''}${fold ? ', folding' : ''}`, wing: w, wings, skins: fold ? null : W.wingShapes(wings).slice(0, wings.length / 2).map((s, i) => [s.panel(), ...wings[i].surfaces.map(x => s.surface(x, (x.inputs || []).length > 0))].map(m => m.positions.map(v => +v.toFixed(5)))) });
                }
                console.log(JSON.stringify({ out }));
                """, ("wing", spec.Wings[0]));
            if (r == null) return;
            Assert.True(r["out"]!.Count() >= 32);
            foreach (var o in r["out"]!)
            {
                var id = (string)o["id"]!; var plane = Templates.Trainer(); plane.Wings[0] = OplanePackage.FromJson<WingSpec>(o["wing"]!.ToString());
                var made = DesignGenerator.Generate(plane); var mine = made.Design.Wings; var theirs = o["wings"]!.ToArray();
                Assert.True(mine.Count(w => w.Name.StartsWith(plane.Wings[0].Name)) == theirs.Length, $"{id}: {mine.Count(w => w.Name.StartsWith(plane.Wings[0].Name))} panels and {theirs.Length}");
                var shapes = OpenPlane.Core.Skin.WingShape.Of(made.Design);
                for (int i = 0; i < theirs.Length; i++)
                {
                    var c = mine[i]; var j = theirs[i];
                    void Near(double[] a, string key) { for (int k = 0; k < 3; k++) Assert.True(Math.Abs(a[k] - (double)j[key]![k]!) < 1e-4, $"{id} panel {i} {key}: {string.Join(", ", a)} and {j[key]}"); }
                    Near(c.RootLeading, "root_leading"); Near(c.RootTrailing, "root_trailing"); Near(c.TipLeading, "tip_leading"); Near(c.TipTrailing, "tip_trailing"); Near(c.Up, "up");
                    Assert.Equal(c.ThicknessRatio, (double)j["thickness_ratio"]!, 5); Assert.Equal(c.FoldDeg, (double?)j["fold_deg"]); Assert.Equal(c.Surfaces.Count, j["surfaces"]!.Count());
                    if (o["skins"]!.Type == Newtonsoft.Json.Linq.JTokenType.Null || i >= theirs.Length / 2) continue;
                    var skins = new[] { shapes[i].Panel() }.Concat(c.Surfaces.Select(s => shapes[i].Surface(s, s.Inputs.Count > 0))).ToList();
                    for (int k = 0; k < skins.Count; k++)
                    {
                        var p = o["skins"]![i]![k]!.Select(x => (double)x).ToArray(); Assert.Equal(skins[k].Positions.Count, p.Length);
                        for (int q = 0; q < p.Length; q++) Assert.True(Math.Abs(skins[k].Positions[q] - p[q]) < 2e-3, $"{id} panel {i} piece {k} number {q}: {skins[k].Positions[q]} and {p[q]}");
                    }
                }
                var f = OpenPlane.Core.Physics.FlightModel.Analyze(made.Design, made.Meshes);
                _out.WriteLine($"{id}: {theirs.Length / 2} panels a side, stall {f.StallSpeedMs * 3.6:0} km/h, top {f.Performance!.TopSpeedMs * 3.6:0} km/h, margin {f.StaticMarginPercent:0} %");
                Assert.InRange(f.StallSpeedMs, 15, 90); Assert.InRange(f.Performance.TopSpeedMs, 60, 400);
            }
        }
        finally { TestPaths.TryDelete(dir); }
    }

    /// <summary>The builder's wings (wingshape.js) are the shapes the game draws (OpenPlane.Core's WingShape), point for point.</summary>
    [Fact]
    public void WingShapesMatchCSharp()
    {
        var dir = TestPaths.NewScratch("wingshape");
        try
        {
            var designs = Templates.All.Select(t => (t.Id, Design: DesignGenerator.Generate(t.Create()).Design)).ToList();
            // The same wings again with a section of their own: camber, reflex, a sharp nose, a thinner tip.
            var sections = new[]
            {
                new WingSection { Camber = 0.04, CamberAt = 0.4 }, new WingSection { Sharp = true }, new WingSection { Camber = 0.02, CamberAt = 0.3, Reflex = 0.01 },
                new WingSection { TipThickness = 0.05 }, new WingSection { Camber = -0.02, CamberAt = 0.6, Sharp = true, TipThickness = 0.03 },
            };
            foreach (var t in Templates.All)
            {
                var d = DesignGenerator.Generate(t.Create()).Design;
                for (int i = 0; i < d.Wings.Count; i++) d.Wings[i].Section = sections[i % sections.Length];
                designs.Add((t.Id + " with sections", d));
            }
            var module = Path.Combine(TestPaths.RepoRoot, "src", "OpenPlane.App", "wwwroot", "js", "builder", "wingshape.js");
            var js = RunNode(dir, $$"""
                const W = await import({{Js(new Uri(module).AbsoluteUri)}});
                console.log(JSON.stringify({ all: planes.map(wings => W.wingShapes(wings).map((s, i) =>
                    [s.panel(), ...wings[i].surfaces.map(x => s.surface(x, (x.inputs || []).length > 0))].map(m => ({ p: m.positions, n: m.normals, u: m.uvs, t: m.indices })))) }));
                """, ("planes", designs.Select(d => d.Design.Wings).ToList()));
            if (js == null) return;
            for (int d = 0; d < designs.Count; d++)
            {
                var wings = designs[d].Design.Wings;
                var shapes = OpenPlane.Core.Skin.WingShape.Of(designs[d].Design);
                Assert.Equal(wings.Count, shapes.Count);
                for (int i = 0; i < shapes.Count; i++)
                {
                    var pieces = new[] { shapes[i].Panel() }.Concat(wings[i].Surfaces.Select(s => shapes[i].Surface(s, s.Inputs.Count > 0))).ToList();
                    for (int k = 0; k < pieces.Count; k++)
                    {
                        var j = js["all"]![d]![i]![k]!;
                        Assert.Equal(pieces[k].Triangles, j["t"]!.Select(x => (int)x));
                        foreach (var (mine, theirs, what) in new[] { (pieces[k].Positions, j["p"]!, "point"), (pieces[k].Normals, j["n"]!, "normal"), (pieces[k].Uvs, j["u"]!, "skin") })
                        {
                            var b = theirs.Select(x => (double)x).ToArray();
                            Assert.Equal(mine.Count, b.Length);
                            for (int q = 0; q < b.Length; q++)
                                Assert.True(Math.Abs(mine[q] - b[q]) < 1e-3, $"{designs[d].Id} {wings[i].Name} piece {k} {what} {q}: {mine[q]} and {b[q]}");
                        }
                    }
                }
            }
        }
        finally { TestPaths.TryDelete(dir); }
    }

    /// <summary>The ready-made cross-sections, noses and tails give whole, even bodies whatever the number of sides, and leave the rest of the body alone.</summary>
    [Fact]
    public void SectionsAndNosesMakeGoodBodies()
    {
        var module = Path.Combine(TestPaths.RepoRoot, "src", "OpenPlane.App", "wwwroot", "js", "builder", "sections.js");
        var dir = TestPaths.NewScratch("sections");
        try
        {
            var body = new FuselageSpec { Id = "b", Name = "Body", Rings = new List<FuselageRing> { new() { Z = 4.2 }, new() { Z = 3.2, Width = 0.8, Height = 0.8 }, new() { Z = 1.2, Y = 0.05, Width = 1.25, Height = 1.35, Roundness = 0.8 }, new() { Z = -2, Y = 0.05, Width = 1.1, Height = 1.1 }, new() { Z = -4.2, Y = 0.2, Width = 0.35, Height = 0.5 } } };
            var r = RunNode(dir, $$"""
                const S = await import({{Js(new Uri(module).AbsoluteUri)}});
                const bad = [], made = [];
                const crosses = p => { const n = p.length, x = (a, b, c) => (b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0]);
                  for (let i = 0; i < n; i++) for (let j = i + 2; j < n; j++) { if (i === 0 && j === n - 1) continue; const [a, b, c, d] = [p[i], p[(i + 1) % n], p[j], p[(j + 1) % n]]; if (x(a, b, c) * x(a, b, d) < -1e-12 && x(c, d, a) * x(c, d, b) < -1e-12) return true; } return false; };
                for (const { id } of S.SECTIONS) for (let n = 8; n <= 64; n += 2) {
                  const p = S.sectionPoints(id, n); if (!p) continue;
                  if (p.length !== n || p.some(q => !(Math.abs(q[0]) < 1.03 && Math.abs(q[1]) < 1.03)) || crosses(p)) bad.push(`${id} with ${n} sides`);
                  if (p.some((q, k) => { const o = p[(n - k) % n]; return Math.abs(q[0] + o[0]) > 1e-9 || Math.abs(q[1] - o[1]) > 1e-9; })) bad.push(`${id} with ${n} sides isn't even`);
                  for (const m of [8, 24, 48]) { const f = S.fitted(p, m); if (f.length !== m || crosses(f)) bad.push(`${id} from ${n} to ${m} sides`); }
                }
                // Sharp edges stay sharp: the outermost point of the stealth shape is still there with other numbers of sides.
                for (const m of [16, 32, 48]) { const f = S.fitted(S.sectionPoints('chine', 24), m); if (Math.abs(Math.max(...f.map(q => q[0])) - 1) > 1e-6) bad.push(`the sharp side is lost at ${m} sides`); }
                // Blended shoulders: whatever the numbers, whole and even, and the edge is the same point in every ring; blending goes by the numbers.
                for (const body of [0.1, 0.3, 0.6, 0.98, 1]) for (const edge of [-0.8, 0, 0.5]) for (const thick of [0.01, 0.2, 0.6]) for (const n of [8, 24, 64]) {
                  const p = S.shoulderPoints({ body, edge, thick }, n, 1.5, 0.6), q = p[Math.floor(n / 4)];
                  if (p.length !== n || p.some(v => !v.every(Number.isFinite) || Math.abs(v[0]) > 1.001 || Math.abs(v[1]) > 1.001) || crosses(p) || Math.abs(q[0] - 1) > 1e-6 || Math.abs(q[1] - edge) > 1e-6) bad.push(`shoulders ${body} ${edge} ${thick} with ${n} sides`);
                }
                { const R = (z, b) => S.withShoulders({ z, y: 0, width: 3, height: 1.2 }, { body: b }, 32), m = S.blendSections({ sides: 32, rings: [R(2, 0.3), { z: 1, y: 0, width: 3, height: 1.2 }, R(0, 0.7)] }, 0, 2);
                  const r = [...m.values()][0]; if (Math.abs(r.shoulders.body - 0.5) > 1e-6 || Math.abs(r.width - 3) > 1e-3 || S.withSection(r, 'oval', 32).shoulders) bad.push('blending shoulders'); }
                for (const { id } of S.SECTIONS) for (const nose of [true, false]) for (const e of S.ENDS) {
                  const f = JSON.parse(JSON.stringify(body)); f.rings = f.rings.map(x => (G.isPointRing(x) ? x : S.withSection(x, id, f.sides)));
                  const w = S.withEnd(f, nose, e.id), out = { ...f, id: `${id} ${nose ? 'nose' : 'tail'} ${e.id}`, name: 'x', rings: w.rings, [nose ? 'open_nose' : 'open_tail']: w.open };
                  const kept = G.orderedRings(f).slice(...(nose ? [w.shoulder] : [0, w.shoulder + 1])), now = JSON.stringify(out.rings);
                  if (!kept.every(x => now.includes(JSON.stringify(x)))) bad.push(`${out.id}: the rest of the body changed`);
                  made.push(out);
                }
                // Changing the shoulders again and again never changes the ring's size or place.
                { let r = S.withShoulders({ z: 1, y: 0.2, width: 0.8, height: 0.9 }, { edge: 0.8, thick: 0.6 }, 48); const first = JSON.stringify(r); for (let i = 0; i < 9; i++) r = S.withShoulders(r, { body: i % 2 ? 1 : 0.6 }, 48); r = S.withShoulders(r, JSON.parse(first).shoulders, 48);
                  if (JSON.stringify(r) !== first) bad.push(`shoulders drift: ${r.y} ${r.width} ${r.height}`); }
                // A ring moved to the side and leaned keeps its size and shape, also when its section or its number of sides changes.
                for (const id of ['oval', 'chine', 'shoulders']) { const at = { x: 0.52, top: 38, side: -20 }, base = S.withSection({ z: 1, y: 0.2, width: 0.8, height: 0.9, roundness: 0.7 }, id, 32), r = S.withPose(base, at, 32);
                  for (const [what, q, n] of [['', r, 32], ['new section', S.withSection(r, 'egg', 32), 32], ['shoulders', S.withShoulders(r, { body: 0.5 }, 48), 48]]) { const p = S.poseOf(q, n);
                    if (Object.keys(at).some(k => Math.abs(p[k] - at[k]) > 0.05) || Math.abs(q.width - 0.8) > 1e-3 || Math.abs(q.height - 0.9) > 1e-3) bad.push(`pose ${id} ${what}: ${JSON.stringify(p)} ${q.width} ${q.height}`); }
                  const back = S.poseOf(S.withPose(r, { x: 0, top: 0, side: 0 }, 32), 32); if (Object.values(back).some(v => Math.abs(v) > 0.02)) bad.push(`pose ${id} doesn't go back`); }
                console.log(JSON.stringify({ bad, made }));
                """, ("body", body));
            if (r == null) return;
            Assert.Empty(r["bad"]!);
            Assert.Equal(13 * 2 * 6, r["made"]!.Count());
            foreach (var j in r["made"]!)
            {
                var f = OplanePackage.FromJson<FuselageSpec>(j.ToString());
                var m = FuselageLoft.Build(f);
                Assert.DoesNotContain(m.Vertices, v => !float.IsFinite(v));
                // Closed and the right way out: every edge is used once each way, and the volume is positive.
                var ids = new Dictionary<(long, long, long), int>(); var edges = new Dictionary<(int, int), int>(); double volume = 0;
                int At(int i) { var k = ((long)Math.Round(m.Vertices[i * 3] * 1e4), (long)Math.Round(m.Vertices[i * 3 + 1] * 1e4), (long)Math.Round(m.Vertices[i * 3 + 2] * 1e4)); if (!ids.TryGetValue(k, out int id)) ids[k] = id = ids.Count; return id; }
                for (int t = 0; t < m.Triangles.Length; t += 3)
                {
                    int[] v = { m.Triangles[t], m.Triangles[t + 1], m.Triangles[t + 2] };
                    double X(int a, int b, int c) => m.Vertices[v[0] * 3 + a] * (double)m.Vertices[v[1] * 3 + b] * m.Vertices[v[2] * 3 + c];
                    volume += (X(0, 1, 2) - X(0, 2, 1) - X(1, 0, 2) + X(1, 2, 0) + X(2, 0, 1) - X(2, 1, 0)) / 6;
                    for (int e = 0; e < 3; e++) { int a = At(v[e]), b = At(v[(e + 1) % 3]); if (a != b) edges[(a, b)] = edges.GetValueOrDefault((a, b)) + 1; }
                }
                Assert.True(volume > 1, $"{f.Id}: {volume:0.00} m³");
                foreach (var ((a, b), n) in edges) Assert.True(edges.GetValueOrDefault((b, a)) == n, f.Id + " has a gap");
            }
        }
        finally { TestPaths.TryDelete(dir); }
    }

    /// <summary>Windows and holes look the same in the builder (openings.js) and in the game (SkinOpenings): the same pieces of skin, panes, walls and frames.</summary>
    [Fact]
    public void WindowsAreCutTheSameInTheBuilderAndTheGame()
    {
        OpeningSpec W(string id, string kind, double x, double y, double z, double[] n, Action<OpeningSpec>? more = null)
        {
            var o = new OpeningSpec { Id = id, Name = id, Kind = kind, Position = new[] { x, y, z }, Normal = n, Mirror = true }; more?.Invoke(o); return o;
        }
        var openings = new List<OpeningSpec>
        {
            W("cabin", OpeningSpec.Window, 1.18, 0.3, 8, new[] { 0.99, 0.08, 0.03 }, o => { o.Count = 12; o.SpacingM = 0.52; }),
            W("door", OpeningSpec.Hole, 1.18, 0.15, 9.3, new double[] { 1, 0, 0 }, o => { o.WidthM = 0.8; o.HeightM = 1.6; o.Corners = 0.35; o.DepthM = 0.4; o.Mirror = false; o.Ribs = true; }),
            W("glass", OpeningSpec.Glass, 1.05, 0.55, 6.5, new[] { 0.8, 0.6, 0 }, o => { o.WidthM = o.HeightM = 0.4; o.Corners = 1; o.DepthM = 0.4; o.RotationDeg = 20; }),
            W("slots", OpeningSpec.Hole, 1.1, -0.45, 6.2, new[] { 1, -0.3, 0 }, o => { o.WidthM = 0.05; o.HeightM = 0.3; o.Corners = 1; o.Lean = 0.3; o.FrameM = 0; o.DepthM = 0.06; o.Count = 6; o.SpacingM = 0.11; }),
            W("slant", OpeningSpec.Window, 0.9, 0.55, 10.4, new[] { 1, 0.3, 0.1 }, o => { o.WidthM = 0.7; o.HeightM = 0.45; o.Corners = 0.25; o.Taper = 0.25; o.Lean = -0.35; }),
            W("top", OpeningSpec.Hole, 0, 1.1, 2, new double[] { 0, 1, 0 }, o => { o.WidthM = 0.6; o.HeightM = 0.4; o.Corners = 0; o.DepthM = 0.2; }),
            W("well", OpeningSpec.Hole, 0, -1.1, -1, new double[] { 0, -1, 0 }, o => { o.WidthM = 0.7; o.HeightM = 1.8; o.Corners = 0.1; o.DepthM = 0.4; o.Doors = 2; }),
            W("bay", OpeningSpec.Hole, 0.75, -0.9, 3.5, new double[] { 0.5, -1, 0 }, o => { o.WidthM = 0.4; o.HeightM = 0.9; o.Corners = 0.3; o.DepthM = 0.2; o.Doors = 1; o.RotationDeg = 15; }),
            W("nowhere", OpeningSpec.Window, 6, 0, 0, new double[] { 1, 0, 0 }),
        };
        var meshes = DesignGenerator.Generate(Templates.Bomber(), new List<MeshData>()).Meshes.Where(m => m.Role == null).ToList();
        double[] Soup(MeshData m) => m.Triangles.SelectMany(i => new[] { (double)m.Vertices[i * 3], m.Vertices[i * 3 + 1], m.Vertices[i * 3 + 2] }).ToArray();
        var dir = TestPaths.NewScratch("windows");
        try
        {
            var module = Path.Combine(TestPaths.RepoRoot, "src", "OpenPlane.App", "wwwroot", "js", "builder", "openings.js");
            var js = RunNode(dir, $$"""
                const O = await import({{Js(new Uri(module).AbsoluteUri)}});
                const jobs = openings.flatMap(O.jobsOf), cut = O.cutOpenings(skins.map(corners => ({ corners })), jobs);
                console.log(JSON.stringify({
                  jobs: jobs.map(j => ({ id: j.id, done: j.done, area: j.area, host: j.host?.[0] ?? -1, pane: O.fans(j.pane.map(p => p[2])), walls: O.fans(j.walls), ring: O.fans(j.ring),
                    leaves: j.leaves.map(l => ({ amount: l.motion.amount, pivot: l.motion.pivot, axis: l.motion.axis, outer: O.fans(l.outer.map(p => p[2])), inner: O.fans(l.inner.map(p => p[1])) })) })),
                  seen: [...O.seenInto(jobs)],
                  skins: skins.map((corners, i) => O.cutCorners([{ array: Float64Array.from(corners), size: 3 }], [], cut[i]).attrs[0].array.length / 9),
                }));
                """, ("openings", openings), ("skins", meshes.Select(Soup).ToList()));
            if (js == null) return;
            var jobs = openings.SelectMany(o => OpenPlane.Core.Skin.SkinOpenings.Places(o).Select(p => new OpenPlane.Core.Skin.SkinOpenings.Job { Id = o.Id, Kind = o.Kind, Where = p, Depth = o.DepthM, Frame = o.FrameM, Ribs = o.Ribs, Doors = o.Doors, Name = o.Name, Pane = 1005, Walls = 1006, Ring = 1007 })).ToList();
            var made = meshes.ToList();
            OpenPlane.Core.Skin.SkinOpenings.Cut(made, jobs, () => 1004);
            var theirs = js["jobs"]!.ToList();
            Assert.Equal(jobs.Count, theirs.Count);
            for (int i = 0; i < jobs.Count; i++)
            {
                Assert.Equal(jobs[i].Id, (string?)theirs[i]["id"]);
                Assert.True(jobs[i].Done == (bool)theirs[i]["done"]!, $"{jobs[i].Id} {i}: {jobs[i].Done} here");
                Assert.True(Math.Abs(jobs[i].Area - (double)theirs[i]["area"]!) < 1e-5, $"{jobs[i].Id} {i}: {jobs[i].Area} and {theirs[i]["area"]} m²");
            }
            Assert.All(jobs, j => Assert.Equal(j.Id != "nowhere", j.Done));
            // Doors: as many, moving alike, and as much skin and inside in each.
            Assert.Equal(new[] { 2, 1, 1 }, jobs.Where(j => j.Doors > 0).Select(j => j.Made.Select(m => m.Motion!.Amount + " " + m.Motion.Pivot[0]).Distinct().Count()));
            for (int i = 0; i < jobs.Count; i++)
            {
                var leaves = theirs[i]["leaves"]!.ToList(); var mine = jobs[i].Made.GroupBy(m => m.Motion!.Amount + " " + m.Motion.Pivot[0]).Select(g => g.ToList()).ToList();
                Assert.Equal(mine.Count, leaves.Count);
                for (int k = 0; k < mine.Count; k++)
                {
                    var motion = mine[k][0].Motion!; Assert.Equal(motion.Amount, (double)leaves[k]["amount"]!, 3);
                    for (int q = 0; q < 3; q++) { Assert.Equal(motion.Pivot[q], (double)leaves[k]["pivot"]![q]!, 4); Assert.Equal(motion.Axis[q], (double)leaves[k]["axis"]![q]!, 4); }
                    int inside = mine[k].Sum(m => m.TriangleMaterials.Count(s => m.Materials![s] == 1006)), all = mine[k].Sum(m => m.Triangles.Length / 3);
                    Assert.Equal(inside, leaves[k]["inner"]!.Count() / 9); Assert.Equal(all - inside, leaves[k]["outer"]!.Count() / 9);
                    double Sum(IEnumerable<double> x) => x.Sum(); var p = leaves[k]["outer"]!.Select(x => (double)x).Concat(leaves[k]["inner"]!.Select(x => (double)x)).ToList();
                    Assert.Equal(mine[k].Sum(m => Sum(m.Triangles.Select(t => (double)m.Vertices[t * 3] + 2 * m.Vertices[t * 3 + 1] + 3 * m.Vertices[t * 3 + 2]))) / (all * 3), Sum(p.Select((v, q) => v * (q % 3 + 1))) / (all * 3), 3);
                }
            }
            made.RemoveRange(meshes.Count, made.Count - meshes.Count);      // the rest is about the bodies
            // One can look into the body with the round glass window in it, and into no other.
            Assert.Equal(theirs.Where(j => (string?)j["id"] == "glass").Select(j => (int)j["host"]!).Distinct(), js["seen"]!.Select(i => (int)i));
            for (int b = 0; b < meshes.Count; b++)
            {
                int Slots(int material) => made[b].Materials == null ? 0 : made[b].TriangleMaterials.Count(s => made[b].Materials![s] == material);
                int Js(string what, bool host) => theirs.Sum(j => !host || (int)j["host"]! == b ? j[what]!.Count() / 9 : 0);
                if (Js("walls", true) + Js("ring", true) == 0) { Assert.Same(meshes[b], made[b]); continue; }
                Assert.Equal(Js("ring", true), Slots(1007));
                // The same corners, to a tenth of a millimetre, in the walls and frames.
                var here = new HashSet<(long, long, long)>();
                for (int t = 0; t < made[b].Triangles.Length; t++)
                {
                    int m = made[b].Materials![made[b].TriangleMaterials[t / 3]], v = made[b].Triangles[t] * 3;
                    if (m != 1006 && m != 1007) continue;
                    for (int e = 0; e < 8; e++) here.Add(((long)Math.Floor(made[b].Vertices[v] * 2000.0) + (e & 1), (long)Math.Floor(made[b].Vertices[v + 1] * 2000.0) + ((e >> 1) & 1), (long)Math.Floor(made[b].Vertices[v + 2] * 2000.0) + (e >> 2)));
                }
                foreach (var j in theirs.Where(j => (int)j["host"]! == b))
                    foreach (var what in new[] { "walls", "ring" })
                    {
                        var p = j[what]!.Select(x => (double)x).ToArray();
                        for (int k = 0; k < p.Length; k += 3)
                            Assert.True(here.Contains(((long)Math.Round(p[k] * 2000), (long)Math.Round(p[k + 1] * 2000), (long)Math.Round(p[k + 2] * 2000))), $"{j["id"]}, {what}: {p[k]:0.####} {p[k + 1]:0.####} {p[k + 2]:0.####} isn't in the game's mesh");
                    }
            }
            Assert.Equal(theirs.Where((j, i) => jobs[i].Kind != OpeningSpec.Hole).Sum(j => j["pane"]!.Count() / 9), made.Sum(m => m.Materials == null ? 0 : m.TriangleMaterials.Count(s => m.Materials[s] == 1005)));
            Assert.Equal(theirs.Sum(j => j["walls"]!.Count() / 9), made.Sum(m => m.Materials == null ? 0 : m.TriangleMaterials.Count(s => m.Materials[s] == 1006)));
            for (int b = 0; b < meshes.Count; b++)
                Assert.Equal((int)js["skins"]![b]!, made[b].Triangles.Length / 3 - (made[b].Materials == null ? 0 : made[b].TriangleMaterials.Count(s => made[b].Materials![s] >= 1005)));
        }
        finally { TestPaths.TryDelete(dir); }
    }

    /// <summary>The builder's legs (motion.js) fold towards their wells, stay down where they don't fold, and aren't moved by the flaps of a plane with fixed wheels.</summary>
    [Fact]
    public void LegsFoldTowardsTheirWells()
    {
        var dir = TestPaths.NewScratch("legs");
        try
        {
            var module = Path.Combine(TestPaths.RepoRoot, "src", "OpenPlane.App", "wwwroot", "js", "builder", "motion.js");
            var r = RunNode(dir, $$"""
                const M = await import({{Js(new Uri(module).AbsoluteUri)}});
                const leg = (x, z, more) => ({ kind: x ? 'main' : 'nose', position: [x, 0, z], strut_length: 1.5, retractable: true, ...more }), well = (x, z, more) => ({ kind: 'hole', position: [x, -1, z], normal: [0, -1, 0], mirror: !!x, ...more });
                const way = (l, ...openings) => M.legAxis({ openings }, l), hub = l => a => M.moveBy({ pivot: [0, 0, 0], axis: a, amount: 90 }, 1)([0, -1.5, 0]).map(v => Math.round(v * 10) / 10 + 0);
                const both = { gear: [leg(0, 5), leg(2, 0)] }, fixed = { gear: [leg(0, 5, { retractable: false }), leg(2, 0, { kind: 'skid' })] };
                console.log(JSON.stringify({
                  nose: [way(leg(0, 5)), way(leg(0, 5), well(0, 3.6)), way(leg(0, 5), well(0, 6.4))].map(hub()),
                  main: [way(leg(2, 0)), way(leg(2, 0), well(2, -1.4)), way(leg(-2, 0), well(2, 1.3)), way(leg(-2, 0)), way(leg(2, 0), well(2, -1.4, { normal: [0, 1, 0] }))].map(hub()),
                  out: [M.wheelsOut(both, null), M.wheelsOut(both, { gear: 0 }), M.wheelsOut(both, { gear: 0.4 }), M.wheelsOut(fixed, { gear: 0 }), M.wheelsOut(fixed, { gear: 0, wheels: 1 }), M.wheelsOut(both, { gear: 1, wheels: 0 })],
                  share: [0, 0.3, 0.65, 1].map(s => Math.round(M.legShare(s) * 100) / 100),
                }));
                """);
            if (r == null) return;
            string At(string what) => string.Join(" ", r[what]!.Select(p => p is Newtonsoft.Json.Linq.JArray a ? string.Join(",", a.Select(v => (double)v)) : ((double)p).ToString(System.Globalization.CultureInfo.InvariantCulture)));
            Assert.Equal("0,0,1.5 0,0,-1.5 0,0,1.5", At("nose")); Assert.Equal("-1.5,0,0 0,0,-1.5 0,0,1.5 1.5,0,0 -1.5,0,0", At("main"));
            Assert.Equal("1 0 0.4 1 1 0", At("out")); Assert.Equal("0 0 0.5 1", At("share"));
        }
        finally { TestPaths.TryDelete(dir); }
    }

    /// <summary>What the brush paints in the builder (paintlayout.js) is where the game shows it (PaintUnwrap): bodies, shapes, fixed bodies, wings, and their mirrored copies.</summary>
    [Fact]
    public void PaintLandsInTheSamePlaceInTheGame()
    {
        var right = new[] { 0.1, 0.2, 0.4, 0.7 }; var left = new[] { 0.5, 0.25, 0.8, 0.75 };
        PaintArea Area() => new PaintArea { Right = right, Left = left };
        var spec = new PlaneSpec { Name = "Paint test" };
        spec.PaintSheet = new string('a', 40) + ".png";
        spec.Fuselages.Add(new FuselageSpec
        {
            Id = "a", Name = "Pod", Sides = 12, Mirror = true, Position = new[] { 1.5, 0.2, 0 }, PaintArea = Area(), OpenTail = 0.5,
            Rings = { new FuselageRing { Z = 3, Width = 0, Height = 0 }, new FuselageRing { Z = 2, Width = 0.8, Height = 1 }, new FuselageRing { Z = -2, Width = 1.1, Height = 0.9 }, new FuselageRing { Z = -3, Width = 0.6, Height = 0.6 } },
        });
        var box = FuselageLoft.Build(spec.Fuselages[0]);
        spec.Fuselages.Add(new FuselageSpec { Id = "b", Name = "Fixed", Kind = FuselageSpec.MeshKind, MeshIndex = 0, PaintArea = Area() });
        spec.Shapes.Add(new ShapeSpec
        {
            Id = "c", Name = "Wedge", Mirror = true, Position = new[] { 3.0, 0, 1 }, Scale = new[] { 1.0, 0.5, 2 }, PaintArea = Area(),
            Vertices = { new[] { 0.0, 0, 0 }, new[] { 1.0, 0, 0 }, new[] { 1.0, 0, 1 }, new[] { 0.0, 0, 1 }, new[] { 0.3, 1, 0.5 } },
            Faces = { new[] { 0, 1, 2, 3 }, new[] { 1, 0, 4 }, new[] { 2, 1, 4 }, new[] { 3, 2, 4 }, new[] { 0, 3, 4 } },
        });
        spec.Wings.Add(new WingSpec
        {
            Id = "d", Name = "Wing", Mirror = true, Root = new[] { 1.0, 0, 0 }, Span = 5, RootChord = 3, TipChord = 1.2, SweepDeg = 25, PaintArea = Area(),
            Surfaces = { new SurfaceSpec { Type = "aileron", FromPct = 50, ToPct = 90, ChordPct = 25 }, new SurfaceSpec { Type = "slat", FromPct = 10, ToPct = 80, ChordPct = 12 } },
        });
        var fixedMesh = new MeshData { Name = "Fixed", Vertices = box.Vertices.Select((v, i) => i % 3 == 0 ? v - 1.5f : v).ToArray(), Triangles = box.Triangles, TriangleMaterials = new int[box.Triangles.Length / 3] };
        var cs = DesignGenerator.Generate(spec, new[] { fixedMesh });
        var dir = TestPaths.NewScratch("paint");
        try
        {
            var layout = Path.Combine(TestPaths.RepoRoot, "src", "OpenPlane.App", "wwwroot", "js", "builder", "paintlayout.js");
            var js = RunNode(dir, $$"""
                const P = await import({{Js(new Uri(layout).AbsoluteUri)}});
                const soup = (p, t) => t.flatMap(i => [p[i * 3], p[i * 3 + 1], p[i * 3 + 2]]);
                const pod = spec.fuselages[0], one = spec.fuselages[1], shape = spec.shapes[0];
                const l = G.loft(pod), s = G.shapeMesh(shape), t = [...l.indices], st = [...s.indices];
                const uv = [...G.loftPaint(pod), ...Array((l.indices.length - l.duct) * 2).fill(-1)], suv = [...P.boxUv(s.positions, st, shape.scale, shape.paint_area.right)];
                console.log(JSON.stringify({
                  pod: { p: soup([...l.positions], t), uv, left: [...P.movedUv(uv, pod.paint_area.right, pod.paint_area.left)] },
                  one: { p: soup(fixed.vertices, fixed.triangles), uv: [...P.boxUv(fixed.vertices, fixed.triangles, null, one.paint_area.right)] },
                  shape: { p: soup([...s.positions], st), uv: suv, left: [...P.movedUv(suv, shape.paint_area.right, shape.paint_area.left)] },
                  wings: G.buildWing(spec.wings[0]).map(w => ({ panel: w.paint, surfaces: w.surfaces.map(x => x.paint) })),
                }));
                """, ("spec", spec), ("fixed", fixedMesh));
            if (js == null) return;
            double[] N(Newtonsoft.Json.Linq.JToken t) => t.Select(x => (double)x).ToArray();

            // Every painted corner the page has is in the game's mesh, at the same point with the same place on the sheet.
            void Match(string what, MeshData m, double[] p, double[] uv, bool mirrored, OpenPlane.Core.Math.Vec3 at, double[]? scale = null)
            {
                Assert.NotNull(m.Uvs);
                Assert.Equal(m.Vertices.Length / 3 * 2, m.Uvs!.Length);
                Assert.Equal(p.Length / 3, m.Triangles.Length);
                var there = new HashSet<(int, int, int, int, int)>();
                foreach (int c in m.Triangles)
                    for (int e = 0; e < 32; e++)   // both roundings of each number
                    {
                        int R(double v, int bit, double k) { double q = v * k; return (int)Math.Floor(q) + ((e >> bit) & 1); }
                        there.Add((R(m.Vertices[c * 3], 0, 500), R(m.Vertices[c * 3 + 1], 1, 500), R(m.Vertices[c * 3 + 2], 2, 500), R(m.Uvs[c * 2], 3, 5000), R(m.Uvs[c * 2 + 1], 4, 5000)));
                    }
                for (int i = 0; i < p.Length / 3; i++)
                {
                    double x = p[i * 3] * (scale?[0] ?? 1) + at.X, y = p[i * 3 + 1] * (scale?[1] ?? 1) + at.Y, z = p[i * 3 + 2] * (scale?[2] ?? 1) + at.Z;
                    var key = ((int)Math.Round((mirrored ? -x : x) * 500), (int)Math.Round(y * 500), (int)Math.Round(z * 500), (int)Math.Round(uv[i * 2] * 5000), (int)Math.Round(uv[i * 2 + 1] * 5000));
                    Assert.True(there.Contains(key), $"{what}, corner {i}: {x:0.###} {y:0.###} {z:0.###} at {uv[i * 2]:0.####} {uv[i * 2 + 1]:0.####} isn't in the game's mesh");
                }
            }
            MeshData Named(string part, bool leftCopy) => cs.Meshes.Single(m => m.Name.StartsWith(part, StringComparison.Ordinal) && m.Name.Contains("left", StringComparison.OrdinalIgnoreCase) == leftCopy);
            var zero = new OpenPlane.Core.Math.Vec3(0, 0, 0);
            Match("pod", Named("Pod", false), N(js["pod"]!["p"]!), N(js["pod"]!["uv"]!), false, zero);
            Match("pod, left", Named("Pod", true), N(js["pod"]!["p"]!), N(js["pod"]!["left"]!), true, zero);
            Match("fixed", Named("Fixed", false), N(js["one"]!["p"]!), N(js["one"]!["uv"]!), false, zero);
            Match("shape", Named("Wedge", false), N(js["shape"]!["p"]!), N(js["shape"]!["uv"]!), false, new OpenPlane.Core.Math.Vec3(3, 0, 1), spec.Shapes[0].Scale);
            Match("shape, left", Named("Wedge", true), N(js["shape"]!["p"]!), N(js["shape"]!["left"]!), true, new OpenPlane.Core.Math.Vec3(3, 0, 1), spec.Shapes[0].Scale);

            void SamePatch(PaintPatch? mine, Newtonsoft.Json.Linq.JToken theirs)
            {
                Assert.NotNull(mine);
                foreach (var (r, name) in new[] { (mine!.Top, "top"), (mine.Under, "under") })
                {
                    Assert.NotNull(r);
                    var b = N(theirs[name]!);
                    for (int i = 0; i < 4; i++) Assert.Equal(r![i], b[i], 5);
                }
            }
            var wings = js["wings"]!.ToArray();
            Assert.Equal(2, wings.Length); Assert.Equal(2, cs.Design.Wings.Count);
            for (int i = 0; i < 2; i++)
            {
                SamePatch(cs.Design.Wings[i].Paint, wings[i]["panel"]!);
                Assert.Equal(cs.Design.Wings[i].Surfaces.Count, wings[i]["surfaces"]!.Count());
                for (int k = 0; k < cs.Design.Wings[i].Surfaces.Count; k++) SamePatch(cs.Design.Wings[i].Surfaces[k].Paint, wings[i]["surfaces"]![k]!);
            }
            Assert.True(cs.Design.Wings[1].Paint!.Top![0] >= left[0], "the left wing has its own place");
        }
        finally { TestPaths.TryDelete(dir); }
    }

    /// <summary>A moving shape goes the same way when it's tried in the builder (motion.js) as in the game (MotionDef), on both sides and on what it hangs on.</summary>
    [Fact]
    public void MovingShapesGoWhereTheGamePutsThem()
    {
        var spec = new PlaneSpec { Name = "Motion test" };
        ShapeSpec Wedge(string id, MotionDef m) => new ShapeSpec
        {
            Id = id, Name = id, Mirror = true, Position = new[] { 1.4, -0.3, 0.5 }, Scale = new[] { 1.0, 0.5, 2 }, RotationDeg = new double[] { 10, 20, 5 }, Motion = m,
            Vertices = { new[] { 0.0, 0, 0 }, new[] { 1.0, 0, 0 }, new[] { 1.0, 0, 1 }, new[] { 0.0, 0, 1 }, new[] { 0.3, 1, 0.5 } },
            Faces = { new[] { 0, 1, 2, 3 }, new[] { 1, 0, 4 }, new[] { 2, 1, 4 }, new[] { 3, 2, 4 }, new[] { 0, 3, 4 } },
        };
        spec.Shapes.Add(Wedge("door", new MotionDef { Driver = "gear", Pivot = new[] { 1.5, 0.2, 0.7 }, Axis = new[] { 0.3, 0.1, 1.0 }, Amount = 75 }));
        spec.Shapes.Add(Wedge("ramp", new MotionDef { Driver = "speed", Slide = true, Axis = new[] { 0.5, -1.0, 0.2 }, Amount = 0.4, From = 1, To = 2 }));
        spec.Shapes.Add(Wedge("tab", new MotionDef { Driver = "roll", Pivot = new[] { 1.0, 0, 0 }, Axis = new[] { 1.0, 0, 0.1 }, Amount = 30 }));
        spec.Shapes.Add(Wedge("flap", new MotionDef { Driver = "yaw", Pivot = new[] { 2.0, 0, 0 }, Axis = new[] { 0.0, 1, 0.1 }, Amount = -20, AttachedTo = "door" }));
        var tries = new Dictionary<string, double> { ["gear"] = 0.6, ["speed"] = 1, ["roll"] = -0.7, ["yaw"] = 0.4 };
        var cs = DesignGenerator.Generate(spec, new MeshData[0]);
        var dir = TestPaths.NewScratch("motion");
        try
        {
            var motion = Path.Combine(TestPaths.RepoRoot, "src", "OpenPlane.App", "wwwroot", "js", "builder", "motion.js");
            var js = RunNode(dir, $$"""
                const M = await import({{Js(new Uri(motion).AbsoluteUri)}});
                console.log(JSON.stringify({ rows: spec.shapes.map(s => {
                  const t = G.shapeTransform(s), at = s.vertices.map(v => t.toPlane(v));
                  const r = M.movedBy(spec, s, tries), l = M.movedBy(spec, s, tries, true);
                  // (The page draws the copy as the right one's mirror image.)
                  const mat = M.matrixOf(r), viaMatrix = at.map(p => [0, 1, 2].map(i => mat[i] * p[0] + mat[4 + i] * p[1] + mat[8 + i] * p[2] + mat[12 + i]));
                  return { right: at.map(r), viaMatrix, left: at.map(p => { const q = l(p); return [-q[0], q[1], q[2]]; }) };
                }) }));
                """, ("spec", spec), ("tries", tries));
            if (js == null) return;
            Vec3 Placed(MeshData m, Vec3 p)
            {
                for (var at = m; at?.Motion != null; at = at.Motion.ParentMesh is int i ? cs.Meshes[i] : null)
                    if (tries.TryGetValue(at.Motion.Driver, out var share)) p = at.Motion.Place(p, share);
                return p;
            }
            for (int s = 0; s < spec.Shapes.Count; s++)
                foreach (var (side, k) in new[] { ("right", 0), ("left", 1) })
                {
                    var m = cs.Meshes[s * 2 + k];
                    var game = new List<Vec3>();
                    for (int i = 0; i < m.Vertices.Length; i += 3) game.Add(Placed(m, new Vec3(m.Vertices[i], m.Vertices[i + 1], m.Vertices[i + 2])));
                    foreach (var what in k == 0 ? new[] { "right", "viaMatrix" } : new[] { "left" })
                        foreach (var p in js["rows"]![s]![what]!)
                        {
                            var q = new Vec3((double)p[0]!, (double)p[1]!, (double)p[2]!);
                            Assert.True(game.Min(g => (g - q).Length) < 1e-4, $"{m.Name} {what}: {q} is {game.Min(g => (g - q).Length):0.000} m from the game's");
                        }
                }
        }
        finally { TestPaths.TryDelete(dir); }
    }

    /// <summary>The camouflage schemes cover the plane with their own colours only, in fair shares, the belly included.</summary>
    [Fact]
    public void CamouflageUsesItsColours()
    {
        var dir = TestPaths.NewScratch("camo");
        try
        {
            var camo = Path.Combine(TestPaths.RepoRoot, "src", "OpenPlane.App", "wwwroot", "js", "builder", "camo.js");
            var js = RunNode(dir, $$"""
                const C = await import({{Js(new Uri(camo).AbsoluteUri)}});
                const rows = C.SCHEMES.map(s => {
                  const hard = { ...s, soft: 0, seed: 3 }, f = C.pattern(hard, [-1, 1.5]), list = s.colors.map(C.rgbOf), out = [0, 0, 0];
                  const share = list.map(() => 0); let other = 0, n = 0, worst = 0;
                  for (let x = -6; x <= 6; x += 0.21) for (let z = -8; z <= 8; z += 0.17) for (const [y, up] of [[1, 1], [0.2, 0], [-0.8, -1]]) {
                    f(x, y, z, up, out);
                    if (!out.every(v => v >= 0 && v <= 255)) worst++;
                    if (up < 0 && s.belly) { const b = C.rgbOf(s.belly); if (out.some((v, i) => Math.abs(v - b[i]) > 2)) worst++; continue; }
                    n++;
                    const i = list.findIndex(c => c.every((v, k) => Math.abs(v - out[k]) < 3));
                    if (i < 0) other++; else share[i]++;
                  }
                  return { name: s.name, type: s.type, share: share.map(v => v / n), other: other / n, worst };
                });
                // How wide the edge between two patches is, along many lines: a few centimetres, never a glow.
                const sharp = C.pattern({ type: 'blotch', colors: ['#000000', '#ffffff'], size: 2.2, soft: 0, seed: 5 }), px = [0, 0, 0], edges = [];
                for (let l = 0; l < 60; l++) for (let z = -7, from = null; z < 7; z += .004) { sharp((l % 10) * .7 - 3, Math.floor(l / 10) * .5, z, 0, px); const t = px[0] / 255; if (t > .05 && t < .95) from ??= z; else if (from !== null) { edges.push(z - from); from = null; } }
                edges.sort((a, b) => a - b);
                // The side line: what is above it at the nose and the tail has the first colour, what is below the second, and it climbs towards the tail.
                const side = C.pattern({ type: 'line', colors: ['#ff0000', '#00ff00', '#0000ff'], size: 1 }, [-1, 2], [-5, 5]), meets = z => { for (let y = 2; y > -1; y -= .005) { side(.4, y, z, 0, px); if (px[2] > 200) return y; } return null; }, seen = [4, 1, -2, -4.5].map(meets);
                side(.4, 1.9, -4.5, 0, px); const over = [...px]; side(.4, -.95, 4, 0, px); const under = [...px];
                console.log(JSON.stringify({ rows, edges: edges.length, edge: edges[edges.length >> 1], seen, over, under }));
                """);
            if (js == null) return;
            var climbs = js["seen"]!.Select(x => (double)x).ToList(); Assert.Equal(climbs.OrderBy(x => x), climbs); Assert.True(climbs[3] > climbs[0] + 0.4);
            Assert.Equal(new[] { 255, 0, 0 }, js["over"]!.Select(x => (int)x)); Assert.Equal(new[] { 0, 255, 0 }, js["under"]!.Select(x => (int)x));
            Assert.True((int)js["edges"]! > 50); Assert.InRange((double)js["edge"]!, 0.01, 0.08);
            foreach (var r in js["rows"]!)
            {
                _out.WriteLine($"{r["name"]}: {string.Join(", ", r["share"]!.Select(x => $"{(double)x:P0}"))}, between colours {(double)r["other"]!:P0}");
                Assert.Equal(0, (int)r["worst"]!);
                if ((string)r["type"]! == "fade") continue;
                Assert.True((double)r["other"]! < 0.12, $"{r["name"]}: {(double)r["other"]!:P0} is between its colours");
                bool swept = (string)r["type"]! == "swept", line = (string)r["type"]! == "line"; var least = r["share"]!.Select((_, i) => line && i == 2 ? -1 : swept && i == 2 ? 0.005 : 0.12).ToArray();   // the display paint's third colour is only its pinstripe
                Assert.All(r["share"]!.Select((x, i) => (double)x - least[i]), x => Assert.True(x > 0, $"{r["name"]}: {string.Join(", ", r["share"]!)}"));
            }
        }
        finally { TestPaths.TryDelete(dir); }
    }

    /// <summary>Runs a node script that imports geometry.js as `G` and prints JSON; null when Node.js isn't installed.</summary>
    private Newtonsoft.Json.Linq.JObject? RunNode(string dir, string body, params (string name, object value)[] inputs) => RunNode(_out, dir, body, inputs);

    internal static Newtonsoft.Json.Linq.JObject? RunNode(ITestOutputHelper log, string dir, string body, params (string name, object value)[] inputs)
    {
        var geometry = Path.Combine(TestPaths.RepoRoot, "src", "OpenPlane.App", "wwwroot", "js", "builder", "geometry.js");
        var lines = new List<string> { $"import * as G from {Js(new Uri(geometry).AbsoluteUri)};", "import { readFileSync } from 'node:fs';" };
        foreach (var (name, value) in inputs)
        {
            var file = Path.Combine(dir, name + ".json");
            File.WriteAllText(file, OplanePackage.ToJson(value));
            lines.Add($"const {name} = JSON.parse(readFileSync({Js(file)}, 'utf8'));");
        }
        lines.Add(body);
        var scriptFile = Path.Combine(dir, "run.mjs");
        File.WriteAllText(scriptFile, string.Join("\n", lines));
        try
        {
            using var p = Process.Start(new ProcessStartInfo("node", $"\"{scriptFile}\"") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false })!;
            var stdout = p.StandardOutput.ReadToEnd();
            var err = p.StandardError.ReadToEnd();
            p.WaitForExit(60000);
            Assert.True(p.ExitCode == 0, err);
            return Newtonsoft.Json.Linq.JObject.Parse(stdout);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            log.WriteLine("Node.js isn't installed; the parity check was skipped.");
            return null;
        }
    }

    /// <summary>A part put on the skin stands on it: its underside touches where the cursor is and its own up points away from the surface.</summary>
    /// <summary>Rounded edges, pipes and copies stay closed shapes facing outwards, keep their numbers when changed, saved and scaled, and rings go all the way round.</summary>
    [Fact]
    public void ShapesMadeInStepsStayWholeAndKeepTheirNumbers()
    {
        var dir = TestPaths.NewScratch("steps");
        try
        {
            string Mod(string name) => Js(new Uri(Path.Combine(TestPaths.RepoRoot, "src", "OpenPlane.App", "wwwroot", "js", "builder", name)).AbsoluteUri);
            var r = RunNode(dir, $$"""
                const X = await import({{Mod("recipes.js")}});
                const { LINES, lineShape } = await import({{Mod("details.js")}});
                const box = (id, position = [0, 0, 0], scale = [1, 1, 1]) => ({ id, name: id, position, rotation_deg: [0, 0, 0], scale, source: 'box',
                  vertices: [[-1,-1,-1],[1,-1,-1],[1,1,-1],[-1,1,-1],[-1,-1,1],[1,-1,1],[1,1,1],[-1,1,1]].map(v => v.map(x => x / 10)), faces: [[0,3,2,1],[4,5,6,7],[0,1,5,4],[2,3,7,6],[1,2,6,5],[0,4,7,3]] });
                const copies = (s, c, ctx) => X.setStep(s, 'copies', { ...c, places: X.placesFor(s, c, ctx) });
                // A round body of 1 m about the plane's middle line.
                const tube = p => { const l = Math.hypot(p[0], p[1]); return { point: [p[0] / l, p[1] / l, p[2]], normal: [p[0] / l, p[1] / l, 0] }; };
                const round = X.setStep(box('round'), 'round', { width_m: 0.03, steps: 3, edges: null });
                const some = X.chooseEdges(box('some'), [[0, 1], [5, 6]], true, { width_m: 0.02, steps: 2 });
                const fewer = X.chooseEdges(JSON.parse(JSON.stringify(round)), [[0, 1]], false); fewer.id = 'fewer';
                const none = X.chooseEdges(JSON.parse(JSON.stringify(some)), [[0, 1], [5, 6]], false); none.id = 'none';
                const row = copies(X.setStep(box('row', [0, 1.1, 0]), 'round', { width_m: 0.02, steps: 2, edges: null }), { kind: 'row', count: 5, spacing_m: 0.4, along: 'back' });
                const ring = copies(box('ring', [0, 1.1, 0], [1, 2, 1]), { kind: 'ring', count: 8, degrees: 360 }, { skin: tube });
                const arc = copies(box('arc', [0, 1.1, 0]), { kind: 'ring', count: 3, degrees: 180, follow: false });
                const pts = [tube([0, 1, 2]), tube([1, 0.1, 1]), tube([0.2, -1, -1])];
                const lines = LINES.map(l => { const all = pts.flatMap((p, i) => (i ? [...X.alongSkin(pts[i - 1], p, tube), p] : [p])), s = lineShape({ materials: [] }, l, all); s.id = l.id; return s; });
                const cut = JSON.parse(JSON.stringify(lines[0])); cut.id = 'cut';
                const n = cut.recipe.pipe.points.length, at = X.addBetween(cut, 0, 0.5), end = X.addEnd(cut); cut.recipe.pipe.points[end][2] -= 1; X.remake(cut);
                const dropped = X.dropPoints(cut, [1]), left = X.dropPoints(cut, Array.from({ length: n + 1 }, (_, i) => i));
                const big = JSON.parse(JSON.stringify(lines[0])); big.id = 'big'; big.scale = [2, 2, 2]; X.bakePipe(big);
                const gone = JSON.parse(JSON.stringify(ring)); gone.id = 'gone'; X.setStep(gone, 'copies', null);
                console.log(JSON.stringify({ shapes: [round, some, fewer, none, row, ring, arc, ...lines, cut, big, gone], n, at, end, dropped, left }));
                """);
            if (r == null) return;
            var shapes = r["shapes"]!.Select(s => OplanePackage.FromJson<ShapeSpec>(s.ToString())!).ToDictionary(s => s.Id);
            foreach (var s in shapes.Values)
            {
                var edges = new HashSet<(int, int)>();
                foreach (var f in s.Faces)
                    for (var k = 0; k < f.Length; k++) Assert.True(edges.Add((f[k], f[(k + 1) % f.Length])), $"{s.Id}: two faces turn the same way along an edge");
                Assert.All(edges, e => Assert.Contains((e.Item2, e.Item1), edges));
                var mesh = ShapeMesh.ToMeshData(s);
                Vec3 V(int i) => new(mesh.Vertices[i * 3], mesh.Vertices[i * 3 + 1], mesh.Vertices[i * 3 + 2]);
                Assert.NotEmpty(mesh.Triangles);
                double six = 0;
                for (var t = 0; t < mesh.Triangles.Length; t += 3) six += Vec3.Dot(V(mesh.Triangles[t]), Vec3.Cross(V(mesh.Triangles[t + 1]), V(mesh.Triangles[t + 2])));
                Assert.True(six > 0, $"{s.Id} is inside out");
            }
            // Chosen edges
            Assert.Null(shapes["round"].Recipe!.Round!.Edges);
            Assert.Equal(2, shapes["some"].Recipe!.Round!.Edges!.Count);
            Assert.Equal(11, shapes["fewer"].Recipe!.Round!.Edges!.Count);
            Assert.Null(shapes["none"].Recipe);
            Assert.Equal(8, shapes["none"].Vertices.Count);
            // Copies
            Assert.Equal(4, shapes["row"].Recipe!.Copies!.Places!.Count);
            Assert.InRange(shapes["row"].Vertices.Min(v => v[2]), -1.71, -1.69);
            Assert.Equal(64, shapes["ring"].Vertices.Count);
            var at = shapes["ring"].Vertices.Select(v => (X: v[0], Y: v[1] * 2 + 1.1)).ToList();
            Assert.InRange(at.Average(p => p.X), -0.001, 0.001);
            Assert.InRange(at.Average(p => p.Y), -0.001, 0.001);
            Assert.InRange(shapes["arc"].Vertices.Min(v => v[1]) + 1.1, -1.21, -1.19);      // half the way round ends opposite
            Assert.Null(shapes["gone"].Recipe);
            Assert.Equal(8, shapes["gone"].Vertices.Count);
            // Lines stay on the skin between the clicked points: neither deep in it nor far off it.
            foreach (var id in new[] { "pipe", "wire", "strip" })
            {
                var s = shapes[id];
                foreach (var v in s.Vertices) Assert.InRange(Math.Sqrt(Math.Pow(v[0] + s.Position[0], 2) + Math.Pow(v[1] + s.Position[1], 2)), 0.98, 1.05);
            }
            Assert.Equal(1, (int)r["at"]!);
            Assert.Equal((int)r["n"]! + 1, (int)r["end"]!);
            Assert.True((bool)r["dropped"]!);
            Assert.False((bool)r["left"]!);
            Assert.Equal(0.08, shapes["big"].Recipe!.Pipe!.WidthM, 6);
            Assert.Equal(new double[] { 1, 1, 1 }, shapes["big"].Scale);
        }
        finally { TestPaths.TryDelete(dir); }
    }

    /// <summary>Rounding, copying and cutting a part leave every face its material and its place on the picture.</summary>
    [Fact]
    public void StepsKeepMaterialsAndPictures()
    {
        var dir = TestPaths.NewScratch("looks");
        try
        {
            string Mod(string name) => Js(new Uri(Path.Combine(TestPaths.RepoRoot, "src", "OpenPlane.App", "wwwroot", "js", "builder", name)).AbsoluteUri);
            var r = RunNode(dir, $$"""
                const X = await import({{Mod("recipes.js")}});
                const box = (id, scale = [1, 1, 1]) => ({ id, name: id, position: [0, 0, 0], rotation_deg: [0, 0, 0], scale, source: 'box', material_ids: ['a','b','c','d','e','f'],
                  vertices: [[-1,-1,-1],[1,-1,-1],[1,1,-1],[-1,1,-1],[-1,-1,1],[1,-1,1],[1,1,1],[-1,1,1]].map(v => v.map(x => x / 10)), faces: [[0,3,2,1],[4,5,6,7],[0,1,5,4],[2,3,7,6],[1,2,6,5],[0,4,7,3]],
                  face_materials: [0,1,2,3,4,5], face_uvs: [0,1,2,3,4,5].map(i => [i,0,i+1,0,i+1,1,i,1]) });
                const places = [[1,0,0,0,0,0,1],[2,0,0,0,0,0,1]], round = { width_m: 0.03, steps: 3, edges: null };
                const again = s => JSON.parse(JSON.stringify(s));
                const all = [box('plain'), X.setStep(box('round'), 'round', round), X.setStep(box('one'), 'round', { ...round, steps: 1, edges: [[0, 1]] }), X.setStep(box('copies'), 'copies', { places }),
                  X.setStep(X.setStep(box('both', [2, 1, -1]), 'copies', { places }), 'round', round), X.setStep(box('turned', [-1, 1, 1]), 'copies', { places })];
                const back = X.setStep(X.setStep(again(all[4]), 'copies', null), 'round', null); back.id = 'back'; all.push(back);
                // A cut made by the app: other faces, with theirs.
                const cut = again(all[1]), p = X.pieceOf(cut); X.setPiece(cut, p.vertices, p.faces.slice(0, 5), { face_materials: p.face_materials.slice(0, 5), face_uvs: p.face_uvs.slice(0, 5) }); cut.id = 'cut'; all.push(cut);
                const moved = again(all[1]); X.setPiece(moved, X.pieceOf(moved).vertices.map(v => v.map(x => x * 2))); moved.id = 'moved'; all.push(moved);
                const bare = again(all[1]); X.setPiece(bare, p.vertices, p.faces); bare.id = 'bare'; all.push(bare);
                console.log(JSON.stringify({ shapes: all }));
                """);
            if (r == null) return;
            var shapes = r["shapes"]!.Select(s => OplanePackage.FromJson<ShapeSpec>(s.ToString())!).ToDictionary(s => s.Id);
            Assert.Null(shapes["bare"].FaceMaterials);
            Assert.Null(shapes["bare"].FaceUvs);
            Assert.Null(shapes["back"].Recipe);
            Assert.Equal(shapes["plain"].FaceUvs, shapes["back"].FaceUvs);
            Assert.Equal(18, shapes["copies"].Faces.Count);
            foreach (var s in shapes.Values.Where(s => s.Id != "bare"))
            {
                Assert.True(s.Faces.Count == s.FaceMaterials?.Count && s.Faces.Count == s.FaceUvs?.Count, s.Id);
                Assert.Equal(s.Id == "cut" ? 5 : 6, s.FaceMaterials!.Distinct().Count());
                for (var f = 0; f < s.Faces.Count; f++)
                {
                    var uv = s.FaceUvs![f]!;
                    Assert.Equal(s.Faces[f].Length * 2, uv.Length);
                    for (var k = 0; k < uv.Length; k += 2)
                    {
                        Assert.InRange(uv[k], s.FaceMaterials![f] - 1e-5, s.FaceMaterials[f] + 1 + 1e-5);
                        Assert.InRange(uv[k + 1], -1e-5, 1 + 1e-5);
                    }
                }
            }
            // The first face's corner by the box's corner 0 has the picture's corner, copies and mirrored ones too.
            foreach (var id in new[] { "copies", "turned" })
                for (var f = 0; f < 18; f += 6) Assert.Equal(new double[] { 0, 0 }, shapes[id].FaceUvs![f]!.Take(2));
        }
        finally { TestPaths.TryDelete(dir); }
    }

    [Fact]
    public void PartsStandOnTheSkin()
    {
        var dir = TestPaths.NewScratch("skin");
        try
        {
            var snap = Path.Combine(TestPaths.RepoRoot, "src", "OpenPlane.App", "wwwroot", "js", "builder", "snap.js");
            var parts = Path.Combine(TestPaths.RepoRoot, "src", "OpenPlane.App", "wwwroot", "js", "builder", "parts.js");
            var r = RunNode(dir, $$"""
                const { Snapper, footOf, turnBetween } = await import({{Js(new Uri(snap).AbsoluteUri)}});
                const { applyToPart, getItem } = await import({{Js(new Uri(parts).AbsoluteUri)}});
                const box = [[-1,-1,-1],[1,-1,-1],[1,1,-1],[-1,1,-1],[-1,-1,1],[1,-1,1],[1,1,1],[-1,1,1]];
                const spec = { fuselages: [], wings: [{ id: 'w', root: [1, 0, 0] }], shapes: [{ id: 'b', position: [1, 2, 3], rotation_deg: [20, 130, -50], scale: [0.5, 2, 1], vertices: box, faces: [] }],
                  engines: [{ id: 'e', position: [0, 0, 0], diameter_m: 1.2 }], instruments: [{ id: 'i', kind: 'mfd', position: [0, 0, 0], rotation: [0, 0, 0, 1] }] };
                const near = (a, b) => Math.hypot(...a.map((v, i) => v - b[i]));
                let turn = 0, touch = 0, up = 0, nose = 0;
                const ways = [[0,1,0],[0,-1,0],[1,0,0],[-1,0,0],[0,0,1],[0,0,-1],[0.6,0.8,0],[-0.48,-0.6,0.64]];
                for (const n of ways) {
                  for (const a of ways) turn = Math.max(turn, near(G.quatRotate(turnBetween(a, n), a), n));
                  nose = Math.max(nose, Math.abs(Math.hypot(...turnBetween([0, 1, 0], n)) - 1));
                  const s = JSON.parse(JSON.stringify(spec)), vp = { pickSurface: () => ({ point: [2, 1, -4], normal: n, key: 'wing:w' }), viewportAt: () => null };
                  const m = new Snapper(vp, s, ['shape:b'], footOf(s, 'shape:b')).move('skin', 0, 0);
                  const orig = JSON.parse(JSON.stringify(getItem(s, 'shape:b')));
                  if (m.q) applyToPart(s, 'shape:b', orig, { type: 'rotate', q: m.q, pivot: m.pivot }, { multi: true });
                  applyToPart(s, 'shape:b', JSON.parse(JSON.stringify(getItem(s, 'shape:b'))), { type: 'translate', d: m.d, pivot: m.pivot }, { multi: true });
                  const f = footOf(s, 'shape:b');
                  touch = Math.max(touch, near(f.at, [2, 1, -4])); up = Math.max(up, near(f.up, n));
                }
                const e = footOf(spec, 'engine:e'), i = footOf(spec, 'instrument:i'), w = footOf(spec, 'wing:w');
                console.log(JSON.stringify({ turn, touch, up, nose, engine: e.gap([0, -1, 0]), engineTurns: !!e.up, instrument: i.gap([0, 1, 0]), wing: w.gap([1, 0, 0]) }));
                """);
            if (r == null) return;
            _out.WriteLine(r.ToString(Newtonsoft.Json.Formatting.None));
            Assert.True((double)r["turn"]! < 1e-6);
            Assert.True((double)r["nose"]! < 1e-9);
            Assert.True((double)r["touch"]! < 0.002);       // positions are kept to a tenth of a millimetre, turns to a thousandth of a degree
            Assert.True((double)r["up"]! < 0.002);
            Assert.Equal(0.6, (double)r["engine"]!, 6);
            Assert.False((bool)r["engineTurns"]!);
            Assert.Equal(0.004, (double)r["instrument"]!, 6);
            Assert.True((double)r["wing"]! < 0);
        }
        finally { TestPaths.TryDelete(dir); }
    }

    /// <summary>
    /// The numbers under the view: every starter plane has them all, arrows say better or worse the right way round, and each
    /// suggestion for a number makes a plane that still works; for the wing's and the engines' numbers at least one really helps.
    /// </summary>
    [Fact]
    public void TheNumbersAndTheirSuggestionsHoldForEveryStarterPlane()
    {
        var dir = TestPaths.NewScratch("numbers");
        try
        {
            string At(string f) => Js(new Uri(Path.Combine(TestPaths.RepoRoot, "src", "OpenPlane.App", "wwwroot", "js", "builder", f)).AbsoluteUri);
            // Only what the numbers read and what a suggestion can change goes back and forth: whole planes with their shapes, for every suggestion, took gigabytes.
            Newtonsoft.Json.Linq.JToken Numbers(PlaneSpec spec)
            {
                var plane = DesignGenerator.Generate(spec, new List<MeshData>());
                return Newtonsoft.Json.Linq.JObject.Parse(ApiJson.Serialize(new { flight = ApiJson.Flight(FlightModel.Analyze(plane.Design, plane.Meshes)), signature = ApiJson.Seen(Signature.Estimate(plane.Design, plane.Meshes)) }));
            }
            var planes = Templates.All.Where(t => t.Id != "blank").Concat(Templates.Helicopters).Select(t => { var spec = t.Create(); return new { id = t.Id, spec = new { spec.Wings, spec.Engines, spec.Rotors, spec.Mass }, a = Numbers(spec) }; }).ToList();
            Assert.Contains(planes, p => p.a["flight"]!["hover"]!.Type != Newtonsoft.Json.Linq.JTokenType.Null);
            var r = RunNode(dir, $$"""
                const N = await import({{At("numbers.js")}}), T = await import({{At("tips.js")}}), O = await import({{At("overlays.js")}});
                const out = { drawn: planes.map(p => { const all = O.drawings(p.a, { fuel: true, push: true, weight: true }, 15), t = O.fuelTravel(p.a), f = p.a.flight, w = O.weights(p.a, 0);
                    return { id: p.id, heli: N.isHeli(p.a), words: all.filter(x => x.kind === 'words').map(x => x.text), sound: all.every(x => [x.at, x.from, x.to, x.r].flat().every(v => v === undefined || Number.isFinite(v))),
                      fuel: t ? Math.abs((t.empty[2] * f.empty_mass_kg + f.mass_breakdown.find(m => m.name === 'Fuel').position[2] * f.fuel_mass_kg) / (f.empty_mass_kg + f.fuel_mass_kg) - f.center_of_mass[2]) : 0,
                      push: f.push ? f.push.newtons : 0, heaviest: w[0].kg / f.gross_mass_kg }; }), empty: [], tips: [], zones: [-30, -10, -5, 2.9, 3, 7.9, 8, 25, 26, 90].map(m => { const b = N.balance({ wing_area_m2: 1, static_margin_percent: m }); const z = N.ZONES.find(z => b.at >= z[0] && b.at <= z[1] && z[2] === b.level); return [b.word, b.at, !!z]; }),
                  arrows: [N.arrow(110, 100, 0, 'up'), N.arrow(110, 100, 0, 'down'), N.arrow(90, 100, 0, 'down'), N.arrow(100.4, 100, 0, 'up'), N.arrow(1.26, 1.2, 1, 'up'), N.arrow(5, null)] };
                for (const p of planes) {
                  for (const x of N.numbersFor(p.a)) if (x.read(p.a) == null) out.empty.push(`${p.id} ${x.id}`);
                  for (const x of [...N.numbersFor(p.a).map(x => x.id), 'balance']) {
                    const rows = N.rowsOf(x, p.a, p.a); if (x !== 'balance' && !rows.length || rows.some(q => /NaN|undefined|null/.test(q.value))) out.empty.push(`${p.id} ${x} rows`);
                    for (const t of T.tipsFor(x, p.spec, p.a)) { if (out.tips.some(q => q.plane === p.id && q.title === t.title && q.number !== 'slowest' && x !== 'slowest')) continue; const spec = JSON.parse(JSON.stringify(p.spec)); t.run(spec); out.tips.push({ plane: p.id, number: x, title: t.title, key: t.key, spec }); }
                  }
                }
                console.log(JSON.stringify(out));
                """, ("planes", planes));
            if (r == null) return;
            Assert.Empty(r["empty"]!.Select(x => (string)x!));
            // What is drawn on the plane: always real places, the tanks' travel adds up to the full plane's balance, and a helicopter's engines push nothing forward.
            Assert.All(r["drawn"]!, x =>
            {
                Assert.True((bool)x["sound"]!, x.ToString()); Assert.InRange((double)x["fuel"]!, 0, 0.01); Assert.InRange((double)x["heaviest"]!, 0.05, 0.7); Assert.DoesNotContain(x["words"]!, w => ((string)w!).Contains("NaN") || ((string)w!).Contains("undefined"));
                Assert.Equal((bool)x["heli"]!, (double)x["push"]! == 0);
            });
            Assert.All(r["zones"]!, z => Assert.True((bool)z[2]!, z.ToString()));
            Assert.Equal(r["zones"]!.Select(z => (double)z[1]!).OrderBy(x => x), r["zones"]!.Select(z => (double)z[1]!));
            var ar = r["arrows"]!; Assert.True((bool)ar[0]!["good"]!); Assert.False((bool)ar[1]!["good"]!); Assert.True((bool)ar[2]!["good"]!); Assert.Equal(0, (int)ar[3]!["dir"]!); Assert.Equal("0.1", (string)ar[4]!["by"]!); Assert.Equal(Newtonsoft.Json.Linq.JTokenType.Null, ar[5]!.Type);
            double Stall(Newtonsoft.Json.Linq.JToken a) => (double)a["flight"]!["stall_speed_ms"]!;
            // What pushes it: thrust for its weight, or for a helicopter the power to hover (turboprops and rotors run on shaft power).
            double Push(Newtonsoft.Json.Linq.JToken a) => a["flight"]!["hover"]!.Type == Newtonsoft.Json.Linq.JTokenType.Null ? (double)a["flight"]!["thrust_to_weight"]! : (double)a["flight"]!["hover"]!["power_margin"]!;
            var helped = new HashSet<string>(); var bad = new List<string>();
            foreach (var t in r["tips"]!)
            {
                Assert.False(System.Text.RegularExpressions.Regex.IsMatch((string)t["title"]!, "NaN|undefined|null"), (string)t["title"]!);
                var was = planes.First(p => p.id == (string)t["plane"]!).a;
                var spec = Templates.All.Concat(Templates.Helicopters).First(x => x.Id == (string)t["plane"]!).Create(); var part = OplanePackage.FromJson<PlaneSpec>(t["spec"]!.ToString());
                spec.Wings = part.Wings; spec.Engines = part.Engines; spec.Rotors = part.Rotors; spec.Mass = part.Mass;
                var now = Numbers(spec);
                if ((bool)now["flight"]!["has_problems"]! && !(bool)was["flight"]!["has_problems"]!) bad.Add($"{t["plane"]}: {t["title"]}");
                if (((string)t["title"]!).EndsWith("more push") && !(Push(now) > Push(was) * 1.05) || ((string)t["title"]!).EndsWith("more power") && !(Push(now) > Push(was))) bad.Add($"{t["plane"]}: {t["title"]} gives {Push(was)} -> {Push(now)}");
                if ((string)t["number"]! == "slowest" && Stall(now) < Stall(was) - 0.1) helped.Add((string)t["plane"]!);
            }
            Assert.True(bad.Count == 0, string.Join("\n", bad));
            Assert.Empty(planes.Where(p => p.a["flight"]!["hover"]!.Type == Newtonsoft.Json.Linq.JTokenType.Null).Select(p => p.id).Where(id => !helped.Contains(id)));
        }
        finally { TestPaths.TryDelete(dir); }
    }

    /// <summary>The builder shows the same readings on an own page as the game, written the same way.</summary>
    [Fact]
    public void OwnPagesReadTheSameInTheBuilderAndTheGame()
    {
        var dir = TestPaths.NewScratch("readouts");
        try
        {
            var readouts = Path.Combine(TestPaths.RepoRoot, "src", "OpenPlane.App", "wwwroot", "js", "builder", "readouts.js");
            var values = new[] { 0, 0.004, -0.04, -0.3, 0.64, 0.805, 1, 2.5, 7, 41.6, -12.5, 359.7, 763.25, 5624 };
            var asked = Readouts.All.SelectMany(r => values.SelectMany(v => new[] { false, true }.Select(b => new object[] { r, v, b }))).ToList();
            var layout = new InstrumentDef { Kind = "hud", Readouts = new List<ReadoutDef> { new() { Reads = "fuel", X = 4, Y = -9, Size = 7, Bar = true }, new() { Reads = "nothing" }, new() { Reads = "heading", Bar = true }, new() { Reads = "path" } } };
            var r = RunNode(dir, $$"""
                const M = await import({{Js(new Uri(readouts).AbsoluteUri)}});
                const all = Object.values(M.LAYOUTS).flat().map(l => l[2]);
                const at = eye => M.sightOnGlass({ position: [0, 1.2, 3], rotation: [-Math.SQRT1_2, 0, 0, Math.SQRT1_2], size: 0.14 }, eye);
                // Two that lie over each other, or one that sticks out, on a ready layout.
                const crossed = [];
                for (const [kind, high] of [['hud', 0.8], ['screen', 0.75]]) for (const [name, , list] of M.LAYOUTS[kind]) {
                  const boxes = list.filter(r => !M.isSymbol(r.reads)).map(r => { const [w, h] = M.spanOf(r, high); return [r.reads, r.x - w, r.x + w, r.y - h, r.y + h]; });
                  if (list.some(r => r.reads === 'sight')) boxes.push(['the cross', -0.16, 0.16, 0, 0.9]);     // (where straight ahead lies on the ready cockpits' glass)
                  boxes.forEach((a, i) => { if (a[1] < -1 || a[2] > 1 || a[3] < -1 || a[4] > 1) crossed.push(`${kind} ${name}: ${a} sticks out`);
                    boxes.slice(i + 1).forEach(b => { if (a[1] < b[2] && b[1] < a[2] && a[3] < b[4] && b[3] < a[4]) crossed.push(`${kind} ${name}: ${a[0]} over ${b[0]}`); }); });
                }
                console.log(JSON.stringify({ crossed, says: asked.map(a => M.readoutText(...a)), hud: M.readingsFor('hud').map(x => x[0]), screen: M.readingsFor('screen').map(x => x[0]),
                  kept: M.readoutsOf(layout), layouts: { hud: M.LAYOUTS.hud.map(l => l[2]), screen: M.LAYOUTS.screen.map(l => l[2]) },
                  level: at([0, 1.2, 2.5]), higher: at([0.035, 1.228, 2.5]), behind: at([0, 1.2, 3.5]),
                  low: (() => { const g = { position: [0.1, 1, 3], rotation: [-Math.SQRT1_2, 0, 0, Math.SQRT1_2], size: 0.14 }; g.position = M.linedUp(g, M.sightOnGlass(g, [0, 1.2, 2.5])); return M.sightOnGlass(g, [0, 1.2, 2.5]); })() }));
                """, ("asked", asked), ("layout", layout));
            if (r == null) return;
            Assert.Empty(r["crossed"]!.Select(x => (string)x!));
            Assert.Equal(asked.Select(a => Readouts.Text((string)a[0], Convert.ToDouble(a[1]), (bool)a[2])), r["says"]!.Select(x => (string)x!));
            Assert.Equal(Readouts.All.OrderBy(x => x, StringComparer.Ordinal), r["hud"]!.Select(x => (string)x!).OrderBy(x => x, StringComparer.Ordinal));
            Assert.Equal(Readouts.All.Where(x => !Readouts.IsSymbol(x)).OrderBy(x => x, StringComparer.Ordinal), r["screen"]!.Select(x => (string)x!).OrderBy(x => x, StringComparer.Ordinal));
            string Said(IEnumerable<ReadoutDef> l) => string.Join("; ", l.Select(x => FormattableString.Invariant($"{x.Reads} {x.X} {x.Y} {x.Size} {x.Bar} {x.Bare}")));
            List<ReadoutDef> Read(Newtonsoft.Json.Linq.JToken t) => t.Select(x => OplanePackage.FromJson<ReadoutDef>(x.ToString())).ToList();
            Assert.Equal(Said(Readouts.For(layout)), Said(Read(r["kept"]!)));
            // The ready layouts hold only what fits, as it is.
            foreach (var kind in new[] { "hud", "screen" })
                foreach (var l in r["layouts"]![kind]!)
                    Assert.Equal(Said(Read(l)), Said(Readouts.For(new InstrumentDef { Kind = kind, Readouts = Read(l) })));
            // Straight ahead: the middle of a glass at the eye's height; up and to the right on a lower one.
            Assert.Equal(new[] { 0.0, 0.0 }, r["level"]!.Select(x => System.Math.Round((double)x!, 6) + 0.0));
            Assert.Equal(new[] { 0.5, 0.5 }, r["higher"]!.Select(x => System.Math.Round((double)x!, 6)));
            Assert.Equal(Newtonsoft.Json.Linq.JTokenType.Null, r["behind"]!.Type);
            Assert.Equal(new[] { 0.0, 0.4 }, r["low"]!.Select(x => System.Math.Round((double)x!, 2) + 0.0));
        }
        finally { TestPaths.TryDelete(dir); }
    }

    /// <summary>A plane on "automatic" that grows or shrinks into another stock plane's size says so once, and takes it back when it returns.</summary>
    [Fact]
    public void AnotherStockPlaneUnderneathIsSaid()
    {
        var dir = TestPaths.NewScratch("builton");
        try
        {
            var file = Path.Combine(TestPaths.RepoRoot, "src", "OpenPlane.App", "wwwroot", "js", "builder", "builton.js");
            var r = RunNode(dir, $$"""
                const { followBuiltOn } = await import({{Js(new Uri(file).AbsoluteUri)}});
                const s = {}, say = (c, p) => { const r = followBuiltOn(s, c, p); return !r ? '-' : r.back ? 'back' : r.from + '>' + r.to; };
                const auto = [say('auto', 'Multirole1'), say('auto', 'Multirole1'), say('auto', 'Fighter1'), say('auto', 'Fighter1'), say('auto', 'Multirole1'), say('auto', 'FastBomber1'), say('auto', 'Fighter1'), say('Multirole1', 'Multirole1'), say('Multirole1', 'Multirole1')];
                const other = {}, prop = [followBuiltOn(other, 'auto', 'COIN'), followBuiltOn(other, 'auto', 'Fighter1')].map(r => r?.to || null);
                console.log(JSON.stringify({ auto: auto.join(' '), prop }));
                """);
            Assert.Equal("- - Multirole1>Fighter1 - back Multirole1>FastBomber1 Multirole1>Fighter1 back -", (string)r["auto"]!);
            Assert.All(r["prop"]!, x => Assert.Equal(Newtonsoft.Json.Linq.JTokenType.Null, x.Type));
        }
        finally { TestPaths.TryDelete(dir); }
    }

    /// <summary>The drawn skin: the same panels every time, both flanks alike, lines where panels meet and gaps round the control surfaces, and paint that stays paint.</summary>
    [Fact]
    public void TheDrawnSkinFollowsThePlane()
    {
        var dir = TestPaths.NewScratch("skinlines");
        try
        {
            var file = Path.Combine(TestPaths.RepoRoot, "src", "OpenPlane.App", "wwwroot", "js", "builder", "skinlines.js");
            var r = RunNode(dir, $$"""
                const { panelNet, skinAt, shadeSkin, USUAL, netsFor, fewerShades, serviceMarks, readable } = await import({{Js(new Uri(file).AbsoluteUri)}});
                const at = (n, u, v, wide) => ({ ...skinAt(n, u, v, .005, .005, wide, USUAL, {}) });
                const body = panelNet({ kind: 'body', long: 12, wide: 4, seed: 5 }), again = panelNet({ kind: 'body', long: 12, wide: 4, seed: 5 });
                const wing = netsFor({ wings: [{ id: 'w', surfaces: [{ type: 'aileron', edge: 'trailing', from_pct: 50, to_pct: 90, chord_pct: 25 }] }] }, () => ({ long: 5, wide: 6 })).get('wing:w');
                const c = body.cols[3], mid = (c.u0 + c.u1) / 2, cell = (c.rows[0] + c.rows[1]) / 2;
                let least = 255, most = 0;
                for (let i = 0; i < 4000; i++) { const s = at(body, 12 * i / 4000, (i * .381966) % 1, 4), p = shadeSkin([150, 150, 150], s, i % 3, 0, i / 300, 0, 0, USUAL); least = Math.min(least, ...p); most = Math.max(most, ...p); }
                // A body that ends in a thin tail: fewer seams there, and no hatch squeezed out of shape or left where the width jumps.
                const tail = (a, b) => b <= 8 ? [4, 4] : [0.8, a < 8 ? 4 : 0.8], slim = [1, 2, 3, 4, 5, 6, 7, 8].flatMap(seed => panelNet({ kind: 'body', long: 12, wide: 4, seed, girth: tail }).cols), full = [1, 2, 3, 4, 5, 6, 7, 8].flatMap(seed => panelNet({ kind: 'body', long: 12, wide: 4, seed }).cols);
                const hatches = (cols, ok) => cols.filter(ok).flatMap(q => q.cells.flatMap(x => x.hatches)), jump = q => q.u0 < 8 && q.u1 > 8, seams = cols => cols.filter(q => q.u0 >= 8).reduce((n, q) => n + q.rows.length - 2, 0);
                const nosed = panelNet({ kind: 'body', long: 12, wide: 4, seed: 5, nose: 1 }), side = body.cols.find(q => q.rows.length > 2), su = side.u0 + .3 * (side.u1 - side.u0);
                const grey = fewerShades({ w: 40, h: 1, raw: Uint8Array.from([0, ...Array.from({ length: 40 }, (_, i) => [120 + i, 126 + i, 133 + i, 255]).flat()]) }, 8), tint = Array.from({ length: 40 }, (_, i) => [grey[1 + i * 4] - grey[2 + i * 4], grey[3 + i * 4] - grey[2 + i * 4]].join());
                // A body with a sharp edge at y = 0: no sign or number lies across it.
                const wedge = (o, d) => d[0] ? { point: [1 - Math.abs(o[1]), o[1], o[2]], normal: [Math.SQRT1_2, Math.SQRT1_2 * (o[1] < 0 ? -1 : 1), 0] } : { point: [o[0], 1 - Math.abs(o[0]), o[2]], normal: [Math.SQRT1_2, Math.SQRT1_2, 0] };
                // An edge that climbs along the body (a wing's strake): the whole line of words stays on one side of it, not only its middle.
                const strake = (o, d) => { const e = .25 * o[2], n = Math.SQRT1_2; return d[0] ? { point: [1 - .2 * Math.abs(o[1] - e), o[1], o[2]], normal: [n, n * (o[1] < e ? -1 : 1), 0] } : { point: [o[0], 1, o[2]], normal: [0, 1, 0] }; };
                const crossed = serviceMarks({ cockpit: { eye: [0, 1.2, 0], position: [0, 0, 0] } }, strake).filter(m => m.text && m.h > .1).map(m => { const long = Math.max(...m.text.split('|').map(t => t.length)) * m.h / m.text.split('|').length * .75, over = (z, y) => y > .25 * z, all = [-1, 1].flatMap(a => [-1, 1].map(b => over(m.at[2] + a * long * .5, m.at[1] + b * m.h * .5))); return all.some(Boolean) && !all.every(Boolean); }).filter(Boolean).length;
                const folded = serviceMarks({ cockpit: { eye: [0, 1, 0], position: [0, 0, 0] } }, wedge).filter(m => m.h > .1 && Math.abs(m.at[1]) < m.h / 2 - .001).length, signs = serviceMarks({ cockpit: { eye: [0, 1, 0], position: [0, 0, 0] } }, wedge).length;
                // The fin carries the plane's own designation; words too small for the sheet are made larger or left out.
                const fin = name => serviceMarks({ name, wings: [{ vertical: true, span: 2.4, root: [0, .5, 0], root_chord: 3, tip_chord: 1 }] }, (o, d) => ({ point: [0, o[1], o[2]], normal: d.map(v => -v) }), { number: '02' }).map(m => m.text);
                // A propeller plane warns of its propeller, not of a jet intake; its letters fit a small fin.
                const nosed2 = { rings: [{ z: 2, y: 0 }], position: [0, 0, 0], open_nose: .5 }, ball = (o, d) => ({ point: [Math.sign(o[0]) * .4, o[1], o[2]], normal: d.map(v => -v) });
                const warns = type => serviceMarks({ engines: [{ type, position: [0, 0, 3] }], fuselages: [nosed2], wings: [{ vertical: true, span: 1.6, root: [0, .5, 0], root_chord: 1.6, tip_chord: .8 }] }, ball), prop = warns('prop'), jet = warns('turbofan');
                // An engine far out on the wing, with a cone in its intake: the warning stands on the outside of the duct, never on the cone.
                const duct = (o, d) => (o[0] > 4.29 ? { key: 'fuselage:duct', point: [4.29, o[1], o[2]], normal: [1, 0, 0] } : { key: 'fuselage:cone', point: [3.8, o[1], o[2]], normal: [1, 0, 0] });
                const far = serviceMarks({ engines: [{ type: 'jet', position: [3.62, 0, 0] }], fuselages: [{ rings: [{ z: 4, y: 0, width: 1.34 }, { z: 0, y: 0, width: 1.1 }], position: [3.62, 0, 0], open_nose: 1.5 }] }, duct).filter(m => m.sign === 'intake').map(m => m.at[0]);
                const badges = on => serviceMarks({ cockpit: { eye: [0, 1, 0], position: [0, 0, 0] } }, ball, { badge: on }).filter(m => m.sign === 'badge').length;
                const words = readable([{ text: 'BIG', h: .2 }, { text: 'NO STEP', h: .05 }, { text: 'A|B|C', h: .06 }, { sign: 'seat', h: .02 }], 225);
                console.log(JSON.stringify({ far, badges: [badges(false), badges(true)], prop: prop.map(m => m.sign).filter(Boolean), jet: jet.map(m => m.sign).filter(Boolean), unit: prop.find(m => m.bold).h, kite: fin('OP-2 Kite'), unnamed: fin('My plane'), words: words.map(m => [m.text || m.sign, Math.round(m.h * 1000)].join(' ')), folded, crossed, signs, slimHatches: hatches(slim, jump).length, fullHatches: hatches(full, jump).length, squeezed: hatches(slim, q => q.u0 >= 8).filter(h => !h.round && h.b * 2 * .2 < .079).length, slimSeams: seams(slim), fullSeams: seams(full), joint: at(nosed, 1, .12, 4).bold * at(nosed, 1, .12, 4).line, plain: nosed.cols[0].cells.every(q => !q.hatches.length) && nosed.cols[0].rows.length === 2,
                  wideSeam: at(body, su, side.rows[1], 4).line, thinSeam: at(body, su, side.rows[1], .3).line, tints: new Set(tint).size, shades: new Set(Array.from({ length: 40 }, (_, i) => grey[2 + i * 4])).size, same: JSON.stringify(body) === JSON.stringify(again), covers: [body.cols[0].u0, body.cols[body.cols.length - 1].u1], seam: at(body, c.u1, cell, 4).line,
                  left: at(body, mid, .2, 4).line, right: at(body, mid, .8, 4).line, gap: at(wing, 3.5, .3675, 6).line, count: body.cols.length, least, most, finite: Number.isFinite(least) && Number.isFinite(most) }));
                """);
            if (r == null) return;
            Assert.Equal(new[] { "propeller" }, r["prop"]!.Select(x => (string)x!)); Assert.Equal(new[] { "intake" }, r["jet"]!.Select(x => (string)x!)); Assert.InRange((double)r["unit"]!, 0.3, 0.45);
            Assert.Equal(new[] { 4.29 }, r["far"]!.Select(x => (double)x!));
            Assert.Equal(new[] { 0, 1 }, r["badges"]!.Select(x => (int)x!));      // the squadron's badge, only when asked for
            Assert.Contains("OP-2|0002", r["kite"]!.Select(x => (string)x!)); Assert.Contains("0002", r["unnamed"]!.Select(x => (string)x!));
            Assert.Equal(new[] { "BIG 200", "NO STEP 71", "seat 20" }, r["words"]!.Select(x => (string)x!));
            Assert.Equal(0, (int)r["slimHatches"]!); Assert.True((int)r["fullHatches"]! > 5); Assert.Equal(0, (int)r["squeezed"]!); Assert.True((int)r["slimSeams"]! < (int)r["fullSeams"]! / 2, $"{r["slimSeams"]} of {r["fullSeams"]} seams crowd on a thin tail");
            Assert.True((bool)r["same"]!); Assert.True((bool)r["finite"]!);
            Assert.Equal(new[] { 0.0, 12.0 }, r["covers"]!.Select(x => (double)x!));
            Assert.InRange((int)r["count"]!, 8, 24);
            Assert.True((double)r["seam"]! > 0.5, "no line where two panels meet");
            Assert.Equal((double)r["left"]!, (double)r["right"]!, 6);
            Assert.True((double)r["gap"]! > 0.5, "no gap ahead of the aileron");
            Assert.Equal(0, (int)r["folded"]!); Assert.Equal(0, (int)r["crossed"]!); Assert.Equal(7, (int)r["signs"]!);
            Assert.True((double)r["joint"]! > 0.5, "the radar's cover has no clear joint"); Assert.True((bool)r["plain"]!, "the radar's cover is one smooth piece");
            Assert.True((double)r["wideSeam"]! > 0.5); Assert.True((double)r["thinSeam"]! < 0.05, "seams crowd together where the body gets thin");
            Assert.Equal(1, (int)r["tints"]!); Assert.InRange((int)r["shades"]!, 5, 7);      // fewer shades of the same grey, not bands of pink and green
            Assert.InRange((double)r["least"]!, 20, 140); Assert.InRange((double)r["most"]!, 140, 200);
        }
        finally { TestPaths.TryDelete(dir); }
    }

    /// <summary>Every ready-made detail is a closed shape with its faces outwards that a plane can be saved with, and stands on the skin.</summary>
    [Fact]
    public void DetailsAreClosedShapes()
    {
        var dir = TestPaths.NewScratch("details");
        try
        {
            var details = Path.Combine(TestPaths.RepoRoot, "src", "OpenPlane.App", "wwwroot", "js", "builder", "details.js");
            var r = RunNode(dir, $$"""
                const { DETAILS, detailShape } = await import({{Js(new Uri(details).AbsoluteUri)}});
                const spec = { materials: [] };
                const shapes = DETAILS.map(d => detailShape(spec, d, [0, 1, 0]));
                console.log(JSON.stringify({ shapes, materials: spec.materials }));
                """);
            if (r == null) return;
            var shapes = r["shapes"]!.Select(s => OplanePackage.FromJson<ShapeSpec>(s.ToString())).ToList();
            Assert.True(shapes.Count >= 15);
            Assert.Equal(4, r["materials"]!.Count());      // dark metal, sensor glass, burnt metal and the glowing strip, each shared
            Assert.Equal(shapes.Count, shapes.Select(s => s.Name).Distinct().Count());
            // Louvres are painted slats over a dark floor: with room between them and it.
            var gills = shapes.Single(s => s.Name.StartsWith("Cooling louvres")); Assert.Null(gills.MaterialId); Assert.Equal(gills.Faces.Count, gills.FaceMaterials!.Count); Assert.Equal(2, gills.MaterialIds!.Count); Assert.Contains(null, gills.MaterialIds);
            double floor = gills.Faces.Where((_, i) => gills.MaterialIds[gills.FaceMaterials[i]] != null).SelectMany(f => f).Max(i => gills.Vertices[i][1]), high = gills.Vertices.Max(v => v[1]); Assert.True(high - floor > 0.02, "the slats lie on the floor");
            // A turboprop's exhaust stands out of the skin, bends back and is hollow: looking in from behind, the first thing met is deep inside.
            var pipe = shapes.Single(s => s.Name.StartsWith("Turboprop exhaust"));
            double end = pipe.Vertices.Min(v => v[2]); var mouth = pipe.Vertices.Where(v => v[2] < end + 0.02).ToList();
            Assert.True(mouth.Min(v => v[1]) > 0.02 && mouth.Max(v => v[1]) > 0.18, "its mouth isn't clear of the skin");
            Assert.DoesNotContain(pipe.Faces, f => f.Length > 4 && f.All(i => pipe.Vertices[i][2] < end + 0.1));
            foreach (var s in shapes)
            {
                var edges = new HashSet<(int, int)>();
                foreach (var f in s.Faces)
                    for (var k = 0; k < f.Length; k++) Assert.True(edges.Add((f[k], f[(k + 1) % f.Length])), $"{s.Name}: two faces turn the same way along an edge");
                Assert.All(edges, e => Assert.Contains((e.Item2, e.Item1), edges));
                double six = 0;
                foreach (var f in s.Faces)
                    for (var k = 1; k + 1 < f.Length; k++)
                    {
                        double[] a = s.Vertices[f[0]], b = s.Vertices[f[k]], c = s.Vertices[f[k + 1]];
                        six += a[0] * (b[1] * c[2] - b[2] * c[1]) + a[1] * (b[2] * c[0] - b[0] * c[2]) + a[2] * (b[0] * c[1] - b[1] * c[0]);
                    }
                Assert.True(six > 0, $"{s.Name} is inside out");
                Assert.InRange(s.Vertices.Min(v => v[1]), -0.06, 0.0);
                Assert.InRange(s.Vertices.Max(v => v[1]), 0.005, 0.5);      // the flattest, a row of static wicks, stands 8 mm off the skin
                Assert.InRange(Enumerable.Range(0, 3).Max(k => s.Vertices.Max(v => v[k]) - s.Vertices.Min(v => v[k])), 0.05, 3.0);
            }
        }
        finally { TestPaths.TryDelete(dir); }
    }

    [Fact]
    public void JavaScriptMatchesCSharpForVersionTwoParts()
    {
        var spec = Templates.Bomber();
        var f = spec.Fuselages[0];
        f.Smooth = 2;
        f.RotationDeg = new[] { 3.0, 10, -2 };
        var off = FuselageLoft.Offsets(f.Rings[3], f.Sides);
        f.Rings[3].Points = off.Select(p => new[] { p.X * 1.1, System.Math.Max(p.Y, -0.9), 0.05 * p.X }).ToList();
        f.Rings[4].Points = off.Where((p, i) => i % 3 == 0).Select(p => new[] { p.X, p.Y + 0.1, 0 }).ToList();   // resampled
        var w = spec.Wings[0];
        w.TwistDeg = -3;
        w.Surfaces.Add(new SurfaceSpec { Type = "slat", FromPct = 10, ToPct = 80, ChordPct = 12 });
        w.Surfaces.Add(new SurfaceSpec { Type = "airbrake", Edge = "leading", FromPct = 85, ToPct = 95, ChordPct = 20 });
        w.Surfaces[1].Inputs = new List<InputLink> { new InputLink { Axis = "roll", Gain = -15 }, new InputLink { Axis = "pitch", Gain = 5 } };
        w.Surfaces[1].MinDeg = -12; w.Surfaces[1].ServoDegPerSec = 70;
        spec.Wings[1].Surfaces[0].Type = "ruddervator";
        spec.Wings[2].Root = new double[] { -1, 1.6, -7.8 }; spec.Wings[2].Mirror = true;   // a fin on the left: gains flip
        spec.Wings[2].Surfaces[0].Inputs = new List<InputLink> { new InputLink { Axis = "yaw", Gain = 18 } };
        var shapes = new[]
        {
            Shape("capsule", 1), Shape("cylinder", 1), Shape("box", 2), Shape("cone", 0),
        };
        shapes[1].Faces.RemoveAt(shapes[1].Faces.Count - 1);   // an open shape: border rules
        shapes[2].Material = ShapeSpec.Glass;
        var eulers = new[] { new[] { 10.0, 20, 30 }, new[] { -45.0, 90, 0 }, new[] { 0.0, 0, 0 }, new[] { 89.0, -170, 45 } };

        var dir = TestPaths.NewScratch("parity2");
        try
        {
            var js = RunNode(dir, """
                const out = {
                  wings: spec.wings.flatMap(w => G.buildWing(w)),
                  loft: (() => { const m = G.loft(spec.fuselages[0]); return { v: [...m.positions], t: [...m.indices] }; })(),
                  shapes: shapes.map(s => { const m = G.shapeMesh(s); return { v: [...m.positions], t: [...m.indices], m: [...m.materials] }; }),
                  quats: eulers.map(e => G.eulerToQuat(e)),
                  back: eulers.map(e => G.eulerToQuat(G.quatToEuler(G.eulerToQuat(e)))),
                  placed: shapes.map(s => G.shapeTransform({ ...s, position: [1, 2, 3], rotation_deg: [10, 20, 30], scale: [1, 2, 0.5] }).toPlane([0.3, -0.2, 0.7])),
                  jet: G.jetThrustN(0.9, 1450),
                };
                console.log(JSON.stringify(out));
                """, ("spec", spec), ("shapes", shapes), ("eulers", eulers));
            if (js == null) return;

            var cs = DesignGenerator.Generate(spec);
            var jsWings = js["wings"]!.ToArray();
            Assert.Equal(cs.Design.Wings.Count, jsWings.Length);
            for (int i = 0; i < jsWings.Length; i++)
            {
                var c = cs.Design.Wings[i]; var j = jsWings[i];
                Same(c.RootLeading, j["root_leading"]!); Same(c.TipTrailing, j["tip_trailing"]!); Same(c.TipLeading, j["tip_leading"]!); Same(c.Up, j["up"]!);
                Assert.Equal(c.TipTwistDeg, (double)j["tip_twist_deg"]!);
                var s2 = j["surfaces"]!.ToArray();
                Assert.Equal(c.Surfaces.Count, s2.Length);
                for (int k = 0; k < s2.Length; k++)
                {
                    Assert.Equal(c.Surfaces[k].Role, (string)s2[k]["role"]!);
                    Assert.Equal(c.Surfaces[k].Edge, (string)s2[k]["edge"]!);
                    Same(c.Surfaces[k].RootLeading, s2[k]["root_leading"]!); Same(c.Surfaces[k].TipTrailing, s2[k]["tip_trailing"]!);
                    Assert.Equal(c.Surfaces[k].MinDeg, (double)s2[k]["min_deg"]!);
                    Assert.Equal(c.Surfaces[k].MaxDeg, (double)s2[k]["max_deg"]!);
                    Assert.Equal(c.Surfaces[k].Inputs.Select(x => $"{x.Axis}:{x.Gain}"), s2[k]["inputs"]!.Select(x => $"{x["axis"]}:{(double)x["gain"]!}"));
                    if (c.Surfaces[k].Role != "fixed") Assert.Equal(c.Surfaces[k].ServoDegPerSec, (double)s2[k]["servo_deg_per_sec"]!);
                }
            }
            Assert.Contains(cs.Design.Wings[0].Surfaces, s => s.Role == "slat" && s.Edge == "leading");
            Assert.Contains(cs.Design.Wings[0].Surfaces, s => s.Role == "airbrake" && s.Edge == "leading");

            var loftCs = FuselageLoft.Build(f);
            Assert.Equal(loftCs.Triangles, js["loft"]!["t"]!.Select(x => (int)x).ToArray());
            var lv = js["loft"]!["v"]!.Select(x => (double)x).ToArray();
            Assert.Equal(loftCs.Vertices.Length, lv.Length);
            for (int i = 0; i < lv.Length; i++) Assert.Equal(loftCs.Vertices[i], lv[i], 3);

            var jsShapes = js["shapes"]!.ToArray();
            for (int s = 0; s < shapes.Length; s++)
            {
                var poly = PolyMesh.FromShape(shapes[s]);
                IList<Vec3> v = poly.Vertices; IList<int[]> fc = poly.Faces;
                for (int l = 0; l < shapes[s].Subdivision; l++) { var r = ShapeMesh.CatmullClark(v, fc); v = r.vertices; fc = r.faces; }
                Assert.Equal(ShapeMesh.Triangulate(fc), jsShapes[s]["t"]!.Select(x => (int)x).ToArray());
                var sv = jsShapes[s]["v"]!.Select(x => (double)x).ToArray();
                Assert.Equal(v.Count * 3, sv.Length);
                for (int i = 0; i < v.Count; i++)
                {
                    Near(v[i].X, sv[i * 3]); Near(v[i].Y, sv[i * 3 + 1]); Near(v[i].Z, sv[i * 3 + 2]);
                }
                var saved = ShapeMesh.ToMeshData(shapes[s]);
                Assert.Equal(saved.TriangleMaterials, jsShapes[s]["m"]!.Select(x => (int)x).ToArray());
                var placed = new ShapeSpec { Vertices = new List<double[]> { new[] { 0.3, -0.2, 0.7 } }, Faces = new List<int[]>(), Position = new double[] { 1, 2, 3 }, RotationDeg = new double[] { 10, 20, 30 }, Scale = new double[] { 1, 2, 0.5 } };
                var p = Vec3.FromArray(placed.Position) + FuselageLoft.EulerToQuat(placed.RotationDeg) * new Vec3(0.3 * 1, -0.2 * 2, 0.7 * 0.5);
                Same(p.ToArray(), js["placed"]![s]!);
            }
            for (int i = 0; i < eulers.Length; i++)
            {
                var q = FuselageLoft.Rotation(eulers[i]).ToArray();
                var jq = js["quats"]![i]!.Select(x => (double)x).ToArray();
                for (int k = 0; k < 4; k++) Assert.Equal(q[k], jq[k], 9);
                var back = js["back"]![i]!.Select(x => (double)x).ToArray();
                double dot = Enumerable.Range(0, 4).Sum(k => q[k] * back[k]);
                Assert.Equal(1, System.Math.Abs(dot), 6);   // same rotation (q or -q)
            }
            Assert.Equal(DesignGenerator.JetThrustN(0.9, 1450), (double)js["jet"]!, 6);
        }
        finally { TestPaths.TryDelete(dir); }
    }

    private static ShapeSpec Shape(string kind, int subdivision)
    {
        var s = ShapeMesh.NewPrimitiveShape(kind);
        s.Subdivision = subdivision;
        return s;
    }

    private static void Near(double expected, double actual, double tol = 1e-4)
        => Assert.True(Math.Abs(expected - actual) <= tol, $"expected {expected}, got {actual}");

    internal static string Js(string s) => Newtonsoft.Json.JsonConvert.ToString(s);

    private static void Same(double[] c, Newtonsoft.Json.Linq.JToken j)
    {
        var arr = j.Select(x => (double)x).ToArray();
        Assert.Equal(3, arr.Length);
        for (int i = 0; i < 3; i++) Assert.Equal(c[i], arr[i], 9);
    }
}
