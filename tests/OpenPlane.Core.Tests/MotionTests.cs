using System.Linq;
using Newtonsoft.Json;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;
using Xunit;

namespace OpenPlane.Core.Tests
{
    /// <summary>Shapes that move in flight: gear doors, airbrakes, opening canopies.</summary>
    public class MotionTests
    {
        private static ShapeSpec Slab(string id, double x, MotionDef? motion, bool mirror = false)
        {
            var box = ShapeMesh.Primitive("box", new[] { 0.4, 0.04, 1.0 });
            var s = new ShapeSpec { Id = id, Name = id, Position = new[] { x, -0.5, 1.0 }, Mirror = mirror, Motion = motion };
            s.Vertices = box.Vertices.Select(v => new[] { v.X, v.Y, v.Z }).ToList();
            s.Faces = box.Faces.ToList();
            return s;
        }

        private static PlaneSpec Plane(params ShapeSpec[] shapes)
        {
            var p = Templates.Find("trainer")!.Create();
            p.Shapes.Clear();
            foreach (var s in shapes) p.Shapes.Add(s);
            return p;
        }

        [Fact]
        public void ADoorAndItsTwinOpenAwayFromEachOther()
        {
            var door = Slab("door", 0.5, new MotionDef { Driver = "gear", Pivot = new[] { 0.7, -0.5, 1 }, Axis = new[] { 0.0, 0, 2 }, Amount = 90 }, mirror: true);
            var r = DesignGenerator.Generate(Plane(door), new MeshData[0]);
            var two = r.Meshes.Where(m => m.Motion != null).ToList();
            Assert.Equal(2, two.Count);
            // Hinged at its outer edge, the inner edge hangs down under the hinge, on both sides.
            foreach (var (m, side) in new[] { (two[0], 1.0), (two[1], -1.0) })
            {
                var inner = m.Motion!.Place(new Vec3(side * 0.3, -0.5, 1), 1);
                Assert.Equal(side * 0.7, inner.X, 3);
                Assert.Equal(-0.9, inner.Y, 3);
                Assert.Equal(1, Vec3.FromArray(m.Motion.Axis).Length, 6);
            }
        }

        [Fact]
        public void TheStickMovesTheTwinTheOtherWay()
        {
            foreach (var driver in new[] { "roll", "yaw", "pitch" })
            {
                var m = MotionDef.Of(new MotionDef { Driver = driver, Pivot = new[] { 2.0, 0, 0 }, Axis = new[] { 1.0, 0, 0 }, Amount = 20 })!;
                var right = m.Place(new Vec3(2, 0, -1), 1); var left = m.Mirrored().Place(new Vec3(-2, 0, -1), 1);
                Assert.Equal(driver == "pitch" ? right.Y : -right.Y, left.Y, 6);
                Assert.Equal(-2, left.X, 6);
            }
        }

        [Fact]
        public void PiecesHangOnTheRightCopyAndCirclesAreDropped()
        {
            var arm = Slab("arm", 1.5, new MotionDef { Driver = "gear", Pivot = new[] { 1.5, 0, 1 }, Amount = 60 }, mirror: true);
            var plate = Slab("plate", 1.8, new MotionDef { Driver = "none", AttachedTo = "arm" }, mirror: true);
            var lost = Slab("lost", 3, new MotionDef { Driver = "none", AttachedTo = "gone" });
            var r = DesignGenerator.Generate(Plane(plate, lost, arm), new MeshData[0]);
            var plates = r.Meshes.Where(m => m.Name.StartsWith("plate")).ToList();
            Assert.Equal(2, plates.Count);
            foreach (var p in plates)
            {
                var on = r.Meshes[p.Motion!.ParentMesh!.Value];
                Assert.StartsWith("arm", on.Name);
                Assert.Equal(p.Vertices[0] > 0, on.Vertices[0] > 0);
            }
            Assert.Null(r.Meshes.First(m => m.Name == "lost").Motion);

            var a = Slab("a", 1, new MotionDef { AttachedTo = "b" }); var b = Slab("b", 2, new MotionDef { AttachedTo = "a" });
            var round = DesignGenerator.Generate(Plane(a, b), new MeshData[0]).Meshes.Where(m => m.Motion != null).ToList();
            Assert.Equal(2, round.Count);
            Assert.Contains(round, m => m.Motion!.ParentMesh == null);
        }

        [Fact]
        public void OddNumbersAreTamedAndStillPiecesStayUnmarked()
        {
            Assert.Null(MotionDef.Of(null));
            Assert.Null(MotionDef.Of(new MotionDef { Driver = "teleport" }));
            Assert.Null(MotionDef.Of(new MotionDef { Amount = 0 }));
            var m = MotionDef.Of(new MotionDef { Driver = "speed", Amount = double.NaN, Axis = new double[] { 0, 0, 0 }, Pivot = new[] { 1.0 }, From = 2, To = 1, Seconds = -4 });
            Assert.Null(m);
            m = MotionDef.Of(new MotionDef { Driver = "speed", Amount = 9999, Axis = new double[] { 0, 0, 0 }, Pivot = new[] { 1.0 }, From = 2, To = 1, Seconds = -4 })!;
            Assert.Equal(360, m.Amount); Assert.Equal(1, m.Axis[0]); Assert.Equal(3, m.Pivot.Length); Assert.True(m.To > m.From); Assert.Equal(0, m.Seconds);
            var r = DesignGenerator.Generate(Plane(Slab("still", 1, null)), new MeshData[0]);
            Assert.All(r.Meshes, x => Assert.DoesNotContain("motion", JsonConvert.SerializeObject(x).ToLowerInvariant()));
        }

        [Fact]
        public void DecalsLandOnTheSkinThatStaysPut()
        {
            var r = DesignGenerator.Generate(Plane(Slab("door", 0.5, new MotionDef { Amount = 90 }), Slab("fixed", 2, null)), new MeshData[0]);
            int all = r.Meshes.Where(m => m.Role != MeshData.Interior).Sum(m => m.Triangles.Length / 3), door = r.Meshes.First(m => m.Motion != null).Triangles.Length / 3;
            Assert.Equal(all - door, Decals.Skin(r.Meshes, new WingPanel[0]).Count());
        }
    }
}
