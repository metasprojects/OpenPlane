using Microsoft.AspNetCore.Http.Features;
using OpenPlane.App.Services;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Builder.Models;
using OpenPlane.Core.Design;

namespace OpenPlane.App.Api;

/// <summary>Whole 3D models: read one, look at it, mend it, and bring the chosen parts in as shapes with their materials and pictures.</summary>
public static class ModelEndpoints
{
    public static void Map(WebApplication app, OpenPlaneServices s)
    {
        // The body is the model file (?name= its name), or a form with several files: the model and what lies beside it.
        app.MapPost("/api/models/read", async (HttpRequest req) =>
        {
            var files = new List<(string, byte[])>();
            if (req.HasFormContentType)
            {
                if (req.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size) size.MaxRequestBodySize = ModelStore.MaxBytes + (1 << 20);
                if (req.ContentLength > ModelStore.MaxBytes + (1 << 20)) throw ModelStore.TooBig(req.ContentLength.Value);
                var form = await req.ReadFormAsync(new FormOptions { MultipartBodyLengthLimit = ModelStore.MaxBytes, ValueCountLimit = 4096 });
                foreach (var f in form.Files)
                {
                    using var ms = new MemoryStream();
                    await f.CopyToAsync(ms);
                    files.Add((NeighbourFiles.Plain(f.FileName) ?? "file", ms.ToArray()));
                }
                files = files.GroupBy(f => f.Item1, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
            }
            else
            {
                using var ms = await ApiJson.ReadBody(req, ModelStore.MaxBytes, () => ModelStore.TooBig(req.ContentLength ?? ModelStore.MaxBytes + 1));
                files.Add((Path.GetFileName(req.Query["name"].ToString()), ms.ToArray()));
            }
            var open = await Task.Run(() => s.Models.Add(files));
            return ApiJson.Ok(await Task.Run(() => Facts(open, new LookRequest())));
        });

        // What the chosen units, up and nose come to, and what is left to mend.
        app.MapPost("/api/models/{id}/look", async (string id, HttpRequest req) =>
        {
            var body = await ApiJson.Body<LookRequest>(req);
            return ApiJson.Ok(await Task.Run(() => Facts(s.Models.Get(id), body)));
        });

        app.MapGet("/api/models/{id}/preview", async (string id, HttpRequest req) =>
        {
            string Q(string k) => req.Query[k].ToString() is { Length: > 0 } v ? v : "auto";
            var ask = new LookRequest { Units = Q("units"), Up = Q("up"), Forward = Q("forward"), Fix = req.Query["fix"].ToString().Split(',', StringSplitOptions.RemoveEmptyEntries).ToList() };
            return Results.File(await Task.Run(() => ModelPreview.Pack(Scene(s.Models.Get(id), ask.Fix), ask.Options())), "application/octet-stream");
        });

        app.MapGet("/api/models/{id}/pictures/{at:int}", (string id, int at) =>
        {
            var images = s.Models.Get(id).Scene.Images;
            if (at < 0 || at >= images.Count || images[at].Bytes.Length == 0) return ApiJson.Error("That picture isn't in the model.", 404);
            return Results.File(images[at].Bytes, ReferenceStore.Extension(images[at].Bytes) is string ext ? ReferenceStore.ContentType("x." + ext) : "application/octet-stream");
        });

        // The page made a picture fit for the game (smaller, or a PNG or JPEG out of another kind).
        app.MapPost("/api/models/{id}/pictures/{at:int}", async (string id, int at, HttpRequest req) =>
        {
            var open = s.Models.Get(id);
            if (at < 0 || at >= open.Scene.Images.Count) return ApiJson.Error("That picture isn't in the model.", 404);
            using var ms = await ApiJson.ReadBody(req, Decals.MaxImageBytes, () => new UserFacingException($"That picture is over {Decals.MaxImageBytes / 1024 / 1024} MB."));
            var bytes = ms.ToArray();
            if (Decals.Kind(bytes) == null) throw new UserFacingException("A model's pictures can be PNG or JPEG files.");
            open.Scene.Images[at].Bytes = bytes;
            return ApiJson.Ok(new { unfit = ModelPlace.Unfit(open.Scene) });
        });

        app.MapPost("/api/models/{id}/place", async (string id, HttpRequest req) =>
        {
            var body = await ApiJson.Body<PlaceRequest>(req);
            var placed = await Task.Run(() => { var open = s.Models.Get(id); return ModelPlace.Place(Scene(open, body.Fix), body.Nodes, body.Options(), body.Join, open.Id, Math.Max(0, body.Triangles ?? 0), OwnName(open), body.Fix); });
            foreach (var (name, bytes) in placed.Images) s.References.Add(bytes);
            return ApiJson.Ok(new { shapes = placed.Shapes, materials = placed.Materials, notes = placed.Notes, triangles = placed.Triangles });
        });

        // A model that was changed in its own program: what changes in the plane, with everything the player did here kept.
        app.MapPost("/api/builder/refresh-model", async (HttpRequest req) =>
        {
            var body = await ApiJson.Body<RefreshRequest>(req);
            var r = await Task.Run(() =>
            {
                ModelStore.Open was;
                try { was = s.Models.Get(body.File); } catch (UserFacingException) { throw new UserFacingException("The model as it came in isn't kept here any more, so OpenPlane can't tell what changed. Bring the file in as a new model instead.", 404); }
                var now = s.Models.Get(body.ModelId); return ModelRefresh.Run(body.Spec, was.Id, was.Scene, now.Scene, now.Id, OwnName(now));
            });
            foreach (var (_, bytes) in r.Images) s.References.Add(bytes);
            return ApiJson.Ok(new { shapes = r.Shapes, added = r.New, removed = r.Removed, materials = r.Materials, new_materials = r.NewMaterials, refit = r.Refit, notes = r.Notes, message = r.Message, changed = r.Changed });
        });
    }

    /// <summary>The file's own name, when it is known (a model fetched back from the store only has its number).</summary>
    private static string? OwnName(ModelStore.Open open) => open.Name.Length is > 0 and <= 120 && !BuilderPackage.IsModelName(open.Name) ? open.Name : null;

    private static ModelScene Scene(ModelStore.Open open, List<string>? fix) => fix is { Count: > 0 } ? ModelCheck.Fix(open.Scene, fix) : open.Scene;

    private static object Facts(ModelStore.Open open, LookRequest ask)
    {
        var scene = Scene(open, ask.Fix); var o = ask.Options();
        var axes = ModelAxes.For(scene, o);
        var known = new Dictionary<int, string?>();
        string? Moves(int node)
        {
            for (int guard = 0; node >= 0 && guard < 128; node = scene.Nodes[node].Parent, guard++)
            {
                if (!known.TryGetValue(node, out var by)) { var (motion, why) = ClipToMotion.From(scene, node, axes.Matrix); known[node] = by = why == ClipToMotion.PickOne ? "pick" : motion?.Driver; }
                if (by != null) return by;
            }
            return null;
        }
        var parts = Enumerable.Range(0, scene.Nodes.Count).Where(n => scene.Nodes[n].Mesh is { Faces.Count: > 0 }).Select(n =>
        {
            var node = scene.Nodes[n]; var used = node.Mesh!.FaceMaterials.Where(m => m >= 0 && m < scene.Materials.Count).GroupBy(m => m).OrderByDescending(g => g.Count()).Select(g => scene.Materials[g.Key].Name).FirstOrDefault();
            return new { node = n, name = node.Name.Trim().Length > 0 ? node.Name.Trim() : "Part " + (n + 1), parent = node.Parent >= 0 ? scene.Nodes[node.Parent].Name : null, triangles = ShapeMesh.TriangleCount(node.Mesh.Faces), material = used, moves = Moves(n) };
        }).ToList();
        var pictures = scene.Materials.SelectMany(m => new[] { m.ColorImage, m.NormalImage, m.MetalRoughImage, m.GlowImage }).Where(i => i >= 0 && i < scene.Images.Count).Distinct().Count();
        return new
        {
            model_id = open.Id, name = open.Name, parts, triangles = parts.Sum(p => (long)p.triangles), faults = ModelCheck.Look(scene, o), notes = scene.Notes,
            up = axes.Up, forward = axes.Forward, looks = axes.Looks, metres = axes.Scale, size_m = ModelPlace.Size(scene, axes), pictures, unfit = ModelPlace.Unfit(scene),
        };
    }

    public class LookRequest
    {
        public string? Units { get; set; }
        public string? Up { get; set; }
        public string? Forward { get; set; }
        /// <summary>The kinds of faults to mend.</summary>
        public List<string>? Fix { get; set; }
        public ImportOptions Options() => new() { Units = Units ?? "auto", Up = Up ?? "auto", Forward = Forward ?? "auto" };
    }

    public sealed class RefreshRequest
    {
        public PlaneSpec Spec { get; set; } = new();
        /// <summary>The model the plane's parts came from (<see cref="ModelRef.File"/>), and the one read now.</summary>
        public string File { get; set; } = "";
        public string ModelId { get; set; } = "";
    }

    public sealed class PlaceRequest : LookRequest
    {
        public List<int>? Nodes { get; set; }
        public bool Join { get; set; }
        /// <summary>About how many triangles to bring in at most; 0 or nothing for all of them.</summary>
        public int? Triangles { get; set; }
    }
}
