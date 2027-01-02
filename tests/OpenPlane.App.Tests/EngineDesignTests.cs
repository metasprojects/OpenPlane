using System.Net;
using System.Text;
using Newtonsoft.Json.Linq;
using OpenPlane.App.Services;
using Xunit;
using Xunit.Abstractions;

namespace OpenPlane.App.Tests;

/// <summary>The engine builder over the web API.</summary>
public class EngineDesignTests : IAsyncLifetime
{
    private readonly ITestOutputHelper _out;
    public EngineDesignTests(ITestOutputHelper o) { _out = o; }

    private readonly string _dir = TestPaths.NewScratch("engines");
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
        return text.Length == 0 ? new JObject() : JToken.Parse(text);
    }

    [Fact]
    public async Task AnEngineIsAskedForChangedAndRun()
    {
        var made = await Ask("/api/engines/design", new { ask = new { use = "fighter", fan_m = 0.74, far = 0.3, afterburner = true, nozzle = "round", year = 1995 } });
        var n = made["numbers"]!;
        Assert.InRange((double)n["fan_m"]!, 0.73, 0.75);
        Assert.InRange((double)n["thrust_kn"]!, 50, 80); Assert.InRange((double)n["afterburner_kn"]!, 80, 120); Assert.InRange((double)n["weight_kg"]!, 800, 1400);
        Assert.Equal(new[] { "fan", "compressor", "burner", "turbine", "afterburner", "nozzle" }, made["sections"]!.Select(x => (string)x["id"]!));
        // The same design comes back the same, and a change shows.
        var design = (JObject)made["design"]!;
        var again = await Ask("/api/engines/design", new { design });
        Assert.Equal(n.ToString(), again["numbers"]!.ToString());
        design["compressor_stages"] = (int)made["made"]!["compressor_stages"]! + 1;
        var more = await Ask("/api/engines/design", new { design });
        Assert.True((double)more["numbers"]!["weight_kg"]! > (double)n["weight_kg"]!);
        // On the test stand.
        var run = await Ask("/api/engines/run", new { design, mach = 1.6, height_m = 11000, throttle = 1, afterburner = true });
        Assert.True((bool)run["now"]!["afterburner"]!);
        Assert.Equal((double)more["numbers"]!["fast_kn"]!, (double)run["now"]!["thrust_kn"]!, 3);
        Assert.Equal(11, run["throttle"]!.Count()); Assert.All(run["lines"]!, l => Assert.Equal(run["speeds"]!.Count(), l["thrust_kn"]!.Count()));
        await Ask("/api/engines/design", new { }, HttpStatusCode.BadRequest);
        _out.WriteLine(made.ToString(Newtonsoft.Json.Formatting.None));
    }

    /// <summary>Ramjets and rockets: the easy questions give the thrust asked for, a ramjet gives nothing standing still, a rocket more up high, and both are kept.</summary>
    [Fact]
    public async Task RamjetsAndRocketsComeFromTheirQuestionsRunAndAreKept()
    {
        var ram = await Ask("/api/engines/fast", new { ram_ask = new { thrust_kn = 40, best_mach = 2.5, year = 1960 }, mach = 0.0, height_m = 0 });
        Assert.InRange((double)ram["numbers"]!["thrust_kn"]!, 39.5, 40.5); Assert.Equal(0, (double)ram["now"]!["thrust_kn"]!); Assert.All(ram["lines"]!, l => Assert.Equal(ram["speeds"]!.Count(), l["thrust_kn"]!.Count()));
        var rocket = await Ask("/api/engines/fast", new { rocket_ask = new { thrust_kn = 15, high = 0.3, year = 1957 }, height_m = 20000 });
        Assert.InRange((double)rocket["numbers"]!["thrust_kn"]!, 14.8, 15.2); Assert.True((double)rocket["now"]!["thrust_kn"]! > 15.5); Assert.Equal(rocket["heights"]!.Count(), rocket["thrust_kn"]!.Count());
        var kept = await Ask("/api/engines/saved", new { name = "Sky pipe", ram_design = ram["ram_design"] }); Assert.InRange((double)kept["engine"]!["thrust_kn"]!, 39.5, 40.5);
        await Ask("/api/engines/saved", new { name = "Candle", rocket_design = rocket["rocket_design"] });
        var all = JToken.Parse(await _http.GetStringAsync("/api/engines/saved")); Assert.Equal(new[] { "Candle", "Sky pipe" }, all["mine"]!.Select(x => (string)x["name"]!));
        Assert.Equal(3, all["ready"]!.Count(x => x["ram_design"] != null)); Assert.Equal(3, all["ready"]!.Count(x => x["rocket_design"] != null));
        // In the plane it is drawn as a rocket, in one piece.
        var look = await Ask("/api/engines/look", new { engine = new { type = "jet", variant = "rocket", rocket_design = rocket["rocket_design"] } }); Assert.Single(look["parts"]!);
        await Ask("/api/engines/fast", new { }, HttpStatusCode.BadRequest);
        _out.WriteLine(ram["numbers"]!.ToString(Newtonsoft.Json.Formatting.None) + rocket["numbers"]!.ToString(Newtonsoft.Json.Formatting.None));
    }

    /// <summary>A propeller engine from the easy questions, and on the test stand: its power by height peaks where its blower gives up, and its pull falls with speed.</summary>
    [Fact]
    public async Task PropellerEnginesComeFromTheirQuestionsAndRun()
    {
        var made = await Ask("/api/engines/prop", new { ask = new { kind = "piston", use = "fighter", power_kw = 1100, high = 0.7, year = 1943 } }); var n = made["numbers"]!;
        Assert.InRange((double)n["power_kw"]!, 1060, 1140); Assert.True((double)n["high_kw"]! > 700 && (double)n["weight_kg"]! > 400 && (double)n["best_at_m"]! >= 0); Assert.True(made["jet"] is null || made["jet"]!.Type == JTokenType.Null);
        var run = await Ask("/api/engines/prop/run", new { design = made["design"], height_m = 7000, speed_ms = 150, throttle = 0.5 });
        Assert.Equal(run["heights"]!.Count(), run["power_kw"]!.Count()); Assert.Equal(4, run["lines"]!.Count()); Assert.All(run["lines"]!, l => Assert.Equal(run["speeds"]!.Count(), l["thrust_kn"]!.Count()));
        Assert.True((double)run["now"]!["thrust_kn"]! > 1 && (double)run["now"]!["good"]! > 0.6); var ground = run["lines"]![0]!["thrust_kn"]!; Assert.True((double)ground.First!  > 2 * (double)ground.Last!);
        var turbo = await Ask("/api/engines/prop", new { ask = new { kind = "turboprop", use = "trainer", power_kw = 820, high = 0.4, year = 1990 } });
        Assert.True(turbo["jet"]!["sections"]!.Count() >= 4); Assert.InRange((double)turbo["numbers"]!["power_kw"]!, 780, 860);
        await Ask("/api/engines/prop", new { }, HttpStatusCode.BadRequest);
        _out.WriteLine(made.ToString(Newtonsoft.Json.Formatting.None));
    }

    /// <summary>My engines: kept, brought up to date under the same id, never two of one name, and gone when removed.</summary>
    [Fact]
    public async Task EnginesAreKeptForOtherPlanes()
    {
        async Task<JToken> List() => JToken.Parse(await _http.GetStringAsync("/api/engines/saved"));
        var first = await List(); Assert.Empty(first["mine"]!); Assert.True(first["ready"]!.Count() >= 8);
        // Every ready-made engine runs within its limits, and its easy answers give the design beside them.
        foreach (var e in first["ready"]!.Where(x => x["design"] != null))
        {
            Assert.True((double)e["thrust_kn"]! > 0.5, (string)e["name"]!);
            var made = await Ask("/api/engines/design", new { ask = e["ask"] });
            Assert.Equal((double)e["thrust_kn"]!, (double)made["numbers"]!["thrust_kn"]!, 3); Assert.False((bool)made["ground"]!["too_hot"]!, (string)e["name"]!);
            _out.WriteLine($"{e["name"]}: {e["thrust_kn"]} / {e["afterburner_kn"]} kN, {e["weight_kg"]} kg, {e["width_m"]} m");
        }
        foreach (var e in first["ready"]!.Where(x => x["prop_design"] != null))
        {
            var made = await Ask("/api/engines/prop", new { ask = e["prop_ask"] });
            Assert.Equal((double)e["power_kw"]!, (double)made["numbers"]!["power_kw"]!, 0); Assert.InRange((double)e["power_kw"]! / (double)e["prop_ask"]!["power_kw"]!, 0.95, 1.05);
            _out.WriteLine($"{e["name"]}: {e["power_kw"]} kW, {e["high_kw"]} at 7 km, {e["weight_kg"]} kg, {e["width_m"]} m");
        }
        var take = first["ready"]![0]!;
        var kept = (await Ask("/api/engines/saved", new { name = "  My   engine ", design = take["design"], ask = take["ask"] }))["engine"]!;
        Assert.Equal("My engine", (string)kept["name"]!); Assert.Equal(take["design"]!.ToString(), kept["design"]!.ToString());
        var second = (await Ask("/api/engines/saved", new { name = "my engine", design = take["design"] }))["engine"]!;
        Assert.Equal("my engine 2", (string)second["name"]!);
        var design = (JObject)take["design"]!.DeepClone(); design["airflow_kg_s"] = 2 * (double)design["airflow_kg_s"]!;
        var newer = (await Ask("/api/engines/saved", new { id = (string)kept["id"]!, name = "My engine", design }))["engine"]!;
        Assert.Equal((string)kept["id"]!, (string)newer["id"]!); Assert.True((double)newer["thrust_kn"]! > 1.8 * (double)kept["thrust_kn"]!);
        Assert.Equal(2, (await List())["mine"]!.Count());
        Assert.Equal(HttpStatusCode.OK, (await _http.DeleteAsync($"/api/engines/saved/{(string)kept["id"]!}")).StatusCode);
        Assert.Equal("my engine 2", (string)Assert.Single((await List())["mine"]!)["name"]!);
        // An engine with a propeller is kept beside the jets.
        var star = first["ready"]!.First(x => (string?)x["id"] == "prop-star18"); var prop = (await Ask("/api/engines/saved", new { name = "Star", prop_design = star["prop_design"], prop_ask = star["prop_ask"] }))["engine"]!;
        Assert.Equal(star["prop_design"]!.ToString(), prop["prop_design"]!.ToString()); Assert.Null(prop["design"]); Assert.Equal((double)star["power_kw"]!, (double)prop["power_kw"]!, 0); Assert.Equal(2, (await List())["mine"]!.Count());
        await Ask("/api/engines/saved", new { name = "Empty" }, HttpStatusCode.BadRequest); await Ask("/api/engines/saved", new { name = " ", design }, HttpStatusCode.BadRequest);
        Assert.Equal(HttpStatusCode.NotFound, (await _http.DeleteAsync("/api/engines/saved/..%2F..%2Fsettings")).StatusCode);
    }
}
