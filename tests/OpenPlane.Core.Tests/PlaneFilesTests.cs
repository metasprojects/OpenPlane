using System;
using System.IO;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using Xunit;

namespace OpenPlane.Core.Tests;

/// <summary>The planes that come finished (src/OpenPlane.Planes): each one opens, wears its pictures, and becomes the same starter plane for everyone.</summary>
public class PlaneFilesTests
{
    public static TheoryData<string> Ids { get { var d = new TheoryData<string>(); foreach (var id in PlaneFiles.Ids) d.Add(id); return d; } }

    [Fact]
    public void TheKiteTheWrenTheHeronAndTheLannerAreAmongThem()
    {
        foreach (var id in new[] { "fighter", "trainer", "bomber", "strike" }) Assert.Contains(id, PlaneFiles.Ids);
        Assert.All(PlaneFiles.Ids, id => Assert.NotNull(Templates.Find(id) ?? Templates.FindHelicopter(id)));
        Assert.Null(PlaneFiles.Create("trainer that isn't there")); Assert.Empty(Templates.Find("blank")!.Images);
    }

    /// <summary>In the file corners are shared and rounded: every triangle stays, with its corners within a tenth of a millimetre and its place on the paint sheet.</summary>
    [Fact]
    public void AMeshIsPackedWithoutChangingAnyTriangle()
    {
        var g = DesignGenerator.Generate(PlaneFiles.Create("bomber")!, new System.Collections.Generic.List<MeshData>()); int before = 0, after = 0;
        foreach (var m in g.Meshes)
        {
            var p = m.Packed(); before += m.Vertices.Length; after += p.Vertices.Length;
            Assert.Equal(m.Triangles.Length, p.Triangles.Length); Assert.Equal(m.TriangleMaterials, p.TriangleMaterials); Assert.Same(m.Materials, p.Materials); Assert.Equal(m.Role, p.Role); Assert.Same(m.Motion, p.Motion); Assert.Same(m.Covers, p.Covers);
            Assert.Equal(m.Uvs == null, p.Uvs == null); Assert.Equal(m.HasPictureUvs(), p.HasPictureUvs());
            double far = m.Role == MeshData.Interior ? 0.6e-5 : 0.51e-4;
            for (int i = 0; i < m.Triangles.Length; i++)
            {
                int a = m.Triangles[i], b = p.Triangles[i];
                for (int k = 0; k < 3; k++) if (System.Math.Abs(m.Vertices[a * 3 + k] - p.Vertices[b * 3 + k]) > far) Assert.Fail($"{m.Name}: {m.Vertices[a * 3 + k]} became {p.Vertices[b * 3 + k]}");
                for (int k = 0; k < 2; k++) if (m.Uvs != null && System.Math.Abs(m.Uvs[a * 2 + k] - p.Uvs![b * 2 + k]) > 0.6e-5) Assert.Fail($"{m.Name}: {m.Uvs[a * 2 + k]} became {p.Uvs[b * 2 + k]} on the sheet");
            }
            var again = p.Packed(); Assert.Equal(p.Vertices, again.Vertices); Assert.Equal(p.Triangles, again.Triangles);
        }
        Assert.True(after < before * 0.6, $"{after / 3} of {before / 3} corners are left");
    }

    [Theory, MemberData(nameof(Ids))]
    public void AFinishedPlaneIsWholeAndSmall(string id)
    {
        using var file = PlaneFiles.Open(id)!;
        Assert.InRange(file.Length, 100_000, 3_000_000);
        var opened = BuilderPackage.Read(file);
        Assert.True(opened.FromBuilderData, opened.Note); Assert.Equal("Meta", opened.Spec.Author); Assert.Empty(opened.Models);
        Assert.DoesNotContain(opened.Spec.Fuselages, f => f.Kind == FuselageSpec.MeshKind);      // nothing that only the file's own meshes hold
        int starter = Enumerable.Range(0, Templates.Starters.Count).FirstOrDefault(i => Templates.Starters[i].Template == id, -1);
        if (starter >= 0) { Assert.Equal(Templates.Starters[starter].Id, opened.Spec.Id); Assert.Equal(Templates.Starters[starter].Name, opened.Spec.Name); }

        // A new plane from it is nobody's yet, its own copy each time, and has every picture it names.
        var t = (Templates.Find(id) ?? Templates.FindHelicopter(id))!; var spec = t.Create();
        Assert.Null(spec.Id); Assert.Equal("", spec.Author); Assert.Equal(t.Name, spec.Name); Assert.Equal(opened.Spec.Shapes.Count, spec.Shapes.Count);
        int wings = spec.Wings.Count; spec.Wings.Clear(); spec.Fuselages.Clear();      // (a transport helicopter has no wings)
        var next = t.Create(); Assert.Equal(wings, next.Wings.Count); Assert.NotEmpty(next.Fuselages);
        var names = new[] { opened.Spec.PaintSheet, opened.Spec.PaintRelief }.Concat(opened.Spec.Decals.Select(d => d.Image)).Concat((opened.Spec.PaintLayers ?? new()).Select(l => l.Picture)).Where(n => n != null).ToArray();
        Assert.NotNull(opened.Spec.PaintSheet); Assert.All(names, n => Assert.True(t.Images.ContainsKey(n!), n + " isn't in the file"));
        foreach (var (name, bytes) in t.Images) Assert.Equal(name, BuilderJson.Sha1(bytes) + ".png");
    }

    [Fact]
    public void AStarterFileHasItsPicturesAndIsAlwaysTheSame()
    {
        var dir = Path.Combine(Path.GetTempPath(), "openplane-starter-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            int kite = Enumerable.Range(0, Templates.Starters.Count).First(i => Templates.Starters[i].Template == "fighter");
            string a = Path.Combine(dir, "a.oplane"), b = Path.Combine(dir, "b.oplane");
            Templates.SaveStarter(kite, a); Templates.SaveStarter(kite, b);
            var made = OplanePackage.Read(a);
            Assert.Equal(made.ContentHash, OplanePackage.Read(b).ContentHash);
            Assert.Equal(("57a47e4000000002", "OP-2 Kite", "Meta"), (made.Design.Id, made.Design.Name, made.Design.Author));
            Assert.Equal("Fighter1", made.Design.Donor);
            Assert.NotNull(made.Design.PaintSheet); Assert.True(made.DecalImages.ContainsKey(made.Design.PaintSheet!)); Assert.True(made.DecalImages.ContainsKey(made.Design.PaintRelief!));
            Assert.InRange(new FileInfo(a).Length, 100_000, 3_000_000);
            Assert.True(BuilderPackage.Read(a).FromBuilderData);
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }
}
