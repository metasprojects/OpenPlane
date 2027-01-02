using System;
using System.Diagnostics;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Builder.Models;
using OpenPlane.Core.Math;
using Xunit;

namespace OpenPlane.Core.Tests
{
    /// <summary>Big models stay quick to work with: the time grows with the model, not with its square.</summary>
    public class ModelSpeedTests
    {
        /// <summary>A ball of rings by rings * 2 squares, each cut in two.</summary>
        private static ModelMesh Ball(int rings)
        {
            var m = new ModelMesh(); int round = rings * 2;
            for (int r = 0; r <= rings; r++)
                for (int k = 0; k < round; k++)
                {
                    double a = System.Math.PI * r / rings, b = 2 * System.Math.PI * k / round;
                    m.Points.Add(new Vec3(System.Math.Sin(a) * System.Math.Cos(b), System.Math.Cos(a), System.Math.Sin(a) * System.Math.Sin(b)) * 5);
                }
            for (int r = 0; r < rings; r++)
                for (int k = 0; k < round; k++)
                {
                    int a = r * round + k, b = r * round + (k + 1) % round, c = a + round, d = b + round;
                    if (r > 0) m.AddFace(new[] { a, b, c }, null, 0);
                    if (r < rings - 1) m.AddFace(new[] { b, d, c }, null, 0);
                }
            return m;
        }

        [Fact]
        public void AQuarterMillionTrianglesAreSearchedInSeconds()
        {
            var s = new ModelScene();
            s.Materials.Add(new ModelMaterial { Name = "Skin" });
            s.Nodes.Add(new ModelNode { Name = "Ball", Mesh = Ball(256) });
            Assert.InRange(s.Nodes[0].Mesh!.Faces.Count, 250000, 270000);
            var t = Stopwatch.StartNew();
            var faults = ModelCheck.Look(s, new ImportOptions { Units = "m" });
            Assert.True(t.Elapsed < TimeSpan.FromSeconds(12), $"The search took {t.Elapsed.TotalSeconds:0.0} s.");   // (it took minutes when nearly every edge had the same hash)
            Assert.DoesNotContain(faults, f => f.Kind == "holes" || f.Kind == "doubled" || f.Kind == "scraps");
        }

        [Fact]
        public void TurningABigShapeOutwardTakesSeconds()
        {
            var ball = Ball(150);
            var shape = new ShapeSpec { Id = "s", Vertices = ball.Points.Select(p => new[] { p.X, p.Y, p.Z }).ToList(), Faces = ball.Faces };
            var t = Stopwatch.StartNew();
            var r = ShapeMesh.RecalculateOutward(PolyMesh.FromShape(shape));
            Assert.True(t.Elapsed < TimeSpan.FromSeconds(12), $"It took {t.Elapsed.TotalSeconds:0.0} s.");
            Assert.Equal(ball.Faces.Count, r.Mesh.Faces.Count);
        }
    }
}
