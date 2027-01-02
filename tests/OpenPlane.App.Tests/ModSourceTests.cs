using Xunit;
using System.Text.RegularExpressions;

namespace OpenPlane.App.Tests;

/// <summary>
/// Checks on the mod's source that can't run outside the game. A plane the player flies has its parts off its root, so a
/// search below the plane misses everything on a part. That left radar screens blank, the threat page on CLEAR and a jet's
/// RPM dial at 0 up to 0.2.2: cockpit code looks things up through LivePlane instead.
/// </summary>
public class ModSourceTests
{
    [Theory]
    [InlineData("CockpitDisplays.cs")]
    [InlineData("CockpitWorking.cs")]
    [InlineData("DesignVisuals.cs")]
    public void Cockpit_code_finds_things_on_a_flying_plane_through_LivePlane(string file)
    {
        var text = File.ReadAllText(Path.Combine(TestPaths.RepoRoot, "src", "OpenPlane.Mod", file));
        Assert.Contains("LivePlane.", text);
        var bad = Regex.Matches(text, @"GetComponentInParent<Aircraft>|\b(_aircraft|a|x)[!?]?\.GetComponents?InChildren<[^>]+>");
        Assert.True(bad.Count == 0, $"{file} searches below the plane's root: {string.Join(", ", bad.Select(m => m.Value))}");
    }

    private static string Mod(string file) => File.ReadAllText(Path.Combine(TestPaths.RepoRoot, "src", "OpenPlane.Mod", file)).Replace("\r\n", "\n");

    /// <summary>Everything for two rotors and the built-in gun is reached from the helicopter's steps only, which no plane goes through.</summary>
    [Fact]
    public void Planes_never_reach_the_helicopter_rotors()
    {
        var builder = Mod("PlaneBuilder.cs");
        Assert.Single(Regex.Matches(builder, @"\bApplyHelicopter\("));
        Assert.Matches(@"if \(design\.IsHelicopter\(\)\)\n\s*\{\n\s*ApplyHelicopter\([^\n]*\n[^\n]*\n\s*return;\n\s*\}", builder);
        foreach (var path in Directory.GetFiles(Path.Combine(TestPaths.RepoRoot, "src", "OpenPlane.Mod"), "*.cs"))
        {
            var name = Path.GetFileName(path);
            if (name is "RotorPairs.cs" or "HelicopterBuilder.cs") continue;
            var hit = Regex.Match(File.ReadAllText(path), @"\b(RotorPairRig|RotorPair|RotorSet|FitRotorShafts|SetBlades|FitRotors|HelicopterGun|StandAlone|StandsOnItsFeet)\b");
            Assert.False(hit.Success, $"{name} uses {hit.Value}");
        }
        // The rig is a part of the helicopter itself: nothing of the game is patched for it, so stock aircraft and planes run the game's own code.
        Assert.DoesNotContain("Harmony", Mod("RotorPairs.cs"));
        // On from 1.0 on, under a new name, so that an old settings file with the old "off" in it doesn't hide them.
        Assert.Matches(@"Helicopters = Config\.Bind\(""Planes"", ""Helicopters"", true\b", Mod("Plugin.cs"));
    }

    /// <summary>One rotor goes through the same lines as before; only two rotors on a stock helicopter with two shafts branch off.</summary>
    [Fact]
    public void A_plane_with_a_leg_for_each_wheel_keeps_its_gear()
    {
        // Legs are made only from GearMatch.Copies, which is empty then (GearMatchTests), and nothing else changes without them.
        Assert.Contains("foreach (var (from, wheel) in GearMatch.Copies(picks", Mod("OwnGear.cs"));
        Assert.Contains("if (extra.Count == 0) return 0;", Mod("LegCopies.cs"));
        Assert.Contains("if (copies.Count == 0) return;", Mod("LegCopies.cs"));
    }

    [Fact]
    public void One_rotor_keeps_its_own_fit()
    {
        var text = Mod("HelicopterBuilder.cs");
        // One branch for three rotors or more, one for two, and both leave.
        Assert.Equal(2, Regex.Matches(text, @"\bFitRotorShafts\(").Count);
        Assert.Contains("if (shafts.Count > 1 && RotorPair.Of(", text);
        Assert.Contains("if (shafts.Count > 1 && RotorSet.Of(", text);
        foreach (Match fit in Regex.Matches(text, @"\bFitRotorShafts\(")) Assert.Contains("return;", text[fit.Index..][..200]);
    }

    /// <summary>A rotor drawn with as many blades as the stock one has is left as it is, and no blade is added without giving each its part.</summary>
    [Fact]
    public void Blades_are_only_changed_when_the_number_is_another()
    {
        var text = Mod("RotorPairs.cs");
        Assert.Contains("if (drawn < 1 || stock.Count == 0 || n == stock.Count) return;", text);
        foreach (var number in new[] { "liftNumber", "dragBase", "dragExponent", "bladeMass", "flapSpringUp", "flapSpringDown", "flapDamp" }) Assert.Contains($"s.{number} *= each;", text);
    }
}
