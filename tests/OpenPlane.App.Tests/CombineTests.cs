using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using Xunit;
using Xunit.Abstractions;

namespace OpenPlane.App.Tests;

/// <summary>Join, cut and overlap: closed results with the right volume, for boxes, holes, bodies, mirrored parts and hundreds of awkward pairs.</summary>
public class CombineTests
{
    private readonly ITestOutputHelper _out;
    public CombineTests(ITestOutputHelper output) { _out = output; }

    private static string Url(string f) => PreviewParityTests.Js(new Uri(Path.Combine(TestPaths.RepoRoot, "src", "OpenPlane.App", "wwwroot", "js", "builder", f)).AbsoluteUri);

    private Newtonsoft.Json.Linq.JObject? Run(string body, params (string, object)[] inputs)
    {
        var dir = TestPaths.NewScratch("combine");
        try { return PreviewParityTests.RunNode(_out, dir, $"const C = await import({Url("solidcut.js")}), P = await import({Url("combineparts.js")});\n" + Shapes + body, inputs); }
        finally { TestPaths.TryDelete(dir); }
    }

    private const string Shapes = """
        const right = (v, f) => (C.volumeOf(v, f) < 0 ? f.map(q => [...q].reverse()) : f);
        const cube = (() => { const v = [-1, 1].flatMap(x => [-1, 1].flatMap(y => [-1, 1].map(z => [x / 2, y / 2, z / 2]))); return { v, f: right(v, [[0, 1, 3, 2], [4, 6, 7, 5], [0, 4, 5, 1], [2, 3, 7, 6], [0, 2, 6, 4], [1, 5, 7, 3]]) }; })();
        const drum = n => { const v = [], f = []; for (let k = 0; k < n; k++) { const a = 2 * Math.PI * k / n; v.push([Math.cos(a) / 2, -.5, Math.sin(a) / 2], [Math.cos(a) / 2, .5, Math.sin(a) / 2]); } for (let k = 0; k < n; k++) { const j = (k + 1) % n; f.push([2 * k, 2 * k + 1, 2 * j + 1, 2 * j]); } f.push(Array.from({ length: n }, (_, k) => 2 * k), Array.from({ length: n }, (_, k) => 2 * (n - 1 - k) + 1)); return { v, f: right(v, f) }; };
        const part = (id, m, position, scale, more) => ({ id, name: id, position, rotation_deg: [0, 0, 0], scale, material: 'skin', vertices: m.v, faces: m.f, ...more });
        const size = m => C.volumeOf(m.vertices, m.faces);
        const go = (spec, op, a, ...b) => { try { const r = P.combineParts(spec, op, a, b), s = r.shape; return { open: r.open, seam: r.seam.length, vol: size(s) * (s.mirror ? 2 : 1), faces: s.faces.length, mirror: s.mirror, mats: s.material_ids || s.material_id || null, slots: s.face_materials || null, notes: r.notes.length, uvs: s.face_uvs ? s.face_uvs.filter(Boolean).length : 0, shape: s }; } catch (e) { return { error: e.message }; } };
        """;

    [Fact]
    public void BoxesHolesAndPegsComeOutExact()
    {
        var r = Run("""
            const s = { shapes: [part('a', cube, [0, 0, 0], [2, 2, 2]), part('b', cube, [1, 1, 1], [2, 2, 2]), part('c', cube, [2, 0, 0], [2, 2, 2]), part('d', drum(24), [0, 0, 0], [1, 3, 1]), part('e', cube, [9, 0, 0], [1, 1, 1]), part('f', cube, [0, 0, 0], [2, 2, 2]), part('in', cube, [0, 0, 0], [1, 1, 1])], fuselages: [] };
            const k = x => 'shape:' + x;
            console.log(JSON.stringify({ round: size({ vertices: drum(24).v, faces: drum(24).f }), cut: go(s, 'cut', k('a'), k('b')), join: go(s, 'join', k('a'), k('b')), overlap: go(s, 'overlap', k('a'), k('b')), flush: go(s, 'join', k('a'), k('c')), hole: go(s, 'cut', k('a'), k('d')), peg: go(s, 'join', k('a'), k('d')),
              far: go(s, 'cut', k('a'), k('e')), none: go(s, 'overlap', k('a'), k('e')), gone: go(s, 'cut', k('a'), k('f')), inside: go(s, 'cut', k('a'), k('in')), three: go(s, 'cut', k('a'), k('b'), k('d')) }));
            """);
        if (r == null) return;
        double V(string n) { Assert.Equal(0, (int)r[n]!["open"]!); return (double)r[n]!["vol"]!; }
        double round = (double)r["round"]!;
        Assert.Equal(7, V("cut"), 4); Assert.Equal(15, V("join"), 4); Assert.Equal(1, V("overlap"), 4);
        Assert.Equal(16, V("flush"), 4); Assert.True((int)r["flush"]!["faces"]! <= 10);
        Assert.Equal(8 - 2 * round, V("hole"), 3); Assert.Equal(8 + round, V("peg"), 3); Assert.Equal(48, (int)r["hole"]!["seam"]!);
        Assert.InRange(V("three"), 7 - 2 * round, 7 - round);
        Assert.Contains("wholly inside", (string)r["inside"]!["error"]!); Assert.Contains("Nothing to cut", (string)r["far"]!["error"]!); Assert.Contains("don't overlap", (string)r["none"]!["error"]!); Assert.Contains("Nothing would be left", (string)r["gone"]!["error"]!);
    }

    [Fact]
    public void BodiesMirrorsMaterialsAndPicturesComeAlong()
    {
        var body = new FuselageSpec { Id = "f", Name = "Body", Sides = 32, Smooth = 2, Fair = true, Position = new[] { 0, 0.4, 0 }, Rings = new List<FuselageRing> { new() { Z = 5, Width = 0.2, Height = 0.2 }, new() { Z = 3, Width = 1.4, Height = 1.4 }, new() { Z = -3, Width = 1.4, Height = 1.4 }, new() { Z = -5, Width = 0.4, Height = 0.4 } } };
        var r = Run("""
            const uv = cube.f.map(() => [0, 0, 1, 0, 1, 1, 0, 1]);
            const s = { fuselages: [body], shapes: [part('bay', cube, [.6, 0, 0], [.5, .8, 1], { mirror: true }), part('a', cube, [0, 0, 0], [2, 1, 2], { material_id: 'm1', face_uvs: uv }), part('b', drum(16), [.5, .4, 0], [.6, 1, .6], { material_id: 'm2', mirror: true }),
              part('g', cube, [0, .5, 0], [.4, .4, .4], { material: 'glass' }), part('w', cube, [3, 0, 0], [1, 1, 1], { mirror: true }), part('x', cube, [3.5, 0, 0], [1, .5, .5], { mirror: true }), part('door', cube, [0, .6, .8], [.5, .5, .5], { motion: { driver: 'gear' } })] };
            const l = G.loft(body), v = []; for (let i = 0; i < l.positions.length; i += 3) v.push([...l.positions.slice(i, i + 3)]); const f = []; for (let i = 0; i < l.indices.length; i += 3) f.push([...l.indices.slice(i, i + 3)]);
            const bay = go(s, 'cut', 'fuselage:f', 'shape:bay'), both = go(s, 'overlap', 'fuselage:f', 'shape:bay');
            console.log(JSON.stringify({ whole: Math.abs(C.volumeOf(v, f)), bay, both, mats: go(s, 'join', 'shape:a', 'shape:b'), hole: go(s, 'cut', 'shape:a', 'shape:b'), glass: go(s, 'join', 'shape:a', 'shape:g'), wings: go(s, 'join', 'shape:w', 'shape:x'), door: go(s, 'join', 'shape:a', 'shape:door'), still: s.shapes.length }));
            """, ("body", body));
        if (r == null) return;
        foreach (var n in new[] { "bay", "both", "mats", "hole", "wings", "door" }) Assert.Equal(0, (int)r[n]!["open"]!);
        Assert.Equal((double)r["whole"]!, (double)r["bay"]!["vol"]! + (double)r["both"]!["vol"]!, 3); Assert.True((double)r["both"]!["vol"]! > 0.25);
        Assert.Equal(new[] { "m1", "m2" }, r["mats"]!["mats"]!.Select(x => (string)x!)); Assert.Equal((int)r["mats"]!["faces"]!, r["mats"]!["slots"]!.Count());
        Assert.Equal("m1", (string)r["hole"]!["mats"]!); Assert.True((int)r["hole"]!["uvs"]! > 4);
        Assert.Contains("glass", (string)r["glass"]!["error"]!);
        Assert.True((bool)r["wings"]!["mirror"]!); Assert.Equal(2 * (1 + 0.25 / 2), (double)r["wings"]!["vol"]!, 4); Assert.False((bool)r["mats"]!["mirror"]!);
        Assert.Equal(1, (int)r["door"]!["notes"]!); Assert.Equal(7, (int)r["still"]!);
        // What comes out is a shape the game takes.
        var made = OplanePackage.FromJson<ShapeSpec>(r["bay"]!["shape"]!.ToString());
        var built = DesignGenerator.Generate(PlaneSpec.Upgrade(new PlaneSpec { Name = "Cut", Shapes = new List<ShapeSpec> { made } }));
        Assert.Contains(built.Meshes, m => m.Triangles.Length / 3 > 200); Assert.DoesNotContain(built.Notes, n => n.Level == "warning" && n.ItemId == made.Id);
    }

    [Fact]
    public void AwkwardPairsAllCloseWithTheRightVolume()
    {
        var r = Run("""
            let seed = 20261; const R = () => (seed = (seed * 1664525 + 1013904223) >>> 0) / 4294967296, near = v => (R() < .5 ? Math.round(v * 4) / 4 : v), three = fn => [0, 0, 0].map(fn), kinds = [cube, drum(16), (() => { const m = G.catmullClark(cube.v, cube.f); return { v: m.vertices, f: m.faces }; })()];
            const make = () => { const m = kinds[Math.floor(R() * 3)], turn = R() < .4 ? [0, 0, 0] : R() < .5 ? [0, 90 * Math.floor(R() * 4), 0] : three(() => R() * 360), T = G.shapeTransform({ position: three(() => near(R() * 1.4 - .7)), rotation_deg: turn, scale: three(() => near(.5 + R() * 2)) }), v = m.v.map(p => T.toPlane(p).map(x => Math.round(x * 1e5) / 1e5)); return { faces: m.f.map(q => ({ p: q.map(i => v[i]) })) }; };
            const look = s => { const m = C.meshOf(s); return [size(m), m.open]; }; let open = 0, worst = 0;
            for (let i = 0; i < 150; i++) { const a = make(), b = make(), [va] = look(a), [vb] = look(b), [o, e0] = look(C.combine('overlap', a, b)), [j, e1] = look(C.combine('join', a, b)), [c, e2] = look(C.combine('cut', a, b)); if (e0 || e1 || e2) open++; worst = Math.max(worst, Math.abs(j - (va + vb - o)), Math.abs(c - (va - o))); }
            console.log(JSON.stringify({ open, worst }));
            """);
        if (r == null) return;
        Assert.Equal(0, (int)r["open"]!); Assert.InRange((double)r["worst"]!, 0, 1e-4);
    }
}
