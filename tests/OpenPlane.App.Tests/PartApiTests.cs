using System.Diagnostics;
using System.Net;
using System.Text;
using Newtonsoft.Json.Linq;
using OpenPlane.App.Services;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using Xunit;

namespace OpenPlane.App.Tests;

/// <summary>"Make it work as" over the web API, and the page's own rules for parts that wear a model.</summary>
public class PartApiTests : IAsyncLifetime
{
    private readonly string _dir = TestPaths.NewScratch("parts");
    private AppHost _host = null!;
    private HttpClient _http = null!;

    public async Task InitializeAsync()
    {
        _host = await AppHost.StartAsync(AppOptions.Parse(new[]
        {
            "--port", "0", "--data-dir", Path.Combine(_dir, "data"), "--planes-dir", Path.Combine(_dir, "planes"), "--game-dir", Path.Combine(_dir, "game"),
            "--downloads-dir", Path.Combine(_dir, "downloads"), "--no-external", "--flyout-dir", Path.Combine(_dir, "no-craft"),
        }));
        _http = new HttpClient { BaseAddress = new Uri(_host.Url) };
        _http.DefaultRequestHeaders.Add("X-OpenPlane", "1");
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        await _host.DisposeAsync();
        TestPaths.TryDelete(_dir);
    }

    private async Task<JToken> Ask(string url, object body, HttpStatusCode expect = HttpStatusCode.OK)
    {
        var r = await _http.PostAsync(url, new StringContent(Api.ApiJson.Serialize(body), Encoding.UTF8, "application/json"));
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == expect, $"{url}: {(int)r.StatusCode} {text}");
        return JToken.Parse(text);
    }

    /// <summary>A flat wing half, 0.8 to 5 m out, its chord 2.4 m at the root and 1.2 m at the tip, a slab 12 cm thick.</summary>
    private static ShapeSpec Slab(string id, int side)
    {
        var s = new ShapeSpec { Id = id, Name = id, MaterialId = "grey" };
        foreach (var (x, front, back) in new[] { (0.8, 1.2, -1.2), (5.0, 0.2, -1.0) })
            foreach (var z in new[] { front, back }) foreach (var y in new[] { -0.06, 0.06 }) s.Vertices.Add(new[] { side * x, y, z });
        foreach (var f in new[] { new[] { 0, 1, 3, 2 }, new[] { 4, 6, 7, 5 }, new[] { 0, 4, 5, 1 }, new[] { 2, 3, 7, 6 }, new[] { 1, 5, 7, 3 }, new[] { 0, 2, 6, 4 } })
            s.Faces.Add(side > 0 ? f : f.Reverse().ToArray());
        return s;
    }

    [Fact]
    public async Task AModelBecomesAWingAndIsCutUpToTryItOut()
    {
        var spec = new PlaneSpec
        {
            Name = "Slabs", Shapes = { Slab("right", 1), Slab("left", -1) },
            Fuselages = { new FuselageSpec { Id = "f", Rings = { new FuselageRing { Z = 4, Width = 0.2, Height = 0.2 }, new FuselageRing { Z = 0, Width = 1.6, Height = 1.4 }, new FuselageRing { Z = -4, Width = 0.8, Height = 0.8 } } } },
        };
        var r = await Ask("/api/builder/make-part", new { spec, ids = new[] { "right" }, kind = "wing" });
        var wing = Assert.Single(r["wings"]!);
        Assert.True((bool)wing["mirror"]!); Assert.InRange((double)wing["span"]!, 4.1, 4.3);
        Assert.Equal("wing:" + wing["id"], (string)r["select"]!); Assert.Contains("works now", (string)r["message"]!);
        Assert.Equal(new[] { "left", "right" }, r["shapes"]!.Select(x => (string)x["id"]!).OrderBy(x => x));

        spec.Wings.Add(OplanePackage.FromJson<WingSpec>(wing.ToString()));
        foreach (var x in spec.Shapes) x.Covers = new CoversSpec { Part = spec.Wings[0].Id };
        await Ask("/api/builder/covers", new { spec, mesh_set = "gone" }, HttpStatusCode.Conflict);
        var set = await Ask("/api/analyze", new { spec });
        // The model has all of the wing, so the wing draws nothing of its own.
        Assert.Empty(set["bare"]![spec.Wings[0].Id]!);

        var cut = await Ask("/api/builder/covers", new { spec });
        Assert.False((bool)cut["too_big"]!);
        var pieces = cut["pieces"]!.ToList();
        Assert.Equal(6, pieces.Count);
        Assert.Equal(4, pieces.Count(p => p["hinge"]!.Type == JTokenType.Array));
        Assert.All(pieces, p =>
        {
            int corners = Convert.FromBase64String((string)p["positions"]!).Length / 12;
            Assert.True(corners > 0 && corners % 3 == 0); Assert.Equal(corners, p["groups"]!.Sum(g => (int)g["count"]!));
        });

        var bad = await Ask("/api/builder/make-part", new { spec, ids = new[] { "nobody" }, kind = "wing" }, HttpStatusCode.BadRequest);
        Assert.False(string.IsNullOrEmpty((string)bad["error"]!));
        // Fitted again: the numbers of the model, whatever was typed.
        spec.Wings[0].Span = 2;
        var again = await Ask("/api/builder/make-part", new { spec, again = spec.Wings[0].Id });
        Assert.InRange((double)Assert.Single(again["wings"]!)["span"]!, 4.1, 4.3);
    }

    /// <summary>The page's side (covers.js and motion.js): what moves together and which way, copies, parts that are gone, and which way a surface turns.</summary>
    [Fact]
    public void PartsAndTheirModelsStayTogetherInThePage()
    {
        string Mod(string name) => "'" + new Uri(Path.Combine(TestPaths.RepoRoot, "src", "OpenPlane.App", "wwwroot", "js", "builder", name)).AbsoluteUri + "'";
        var script = Path.Combine(_dir, "covers.mjs");
        File.WriteAllText(script, $$"""
            import * as C from {{Mod("covers.js")}}; import * as M from {{Mod("motion.js")}};
            const box = (id, x0, x1, more) => ({ id, name: id, position: [0, 0, 0], rotation_deg: [0, 0, 0], scale: [1, 1, 1], vertices: [[x0, 0, 0], [x1, 0, 0], [x1, 0.1, 1], [x0, 0.1, 1]], faces: [[0, 1, 2, 3]], ...more });
            const plane = () => ({ fuselages: [], gear: [{ id: 'g', name: 'Leg', position: [1, 0, 0], mirror: true }], wings: [{ id: 'w', name: 'Wing', mirror: true, root: [1, 0, 0], surfaces: [{ id: 's', type: 'flap' }] }],
              shapes: [box('r', 1, 3, { covers: { part: 'w' } }), box('l', -3, -1, { covers: { part: 'w' } }), box('f', 1, 3, { covers: { part: 'w', surface: 's' } }), box('o', 5, 6)] });
            const o = {}, p = plane();
            o.together = C.withModels(p, ['shape:l']).sort(); o.alone = C.withModels(p, ['shape:o']);
            const ways = C.waysToMove(p, o.together), op = { type: 'translate', d: [1, 2, 3] };
            o.right = ways.of('shape:r')(op).d; o.left = ways.of('shape:l')(op).d; o.wing = ways.of('wing:w')(op).d;
            const whole = plane(); whole.shapes = [box('b', -3, 3, { covers: { part: 'w' } })];
            const mid = C.waysToMove(whole, C.withModels(whole, ['wing:w'])); o.middle = [mid.middle, mid.of('wing:w')(op).d, mid.of('shape:b')(op).d];
            C.moveWithModels(p, p.wings[0], 'root', [1.5, 0, 0]); o.moved = p.shapes.map(s => s.position[0]);
            const q = plane(); q.wings[0].surfaces = []; C.tidyCovers(q); o.noFlap = q.shapes[2].covers; q.wings = []; C.tidyCovers(q); o.noWing = q.shapes.map(s => !!s.covers);
            const copies = [{ id: 'w2' }, { id: 'r2', covers: { part: 'w' } }, { id: 'x2', covers: { part: 'elsewhere' } }]; C.relink(copies, new Map([['w', 'w2']])); o.copies = copies.map(c => c.covers?.part ?? null);
            const made = plane(); o.select = C.putMade(made, { wings: [{ id: 'w', name: 'New' }, { id: 'w3' }], shapes: [{ id: 'o', covers: { part: 'w3' } }], remove: ['l'], select: 'wing:w3' }); o.made = [made.wings.map(w => w.name ?? w.id), made.shapes.map(s => s.id), made.shapes.at(-1).covers.part];
            // Hinges along the back of a right and a left wing, a tail and a fin behind the balance; the middle of each lies behind its hinge.
            const h = (x, z, axis, up) => up ? { a: [x, 0.2, z], b: [x, 2, z], mid: [x, 1, z - 0.3], inputs: [{ axis, gain: 20 }], travel: 20 } : { a: [x, 0, z], b: [x * 3, 0, z], mid: [x * 2, 0, z - 0.3], inputs: [{ axis, gain: axis === 'flaps' ? 30 : -20 }], travel: 30 };
            const goes = (k, t) => { const d = M.deflection(k, t, [0, 0, 0]), m = M.matrixOf(M.moveBy({ pivot: k.a, axis: [k.b[0] - k.a[0], k.b[1] - k.a[1], k.b[2] - k.a[2]], amount: d }, 1)); return [0, 1].map(i => Math.sign(+(m[i] * k.mid[0] + m[4 + i] * k.mid[1] + m[8 + i] * k.mid[2] + m[12 + i] - k.mid[i]).toFixed(4))); };
            o.turns = { rightAileron: goes(h(1, -1, 'roll'), { roll: 1 })[1], leftAileron: goes(h(-1, -1, 'roll'), { roll: 1 })[1], tail: goes(h(1, -5, 'pitch'), { pitch: 1 })[1], canard: goes(h(1, 5, 'pitch'), { pitch: 1 })[1], flap: goes(h(-1, -1, 'flaps'), { gear: 1 })[1], rudder: goes(h(0, -5, 'yaw', true), { yaw: 1 })[0], still: M.deflection(h(1, -1, 'roll'), {}, [0, 0, 0]) };
            const leg = { ...box('leg', 1, 1.2), motion: { driver: 'gear', type: 'turn', pivot: [1, 0, 0], axis: [1, 0, 0], amount: 90, reverse: true } }, spec = { shapes: [leg] };
            o.leg = [undefined, 1, 0].map(t => M.movedBy(spec, leg, t === undefined ? {} : { gear: t }) ? 'moved' : 'as drawn');
            console.log(JSON.stringify(o));
            """);
        JObject o;
        try
        {
            using var p = Process.Start(new ProcessStartInfo("node", $"\"{script}\"") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false })!;
            var text = p.StandardOutput.ReadToEnd(); var err = p.StandardError.ReadToEnd(); p.WaitForExit(60000);
            Assert.True(p.ExitCode == 0, err);
            o = JObject.Parse(text);
        }
        catch (System.ComponentModel.Win32Exception) { return; }   // (no Node.js here)
        string J(string at) => o.SelectToken(at)!.ToString(Newtonsoft.Json.Formatting.None);
        Assert.Equal("""["shape:f","shape:l","shape:r","wing:w"]""", J("together")); Assert.Equal("""["shape:o"]""", J("alone"));
        Assert.Equal("[1,2,3]", J("right")); Assert.Equal("[-1,2,3]", J("left")); Assert.Equal("[1,2,3]", J("wing"));
        Assert.Equal("[true,[0,2,3],[0,2,3]]", J("middle"));
        Assert.Equal(new[] { 0.5, -0.5, 0.5, 0 }, o["moved"]!.Select(x => (double)x));
        Assert.Equal("""{"part":"w"}""", J("noFlap")); Assert.Equal("[false,false,false,false]", J("noWing"));
        Assert.Equal("""[null,"w2",null]""", J("copies"));
        Assert.Equal("wing:w3", (string)o["select"]!); Assert.Equal("""[["New","w3"],["r","f","o"],"w3"]""", J("made"));
        Assert.Equal("""{"rightAileron":1,"leftAileron":-1,"tail":1,"canard":-1,"flap":-1,"rudder":1,"still":0}""", J("turns"));
        Assert.Equal("""["as drawn","as drawn","moved"]""", J("leg"));
    }
}
