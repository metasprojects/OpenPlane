using OpenPlane.Core.Skin;
using System.Collections.Concurrent;
using System.IO.Compression;
using OpenPlane.App.Services;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Builder.Models;
using OpenPlane.Core.Design;
using OpenPlane.Core.Flyout;
using OpenPlane.Core.Physics;
using OpenPlane.Core.Preview;

namespace OpenPlane.App.Api;

/// <summary>The JSON API the page uses. Every error comes back as { "error": "plain message" }.</summary>
public static class Endpoints
{
    private static readonly ConcurrentDictionary<string, byte[]> TemplateThumbs = new();
    /// <summary>Files this run of the app exported, so "Show in folder" also works for a folder the player chose.</summary>
    private static readonly ConcurrentDictionary<string, bool> Exported = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Links the app may open in the system browser (About page).</summary>
    private static readonly string[] AllowedLinks =
    {
        "https://github.com/nikkorap/NOBlueprinter-Releases", "https://github.com/BepInEx/BepInEx", "https://threejs.org/",
        "https://github.com/tryphotino/photino.NET", "https://store.steampowered.com/app/2168680/", "https://github.com/Combat787/NOMM",
        "https://github.com/metasprojects/OpenPlane",
    };

    public static void Map(WebApplication app, OpenPlaneServices s)
    {
        // ------------------------------------------------------------ status and settings
        app.MapGet("/api/status", () => ApiJson.Ok(Status(s)));

        app.MapGet("/api/settings", () => ApiJson.Ok(SettingsView(s)));

        app.MapPut("/api/settings", async (HttpRequest req) =>
        {
            var body = await ApiJson.Body<AppSettings>(req);
            string? Clean(string? p) => string.IsNullOrWhiteSpace(p) ? null : Path.GetFullPath(Environment.ExpandEnvironmentVariables(p.Trim().Trim('"')));
            var game = Clean(body.GameDir);
            if (game != null && !Directory.Exists(game)) throw new UserFacingException($"The folder \"{game}\" doesn't exist. Check the game folder path.");
            if (game != null && !SteamLocator.IsNuclearOptionFolder(game))
                throw new UserFacingException($"\"{game}\" doesn't look like Nuclear Option's folder: it should contain NuclearOption.exe and NuclearOption_Data.");
            var planes = Clean(body.PlanesDir);
            if (planes != null)
            {
                try { Directory.CreateDirectory(planes); }
                catch (Exception e) { throw new UserFacingException($"OpenPlane can't use \"{planes}\" as the planes folder: {e.Message}"); }
            }
            var theme = body.Theme is "light" or "system" ? body.Theme : "dark";
            var testFlyStart = body.TestFlyStart == "hangar" ? "hangar" : "air";
            s.Settings.Update(cur =>
            {
                cur.GameDir = game; cur.PlanesDir = planes; cur.Theme = theme; cur.TestFlyStart = testFlyStart; cur.CheckForUpdates = body.CheckForUpdates; cur.GettingStartedHidden = body.GettingStartedHidden;
                cur.YourName = string.IsNullOrWhiteSpace(body.YourName) ? null : body.YourName.Trim();
                cur.FlyoutDirs = (body.FlyoutDirs ?? new List<string>()).Select(Clean).Where(p => p != null).Distinct(StringComparer.OrdinalIgnoreCase).ToList()!;
                cur.HiddenFlyoutDirs = body.HiddenFlyoutDirs ?? new List<string>();
            });
            s.Paths.Refresh();
            // A planes folder the player chose is written into the mod's config, so the game loads it too.
            var note = s.Installer.SyncPlanesFolder();
            return ApiJson.Ok(SettingsView(s, note));
        });

        // The builder's keys (Settings, Builder keys). Saved on their own, so the other Settings saves never touch them.
        app.MapPut("/api/settings/keys", async (HttpRequest req) =>
        {
            var body = await ApiJson.Body<KeysRequest>(req);
            var keys = AppSettings.CleanBuilderKeys(body.Keys);
            s.Settings.Update(cur => cur.BuilderKeys = keys);
            return ApiJson.Ok(new { keys });
        });

        app.MapPost("/api/settings/detect", () =>
        {
            s.Paths.Refresh();
            var found = s.Steam.FindApp(SteamLocator.NuclearOptionAppId);
            return ApiJson.Ok(new
            {
                game_dir = found?.InstallPath,
                planes_dir = s.Paths.DefaultPlanesDir(),
                flyout_dirs = s.Paths.DefaultFlyoutDirs(),
                steam_roots = s.Steam.SteamRoots(),
                message = found != null ? "Found Nuclear Option through Steam." : "Steam doesn't list Nuclear Option on this computer. Choose its folder yourself.",
            });
        });

        // ------------------------------------------------------------ Flyout craft
        app.MapGet("/api/flyout", () =>
        {
            var crafts = s.Flyout.Scan();
            var converted = s.Planes.List().Where(p => p.Origin?.Source == "flyout" && p.Origin.CraftName != null)
                .GroupBy(p => p.Origin!.CraftName!).ToDictionary(g => g.Key, g => g.First());
            return ApiJson.Ok(new
            {
                folders = s.Paths.FlyoutFolders(),
                craft = crafts.Select(c => new
                {
                    id = c.Id, name = c.Name, folder = c.Folder, version = c.Version, modified = c.Modified, source = c.Source,
                    helicopter = c.Helicopter, uses_mod_parts = c.UsesModParts,
                    converted_plane_id = converted.TryGetValue(c.Name, out var p) ? p.Id : null,
                }),
            });
        });

        app.MapGet("/api/flyout/{id}/thumb", async (string id) =>
        {
            var craft = s.Flyout.Find(id) ?? throw new UserFacingException("That Flyout craft wasn't found.", 404);
            try { return Results.File(await s.Flyout.Thumbnail(craft), "image/png"); }
            catch (Exception) { return Results.NotFound(); }
        });

        app.MapPost("/api/flyout/folders", async (HttpRequest req) =>
        {
            var body = await ApiJson.Body<PathRequest>(req);
            var path = body.Path?.Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(path)) throw new UserFacingException("Type or choose a folder first.");
            path = Path.GetFullPath(Environment.ExpandEnvironmentVariables(path));
            if (!Directory.Exists(path)) throw new UserFacingException($"The folder \"{path}\" doesn't exist.");
            s.Settings.Update(cur =>
            {
                if (!cur.FlyoutDirs.Contains(path, StringComparer.OrdinalIgnoreCase)) cur.FlyoutDirs.Add(path);
                cur.HiddenFlyoutDirs.RemoveAll(h => h.Equals(path, StringComparison.OrdinalIgnoreCase));
            });
            var count = s.Flyout.Scan().Count(c => c.Folder.StartsWith(path, StringComparison.OrdinalIgnoreCase));
            return ApiJson.Ok(new { folders = s.Paths.FlyoutFolders(), found = count });
        });

        app.MapPost("/api/flyout/folders/remove", async (HttpRequest req) =>
        {
            var body = await ApiJson.Body<PathRequest>(req);
            var path = body.Path ?? "";
            s.Settings.Update(cur =>
            {
                int removed = cur.FlyoutDirs.RemoveAll(p => p.Equals(path, StringComparison.OrdinalIgnoreCase));
                if (removed == 0 && !cur.HiddenFlyoutDirs.Contains(path, StringComparer.OrdinalIgnoreCase)) cur.HiddenFlyoutDirs.Add(path);
            });
            return ApiJson.Ok(new { folders = s.Paths.FlyoutFolders() });
        });

        app.MapPost("/api/flyout/convert", async (HttpRequest req) =>
        {
            var body = await ApiJson.Body<ConvertRequest>(req);
            if (body.Ids.Count == 0) throw new UserFacingException("Choose at least one craft to convert.");
            var builder = string.IsNullOrWhiteSpace(body.Builder) ? null : body.Builder.Trim();
            var results = await Task.Run(() => ConvertAll(s, body.Ids, builder, body.Replace));
            return ApiJson.Ok(new { results });
        });

        // ------------------------------------------------------------ planes
        app.MapGet("/api/planes", () => ApiJson.Ok(new { folder = s.Paths.Planes(), planes = s.Planes.List() }));

        // What the OpenPlane mod did with each plane the last time Nuclear Option started (BepInEx/OpenPlane-planes.json).
        app.MapGet("/api/game-report", () => ApiJson.Ok(GameReport(s)));

        app.MapGet("/api/planes/{id}", (string id) =>
        {
            var opened = s.Planes.Open(id);
            var meshSet = opened.SourceMeshes.Count > 0 ? s.Meshes.Register(opened.SourceMeshes) : "";
            s.References.AddAll(opened.ReferenceImages);
            s.References.AddAll(opened.Contents.DecalImages);
            s.Models.AddAll(opened.Models);
            var path = s.Planes.PathFor(id);
            return ApiJson.Ok(new
            {
                id, path, file_name = Path.GetFileName(path), modified = File.GetLastWriteTimeUtc(path), spec = opened.Spec, mesh_set = meshSet, source_meshes = opened.SourceMeshes,
                report = ApiJson.Report(opened.Contents.Report), from_builder_data = opened.FromBuilderData, note = opened.Note,
            });
        });

        app.MapGet("/api/planes/{id}/thumb", (string id) =>
        {
            var png = s.Planes.Thumbnail(id);
            return png != null ? Results.File(png, "image/png") : Results.NotFound();
        });

        app.MapGet("/api/planes/{id}/file", (string id) =>
        {
            var path = s.Planes.PathFor(id);
            return Results.File(File.ReadAllBytes(path), "application/octet-stream", Path.GetFileName(path));
        });

        app.MapPost("/api/planes", async (HttpRequest req) =>
        {
            var body = await ApiJson.Body<ApiJson.SpecRequest>(req);
            var plane = s.Planes.Save(null, body.Spec, MeshesFor(s, body.MeshSet), s.References.For(body.Spec), s.References.ForDecals(body.Spec), models: s.Models.For(body.Spec));
            return ApiJson.Ok(new { plane });
        });

        app.MapPut("/api/planes/{id}", async (string id, HttpRequest req) =>
        {
            var body = await ApiJson.Body<ApiJson.SpecRequest>(req);
            if (!body.Force && body.BaseModified is DateTime opened)
            {
                var now = File.GetLastWriteTimeUtc(s.Planes.PathFor(id));
                if (Math.Abs((now - opened.ToUniversalTime()).TotalSeconds) > 2)
                    throw new UserFacingException("This plane's file was changed outside the builder after you opened it (another window, a copy from a friend, or a restore).", 409);
            }
            string? note = null;
            var plane = s.Planes.Save(id, body.Spec, MeshesFor(s, body.MeshSet), s.References.For(body.Spec), s.References.ForDecals(body.Spec), n => note = n, s.Models.For(body.Spec));
            return ApiJson.Ok(new { plane, version_note = note });
        });

        // Earlier versions: the plane's file from before each save. The list is quick; the details and the picture come one by one.
        app.MapGet("/api/planes/{id}/versions", (string id) => ApiJson.Ok(new { versions = s.Planes.Versions(id) }));
        app.MapGet("/api/planes/{id}/versions/{stamp}", (string id, string stamp) => ApiJson.Ok(VersionFacts(s.Planes.VersionFile(id, stamp))));
        app.MapGet("/api/planes/{id}/versions/{stamp}/thumb", (string id, string stamp) =>
        {
            var c = OplanePackage.Read(s.Planes.VersionFile(id, stamp));
            return Results.File(c.Thumbnail ?? PlanePicture.RenderPng(c.Design, c.Meshes, c.DecalImages), "image/png");
        });
        app.MapPost("/api/planes/{id}/versions/{stamp}/restore", (string id, string stamp) =>
        {
            var (plane, undo) = s.Planes.GoBack(id, stamp);
            return ApiJson.Ok(new { plane, undo });
        });
        app.MapPost("/api/planes/{id}/versions/{stamp}/copy", (string id, string stamp) => ApiJson.Ok(new { plane = s.Planes.CopyVersion(id, stamp) }));
        // The same facts for the plane as it is now, to compare with.
        app.MapGet("/api/planes/{id}/facts", (string id) => ApiJson.Ok(VersionFacts(s.Planes.PathFor(id))));

        app.MapPost("/api/planes/{id}/duplicate", (string id) => ApiJson.Ok(new { plane = s.Planes.Duplicate(id) }));
        // A variant stays in the plane's family (?label= names it; B, C, ... otherwise).
        app.MapPost("/api/planes/{id}/variant", (string id, HttpRequest req) => ApiJson.Ok(new { plane = s.Planes.MakeVariant(id, req.Query["label"].ToString()) }));

        app.MapDelete("/api/planes/{id}", (string id) =>
        {
            var (token, name) = s.Planes.Delete(id);
            return ApiJson.Ok(new { token, name });
        });

        app.MapPost("/api/planes/restore", async (HttpRequest req) =>
        {
            var body = await ApiJson.Body<TokenRequest>(req);
            return ApiJson.Ok(new { plane = s.Planes.Restore(body.Token ?? "") });
        });

        app.MapPost("/api/planes/{id}/reveal", (string id) =>
        {
            s.Shell.Reveal(s.Planes.PathFor(id));
            return ApiJson.Ok(new { ok = true });
        });

        app.MapPost("/api/planes/{id}/export", async (string id, HttpRequest req) =>
        {
            var body = await ApiJson.Body<ExportRequest>(req);
            string folder;
            if (body.To == "downloads") folder = s.Paths.DownloadsDir();
            else if (!string.IsNullOrWhiteSpace(body.Folder)) folder = Path.GetFullPath(Environment.ExpandEnvironmentVariables(body.Folder.Trim().Trim('"')));
            else throw new UserFacingException("Choose a folder to save the plane in.");
            var path = s.Planes.Export(id, folder, body.IncludeReferences);
            s.Settings.Update(cur => cur.SharedOnce = true);
            Exported[Path.GetFullPath(path)] = true;
            return ApiJson.Ok(new { path, folder });
        });

        // For other programs: a .glb model, or a folder for a game engine.
        app.MapPost("/api/planes/{id}/model", async (string id, HttpRequest req) =>
        {
            var body = await ApiJson.Body<ExportRequest>(req);
            string folder;
            bool blender = body.To == "blender";
            if (blender) folder = s.Blender.Out;
            else if (body.To == "downloads") folder = s.Paths.DownloadsDir();
            else if (!string.IsNullOrWhiteSpace(body.Folder)) folder = Path.GetFullPath(Environment.ExpandEnvironmentVariables(body.Folder.Trim().Trim('"')));
            else throw new UserFacingException("Choose a folder to save the model in.");
            var file = s.Planes.PathFor(id);
            var made = await Task.Run(() => ModelOut.Save(file, folder, blender ? ModelOut.Glb : body.Kind, blender));
            Exported[Path.GetFullPath(made.Path)] = true;
            return ApiJson.Ok(new { path = made.Path, files = made.Files.Select(f => new { name = f.Name, bytes = f.Bytes, triangles = f.Triangles }), notes = made.Notes });
        });

        // What the Blender add-on sent (BlenderFolder). The page looks every few seconds, so this stays a plain folder listing.
        app.MapGet("/api/blender", () => ApiJson.Ok(new { files = s.Blender.List() }));
        app.MapGet("/api/blender/file", (HttpRequest req) => Results.File(s.Blender.PathOf(req.Query["name"].ToString()), "model/gltf-binary"));

        app.MapPost("/api/reveal-path", async (HttpRequest req) =>
        {
            var body = await ApiJson.Body<PathRequest>(req);
            var path = body.Path ?? "";
            // Only folders and files the app itself uses or wrote.
            var allowed = new List<string?> { s.Paths.Planes().Path, s.Paths.Game().Path, s.DataDir, s.Paths.DownloadsDir() };
            allowed.AddRange(s.Paths.FlyoutFolders().Select(f => f.Path));
            var full = Path.GetFullPath(path);
            if (!allowed.Any(a => a != null && IsInside(full, a)) && !Exported.ContainsKey(full))
                throw new UserFacingException("OpenPlane only opens its own folders.");
            if (!File.Exists(full) && !Directory.Exists(full)) throw new UserFacingException($"\"{full}\" doesn't exist yet.");
            s.Shell.Reveal(full);
            return ApiJson.Ok(new { ok = true });
        });

        // ------------------------------------------------------------ import (drag and drop, file picker)
        app.MapPost("/api/import", async (HttpRequest req) =>
        {
            var name = Path.GetFileName(req.Query["name"].ToString());
            // One copy in memory, read no further than the import limit (the request limit for this route is the same).
            // One copy in memory, read no further than the import limit.
            using var ms = await ApiJson.ReadBody(req, ImportLimit, () => TooBig(name));
            if (ms.Length == 0) throw new UserFacingException($"\"{name}\" is empty.");
            var head = ms.GetBuffer();
            if (ms.Length < 4 || head[0] != 'P' || head[1] != 'K')
                throw new UserFacingException(name.EndsWith(OplanePackage.Extension, StringComparison.OrdinalIgnoreCase)
                    ? $"\"{name}\" is damaged or isn't really an OpenPlane plane file, so it wasn't imported. Ask whoever sent it for a fresh copy."
                    : $"OpenPlane can import .oplane plane files and .zip files of Flyout craft folders. \"{name}\" is neither.");
            ms.Position = 0;
            ZipArchive zip;
            try { zip = new ZipArchive(ms, ZipArchiveMode.Read, leaveOpen: true); }
            catch (InvalidDataException) { throw new UserFacingException($"\"{name}\" is damaged (it isn't a readable zip)."); }
            bool isPlane;
            using (zip)
            {
                isPlane = zip.GetEntry(OplanePackage.DesignEntry) != null;
                if (!isPlane && PlaneLibrary.IsPack(zip))
                {
                    var results = s.Planes.ImportPack(zip, name, ImportLimit);
                    return ApiJson.Ok(new { kind = "pack", results = results.Select(PackResult) });
                }
                if (!isPlane)
                {
                    var craft = s.Flyout.ImportZip(zip, name);
                    return ApiJson.Ok(new { kind = "craft", craft = craft.Select(c => new { id = c.Id, name = c.Name, helicopter = c.Helicopter }) });
                }
            }
            var one = s.Planes.ImportPlane(ms, name, replaceOlder: false);
            return ApiJson.Ok(new { kind = "plane", plane = one.Plane, outcome = one.Outcome });
        });

        // The starter planes (the same for everyone, so they match in multiplayer).
        app.MapPost("/api/planes/starters", () => ApiJson.Ok(new { results = s.Planes.AddStarters().Select(PackResult) }));

        // Several planes as one plane pack (a .zip of .oplane files), e.g. every plane a host flies with.
        app.MapPost("/api/planes/export-pack", async (HttpRequest req) =>
        {
            var body = await ApiJson.Body<PackRequest>(req);
            string folder;
            if (body.To == "downloads") folder = s.Paths.DownloadsDir();
            else if (!string.IsNullOrWhiteSpace(body.Folder)) folder = Path.GetFullPath(Environment.ExpandEnvironmentVariables(body.Folder.Trim().Trim('"')));
            else throw new UserFacingException("Choose a folder to save the pack in.");
            var ids = body.All ? s.Planes.List().Where(p => p.Error == null).Select(p => p.Id).ToList() : body.Ids;
            var path = s.Planes.ExportPack(ids, folder, body.Name ?? "");
            s.Settings.Update(cur => cur.SharedOnce = true);
            Exported[Path.GetFullPath(path)] = true;
            return ApiJson.Ok(new { path, folder, count = ids.Count });
        });

        // Files opened with OpenPlane (double-click, "Open with", or dropped on its icon) since the page last asked.
        app.MapGet("/api/opened", () => ApiJson.Ok(new { opened = s.Opened.Take() }));
        // A second OpenPlane started with files (a double-click while OpenPlane is open) hands them to this one.
        app.MapPost("/api/open-files", async (HttpRequest req) =>
        {
            var body = await ApiJson.Body<OpenFilesRequest>(req);
            var paths = body.Paths.Where(p => !string.IsNullOrWhiteSpace(p)).Take(64).ToList();
            // The OpenPlane that forwarded the files waits for this answer: a big plane pack goes on importing here after a
            // few seconds (the page reports it when it's done), so that one never gives up and opens a second window.
            var work = Task.Run(() => s.Opened.Import(s, paths, ImportLimit));
            await Task.WhenAny(work, Task.Delay(TimeSpan.FromSeconds(3)));
            return ApiJson.Ok(new { ok = true, count = paths.Count, done = work.IsCompleted });
        });

        // ------------------------------------------------------------ multiplayer: what this computer allows when it hosts
        app.MapGet("/api/host-rules", () => ApiJson.Ok(s.Installer.HostRules()));
        app.MapPut("/api/host-rules", async (HttpRequest req) =>
        {
            var body = await ApiJson.Body<ModInstaller.HostRulesView>(req);
            return ApiJson.Ok(s.Installer.SetHostRules(body));
        });

        // Own airframe (0.2 preview): the mod's [Experimental] OwnAirframe, as off, all or some planes.
        app.MapGet("/api/own-airframe", () => ApiJson.Ok(s.Installer.OwnAirframe()));
        app.MapPut("/api/own-airframe", async (HttpRequest req) =>
        {
            var body = await ApiJson.Body<ModInstaller.OwnAirframeView>(req);
            return ApiJson.Ok(s.Installer.SetOwnAirframe(body));
        });

        // ------------------------------------------------------------ is a newer OpenPlane out? (once per start, if allowed)
        app.MapGet("/api/update", async () =>
            ApiJson.Ok(await s.Updates.Get(s.Settings.Get().CheckForUpdates && !s.Shell.DryRun)));

        // ------------------------------------------------------------ help: a report to paste into a bug report
        app.MapGet("/api/problem-report", () => ApiJson.Ok(new { text = ProblemReport.Build(s), issues_url = IssuesUrl }));

        // ------------------------------------------------------------ Windows: open .oplane files with OpenPlane
        app.MapGet("/api/file-association", () => ApiJson.Ok(FileAssociation.Status()));
        app.MapPost("/api/file-association", async (HttpRequest req) =>
        {
            var body = await ApiJson.Body<AssociationRequest>(req);
            if (body.On) FileAssociation.Register(); else FileAssociation.Unregister();
            return ApiJson.Ok(FileAssociation.Status());
        });

        // ------------------------------------------------------------ builder
        // Planes first, then the helicopter templates (a preview: the builder draws and checks them; the mod flies them later).
        app.MapGet("/api/templates", () => ApiJson.Ok(Templates.All.Where(t => t.Listed).Select(t => new { id = t.Id, name = t.Name, description = t.Description, group = "plane" })
            .Concat(Templates.Helicopters.Select(t => new { id = t.Id, name = t.Name, description = t.Description, group = "helicopter" }))));

        // A cockpit kit put into the plane being built (the page sends its spec and gets it back with the kit in).
        app.MapPost("/api/cockpit/kit", async (HttpRequest req) =>
        {
            var body = await ApiJson.Body<CockpitKitRequest>(req);
            var spec = body.Spec ?? throw new UserFacingException("The request has no plane.");
            if (spec.Cockpit == null) throw new UserFacingException("Add a cockpit first (Add, Cockpit), then put a kit in it.");
            if (!CockpitKits.Apply(spec, body.Kind ?? "")) throw new UserFacingException("That cockpit kit doesn't exist.");
            return ApiJson.Ok(new { spec });
        });

        // One fitting of the kits by itself, about the point where the builder sets it down (CockpitPieces).
        app.MapPost("/api/cockpit/piece", async (HttpRequest req) =>
        {
            var body = await ApiJson.Body<CockpitPieceRequest>(req);
            var kind = body.Kind ?? "";
            var piece = CockpitPieces.Make(kind, body.Text, body.Id is { Length: > 0 and < 40 } id ? id : "piece")
                ?? throw new UserFacingException(CockpitPieces.TakesText(kind) ? "Type some words first: letters, digits and - / . + can be drawn." : "That cockpit part doesn't exist.");
            return ApiJson.Ok(new { shapes = piece.Shapes, materials = piece.Materials });
        });

        // A canopy made to fit the body under the pilot (CanopyFit), in place of the one it has.
        app.MapPost("/api/cockpit/canopy", async (HttpRequest req) =>
        {
            var spec = (await ApiJson.Body<CockpitKitRequest>(req)).Spec ?? throw new UserFacingException("The request has no plane.");
            if (spec.Cockpit == null) throw new UserFacingException("Add a cockpit first (Add, Cockpit), then fit a canopy over it.");
            if (!CanopyFit.Apply(spec)) throw new UserFacingException("There's no body right under the pilot to fit a canopy to. Move the seat so the pilot's eye is 20 to 60 cm above the body.");
            return ApiJson.Ok(new { spec });
        });

        // The pilot seated with the body's edge at the shoulder; the kit and the canopy follow.
        app.MapPost("/api/cockpit/seat", async (HttpRequest req) =>
        {
            var spec = (await ApiJson.Body<CockpitKitRequest>(req)).Spec ?? throw new UserFacingException("The request has no plane.");
            if (spec.Cockpit == null) throw new UserFacingException("Add a cockpit first (Add, Cockpit).");
            var up = CockpitKits.Seat(spec) ?? throw new UserFacingException("There's no body under the pilot to seat them in.");
            return ApiJson.Ok(new { spec, up });
        });

        // The canopy and the kit made again, after a second seat was put in, moved or taken out.
        app.MapPost("/api/cockpit/refit", async (HttpRequest req) =>
        {
            var spec = (await ApiJson.Body<CockpitKitRequest>(req)).Spec ?? throw new UserFacingException("The request has no plane.");
            if (spec.Cockpit == null) throw new UserFacingException("Add a cockpit first (Add, Cockpit).");
            CockpitKits.Refit(spec);
            return ApiJson.Ok(new { spec });
        });

        // The kit's screens matched to the sensors and weapons the plane has now.
        app.MapPost("/api/cockpit/pages", async (HttpRequest req) =>
        {
            var spec = (await ApiJson.Body<CockpitKitRequest>(req)).Spec ?? throw new UserFacingException("The request has no plane.");
            return ApiJson.Ok(new { changed = CockpitKits.Pages(spec), instruments = spec.Instruments });
        });

        app.MapGet("/api/templates/{id}", (string id) =>
        {
            var t = Templates.Find(id) ?? Templates.FindHelicopter(id) ?? throw new UserFacingException("That template doesn't exist.", 404);
            var spec = t.Create();
            spec.Id = OplanePackage.NewId(); // a new plane gets its own identity
            if (!string.IsNullOrWhiteSpace(s.Settings.Get().YourName)) spec.Author = s.Settings.Get().YourName!;
            s.References.AddAll(t.Images);
            return ApiJson.Ok(new { spec });
        });

        app.MapGet("/api/templates/{id}/thumb", (string id) =>
        {
            var t = Templates.Find(id) ?? Templates.FindHelicopter(id) ?? throw new UserFacingException("That template doesn't exist.", 404);
            var png = TemplateThumbs.GetOrAdd(id, _ =>
            {
                var g = DesignGenerator.Generate(t.Create());
                return PlanePicture.RenderPng(g.Design, g.Meshes, t.Images.ToDictionary(p => p.Key, p => p.Value));
            });
            return Results.File(png, "image/png");
        });

        // A skin tile for the 3D view, as raw pixels: the paint's shade (r, g, b) and shine, then the surface's direction (x, y, z, 255).
        app.MapGet("/api/skin/{style}/{wear:int}", (string style, int wear, HttpContext http) =>
        {
            var t = SkinTexture.Make(style, wear) ?? throw new UserFacingException("That skin doesn't exist.", 404);
            int n = t.Size * t.Size;
            var px = new byte[n * 8];
            for (int i = 0; i < n; i++)
            {
                int o = i * 4, k = i * 3;
                px[o] = t.Shade[k]; px[o + 1] = t.Shade[k + 1]; px[o + 2] = t.Shade[k + 2]; px[o + 3] = t.Shine[i];
                o += n * 4;
                px[o] = t.Normal[k]; px[o + 1] = t.Normal[k + 1]; px[o + 2] = t.Normal[k + 2]; px[o + 3] = 255;
            }
            http.Response.Headers.CacheControl = "private, max-age=86400";
            return Results.Bytes(px, "application/octet-stream");
        });

        // The radar plot: size and distance all the way round, and the parts that send most back towards one direction.
        app.MapPost("/api/radar", async (HttpRequest req) =>
        {
            var body = await ApiJson.Body<ApiJson.RadarRequest>(req);
            var plane = DesignGenerator.Generate(body.Spec, MeshesFor(s, body.MeshSet));
            var all = Signature.Around(plane.Design, plane.Meshes); double stores = Signature.StoresOf(plane.Design);
            return ApiJson.Ok(new
            {
                step_deg = Signature.FineStep,
                m2 = all, dbsm = all.Select(v => Math.Round(10 * Math.Log10(v), 1)),
                km = all.Select(v => Math.Round(Signature.DetectionKm(v), 1)), armed_km = all.Select(v => Math.Round(Signature.DetectionKm(v + stores), 1)),
                hot = Signature.Hot(plane.Design, plane.Meshes, body.Azimuth, body.Elevation).Take(6).Select(x => new { part = x.part, share = Math.Round(x.share, 3) }),
            });
        });

        app.MapPost("/api/analyze", async (HttpRequest req) =>
        {
            var body = await ApiJson.Body<ApiJson.SpecRequest>(req);
            var meshes = MeshesFor(s, body.MeshSet);
            return ApiJson.Ok(Analyze(body.Spec, meshes, body.IncludeDesign));
        });

        // The plane as a body in the air, for the flight inside the app (js/flight).
        app.MapPost("/api/flight", async (HttpRequest req) =>
        {
            var body = await ApiJson.Body<ApiJson.SpecRequest>(req);
            var plane = DesignGenerator.Generate(body.Spec, MeshesFor(s, body.MeshSet));
            if (plane.Design.IsHelicopter()) throw new UserFacingException("Helicopters can't fly in the app yet. The flight check shows how this one hovers.");
            if (FlightGearData.WhyNot(plane.Design) != null) throw new UserFacingException("This plane has no wings yet, so it can't fly.");
            return ApiJson.Ok(FlightGearData.Of(plane.Design, plane.Meshes, "flight").Numbers(plane.Meshes));
        });

        // The plane for the wind tunnel (js/tunnel): its skin, its wings in strips, and what weighs and drags where.
        app.MapPost("/api/tunnel", async (HttpRequest req) =>
        {
            var body = await ApiJson.Body<ApiJson.SpecRequest>(req);
            var plane = DesignGenerator.Generate(body.Spec, MeshesFor(s, body.MeshSet));
            var flight = FlightModel.Analyze(plane.Design, plane.Meshes); var model = TunnelModel.Of(plane.Design, plane.Meshes);
            if (model.Part.Length == 0) throw new UserFacingException("There's nothing to put in the wind yet. Add a body or a wing first.");
            return ApiJson.Ok(new
            {
                corners = Convert.ToBase64String(System.Runtime.InteropServices.MemoryMarshal.AsBytes<float>(model.Corners)),
                part = Convert.ToBase64String(System.Runtime.InteropServices.MemoryMarshal.AsBytes<int>(model.Part)), parts = model.Parts, strips = model.Strips,
                weights = flight.MassBreakdown.Select(i => new { name = i.Name, kg = System.Math.Round(i.Kg, 1), at = i.Position }),
                balance = flight.CenterOfMass, neutral_z = flight.NeutralPointZ, gross_kg = flight.GrossMassKg, area = flight.Area,
                flight = plane.Design.IsHelicopter() || FlightGearData.WhyNot(plane.Design) != null ? null : FlightGearData.Of(plane.Design, plane.Meshes, "tunnel").Numbers(plane.Meshes),
            });
        });

        app.MapPost("/api/tunnel/radar", async (HttpRequest req) =>
        {
            var body = await ApiJson.Body<ApiJson.RadarRequest>(req);
            var plane = DesignGenerator.Generate(body.Spec, MeshesFor(s, body.MeshSet));
            var each = Signature.Flashes(plane.Design, plane.Meshes, body.Azimuth, body.Elevation);
            return ApiJson.Ok(new
            {
                each = Convert.ToBase64String(System.Runtime.InteropServices.MemoryMarshal.AsBytes<float>(each)),
                hot = Signature.Hot(plane.Design, plane.Meshes, body.Azimuth, body.Elevation).Take(6).Select(x => new { part = x.part, share = Math.Round(x.share, 3) }),
            });
        });

        app.MapPost("/api/autogear", async (HttpRequest req) =>
        {
            var body = await ApiJson.Body<ApiJson.SpecRequest>(req);
            var gear = GearPlacer.AutoPlace(body.Spec, MeshesFor(s, body.MeshSet));
            return ApiJson.Ok(new { gear });
        });

        app.MapPost("/api/meshsets", async (HttpRequest req) =>
        {
            var body = await ApiJson.Body<MeshSetRequest>(req);
            return ApiJson.Ok(new { mesh_set = body.Meshes.Count > 0 ? s.Meshes.Register(body.Meshes) : "" });
        });

        // Unsaved builder work: one draft per plane ("<plane id>") or per new plane ("new-...").
        app.MapGet("/api/drafts", () => ApiJson.Ok(new
        {
            drafts = s.Drafts.List().Select(d =>
            {
                string? planeName = null; var planeId = d.PlaneId;
                if (planeId != null)
                    try { planeName = s.Planes.Summary(s.Planes.PathFor(planeId)).Name; } catch { planeId = null; }
                return new { id = d.Id, name = d.Name, plane_id = planeId, plane_name = planeName, saved_at = d.SavedAt };
            }).ToList(),
        }));

        app.MapGet("/api/drafts/{id}", (string id) =>
        {
            var d = s.Drafts.Load(id);
            if (d == null) return ApiJson.Ok(new { draft = (object?)null });
            var meshSet = d.Value.meshes.Count > 0 ? s.Meshes.Register(d.Value.meshes) : "";
            string? planeName = null;
            if (d.Value.draft.PlaneId != null)
                try { planeName = s.Planes.Summary(s.Planes.PathFor(d.Value.draft.PlaneId)).Name; } catch { d.Value.draft.PlaneId = null; }
            return ApiJson.Ok(new
            {
                draft = new { id = d.Value.draft.Id, spec = d.Value.draft.Spec, plane_id = d.Value.draft.PlaneId, plane_name = planeName, saved_at = d.Value.draft.SavedAt, mesh_set = meshSet },
                source_meshes = d.Value.meshes,
            });
        });

        app.MapPut("/api/drafts/{id}", async (string id, HttpRequest req) =>
        {
            if (!DraftStore.IsValidId(id)) throw new UserFacingException("That draft name isn't valid.");
            var body = await ApiJson.Body<ApiJson.SpecRequest>(req);
            var meshes = MeshesFor(s, body.MeshSet);
            s.Drafts.Save(new Draft { Id = id, Spec = body.Spec, PlaneId = body.PlaneId, MeshSet = body.MeshSet }, meshes);
            return ApiJson.Ok(new { ok = true });
        });

        app.MapDelete("/api/drafts/{id}", (string id) => { s.Drafts.Clear(id); return ApiJson.Ok(new { ok = true }); });

        // "My parts": parts kept to use in other planes.
        app.MapGet("/api/parts", () => ApiJson.Ok(new
        {
            parts = s.Parts.List().Select(p => new { id = p.Id, name = p.Name, count = PartStore.Count(p.Spec), section = p.Section, saved_at = p.SavedAt }).ToList(),
        }));
        app.MapGet("/api/parts/{id}", (string id) => { var p = s.Parts.Load(id); return ApiJson.Ok(new { part = new { id = p.Id, name = p.Name, lead = p.Lead, section = p.Section, spec = p.Spec } }); });
        app.MapPost("/api/parts", async (HttpRequest req) =>
        {
            var body = await ApiJson.Body<PartRequest>(req);
            var p = s.Parts.Save(body.Name, body.Spec, body.Lead, body.Section);
            return ApiJson.Ok(new { part = new { id = p.Id, name = p.Name, count = PartStore.Count(p.Spec) } });
        });
        app.MapDelete("/api/parts/{id}", (string id) => { s.Parts.Remove(id); return ApiJson.Ok(new { ok = true }); });

        ShapeEndpoints.Map(app, s);
        ModelEndpoints.Map(app, s);
        PartEndpoints.Map(app, s);
        MunitionEndpoints.Map(app);
        EngineEndpoints.Map(app, s);

        // ------------------------------------------------------------ mod, game, jobs
        app.MapGet("/api/mod/status", () => ApiJson.Ok(s.Installer.Status()));

        app.MapPost("/api/mod/install", () =>
        {
            var job = s.Jobs.TryStart("mod", j => s.Installer.Install(j)) ?? throw new UserFacingException("An install is already running.");
            return ApiJson.Ok(job.Snapshot());
        });

        app.MapPost("/api/mod/remove", async (HttpRequest req) =>
        {
            var body = await ApiJson.Body<RemoveRequest>(req);
            var job = s.Jobs.TryStart("mod", j => { s.Installer.Remove(j, body.RemoveBlueprinter); return Task.CompletedTask; }) ?? throw new UserFacingException("An install is already running.");
            return ApiJson.Ok(job.Snapshot());
        });

        app.MapGet("/api/jobs/{id}", (string id) =>
        {
            var job = s.Jobs.Get(id) ?? throw new UserFacingException("That task wasn't found.", 404);
            return ApiJson.Ok(job.Snapshot());
        });

        // Play (no body), or Test fly ({"test_fly": {"plane_id": ...}}): straight into a single-player free flight, where
        // the mod hands the player that plane (see the mod's TestFly).
        app.MapPost("/api/game/launch", async (HttpRequest req) =>
        {
            LaunchRequest? body = null;
            if (req.ContentLength is > 0) body = await ApiJson.Body<LaunchRequest>(req);
            string? testFlyNote = null;
            bool testFly = false;
            if (body?.TestFly?.PlaneId is string planeId && planeId.Length > 0)
            {
                var plane = s.Planes.List().FirstOrDefault(p => p.Id == planeId && p.Error == null)
                            ?? throw new UserFacingException("That plane wasn't found. Save it first.", 404);
                testFlyNote = TestFlight.Prepare(s, plane, s.Settings.Get().TestFlyStart);
                testFly = testFlyNote == null;
            }
            var how = TestFlight.Launch(s, testFly);
            return ApiJson.Ok(new { ok = true, dry_run = s.Shell.DryRun, test_fly = testFly, note = testFlyNote, how });
        });

        app.MapPost("/api/open-link", async (HttpRequest req) =>
        {
            var body = await ApiJson.Body<PathRequest>(req);
            var url = body.Path ?? "";
            if (!AllowedLinks.Any(a => IsLinkUnder(url, a))) throw new UserFacingException("OpenPlane only opens its own help links.");
            s.Shell.OpenUrl(url);
            return ApiJson.Ok(new { ok = true });
        });

        app.MapPost("/api/dialog/folder", async (HttpRequest req) =>
        {
            var body = await ApiJson.Body<DialogRequest>(req);
            if (!s.Dialogs.Available) return ApiJson.Error("Folder dialogs are only available in the OpenPlane window. Type the folder path instead.", 409);
            var path = await s.Dialogs.PickFolder(body.Title ?? "Choose a folder", body.DefaultPath);
            return ApiJson.Ok(new { path });
        });
    }

    // ---------------------------------------------------------------- helpers
    /// <summary>The link itself or a page under it ("…/OpenPlane/issues"), not a look-alike ("…/OpenPlaneX").</summary>
    internal static bool IsLinkUnder(string url, string allowed)
    {
        if (!url.StartsWith(allowed, StringComparison.Ordinal)) return false;
        if (url.Length == allowed.Length || allowed.EndsWith("/", StringComparison.Ordinal)) return true;
        char next = url[allowed.Length];
        return next == '/' || next == '#' || next == '?';
    }

    /// <summary>Where players report problems (the project's GitHub issues).</summary>
    public const string IssuesUrl = "https://github.com/metasprojects/OpenPlane/issues";

    /// <summary>Largest file the import route accepts (.oplane files and zipped Flyout craft).</summary>
    public const long ImportLimit = 256L * 1024 * 1024;

    /// <summary>Largest request any other route accepts (JSON with a plane's meshes, .obj models, pictures).</summary>
    public const long RequestLimit = 128L * 1024 * 1024;

    private static UserFacingException TooBig(string name)
        => new($"\"{name}\" is over {ImportLimit / (1024 * 1024)} MB, too big to be a plane or a Flyout craft, so it wasn't imported.", 413);

    /// <summary>True when <paramref name="path"/> is <paramref name="folder"/> or inside it (a whole-name match, so "C:\Planes2" isn't inside "C:\Planes").</summary>
    public static bool IsInside(string path, string folder)
    {
        var full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var cmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return full.Equals(root, cmp) || full.StartsWith(root + Path.DirectorySeparatorChar, cmp);
    }


    /// <summary>What a plane file holds, in the few numbers that tell two versions apart.</summary>
    private static object VersionFacts(string file)
    {
        var o = BuilderPackage.Read(file, includeReferences: false);
        var p = o.Spec;
        var stats = DesignStats.Compute(o.Contents.Design, o.Contents.Meshes);
        return new
        {
            name = o.Contents.Design.Name, empty_mass_kg = FlightModel.Analyze(o.Contents.Design, o.Contents.Meshes).EmptyMassKg,
            span_m = Math.Round(stats.SpanM, 2), length_m = Math.Round(stats.LengthM, 2),
            parts = p.Fuselages.Count + p.Wings.Count + p.Engines.Count + p.Gear.Count + p.Hardpoints.Count + p.Guns.Count + p.Shapes.Count + p.Rotors.Count + p.Decals.Count + p.Lights.Count,
        };
    }

    private static List<MeshData> MeshesFor(OpenPlaneServices s, string? meshSet)
        => s.Meshes.Get(meshSet) ?? throw new UserFacingException("mesh_set_unknown", 409);

    public static object Analyze(PlaneSpec spec, List<MeshData> meshes, bool includeDesign)
    {
        var plane = DesignGenerator.Generate(spec, meshes);
        var flight = FlightModel.Analyze(plane.Design, plane.Meshes);
        var seen = Signature.Estimate(plane.Design, plane.Meshes);
        return new
        {
            stats = plane.Design.Stats,
            donor = plane.Design.Donor,
            flight = ApiJson.Flight(flight),
            signature = ApiJson.Seen(seen),
            weapon_bays = ApiJson.Bays(plane.Design, plane.Meshes),
            pylons = ApiJson.Pylons(plane.Design, plane.Meshes),
            skid_legs = ApiJson.SkidLegs(plane.Design, plane.Meshes),
            on_skin = ApiJson.OnSkin(plane.Design, plane.Meshes),
            bare = PartEndpoints.Bare(spec, plane),
            munitions = flight.Munitions,
            game = ApiJson.Game(GameEstimates.PriceAndRank(plane.Design, flight, seen)),
            notes = plane.Notes.Concat(spec.Hardpoints.Where(h => !h.Internal && h.Position?.Length == 3 && OpenPlane.Core.Skin.Pylon.TooClose(plane.Design, h.Position)).Select(h => new BuilderNote
            {
                Level = "warning", ItemId = h.Id, Message = $"\"{h.Name}\" is too close to the wing for a pylon, so what it carries touches the wing. Move it lower, about 15 to 25 cm under the wing.",
            })).Concat(PartChecks.Run(spec, plane, flight.CenterOfMass[2])).ToList(),
            intakes = plane.Intakes is { AreaM2: > 0, WantsKgS: > 0 } air ? new { area_m2 = System.Math.Round(air.AreaM2, 4), lets_in_kg_s = System.Math.Round(air.LetsInKgS, 1), by_engine = air.ByEngine } : null,
            ground_y = GearPlacer.GroundLevel(plane.Design),
            takeoff = new
            {
                min_pitch_reach = GameEstimates.MinPitchReach,
                // The plane's own takeoff run, and the least runway the game ever offers a plane built on this stock plane.
                own_run_m = System.Math.Round(GameEstimates.OwnRunM(flight)),
                stock_min_m = GameEstimates.StockTakeoffDistanceM(plane.Design.Donor),
                runways = GameEstimates.HeartlandRunways.Select(r => new { name = r.Name, length_m = r.LengthM }),
            },
            design = includeDesign ? plane.Design : null,
        };
    }

    /// <summary>
    /// Converts a batch. With <paramref name="replace"/>, each craft's new plane takes the place of the plane converted
    /// from a craft of that name before (the newest one); each old plane is replaced at most once per batch, so two craft
    /// with the same name never overwrite each other. Planes made in the builder are never replaced.
    /// </summary>
    private static List<object> ConvertAll(OpenPlaneServices s, List<string> ids, string? builder, bool replace)
    {
        var previous = replace
            // Only planes still exactly as converted: one changed in the builder is the player's work and is never replaced.
            ? s.Planes.List().Where(p => p.Error == null && p.Origin?.Source == "flyout" && p.Origin.CraftName != null && !p.HasBuilderData)
                .GroupBy(p => p.Origin!.CraftName!).ToDictionary(g => g.Key, g => g.Select(p => p.Id).ToList())
            : new Dictionary<string, List<string>>();
        var used = new HashSet<string>();
        var results = new List<object>();
        foreach (var id in ids)
        {
            string? Target(string craftName)
            {
                if (!previous.TryGetValue(craftName, out var candidates)) return null;
                var t = candidates.FirstOrDefault(c => !used.Contains(c));
                if (t != null) used.Add(t);
                return t;
            }
            results.Add(ConvertOne(s, id, builder, Target));
        }
        return results;
    }

    private static object ConvertOne(OpenPlaneServices s, string id, string? builder, Func<string, string?> replaceTarget)
    {
        var craft = s.Flyout.Find(id);
        if (craft == null) return new { craft_id = id, ok = false, error = "That craft wasn't found any more. It may have been moved or deleted." };
        if (craft.Helicopter)
            return new
            {
                craft_id = id, craft_name = craft.Name, ok = false, helicopter = true,
                error = "This is a helicopter. OpenPlane builds fixed-wing planes only for now, so it can't convert helicopters yet.",
            };
        try
        {
            var result = FlyoutConverter.Convert(FlyoutCraft.Load(craft.Folder), builder);
            var (plane, replaced) = s.Planes.SaveConverted(result.Design, result.Meshes, result.Report, replaceTarget(result.Design.Origin?.CraftName ?? craft.Name), result.Images);
            var flight = FlightModel.Analyze(result.Design, result.Meshes);
            return new
            {
                craft_id = id, craft_name = craft.Name, ok = true, plane, report = ApiJson.Report(result.Report),
                flight = ApiJson.Flight(flight), stats = result.Design.Stats, donor = result.Design.Donor,
                replaced = replaced == null ? null : new { token = replaced.Token, name = replaced.Name },
            };
        }
        catch (Exception e)
        {
            return new { craft_id = id, craft_name = craft.Name, ok = false, error = $"\"{craft.Name}\" couldn't be converted: {e.Message}" };
        }
    }

    /// <summary>The mod's last report, as written in the game folder; found = false when the game hasn't run with the mod yet.</summary>
    private static object GameReport(OpenPlaneServices s)
    {
        var game = s.Paths.Game().Path;
        var file = game == null ? null : Path.Combine(game, "BepInEx", "OpenPlane-planes.json");
        if (file == null || !File.Exists(file)) return new { found = false };
        try
        {
            if (new FileInfo(file).Length > 4 * 1024 * 1024) return new { found = false, error = "The game's plane report is too big to read." };
            var doc = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(file));
            return new { found = true, written_at = File.GetLastWriteTimeUtc(file), report = doc };
        }
        catch (Exception e) { return new { found = false, error = "The game's plane report couldn't be read: " + e.Message }; }
    }

    private static object Status(OpenPlaneServices s)
    {
        var game = s.Paths.Game();
        return new
        {
            version = OpenPlaneServices.Version,
            platform = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsLinux() ? "linux" : "other",
            native_dialogs = s.Dialogs.Available,
            dry_run = s.Shell.DryRun,
            paths = new
            {
                game = new { game.Path, game.Source, game.Exists, valid = SteamLocator.IsNuclearOptionFolder(game.Path) },
                planes = s.Paths.Planes(),
                flyout = s.Paths.FlyoutFolders(),
                data_dir = s.DataDir,
                downloads_dir = s.Paths.DownloadsDir(),
            },
            mod = s.Installer.Status(),
            settings = s.Settings.Get(),
            external_history = s.Shell.DryRun ? s.Shell.History.ToArray() : Array.Empty<string>(),
        };
    }

    private static object SettingsView(OpenPlaneServices s, string? modConfigNote = null) => new
    {
        settings = s.Settings.Get(),
        effective = new { game = s.Paths.Game(), planes = s.Paths.Planes(), flyout = s.Paths.FlyoutFolders() },
        overridden = new
        {
            game = s.Options.GameDir != null, planes = s.Options.PlanesDir != null, flyout = s.Options.FlyoutDirs.Count > 0,
        },
        settings_file = s.Settings.FilePath,
        mod_config_note = modConfigNote,
    };

    private sealed class PathRequest { public string? Path { get; set; } }
    private sealed class PartRequest { public string? Name { get; set; } public string? Lead { get; set; } public PlaneSpec? Spec { get; set; } public double[][]? Section { get; set; } }
    private sealed class KeysRequest { public Dictionary<string, List<string>>? Keys { get; set; } }
    private sealed class TokenRequest { public string? Token { get; set; } }
    /// <summary>Replace: put each new plane in place of the one converted from the same craft before (that one goes to "Deleted planes"). Off unless asked for.</summary>
    private sealed class ConvertRequest { public List<string> Ids { get; set; } = new(); public string? Builder { get; set; } public bool Replace { get; set; } }
    private sealed class CockpitPieceRequest { public string? Kind { get; set; } public string? Text { get; set; } public string? Id { get; set; } }
    private sealed class CockpitKitRequest { public PlaneSpec? Spec { get; set; } public string? Kind { get; set; } }
    private sealed class ExportRequest { public string? To { get; set; } public string? Folder { get; set; } public string? Kind { get; set; } public bool IncludeReferences { get; set; } }
    private sealed class PackRequest { public List<string> Ids { get; set; } = new(); public bool All { get; set; } public string? To { get; set; } public string? Folder { get; set; } public string? Name { get; set; } }
    private sealed class AssociationRequest { public bool On { get; set; } }
    private sealed class OpenFilesRequest { public List<string> Paths { get; set; } = new(); }
    private sealed class LaunchRequest { public TestFlyRequest? TestFly { get; set; } }
    private sealed class TestFlyRequest { public string? PlaneId { get; set; } }

    private static object PackResult(PlaneLibrary.ImportOutcome r) => new
    {
        plane = r.Plane, outcome = r.Outcome, replaced = r.Replaced == null ? null : new { token = r.Replaced.Token, name = r.Replaced.Name },
        replaced_newer = r.ReplacedNewer, error = r.Error, file = r.File,
    };
    private sealed class RemoveRequest { public bool RemoveBlueprinter { get; set; } = true; }
    private sealed class DialogRequest { public string? Title { get; set; } public string? DefaultPath { get; set; } }
    private sealed class MeshSetRequest { public List<MeshData> Meshes { get; set; } = new(); }
}
