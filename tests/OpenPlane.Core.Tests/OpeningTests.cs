using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;
using OpenPlane.Core.Skin;
using Xunit;

namespace OpenPlane.Core.Tests
{
    /// <summary>Windows and holes: cut out of the body, nothing lost and nothing left hanging in the air.</summary>
    public class OpeningTests
    {
        private static PlaneSpec Tube(params OpeningSpec[] openings)
        {
            var s = Templates.Find("bomber")!.Create();
            s.Shapes.Clear(); s.Decals.Clear();
            s.Fuselages.Clear();
            FuselageRing R(double z, double d) => new FuselageRing { Z = z, Width = d, Height = d, Roundness = 1 };
            s.Fuselages.Add(new FuselageSpec { Id = "body", Name = "Body", Sides = 24, Rings = new List<FuselageRing> { R(8, 0.6), R(5, 2.6), R(-5, 2.6), R(-9, 0.8) } });
            s.Openings = openings.ToList();
            return s;
        }

        private static OpeningSpec One(string kind = OpeningSpec.Window) => new OpeningSpec { Id = "w", Name = "Window", Kind = kind, Position = new[] { 1.3, 0.1, 2 }, Normal = new double[] { 1, 0, 0 }, WidthM = 0.4, HeightM = 0.5 };

        private static double Area(MeshData m, Func<int, bool>? slot = null)
        {
            double sum = 0;
            for (int t = 0; t + 2 < m.Triangles.Length; t += 3)
            {
                int s = t / 3 < m.TriangleMaterials.Length ? m.TriangleMaterials[t / 3] : 0, mat = m.Materials != null && s < m.Materials.Length ? m.Materials[s] : s == 0 ? -1 : -2;
                if (slot != null && !slot(mat)) continue;
                Vec3 P(int k) { int i = m.Triangles[t + k] * 3; return new Vec3(m.Vertices[i], m.Vertices[i + 1], m.Vertices[i + 2]); }
                sum += Vec3.Cross(P(1) - P(0), P(2) - P(0)).Length / 2;
            }
            return sum;
        }

        private static int Material(GeneratedPlane p, string id) => p.Design.Materials.FindIndex(m => m.Id == id);

        [Fact]
        public void AWindowIsCutOutOfTheSkinAndNothingIsLost()
        {
            var plain = DesignGenerator.Generate(Tube(), new List<MeshData>());
            var o = One(); o.FrameM = 0;
            var p = DesignGenerator.Generate(Tube(o), new List<MeshData>());
            Assert.Equal(plain.Meshes.Count, p.Meshes.Count);
            int pane = Material(p, "window-pane");
            Assert.True(pane >= 0);
            double before = Area(plain.Meshes[0]), after = Area(p.Meshes[0]), glass = Area(p.Meshes[0], m => m == pane);
            Assert.Equal(before, after, 4);
            var line = SkinOpenings.Outline(o.WidthM, o.HeightM, o.Corners, 0, 0);
            double flat = Enumerable.Range(0, line.Count).Sum(i => { var a = line[i]; var b = line[(i + 1) % line.Count]; return (a[0] * b[1] - b[0] * a[1]) / 2; });
            Assert.InRange(glass, flat * 0.999, flat * 1.1);
            Assert.DoesNotContain(p.Notes, n => n.ItemId == "w");
        }

        /// <summary>A wheel well cuts the belly, not the door that lies over it.</summary>
        [Theory]
        [InlineData(MotionDef.Gear, true)]
        [InlineData(MotionDef.Bay, true)]
        [InlineData(null, false)]
        public void ADoorOverAWellStaysWhole(string? driver, bool whole)
        {
            var o = One(OpeningSpec.Hole); o.FrameM = 0; o.DepthM = 0.3;
            var s = Tube(o);
            var door = new ShapeSpec
            {
                Id = "door", Name = "Door", Source = "mesh", Position = new[] { 1.305, 0.1, 2.0 },
                Vertices = new[] { -1, 1 }.SelectMany(z => new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) }.Select(c => new[] { c.Item1 * 0.006, c.Item2 * 0.4, z * 0.4 })).ToList(),
                Faces = new List<int[]> { new[] { 0, 3, 2, 1 }, new[] { 4, 5, 6, 7 }, new[] { 0, 1, 5, 4 }, new[] { 2, 3, 7, 6 }, new[] { 1, 2, 6, 5 }, new[] { 0, 4, 7, 3 } },
            };
            if (driver != null) door.Motion = new MotionDef { Driver = driver };
            s.Shapes.Add(door);
            var with = DesignGenerator.Generate(s, new List<MeshData>());
            s.Openings.Clear();
            var plain = DesignGenerator.Generate(s, new List<MeshData>());
            var a = with.Meshes.Single(m => m.Name == "Door"); var b = plain.Meshes.Single(m => m.Name == "Door");
            Assert.Equal(whole, a.Triangles.Length == b.Triangles.Length);
        }

        [Fact]
        public void AHoleHasWallsAndAFloorAndFacesIn()
        {
            var o = One(OpeningSpec.Hole); o.FrameM = 0; o.DepthM = 0.3; o.Corners = 0;
            var p = DesignGenerator.Generate(Tube(o), new List<MeshData>());
            int dark = Material(p, "duct");
            var m = p.Meshes[0];
            double inside = Area(m, x => x == dark);
            Assert.InRange(inside, 0.4 * 0.5 + 2 * 0.25 * 0.9, 0.4 * 0.5 + 2 * 0.35 * 0.9);
            // Its floor lies 0.3 m in, and looks out.
            double floor = 0;
            for (int t = 0; t < m.Triangles.Length; t += 3)
            {
                if (m.Materials![m.TriangleMaterials[t / 3]] != dark) continue;
                Vec3 P(int k) { int i = m.Triangles[t + k] * 3; return new Vec3(m.Vertices[i], m.Vertices[i + 1], m.Vertices[i + 2]); }
                var n = Vec3.Cross(P(1) - P(0), P(2) - P(0));
                Assert.True(P(0).X < 1.31 && P(0).X > 0.9);
                if (n.X / System.Math.Max(1e-12, n.Length) > 0.99) floor += n.Length / 2;
                else { var mid = (P(0) + P(1) + P(2)) / 3; Assert.True(Vec3.Dot(n, new Vec3(0, 0.1 - mid.Y, 2 - mid.Z)) > 0, "a wall faces outwards"); }
            }
            Assert.Equal(0.2, floor, 3);
        }

        [Fact]
        public void ARowFollowsTheSkinOnBothSides()
        {
            var o = One(); o.Count = 14; o.SpacingM = 0.6; o.Mirror = true; o.Position = new[] { 1.3, 0.1, 4.5 }; o.WidthM = 0.26; o.HeightM = 0.36;
            var p = DesignGenerator.Generate(Tube(o), new List<MeshData>());
            Assert.DoesNotContain(p.Notes, n => n.ItemId == "w");
            int pane = Material(p, "window-pane");
            var m = p.Meshes[0];
            var xs = Enumerable.Range(0, m.Triangles.Length / 3).Where(t => m.Materials![m.TriangleMaterials[t]] == pane).Select(t => m.Vertices[m.Triangles[t * 3] * 3]).ToList();
            Assert.Contains(xs, x => x > 0.5); Assert.Contains(xs, x => x < -0.5);
            Assert.Equal(Area(m, x => x == pane) / 28, Area(DesignGenerator.Generate(Tube(new OpeningSpec { Id = "w", Position = new[] { 1.3, 0.1, 4.5 }, FrameM = 0 }), new List<MeshData>()).Meshes[0], x => x >= 0), 2);
        }

        [Fact]
        public void OneThatIsNotOnABodySaysSo()
        {
            var o = One(); o.Position = new double[] { 5, 0, 0 };
            var p = DesignGenerator.Generate(Tube(o), new List<MeshData>());
            Assert.Contains(p.Notes, n => n.ItemId == "w" && n.Level == "warning" && n.Message.Contains("isn't on a body"));
            Assert.Equal(DesignGenerator.Generate(Tube(), new List<MeshData>()).Meshes[0].Triangles, p.Meshes[0].Triangles);
        }

        [Fact]
        public void TheFrameLiesOnTheSkinRoundIt()
        {
            var o = One(); o.FrameM = 0.04; o.FrameMaterialId = "trim";
            var s = Tube(o); s.Materials.Add(new MaterialDef { Id = "trim", Name = "Trim", Color = new[] { 0.2, 0.2, 0.2, 1 } });
            var p = DesignGenerator.Generate(s, new List<MeshData>());
            int trim = Material(p, "trim"); var m = p.Meshes[0]; int seen = 0;
            for (int t = 0; t < m.Triangles.Length; t++)
            {
                if (m.Materials![m.TriangleMaterials[t / 3]] != trim) continue;
                int i = m.Triangles[t] * 3; double r = System.Math.Sqrt(m.Vertices[i] * m.Vertices[i] + m.Vertices[i + 1] * m.Vertices[i + 1]);
                Assert.InRange(r, 1.27, 1.32); seen++;
            }
            Assert.True(seen > 60);
        }

        [Fact]
        public void PaintStaysWhereItWas()
        {
            var o = One(); o.Kind = OpeningSpec.Hole; o.FrameM = 0;
            PlaneSpec Painted(PlaneSpec s) { s.PaintSheet = new string('a', 40) + ".png"; s.Fuselages[0].PaintArea = new PaintArea { Right = new[] { 0.1, 0.1, 0.9, 0.9 } }; return s; }
            var a = DesignGenerator.Generate(Painted(Tube()), new List<MeshData>()).Meshes[0]; var b = DesignGenerator.Generate(Painted(Tube(o)), new List<MeshData>()).Meshes[0];
            Assert.NotNull(b.Uvs); Assert.Equal(b.Vertices.Length / 3 * 2, b.Uvs!.Length);
            // The sheet's area that is in use shrinks by about the hole's share of the skin, and no corner leaves the sheet's area.
            double Sheet(MeshData m) { double sum = 0; for (int t = 0; t < m.Triangles.Length; t += 3) { double U(int k) => m.Uvs![m.Triangles[t + k] * 2]; double V(int k) => m.Uvs![m.Triangles[t + k] * 2 + 1]; if (U(0) >= 0 && U(1) >= 0 && U(2) >= 0) sum += System.Math.Abs((U(1) - U(0)) * (V(2) - V(0)) - (U(2) - U(0)) * (V(1) - V(0))) / 2; } return sum; }
            double lost = 1 - Sheet(b) / Sheet(a), share = 0.18 / Area(a);
            Assert.InRange(lost, share * 0.5, share * 2);
            Assert.All(b.Uvs, u => Assert.True(u == -1 || (u >= 0.0999f && u <= 0.9001f)));
        }

        [Theory]
        [InlineData(0.02, 0.02, 0, 0, 0)]
        [InlineData(3, 0.1, 1, 0.7, 1)]
        [InlineData(0.4, 1.2, 0.5, -0.7, -1)]
        [InlineData(0.4, 0.4, 1, 0, 0)]
        [InlineData(0.8, 0.5, 0.25, 0.4, -0.6)]
        public void EveryOutlineIsConvex(double w, double h, double corners, double taper, double lean)
        {
            var line = SkinOpenings.Outline(w, h, corners, taper, lean);
            Assert.True(line.Count >= 4);
            for (int i = 0; i < line.Count; i++)
            {
                double[] a = line[i], b = line[(i + 1) % line.Count], c = line[(i + 2) % line.Count];
                Assert.True((b[0] - a[0]) * (c[1] - b[1]) - (b[1] - a[1]) * (c[0] - b[0]) > -1e-7, $"corner {i + 1} of {line.Count} turns in");
            }
        }

        [Fact]
        public void APlaneFullOfWindowsIsMadeQuickly()
        {
            var many = Enumerable.Range(0, 8).Select(i => new OpeningSpec { Id = "r" + i, Name = "Row " + i, Position = new[] { 1.3 * System.Math.Cos(i * 0.15), 1.3 * System.Math.Sin(i * 0.15), 4.6 }, Normal = new[] { System.Math.Cos(i * 0.15), System.Math.Sin(i * 0.15), 0 }, WidthM = 0.12, HeightM = 0.12, Count = 25, SpacingM = 0.35, Mirror = true }).ToArray();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var p = DesignGenerator.Generate(Tube(many), new List<MeshData>());
            Assert.True(watch.ElapsedMilliseconds < 6000, $"{watch.ElapsedMilliseconds} ms for 400 windows");
            Assert.DoesNotContain(p.Notes, n => n.Message.Contains("left out"));
        }
    }
}
