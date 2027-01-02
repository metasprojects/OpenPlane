using System;
using System.IO;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Builder.Models;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using Xunit;
using Xunit.Abstractions;

namespace OpenPlane.App.Tests;

/// <summary>How the plane answers the stick: the page's sums are the app's, and each setting does what it says when flown.</summary>
public class StickFeelTests
{
    private readonly ITestOutputHelper _out;
    public StickFeelTests(ITestOutputHelper output) { _out = output; }

    private static string Url(string f) => PreviewParityTests.Js(new Uri(Path.Combine(TestPaths.RepoRoot, "src", "OpenPlane.App", "wwwroot", "js", f)).AbsoluteUri);

    [Fact]
    public void ThePageAndTheAppMakeTheSameOfTheSettings()
    {
        var odd = new HandlingDef { GLimit = 9, RollRateDps = 5000, PitchAnswer = 0.1, RollAnswer = -2, YawAnswer = 9, StickSmoothingS = 4, Computer = -1 };
        Assert.Equal(new[] { 0.4, 1, 2.5 }, StickFeel.Answer(odd)); Assert.Equal(1, StickFeel.Smoothing(odd)); Assert.Equal(0, StickFeel.Computer(odd)); Assert.Equal(4 * Math.PI, StickFeel.RollRate(odd, 9), 6);
        Assert.Equal(new[] { 1.0, 1, 1 }, StickFeel.Answer(null)); Assert.Equal(1, StickFeel.Computer(null)); Assert.Equal(4.2, StickFeel.RollRate(new HandlingDef(), 9)); Assert.Equal(1.0, StickFeel.RollRate(null, 3));
    }

    [Fact]
    public void EachSettingDoesWhatItSaysInTheAir()
    {
        var spec = Templates.StrikeFighter(); spec.Handling = new HandlingDef { GLimit = 9 };
        FlightNumbers Of(PlaneSpec s) { var p = DesignGenerator.Generate(PlaneSpec.Upgrade(s)); return FlightGearData.Of(p.Design, p.Meshes, "x").Numbers(p.Meshes); }
        var plain = Of(spec); Assert.Equal(new[] { 1.0, 1, 1 }, plain.Answer); Assert.Equal(1, plain.Computer);
        var mine = new HandlingDef { GLimit = 9, RollRateDps = 90, PitchAnswer = 1.6, RollAnswer = 0.7, YawAnswer = 1.3, StickSmoothingS = 0.2, Computer = 0.5 };
        spec.Handling = mine; var own = Of(spec); spec.Handling = new HandlingDef { GLimit = 9 };
        Assert.Equal(new[] { 1.6, 0.7, 1.3 }, own.Answer); Assert.Equal(0.2, own.Smoothing); Assert.Equal(0.5, own.Computer); Assert.Equal(Math.PI / 2, own.RollRate, 6);

        var dir = TestPaths.NewScratch("feel");
        try
        {
            // The page's parts that draw need a browser's document: only the sums are asked for here.
            var r = PreviewParityTests.RunNode(_out, dir, $$"""
                globalThis.document = { createElement: () => ({ content: {}, innerHTML: '' }) };
                const F = await import({{Url("builder/stickfeel.js")}}), v = plain.expected.corner, at = h => { const a = F.answers(F.felt(plain, h), v); return { pull: F.quickness(a.pull, a.step), roll: F.quickness(a.roll, a.step), wild: a.wild }; };
                const back = Object.fromEntries(F.FEELS.map(([k]) => [k, F.feelOf(F.withFeel({ g_limit: 9, pitch_answer: 2 }, k))]));
                console.log(JSON.stringify({ felt: F.felt(plain, mine), usual: at({}), quick: at({ pitch_answer: 2, roll_answer: 2 }), smooth: at({ stick_smoothing_s: 0.4 }), slow: at({ roll_rate_dps: 60 }), hands: at({ computer: 0.35 }), back, own: F.feelOf({ pitch_answer: 1.05 }) }));
                """, ("plain", plain), ("mine", mine));
            if (r == null) return;
            Assert.Equal(own.Answer, r["felt"]!["answer"]!.Select(x => (double)x!)); Assert.Equal(own.RollRate, (double)r["felt"]!["roll_rate"]!, 6);
            Assert.Equal(own.Smoothing, (double)r["felt"]!["smoothing"]!); Assert.Equal(own.Computer, (double)r["felt"]!["computer"]!);
            double T(string n, string k) => (double)r[n]![k]!["seconds"]!; double M(string n, string k) => (double)r[n]![k]!["most"]!;
            foreach (var n in new[] { "usual", "quick", "smooth", "slow", "hands" }) _out.WriteLine($"{n}: {M(n, "pull"):0.0} g in {T(n, "pull"):0.00} s, {M(n, "roll"):0} deg/s in {T(n, "roll"):0.00} s, wild {r[n]!["wild"]}");
            Assert.True(T("quick", "pull") < T("usual", "pull")); Assert.True(T("quick", "roll") <= T("usual", "roll"));
            Assert.True(T("smooth", "roll") > T("usual", "roll") + 0.15); Assert.InRange(M("slow", "roll"), 50, 66); Assert.True(M("usual", "roll") > 100); Assert.False((bool)r["usual"]!["wild"]!);
            foreach (var p in ((Newtonsoft.Json.Linq.JObject)r["back"]!).Properties()) Assert.Equal(p.Name, (string)p.Value!);
            Assert.Equal("own", (string)r["own"]!);
        }
        finally { TestPaths.TryDelete(dir); }
    }
}
