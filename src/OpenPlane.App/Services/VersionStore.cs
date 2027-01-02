using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using OpenPlane.Core.Design;

namespace OpenPlane.App.Services;

/// <summary>An earlier version of a plane: when the player saved it, when it was set aside (the stamp) and the size of its file. Times in UTC.</summary>
public sealed record PlaneVersion(string Stamp, DateTime SavedAt, DateTime KeptAt, long Bytes);

/// <summary>
/// Copies of plane files from just before each save, so a player can go back. They lie in OpenPlane's data folder, one folder for
/// each plane (by the plane's own id, so a new name keeps its history), outside the planes folder the game loads.
/// The newest <see cref="KeepNewest"/> stay, and after those the last one of each day for <see cref="KeepDays"/> days.
/// </summary>
public sealed class VersionStore
{
    public const int KeepNewest = 30;
    public const int KeepDays = 30;
    public const long MaxBytesPerPlane = 300L << 20;
    public const long MaxBytesAll = 1L << 30;
    /// <summary>Space that always stays free on the disk.</summary>
    public const long LeaveFree = 500L << 20;
    private const string NoteName = "plane.txt";
    private const string StampFormat = "yyyyMMdd-HHmmss-fff";

    private static readonly Regex StampPattern = new(@"^\d{8}-\d{6}-\d{3}$", RegexOptions.CultureInvariant);
    private readonly AppPaths _paths;
    private readonly Func<string, long> _free;
    private readonly Func<DateTime> _now;
    private readonly long _maxPlane, _maxAll;
    private readonly object _lock = new();

    public VersionStore(AppPaths paths, Func<string, long>? freeBytes = null, Func<DateTime>? now = null, long maxPlane = MaxBytesPerPlane, long maxAll = MaxBytesAll)
    {
        _paths = paths; _free = freeBytes ?? FreeBytes; _now = now ?? (() => DateTime.UtcNow); _maxPlane = maxPlane; _maxAll = maxAll;
    }

    /// <summary>
    /// Sets a copy of the file aside. Null when that worked (or this exact file is already the newest version); otherwise a sentence
    /// for the player. It never throws: a save goes on without it.
    /// </summary>
    public string? Keep(string? planeId, string file)
    {
        if (FolderFor(planeId) is not string folder || !File.Exists(file)) return null;
        lock (_lock)
        {
            string? part = null;
            try
            {
                Directory.CreateDirectory(folder);
                long size = new FileInfo(file).Length;
                if (Files(folder).FirstOrDefault() is FileInfo newest && newest.Length == size && Hash(newest.FullName) == Hash(file)) return null;
                if (_free(folder) - size < LeaveFree) return "The disk is almost full, so no earlier version was kept this time. Your plane is saved.";
                var at = _now();
                string target;
                do { target = Path.Combine(folder, at.ToString(StampFormat, CultureInfo.InvariantCulture) + OplanePackage.Extension); at = at.AddMilliseconds(1); } while (File.Exists(target));
                part = target + ".part";
                File.Copy(file, part, overwrite: true);
                File.SetLastWriteTimeUtc(part, File.GetLastWriteTimeUtc(file));   // (when it was saved)
                File.Move(part, target);
                part = null;
                Thin(folder);
                return null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (part != null) try { File.Delete(part); } catch { }
                return $"No earlier version was kept this time ({e.Message}). Your plane is saved.";
            }
        }
    }

    /// <summary>A plane's earlier versions, newest first.</summary>
    public IReadOnlyList<PlaneVersion> List(string? planeId)
    {
        if (FolderFor(planeId) is not string folder || !Directory.Exists(folder)) return Array.Empty<PlaneVersion>();
        lock (_lock) return Files(folder).Select(f => new PlaneVersion(Path.GetFileNameWithoutExtension(f.Name), f.LastWriteTimeUtc, TimeOf(f), f.Length)).ToList();
    }

    /// <summary>The file of one version, or null when there is none like it.</summary>
    public string? PathFor(string? planeId, string? stamp)
    {
        if (stamp == null || !StampPattern.IsMatch(stamp) || FolderFor(planeId) is not string folder) return null;
        var file = Path.Combine(folder, stamp + OplanePackage.Extension);
        return File.Exists(file) ? file : null;
    }

    /// <summary>Notes which file a plane lives in, so its versions are found even when that file can't be read any more.</summary>
    public void Remember(string? planeId, string file)
    {
        if (FolderFor(planeId) is not string folder || !Directory.Exists(folder)) return;
        try { File.WriteAllText(Path.Combine(folder, NoteName), Path.GetFullPath(file)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The plane id a file was last known by; null when it has no earlier versions.</summary>
    public string? KeyForFile(string file)
    {
        if (!Directory.Exists(_paths.VersionsDir)) return null;
        var full = Path.GetFullPath(file);
        foreach (var folder in Directory.GetDirectories(_paths.VersionsDir))
            try { if (string.Equals(File.ReadAllText(Path.Combine(folder, NoteName)), full, StringComparison.OrdinalIgnoreCase)) return Path.GetFileName(folder); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return null;
    }

    private string? FolderFor(string? planeId) => OplanePackage.SanitizeId(planeId) is string id ? Path.Combine(_paths.VersionsDir, id) : null;

    private static List<FileInfo> Files(string folder) =>
        new DirectoryInfo(folder).GetFiles("*" + OplanePackage.Extension).Where(f => StampPattern.IsMatch(Path.GetFileNameWithoutExtension(f.Name)))
            .OrderByDescending(f => f.Name, StringComparer.Ordinal).ToList();

    private static DateTime TimeOf(FileInfo f) =>
        DateTime.TryParseExact(Path.GetFileNameWithoutExtension(f.Name), StampFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var t) ? t : f.LastWriteTimeUtc;

    /// <summary>Drops what is over the numbers and sizes above, oldest first; the plane's newest version always stays.</summary>
    private void Thin(string folder)
    {
        var files = Files(folder);
        var limit = _now().Date.AddDays(-KeepDays);
        var days = new HashSet<DateTime>(files.Take(KeepNewest).Select(f => TimeOf(f).Date));
        var keep = files.Take(KeepNewest).ToList();
        foreach (var f in files.Skip(KeepNewest))
            if (TimeOf(f).Date >= limit && days.Add(TimeOf(f).Date)) keep.Add(f);   // (newest first, so this is the day's last)
        long sum = 0;
        var left = new List<FileInfo>();
        foreach (var f in keep) { sum += f.Length; if (left.Count == 0 || sum <= _maxPlane) left.Add(f); else break; }
        foreach (var f in files.Except(left)) TryDelete(f);

        var newest = left.Count > 0 ? left[0].FullName : "";
        var all = Directory.GetDirectories(_paths.VersionsDir).SelectMany(Files).OrderBy(f => f.Name, StringComparer.Ordinal).ToList();
        long total = all.Sum(f => f.Length);
        foreach (var f in all)
        {
            if (total <= _maxAll) break;
            if (f.FullName == newest) continue;
            long size = f.Length;
            if (TryDelete(f)) total -= size;
        }
    }

    private static bool TryDelete(FileInfo f) { try { f.Delete(); return true; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; } }

    private static string Hash(string file) { using var s = File.OpenRead(file); return Convert.ToHexString(SHA256.HashData(s)); }

    private static long FreeBytes(string folder)
    {
        try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!).AvailableFreeSpace; }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return long.MaxValue; }   // (a network folder: no way to know)
    }
}
