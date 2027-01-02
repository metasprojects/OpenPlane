using System.Net;
using System.Text;
using Newtonsoft.Json.Linq;
using OpenPlane.App.Services;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Builder.Models;
using Xunit;

namespace OpenPlane.App.Tests;

/// <summary>"Use in other programs": the files it writes, over the web API.</summary>
public class ModelOutTests : IAsyncLifetime
{
    private readonly string _dir = TestPaths.NewScratch("modelout");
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
    public async Task APlaneIsSavedAsAModelAndAsAPackForGameEngines()
    {
        await Ask("/api/planes/starters", new { });
        var plane = ((JArray)JToken.Parse(await _http.GetStringAsync("/api/planes"))["planes"]!).First(p => (string?)p["name"] != null);
        var id = (string)plane["id"]!;

        var one = await Ask($"/api/planes/{id}/model", new { to = "downloads", kind = "glb" });
        var file = (string)one["path"]!;
        Assert.StartsWith(Path.Combine(_dir, "downloads"), file); Assert.EndsWith(".glb", file);
        var scene = GltfReader.Read(File.ReadAllBytes(file));
        Assert.Equal("+z", scene.Forward); Assert.Equal((string?)plane["name"], scene.Nodes[0].Name); Assert.Contains(scene.Clips, c => c.Name == "Roll"); Assert.NotEmpty(scene.Materials);
        // A second one doesn't write over the first.
        Assert.NotEqual(file, (string?)(await Ask($"/api/planes/{id}/model", new { to = "downloads", kind = "glb" }))["path"]);

        var pack = await Ask($"/api/planes/{id}/model", new { to = "folder", folder = Path.Combine(_dir, "mine"), kind = "engine" });
        var files = Directory.GetFiles((string)pack["path"]!);
        Assert.Equal(5, files.Length); Assert.Contains(files, f => f.EndsWith("Read me.txt"));
        var sizes = pack["files"]!.Select(f => (int)f["triangles"]!).ToArray();
        Assert.True(sizes[1] < sizes[0] && sizes[2] < sizes[1] && sizes[3] < 2000, string.Join(" ", sizes));

        // For FlightGear: a folder to add in its launcher, with the plane's own folder in it.
        var fly = await Ask($"/api/planes/{id}/model", new { to = "folder", folder = Path.Combine(_dir, "mine"), kind = "flightgear" });
        var hangar = (string)fly["path"]!; var inside = Path.Combine(hangar, (string)fly["files"]![0]!["name"]!); var set = Assert.Single(Directory.GetFiles(inside, "*-set.xml"));
        Assert.Contains((string)plane["name"]!, File.ReadAllText(set)); Assert.True(File.Exists(Path.Combine(hangar, "Read me.txt")));
        Assert.NotEmpty(Directory.GetFiles(Path.Combine(inside, "Models"), "*.ac")); Assert.NotEmpty(Directory.GetFiles(Path.Combine(inside, "Engines"), "*.xml"));

        await Ask($"/api/planes/{id}/model", new { to = "downloads", kind = "teapot" }, HttpStatusCode.BadRequest);
        await Ask($"/api/planes/{id}/model", new { to = "folder", kind = "glb" }, HttpStatusCode.BadRequest);
    }
}
