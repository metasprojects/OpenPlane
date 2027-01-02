using System.Diagnostics;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using Xunit;
using Xunit.Abstractions;

namespace OpenPlane.App.Tests;

/// <summary>"Find a tool" (F3): the matching in js/builder/findtool.js, run in Node.js, and that every command has a name to find it by.</summary>
public class FindToolTests
{
    private readonly ITestOutputHelper _out;
    public FindToolTests(ITestOutputHelper output) { _out = output; }

    private static string Js(string file) => Path.Combine(TestPaths.RepoRoot, "src", "OpenPlane.App", "wwwroot", "js", file);

    [Fact]
    public void FindsToolsByNameByOtherWordsAndWithATypo()
    {
        var dir = TestPaths.NewScratch("find");
        try
        {
            var script = Path.Combine(dir, "run.mjs");
            File.WriteAllText(script, $$"""
                import { findTools, oneTypo } from '{{new Uri(Js("builder/findtool.js")).AbsoluteUri}}';
                const tools = [
                  { id: 'undo', label: 'Undo', group: 'General' }, { id: 'mirrorPart', label: 'Mirror on the other side', group: 'Object' }, { id: 'extrude', label: 'Extrude', group: 'Edit' },
                  { id: 'roundEdges', label: 'Round these edges', group: 'Edit' }, { id: 'paint', label: 'Paint the plane', group: 'Object' }, { id: 'viewFront', label: 'Front view', group: 'View' },
                  { id: 'add:Wheel', label: 'Wheel', group: 'Add' }, { id: 'part:gear:1', label: 'Nose wheel', group: 'On this plane', part: true },
                ];
                const first = (t, last) => findTools(tools, t, last)[0]?.id ?? null, all = (t, last) => findTools(tools, t, last).map(x => x.id);
                console.log(JSON.stringify({
                  mir: first('mir'), bevel: first('bevel'), extrud: first('extrud'), swapped: first('exturde'), symmetric: first('symmetric'), camo: first('CAMO'), two: first('view front'),
                  wheel: all('wheel'), nothing: all('zzzz'), short: all('xy'), empty: all('', ['paint', 'gone', 'extrude']), accents: first('extrudé'),
                  typo: [oneTypo('extrude', 'extrude'), oneTypo('extrude', 'extrde'), oneTypo('extrude', 'exxtrude'), oneTypo('extrude', 'ectrude'), oneTypo('extrude', 'etxrude'), oneTypo('extrude', 'xetrued'), oneTypo('extrude', 'ext')],
                }));
                """);
            string text;
            try
            {
                using var p = Process.Start(new ProcessStartInfo("node", $"\"{script}\"") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false })!;
                text = p.StandardOutput.ReadToEnd();
                var err = p.StandardError.ReadToEnd();
                p.WaitForExit(60000);
                Assert.True(p.ExitCode == 0, err);
            }
            catch (System.ComponentModel.Win32Exception) { _out.WriteLine("Node.js isn't installed; skipped."); return; }
            var r = JObject.Parse(text);
            Assert.Equal("mirrorPart", (string?)r["mir"]);
            Assert.Equal("mirrorPart", (string?)r["symmetric"]);
            Assert.Equal("roundEdges", (string?)r["bevel"]);
            Assert.Equal("extrude", (string?)r["extrud"]);
            Assert.Equal("extrude", (string?)r["swapped"]);
            Assert.Equal("extrude", (string?)r["accents"]);
            Assert.Equal("paint", (string?)r["camo"]);
            Assert.Equal("viewFront", (string?)r["two"]);
            Assert.Equal(new[] { "add:Wheel", "part:gear:1" }, r["wheel"]!.Values<string>());
            Assert.Empty(r["nothing"]!);
            Assert.Empty(r["short"]!);
            // Nothing typed: the last used first, no doubles, and no parts of the plane.
            Assert.Equal(new[] { "paint", "extrude", "undo", "mirrorPart", "roundEdges", "viewFront", "add:Wheel" }, r["empty"]!.Values<string>());
            Assert.Equal(new[] { true, true, true, true, true, false, false }, r["typo"]!.Values<bool>());
        }
        finally { TestPaths.TryDelete(dir); }
    }

    /// <summary>A name imported from a module that doesn't export it stops the whole page, and only a browser says so.</summary>
    [Fact]
    public void EveryImportExists()
    {
        var root = Js("");
        var exports = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        HashSet<string> Exports(string file)
        {
            if (exports.TryGetValue(file, out var known)) return known;
            var text = File.ReadAllText(file);
            var names = new HashSet<string>(Regex.Matches(text, @"^export (?:default )?(?:async )?(?:function\*?|const|let|var|class) +([\w$]+)", RegexOptions.Multiline).Select(m => m.Groups[1].Value));
            foreach (Match m in Regex.Matches(text, @"^export \{([^}]*)\}", RegexOptions.Multiline))
                foreach (var part in m.Groups[1].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)) names.Add(Regex.Split(part, @"\s+as\s+")[^1]);
            // "export const A = 1, B = 2;" exports both.
            foreach (Match line in Regex.Matches(text, @"^export (?:const|let) .*$", RegexOptions.Multiline))
                foreach (Match m in Regex.Matches(line.Value, @", ([\w$]+) = ")) names.Add(m.Groups[1].Value);
            return exports[file] = names;
        }
        int seen = 0;
        var missing = new List<string>();
        foreach (var file in Directory.GetFiles(root, "*.js", SearchOption.AllDirectories))
            foreach (Match m in Regex.Matches(File.ReadAllText(file), @"^import \{([^}]*)\} from '(\.[^']+)';", RegexOptions.Multiline))
            {
                var from = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, m.Groups[2].Value));
                if (!File.Exists(from)) { missing.Add($"{Path.GetFileName(file)}: no file {m.Groups[2].Value}"); continue; }
                if (from.Contains("vendor", StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var part in m.Groups[1].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                {
                    seen++;
                    var name = Regex.Split(part, @"\s+as\s+")[0];
                    if (!Exports(from).Contains(name)) missing.Add($"{Path.GetFileName(file)}: {name} isn't in {m.Groups[2].Value}");
                }
            }
        Assert.True(seen > 150, $"{seen} imports");
        Assert.Empty(missing);
    }

    /// <summary>Every command of the builder has a label and a group, and every extra word list belongs to something that exists.</summary>
    [Fact]
    public void EveryCommandCanBeFound()
    {
        var build = File.ReadAllText(Js("screens/build.js"));
        var ids = Regex.Matches(build, @"^  cmd\('([^']+)'", RegexOptions.Multiline).Select(m => m.Groups[1].Value).ToList();
        ids.AddRange(new[] { "combine-join", "combine-cut", "combine-overlap" }); Assert.Contains("cmd(`combine-${op}`", build);   // made in a loop
        Assert.True(ids.Count > 60, $"{ids.Count} commands");
        foreach (Match m in Regex.Matches(build, @"^  cmd\('([^']+)', \{ (.{0,120})", RegexOptions.Multiline))
            Assert.Matches(@"^label: '.+', group: '\w+'", m.Groups[2].Value);
        var words = File.ReadAllText(Js("builder/findtool.js"));
        words = words.Substring(words.IndexOf("WORDS = {", StringComparison.Ordinal), words.IndexOf("\n};", StringComparison.Ordinal) - words.IndexOf("WORDS = {", StringComparison.Ordinal));
        var defaults = File.ReadAllText(Js("builder/defaults.js"));
        foreach (Match m in Regex.Matches(words, @"(?:^  |', )(?:'([^']+)'|(\w+)): '"))
        {
            var key = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
            Assert.True(ids.Contains(key) || build.Contains($"label: '{key}'") || defaults.Contains($"label: '{key}'"), $"\"{key}\" in WORDS is neither a command nor an Add menu entry");
        }
    }
}
