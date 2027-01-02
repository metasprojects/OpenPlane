using System;
using System.IO;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Builder.Models;
using OpenPlane.Core.Design;
using Xunit;
using Xunit.Abstractions;

namespace OpenPlane.App.Tests;

/// <summary>The cockpit's switches: the page and the app know the same ones, each has a shape, and they are set on the panel clear of each other.</summary>
public class CockpitSwitchTests
{
    private readonly ITestOutputHelper _out;
    public CockpitSwitchTests(ITestOutputHelper output) { _out = output; }

    private static string Url(string f) => PreviewParityTests.Js(new Uri(Path.Combine(TestPaths.RepoRoot, "src", "OpenPlane.App", "wwwroot", "js", f)).AbsoluteUri);

    [Fact]
    public void EverySwitchIsALeverWithAShape()
    {
        foreach (var s in InstrumentDef.Switches)
        {
            Assert.True(InstrumentDef.ReadsFits("lever", s), s);
            var pieces = LeverMesh.Build(s, 0.03);
            Assert.True(pieces.Sum(p => p.mesh.Triangles.Length) > 60, s);
            // It stands on its base and is as long as it says.
            Assert.InRange(pieces.Max(p => p.mesh.Vertices.Where((_, i) => i % 3 == 2).Max()), 0.02f, 0.045f);
        }
    }

    [Fact]
    public void TheFighterCockpitHasThreeThatWork()
    {
        var spec = Templates.Fighter(); Assert.True(CockpitKits.Apply(spec, CockpitKits.StrikeFighter));
        Assert.Equal(new[] { "engine", "lights", "radar" }, spec.Instruments.Where(i => i.Kind == "lever" && InstrumentDef.Switches.Contains(i.Reads)).Select(i => i.Reads).OrderBy(x => x, StringComparer.Ordinal));
    }

    [Fact]
    public void TheMissingOnesAreSetOnThePanelClearOfTheRest()
    {
        var dir = TestPaths.NewScratch("switches");
        try
        {
            // A panel facing the pilot (-z) at z = 1, 40 cm wide, with a gauge beside the gear lever.
            var r = PreviewParityTests.RunNode(_out, dir, $$"""
                import { registerHooks } from 'node:module';
                registerHooks({ resolve: (s, c, next) => (s === 'three' ? { url: {{Url("../vendor/three/three.module.js")}}, shortCircuit: true } : next(s, c)) });
                globalThis.document = { createElement: () => ({ content: {}, innerHTML: '' }) };
                const I = await import({{Url("builder/instruments.js")}}), S = await import({{Url("builder/switches.js")}});
                const q = G.eulerToQuat([-90, 0, 0]), out = G.quatRotate(q, [0, 1, 0]);
                const lever = { id: 'gear', name: 'Gear lever', kind: 'lever', reads: 'gear', size: 0.06, position: [0, 0, 1], rotation: q }, gauge = { id: 'g', kind: 'gauge', reads: 'altitude', size: 0.08, position: [0.08, 0, 1], rotation: q };
                const spec = () => ({ instruments: [structuredClone(lever), structuredClone(gauge)] });
                const wall = (p, n) => (Math.abs(p[0]) < 0.2 && Math.abs(p[1]) < 0.2 ? { point: [p[0], p[1], 1], normal: out, key: 'shape:panel' } : null);
                const a = spec(), laid = S.addSwitches(a, a.instruments[0], wall), again = S.addSwitches(a, a.instruments[0], wall), b = spec(), row = S.addSwitches(b, b.instruments[0]);
                console.log(JSON.stringify({ names: I.SWITCHES, laid, again, row, a: a.instruments, b: b.instruments }));
                """);
            if (r == null) return;
            Assert.Equal(InstrumentDef.Switches, r["names"]!.Select(x => (string)x!));
            Assert.Equal(InstrumentDef.Switches.Length, (int)r["laid"]!["added"]!); Assert.Equal(InstrumentDef.Switches.Length, (int)r["laid"]!["laid"]!);
            Assert.Equal(0, (int)r["again"]!["added"]!); Assert.Equal(0, (int)r["row"]!["laid"]!);
            foreach (var n in new[] { "a", "b" })
            {
                var all = r[n]!.Select(i => (reads: (string)i["reads"]!, at: i["position"]!.Select(x => (double)x!).ToArray())).ToList();
                Assert.Equal(InstrumentDef.Switches.Length + 2, all.Count);
                double Apart((string, double[] at) x, (string, double[] at) y) => Math.Sqrt(x.at.Zip(y.at, (u, v) => (u - v) * (u - v)).Sum());
                for (int i = 0; i < all.Count; i++) for (int j = i + 1; j < all.Count; j++) Assert.True(Apart(all[i], all[j]) > 0.02, $"{n}: {all[i].reads} and {all[j].reads} are {Apart(all[i], all[j]) * 1000:0} mm apart");
                if (n == "a") Assert.All(all, x => Assert.Equal(1, x.at[2], 3));
                if (n == "a") Assert.All(all.Where(x => InstrumentDef.Switches.Contains(x.reads)), x => Assert.True(Apart(x, all[1]) > 0.045, x.reads + " sits on the gauge"));
            }
        }
        finally { TestPaths.TryDelete(dir); }
    }
}
