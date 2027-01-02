using System.Net;
using System.Text;
using Newtonsoft.Json.Linq;
using OpenPlane.App.Services;
using OpenPlane.Core.Builder;
using Xunit;
using Xunit.Abstractions;

namespace OpenPlane.App.Tests;

/// <summary>The wind tunnel (js/tunnel) and two planes side by side (js/compare): what the app hands them, and their own sums against known answers.</summary>
public class TunnelTests : IAsyncLifetime
{
    private readonly ITestOutputHelper _out;
    public TunnelTests(ITestOutputHelper o) { _out = o; }

    private readonly string _dir = TestPaths.NewScratch("tunnel");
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

    private async Task<(HttpStatusCode code, JToken body)> Ask(string url, object body)
    {
        var r = await _http.PostAsync(url, new StringContent(Api.ApiJson.Serialize(body), Encoding.UTF8, "application/json"));
        var text = await r.Content.ReadAsStringAsync();
        return (r.StatusCode, text.Length == 0 ? new JObject() : JToken.Parse(text));
    }

    private static float[] Floats(JToken t) { var b = Convert.FromBase64String((string)t!); var f = new float[b.Length / 4]; Buffer.BlockCopy(b, 0, f, 0, b.Length); return f; }
    private static string Page(params string[] at) => Newtonsoft.Json.JsonConvert.ToString(new Uri(Path.Combine(new[] { TestPaths.RepoRoot, "src", "OpenPlane.App", "wwwroot", "js" }.Concat(at).ToArray())).AbsoluteUri);

    [Fact]
    public async Task EveryStarterFitsInTheTunnel()
    {
        foreach (var t in Templates.All.Concat(Templates.Helicopters))
        {
            var spec = t.Create(); var (code, n) = await Ask("/api/tunnel", new { spec });
            if (t.Id == "blank") { Assert.Equal(HttpStatusCode.BadRequest, code); Assert.Contains("nothing to put in the wind", (string)n["error"]!); continue; }
            Assert.True(code == HttpStatusCode.OK, $"{t.Id}: {n}");
            var corners = Floats(n["corners"]!); int count = corners.Length / 9;
            Assert.True(count > 100, t.Id); Assert.Equal(count * 4, Convert.FromBase64String((string)n["part"]!).Length); Assert.All(corners, v => Assert.InRange(v, -100, 100));
            Assert.Equal((double)n["gross_kg"]!, n["weights"]!.Sum(w => (double)w["kg"]!), 0.02 * (double)n["gross_kg"]!);
            // The balance point is where the weights say it is (unless the plane sets it by hand).
            if (OpenPlane.Core.Builder.DesignGenerator.Generate(spec).Design.Mass.CenterOfMass == null)
            {
            double kg = n["weights"]!.Sum(w => (double)w["kg"]!), z = n["weights"]!.Sum(w => (double)w["kg"]! * (double)w["at"]![2]!) / kg; Assert.Equal((double)n["balance"]![2]!, z, 0.05);
            }
            var (seen, r) = await Ask("/api/tunnel/radar", new { spec, azimuth = 0, elevation = 0 }); Assert.Equal(HttpStatusCode.OK, seen); var each = Floats(r["each"]!); Assert.Equal(count, each.Length); Assert.All(each, v => Assert.True(v >= 0 && !float.IsInfinity(v)));
            Assert.True(r["hot"]!.Any(), t.Id);
            if (n["flight"]!.Type == JTokenType.Null) { Assert.Contains(t, Templates.Helicopters); continue; }
            Assert.True(n["strips"]!.Count(s => (bool)s["flat"]! && !(bool)s["through"]!) >= 4, t.Id);
            // The swirl's own lift against the app's: both go by the same wings, so they may not lie far apart.
            var j = PreviewParityTests.RunNode(_out, _dir, $"const A = await import({Page("tunnel", "air.js")}); const w = A.swirl(strips, [0, 1, 0]); console.log(JSON.stringify({{ lift: w.lift }}));", ("strips", n["strips"]!));
            if (j == null) continue; double own = (double)j["lift"]! / (double)n["flight"]!["area"]!, app = (double)n["flight"]!["lift_slope"]!; _out.WriteLine($"{t.Id}: {count} triangles, {n["strips"]!.Count()} strips, lift slope here {own:0.00}, the app's {app:0.00}"); Assert.InRange(own / app, 0.6, 1.7);
        }
    }

    [Fact]
    public async Task NothingToPutInTheWindSaysSo()
    {
        var spec = Templates.All[0].Create(); spec.Wings.Clear(); spec.Fuselages.Clear(); spec.Shapes.Clear(); spec.Engines.Clear();
        var (code, said) = await Ask("/api/tunnel", new { spec });
        if (code == HttpStatusCode.OK) { Assert.True(((string)said["corners"]!).Length > 0); return; }   // (a cockpit or a wheel can still be there)
        Assert.Equal(HttpStatusCode.BadRequest, code); Assert.Contains("nothing to put in the wind", said.ToString());
    }

    /// <summary>A ball, a plain wing and a wedge have answers in every textbook.</summary>
    [Fact]
    public void TheAirGoesRoundABallAndAWingAsItShould()
    {
        var r = PreviewParityTests.RunNode(_out, _dir, $$"""
            const { room, flow, wind, swirl, slope } = await import({{Page("tunnel", "air.js")}});
            const ball = R => { const o = [], P = (a, b) => [R * Math.cos(a) * Math.cos(b), R * Math.sin(a), R * Math.cos(a) * Math.sin(b)], n = 24, m = 48; for (let i = 0; i < n; i++) for (let j = 0; j < m; j++) { const a0 = -Math.PI / 2 + Math.PI * i / n, a1 = -Math.PI / 2 + Math.PI * (i + 1) / n, b0 = 2 * Math.PI * j / m, b1 = 2 * Math.PI * (j + 1) / m; o.push(...P(a0, b0), ...P(a1, b0), ...P(a1, b1), ...P(a0, b0), ...P(a1, b1), ...P(a0, b1)); } return Float32Array.from(o); };
            const long = (f, r, q) => Math.hypot(...wind(r, f, q)), b = room(ball(2), 420000), u = [[flow(b, [0, 0, -1]), 1, [0, 0, -1]]];
            const strips = []; for (const s of [-1, 1]) for (let i = 0; i < 12; i++) { const a = s * i * 0.5, c = s * (i + 1) * 0.5; strips.push({ inner_front: [a, 0, 1], inner_back: [a, 0, -1], outer_back: [c, 0, -1], outer_front: [c, 0, 1], up: [0, 1, 0], flat: true, wing: s > 0 ? 1 : 0 }); }
            const sw = swirl(strips, [0, 1, 0]), box = [], q = (a, b, c, d) => box.push(...a, ...b, ...c, ...a, ...c, ...d), x = 6, y = .12; q([-x,-y,-1],[x,-y,-1],[x,-y,1],[-x,-y,1]); q([-x,y,1],[x,y,1],[x,y,-1],[-x,y,-1]); q([-x,-y,1],[x,-y,1],[x,y,1],[-x,y,1]); q([-x,y,-1],[x,y,-1],[x,-y,-1],[-x,-y,-1]); q([x,-y,1],[x,-y,-1],[x,y,-1],[x,y,1]); q([-x,-y,-1],[-x,-y,1],[-x,y,1],[-x,y,-1]);
            const w = room(Float32Array.from(box), 420000), al = 8 * Math.PI / 180, f = [[flow(w, [0, 0, -1]), Math.cos(al), [0, 0, -1]], [flow(w, [0, 1, 0]), Math.sin(al), [0, 1, 0]], [flow(w, [0, 0, 0], sw.sheets), Math.sin(al)]];
            console.log(JSON.stringify({ beside: long(u, b, [0, 2.5, 0]), further: long(u, b, [0, 3, 0]), ahead: long(u, b, [0, 0, 3]), slope: sw.lift / 24, tip: sw.each[11] / sw.each[0], over: long(f, w, [0, .6, .4]), under: long(f, w, [0, -.6, .4]), behind: wind(w, f, [0, 0, -6])[1], beyond: wind(w, f, [7, 0, -4])[1], into: slope(Math.sin(10 * Math.PI / 180), 2), away: slope(-Math.sin(10 * Math.PI / 180), 2) }));
            """);
        if (r == null) return; double V(string k) => (double)r[k]!; _out.WriteLine(r.ToString());
        Assert.Equal(1.256, V("beside"), 0.05); Assert.Equal(1.148, V("further"), 0.05); Assert.Equal(0.704, V("ahead"), 0.07);
        Assert.Equal(4.38, V("slope"), 0.35); Assert.InRange(V("tip"), 0.2, 0.75);
        Assert.True(V("over") > 1.05 && V("under") < 1, "faster over a lifting wing than under it"); Assert.True(V("behind") < Math.Sin(8 * Math.PI / 180) - 0.05, "the air goes down behind it"); Assert.True(V("beyond") > Math.Sin(8 * Math.PI / 180), "and up beyond its tip");
        Assert.Equal(0.252, V("into"), 0.03); Assert.Equal(-0.161, V("away"), 0.03);
    }

    [Fact]
    public async Task TwoPlanesNextToEachOther()
    {
        var a = (await Ask("/api/analyze", new { spec = Templates.All[1].Create() })).body; var b = (await Ask("/api/analyze", new { spec = Templates.All[2].Create() })).body;
        // The page's own code without its window: what it says of the two, and of a plane against itself.
        var file = Path.Combine(TestPaths.RepoRoot, "src", "OpenPlane.App", "wwwroot", "js", "compare", "compare.js"); var text = File.ReadAllText(file);
        int from = text.IndexOf("const clamp", StringComparison.Ordinal), to = text.IndexOf("/** @param o", StringComparison.Ordinal); Assert.True(from > 0 && to > from);
        var r = PreviewParityTests.RunNode(_out, _dir, $"const {{ written }} = await import({Page("builder", "numbers.js")});\n{text[from..to].Replace("export ", "")}\nconst t = sideBySide(a, b), same = sideBySide(a, a); console.log(JSON.stringify({{ t, same }}));", ("a", a), ("b", b));
        if (r == null) return; var rows = r["t"]!["groups"]!.SelectMany(g => g["rows"]!).ToList(); foreach (var row in rows) _out.WriteLine($"{row["name"]}: {row["text"]![0]} | {row["text"]![1]} {row["unit"]}, ahead: {row["wins"]}");
        Assert.True(rows.Count >= 14); Assert.Equal(rows.Count(x => x["wins"]!.Type != JTokenType.Null), r["t"]!["ahead"]!.Sum(x => (int)x)); Assert.All(rows, x => Assert.All(x["share"]!, s => Assert.InRange((double)s, 0, 1)));
        Assert.All(new[] { "Length", "Wingspan", "Top speed", "Radar sees it from the front at", "Runway it needs" }, name => Assert.Contains(rows, x => (string)x["name"]! == name));
        Assert.All(r["same"]!["ahead"]!, x => Assert.Equal(0, (int)x));
    }
}
