using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;
using OpenPlane.Core.Physics;
using Xunit;

namespace OpenPlane.Core.Tests;

/// <summary>What a helicopter's rotors look like, and that two of them side by side never meet.</summary>
public class RotorMeshTests
{
    private static RotorDef Main(int blades, double radius = 7, string head = "auto", string tip = "swept", string direction = "ccw") => new()
    { Role = RotorDef.Main, Axis = [0, 1, 0], Position = [0, 2, 0], RadiusM = radius, Blades = blades, ChordM = radius * 0.07, Rpm = 290, Direction = direction, Look = new RotorLook { Head = head, Tip = tip } };

    private static IEnumerable<Vec3> Points(MeshData m) => Enumerable.Range(0, m.Vertices.Length / 3).Select(i => new Vec3(m.Vertices[i * 3], m.Vertices[i * 3 + 1], m.Vertices[i * 3 + 2]));
    private static void Sound(MeshData? m, int materials)
    {
        Assert.NotNull(m); Assert.NotEmpty(m!.Triangles); Assert.All(m.Vertices, v => Assert.True(float.IsFinite(v)));
        Assert.All(m.Triangles, t => Assert.InRange(t, 0, m.Vertices.Length / 3 - 1)); Assert.Equal(m.Triangles.Length / 3, m.TriangleMaterials!.Length); Assert.All(m.TriangleMaterials, t => Assert.InRange(t, 0, materials - 1));
    }

    [Theory]
    [InlineData(2, "auto")] [InlineData(3, "hinged")] [InlineData(4, "plates")] [InlineData(5, "hinged")] [InlineData(6, "cap")] [InlineData(4, "seesaw")]
    public void EveryHeadHasItsPartsAndItsBladesReachTheRadius(int blades, string head)
    {
        foreach (string tip in new[] { "square", "swept", "rounded", "wide" })
        {
            var r = Main(blades, 7, head, tip); var (still, turning, set) = RotorMesh.All(r, 1.1, 0.8); int n = RotorMesh.Materials(r).Count;
            Sound(still, n); Sound(turning, n); Sound(set, n);
            double reach = Points(set!).Max(p => System.Math.Sqrt(p.X * p.X + p.Y * p.Y)), root = Points(set!).Min(p => System.Math.Sqrt(p.X * p.X + p.Y * p.Y));
            Assert.InRange(reach, 6.97, 7.06); Assert.InRange(root, RotorMesh.RootM(r) * 0.98, RotorMesh.RootM(r) * 1.05);
            // The grips hold the blades: the head reaches past where they begin.
            Assert.True(Points(turning!).Max(p => System.Math.Sqrt(p.X * p.X + p.Y * p.Y)) > RotorMesh.RootM(r));
            // They hang at rest, and the mast goes down to the skin.
            Assert.InRange(Points(set!).Min(p => p.Z), -0.75, -0.2); Assert.InRange(Points(still!).Min(p => p.Z), -1.35, -1.09);
        }
    }

    [Fact]
    public void TheLeadingEdgeGoesFirst()
    {
        foreach (string way in new[] { "ccw", "cw" })
        {
            var r = Main(4, direction: way); var blade = Points(RotorMesh.Blade(r)!).Where(p => p.X > 3 && p.X < 5).ToList();
            // A quarter of the chord is ahead of the blade's axis, three quarters behind; ahead is where the rotor turns to.
            double most = blade.Max(p => p.Y * RotorMesh.Sense(r)), least = blade.Min(p => p.Y * RotorMesh.Sense(r));
            Assert.InRange(most / r.ChordM, 0.2, 0.3); Assert.InRange(least / r.ChordM, -0.8, -0.65);
        }
    }

    [Fact]
    public void TailRotorsFansAndSlotsHaveTheirOwnShapes()
    {
        var tail = new RotorDef { Role = RotorDef.Tail, Axis = [1, 0, 0], Position = [0.35, 2, -9], RadiusM = 1.4, Blades = 4, ChordM = 0.24, Rpm = 1400 };
        var (gearbox, head, blades) = RotorMesh.All(tail, 0.6, 0); int n = RotorMesh.Materials(tail).Count; Sound(gearbox, n); Sound(head, n); Sound(blades, n);
        Assert.InRange(Points(blades!).Max(p => System.Math.Sqrt(p.X * p.X + p.Y * p.Y)), 1.38, 1.43);
        var fan = new RotorDef { Role = RotorDef.Fan, Axis = [1, 0, 0], Position = [0, 2, -9], RadiusM = 0.7, Blades = 11, ChordM = 0.12, Rpm = 3000 };
        var ducted = RotorMesh.All(fan, 0.6, 0); Sound(ducted.still, n); Sound(ducted.head, n); Sound(ducted.blades, n);
        Assert.Equal((null, null, null), RotorMesh.All(new RotorDef { Role = RotorDef.Notar, RadiusM = 0.4 }, 0.6, 0));
    }

    [Fact]
    public void TwoOverlappingRotorsInStepNeverMeet()
    {
        RotorDef At(double z, double y, string way, double start) { var r = Main(3, 7.5, direction: way); r.Position = [0, y, z]; r.Look!.StartDeg = start; return r; }
        var front = At(4.5, 2, "ccw", 0);
        Assert.True(BladeClearance.Gap(front, At(-5, 2.9, "cw", 0)) > 0.6);           // (geared together; three blades each: a gap faces the other rotor already)
        Assert.True(BladeClearance.Gap(front, At(-5, 2, "cw", 60)) < 0.25);            // (blades pointing at each other at the same height)
        Assert.True(BladeClearance.Gap(front, At(-5, 2.1, "ccw", 60)) < 0.25);         // (turning the same way: not in step)
        foreach (int n in new[] { 3, 4, 5, 6 })                                         // (as the "Tandem pair" button sets them: half a gap further with an even number)
        {
            RotorDef Of(double z, double y, string way, double start) { var r = At(z, y, way, start); r.Blades = n; return r; }
            double good = n % 2 == 0 ? 180.0 / n : 0, bad = n % 2 == 0 ? 0 : 180.0 / n;
            Assert.True(BladeClearance.Gap(Of(4.5, 2, "ccw", 0), Of(-5, 2.9, "cw", good)) > 0.3, $"{n} blades"); Assert.True(BladeClearance.Gap(Of(4.5, 2, "ccw", 0), Of(-5, 2, "cw", bad)) < 0.25, $"{n} blades, not in step");
        }
        Assert.Null(BladeClearance.Gap(front, At(-12, 2, "cw", 0)));                   // (discs apart)
    }

    [Fact]
    public void TheLookStaysOutOfFilesThatHaveNoneAndSurvivesTheWayBack()
    {
        var s = Templates.AttackHelicopter(); Assert.DoesNotContain("\"look\"", OplanePackage.ToJson(DesignGenerator.Generate(s).Design));
        s.Rotors[0].Look = new RotorLook { Head = RotorLook.Plates, TipColor = [0.8, 0.5, 0.1], StartDeg = 20 };
        var d = DesignGenerator.Generate(s).Design; Assert.Equal(RotorLook.Plates, d.Rotors[0].Look!.Head); Assert.Equal(20, d.Rotors[0].Look!.StartDeg); Assert.NotNull(d.Rotors[0].Look!.TipColor); Assert.Null(d.Rotors[1].Look);
    }
}
