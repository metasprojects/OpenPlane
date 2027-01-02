using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Builder.Models;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;
using Xunit;

namespace OpenPlane.Core.Tests
{
    /// <summary>A plane as a .glb for other programs, read back in: parts, sizes, hinges and clips.</summary>
    public class PlaneModelTests
    {
        private static PlaneSpec Jet()
        {
            var s = new PlaneSpec
            {
                Name = "Out", Fuselages = new List<FuselageSpec> { new FuselageSpec { Id = "f", Name = "Body", Rings = new List<FuselageRing> { new FuselageRing { Z = 6, Width = 0.2, Height = 0.2 }, new FuselageRing { Z = 2, Width = 1.8, Height = 1.6 }, new FuselageRing { Z = -6, Width = 1.2, Height = 1.2 } } } },
                Shapes = new List<ShapeSpec>(),
            };
            s.Wings.Add(new WingSpec { Id = "w", Name = "Wing", Mirror = true, Root = new[] { 0.9, 0.0, 1.0 }, Span = 4, RootChord = 3, TipChord = 1.2, SweepDeg = 35,
                Surfaces = new List<SurfaceSpec> { new SurfaceSpec { Type = "flap", FromPct = 5, ToPct = 50, ChordPct = 25 }, new SurfaceSpec { Type = "aileron", FromPct = 55, ToPct = 95, ChordPct = 25 } } });
            s.Wings.Add(new WingSpec { Id = "t", Name = "Tail", Mirror = true, Root = new[] { 0.6, 0.0, -4.4 }, Span = 1.8, RootChord = 1.4, TipChord = 0.7, SweepDeg = 35, Moving = new SurfaceSpec { Type = "elevator" } });
            s.Wings.Add(new WingSpec { Id = "v", Name = "Fin", Vertical = true, Root = new[] { 0, 0.6, -4.0 }, Span = 2, RootChord = 1.8, TipChord = 0.8, SweepDeg = 40, Surfaces = new List<SurfaceSpec> { new SurfaceSpec { Type = "rudder", FromPct = 5, ToPct = 90, ChordPct = 28 } } });
            // A door that swings down 90 degrees about its outer edge when the gear comes out.
            s.Shapes.Add(new ShapeSpec { Id = "d", Name = "Door", Vertices = new List<double[]> { new[] { 0.2, -0.8, 1.0 }, new[] { 0.6, -0.8, 1.0 }, new[] { 0.6, -0.8, 2.0 }, new[] { 0.2, -0.8, 2.0 }, new[] { 0.4, -0.85, 1.5 } },
                Faces = new List<int[]> { new[] { 0, 3, 2, 1 }, new[] { 0, 1, 4 }, new[] { 1, 2, 4 }, new[] { 2, 3, 4 }, new[] { 3, 0, 4 } },
                Motion = new MotionDef { Driver = MotionDef.Gear, Pivot = new[] { 0.6, -0.8, 1.5 }, Axis = new[] { 0.0, 0, 1 }, Amount = 90, Seconds = 2 } });
            s.Gear.Add(new GearSpec { Kind = "nose", Mirror = false, Position = new[] { 0.0, -0.5, 4 }, StrutLength = 1.2, WheelRadius = 0.3 }); s.Gear.Add(new GearSpec { Position = new[] { 0.7, -0.4, -1 }, StrutLength = 1.2, WheelRadius = 0.35, Mirror = true });
            return s;
        }

        private static (ModelScene scene, GeneratedPlane plane) Sent(PlaneSpec s, double keep = 1)
        {
            var plane = DesignGenerator.Generate(s); var m = PlaneModel.Of(plane.Design, plane.Meshes);
            return (GltfReader.Read(GltfWriter.Write(keep < 1 ? m.Lighter(keep) : m.Scene, PlaneModel.Mark)), plane);
        }

        private static List<Vec3> Points(ModelScene s, int n) { var w = s.World(n); return s.Nodes[n].Mesh!.Points.Select(p => Mat4.Apply(w, p)).ToList(); }
        private static int Find(ModelScene s, string has) => s.Nodes.FindIndex(n => n.Name.Contains(has) && n.Mesh != null);

        /// <summary>Where a node's points are at a moment of a clip (its parents at rest).</summary>
        private static List<Vec3> During(ModelScene s, int node, string clip, double at)
        {
            var track = s.Clips.Single(c => c.Name == clip).Tracks.Single(t => t.Node == node); int k = System.Array.FindIndex(track.Times, t => System.Math.Abs(t - at * track.Times.Last()) < 1e-3); Assert.True(k >= 0);
            var (t0, r0) = GltfWriter.Rigid(s.Nodes[node].Local); var v = track.Values[k];
            var local = track.Path == "rotation" ? Mat4.Trs(t0.ToArray(), v, new[] { 1.0, 1, 1 }) : Mat4.Trs(v, r0.ToArray(), new[] { 1.0, 1, 1 });
            var world = s.Nodes[node].Parent < 0 ? local : Mat4.Multiply(s.World(s.Nodes[node].Parent), local);
            return s.Nodes[node].Mesh!.Points.Select(p => Mat4.Apply(world, p)).ToList();
        }

        [Fact]
        public void EveryPartIsThereAtItsRealSizeWithTheNoseAhead()
        {
            var (s, plane) = Sent(Jet());
            Assert.Equal("+z", s.Forward); Assert.InRange(s.Materials.Count, 1, 8);
            Assert.Equal("Out", s.Nodes[0].Name);
            foreach (string name in new[] { "Body", "Door", "Wing", "Tail", "Fin", "aileron", "flap", "rudder" }) Assert.Contains(s.Nodes, n => n.Name.Contains(name));
            Assert.Equal(s.Nodes.Count, s.Nodes.Select(n => n.Name).Distinct().Count());
            var all = Enumerable.Range(0, s.Nodes.Count).Where(i => s.Nodes[i].Mesh != null).SelectMany(i => Points(s, i)).ToList();
            var body = plane.Meshes[0];
            Assert.Equal(6, all.Max(p => p.Z), 3); Assert.Equal(body.Vertices.Where((_, i) => i % 3 == 2).Max(), all.Max(p => p.Z), 4);
            // As wide as the wings are drawn (their round tips go a little past the panel's corners).
            double tip = Skin.WingShape.Of(plane.Design).SelectMany(w => Enumerable.Range(0, w.Panel().Positions.Count / 3).Select(i => w.Panel().P(i).X)).Max();
            Assert.InRange(tip, 4.9, 5.0); Assert.Equal(tip, all.Max(p => p.X), 4); Assert.Equal(-tip, all.Min(p => p.X), 4);
            // Outside is out: a closed body has a positive volume in a right-handed file.
            int at = Find(s, "Body"); var p0 = Points(s, at); double volume = 0;
            foreach (var f in s.Nodes[at].Mesh!.Faces) for (int k = 1; k + 1 < f.Length; k++) volume += Vec3.Dot(p0[f[0]], Vec3.Cross(p0[f[k]], p0[f[k + 1]])) / 6;
            Assert.True(volume > 5, $"{volume}");
        }

        [Fact]
        public void ClipsMoveTheRightThingsTheRightWay()
        {
            var (s, _) = Sent(Jet());
            Assert.Equal(new[] { "Flaps", "Gear up", "Pitch", "Roll", "Yaw" }, s.Clips.Select(c => c.Name).OrderBy(x => x));
            double Up(int n, string clip, double at) => During(s, n, clip, at).Average(p => p.Y) - Points(s, n).Average(p => p.Y);
            foreach (int n in s.Clips.Single(c => c.Name == "Roll").Tracks.Select(t => t.Node))
            {
                Assert.Contains("aileron", s.Nodes[n].Name);
                bool right = Points(s, n).Average(p => p.X) < 0;   // (the right wing is at -x)
                Assert.True(right ? Up(n, "Roll", 0.25) > 0.01 : Up(n, "Roll", 0.25) < -0.01); Assert.True(System.Math.Abs(Up(n, "Roll", 1)) < 1e-5);
            }
            foreach (int n in s.Clips.Single(c => c.Name == "Flaps").Tracks.Select(t => t.Node)) Assert.True(Up(n, "Flaps", 1) < -0.02);
            foreach (int n in s.Clips.Single(c => c.Name == "Pitch").Tracks.Select(t => t.Node)) { var r = Points(s, n); var m = During(s, n, "Pitch", 0.25); int back = r.FindIndex(p => p.Z == r.Min(q => q.Z)); Assert.True(m[back].Y > r[back].Y + 0.05); }
            int rudder = Find(s, "rudder"); Assert.True(During(s, rudder, "Yaw", 0.25).Average(p => p.X) < Points(s, rudder).Average(p => p.X) - 0.01);
            // The door: open as the gear is out, shut (as it was drawn) at the end.
            int door = Find(s, "Door"); var open = During(s, door, "Gear up", 0); var shut = During(s, door, "Gear up", 1); var rest = Points(s, door);
            for (int i = 0; i < rest.Count; i++) Assert.True((shut[i] - rest[i]).Length < 1e-4);
            Assert.Equal(0.4, System.Math.Abs(open.Min(p => p.Y) - rest.Max(p => p.Y)), 2);
            // The legs fold up, with their wheels still inside the length of the body, and none of them hangs out below it.
            var legs = s.Nodes.Select((n, i) => (n, i)).Where(x => x.n.Name.StartsWith("Landing gear leg")).Select(x => x.i).ToList(); Assert.Equal(3, legs.Count);
            foreach (int leg in legs) { var up = During(s, leg, "Gear up", 1); Assert.True(up.Min(p => p.Y) > Points(s, leg).Min(p => p.Y) + 0.8); Assert.InRange(up.Average(p => p.Z), -5.5, 5.5); }
            var body = Points(s, Find(s, "Body"));
            foreach (int leg in legs) foreach (var p in During(s, leg, "Gear up", 1)) Assert.True(p.Y > body.Where(b => System.Math.Abs(b.Z - p.Z) < 4).Min(b => b.Y) - 0.02, $"{s.Nodes[leg].Name}: {p}");
        }

        [Theory]
        [InlineData(0, 0.56, 2.0)]
        [InlineData(1, 0.56, 2.0)]
        [InlineData(2, 1.34, 2.0)]
        [InlineData(4, 1.66, 4.2)]
        [InlineData(6, 1.66, 6.32)]
        public void ALegStandsOnAsManyWheelsAsSet(int wheels, double across, double along)
        {
            var spec = Jet(); spec.Gear[1].Wheels = wheels; var (s, plane) = Sent(spec); double r = spec.Gear[1].WheelRadius;
            Assert.Equal(new[] { 0, wheels, wheels }, plane.Design.Gear.Select(g => g.Wheels).OrderBy(n => n));
            foreach (int leg in s.Nodes.Select((n, i) => (n, i)).Where(x => x.n.Name.StartsWith("Landing gear leg")).Select(x => x.i).Where(i => System.Math.Abs(Points(s, i).Average(p => p.X)) > 0.3))
            {
                var all = Points(s, leg); double foot = all.Min(p => p.Y); var low = all.Where(p => p.Y < foot + 1.2 * r).ToList();
                Assert.Equal(-0.4 - 1.2 - r, foot, 2);      // (however many there are, they stand where one did)
                Assert.Equal(across * r, low.Max(p => p.X) - low.Min(p => p.X), 2); Assert.Equal(along * r, low.Max(p => p.Z) - low.Min(p => p.Z), 1);
            }
        }

        [Fact]
        public void HingesLieAlongTheirPartsOwnXAxis()
        {
            var (s, plane) = Sent(Jet());
            int n = s.Nodes.FindIndex(x => x.Name.Contains("aileron")); var w = s.World(n);
            var def = plane.Design.Wings[0].Surfaces.Single(x => x.Role == "aileron"); var a = Vec3.FromArray(def.RootLeading); var b = Vec3.FromArray(def.TipLeading);
            Assert.True((new Vec3(-w[12], w[13], w[14]) - a).Length < 1e-4 || System.Math.Abs(w[12] - a.X) < 1e-4);
            var x = new Vec3(w[0], w[1], w[2]); var along = (b - a).Normalized; Assert.Equal(1, System.Math.Abs(x.X * along.X) + System.Math.Abs(x.Y * along.Y) + System.Math.Abs(x.Z * along.Z), 4);
        }

        [Fact]
        public void CollisionShapesAreClosedWithoutDentsAndHoldThePlane()
        {
            var plane = DesignGenerator.Generate(Jet()); var s = CollisionModel.Of(plane.Design, plane.Meshes);
            var shapes = s.Nodes.Where(n => n.Mesh != null).ToList(); Assert.InRange(shapes.Count, 7, 24);
            // It stands on its wheels: nothing else reaches as low.
            var wheels = shapes.Where(n => n.Name.StartsWith("Wheel")).ToList(); Assert.Equal(plane.Design.Gear.Count, wheels.Count);
            double Low(ModelNode n) => n.Mesh!.Points.Min(p => p.Y);
            Assert.Equal(plane.Design.Gear.Min(g => g.Position[1] - g.StrutLength - g.WheelRadius), wheels.Min(Low), 3); Assert.All(shapes.Except(wheels), n => Assert.True(Low(n) > wheels.Max(Low), n.Name)); Assert.All(shapes, n => Assert.EndsWith(CollisionModel.Suffix, n.Name));
            foreach (var n in shapes)
            {
                var m = n.Mesh!; var edges = m.Faces.SelectMany(f => new[] { (f[0], f[1]), (f[1], f[2]), (f[2], f[0]) }).ToList();
                Assert.Equal(edges.Count, edges.Distinct().Count()); Assert.All(edges, e => Assert.Contains((e.Item2, e.Item1), edges)); Assert.InRange(m.Points.Count, 4, 42);
                foreach (var f in m.Faces) { var way = Vec3.Cross(m.Points[f[1]] - m.Points[f[0]], m.Points[f[2]] - m.Points[f[0]]).Normalized; Assert.All(m.Points, p => Assert.True(Vec3.Dot(way, p - m.Points[f[0]]) < 0.002)); }
            }
            var all = shapes.SelectMany(n => n.Mesh!.Points).ToList(); Assert.InRange(all.Max(p => p.Z), 5.9, 6.01); Assert.InRange(all.Max(p => p.X), 4.85, 5.0);
        }

        [Fact]
        public void LighterCopiesAreLighterAndKeepTheirParts()
        {
            var spec = Jet(); spec.Fuselages[0].Sides = 48;
            int Triangles(ModelScene s) => s.Nodes.Where(n => n.Mesh != null).Sum(n => n.Mesh!.Faces.Count);
            var full = Sent(spec).scene; var light = Sent(spec, 0.25).scene;
            Assert.True(Triangles(light) < 0.6 * Triangles(full)); Assert.Equal(full.Nodes.Select(n => n.Name), light.Nodes.Select(n => n.Name)); Assert.Equal(full.Clips.Count, light.Clips.Count);
        }
    }
}
