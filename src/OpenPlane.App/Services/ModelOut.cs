using OpenPlane.Core.Builder.Models;
using OpenPlane.Core.Design;

namespace OpenPlane.App.Services;

/// <summary>Saves a plane for other programs: one .glb, or a folder for a game engine.</summary>
public static class ModelOut
{
    public const string Glb = "glb", Engine = "engine", FlightGear = "flightgear";
    /// <summary>How much of the triangles the two lighter copies keep.</summary>
    private const double Light = 0.4, Far = 0.12;

    public sealed record Saved(string Path, IReadOnlyList<SavedFile> Files, IReadOnlyList<string> Notes);
    public sealed record SavedFile(string Name, long Bytes, int Triangles);

    /// <param name="over">Writes over the file from before (Blender's folder: one file for each plane).</param>
    public static Saved Save(string planeFile, string folder, string? kind, bool over = false)
    {
        if (string.IsNullOrWhiteSpace(folder)) throw new UserFacingException("Choose a folder to save the model in.");
        var contents = OplanePackage.Read(planeFile);
        try { Directory.CreateDirectory(folder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { throw new UserFacingException($"OpenPlane can't use the folder \"{folder}\": {e.Message}"); }
        var name = FlyoutLibrary.Sanitize(contents.Design.Name);
        var plane = PlaneModel.Of(contents.Design, contents.Meshes, contents.DecalImages);
        var files = new List<SavedFile>();
        void Put(string path, ModelScene scene)
        {
            var bytes = GltfWriter.Write(scene, PlaneModel.Mark);
            File.WriteAllBytes(path, bytes);
            files.Add(new SavedFile(Path.GetFileName(path), bytes.Length, PlaneModel.Triangles(scene)));
        }
        switch ((kind ?? Glb).Trim().ToLowerInvariant())
        {
            case Glb:
                var file = over ? Path.Combine(folder, name + ".glb") : Free(folder, name, ".glb");
                Put(file, plane.Scene);
                return new Saved(file, files, plane.Notes);
            case Engine:
                var into = Free(folder, name + " for game engines", "");
                Directory.CreateDirectory(into);
                Put(Path.Combine(into, name + ".glb"), plane.Scene);
                Put(Path.Combine(into, name + " (lighter).glb"), plane.Lighter(Light));
                Put(Path.Combine(into, name + " (far away).glb"), plane.Lighter(Far, 0.3));
                Put(Path.Combine(into, name + " (collision).glb"), CollisionModel.Of(contents.Design, contents.Meshes));
                File.WriteAllText(Path.Combine(into, "Read me.txt"), ReadMe(name, contents.Design, files, plane));
                return new Saved(into, files, plane.Notes);
            case FlightGear:
                if (FlightGearData.WhyNot(contents.Design) is string no) throw new UserFacingException(no);
                var pack = FlightGearPack.Of(contents.Design, contents.Meshes, plane.Scene);
                var hangar = Free(folder, name + " for FlightGear", "");
                foreach (var (at, bytes) in pack.Files)
                {
                    var to = Path.Combine(hangar, pack.Id, at.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                    File.WriteAllBytes(to, bytes);
                }
                files.Add(new SavedFile(pack.Id, pack.Files.Values.Sum(b => (long)b.Length), PlaneModel.Triangles(plane.Scene)));
                var said = pack.Notes.Concat(plane.Notes).ToList();
                File.WriteAllText(Path.Combine(hangar, "Read me.txt"), FlightGearReadMe(name, pack.Id, contents.Design, said));
                return new Saved(hangar, files, said);
            default: throw new UserFacingException("OpenPlane doesn't know that kind of export.");
        }
    }

    /// <summary>A name in the folder that nothing has yet.</summary>
    private static string Free(string folder, string name, string extension)
    {
        var path = Path.Combine(folder, name + extension);
        for (int i = 2; File.Exists(path) || Directory.Exists(path); i++) path = Path.Combine(folder, $"{name} {i}{extension}");
        return path;
    }

    private static string FlightGearReadMe(string name, string id, AircraftDesign d, IEnumerable<string> notes) => string.Join("\r\n", new[]
    {
        d.Name + (string.IsNullOrWhiteSpace(d.Author) ? "" : " by " + d.Author) + ", made with OpenPlane" + (PlaneModel.CraftBy(d) is string by ? $" from a Flyout craft by {by}" : ""), "",
        "To fly it in FlightGear (free, flightgear.org):",
        "1. In FlightGear's launcher open Add-ons and, under \"Additional aircraft folders\", add this folder:",
        $"   the one this file is in (\"{name} for FlightGear\"), not the \"{id}\" folder inside it.",
        $"2. Choose \"{d.Name}\" under Aircraft and press Fly!", "",
        "Its weight, lift, drag, thrust and fuel are OpenPlane's own numbers. A flight computer flies what the stick asks for: let go and the",
        "plane keeps its path. Full throttle lights the afterburner, if it has one. It has no cockpit instruments and no sound of its own.",
    }.Concat(notes)) + "\r\n";

    private static string ReadMe(string name, AircraftDesign d, List<SavedFile> files, PlaneModel plane) => string.Join("\r\n", new[]
    {
        d.Name + (string.IsNullOrWhiteSpace(d.Author) ? "" : " by " + d.Author) + ", made with OpenPlane" + (PlaneModel.CraftBy(d) is string by ? $" from a Flyout craft by {by}" : ""), "",
        $"{files[0].Name}: the whole plane, {files[0].Triangles:N0} triangles, with its paint.",
        $"{files[1].Name}: for a little farther away, {files[1].Triangles:N0} triangles.",
        $"{files[2].Name}: for far away, {files[2].Triangles:N0} triangles.",
        $"{files[3].Name}: simple shapes for collisions. Godot makes collision shapes of them by itself.",
        plane.Scene.Clips.Any(c => c.Name == "Gear up") ? "The ones called Wheel are its wheels with the gear down: switch them off while the gear is up." : "The ones called Wheel or Skid are what it stands on.", "",
        "Sizes are in metres. The nose points along +Z, up is +Y (Blender turns that to -Y and +Z by itself).",
        "Every moving part turns about its own X axis, at its hinge. Where an angle is limited, the part's extras say so.",
        plane.Scene.Clips.Count > 0 ? "Movements: " + string.Join(", ", plane.Scene.Clips.Select(c => c.Name)) + "." : "Nothing on this plane moves.",
        "Unity needs its free glTFast package to open .glb files.",
    }.Concat(plane.Notes)) + "\r\n";
}
