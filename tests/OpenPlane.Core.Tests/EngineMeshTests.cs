using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using Xunit;

namespace OpenPlane.Core.Tests;

/// <summary>What engines and propellers look like, in the builder and in the game.</summary>
public class EngineMeshTests
{
    private static EngineDef Jet(string type, double d, bool burner = false) => new() { Type = type, DiameterM = d, MaxThrustN = 50000, AfterburnerThrustN = burner ? 80000 : 0 };
    private static EngineDef Prop(double kw, double d) => new() { Type = "piston-prop", PowerKw = kw, PropDiameterM = d };

    [Theory]
    [InlineData("turbojet", 0.6, false)] [InlineData("turbojet", 1.0, true)] [InlineData("turbofan", 1.3, true)] [InlineData("turbofan", 2.4, false)] [InlineData("ramjet", 0.9, false)]
    public void AJetStaysInsideTheCasingItAlwaysHad(string type, double d, bool burner)
    {
        var e = Jet(type, d, burner);
        double half = System.Math.Max(1.2, d * 3) / 2;
        foreach (var m in new[] { EngineMesh.Body(e), EngineMesh.Turning(e) })
        {
            if (m == null) { Assert.Equal(EngineCurves.Ramjet, type); continue; }
            Sound(m);
            for (int i = 0; i < m.Vertices.Length; i += 3)
            {
                Assert.True(System.Math.Sqrt(m.Vertices[i] * m.Vertices[i] + m.Vertices[i + 1] * m.Vertices[i + 1]) <= d / 2 * 1.002, "wider than its casing");
                Assert.InRange(m.Vertices[i + 2], -half - 0.001, half + 0.001);
            }
        }
    }

    [Theory]
    [InlineData(75, 1.9, 2)] [InlineData(600, 2.4, 3)] [InlineData(1500, 2.7, 4)] [InlineData(8000, 4.2, 6)]
    public void MorePowerGetsMoreBlades(double kw, double d, int blades)
    {
        var e = Prop(kw, d);
        Assert.Equal(blades, EngineMesh.BladeCount(e));
        Assert.Null(EngineMesh.Body(e));
        var m = EngineMesh.Turning(e)!; Sound(m); Sound(EngineMesh.Spinner(e)!);
        double reach = 0; for (int i = 0; i < m.Vertices.Length; i += 3) reach = System.Math.Max(reach, System.Math.Sqrt(m.Vertices[i] * m.Vertices[i] + m.Vertices[i + 1] * m.Vertices[i + 1]));
        Assert.InRange(reach, d / 2 * 0.99, d / 2 * 1.01);
    }

    /// <summary>The game turns propellers clockwise seen from the seat, so the blade at the top has its front edge on the right and ahead.</summary>
    [Fact]
    public void ItsBladesBiteForward()
    {
        var m = EngineMesh.Turning(Prop(600, 2.4))!;
        double right = 0, left = 0; int nr = 0, nl = 0, cut = 8 * 5;   // the first blade points along +x: its sixth outline
        for (int k = cut; k < cut + 8; k++)
        {
            double y = m.Vertices[k * 3 + 1], z = m.Vertices[k * 3 + 2];
            if (y < 0) { right += z; nr++; } else if (y > 0) { left += z; nl++; }
        }
        // Along +x the blade moves down (-y): the edge there leads and lies further forward.
        Assert.True(right / nr > left / nl + 0.01, $"leading edge at {right / nr:0.000}, trailing edge at {left / nl:0.000}");
    }

    private static void Sound(MeshData m)
    {
        Assert.Equal(m.Triangles.Length / 3, m.TriangleMaterials!.Length);
        Assert.All(m.Triangles, t => Assert.InRange(t, 0, m.Vertices.Length / 3 - 1));
        Assert.All(m.TriangleMaterials, t => Assert.InRange(t, 0, EngineMesh.Materials().Count - 1));
        Assert.All(m.Vertices, v => Assert.True(float.IsFinite(v)));
    }

        /// <summary>An open end is a hole with a floor: watertight, inside the body, and it changes neither its drag nor its weight.</summary>
        [Theory]
        [InlineData(1.2, 0)]
        [InlineData(0, 0.8)]
        [InlineData(9, 0.5)]
        public void AnOpenEndIsAHoleInTheBody(double nose, double tail)
        {
            PlaneSpec Make(double a, double b)
            {
                var s = new PlaneSpec { Name = "Pod" };
                s.Fuselages.Add(new FuselageSpec
                {
                    Id = "f", Sides = 16, OpenNose = a, OpenTail = b, Position = new[] { 0, 0.4, 0.2 },
                    Rings = { new FuselageRing { Z = 3, Width = 0.9, Height = 0.7 }, new FuselageRing { Z = 1, Y = 0.1, Width = 1.2, Height = 1 }, new FuselageRing { Z = -2, Width = 1, Height = 0.8 }, new FuselageRing { Z = -4, Width = nose > 5 ? 0 : 0.6, Height = nose > 5 ? 0 : 0.6 } },
                });
                s.Materials.Add(new MaterialDef { Id = "red", Name = "Red" });
                return s;
            }
            var shut = DesignGenerator.Generate(Make(0, 0)); var open = DesignGenerator.Generate(Make(nose, tail));
            FuselageBody x = shut.Design.Fuselages[0], y = open.Design.Fuselages[0];
            Assert.Equal(x.FrontalArea, y.FrontalArea, 6);
            Assert.Equal(x.BoundsMin, y.BoundsMin); Assert.Equal(x.BoundsMax, y.BoundsMax);
            Assert.InRange(y.WettedArea, x.WettedArea - 1.2, x.WettedArea);
            var m = open.Meshes[0];
            Assert.Contains(1, m.TriangleMaterials);
            Assert.Equal("duct", DesignMaterials.ForSlot(open.Design, m, 1).Id);
            // Each edge is walked once each way: no gaps, and every face turned the right way.
            var at = new Dictionary<(int, int, int), int>(); var corner = new int[m.Vertices.Length / 3];
            for (int i = 0; i < corner.Length; i++)
            {
                var k = ((int)System.Math.Round(m.Vertices[i * 3] * 1e4), (int)System.Math.Round(m.Vertices[i * 3 + 1] * 1e4), (int)System.Math.Round(m.Vertices[i * 3 + 2] * 1e4));
                if (!at.TryGetValue(k, out corner[i])) at[k] = corner[i] = i;
            }
            var walks = new Dictionary<(int, int), int>();
            for (int i = 0; i < m.Triangles.Length; i++)
            {
                int a = corner[m.Triangles[i]], b = corner[m.Triangles[i / 3 * 3 + (i + 1) % 3]];
                walks[(a, b)] = walks.TryGetValue((a, b), out int n) ? n + 1 : 1;
            }
            foreach (var w in walks) Assert.Equal(w.Value, walks.TryGetValue((w.Key.Item2, w.Key.Item1), out int back) ? back : 0);
        }
}
