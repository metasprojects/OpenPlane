using System.Security.Cryptography;
using System.Text.RegularExpressions;
using OpenPlane.Core.Design;
using OpenPlane.Core.Engines;

namespace OpenPlane.App.Services;

/// <summary>An engine the player made in the engine builder and kept.</summary>
public sealed class SavedEngine
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>A jet; null for an engine with a propeller.</summary>
    public JetDesign? Design { get; set; }
    /// <summary>The easy answers it came from; null once it was changed part by part.</summary>
    public JetAsk? Ask { get; set; }
    /// <summary>An engine with a propeller; null for a jet.</summary>
    public PropDesign? PropDesign { get; set; }
    public PropAsk? PropAsk { get; set; }
    /// <summary>A ramjet or a rocket; null for the others.</summary>
    public RamDesign? RamDesign { get; set; }
    public RamAsk? RamAsk { get; set; }
    public RocketDesign? RocketDesign { get; set; }
    public RocketAsk? RocketAsk { get; set; }
    public DateTime SavedAt { get; set; }
}

/// <summary>The player's own engines, one small file each in OpenPlane's data folder ("My engines").</summary>
public sealed class EngineStore
{
    public const int MaxEngines = 500, MaxName = 40;
    private static readonly Regex IdPattern = new("^[a-f0-9]{16}$", RegexOptions.CultureInvariant);
    private readonly string _dir;
    private readonly object _lock = new();

    public EngineStore(AppPaths paths) { _dir = paths.EnginesDir; }

    private string FileFor(string? id) => id != null && IdPattern.IsMatch(id) ? Path.Combine(_dir, id + ".json") : throw new UserFacingException("That engine wasn't found.", 404);

    /// <summary>Keeps an engine. With the id of one that is kept already it takes that one's place; otherwise a name that is taken gets a number.</summary>
    public SavedEngine Save(string? id, string? name, JetDesign? design, JetAsk? ask, PropDesign? prop = null, PropAsk? propAsk = null, RamDesign? ram = null, RamAsk? ramAsk = null, RocketDesign? rocket = null, RocketAsk? rocketAsk = null)
    {
        // (one engine is one thing: the last kind given counts)
        if (rocket != null) ram = null; if (ram != null || rocket != null) { prop = null; design = null; } if (prop != null) design = null;
        if (design == null && prop == null && ram == null && rocket == null) throw new UserFacingException("There is no engine to save.");
        var clean = Regex.Replace(name ?? "", @"\s+", " ").Trim();
        if (clean.Length == 0) throw new UserFacingException("Give the engine a name.");
        if (clean.Length > MaxName) clean = clean[..MaxName].Trim();
        lock (_lock)
        {
            var all = List();
            var old = id == null ? null : all.FirstOrDefault(e => e.Id == id);
            if (old == null && all.Count >= MaxEngines) throw new UserFacingException($"There are already {MaxEngines} saved engines. Remove some first.");
            bool Taken(string n) => all.Any(e => e.Id != old?.Id && string.Equals(e.Name, n, StringComparison.CurrentCultureIgnoreCase));
            string free = clean;
            for (int i = 2; Taken(free); i++) { var tail = " " + i; free = clean[..Math.Min(clean.Length, MaxName - tail.Length)].TrimEnd() + tail; }
            var made = new SavedEngine { Id = old?.Id ?? Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant(), Name = free, Design = design?.Sane(), Ask = design == null ? null : ask, RamDesign = ram?.Sane(), RamAsk = ram == null ? null : ramAsk, RocketDesign = rocket?.Sane(), RocketAsk = rocket == null ? null : rocketAsk, PropDesign = prop?.Sane(), PropAsk = prop != null ? propAsk : null, SavedAt = DateTime.UtcNow };
            Directory.CreateDirectory(_dir);
            var file = FileFor(made.Id); var tmp = file + ".tmp";
            File.WriteAllText(tmp, OplanePackage.ToJson(made));
            File.Move(tmp, file, overwrite: true);
            return made;
        }
    }

    /// <summary>Every kept engine by name; a damaged file is skipped.</summary>
    public List<SavedEngine> List()
    {
        lock (_lock)
        {
            var list = new List<SavedEngine>();
            if (!Directory.Exists(_dir)) return list;
            foreach (var file in Directory.EnumerateFiles(_dir, "*.json"))
                try
                {
                    var e = OplanePackage.FromJson<SavedEngine>(File.ReadAllText(file));
                    if (e.Design == null && e.PropDesign == null && e.RamDesign == null && e.RocketDesign == null || !string.Equals(FileFor(e.Id), file, StringComparison.OrdinalIgnoreCase)) continue;
                    e.Design = e.Design?.Sane(); e.PropDesign = e.PropDesign?.Sane(); e.RamDesign = e.RamDesign?.Sane(); e.RocketDesign = e.RocketDesign?.Sane(); list.Add(e);
                }
                catch (Exception) { }
            return list.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
    }

    public void Remove(string id) { lock (_lock) { var file = FileFor(id); if (File.Exists(file)) File.Delete(file); } }
}
