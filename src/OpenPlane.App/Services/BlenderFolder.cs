namespace OpenPlane.App.Services;

/// <summary>
/// The two folders OpenPlane and its Blender add-on pass models through: what Blender sends lies in "To OpenPlane", what the app sends in
/// "From OpenPlane". The add-on writes under a name with a dot first and renames it when it is whole.
/// </summary>
public sealed class BlenderFolder
{
    public BlenderFolder(string dataDir)
    {
        In = Path.Combine(dataDir, "Blender", "To OpenPlane");
        Out = Path.Combine(dataDir, "Blender", "From OpenPlane");
    }

    public string In { get; }
    public string Out { get; }

    public sealed record Sent(string Name, long Modified, long Size);

    /// <summary>What Blender sent, newest first.</summary>
    public IReadOnlyList<Sent> List()
    {
        try
        {
            if (!Directory.Exists(In)) return Array.Empty<Sent>();
            return new DirectoryInfo(In).EnumerateFiles("*.glb").Where(f => Fits(f.Name) && f.Length > 0)
                .Select(f => new Sent(f.Name, new DateTimeOffset(f.LastWriteTimeUtc).ToUnixTimeMilliseconds(), f.Length)).OrderByDescending(f => f.Modified).Take(20).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Array.Empty<Sent>(); }
    }

    public string PathOf(string? name)
    {
        var path = Fits(name) ? Path.Combine(In, name!) : null;
        return path != null && File.Exists(path) ? path : throw new UserFacingException("Blender's file isn't there any more. Send it again.", 404);
    }

    private static bool Fits(string? name) => !string.IsNullOrEmpty(name) && name[0] != '.' && name.EndsWith(".glb", StringComparison.OrdinalIgnoreCase) && Path.GetFileName(name) == name && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
}
