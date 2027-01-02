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

/// <summary>How strong the wings are: the weight, the g they break at in the app's flight, and armour by area.</summary>
public class WingStrengthTests
{
    private readonly ITestOutputHelper _out;
    public WingStrengthTests(ITestOutputHelper output) { _out = output; }

    private static string Url(string f) => PreviewParityTests.Js(new Uri(Path.Combine(TestPaths.RepoRoot, "src", "OpenPlane.App", "wwwroot", "js", f)).AbsoluteUri);

    private static (GeneratedPlane Plane, FlightReport Flight) Of(Action<PlaneSpec>? change = null)
    {
        var spec = Templates.StrikeFighter(); spec.Handling.GLimit = 9; change?.Invoke(spec);
        var p = DesignGenerator.Generate(PlaneSpec.Upgrade(spec)); return (p, FlightModel.Analyze(p.Design, p.Meshes));
    }

    [Fact]
    public void AStrongerWingWeighsMoreAndAPlaneWithoutANumberStaysAsItWas()
    {
        double Wing(FlightReport f) => f.MassBreakdown.First(m => m.Name == "Main wing").Kg; WingSpec Main(PlaneSpec s) => s.Wings.Where(w => !w.Vertical).OrderByDescending(w => w.Span * w.RootChord).First();
        var plain = Of(); var real = Of(s => Main(s).HoldsG = 13.5); var strong = Of(s => Main(s).HoldsG = 20); var light = Of(s => Main(s).HoldsG = 8);
        Assert.Equal(0, WingStrength.First(plain.Plane.Design.Wings)); Assert.Equal(13.5, WingStrength.First(real.Plane.Design.Wings)); Assert.Equal(8, WingStrength.First(light.Plane.Design.Wings));
        Assert.Equal(Wing(plain.Flight), Wing(real.Flight), 6); Assert.True(Wing(strong.Flight) > 1.1 * Wing(plain.Flight)); Assert.True(Wing(light.Flight) < 0.85 * Wing(plain.Flight));
        Assert.True(real.Plane.Design.Wings.Count(w => w.HoldsG == 13.5) >= 2);   // both sides
        Assert.Equal(WingStrength.Most, WingStrength.Clean(500)); Assert.Null(WingStrength.Clean(0)); Assert.Null(WingStrength.Clean(-4));
    }

    [Fact]
    public void ArmourGoesWhereItIsPut()
    {
        var all = new ProtectionDef { Armor = ProtectionDef.Medium }; var tub = new ProtectionDef { Cockpit = ProtectionDef.Heavy };
        Assert.Equal(ProtectionDef.ArmorKg(ProtectionDef.Medium, 9000), all.PlateKg(9000)); Assert.True(tub.Any());
        Assert.InRange(tub.PlateKg(9000) / ProtectionDef.ArmorKg(ProtectionDef.Heavy, 9000), 0.16, 0.17);
        Assert.Equal(70, tub.At("Cockpit")); Assert.Null(tub.At("Engines")); Assert.Null(tub.At("")); Assert.Equal(45, all.At("Cockpit")); Assert.Equal(12 + 0.5 * 33, all.At("Wings"));
        var each = new ProtectionDef { Armor = ProtectionDef.Medium, Cockpit = ProtectionDef.Medium, Engines = ProtectionDef.Medium }; Assert.Equal(all.PlateKg(9000), each.PlateKg(9000), 6);
    }

    [Fact]
    public void TheWingBreaksInTheAppsFlightWhereItSays()
    {
        var numbers = new[] { 0.0, 6, 13.5 }.Select(g => { var p = Of(s => { if (g > 0) foreach (var w in s.Wings.Where(w => !w.Vertical)) w.HoldsG = g; }).Plane; return FlightGearData.Of(p.Design, p.Meshes, "x").Numbers(p.Meshes); }).ToArray();
        Assert.Equal(new[] { 0, 6, 13.5 }, numbers.Select(n => n.Holds));
        var dir = TestPaths.NewScratch("strength");
        try
        {
            var r = PreviewParityTests.RunNode(_out, dir, $$"""
                globalThis.document = { createElement: () => ({ content: {}, innerHTML: '' }) };
                const S = await import({{Url("builder/strength.js")}}), { Flight } = await import({{Url("flight/sim.js")}});
                const pull = n => { const f = new Flight(n); f.start({ height: 1500, speed: n.expected.corner * 1.3, throttle: 1 }); f.stick.pitch = 1; let most = 0; for (let t = 0; t < 2.5 && !f.over; t += 0.02) { f.run(0.02); most = Math.max(most, f.g); }
                  const torn = f.torn?.why ?? null, side = f.torn?.side ?? 0, main = f.lost.surfaces.filter(s => s.holds > 0 && s.side === side).length, other = f.lost.surfaces.filter(s => s.side === -side).length, flying = torn && !f.crashed; let roll = 0, toSide = 0;
                  for (let t = 0; torn && t < 120 && !f.crashed; t += 0.02) { f.run(0.02); if (t < 0.4) toSide = Math.max(toSide, f.w[0] * side); roll = Math.max(roll, Math.abs(f.roll)); }
                  const end = f.crashed; f.start({ height: 1500, speed: 200 }); return { most, torn, main, other, flying, roll, toSide, end, again: f.torn === null && f.lost.surfaces.length === 0 }; };
                console.log(JSON.stringify({ flown: [a, b, c].map(pull), weight: [S.weightOf(null, { g_limit: 9 }), S.weightOf(13.5, { g_limit: 9 }), S.weightOf(20, { g_limit: 9 })], bend: [S.bendAt(0), S.bendAt(1)], rise: S.tipRise(28, 0.7, 1, 1) }));
                """, ("a", numbers[0]), ("b", numbers[1]), ("c", numbers[2]));
            if (r == null) return;
            foreach (var f in r["flown"]!) _out.WriteLine($"{(double)f["most"]!:0.0} g, {f["torn"]}, {f["end"]}, rolls {(double)f["roll"]!:0.0}");
            Assert.Null((string?)r["flown"]![0]!["torn"]); Assert.Contains("6.0 g", (string)r["flown"]![1]!["torn"]!); Assert.Null((string?)r["flown"]![2]!["torn"]);
            // One wing goes, the rest flies on, rolls to the side that is gone and comes down; the next start has both wings again.
            var broken = r["flown"]![1]!;
            Assert.True((bool)broken["flying"]!); Assert.Equal(1, (int)broken["main"]!); Assert.Equal(0, (int)broken["other"]!); Assert.True((double)broken["toSide"]! > 1, "rolls to the lost side"); Assert.InRange((double)broken["roll"]!, 0.8, 3.2);
            Assert.NotNull((string?)broken["end"]); Assert.True((bool)broken["again"]!);
            Assert.InRange((double)r["flown"]![1]!["most"]!, 6, 7.5);
            Assert.Equal(1, (double)r["weight"]![0]!); Assert.Equal(1, (double)r["weight"]![1]!, 9);
            Assert.Equal(WingStrength.Weight(20, new HandlingDef { GLimit = 9 }), (double)r["weight"]![2]!, 9);
            Assert.Equal(0, (double)r["bend"]![0]!); Assert.Equal(1, (double)r["bend"]![1]!, 9); Assert.InRange((double)r["rise"]!, 4, 8);   // an airliner's wing bends 5 to 8 m before it breaks
        }
        finally { TestPaths.TryDelete(dir); }
    }
}
