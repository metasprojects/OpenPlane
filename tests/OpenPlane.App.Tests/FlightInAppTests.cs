using System.Net;
using System.Text;
using Newtonsoft.Json.Linq;
using OpenPlane.App.Services;
using OpenPlane.Core.Builder;
using Xunit;
using Xunit.Abstractions;

namespace OpenPlane.App.Tests;

/// <summary>What the app hands to the flight inside it (js/flight/sim.js).</summary>
public class FlightInAppTests : IAsyncLifetime
{
    private readonly ITestOutputHelper _out;
    public FlightInAppTests(ITestOutputHelper o) { _out = o; }

    private readonly string _dir = TestPaths.NewScratch("fly");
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

    [Fact]
    public async Task EveryStarterCanFlyHere()
    {
        foreach (var t in Templates.All)
        {
            var spec = t.Create(); var (code, n) = await Ask("/api/flight", new { spec });
            if (spec.Wings.Count == 0) { Assert.Equal(HttpStatusCode.BadRequest, code); Assert.Contains("no wings", (string)n["error"]!); continue; }   // the empty one says so
            Assert.True(code == HttpStatusCode.OK, $"{t.Id}: {n}");
            double area = (double)n["area"]!, mass = (double)n["empty_kg"]! + (double)n["fuel_kg"]!, stall = Math.Sqrt(2 * mass * 9.80665 / (1.225 * area * (double)n["most_lift"]!));
            double thrust = n["engines"]!.Sum(e => (double)e["dry"]![0]![0]!);
            _out.WriteLine($"{t.Id}: {mass:0} kg, {area:0.0} m2, stalls at {stall:0} m/s, pull {thrust / mass / 9.80665:0.00} of its weight, {n["wheels"]!.Count()} wheels, {n["g_most"]} g");
            Assert.InRange(stall, 10, 110); Assert.True(thrust > 0.05 * mass * 9.8, t.Id); Assert.True(n["wheels"]!.Count() >= 3, t.Id);
            Assert.True(n["inertia"]!.All(i => (double)i > 0)); Assert.True((double)n["pitch_power"]! > 0 && (double)n["roll_power"]! > 0 && (double)n["yaw_power"]! > 0, t.Id);
            Assert.True(n["lift"]!.Zip(n["lift"]!.Skip(1), (a, b) => (double)b[0]! > (double)a[0]!).All(up => up), "the lift curve goes from left to right");
            foreach (var e in n["engines"]!)
            {
                Assert.Equal(e["machs"]!.Count(), e["dry"]!.Count()); Assert.All(e["dry"]!, row => Assert.Equal(n["heights"]!.Count(), row.Count()));
                Assert.All(e["dry_fuel"]!.SelectMany(r => r), v => Assert.InRange((double)v, 0, 1000));
            }
            // The wheels carry it: the springs hold its weight a hand's width down.
            Assert.InRange(n["wheels"]!.Sum(w => (double)w["spring"]!) * 0.1, 0.4 * mass * 9.8, 8 * mass * 9.8);
        }
    }

    [Fact]
    public async Task APlaneThatCannotFlySaysWhy()
    {
        var spec = Templates.All[0].Create(); spec.Wings.Clear();
        var (code, said) = await Ask("/api/flight", new { spec });
        Assert.Equal(HttpStatusCode.BadRequest, code); Assert.Contains("no wings", said.ToString());
    }
}
