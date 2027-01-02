using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using Xunit;
using Xunit.Abstractions;

namespace OpenPlane.App.Tests;

/// <summary>The curve along a body: straight parts stay straight, sharp rings stop it, the page draws what the game gets, and dents are found and taken out.</summary>
public class BodyCurveTests
{
    private readonly ITestOutputHelper _out;
    public BodyCurveTests(ITestOutputHelper output) { _out = output; }

    private static FuselageRing R(double z, double y, double size) => new() { Z = z, Y = y, Width = size, Height = size };
    private static FuselageSpec Tube(bool fair) => new()
    {
        Id = "f", Name = "Tube", Sides = 24, Smooth = 3, Fair = fair,
        Rings = new List<FuselageRing> { R(6, 0, 0), R(4, 0, 1), R(3.5, 0, 1.4), R(-3, 0, 1.4), R(-5, 0.2, 0.5) },
    };
    private static double Widest(FuselageSpec f) => FuselageLoft.PlaneRings(f).Max(r => r.pts.Max(p => p.X) * 2);

    [Fact]
    public void AStraightTubeDoesNotSwell()
    {
        Assert.True(Widest(Tube(false)) > 1.45);   // the plain curve of older planes, kept as it was
        Assert.Equal(1.4, Widest(Tube(true)), 6);
        var rings = FuselageLoft.PlaneRings(Tube(true));
        Assert.Equal(33, rings.Count);
        Assert.All(rings.Where(r => r.pts[0].Z < 3.5 && r.pts[0].Z > -3), r => Assert.Equal(0.7, r.pts[0].Y, 6));
        for (int i = 1; i < rings.Count; i++) Assert.True(rings[i].pts[0].Z < rings[i - 1].pts[0].Z);
    }

    [Fact]
    public void TheCurveGoesThroughItsRingsAndStaysBetweenThem()
    {
        double[] z = { 5, 4.2, 1, 0.9, -4 }, v = { 0.2, 1, 1.3, 0.8, 0.8 };
        for (int i = 0; i + 1 < z.Length; i++)
        {
            double At(double t) => FuselageLoft.FairCurve(i > 0 ? v[i - 1] : v[i], v[i], v[i + 1], i + 2 < v.Length ? v[i + 2] : v[i + 1], i > 0 ? z[i - 1] - z[i] : 0, z[i] - z[i + 1], i + 2 < z.Length ? z[i + 1] - z[i + 2] : 0, t);
            Assert.Equal(v[i], At(0), 12); Assert.Equal(v[i + 1], At(1), 12);
            for (double t = 0; t <= 1; t += 0.05) Assert.InRange(At(t), Math.Min(v[i], v[i + 1]) - 1e-9, Math.Max(v[i], v[i + 1]) + 1e-9);
        }
        Assert.Equal(0.5, FuselageLoft.FairCurve(0, 0, 1, 1, 0, 0, 0, 0.5), 12);   // two rings at one station: a plain step
    }

    [Fact]
    public void OldPlanesKeepTheirFileAndTheirShape()
    {
        var plain = OplanePackage.ToJson(Tube(false));
        Assert.DoesNotContain("\"fair\"", plain); Assert.DoesNotContain("\"sharp\"", plain);
        var f = Tube(true); f.Rings[2].Sharp = true;
        var back = OplanePackage.FromJson<FuselageSpec>(OplanePackage.ToJson(f));
        Assert.True(back.Fair); Assert.True(back.Rings[2].Sharp); Assert.False(back.Rings[1].Sharp);
    }

    [Fact]
    public void ThePageDrawsTheSameCurveAndFindsDents()
    {
        var dir = TestPaths.NewScratch("bodycurve");
        try
        {
            var bodies = new List<FuselageSpec>();
            foreach (bool fair in new[] { false, true })
                foreach (bool sharp in new[] { false, true })
                {
                    var f = Tube(fair); f.Rings[2].Sharp = sharp; f.Position = new[] { 0.5, 0.1, -1 }; f.RotationDeg = new double[] { 0, 0, fair ? 10 : 0 };
                    f.Rings[3].Roundness = 0.4; bodies.Add(f);
                }
            var web = Path.Combine(TestPaths.RepoRoot, "src", "OpenPlane.App", "wwwroot", "js", "builder"); string Url(string f) => PreviewParityTests.Js(new Uri(Path.Combine(web, f)).AbsoluteUri);
            var r = PreviewParityTests.RunNode(_out, dir, $$"""
                const S = await import({{Url("sections.js")}}), E = await import({{Url("editmode.js")}}), O = await import({{Url("bodyoutline.js")}});
                const f = { id: 'f', sides: 24, smooth: 3, fair: true, rings: [[6, 0], [4, 1], [3.5, 1.4], [-3, 1.4], [-5, .5]].map(([z, s]) => ({ z, y: 0, width: s, height: s, roundness: 1 })) };
                const on = E.ringBetween(f, 2, .25), first = E.ringBetween(f, 0, .5);
                const drawn = S.withSection(f.rings[2], 'shoulders', 24), taller = S.withHeights(drawn, 1, -.7, 24), size = S.ringSize(taller, 24), leaned = S.withHeights(S.withPose(drawn, { top: 12 }, 24), 1, -.7, 24);
                const h = { id: 'h', sides: 24, smooth: 2, fair: true, rings: [[6, 0], [4, 1], [3.5, 1.4], [1.5, 1.4], [0, 1.1], [-1.5, 1.4], [-3, 1.4], [-5, .5]].map(([z, s]) => ({ z, y: 0, width: 1.4 * Math.min(1, s * 9), height: s, roundness: 1 })) };
                const found = h.rings.map((_, i) => +(O.dent(h, i) > O.DENT)).join(''), moved = O.takeOutDents(h), tall = h.rings[4].height, put = O.addRingAt(h, 2.5), gap = O.widestGap(h);
                h.rings[4].height = 1.1; h.rings[4].sharp = true; const wanted = O.dent(h, 4), outside = O.addRingAt(h, 9);
                console.log(JSON.stringify({ found, moved, tall, put, gap, wanted, outside, rings: bodies.map(b => G.planeRings(b).map(x => x.pts)), on, first, size, lean: S.poseOf(leaned, 24).top, plain: S.ringSize({ y: .2, width: 2, height: 1 }, 24) }));
                """, ("bodies", bodies));
            if (r == null) return;
            for (int b = 0; b < bodies.Count; b++)
            {
                var made = FuselageLoft.PlaneRings(bodies[b]); var page = r["rings"]![b]!;
                Assert.Equal(made.Count, page.Count());
                for (int i = 0; i < made.Count; i++) for (int k = 0; k < made[i].pts.Length; k++)
                    for (int e = 0; e < 3; e++) Assert.Equal(e == 0 ? made[i].pts[k].X : e == 1 ? made[i].pts[k].Y : made[i].pts[k].Z, (double)page[i]![k]![e]!, 6);
            }
            Assert.Equal(1.4, (double)r["on"]!["width"]!, 4); Assert.Equal(1.875, (double)r["on"]!["z"]!, 4); Assert.InRange((double)r["first"]!["width"]!, 0.2, 0.8);
            Assert.Equal(1, (double)r["size"]!["top"]!, 3); Assert.Equal(-0.7, (double)r["size"]!["bottom"]!, 3); Assert.Equal(1.4, (double)r["size"]!["wide"]!, 3);
            Assert.Equal("00001000", (string)r["found"]!); Assert.Equal(1, (int)r["moved"]!); Assert.Equal(1.4, (double)r["tall"]!, 4); Assert.Equal(8, (int)r["put"]!); Assert.Equal(5, (double)r["gap"]!, 6);
            Assert.Equal(0, (double)r["wanted"]!); Assert.Equal(-1, (int)r["outside"]!);
            Assert.Equal(12, (double)r["lean"]!, 0); Assert.Equal(0.7, (double)r["plain"]!["top"]!, 9);
        }
        finally { TestPaths.TryDelete(dir); }
    }
}
