using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Builder.Models;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;
using OpenPlane.Core.Physics;
using Xunit;

namespace OpenPlane.Core.Tests;

using Math = System.Math;

public class FlightGearTests
{
    public static TheoryData<string> Planes() { var t = new TheoryData<string>(); foreach (var x in Templates.All.Where(x => x.Create().Wings.Count > 0)) t.Add(x.Id); return t; }

    private static (GeneratedPlane plane, FlightGearPack pack) Pack(string id)
    {
        var made = DesignGenerator.Generate(Templates.All.First(t => t.Id == id).Create(), new List<MeshData>());
        return (new GeneratedPlane(made.Design, made.Meshes), FlightGearPack.Of(made.Design, made.Meshes, PlaneModel.Of(made.Design, made.Meshes).Scene));
    }
    private sealed record GeneratedPlane(AircraftDesign Design, IList<MeshData> Meshes);
    private static void Near(double expected, double actual, double within) => Assert.True(Math.Abs(expected - actual) <= within, $"{actual} isn't within {within} of {expected}");
    private static double D(string s) => double.Parse(s.Trim(), CultureInfo.InvariantCulture);
    private static XDocument Xml(FlightGearPack p, string path) => XDocument.Parse(Encoding.UTF8.GetString(p.Files[path]));

    [Theory, MemberData(nameof(Planes))]
    public void APlaneFliesAndMovesThereAsItDoesHere(string id) { var (plane, pack) = Pack(id); TheFlightDataIsThePlanes(plane, pack); PartsMoveTheWayTheyDoOnThePlane(pack); }

    private static void TheFlightDataIsThePlanes(GeneratedPlane plane, FlightGearPack pack)
    {
        var fdm = Xml(pack, pack.Id + ".xml").Root!; var r = FlightModel.Analyze(plane.Design, plane.Meshes);
        Near(r.EmptyMassKg, D(fdm.Element("mass_balance")!.Element("emptywt")!.Value), 0.1); Near(r.FuelMassKg, D(fdm.Descendants("contents").Single().Value), 0.1);
        Near(r.WingAreaM2, D(fdm.Descendants("wingarea").Single().Value), 0.01);
        // With its fuel on, it balances where the app says (JSBSim counts backwards from the nose).
        double empty = -D(fdm.Element("mass_balance")!.Element("location")!.Element("x")!.Value), fuel = -D(fdm.Descendants("tank").Single().Element("location")!.Element("x")!.Value);
        Near(r.CenterOfMass[2], (empty * r.EmptyMassKg + fuel * r.FuelMassKg) / r.GrossMassKg, 0.01);
        Assert.Equal(plane.Design.Gear.Count, fdm.Descendants("contact").Count(c => (string?)c.Attribute("type") == "BOGEY"));

        // Every engine's file is there and gives the app's thrust standing still; every control does something.
        var engines = fdm.Descendants("engine").Select(e => Xml(pack, $"Engines/{(string?)e.Attribute("file")}.xml").Root!).ToList();
        Assert.Equal(plane.Design.Engines.Count, engines.Count);
        Near(plane.Design.Engines.Sum(e => Performance.ThrustOf(e, 0, 0, false)), engines.Sum(e => D(e.Element("milthrust")!.Value)), 1);
        var data = FlightGearData.Of(plane.Design, plane.Meshes, "x");
        Assert.True(data.PitchPower > 0.05 && data.RollPower > 0.01 && data.YawPower > 0.002, $"{data.PitchPower} {data.RollPower} {data.YawPower}");
        Assert.True(data.RollDamping < 0 && data.PitchDamping < 0 && data.YawDamping < 0); Assert.InRange(data.LiftSlope, 1.5, 6.3); Assert.InRange(data.StallAngle * 180 / Math.PI, 10, 45);

        // JSBSim wants the rows of a table in order, and numbers only.
        foreach (var t in fdm.Descendants("tableData").Concat(engines.SelectMany(e => e.Descendants("tableData"))))
        {
            var rows = t.Value.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Where(x => x.Length > 1).ToList();
            var firsts = rows.Where(x => x.Length == rows[^1].Length).Select(x => D(x[0])).ToList();
            for (int i = 1; i < firsts.Count; i++) Assert.True(firsts[i] > firsts[i - 1], $"{firsts[i - 1]} then {firsts[i]} in {t.Value}");
        }
        // Each condition of a switch stands on a line of its own, or JSBSim leaves it out.
        foreach (var line in fdm.Descendants("test").SelectMany(t => t.Value.Split('\n', StringSplitOptions.RemoveEmptyEntries)).Where(l => l.Trim().Length > 0)) Assert.Equal(3, line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.DoesNotContain("NaN", fdm.ToString()); Assert.DoesNotContain("Infinity", fdm.ToString());
    }

    private static void PartsMoveTheWayTheyDoOnThePlane(FlightGearPack pack)
    {
        var points = Ac(Encoding.ASCII.GetString(pack.Files[$"Models/{pack.Id}.ac"]));
        var moves = Xml(pack, $"Models/{pack.Id}.xml").Descendants("animation").Where(a => a.Element("type")!.Value == "rotate").ToList();
        Assert.NotEmpty(moves);
        foreach (var a in moves)
        {
            string part = a.Element("object-name")!.Value, by = a.Element("property")!.Value; Assert.True(points.ContainsKey(part), part);
            if (points[part].Count == 0) continue;
            // The back edge of the surface, turned as far as the property at 1 turns it (right hand rule about the axis, x back, y right, z up).
            var axis = a.Element("axis")!; Vec3 p1 = new(D(axis.Element("x1-m")!.Value), D(axis.Element("y1-m")!.Value), D(axis.Element("z1-m")!.Value)), p2 = new(D(axis.Element("x2-m")!.Value), D(axis.Element("y2-m")!.Value), D(axis.Element("z2-m")!.Value));
            double full = D(a.Descendants("entry").OrderBy(e => D(e.Element("ind")!.Value)).Last().Element("dep")!.Value) * Math.PI / 180;
            var edge = points[part].OrderByDescending(p => p.X).First(); var u = (p2 - p1).Normalized; var v = edge - p1;
            var goes = v * Math.Cos(full) + Vec3.Cross(u, v) * Math.Sin(full) + u * (Vec3.Dot(u, v) * (1 - Math.Cos(full))) - v;
            string what = $"{part} by {by}: {goes}"; bool tail = edge.X > 0;
            if (by.EndsWith("flap-pos-norm") && part.Contains("flap")) Assert.True(goes.Z < -0.01, what);                                // down
            else if (by.EndsWith("pitch-pos-norm") && tail && !part.Contains("canard", StringComparison.OrdinalIgnoreCase)) Assert.True(goes.Z > 0.005, what);   // stick back: up
            else if (by.EndsWith("roll-pos-norm") && Math.Abs(goes.Z) > 0.005) Assert.True(goes.Z * edge.Y > 0, what);                    // stick right: right one up, left one down
            else if (by.EndsWith("yaw-pos-norm") && tail && Math.Abs(goes.Y) > 0.01 && !part.Contains("split")) Assert.True(goes.Y > 0, what);   // right pedal: to the right
        }
    }

    /// <summary>The points of every named group of an AC3D file, in FlightGear's axes (x back, y right, z up).</summary>
    private static Dictionary<string, List<Vec3>> Ac(string text)
    {
        var found = new Dictionary<string, List<Vec3>>(); var lines = text.Split('\n'); string group = ""; bool isGroup = false; int kids = 0, groups = 0;
        Assert.Equal("AC3Db", lines[0]);
        for (int i = 1; i < lines.Length; i++)
        {
            var w = lines[i].Split(' ', StringSplitOptions.RemoveEmptyEntries); if (w.Length == 0) continue;
            if (w[0] == "OBJECT") { isGroup = w[1] == "group"; if (w[1] != "world") groups++; }
            else if (w[0] == "name" && isGroup) { group = lines[i][6..^1]; Assert.True(found.TryAdd(group, new List<Vec3>()), group + " is there twice"); }
            else if (w[0] == "numvert") { int n = int.Parse(w[1]); for (int k = 0; k < n; k++) { var p = lines[++i].Split(' '); found[group].Add(new Vec3(D(p[0]), -D(p[2]), D(p[1]))); } }
            else if (w[0] == "kids") kids += int.Parse(w[1]);
        }
        Assert.Equal(groups, kids);
        return found;
    }

    [Fact]
    public void HelicoptersAreToldWhy()
    {
        var made = DesignGenerator.Generate(Templates.Helicopters[0].Create(), new List<MeshData>());
        Assert.Contains("helicopters", FlightGearData.WhyNot(made.Design)); Assert.Equal("op-5-sabrewing", FlightGearPack.IdOf(" OP-5 \"Sabrewing\"")); Assert.Equal("plane", FlightGearPack.IdOf("???"));
    }
}
