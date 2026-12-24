using System.Security.Cryptography;
using System.Text.RegularExpressions;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;

namespace OpenPlane.App.Services;

/// <summary>A part (or a few that belong together) the player kept to use in other planes: a plane file with only those parts in it.</summary>
public sealed class SavedPart
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public PlaneSpec Spec { get; set; } = new PlaneSpec();
    /// <summary>The part that touches the skin when they are put down ("shape:ab12"); the others keep their place beside it.</summary>
    public string? Lead { get; set; }
    /// <summary>For a body's cross-section kept by itself: its points round a box from -1 to 1, the top first. The spec is empty then.</summary>
    public double[][]? Section { get; set; }
    public DateTime SavedAt { get; set; }
}

/// <summary>The player's own parts, one small file each in OpenPlane's data folder ("My parts").</summary>
public sealed class PartStore
{
    public const int MaxParts = 500, MaxName = 60;
    private static readonly Regex IdPattern = new("^[a-f0-9]{16}$", RegexOptions.CultureInvariant);
    private readonly string _dir;
    private readonly object _lock = new();

    public PartStore(AppPaths paths) { _dir = paths.PartsDir; }

    private string FileFor(string? id) => id != null && IdPattern.IsMatch(id) ? Path.Combine(_dir, id + ".json") : throw new UserFacingException("That part wasn't found.", 404);

    /// <summary>How many parts a spec holds that can be kept. A cockpit, pictures and reference images stay with their plane.</summary>
    public static int Count(PlaneSpec s)
        => s.Fuselages.Count + s.Shapes.Count + s.Wings.Count + s.Engines.Count + s.Rotors.Count + s.Gear.Count + s.Hardpoints.Count + s.Guns.Count + s.Instruments.Count + s.Lights.Count + (s.Openings?.Count ?? 0);

    public SavedPart Save(string? name, PlaneSpec? given, string? lead, double[][]? section = null)
    {
        var spec = PlaneSpec.Upgrade(section != null || given == null ? new PlaneSpec() : given);
        var clean = Regex.Replace(name ?? "", @"\s+", " ").Trim();
        if (clean.Length == 0) throw new UserFacingException(section != null ? "Give the cross-section a name." : "Give the part a name.");
        if (clean.Length > MaxName) clean = clean[..MaxName].Trim();
        if (section != null)
        {
            if (section.Length is < 3 or > 64 || section.Any(p => p is not { Length: >= 2 } || !double.IsFinite(p[0]) || !double.IsFinite(p[1]) || Math.Abs(p[0]) > 2 || Math.Abs(p[1]) > 2))
                throw new UserFacingException("That cross-section can't be used.");
            section = section.Select(p => new[] { Math.Round(p[0], 5), Math.Round(p[1], 5) }).ToArray();
        }
        spec.Cockpit = null; spec.Decals?.Clear(); spec.References.Clear();
        spec.Fuselages.RemoveAll(f => f.Kind == FuselageSpec.MeshKind);       // its shape lives in the plane it came from
        if (Count(spec) == 0 && section == null) throw new UserFacingException("Nothing here can be kept as a part. A body from a converted plane has to be made editable first.");
        spec.Name = clean;
        var part = new SavedPart { Id = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant(), Name = clean, Spec = spec, Lead = section == null && lead is { Length: < 100 } ? lead : null, Section = section, SavedAt = DateTime.UtcNow };
        lock (_lock)
        {
            Directory.CreateDirectory(_dir);
            if (Directory.EnumerateFiles(_dir, "*.json").Count() >= MaxParts) throw new UserFacingException($"There are already {MaxParts} saved parts. Remove some first.");
            var file = FileFor(part.Id); var tmp = file + ".tmp";
            File.WriteAllText(tmp, OplanePackage.ToJson(part));
            File.Move(tmp, file, overwrite: true);
        }
        return part;
    }

    public SavedPart Load(string id)
    {
        lock (_lock)
        {
            var file = FileFor(id);
            if (!File.Exists(file)) throw new UserFacingException("That part wasn't found.", 404);
            try { return Read(file); }
            catch (Exception e) when (e is not UserFacingException) { throw new UserFacingException("That part's file is damaged."); }
        }
    }

    /// <summary>Every saved part by name; a damaged file is skipped.</summary>
    public List<SavedPart> List()
    {
        lock (_lock)
        {
            var list = new List<SavedPart>();
            if (!Directory.Exists(_dir)) return list;
            foreach (var file in Directory.EnumerateFiles(_dir, "*.json"))
                try { list.Add(Read(file)); } catch (Exception) { }
            return list.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(p => p.SavedAt).ToList();
        }
    }

    public void Remove(string id)
    {
        lock (_lock) { var file = FileFor(id); if (File.Exists(file)) File.Delete(file); }
    }

    private SavedPart Read(string file)
    {
        var p = OplanePackage.FromJson<SavedPart>(File.ReadAllText(file));
        if (!string.Equals(FileFor(p.Id), file, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("another part's id");
        p.Spec = PlaneSpec.Upgrade(p.Spec ?? new PlaneSpec());
        return p;
    }
}
