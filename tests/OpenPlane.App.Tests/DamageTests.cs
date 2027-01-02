using System;
using System.IO;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Builder.Models;
using Xunit;
using Xunit.Abstractions;

namespace OpenPlane.App.Tests;

/// <summary>A piece shot off in the app's flight: the pieces make up the whole plane, and losing one does what it should.</summary>
public class DamageTests
{
    private readonly ITestOutputHelper _out;
    public DamageTests(ITestOutputHelper output) { _out = output; }

    private static string Url(string f) => PreviewParityTests.Js(new Uri(Path.Combine(TestPaths.RepoRoot, "src", "OpenPlane.App", "wwwroot", "js", f)).AbsoluteUri);

    [Theory]
    [InlineData("trainer")] [InlineData("fighter")] [InlineData("bomber")] [InlineData("strike")] [InlineData("flyingwing")]
    public void LosingAPieceTakesItsShareAway(string id)
    {
        var p = DesignGenerator.Generate(PlaneSpec.Upgrade(Templates.Find(id)!.Create())); var n = FlightGearData.Of(p.Design, p.Meshes, "x").Numbers(p.Meshes);
        // Together the pieces are the plane: its lift, and what its controls do.
        double lift = n.Surfaces.SelectMany(s => s.Plates).Sum(q => q[6] * q[2] * q[2] * q[7]); Assert.InRange(lift / n.LiftSlope, 0.97, 1.03);
        double Turn(string axis, int i) => n.Surfaces.SelectMany(s => s.Controls).Where(c => c.Axis == axis).Sum(c => c.Turn[i]);
        Assert.InRange(Turn("roll", 0) / (n.RollPower * n.Span), 0.97, 1.03); Assert.InRange(Turn("pitch", 1) / (n.PitchPower * n.Chord), 0.97, 1.03);
        // Left and right pieces come in pairs, right is right.
        foreach (var s in n.Surfaces.Where(s => s.Side != 0)) { Assert.Equal(1, n.Surfaces.Count(o => o.Id == s.Id && o.Side == -s.Side)); Assert.All(s.Plates, q => Assert.Equal(s.Side, Math.Sign(q[4]))); }

        var dir = TestPaths.NewScratch("damage");
        try
        {
            var r = PreviewParityTests.RunNode(_out, dir, $$"""
                const D = await import({{Url("flight/damage.js")}}), { Flight } = await import({{Url("flight/sim.js")}}), all = D.pieces(n), v = Math.max(1.6 * n.expected.stall, 60);
                const fly = keys => { const f = new Flight(n); f.start({ height: 2000, speed: v, throttle: 0.7 }); f.run(1); f.lose(keys); f.run(1.5); return { roll: f.roll, w: f.w, lost: f.lost.surfaces.length, engines: f.lost.engines, p: f.p }; };
                const big = [...n.surfaces].filter(s => s.side > 0).sort((a, b) => b.plates.reduce((s, q) => s + q[6] * q[2] * q[2], 0) - a.plates.reduce((s, q) => s + q[6] * q[2] * q[2], 0))[0], key = side => `surface:${big.id}:${side}`;
                console.log(JSON.stringify({ whole: fly([]), right: fly([key(1)]), left: fly([key(-1)]), says: Object.fromEntries(all.map(p => { const r = D.stands(n, [p.key]); return [p.name, D.inWords(r)]; })), none: D.stands(n, all.filter(p => p.surface).map(p => p.key)).flies, sound: D.stands(n, []).flies, leak: D.stands(n, ['leak']).flies }));
                """, ("n", n));
            if (r == null) return;
            foreach (var s in (Newtonsoft.Json.Linq.JObject)r["says"]!) _out.WriteLine($"{id}, {s.Key}: {s.Value}");
            double Roll(string k) => (double)r[k]!["roll"]!; _out.WriteLine($"{id}: rolls {Roll("whole"):0.00} whole, {Roll("right"):0.00} without the right wing, {Roll("left"):0.00} without the left");
            Assert.InRange(Roll("whole"), -0.05, 0.05); Assert.True(Roll("right") > 0.2, "without its right wing it rolls right"); Assert.InRange(Roll("left") + Roll("right"), -0.1, 0.1);
            Assert.True((bool)r["sound"]!); Assert.True((bool)r["leak"]!); Assert.False((bool)r["none"]!);
            foreach (var s in ((Newtonsoft.Json.Linq.JObject)r["says"]!).Properties()) Assert.False(string.IsNullOrWhiteSpace((string?)s.Value), s.Name);
        }
        finally { TestPaths.TryDelete(dir); }
    }
}
