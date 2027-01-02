using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;
using Xunit;
using Xunit.Abstractions;

namespace OpenPlane.Core.Tests
{
    /// <summary>Lighter copies of dense models keep their shape, their borders, their materials and their pictures; edits keep them on the faces they don't touch.</summary>
    public class MeshSimplifierTests
    {
        private readonly ITestOutputHelper _out;
        public MeshSimplifierTests(ITestOutputHelper o) { _out = o; }

        /// <summary>A ball of radius 1 with its picture wrapped round it (a seam from pole to pole).</summary>
        private static PolyMesh Ball(int around, int down, bool picture = false)
        {
            var m = new PolyMesh(); if (picture) m.FaceUvs = new List<double[]?>();
            int At(int i, int j) => j == 0 ? 0 : j == down ? 1 : 2 + (j - 1) * around + i % around;
            m.Vertices.Add(new Vec3(0, 1, 0)); m.Vertices.Add(new Vec3(0, -1, 0));
            for (int j = 1; j < down; j++)
                for (int i = 0; i < around; i++)
                {
                    double a = 2 * System.Math.PI * i / around, b = System.Math.PI * j / down;
                    m.Vertices.Add(new Vec3(System.Math.Sin(b) * System.Math.Cos(a), System.Math.Cos(b), System.Math.Sin(b) * System.Math.Sin(a)));
                }
            void Face(params (int i, int j)[] c)
            {
                m.Faces.Add(c.Select(p => At(p.i, p.j)).ToArray());
                m.FaceUvs?.Add(c.SelectMany(p => new[] { (double)p.i / around, 1 - (double)p.j / down }).ToArray());
            }
            for (int j = 0; j < down; j++)
                for (int i = 0; i < around; i++)
                {
                    if (j < down - 1) Face((i, j), (i + 1, j + 1), (i, j + 1));
                    if (j > 0) Face((i, j), (i + 1, j), (i + 1, j + 1));
                }
            return m;
        }

        /// <summary>A flat sheet of n x n squares, one metre a side, with its picture straight on it; the right half in another material when asked.</summary>
        private static PolyMesh Sheet(int n, bool halves = false, Func<double, double, double>? height = null)
        {
            var m = new PolyMesh { FaceUvs = new List<double[]?>(), FaceMaterials = new List<int>() };
            for (int j = 0; j <= n; j++) for (int i = 0; i <= n; i++) m.Vertices.Add(new Vec3((double)i / n, height?.Invoke((double)i / n, (double)j / n) ?? 0, (double)j / n));
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                {
                    int a = j * (n + 1) + i; var c = new[] { a, a + n + 1, a + n + 2, a + 1 };
                    m.Faces.Add(c); m.FaceMaterials.Add(halves && i >= n / 2 ? 1 : 0);
                    m.FaceUvs.Add(c.SelectMany(v => new[] { m.Vertices[v].X, m.Vertices[v].Z }).ToArray());
                }
            return m;
        }

        [Fact]
        public void SphereKeepsItsShape()
        {
            var ball = Ball(100, 101);
            Assert.Equal(20000, ShapeMesh.TriangleCount(ball.Faces));
            var small = MeshSimplifier.Reduce(ball, 2000);
            Assert.InRange(small.Faces.Count, 1900, 2000);
            Assert.Equal(0, ShapeMesh.OpenEdges(small));
            Assert.All(small.Vertices, v => Assert.InRange(v.Length, 0.995, 1.005));
            // (A face's middle lies a little inside, as on any ball of so many flat faces.)
            Assert.All(small.Faces, f => Assert.InRange(ShapeMesh.Centroid(small, f).Length, 0.985, 1.005));
            // (2,000 even flat faces with their corners on the ball hold 0.995 of it, so that is the best there is.)
            Assert.InRange(ShapeMesh.SignedVolume(small) / ShapeMesh.SignedVolume(ball), 0.985, 1.002);
        }

        [Fact]
        public void ItStopsWhereTheShapeWouldSuffer()
        {
            var ball = Ball(100, 101);
            int fine = MeshSimplifier.Reduce(ball, 10, 0.0005).Faces.Count, rough = MeshSimplifier.Reduce(ball, 10, 0.01).Faces.Count;
            _out.WriteLine($"{fine} {rough}");
            Assert.True(fine > rough * 2 && rough > 40, $"{fine} {rough}");
        }

        [Fact]
        public void BoxStaysABox()
        {
            var box = ShapeMesh.Primitive("box", new double[] { 2, 1, 3 });
            for (int i = 0; i < 4; i++)
            {
                // Cut finer without moving anything.
                var (v, f) = (new List<Vec3>(box.Vertices), new List<int[]>()); var mid = new Dictionary<(int, int), int>();
                int Mid(int a, int b) { var k = a < b ? (a, b) : (b, a); if (!mid.TryGetValue(k, out int at)) { mid[k] = at = v.Count; v.Add((box.Vertices[a] + box.Vertices[b]) / 2); } return at; }
                foreach (var c in box.Faces)
                {
                    int m = v.Count; v.Add(ShapeMesh.Centroid(box, c));
                    for (int k = 0; k < c.Length; k++) f.Add(new[] { c[k], Mid(c[k], c[(k + 1) % c.Length]), m, Mid(c[(k + c.Length - 1) % c.Length], c[k]) });
                }
                box = new PolyMesh { Vertices = v, Faces = f };
            }
            Assert.Equal(3072, ShapeMesh.TriangleCount(box.Faces));
            var small = MeshSimplifier.Reduce(box, 12);
            Assert.Equal(12, small.Faces.Count);
            Assert.Equal(8, small.Vertices.Count);
            Assert.Equal(6, ShapeMesh.SignedVolume(small), 6);
        }

        [Fact]
        public void BorderStays()
        {
            var small = MeshSimplifier.Reduce(Sheet(40, height: (x, z) => 0.05 * System.Math.Sin(6 * x) * System.Math.Sin(5 * z)), 200);
            Assert.InRange(small.Faces.Count, 100, 200);
            var (min, max) = ShapeMesh.Bounds(small.Vertices);
            Assert.Equal(0, min.X, 6); Assert.Equal(1, max.X, 6); Assert.Equal(0, min.Z, 6); Assert.Equal(1, max.Z, 6);
            // Seen from above it is still the whole square.
            double area = small.Faces.Sum(f => System.Math.Abs(ShapeMesh.Newell(small, f).Y));
            Assert.Equal(1, area, 3);
        }

        [Fact]
        public void SeamStays()
        {
            var small = MeshSimplifier.Reduce(Sheet(40, halves: true), 20);
            Assert.InRange(small.Faces.Count, 4, 20);
            for (int f = 0; f < small.Faces.Count; f++)
            {
                double x = ShapeMesh.Centroid(small, small.Faces[f]).X;
                Assert.Equal(x > 0.5 ? 1 : 0, small.FaceMaterials![f]);
                for (int k = 0; k < 3; k++)
                {
                    var p = small.Vertices[small.Faces[f][k]];
                    Assert.Equal(p.X, small.FaceUvs![f]![k * 2], 3); Assert.Equal(p.Z, small.FaceUvs[f]![k * 2 + 1], 3);
                }
            }
            Assert.Equal(0.5, Enumerable.Range(0, small.Faces.Count).Where(f => small.FaceMaterials![f] == 1).Sum(f => System.Math.Abs(ShapeMesh.Newell(small, small.Faces[f]).Y)), 6);
        }

        [Fact]
        public void PictureStaysPutOnABall()
        {
            var small = MeshSimplifier.Reduce(Ball(80, 40, picture: true), 1000);
            double worst = 0;
            for (int f = 0; f < small.Faces.Count; f++)
                for (int k = 0; k < 3; k++)
                {
                    var p = small.Vertices[small.Faces[f][k]].Normalized; double u = small.FaceUvs![f]![k * 2], v = small.FaceUvs[f]![k * 2 + 1];
                    double height = 1 - System.Math.Acos(System.Math.Max(-1, System.Math.Min(1, p.Y))) / System.Math.PI, turn = System.Math.Atan2(p.Z, p.X) / (2 * System.Math.PI);
                    double along = System.Math.Abs(u - turn - System.Math.Round(u - turn)) * System.Math.Sqrt(1 - p.Y * p.Y);
                    worst = System.Math.Max(worst, System.Math.Max(System.Math.Abs(v - height), System.Math.Abs(p.Y) > 0.97 ? 0 : along));
                    Assert.InRange(u, -0.01, 1.02);
                }
            _out.WriteLine($"{small.Faces.Count} faces, worst place off by {worst:0.0000} of the picture");
            Assert.True(worst < 0.02, worst.ToString());
        }

        [Fact]
        public void DamagedMeshesAreFine()
        {
            var random = new Random(3); var m = new PolyMesh { FaceUvs = new List<double[]?>(), FaceMaterials = new List<int>() };
            for (int i = 0; i < 300; i++) m.Vertices.Add(new Vec3(random.NextDouble(), random.NextDouble(), i % 7 == 0 ? 0 : random.NextDouble()));
            for (int i = 0; i < 900; i++)
            {
                var c = new[] { random.Next(300), random.Next(300), random.Next(300) };
                if (c.Distinct().Count() < 3) continue;
                m.Faces.Add(c); m.FaceMaterials.Add(i % 3); m.FaceUvs.Add(i % 5 == 0 ? null : new double[] { 0, 0, 1, 0, 0, 1 });
            }
            var small = MeshSimplifier.Reduce(m, 100);
            Assert.Equal(small.Faces.Count, small.FaceUvs!.Count);
            Assert.All(small.Faces, f => Assert.All(f, i => Assert.InRange(i, 0, small.Vertices.Count - 1)));
            Assert.Empty(MeshSimplifier.Reduce(new PolyMesh(), 10).Faces);
            Assert.Single(MeshSimplifier.Reduce(new PolyMesh { Vertices = new List<Vec3> { Vec3.Zero, Vec3.Zero, Vec3.Zero }, Faces = new List<int[]> { new[] { 0, 1, 2 } } }, 0).Faces);
        }

        [Fact]
        public void AMillionTrianglesInTime()
        {
            var big = Ball(1000, 501, picture: true);
            Assert.Equal(1000000, big.Faces.Count);
            var time = Stopwatch.StartNew();
            var small = MeshSimplifier.Reduce(big, 100000);
            _out.WriteLine($"{time.Elapsed.TotalSeconds:0.0} s, {small.Faces.Count} faces");
            Assert.InRange(small.Faces.Count, 95000, 100000);
            Assert.All(small.Vertices, v => Assert.InRange(v.Length, 0.999, 1.001));
            Assert.True(time.Elapsed.TotalSeconds < 40, time.Elapsed.ToString());   // (about 20 on a Steam Deck by itself)
        }

        // ------------------------------------------------------------------ edits

        /// <summary>A box with a material for each face and the picture on every one.</summary>
        private static PolyMesh Marked()
        {
            var m = ShapeMesh.Primitive("box", new double[] { 2, 2, 2 });
            m.FaceMaterials = Enumerable.Range(0, 6).ToList();
            m.FaceUvs = Enumerable.Range(0, 6).Select(i => (double[]?)new double[] { i, 0, i + 1, 0, i + 1, 1, i, 1 }).ToList();
            return m;
        }

        public static IEnumerable<object[]> Edits => new (string, Func<PolyMesh, MeshOpResult>)[]
        {
            ("extrude", m => ShapeMesh.ExtrudeFaces(m, new[] { 2 })), ("inset", m => ShapeMesh.InsetFaces(m, new[] { 1, 4 })),
            ("loop cut", m => ShapeMesh.LoopCut(m, m.Faces[0][0], m.Faces[0][1], 2)), ("merge", m => ShapeMesh.Merge(m, new[] { m.Faces[0][0], m.Faces[0][1] })),
            ("merge near", m => ShapeMesh.MergeByDistance(m, 0.01)), ("delete", m => ShapeMesh.Delete(m, "faces", null, null, new[] { 0, 3 })),
            ("delete points", m => ShapeMesh.Delete(m, "verts", new[] { m.Faces[0][0] }, null, null)), ("smooth", m => ShapeMesh.SubdivideApply(m)),
            ("outward", m => ShapeMesh.RecalculateOutward(m)), ("flip", m => ShapeMesh.Flip(m, new[] { 5 })),
        }.Select(e => new object[] { e.Item1, e.Item2 });

        [Theory]
        [MemberData(nameof(Edits))]
        public void UntouchedFacesKeepMaterialAndPicture(string name, Func<PolyMesh, MeshOpResult> edit)
        {
            var before = Marked(); var r = edit(Marked()); var after = r.Mesh;
            Assert.True(after.Faces.Count > 0, name);
            Assert.Equal(after.Faces.Count, r.FaceFrom.Count);
            Assert.Equal(after.Faces.Count, after.FaceMaterials!.Count);
            Assert.Equal(after.Faces.Count, after.FaceUvs!.Count);
            for (int f = 0; f < after.Faces.Count; f++)
            {
                int from = r.FaceFrom[f];
                Assert.Equal(from, after.FaceMaterials[f]);      // (each face had its own number for a material)
                var uv = after.FaceUvs[f]!;
                Assert.Equal(after.Faces[f].Length * 2, uv.Length);
                for (int k = 0; k < after.Faces[f].Length; k++)
                {
                    Assert.InRange(uv[k * 2], from - 1e-9, from + 1 + 1e-9);        // still on its own part of the picture
                    Assert.InRange(uv[k * 2 + 1], -1e-9, 1 + 1e-9);
                    var p = after.Vertices[after.Faces[f][k]];
                    int same = Array.FindIndex(before.Faces[from], v => Vec3.Distance(before.Vertices[v], p) < 1e-9);
                    if (same >= 0) { Assert.Equal(before.FaceUvs![from]![same * 2], uv[k * 2], 9); Assert.Equal(before.FaceUvs[from]![same * 2 + 1], uv[k * 2 + 1], 9); }
                }
            }
        }

        [Fact]
        public void AFixedBodyMadeEditableKeepsThem()
        {
            var shape = new ShapeSpec { MaterialIds = new List<string?> { "a", "b", "c", "d", "e", "f" } };
            Marked().WriteTo(shape);
            var mesh = ShapeMesh.ToMeshData(shape);
            var back = ShapeMesh.FromMesh(mesh);
            Assert.Equal(8, back.Vertices.Count);
            Assert.Equal(12, back.Faces.Count);
            Assert.Equal(Enumerable.Range(0, 12).Select(i => i / 2), back.FaceMaterials);
            for (int f = 0; f < 12; f++) Assert.All(Enumerable.Range(0, 3), k => Assert.InRange(back.FaceUvs![f]![k * 2], f / 2, f / 2 + 1));
        }
    }
}
