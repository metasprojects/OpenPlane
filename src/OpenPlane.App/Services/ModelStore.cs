using System.IO.Compression;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Builder.Models;

namespace OpenPlane.App.Services;

/// <summary>
/// The 3D models brought into the builder, kept by content (SHA-1 + extension) under the app's data folder like the reference
/// pictures, so a plane can take the full model along in its file. A model with files beside it (materials, pictures) is kept
/// as one .zip. The newest two are also kept open, for the import window.
/// </summary>
public sealed class ModelStore
{
    public const long MaxBytes = OplanePackageLimit;
    private const long OplanePackageLimit = OpenPlane.Core.Design.OplanePackage.Limits.MaxModelBytes;
    /// <summary>The folder's size past which the ones not used for the longest time go.</summary>
    private const long Room = 1024L * 1024 * 1024;
    private const int KeptOpen = 2;

    public sealed class Open
    {
        public string Id = "";
        /// <summary>The model file's own name, without the folder.</summary>
        public string Name = "";
        public ModelScene Scene = new();
    }

    private readonly string _dir;
    private readonly object _lock = new();
    private readonly LinkedList<Open> _open = new();

    public ModelStore(string dir) { _dir = dir; }

    /// <summary>Reads a model: one file, a .zip, or a model file and the files beside it. Throws a player-facing error when it can't.</summary>
    public Open Add(IReadOnlyList<(string name, byte[] bytes)> files)
    {
        if (files.Count == 0 || files.All(f => f.bytes.Length == 0)) throw new UserFacingException("That model file is empty.");
        long all = files.Sum(f => f.bytes.LongLength);
        if (all > MaxBytes) throw TooBig(all);
        byte[] kept; string ext;
        var open = files.Count == 1 ? Read(files[0].name, files[0].bytes) : Read(files.ToDictionary(f => f.name, f => f.bytes, StringComparer.OrdinalIgnoreCase));
        if (files.Count == 1) { kept = files[0].bytes; ext = IsZip(kept) ? "zip" : Extension(files[0].name, kept); }
        else { kept = Zip(files); ext = "zip"; }
        open.Id = BuilderJson.Sha1(kept) + "." + ext;
        Keep(open.Id, kept);
        lock (_lock)
        {
            for (var n = _open.First; n != null; n = n.Next) if (n.Value.Id == open.Id) { _open.Remove(n); break; }
            _open.AddFirst(open);
            while (_open.Count > KeptOpen) _open.RemoveLast();
        }
        return open;
    }

    public static UserFacingException TooBig(long bytes)
        => new($"That model is {bytes / 1024 / 1024:N0} MB; OpenPlane takes up to {MaxBytes / 1024 / 1024} MB. Make its pictures smaller or simplify it first.");

    /// <summary>A model read before, or a player-facing error when it isn't here any more.</summary>
    public Open Get(string id)
    {
        lock (_lock)
            for (var n = _open.First; n != null; n = n.Next)
                if (n.Value.Id == id) { _open.Remove(n); _open.AddFirst(n); return n.Value; }
        var bytes = Bytes(id) ?? throw new UserFacingException("That model isn't open any more. Pick its file again.", 404);
        return Add(new[] { (id, bytes) });
    }

    /// <summary>The model file itself, or null when the name is malformed or unknown.</summary>
    public byte[]? Bytes(string? id)
    {
        if (!BuilderPackage.IsModelName(id)) return null;
        var path = Path.Combine(_dir, id!);
        try { if (!File.Exists(path)) return null; File.SetLastWriteTimeUtc(path, DateTime.UtcNow); return File.ReadAllBytes(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The model files a plane's parts came from that are here, by name.</summary>
    public Dictionary<string, byte[]> For(PlaneSpec spec)
    {
        var found = new Dictionary<string, byte[]>();
        foreach (var name in BuilderPackage.ModelFiles(spec)) if (Bytes(name) is byte[] b) found[name] = b;
        return found;
    }

    /// <summary>Keeps the models a plane file carries (names are checked against their content).</summary>
    public void AddAll(IReadOnlyDictionary<string, byte[]> models)
    {
        foreach (var (name, bytes) in models)
            if (BuilderPackage.IsModelName(name) && name.StartsWith(BuilderJson.Sha1(bytes) + ".", StringComparison.Ordinal))
                try { Keep(name, bytes); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private void Keep(string id, byte[] bytes)
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, id);
        if (File.Exists(path)) { File.SetLastWriteTimeUtc(path, DateTime.UtcNow); return; }
        var tmp = path + ".tmp";
        File.WriteAllBytes(tmp, bytes);
        File.Move(tmp, path, overwrite: true);
        // (Copies of files the player still has, or of what a saved plane carries itself.)
        long used = 0;
        foreach (var f in new DirectoryInfo(_dir).GetFiles().Where(f => BuilderPackage.IsModelName(f.Name)).OrderByDescending(f => f.LastWriteTimeUtc))
            if ((used += f.Length) > Room && f.Name != id) try { f.Delete(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static bool IsZip(byte[] b) => b.Length > 4 && b[0] == 'P' && b[1] == 'K' && b[2] == 3 && b[3] == 4;

    private static string Extension(string name, byte[] bytes)
    {
        var ext = Path.GetExtension(name).TrimStart('.').ToLowerInvariant();
        return ext is "glb" or "gltf" or "obj" or "stl" or "fbx" ? ext : bytes.Length > 3 && bytes[0] == 'g' && bytes[1] == 'l' ? "glb" : "stl";
    }

    private static Open Read(string name, byte[] bytes)
    {
        if (IsZip(bytes)) return Read(Unzip(bytes));
        var open = new Open { Name = Path.GetFileName(name) };
        open.Scene = ModelReader.Read(bytes, open.Name);
        return open;
    }

    /// <summary>The model among some files: the first of the kinds with everything in them, then the others; the one nearest the top folder.</summary>
    private static Open Read(Dictionary<string, byte[]> files)
    {
        var kinds = new[] { ".glb", ".gltf", ".fbx", ".obj", ".stl" };
        var model = files.Keys.Where(k => kinds.Contains(Path.GetExtension(k).ToLowerInvariant()))
            .OrderBy(k => Array.IndexOf(kinds, Path.GetExtension(k).ToLowerInvariant())).ThenBy(k => k.Count(c => c is '/' or '\\')).ThenBy(k => k, StringComparer.OrdinalIgnoreCase).FirstOrDefault()
            ?? throw new UserFacingException("There's no model OpenPlane can read among those files. It takes .glb, .gltf, .fbx, .obj and .stl.");
        // Names in a model are from its own folder.
        int folder = model.Replace('\\', '/').LastIndexOf('/') + 1;
        var beside = files.Where(f => f.Key != model).ToDictionary(f => f.Key.Length > folder && f.Key.StartsWith(model[..folder], StringComparison.OrdinalIgnoreCase) ? f.Key[folder..] : f.Key, f => f.Value, StringComparer.OrdinalIgnoreCase);
        return new Open { Name = Path.GetFileName(model.Replace('\\', '/')), Scene = ModelReader.Read(files[model], Path.GetFileName(model), NeighbourFiles.Of(beside)) };
    }

    private static Dictionary<string, byte[]> Unzip(byte[] bytes)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        long all = 0;
        try
        {
            using var zip = new ZipArchive(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read);
            foreach (var e in zip.Entries)
            {
                if (e.FullName.EndsWith('/') || NeighbourFiles.Plain(e.FullName) is not string name || files.ContainsKey(name)) continue;
                if (files.Count >= 2000) throw new UserFacingException("That .zip has too many files in it for one model.");
                using var from = e.Open(); using var to = new MemoryStream();
                var buffer = new byte[81920];
                for (int n; (n = from.Read(buffer, 0, buffer.Length)) > 0;)
                {
                    if ((all += n) > NeighbourFiles.MaxAll) throw new UserFacingException($"That .zip holds more than {NeighbourFiles.MaxAll / 1024 / 1024} MB, too much for one model.");
                    to.Write(buffer, 0, n);
                }
                files[name] = to.ToArray();
            }
        }
        catch (InvalidDataException) { throw new UserFacingException("That .zip file is damaged. Download or make it again."); }
        return files;
    }

    /// <summary>One file out of several, always the same for the same ones.</summary>
    private static byte[] Zip(IReadOnlyList<(string name, byte[] bytes)> files)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, bytes) in files.OrderBy(f => f.name, StringComparer.Ordinal))
            {
                var e = zip.CreateEntry(name.Replace('\\', '/'), CompressionLevel.Fastest);
                e.LastWriteTime = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
                using var to = e.Open();
                to.Write(bytes, 0, bytes.Length);
            }
        return ms.ToArray();
    }
}
