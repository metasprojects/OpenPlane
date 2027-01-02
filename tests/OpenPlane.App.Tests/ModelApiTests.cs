using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Newtonsoft.Json.Linq;
using OpenPlane.App.Services;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Builder.Models;
using OpenPlane.Core.Design;
using OpenPlane.Core.Preview;
using Xunit;

namespace OpenPlane.App.Tests;

/// <summary>Whole models over the web API: read, look, mend, place, and the full model inside the saved plane.</summary>
public class ModelApiTests : IAsyncLifetime
{
    private readonly string _dir = TestPaths.NewScratch("models");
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

    // ---------------------------------------------------------------- files

    private static byte[] Picture()
    {
        var px = new byte[8 * 8 * 4];
        for (int i = 0; i < px.Length; i += 4) { px[i] = 200; px[i + 1] = (byte)i; px[i + 2] = 30; px[i + 3] = 255; }
        return Png.Encode(8, 8, px);
    }

    /// <summary>A box as OBJ faces (its corners numbered from <paramref name="first"/>), nose along -z; <paramref name="flip"/> turns every face inside out.</summary>
    private static string Box(string name, string material, int first, double x, double y, double z, double w, double h, double l, bool flip = false)
    {
        var s = new StringBuilder($"o {name}\nusemtl {material}\n");
        for (int i = 0; i < 8; i++) s.Append(FormattableString.Invariant($"v {x + ((i & 1) == 0 ? -w : w) / 2} {y + ((i & 2) == 0 ? -h : h) / 2} {z + ((i & 4) == 0 ? -l : l) / 2}\n"));
        foreach (var f in new[] { new[] { 0, 2, 3, 1 }, new[] { 4, 5, 7, 6 }, new[] { 0, 1, 5, 4 }, new[] { 2, 6, 7, 3 }, new[] { 0, 4, 6, 2 }, new[] { 1, 3, 7, 5 } })
        {
            var at = Enumerable.Range(0, 4).Select(k => flip ? 3 - k : k);
            s.Append("f " + string.Join(" ", at.Select(k => $"{first + f[k]}/{k + 1}")) + "\n");
        }
        return s.ToString();
    }

    private static byte[] Jet(bool flippedWing = false, double size = 1) => Encoding.UTF8.GetBytes(
        "mtllib jet.mtl\nvt 0 0\nvt 1 0\nvt 1 1\nvt 0 1\n"
        + Box("Body", "Skin", 1, 0, 0, 0, 1.6 * size, 1.4 * size, 12 * size)
        + Box("Wing", "Grey", 9, 0, 0, 1 * size, 9 * size, 0.2 * size, 2.4 * size, flippedWing)
        + Box("Fin", "Grey", 17, 0, 1.6 * size, 5 * size, 0.2 * size, 2 * size, 1.5 * size));

    private static readonly byte[] Materials = Encoding.UTF8.GetBytes("newmtl Skin\nKd 1 1 1\nmap_Kd textures/skin.png\nnewmtl Grey\nKd 0.4 0.4 0.45\n");

    // ---------------------------------------------------------------- asking

    private async Task<JToken> Send(HttpContent content, string url, HttpStatusCode expect = HttpStatusCode.OK)
    {
        var r = await _http.PostAsync(url, content);
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == expect, $"{url}: {(int)r.StatusCode} {text}");
        return JToken.Parse(text);
    }

    private Task<JToken> Ask(string url, object body, HttpStatusCode expect = HttpStatusCode.OK)
        => Send(new StringContent(Api.ApiJson.Serialize(body), Encoding.UTF8, "application/json"), url, expect);

    private Task<JToken> Read(string name, byte[] bytes, HttpStatusCode expect = HttpStatusCode.OK)
    {
        var c = new ByteArrayContent(bytes);
        c.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        return Send(c, "/api/models/read?name=" + Uri.EscapeDataString(name), expect);
    }

    private Task<JToken> ReadAll(params (string name, byte[] bytes)[] files)
    {
        var form = new MultipartFormDataContent();
        foreach (var (name, bytes) in files) form.Add(new ByteArrayContent(bytes), "files", name);
        return Send(form, "/api/models/read");
    }

    private static List<string> Kinds(JToken r) => r["faults"]!.Select(f => (string)f["kind"]!).ToList();

    // ---------------------------------------------------------------- checks

    [Fact]
    public async Task ReadThenPlaceThreeParts()
    {
        var r = await Read("jet.obj", Jet());
        Assert.Matches("^[0-9a-f]{40}\\.obj$", (string)r["model_id"]!);
        Assert.Equal(new[] { "Body", "Wing", "Fin" }, r["parts"]!.Select(p => (string)p["name"]!));
        Assert.Equal(36, (int)r["triangles"]!);
        Assert.Equal(12, (double)r["size_m"]![2]!, 2);
        Assert.Equal(9, (double)r["size_m"]![0]!, 2);

        var nodes = r["parts"]!.Where(p => (string)p["name"]! != "Fin").Select(p => (int)p["node"]!).ToList();
        var placed = await Ask($"/api/models/{r["model_id"]}/place", new { units = "m", forward = "-z", nodes });
        Assert.Equal(new[] { "Body", "Wing" }, placed["shapes"]!.Select(s => (string)s["name"]!));
        Assert.All(placed["shapes"]!, s => Assert.Equal((string)r["model_id"]!, (string)s["model_ref"]!["file"]!));
        Assert.Equal(24, (int)placed["triangles"]!);

        var one = await Ask($"/api/models/{r["model_id"]}/place", new { units = "m", forward = "-z", join = true });
        Assert.Single(one["shapes"]!);
        Assert.Equal(36, (int)one["triangles"]!);
    }

    [Fact]
    public async Task SeveralFilesTogether()
    {
        // Picked together the browser gives bare names; a folder or a .zip keeps the paths.
        foreach (var skin in new[] { "skin.png", "textures/skin.png" })
            await Check(await ReadAll(("jet.obj", Jet()), ("jet.mtl", Materials), (skin, Picture()), ("readme.txt", new byte[] { 65 })));
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, bytes) in new[] { ("My jet/jet.obj", Jet()), ("My jet/jet.mtl", Materials), ("My jet/textures/skin.png", Picture()) })
            {
                using var to = zip.CreateEntry(name).Open();
                to.Write(bytes);
            }
        await Check(await Read("My jet.zip", ms.ToArray()));

        async Task Check(JToken r)
        {
            Assert.EndsWith(".zip", (string)r["model_id"]!);
            Assert.Equal("jet.obj", (string)r["name"]!);
            Assert.Equal(1, (int)r["pictures"]!);
            Assert.Empty(r["unfit"]!);
            var picture = await _http.GetAsync($"/api/models/{r["model_id"]}/pictures/0");
            Assert.Equal("image/png", picture.Content.Headers.ContentType!.MediaType);
            Assert.Equal(Picture(), await picture.Content.ReadAsByteArrayAsync());
            var placed = await Ask($"/api/models/{r["model_id"]}/place", new { units = "m", forward = "-z" });
            var skin = placed["materials"]!.Single(m => (string)m["name"]! == "Skin");
            Assert.Contains(BuilderJson.Sha1(Picture()) + ".png", skin.ToString());
        }
    }

    [Fact]
    public async Task FixIsOnlyDoneWhenAsked()
    {
        var r = await Read("jet.obj", Jet(flippedWing: true));
        Assert.Contains("flipped", Kinds(r));
        var id = (string)r["model_id"]!;
        var ask = new { units = "m", forward = "-z" };
        double Volume(JToken placed)
        {
            var s = placed["shapes"]!.Single(x => (string)x["name"]! == "Wing").ToObject<ShapeSpec>(Newtonsoft.Json.JsonSerializer.Create(OplanePackage.Json))!;
            var m = ShapeMesh.ToMeshData(s); double v = 0;
            float V(int i, int k) => m.Vertices[m.Triangles[i] * 3 + k];
            for (int t = 0; t + 2 < m.Triangles.Length; t += 3)
                v += V(t, 0) * (V(t + 1, 1) * V(t + 2, 2) - V(t + 1, 2) * V(t + 2, 1)) - V(t, 1) * (V(t + 1, 0) * V(t + 2, 2) - V(t + 1, 2) * V(t + 2, 0)) + V(t, 2) * (V(t + 1, 0) * V(t + 2, 1) - V(t + 1, 1) * V(t + 2, 0));
            return v / 6;
        }
        double asIs = Volume(await Ask($"/api/models/{id}/place", ask)), mended = Volume(await Ask($"/api/models/{id}/place", new { ask.units, ask.forward, fix = new[] { "flipped" } }));
        Assert.Equal(9 * 0.2 * 2.4, Math.Abs(mended), 2);
        Assert.Equal(-mended, asIs, 2);

        Assert.DoesNotContain("flipped", Kinds(await Ask($"/api/models/{id}/look", new { fix = new[] { "flipped" } })));
        Assert.Contains("flipped", Kinds(await Ask($"/api/models/{id}/look", new { units = "m" })));   // (the model itself is as it was)
    }

    [Fact]
    public async Task LookTellsTheSizeForTheChosenUnits()
    {
        var r = await Read("jet.obj", Jet(size: 1000));
        var id = r["model_id"];
        Assert.Equal(12, (double)(await Ask($"/api/models/{id}/look", new { units = "mm" }))["size_m"]![2]!, 2);
        var big = await Ask($"/api/models/{id}/look", new { units = "m" });
        Assert.Contains("pick other units", (string)big["faults"]!.Single(f => (string)f["kind"]! == "size")["text"]!);
        Assert.Equal("mm", (string)r["faults"]!.Single(f => (string)f["kind"]! == "size")["suggest"]!);   // (what automatic took it for)
    }

    [Fact]
    public async Task PreviewIsWholeAndInThePlanesAxes()
    {
        var r = await Read("jet.obj", Jet());
        var bytes = await _http.GetByteArrayAsync($"/api/models/{r["model_id"]}/preview?units=m&forward=-z");
        int head = BitConverter.ToInt32(bytes, 0);
        var j = JObject.Parse(Encoding.UTF8.GetString(bytes, 4, head));
        Assert.Equal(3, j["parts"]!.Count());
        double min = 1e9, max = -1e9; int end = 4 + head;
        foreach (var p in j["parts"]!)
        {
            int at = 4 + head + (int)p["at"]!, corners = (int)p["corners"]!, triangles = (int)p["triangles"]!;
            Assert.Equal(12, triangles);
            Assert.Equal(24, corners);   // (a box's edges are sharp: every face has its own corners)
            Assert.Equal(triangles, p["materials"]!.Sum(m => (int)m[2]!));
            for (int i = 0; i < corners; i++) { double z = BitConverter.ToSingle(bytes, at + i * 32 + 8); min = Math.Min(min, z); max = Math.Max(max, z); }
            for (int i = 0; i < triangles * 3; i++) Assert.InRange(BitConverter.ToInt32(bytes, at + corners * 32 + i * 4), 0, corners - 1);
            end = at + corners * 32 + triangles * 12;
        }
        Assert.Equal(bytes.Length, end);
        Assert.Equal(12, max - min, 3);
    }

    [Fact]
    public async Task TheFullModelStaysWithThePlane()
    {
        var r = await Read("jet.obj", Jet());
        var id = (string)r["model_id"]!;
        var placed = await Ask($"/api/models/{id}/place", new { units = "m", forward = "-z" });
        var spec = Templates.Fighter();
        var js = Newtonsoft.Json.JsonSerializer.Create(OplanePackage.Json);
        spec.Name = "With a model";
        spec.Shapes.AddRange(placed["shapes"]!.Select(s => s.ToObject<ShapeSpec>(js)!));
        spec.Materials.AddRange(placed["materials"]!.Select(m => m.ToObject<MaterialDef>(js)!));
        await Ask("/api/planes", new { spec });
        var file = Directory.GetFiles(Path.Combine(_dir, "planes"), "*.oplane").Single();
        Assert.Equal(Jet(), BuilderPackage.Read(file).Models[id]);

        // Another computer, or an emptied folder: opening the plane brings the model back.
        Directory.Delete(Path.Combine(_dir, "data"), true);
        var store = new ModelStore(Path.Combine(_dir, "data", "again"));
        store.AddAll(BuilderPackage.Read(file).Models);
        Assert.Equal(Jet(), store.Bytes(id));
        Assert.Equal(3, store.Get(id).Scene.Nodes.Count(n => n.Mesh != null));
    }

    [Fact]
    public async Task AChangedFileComesInWithOnePress()
    {
        var js = Newtonsoft.Json.JsonSerializer.Create(OplanePackage.Json);
        var first = await Read("jet.obj", Jet()); var id = (string)first["model_id"]!;
        var placed = await Ask($"/api/models/{id}/place", new { units = "m", forward = "-z" });
        var spec = Templates.Fighter(); spec.Shapes.Clear();
        spec.Shapes.AddRange(placed["shapes"]!.Select(s => s.ToObject<ShapeSpec>(js)!));
        spec.Materials.AddRange(placed["materials"]!.Select(m => m.ToObject<MaterialDef>(js)!));
        Assert.All(spec.Shapes, s => Assert.Equal("jet.obj", s.ModelRef!.Name));

        // The file in its program: the first corner somewhere else, and the last part gone.
        var lines = Encoding.UTF8.GetString(Jet()).Replace("\r", "").Split('\n').ToList();
        int v = lines.FindIndex(l => l.StartsWith("v ")); var p = lines[v].Split(' '); p[2] = "0.9"; lines[v] = string.Join(" ", p);
        var changed = Encoding.UTF8.GetBytes(string.Join("\n", lines.Take(lines.FindLastIndex(l => l.StartsWith("o ") || l.StartsWith("g ")))) + "\n");
        var now = await Read("jet.obj", changed);
        var r = await Ask("/api/builder/refresh-model", new { spec, file = id, model_id = (string)now["model_id"]! });
        Assert.Equal(1, (int)r["changed"]!); Assert.Single(r["removed"]!); Assert.Empty(r["added"]!); Assert.Equal(2, r["shapes"]!.Count());
        Assert.All(r["shapes"]!, s => Assert.Equal((string)now["model_id"]!, (string)s["model_ref"]!["file"]!));
        Assert.Contains("1 part changed, 1 part gone", (string)r["message"]!);

        var lost = await Ask("/api/builder/refresh-model", new { spec, file = new string('0', 40) + ".obj", model_id = (string)now["model_id"]! }, HttpStatusCode.NotFound);
        Assert.Contains("as it came in", (string)lost["error"]!);
    }

    [Fact]
    public async Task BlendersFolderGoesBothWays()
    {
        string to = Path.Combine(_dir, "data", "Blender", "To OpenPlane"), from = Path.Combine(_dir, "data", "Blender", "From OpenPlane");
        async Task<JToken> List() => JToken.Parse(await _http.GetStringAsync("/api/blender"))["files"]!;
        Assert.Empty(await List());                                                              // (nobody has the add-on: no folder, no fuss)

        Directory.CreateDirectory(to);
        File.WriteAllBytes(Path.Combine(to, "My jet.glb"), new byte[] { 1, 2, 3 }); File.WriteAllBytes(Path.Combine(to, ".sending-7.glb"), new byte[] { 1 }); File.WriteAllText(Path.Combine(to, "notes.txt"), "x");
        File.WriteAllBytes(Path.Combine(to, "older.glb"), new byte[] { 9 }); File.SetLastWriteTimeUtc(Path.Combine(to, "older.glb"), DateTime.UtcNow.AddHours(-2));
        var sent = await List();
        Assert.Equal(new[] { "My jet.glb", "older.glb" }, sent.Select(f => (string)f["name"]!)); Assert.Equal(3, (int)sent[0]!["size"]!); Assert.True((long)sent[0]!["modified"]! > (long)sent[1]!["modified"]!);
        Assert.Equal(new byte[] { 1, 2, 3 }, await _http.GetByteArrayAsync("/api/blender/file?name=My%20jet.glb"));
        foreach (var bad in new[] { ".sending-7.glb", "notes.txt", "gone.glb", "../From OpenPlane/x.glb", "..%5C..%5Csettings.json", "" })
            Assert.Equal(HttpStatusCode.NotFound, (await _http.GetAsync("/api/blender/file?name=" + bad)).StatusCode);

        // The other way: one file for each plane, written over when it is sent again.
        var spec = Templates.Fighter(); spec.Name = "Sent away"; var saved = await Ask("/api/planes", new { spec }); var id = (string)saved["plane"]!["id"]!;
        for (int i = 0; i < 2; i++) await Ask($"/api/planes/{id}/model", new { to = "blender" });
        Assert.Equal(new[] { "Sent away.glb" }, Directory.GetFiles(from).Select(Path.GetFileName)); Assert.NotEmpty(ModelReader.Read(File.ReadAllBytes(Path.Combine(from, "Sent away.glb")), "Sent away.glb").Nodes);
    }

    [Fact]
    public async Task UnknownModelSaysSo()
    {
        foreach (var id in new[] { new string('0', 40) + ".glb", "nonsense" })
            Assert.Contains("Pick its file again", (string)(await Ask($"/api/models/{id}/place", new { units = "m" }, HttpStatusCode.NotFound))["error"]!);
        Assert.Contains("empty", (string)(await Read("jet.glb", Array.Empty<byte>(), HttpStatusCode.BadRequest))["error"]!);
        await Read("jet.glb", Encoding.ASCII.GetBytes("glTF but not really"), HttpStatusCode.BadRequest);
        await Read("jet.fbx", new byte[] { 1, 2, 3, 4, 5 }, HttpStatusCode.BadRequest);
    }

    [Fact]
    public void TooBigSaysHowBig()
    {
        var store = new ModelStore(Path.Combine(_dir, "big"));
        var e = Assert.Throws<UserFacingException>(() => store.Add(new[] { ("jet.glb", new byte[ModelStore.MaxBytes + 1]) }));
        Assert.Contains("128 MB", e.Message);
        Assert.False(Directory.Exists(Path.Combine(_dir, "big")));
    }
}
