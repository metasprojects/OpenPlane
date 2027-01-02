using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using Xunit;
using Xunit.Abstractions;

namespace OpenPlane.App.Tests;

/// <summary>A body's open ends: the edge of a nozzle and the slant of an intake, made by the page and read by the game as plain points.</summary>
public class OpenEndTests
{
    private readonly ITestOutputHelper _out;
    public OpenEndTests(ITestOutputHelper output) { _out = output; }

    private static string Js(string file) => Newtonsoft.Json.JsonConvert.SerializeObject(new Uri(Path.Combine(TestPaths.RepoRoot, "src", "OpenPlane.App", "wwwroot", "js", "builder", file)).AbsoluteUri);
    private static FuselageSpec Nozzle() => new()
    {
        Id = "n", Name = "Nozzle", Sides = 48, OpenTail = 1,
        Rings = new List<FuselageRing> { new() { Z = -4, Width = 1.1, Height = 0.5, Roundness = 0.2 }, new() { Z = -5, Width = 1, Height = 0.4, Roundness = 0.2 } },
    };

    /// <summary>A pointed end runs back in the middle, teeth come out alike, and "Straight end" brings the old end back.</summary>
    [Fact]
    public void ATailEndCanBeStraightPointedOrSawToothed()
    {
        var dir = TestPaths.NewScratch("edges");
        try
        {
            var r = PreviewParityTests.RunNode(_out, dir, $$"""
                const E = await import({{Js("openends.js")}});
                const back = f => f.rings.at(-1).points?.map(p => p[2]) ?? [0], tips = z => z.filter(v => v < Math.min(...z) + 1e-4).length;
                const pointed = E.withEdge(n, { kind: 'pointed', deep: .3 }), deeper = E.withEdge(pointed, { deep: .5 }), saw = E.withEdge(deeper, { kind: 'saw', teeth: 4, deep: .2 }), straight = E.withEdge(saw, { kind: 'straight' });
                console.log(JSON.stringify({ pointed, pointedBack: Math.min(...back(pointed)), deeperBack: Math.min(...back(deeper)), sawBack: Math.min(...back(saw)), sawTips: tips(back(saw)), sawFront: Math.max(...back(saw)),
                  straightBack: Math.min(...back(straight)), straightFront: Math.max(...back(straight)), edge: E.edgeOf(saw), none: E.edgeOf(straight), kept: 'edge' in straight.rings.at(-1), first: E.withEdge(n, { kind: 'saw' }).rings.at(-1).edge.deep,
                  tip: E.withEdge({ ...n, rings: [...n.rings, { z: -6, y: 0, width: 0, height: 0 }] }, { kind: 'saw' }).rings.some(q => q.edge) }));
                """, ("n", Nozzle()));
            if (r == null) return;
            Assert.Equal(-0.3, (double)r["pointedBack"]!, 4); Assert.Equal(-0.5, (double)r["deeperBack"]!, 4);
            Assert.Equal(-0.2, (double)r["sawBack"]!, 4); Assert.Equal(0, (double)r["sawFront"]!, 4); Assert.Equal(6, (int)r["sawTips"]!);   // three teeth, above and below: 48 points round the ring have no room for the fourth
            Assert.Equal(0, (double)r["straightBack"]!, 4); Assert.Equal(0, (double)r["straightFront"]!, 4); Assert.False((bool)r["kept"]!);
            Assert.Equal("saw", (string)r["edge"]!["kind"]!); Assert.Equal(3, (int)r["edge"]!["teeth"]!); Assert.Equal("straight", (string)r["none"]!["kind"]!);
            Assert.InRange((double)r["first"]!, 0.1, 0.4);
            Assert.False((bool)r["tip"]!);   // a body that runs out into a tip has no end to cut

            // The game's own loft gives the same point, and the choice survives the plane file.
            var spec = OplanePackage.FromJson<FuselageSpec>(r["pointed"]!.ToString());
            Assert.Equal(-5.3, FuselageLoft.PlaneRings(spec).Last().pts.Min(p => p.Z), 4);
            var again = OplanePackage.FromJson<FuselageSpec>(OplanePackage.ToJson(spec));
            Assert.Equal("pointed", again.Rings[1].Edge!.Kind); Assert.Equal(0.3, again.Rings[1].Edge!.Deep, 6); Assert.Null(again.Rings[0].Edge);
            Assert.DoesNotContain("\"edge\"", OplanePackage.ToJson(Nozzle()));
        }
        finally { TestPaths.TryDelete(dir); }
    }

    /// <summary>One slider rakes an intake: the mouth leans, the rings behind it keep their order, the far end stays, and 0 brings the old mouth back.</summary>
    [Fact]
    public void AnIntakesMouthSlantsAndTheRingsBehindItKeepTheirOrder()
    {
        var dir = TestPaths.NewScratch("slant");
        try
        {
            var duct = new FuselageSpec { Id = "d", Name = "Intake", Sides = 32, OpenNose = 1, Mirror = true, Position = new double[] { 1.2, 0, 0 },
                Rings = new List<FuselageRing> { new() { Z = 3, Width = 0.7, Height = 0.8, Roundness = 0.2 }, new() { Z = 2.6, Width = 0.7, Height = 0.8, Roundness = 0.2 }, new() { Z = 0.4, Width = 0.7, Height = 0.8, Roundness = 0.2 } } };
            var r = PreviewParityTests.RunNode(_out, dir, $$"""
                const E = await import({{Js("openends.js")}});
                const zs = f => G.planeRings(f).map(q => q.pts.map(p => p[2])), order = f => { const z = zs(f); let least = 9; for (let i = 1; i < z.length; i++) z[i].forEach((v, k) => { least = Math.min(least, z[i - 1][k] - v); }); return least; }, span = (f, i) => { const z = zs(f).at(i); return Math.max(...z) - Math.min(...z); };
                const both = E.withSlant(E.withSlant(d, { lower: 30 }), { outer: 40 }), steep = E.withSlant(d, { lower: 60, outer: 60 }), none = E.withSlant(E.withSlant(both, { lower: 0 }), { outer: 0 }), short = { ...d, rings: [d.rings[0], { ...d.rings[1], z: 2.8 }] };
                console.log(JSON.stringify({ slant: E.slantOf(both), order: order(both), steepOrder: order(steep), shortOrder: order(E.withSlant(short, { lower: 60 })), far: span(both, -1), mouth: span(both, 0), none: Math.max(span(none, 0), span(none, 1)), tip: E.slantOf({ ...d, rings: [{ z: 4, y: 0, width: 0, height: 0 }, ...d.rings] }) }));
                """, ("d", duct));
            if (r == null) return;
            Assert.Equal(30, (double)r["slant"]!["lower"]!, 1); Assert.Equal(40, (double)r["slant"]!["outer"]!, 1);
            Assert.True((double)r["order"]! > 0.05); Assert.True((double)r["steepOrder"]! > 0); Assert.True((double)r["shortOrder"]! > 0);
            Assert.InRange((double)r["mouth"]!, 0.8, 1.1);   // 0.8 m high at 30 degrees and 0.7 m wide at 40, corners rounded
            Assert.Equal(0, (double)r["far"]!, 4); Assert.Equal(0, (double)r["none"]!, 3);
            Assert.Equal(Newtonsoft.Json.Linq.JTokenType.Null, r["tip"]!.Type);
        }
        finally { TestPaths.TryDelete(dir); }
    }
}
