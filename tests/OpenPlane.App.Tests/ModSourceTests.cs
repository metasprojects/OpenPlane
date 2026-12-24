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
}
