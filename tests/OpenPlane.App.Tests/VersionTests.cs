using OpenPlane.App.Services;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using Xunit;

namespace OpenPlane.App.Tests;

/// <summary>Earlier versions of a plane: kept at each save, thinned out, brought back, opened as a copy.</summary>
public class VersionTests : IDisposable
{
    private readonly string _dir = TestPaths.NewScratch("versions");
    private readonly AppPaths _paths;
    private DateTime _now = new(2026, 12, 31, 12, 0, 0, DateTimeKind.Utc);
    private long _free = 1L << 40;

    public VersionTests()
    {
        var options = AppOptions.Parse(new[] { "--data-dir", Path.Combine(_dir, "data"), "--planes-dir", Path.Combine(_dir, "planes"), "--no-external" });
        _paths = new AppPaths(options, new SettingsStore(Path.Combine(_dir, "data")), new SteamLocator(), Path.Combine(_dir, "data"));
        Directory.CreateDirectory(Path.Combine(_dir, "data"));
        Directory.CreateDirectory(Path.Combine(_dir, "planes"));
    }

    public void Dispose() => TestPaths.TryDelete(_dir);

    private VersionStore Store(long maxPlane = VersionStore.MaxBytesPerPlane, long maxAll = VersionStore.MaxBytesAll) => new(_paths, _ => _free, () => _now, maxPlane, maxAll);

    private string Write(string text) { var f = Path.Combine(_dir, "a.oplane"); File.WriteAllText(f, text); return f; }

    // ------------------------------------------------------------ the store

    [Fact]
    public void KeepCopiesTheFile()
    {
        var s = Store();
        Assert.Null(s.Keep("plane-1", Write("one")));
        var v = Assert.Single(s.List("plane-1"));
        Assert.Equal("20261231-120000-000", v.Stamp);
        Assert.Equal(_now, v.KeptAt);
        Assert.Equal(File.GetLastWriteTimeUtc(Path.Combine(_dir, "a.oplane")), v.SavedAt);
        Assert.Equal("one", File.ReadAllText(s.PathFor("plane-1", v.Stamp)!));
        Assert.Empty(s.List("plane-2"));
    }

    [Fact]
    public void SameContentIsKeptOnce()
    {
        var s = Store();
        for (int i = 0; i < 10; i++) { Assert.Null(s.Keep("p", Write("same"))); _now = _now.AddMinutes(1); }
        Assert.Single(s.List("p"));
        s.Keep("p", Write("else")); _now = _now.AddMinutes(1);
        s.Keep("p", Write("same"));
        Assert.Equal(3, s.List("p").Count);
    }

    [Fact]
    public void KeepsThirtyPlusOneADay()
    {
        var s = Store();
        var today = _now;
        for (int d = 40; d >= 1; d--) for (int k = 0; k < 2; k++) { _now = today.AddDays(-d).AddHours(k); s.Keep("p", Write($"{d}/{k}")); }
        for (int i = 0; i < 60; i++) { _now = today.AddMinutes(i); s.Keep("p", Write("today " + i)); }
        var list = s.List("p");
        Assert.Equal(30, list.Count(v => v.KeptAt.Date == today.Date));
        var older = list.Where(v => v.KeptAt.Date != today.Date).ToList();
        Assert.Equal(30, older.Count);
        Assert.Equal(30, older.Select(v => v.KeptAt.Date).Distinct().Count());
        Assert.All(older, v => Assert.Equal(13, v.KeptAt.Hour));   // the last one of its day
        Assert.True(list.SequenceEqual(list.OrderByDescending(v => v.KeptAt)));
    }

    [Fact]
    public void SizeLimitDropsOldest()
    {
        var s = Store(maxPlane: 1000);
        for (int i = 0; i < 8; i++) { s.Keep("p", Write(i + new string('x', 299))); _now = _now.AddMinutes(1); }
        Assert.Equal(3, s.List("p").Count);
        s.Keep("p", Write(new string('y', 5000)));
        Assert.Equal(5000, Assert.Single(s.List("p")).Bytes);   // the newest one always stays, however big

        var all = Store(maxAll: 5500);
        _now = _now.AddMinutes(1);
        all.Keep("q", Write(new string('z', 400)));
        _now = _now.AddMinutes(1);
        all.Keep("r", Write(new string('z', 401)));
        Assert.Empty(all.List("p"));
        Assert.Single(all.List("q"));
        Assert.Single(all.List("r"));
    }

    [Theory]
    [InlineData("..\\x")]
    [InlineData("../../settings")]
    [InlineData("20261231-120000-000\\..\\x")]
    [InlineData("")]
    [InlineData(null)]
    public void BadStampIsRefused(string? stamp)
    {
        var s = Store();
        s.Keep("a", Write("one"));
        Assert.Null(s.PathFor("a", stamp));
        Assert.Null(s.PathFor("..", "20261231-120000-000"));
    }

    [Fact]
    public void FullDiskSaysSoAndKeepsNothing()
    {
        _free = 100;
        var s = Store();
        Assert.Contains("almost full", s.Keep("p", Write("one")));
        Assert.Empty(s.List("p"));
    }

    // ------------------------------------------------------------ saving and going back

    private PlaneLibrary Library() => new(_paths, Store());

    private static PlaneSpec Plane(string name, double span)
    {
        var spec = Templates.Fighter();
        spec.Name = name;
        spec.Wings.First(w => !w.Vertical).Span = span;
        return spec;
    }

    private static double SpanOf(string file) => BuilderPackage.Read(file).Spec.Wings.First(w => !w.Vertical).Span;

    private PlaneSummary Again(PlaneLibrary lib, PlaneSummary p, Action<PlaneSpec> change)
    {
        var o = lib.Open(p.Id);
        change(o.Spec);
        _now = _now.AddMinutes(1);
        return lib.Save(p.Id, o.Spec, o.SourceMeshes);
    }

    private static void SetSpan(PlaneSpec s, double span) => s.Wings.First(w => !w.Vertical).Span = span;

    [Fact]
    public void SaveTwiceThenGoBack()
    {
        var lib = Library();
        var p = lib.Save(null, Plane("Bird", 4), new());
        Assert.Empty(lib.Versions(p.Id));
        p = Again(lib, p, s => SetSpan(s, 6));
        var first = Assert.Single(lib.Versions(p.Id));
        _now = _now.AddMinutes(1);
        var (back, undo) = lib.GoBack(p.Id, first.Stamp);
        Assert.Equal(p.Id, back.Id);
        Assert.Equal(4, SpanOf(back.Path));
        Assert.Equal(2, lib.Versions(p.Id).Count);
        _now = _now.AddMinutes(1);
        Assert.Equal(6, SpanOf(lib.GoBack(p.Id, undo!).plane.Path));   // undone
    }

    [Fact]
    public void RenameKeepsTheHistory()
    {
        var lib = Library();
        var p = lib.Save(null, Plane("Bird", 4), new());
        p = Again(lib, p, s => s.Name = "Hawk");
        Assert.Equal("Hawk.oplane", p.FileName);
        var v = Assert.Single(lib.Versions(p.Id));
        Assert.Equal("Bird", OplanePackage.Read(lib.VersionFile(p.Id, v.Stamp)).Design.Name);
        _now = _now.AddMinutes(1);
        var back = lib.GoBack(p.Id, v.Stamp).plane;
        Assert.Equal(p.Path, back.Path);
        Assert.Single(lib.List());
    }

    [Fact]
    public void CopyLeavesThePlaneAlone()
    {
        var lib = Library();
        var p = lib.Save(null, Plane("Bird", 4), new());
        p = Again(lib, p, s => SetSpan(s, 6));
        var before = File.ReadAllBytes(p.Path);
        var copy = lib.CopyVersion(p.Id, lib.Versions(p.Id)[0].Stamp);
        Assert.NotEqual(p.Path, copy.Path);
        Assert.NotEqual(p.DesignId, copy.DesignId);
        Assert.Equal(4, SpanOf(copy.Path));
        Assert.Equal(before, File.ReadAllBytes(p.Path));
    }

    [Fact]
    public void GoingBackTouchesOnlyThatFile()
    {
        var lib = Library();
        var p = lib.Save(null, Plane("Bird", 4), new());
        p = Again(lib, p, s => SetSpan(s, 6));
        var twin = Path.Combine(Path.GetDirectoryName(p.Path)!, "Twin.oplane");   // a copy made by hand: the same plane id
        File.Copy(p.Path, twin);
        var bytes = File.ReadAllBytes(twin);
        _now = _now.AddMinutes(1);
        lib.GoBack(p.Id, lib.Versions(p.Id)[0].Stamp);
        Assert.Equal(4, SpanOf(p.Path));
        Assert.Equal(bytes, File.ReadAllBytes(twin));
    }

    [Fact]
    public void SaveWorksWhenKeepingFails()
    {
        var lib = Library();
        var p = lib.Save(null, Plane("Bird", 4), new());
        _free = 0;
        var o = lib.Open(p.Id);
        SetSpan(o.Spec, 6);
        string? note = null;
        p = lib.Save(p.Id, o.Spec, o.SourceMeshes, note: n => note = n);
        Assert.Contains("Your plane is saved", note);
        Assert.Equal(6, SpanOf(p.Path));
        Assert.Empty(lib.Versions(p.Id));
    }

    [Fact]
    public void GoingBackWithoutRoomChangesNothing()
    {
        var lib = Library();
        var p = lib.Save(null, Plane("Bird", 4), new());
        p = Again(lib, p, s => SetSpan(s, 6));
        _free = 0;
        Assert.Throws<UserFacingException>(() => lib.GoBack(p.Id, lib.Versions(p.Id)[0].Stamp));
        Assert.Equal(6, SpanOf(p.Path));
    }

    [Fact]
    public void AVersionFromBeforeThePlaneHadAnIdKeepsThePlanesOwn()
    {
        var lib = Library();
        var p = lib.Save(null, Plane("Bird", 4), new());
        var o = BuilderPackage.Read(p.Path);
        o.Spec.Id = null;
        BuilderPackage.Write(p.Path, o.Spec, DesignGenerator.Generate(o.Spec, o.SourceMeshes));
        Assert.Null(OplanePackage.Read(p.Path).Design.Id);
        Assert.Empty(lib.Versions(p.Id));
        p = Again(lib, p, s => SetSpan(s, 6));
        _now = _now.AddMinutes(1);
        var back = lib.GoBack(p.Id, Assert.Single(lib.Versions(p.Id)).Stamp).plane;
        Assert.Equal(p.DesignId, back.DesignId);
        Assert.Equal(4, SpanOf(back.Path));
        Assert.Equal(2, lib.Versions(p.Id).Count);
    }

    [Fact]
    public void ADamagedFileCanGoBack()
    {
        var lib = Library();
        var p = lib.Save(null, Plane("Bird", 4), new());
        p = Again(lib, p, s => { SetSpan(s, 6); s.Name = "Hawk"; });
        File.WriteAllText(p.Path, "not a plane any more");
        Assert.NotNull(Library().List().Single().Error);
        _now = _now.AddMinutes(1);
        var back = lib.GoBack(p.Id, Assert.Single(lib.Versions(p.Id)).Stamp).plane;
        Assert.Null(back.Error);
        Assert.Equal(4, SpanOf(back.Path));
    }
}
