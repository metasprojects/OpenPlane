using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Newtonsoft.Json;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;
using OpenPlane.Core.Physics;
using OpenPlane.Core.Preview;
using OpenPlane.Core.Skin;
using Xunit;
using Xunit.Abstractions;

namespace OpenPlane.Core.Tests;

/// <summary>Files hold each corner once and rounded (<see cref="MeshData.Packed"/>). A file from before that loads as it always did, and every starter plane looks, weighs and flies the same from either.</summary>
public class PackedMeshTests
{
    private readonly ITestOutputHelper _out;
    public PackedMeshTests(ITestOutputHelper o) => _out = o;
    public static TheoryData<string> Ids { get { var d = new TheoryData<string>(); foreach (var t in Templates.All.Concat(Templates.Helicopters)) if (t.Id != "blank") d.Add(t.Id); d.Add("plain fighter"); d.Add("plain bomber"); return d; } }

    private static (PlaneSpec spec, IReadOnlyDictionary<string, byte[]> images) Plane(string id)
    {
        if (id.StartsWith("plain ")) return (id == "plain bomber" ? Templates.Bomber() : Templates.Fighter(), new Dictionary<string, byte[]>());
        var t = Templates.Find(id) ?? Templates.FindHelicopter(id)!; return (t.Create(), t.Images.ToDictionary(p => p.Key, p => p.Value));
    }

    /// <summary>A file as OpenPlane wrote it before: every number of the meshes in full, each triangle with the corners it was made with.</summary>
    private static void WriteAsBefore(string path, AircraftDesign design, List<MeshData> meshes)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        void Put(string name, string text) { using var w = new StreamWriter(zip.CreateEntry(name).Open()); w.Write(text); }
        Put(OplanePackage.DesignEntry, OplanePackage.ToJson(design));
        Put(OplanePackage.MeshesEntry, JsonConvert.SerializeObject(meshes, new JsonSerializerSettings { ContractResolver = OplanePackage.Json.ContractResolver, Culture = System.Globalization.CultureInfo.InvariantCulture }));
    }

    [Theory, MemberData(nameof(Ids))]
    public void AStarterPlaneIsTheSameFromAnOldFileAndANewOne(string id)
    {
        var (spec, images) = Plane(id); var g = DesignGenerator.Generate(spec, new List<MeshData>()); var dir = Directory.CreateTempSubdirectory("op-packed").FullName;
        try
        {
            string before = Path.Combine(dir, "before.oplane"), after = Path.Combine(dir, "after.oplane"), again = Path.Combine(dir, "again.oplane");
            WriteAsBefore(before, g.Design, g.Meshes); OplanePackage.Write(after, g.Design, g.Meshes);
            var old = OplanePackage.Read(before); var now = OplanePackage.Read(after);
            // Reading changes nothing in an old file.
            Assert.Equal(g.Meshes.Count, old.Meshes.Count); for (int i = 0; i < old.Meshes.Count; i++) { Assert.Equal(g.Meshes[i].Vertices, old.Meshes[i].Vertices); Assert.Equal(g.Meshes[i].Triangles, old.Meshes[i].Triangles); }
            // Saved again it is the same as the new one.
            OplanePackage.Write(again, old.Design, old.Meshes); var third = OplanePackage.Read(again);

            Assert.Equal(old.Meshes.Count, now.Meshes.Count); double all = 0, off = 0;
            for (int i = 0; i < old.Meshes.Count; i++)
            {
                MeshData a = old.Meshes[i], b = now.Meshes[i]; Assert.Equal(b.Vertices, third.Meshes[i].Vertices); Assert.Equal(b.Triangles, third.Meshes[i].Triangles);
                Assert.Equal(a.Name, b.Name); Assert.Equal(a.Role, b.Role); Assert.Equal(a.TriangleMaterials, b.TriangleMaterials); Assert.Equal(a.Materials, b.Materials); Assert.Equal(a.Triangles.Length, b.Triangles.Length);
                Assert.Equal(JsonConvert.SerializeObject(a.Motion), JsonConvert.SerializeObject(b.Motion)); Assert.Equal(JsonConvert.SerializeObject(a.Covers), JsonConvert.SerializeObject(b.Covers));
                var (na, area) = Shading(a); var (nb, _) = Shading(b);
                for (int k = 0; k < na.Length; k++) { all += area[k / 3]; if (Vec3.Dot(na[k], nb[k]) < 0.9986) off += area[k / 3]; }      // (3 degrees)
            }
            long big = new FileInfo(before).Length, small = new FileInfo(after).Length;
            // The numbers the app and the game take from the meshes.
            FlightReport x = FlightModel.Analyze(old.Design, old.Meshes), y = FlightModel.Analyze(now.Design, now.Meshes);
            void Same(string what, double p, double q) => Assert.True(p == q || System.Math.Abs(p - q) <= 0.002 * System.Math.Max(System.Math.Abs(p), 0.05), $"{what}: {p} became {q}");
            Same("empty mass", x.EmptyMassKg, y.EmptyMassKg); Same("skin", x.WettedAreaM2, y.WettedAreaM2); Same("slowest", x.SlowestMs, y.SlowestMs); Same("pitch reach", x.PitchReach, y.PitchReach); Same("run", x.RunwayNeededM, y.RunwayNeededM);
            Assert.InRange(y.StaticMarginPercent - x.StaticMarginPercent, -0.1, 0.1); Assert.Equal(x.Checks.Select(c => c.Level), y.Checks.Select(c => c.Level));
            CockpitOpening? p0 = CockpitOpening.Plan(old.Design, old.Meshes), p1 = CockpitOpening.Plan(now.Design, now.Meshes); Assert.Equal(p0 == null, p1 == null);
            if (p0 != null) foreach (var (p, q) in new[] { (p0.Z0, p1!.Z0), (p0.Z1, p1.Z1), (p0.X0, p1.X0), (p0.X1, p1.X1), (p0.Floor, p1.Floor) }) Assert.InRange(q - p, -0.01, 0.01);
            // And its picture.
            byte[] one = Png.Decode(PlanePicture.RenderPng(old.Design, old.Meshes, images.ToDictionary(p => p.Key, p => p.Value)), 4096, out int w, out int h)!, two = Png.Decode(PlanePicture.RenderPng(now.Design, now.Meshes, images.ToDictionary(p => p.Key, p => p.Value)), 4096, out int w2, out int h2)!;
            Assert.Equal((w, h), (w2, h2)); int changed = 0; for (int i = 0; i < one.Length; i += 4) if (Enumerable.Range(0, 4).Any(k => System.Math.Abs(one[i + k] - two[i + k]) > 24)) changed++;
            _out.WriteLine($"{id}: {big / 1024} kB became {small / 1024} kB; shaded otherwise {off / all:P3} of the skin; {changed} of {w * h} dots of its picture");
            Assert.True(small <= big, $"{big} became {small} bytes"); Assert.True(off <= all * 0.005, $"{off / all:P2} of the skin is shaded otherwise"); Assert.True(changed <= w * h * 0.002, $"{changed} dots of {w * h} changed");
        }
        finally { Directory.Delete(dir, true); }
    }

    /// <summary>Each corner's direction as the game works it out (DesignVisuals.Normals in the mod): the faces round its point that turn less than 50 degrees from its own.</summary>
    private static (Vec3[] normals, double[] area) Shading(MeshData m)
    {
        int n = m.Triangles.Length; Vec3 V(int i) => new Vec3(m.Vertices[m.Triangles[i] * 3], m.Vertices[m.Triangles[i] * 3 + 1], m.Vertices[m.Triangles[i] * 3 + 2]);
        var face = Enumerable.Range(0, n / 3).Select(t => Vec3.Cross(V(t * 3 + 1) - V(t * 3), V(t * 3 + 2) - V(t * 3))).ToArray(); var unit = face.Select(f => f.Normalized).ToArray();
        (long, long, long) Key(Vec3 p) => ((long)System.Math.Round(p.X * 2000), (long)System.Math.Round(p.Y * 2000), (long)System.Math.Round(p.Z * 2000));
        var at = Enumerable.Range(0, n).GroupBy(i => Key(V(i))).ToDictionary(q => q.Key, q => q.ToList()); var normals = new Vec3[n]; double cos = System.Math.Cos(50 * System.Math.PI / 180);
        for (int i = 0; i < n; i++) { var sum = Vec3.Zero; foreach (int j in at[Key(V(i))]) if (Vec3.Dot(unit[j / 3], unit[i / 3]) >= cos) sum += face[j / 3]; normals[i] = sum.Normalized; }
        return (normals, face.Select(f => f.Length / 2).ToArray());
    }

    /// <summary>The finished planes in the app were saved by the version before: opened and saved again they hold the same parts, and still open from the builder's own data.</summary>
    [Fact]
    public void AnOlderFileSavedAgainKeepsItsParts()
    {
        foreach (var id in PlaneFiles.Ids)
        {
            using var file = PlaneFiles.Open(id)!; var was = BuilderPackage.Read(file); var path = Path.Combine(Path.GetTempPath(), $"op-again-{Guid.NewGuid():N}.oplane");
            try
            {
                var g = DesignGenerator.Generate(was.Spec, was.SourceMeshes); BuilderPackage.Write(path, was.Spec, g, null, null, was.ReferenceImages, was.Contents.DecalImages);
                var now = BuilderPackage.Read(path); Assert.True(now.FromBuilderData, id + ": " + now.Note);
                // The baked numbers aside, the plane is the same to the last part.
                now.Spec.DesignHash = was.Spec.DesignHash = null; Assert.Equal(OplanePackage.ToJson(was.Spec), OplanePackage.ToJson(now.Spec));
            }
            finally { File.Delete(path); }
        }
    }
}
