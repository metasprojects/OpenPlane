using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Builder.Models;
using OpenPlane.Core.Design;
using OpenPlane.Core.Preview;
using OpenPlane.Core.Skin;
using Xunit;
using Xunit.Abstractions;

namespace OpenPlane.App.Tests;

/// <summary>Paint in layers: how they go together (paint.js), how they are kept in the plane's file, and what the bumps and shine become outside the app.</summary>
public class PaintLayerTests
{
    private readonly ITestOutputHelper _out;
    public PaintLayerTests(ITestOutputHelper output) { _out = output; }

    private static byte[] Picture(byte r, byte g, byte b) => Png.Encode(8, 8, Enumerable.Range(0, 64).SelectMany(_ => new byte[] { r, g, b, 255 }).ToArray());

    private static (PlaneSpec spec, Dictionary<string, byte[]> layers, Dictionary<string, byte[]> images) Painted()
    {
        var layers = new Dictionary<string, byte[]>(); var images = new Dictionary<string, byte[]>();
        string Keep(byte[] png, Dictionary<string, byte[]> into) { var name = BuilderJson.Sha1(png) + ".png"; into[name] = png; return name; }
        var spec = Templates.Fighter();
        spec.Wings[0].PaintArea = new PaintArea { Right = new[] { 0.05, 0.05, 0.45, 0.45 }, Left = new[] { 0.55, 0.05, 0.95, 0.45 } };
        spec.PaintSheet = Keep(Picture(200, 60, 50), images);
        spec.PaintRelief = Keep(Picture(160, 128, 255), images);
        spec.PaintLayers = new List<PaintLayerSpec>
        {
            new() { Id = "base", Picture = Keep(Picture(200, 60, 50), layers) }, new() { Id = "l1", Name = "Empty" },
            new() { Id = "l2", Name = "Chips", Made = "chips", Finish = "metal", Opacity = 0.5, Hidden = true, Picture = Keep(Picture(176, 180, 183), layers) },
        };
        return (spec, layers, images);
    }

    [Fact]
    public void LayersStayInTheFileAndInASharedOne()
    {
        var dir = TestPaths.NewScratch("paintlayers");
        try
        {
            var (spec, layers, images) = Painted();
            var plane = DesignGenerator.Generate(spec);
            Assert.Equal(spec.PaintRelief, plane.Design.PaintRelief);
            var file = Path.Combine(dir, "p.oplane");
            BuilderPackage.Write(file, spec, plane, null, null, layers, images);
            var opened = BuilderPackage.Read(file);
            Assert.True(opened.FromBuilderData, opened.Note);
            Assert.Equal(OplanePackage.ToJson(spec.PaintLayers!), OplanePackage.ToJson(opened.Spec.PaintLayers!));
            foreach (var (name, bytes) in layers) Assert.Equal(bytes, opened.ReferenceImages[name]);
            foreach (var (name, bytes) in images) Assert.Equal(bytes, opened.Contents.DecalImages[name]);
            var shared = Path.Combine(dir, "s.oplane");
            File.WriteAllBytes(shared, BuilderPackage.WithoutReferences(File.ReadAllBytes(file)));
            Assert.Equal(3, BuilderPackage.Read(shared).Spec.PaintLayers!.Count);

            // A picture that isn't there: the plane opens with the sheet the layers made, and its bumps.
            var less = layers.Skip(1).ToDictionary(x => x.Key, x => x.Value);
            BuilderPackage.Write(file, spec, plane, null, null, less, images);
            var without = BuilderPackage.Read(file);
            Assert.Null(without.Spec.PaintLayers); Assert.Equal(spec.PaintSheet, without.Spec.PaintSheet); Assert.Equal(spec.PaintRelief, without.Spec.PaintRelief);
            Assert.NotNull(spec.PaintLayers);
        }
        finally { TestPaths.TryDelete(dir); }
    }

    [Fact]
    public void BumpsNeedAPaintedPlane()
    {
        var (spec, _, _) = Painted();
        spec.PaintSheet = null;
        Assert.Null(DesignGenerator.Generate(spec).Design.PaintRelief);
        var plain = OplanePackage.ToJson(Templates.Fighter());
        Assert.DoesNotContain("paint_layers", plain); Assert.DoesNotContain("paint_relief", plain);
    }

    [Fact]
    public void ShineGoesFromDullToBareMetal()
    {
        Assert.Equal((0.1, 0.4), PaintShine.At(128, 0.1, 0.4));
        var (metal, smooth) = PaintShine.At(255, 0.1, 0.4); Assert.Equal(PaintShine.BareMetal, metal, 9); Assert.Equal(PaintShine.BareSmooth, smooth, 9);
        var (dull, flat) = PaintShine.At(0, 0.1, 0.4); Assert.Equal(0.1, dull, 9); Assert.Equal(0.1, flat, 9);
    }

    [Fact]
    public void OtherProgramsGetTheBumpsAndTheShine()
    {
        var (spec, _, images) = Painted();
        var plane = DesignGenerator.Generate(spec);
        var scene = PlaneModel.Of(plane.Design, plane.Meshes, images).Scene;
        var look = scene.Materials.First(m => m.Name.EndsWith("(painted)"));
        Assert.True(look.NormalImage >= 0 && look.MetalRoughImage >= 0); Assert.Equal(1, look.Metallic); Assert.Equal(1, look.Roughness);
        var bumps = Png.Decode(scene.Images[look.NormalImage].Bytes, 64, out _, out _)!; var shine = Png.Decode(scene.Images[look.MetalRoughImage].Bytes, 64, out _, out _)!;
        double x = (bumps[0] - 128) / 127.0, z = (bumps[2] - 128) / 127.0;
        Assert.Equal(160, bumps[0]); Assert.InRange(x * x + z * z, 0.98, 1.02);
        Assert.InRange(shine[2] / 255.0, 0.91, 0.93); Assert.InRange(shine[1] / 255.0, 0.33, 0.35);
    }

    /// <summary>The paint's pictures pack small without losing a pixel; one that has to fit a size gets fewer shades, and flat skin stays flat in the bumps.</summary>
    [Fact]
    public void ThePaintPacksSmallAndKeepsItsPixels()
    {
        var dir = TestPaths.NewScratch("paintpack");
        try
        {
            var web = Path.Combine(TestPaths.RepoRoot, "src", "OpenPlane.App", "wwwroot"); string Url(params string[] p) => PreviewParityTests.Js(new Uri(Path.Combine(new[] { web }.Concat(p).ToArray())).AbsoluteUri);
            var r = PreviewParityTests.RunNode(_out, dir, $$"""
                import { registerHooks } from 'node:module'; import { deflateSync } from 'node:zlib';
                registerHooks({ resolve: (s, c, next) => (s === 'three' ? { url: {{Url("vendor", "three", "three.module.js")}}, shortCircuit: true } : next(s, c)) });
                const { packSheet } = await import({{Url("js", "builder", "paint.js")}});
                const w = 96, h = 64, raw = new Uint8Array((w * 4 + 1) * h), flat = raw.slice();
                for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) { const o = y * (w * 4 + 1) + 1 + x * 4; raw.set([90 + 40 * Math.sin(x / 9 + y / 31), 100 + 30 * Math.cos(y / 40 + x / 7), 110 + (x * 7 % 5), x % 11 ? 255 : 0], o); flat.set(x % 9 ? [128, 128, 128, 255] : [128 + (x * 5 + y) % 23, 131, 128, 255], o); }
                const was = raw.slice(), b64 = async f => Buffer.from(await f.arrayBuffer()).toString('base64'), file = await packSheet({ w, h, raw }), small = await packSheet({ w, h, raw: flat }, 'relief', 900);
                console.log(JSON.stringify({ px: Buffer.from(was).toString('base64'), same: Buffer.compare(raw, was) === 0, file: await b64(file), size: file.size, before: deflateSync(raw).length, small: await b64(small), smallSize: small.size }));
                """);
            if (r == null) return;
            var rows = Convert.FromBase64String((string)r["px"]!); var back = Png.Decode(Convert.FromBase64String((string)r["file"]!), 4096, out var w, out var h)!;
            Assert.Equal((96, 64), (w, h)); Assert.True((bool)r["same"]!, "packing changed the paint itself");
            for (int y = 0; y < h; y++) Assert.Equal(rows.Skip(y * (w * 4 + 1) + 1).Take(w * 4), back.Skip(y * w * 4).Take(w * 4));
            Assert.True((int)r["size"]! < (int)r["before"]! * 0.9, $"{r["size"]} of {r["before"]} bytes");
            var bumps = Png.Decode(Convert.FromBase64String((string)r["small"]!), 4096, out _, out _)!;
            Assert.True((int)r["smallSize"]! < 1000); Assert.Equal(new byte[] { 128, 128, 128, 255 }, bumps.Skip(4).Take(4));
        }
        finally { TestPaths.TryDelete(dir); }
    }

    /// <summary>The page's own layers: what shows, what the light gets, merging, and a brush that stays on its layer.</summary>
    [Fact]
    public void LayersGoTogetherInThePage()
    {
        var dir = TestPaths.NewScratch("layers");
        try
        {
            var web = Path.Combine(TestPaths.RepoRoot, "src", "OpenPlane.App", "wwwroot"); string Url(params string[] p) => PreviewParityTests.Js(new Uri(Path.Combine(new[] { web }.Concat(p).ToArray())).AbsoluteUri);
            var r = PreviewParityTests.RunNode(_out, dir, $$"""
                import { registerHooks } from 'node:module';
                registerHooks({ resolve: (s, c, next) => (s === 'three' ? { url: {{Url("vendor", "three", "three.module.js")}}, shortCircuit: true } : next(s, c)) });
                const { PaintSheet, freshLayer, filedLayer, EVEN, blank } = await import({{Url("js", "builder", "paint.js")}});
                const sheet = new PaintSheet({ anisotropy: 1, items: new Map(), pictures: new Map(), requestRender() {} }); sheet.make(4, 4);
                const all = (r, g, b, a) => Uint8Array.from({ length: 64 }, (_, i) => [r, g, b, a][i % 4]);
                sheet.who = new Uint16Array(16).fill(1); sheet.under = [[100, 100, 100]];
                const at = i => [...sheet.px.subarray(i * 4, i * 4 + 4)], out = {};
                sheet.compose(); out.nothing = at(0);
                const base = sheet.layer; base.px = all(200, 100, 50, 0); for (let i = 0; i < 8; i++) base.px[i * 4 + 3] = i === 1 ? 128 : 255;
                sheet.compose(); out.paint = at(0); out.half = at(1); out.bare = at(12); out.plain = sheet.plain; out.flat = sheet.relief();
                const lines = freshLayer({ kind: 'lines', made: 'lines', px: all(EVEN, EVEN, 0, 255) }); lines.px.set([EVEN / 2, EVEN / 2, 255], 5 * 4);
                const dirt = freshLayer({ kind: 'shade', made: 'wear', px: all(EVEN, EVEN, EVEN, 255) }); dirt.px.set([EVEN / 2, EVEN / 2, EVEN / 4], 2 * 4);
                const metal = freshLayer({ finish: 'metal', px: all(180, 180, 180, 0) }); metal.px[3 * 4 + 3] = 255;
                sheet.layers.push(lines, dirt, metal);
                sheet.compose(); out.line = at(5); out.dirty = at(2); out.metal = at(3); out.same = at(0); out.filled = at(12);
                const n = sheet.relief(), bump = i => [...n.subarray(i * 4, i * 4 + 4)];
                out.left = bump(4); out.right = bump(6); out.dull = bump(2); out.shiny = bump(3); out.even = bump(12);
                lines.hidden = true; sheet.compose(); out.hidden = at(5); lines.hidden = false; metal.opacity = 0.5; sheet.compose(); out.fainter = at(3); metal.opacity = 1;
                sheet.compose(); const before = [...sheet.px];
                // All of it as one layer looks the same, and the old layers are still whole for an undo.
                const old = [...sheet.layers], kept = old.map(l => l.px.slice()); sheet.flatten('bumps.png'); out.one = [sheet.layers.length, sheet.plain, sheet.kept, sheet.embossed, sheet.layer.changed]; sheet.compose();
                out.oneOff = Math.max(...before.map((v, i) => Math.abs(v - sheet.px[i]))); out.whole = old.every((l, i) => l.px.every((v, k) => v === kept[i][k])); sheet.layers = old; sheet.active = 0; sheet.kept = null; sheet.compose();
                sheet.active = 3; sheet.layers.splice(3, 1); sheet.active = 2; sheet.mergeDown(); out.refused = sheet.layers.length;      // dirt can't go onto lines
                [sheet.layers[1], sheet.layers[2]] = [sheet.layers[2], sheet.layers[1]]; sheet.active = 1; out.merged = sheet.mergeDown(); sheet.active = 1; sheet.mergeDown(); sheet.compose();
                out.off = Math.max(...before.map((v, i) => (i >> 2) === 3 ? 0 : Math.abs(v - sheet.px[i]))); out.left1 = sheet.layers.length;
                // The brush: only its own layer changes, and it is marked to be kept again.
                sheet.layers = [freshLayer({ px: all(10, 20, 30, 255) }), freshLayer({ name: 'Mine' })]; sheet.active = 1; sheet.begin(); sheet.lay(6, 1, [250, 0, 0], false); sheet.lay(7, 0.5, [250, 0, 0], false);
                out.brush = [at(6), at(7), [...sheet.layers[0].px.subarray(24, 28)], sheet.layers.map(l => l.changed)];
                sheet.begin(); sheet.lay(6, 1, null, true); sheet.lay(7, 1, null, true); out.erased = [at(6), blank(sheet.layers[1].px)];
                // A band with a slanting edge: whole colour inside, none outside, and on the edge some of it when painted crisp, never without.
                const edge = crisp => {
                  const q = new PaintSheet({ anisotropy: 1, items: new Map(), pictures: new Map(), requestRender() {} }); q.make(32, 32); q.who = new Uint16Array(1024).fill(1); q.under = [[0, 0, 0]]; q.inside = new Uint8Array(1024);
                  q.tris = 2; q.keys = ['a']; q.part = [0, 0]; q.uv = Float32Array.from([0, 0, 32, 0, 32, 32, 0, 0, 32, 32, 0, 32]); q.pos = Float32Array.from([0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 0, 0, 1, 1, 0, 0, 1, 0]); q.nor = new Float32Array(18);
                  q.layers = [freshLayer({ px: new Uint8Array(4096) })]; q.active = 0; q.begin(); q.fill(() => true, (x, y, z, up, o) => { o[0] = o[1] = o[2] = 250; }, { crisp, where: (x, y) => y < .5 + .11 * x });
                  const a = [...Array(1024).keys()].map(i => q.layer.px[i * 4 + 3]); return [a[5 * 32 + 9], a[28 * 32 + 9], a.filter(v => v > 0 && v < 255).length, Math.round(a.reduce((t, v) => t + v, 0) / 255)];
                };
                out.crisp = edge(true); out.rough = edge(false);
                out.filed = Object.keys(filedLayer(freshLayer({ id: 'x' }))).join();
                // A door cut from the skin takes paint where it lies when shut, however far it hangs open.
                const THREE = await import('three'), root = new THREE.Object3D(), tri = (x, u) => { const g = new THREE.BufferGeometry(), a = (n, v, k) => g.setAttribute(n, new THREE.BufferAttribute(Float32Array.from(v), k)); a('position', [x, 0, 0, x + 1, 0, 0, x, 1, 0], 3); a('normal', [0, 0, 1, 0, 0, 1, 0, 0, 1], 3); a('uv', [u, 0, u + .5, 0, u, 1], 2); return new THREE.Mesh(g); };
                const skin = tri(0, 0), door = tri(2, .5), pane = tri(5, 0); skin.userData.paintLayer = true; door.userData.worn = true; door.position.set(0, -9, 0); root.add(skin, door, pane);
                const d = new PaintSheet({ anisotropy: 1, planeRoot: root, hidden: new Set(), items: new Map([['fuselage:a', { object: root }]]), windowParts: [{ m: door, mesh: skin }, { m: pane, mesh: skin }], pictures: new Map(), requestRender() {} }); d.make(32, 32); d.collect();
                d.begin(); d.fill(() => true, (x, y, z, up, o) => { o[0] = o[1] = o[2] = 250; }); out.door = [d.tris, d.part[1], ...d.pos.subarray(9, 12), d.px[(4 * 32 + 20) * 4]].map(v => Math.round(v) + 0);
                console.log(JSON.stringify(out));
                """);
            if (r == null) return;
            int[] P(string k) => r[k]!.Select(x => (int)x!).ToArray();
            Assert.Equal(new[] { 100, 100, 100, 0 }, P("nothing")); Assert.Equal(new[] { 200, 100, 50, 255 }, P("paint")); Assert.Equal(new[] { 150, 100, 75, 255 }, P("half")); Assert.Equal(new[] { 100, 100, 100, 0 }, P("bare"));
            Assert.True((bool)r["plain"]!); Assert.Equal(Newtonsoft.Json.Linq.JTokenType.Null, r["flat"]!.Type);
            Assert.Equal(new[] { 100, 50, 25, 255 }, P("line")); Assert.Equal(new[] { 100, 50, 13, 255 }, P("dirty")); Assert.Equal(new[] { 180, 180, 180, 255 }, P("metal")); Assert.Equal(new[] { 200, 100, 50, 255 }, P("same"));
            Assert.Equal(new[] { 100, 100, 100, 255 }, P("filled"));
            // Left of a cut the skin leans one way, right of it the other; dirt dulls, metal shines.
            Assert.True(P("left")[0] > 150 && P("right")[0] < 106, $"{P("left")[0]} and {P("right")[0]}"); Assert.True(P("dull")[2] < 60); Assert.Equal(255, P("shiny")[2]); Assert.Equal(new[] { 128, 128, 128, 255 }, P("even"));
            Assert.Equal(new[] { 2, 0, -2, 0, 0, 250 }, P("door"));
            Assert.Equal(new[] { 200, 100, 50, 255 }, P("hidden")); Assert.Equal(new[] { 190, 140, 115, 255 }, P("fainter"));
            Assert.Equal("[1,true,\"bumps.png\",false,true]", r["one"]!.ToString(Newtonsoft.Json.Formatting.None)); Assert.Equal(0, (int)r["oneOff"]!); Assert.True((bool)r["whole"]!);
            Assert.Equal(3, (int)r["refused"]!); Assert.True((bool)r["merged"]!); Assert.Equal(1, (int)r["left1"]!); Assert.InRange((int)r["off"]!, 0, 2);
            Assert.Equal(new[] { 250, 0, 0, 255 }, r["brush"]![0]!.Select(x => (int)x!)); Assert.InRange((int)r["brush"]![1]![0]!, 128, 132); Assert.Equal(new[] { 10, 20, 30, 255 }, r["brush"]![2]!.Select(x => (int)x!));
            Assert.Equal(new[] { false, true }, r["brush"]![3]!.Select(x => (bool)x!)); Assert.Equal(new[] { 10, 20, 30, 255 }, r["erased"]![0]!.Select(x => (int)x!)); Assert.True((bool)r["erased"]![1]!);
            Assert.Equal(new[] { 255, 0 }, P("crisp").Take(2)); Assert.InRange(P("crisp")[2], 10, 80); Assert.Equal(0, P("rough")[2]); Assert.InRange(P("crisp")[3], 560, 576);   // (half the sheet and .055 more: 568)
            Assert.Equal("id,name,kind,opacity", (string)r["filed"]!);
        }
        finally { TestPaths.TryDelete(dir); }
    }

    /// <summary>Paint goes where air and boots hit it, more with more wear; dirt runs back from where it starts, never forward.</summary>
    [Fact]
    public void WearFollowsTheEdgesAndTheAir()
    {
        var dir = TestPaths.NewScratch("wear");
        try
        {
            var file = Path.Combine(TestPaths.RepoRoot, "src", "OpenPlane.App", "wwwroot", "js", "builder", "wear.js");
            var r = PreviewParityTests.RunNode(_out, dir, $$"""
                const { stainSources, grime, chipped } = await import({{PreviewParityTests.Js(new Uri(file).AbsoluteUri)}});
                const skin = o => ({ wing: 1, front: 9, line: 0, screw: 0, foot: 0, bold: 0, ...o }), c = [0, 0, 0];
                const share = (s, nz, much) => { let n = 0; for (let i = 0; i < 4000; i++) n += chipped(c, skin(s), 2 + i * .0037, .3 + (i % 7) * .011, 1 + (i % 13) * .017, .2, nz, much); return n / 4000; };
                const from = stainSources({ gear: [{ position: [1.2, -.8, -1], wheel_radius: .35, mirror: true }], shapes: [{ name: 'Fuel vent', position: [.8, .5, 2], scale: [1, 1, 1], vertices: [[-.05, 0, 0], [.05, 0, 0]] }, { name: 'Bolt', position: [3, 0, 0], vertices: [[0, 0, 0]] }] });
                const dirt = (x, y, z, ny) => { let n = 0; for (let i = 0; i < 60; i++) n += grime(from, x + i * .002, y, z, ny, {}).dark; return n / 60; };
                console.log(JSON.stringify({ edge: share({ front: .004 }, .9, 1), middle: share({}, .1, 1), more: share({ front: .004 }, .9, 2), none: share({ front: .004 }, .9, 0), sources: from.length,
                  behind: dirt(1.2, -.7, -1.8, -.9), ahead: dirt(1.2, -.7, 1, -.9), top: dirt(1.2, .7, -1.8, .9), other: dirt(-1.3, -.7, -1.8, -.9), vent: dirt(.76, .5, 1.8, .3), noVent: dirt(-.84, .5, 1.8, .3), far: dirt(2.4, .5, 1.8, .3) }));
                """);
            if (r == null) return;
            double V(string k) => (double)r[k]!;
            Assert.True(V("edge") > 0.08 && V("edge") < 0.9, $"{V("edge")} of a leading edge"); Assert.True(V("middle") < 0.01); Assert.True(V("more") > V("edge")); Assert.Equal(0, V("none"));
            Assert.Equal(2, (int)r["sources"]!); Assert.True(V("behind") > 0.1); Assert.Equal(0, V("ahead")); Assert.Equal(0, V("top")); Assert.True(V("other") > 0.05); Assert.True(V("vent") > 0.05); Assert.Equal(0, V("noVent"));      // (a vent on one side only soils that side)
             Assert.Equal(0, V("far"));
        }
        finally { TestPaths.TryDelete(dir); }
    }
}
