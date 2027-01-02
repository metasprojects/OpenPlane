using OpenPlane.Core.Builder;

namespace OpenPlane.App.Services;

/// <summary>
/// Blueprint pictures for the builder's reference images, kept by content (SHA-1 + extension) under the app's data
/// folder, so the page refers to them by a short name and drafts keep working across restarts. Saved planes carry their
/// own copies inside the .oplane (references/&lt;name&gt;).
/// </summary>
public sealed class ReferenceStore
{
    public const long MaxBytes = 25L * 1024 * 1024;
    private readonly string _dir;

    public ReferenceStore(string dir) { _dir = dir; }

    /// <summary>Stores a picture (PNG, JPEG or WebP) and returns its name. Throws a player-facing error for anything else.</summary>
    public string Add(byte[] bytes)
    {
        if (bytes.Length == 0) throw new UserFacingException("That picture is empty.");
        if (bytes.Length > MaxBytes) throw new UserFacingException($"That picture is {bytes.Length / 1024 / 1024} MB; reference pictures can be up to 25 MB.");
        var ext = Extension(bytes) ?? throw new UserFacingException("Reference pictures can be PNG, JPEG or WebP files.");
        var name = BuilderJson.Sha1(bytes) + "." + ext;
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, name);
        if (!File.Exists(path))
        {
            var tmp = path + ".tmp";
            File.WriteAllBytes(tmp, bytes);
            File.Move(tmp, path, overwrite: true);
        }
        return name;
    }

    /// <summary>Stores pictures read from a plane file (names are checked against their content).</summary>
    public void AddAll(IReadOnlyDictionary<string, byte[]> images)
    {
        foreach (var (name, bytes) in images)
        {
            try { if (Add(bytes) != name) continue; } catch (UserFacingException) { }
        }
    }

    /// <summary>Forgets a picture (nothing happens when it isn't there).</summary>
    public void Remove(string name)
    {
        if (!BuilderPackage.IsImageName(name)) return;
        try { File.Delete(Path.Combine(_dir, name)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The picture's bytes, or null when the name is malformed or unknown.</summary>
    public byte[]? Get(string? name)
    {
        if (!BuilderPackage.IsImageName(name)) return null;
        var path = Path.Combine(_dir, name!);
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    /// <summary>The pictures a plane's decals, paint sheet and materials use that this store has, by name.</summary>
    public Dictionary<string, byte[]> ForDecals(PlaneSpec spec)
    {
        var result = new Dictionary<string, byte[]>();
        foreach (var d in spec.Decals ?? new List<DecalSpec>())
        {
            if (d == null || result.ContainsKey(d.Image) || !OpenPlane.Core.Design.Decals.IsImageName(d.Image)) continue;
            var bytes = Get(d.Image);
            if (bytes != null) result[d.Image] = bytes;
        }
        foreach (var name in new[] { spec.PaintSheet, spec.PaintRelief })
            if (OpenPlane.Core.Design.Decals.IsImageName(name) && Get(name) is byte[] sheet) result[name!] = sheet;
        foreach (var name in (spec.Materials ?? new List<OpenPlane.Core.Design.MaterialDef>()).Where(m => m != null).SelectMany(m => m.Pictures()).Distinct())
            if (OpenPlane.Core.Design.Decals.IsImageName(name) && !result.ContainsKey(name) && Get(name) is byte[] picture) result[name] = picture;
        return result;
    }

    /// <summary>The pictures a plane's references and its paint's layers use that this store has, by name.</summary>
    public Dictionary<string, byte[]> For(PlaneSpec spec)
    {
        var result = new Dictionary<string, byte[]>();
        foreach (var r in spec.References ?? new List<ReferenceImageSpec>())
        {
            if (r == null || result.ContainsKey(r.Image)) continue;
            var bytes = Get(r.Image);
            if (bytes != null) result[r.Image] = bytes;
        }
        foreach (var name in BuilderPackage.LayerPictures(spec))
            if (!result.ContainsKey(name) && Get(name) is byte[] layer) result[name] = layer;
        return result;
    }

    public static string ContentType(string name) => name.EndsWith(".png", StringComparison.Ordinal) ? "image/png"
        : name.EndsWith(".webp", StringComparison.Ordinal) ? "image/webp" : "image/jpeg";

    /// <summary>"png", "jpg" or "webp" from the file's first bytes; null for anything else.</summary>
    public static string? Extension(byte[] b)
    {
        if (b.Length >= 8 && b[0] == 0x89 && b[1] == 'P' && b[2] == 'N' && b[3] == 'G' && b[4] == 0x0D && b[5] == 0x0A && b[6] == 0x1A && b[7] == 0x0A) return "png";
        if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return "jpg";
        if (b.Length >= 12 && b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P') return "webp";
        return null;
    }

    /// <summary>Pixel size of a PNG or JPEG (null when it can't be read; the page measures the picture itself then).</summary>
    public static (int width, int height)? Size(byte[] b) => OpenPlane.Core.Design.Decals.Size(b);
}
