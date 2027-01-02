using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Builder.Models;
using OpenPlane.Core.Math;
using Xunit;

namespace OpenPlane.Core.Tests
{
    /// <summary>Faults in imported models: found, named in plain words, and mended on a copy.</summary>
    public class ModelCheckTests
    {
        private static readonly int[][] BoxFaces = { new[] { 0, 3, 2, 1 }, new[] { 4, 5, 6, 7 }, new[] { 0, 1, 5, 4 }, new[] { 2, 3, 7, 6 }, new[] { 1, 2, 6, 5 }, new[] { 0, 4, 7, 3 } };

        private static ModelMesh Box(double sx, double sy, double sz, Vec3 at = default)
        {
            var m = new ModelMesh
            {
                Points = new[] { (0, 0, 0), (1, 0, 0), (1, 1, 0), (0, 1, 0), (0, 0, 1), (1, 0, 1), (1, 1, 1), (0, 1, 1) }.Select(c => new Vec3((c.Item1 - 0.5) * sx, (c.Item2 - 0.5) * sy, (c.Item3 - 0.5) * sz) + at).ToList(),
            };
            foreach (var f in BoxFaces) m.AddFace((int[])f.Clone(), new[] { new double[] { 0, 0 }, new double[] { 1, 0 }, new double[] { 1, 1 }, new double[] { 0, 1 } }, 3);
            return m;
        }

        /// <summary>A round tube along z: open at both ends, or with n corners and one end closed.</summary>
        private static ModelMesh Tube(int corners, double radius, double length, bool inward = false)
        {
            var m = new ModelMesh();
            for (int ring = 0; ring < 2; ring++)
                for (int k = 0; k < corners; k++) { double a = 2 * System.Math.PI * k / corners; m.Points.Add(new Vec3(radius * System.Math.Cos(a), radius * System.Math.Sin(a), ring * length)); }
            for (int k = 0; k < corners; k++)
            {
                int n = (k + 1) % corners;
                var f = new[] { k, n, corners + n, corners + k };
                if (inward) Array.Reverse(f);
                m.AddFace(f, null, 0);
            }
            return m;
        }

        private static ModelScene Scene(params ModelMesh[] parts)
        {
            var s = new ModelScene();
            foreach (var p in parts) s.Nodes.Add(new ModelNode { Name = "Part " + (s.Nodes.Count + 1), Mesh = p });
            return s;
        }

        private static ModelFault? Find(ModelScene s, string kind, ImportOptions? o = null) => ModelCheck.Look(s, o ?? ImportOptions.Default).SingleOrDefault(f => f.Kind == kind);
        private static PolyMesh Poly(ModelMesh m) => new PolyMesh { Vertices = m.Points.ToList(), Faces = m.Faces.ToList() };

        [Fact]
        public void CleanModelHasNoFaults()
        {
            Assert.Empty(ModelCheck.Look(Scene(Box(3, 2, 10)), ImportOptions.Default));
            // Split at every edge, as glTF writes a box with hard edges: still clean.
            var split = new ModelMesh();
            var box = Box(3, 2, 10);
            foreach (var f in box.Faces) { int at = split.Points.Count; split.Points.AddRange(f.Select(i => box.Points[i])); split.AddFace(new[] { at, at + 1, at + 2, at + 3 }, null, 0); }
            Assert.Empty(ModelCheck.Look(Scene(split), ImportOptions.Default));
        }

        [Fact]
        public void ABoxWithoutALidIsClosed()
        {
            var box = Box(3, 2, 10);
            box.Faces.RemoveAt(1); box.FaceMaterials.RemoveAt(1); box.FaceUvs!.RemoveAt(1);
            var s = Scene(box);
            var f = Find(s, "holes")!;
            Assert.Equal(1, f.Count);
            Assert.True(f.CanFix);
            Assert.Equal("1 hole in \"Part 1\".", f.Text);
            var mended = ModelCheck.Fix(s, new[] { "holes" });
            Assert.Empty(ModelCheck.Look(mended, ImportOptions.Default));
            var m = mended.Nodes[0].Mesh!;
            Assert.Equal(0, ShapeMesh.OpenEdges(Poly(m)));
            Assert.Equal(60, ShapeMesh.SignedVolume(Poly(m)), 6);
            Assert.All(m.FaceMaterials, i => Assert.Equal(3, i));
            Assert.Equal(5, box.Faces.Count);   // the model itself stays as it was
        }

        [Fact]
        public void ACrookedHoleGetsAFlatLid()
        {
            // An L-shaped tray: its opening is hollow on one side, where a plain fan of triangles would stick out.
            var ring = new[] { (0, 0), (4, 0), (4, 1), (1, 1), (1, 3), (0, 3) };
            var m = new ModelMesh();
            foreach (var z in new[] { 0, 2 }) foreach (var (x, y) in ring) m.Points.Add(new Vec3(x, y, z));
            m.AddFace(new[] { 3, 2, 1, 0 }, null, 0);
            m.AddFace(new[] { 5, 4, 3, 0 }, null, 0);
            for (int k = 0; k < 6; k++) m.AddFace(new[] { k, (k + 1) % 6, 6 + (k + 1) % 6, 6 + k }, null, 0);
            var mended = ModelCheck.Fix(Scene(m), new[] { "holes" }).Nodes[0].Mesh!;
            Assert.Equal(0, ShapeMesh.OpenEdges(Poly(mended)));
            Assert.Equal(12, ShapeMesh.SignedVolume(Poly(mended)), 6);   // 6 square metres, 2 deep
            Assert.Equal(6, mended.Faces.Skip(8).Sum(f => ShapeMesh.Newell(Poly(mended), f).Length), 6);
        }

        [Fact]
        public void TurnedFacesAreTurnedBack()
        {
            var box = Box(3, 2, 10);
            Array.Reverse(box.Faces[2]); Array.Reverse(box.FaceUvs![2]!);
            var s = Scene(box);
            Assert.Equal(1, Find(s, "flipped")!.Count);
            var m = ModelCheck.Fix(s, new[] { "flipped" }).Nodes[0].Mesh!;
            Assert.Equal(60, ShapeMesh.SignedVolume(Poly(m)), 6);
            Assert.Equal(new[] { 0.0, 0 }, m.FaceUvs![2]![Array.IndexOf(m.Faces[2], 0)]);   // the picture turns along

            var insideOut = Box(3, 2, 10);
            foreach (var f in insideOut.Faces) Array.Reverse(f);
            Assert.Equal(6, Find(Scene(insideOut), "flipped")!.Count);
        }

        [Fact]
        public void ADuctMayFaceInward()
        {
            Assert.Null(Find(Scene(Tube(24, 0.5, 6, inward: true)), "flipped"));
        }

        [Fact]
        public void FacesThatAreThereTwice()
        {
            var box = Box(3, 2, 10);
            var tris = new ModelMesh { Points = box.Points };
            foreach (var f in box.Faces) { tris.AddFace(new[] { f[0], f[1], f[2] }, null, 0); tris.AddFace(new[] { f[0], f[2], f[3] }, null, 0); }
            foreach (var f in tris.Faces.ToList()) tris.AddFace(new[] { f[1], f[2], f[0] }, null, 0);
            var s = Scene(tris);
            Assert.Equal(12, Find(s, "doubled")!.Count);
            Assert.Null(Find(s, "holes"));
            Assert.Equal(12, ModelCheck.Fix(s, new[] { "doubled" }).Nodes[0].Mesh!.Faces.Count);

            // Back to back is how games make a thin sheet seen from both sides: that is no fault.
            var sheet = new ModelMesh { Points = box.Points };
            sheet.AddFace(new[] { 0, 1, 2, 3 }, null, 0);
            sheet.AddFace(new[] { 3, 2, 1, 0 }, null, 0);
            Assert.Null(Find(Scene(sheet, Box(3, 2, 10)), "doubled"));
        }

        [Fact]
        public void StrayBitsGoButRivetsStay()
        {
            var box = Box(3, 2, 10);
            int at = box.Points.Count;
            box.Points.AddRange(new[] { new Vec3(0, 3, 0), new Vec3(0.01, 3, 0), new Vec3(0, 3.01, 0) });
            box.AddFace(new[] { at, at + 1, at + 2 }, null, 0);
            var rivet = Box(0.02, 0.02, 0.02, new Vec3(0, 1.01, 2));
            at = box.Points.Count;
            box.Points.AddRange(rivet.Points);
            foreach (var f in rivet.Faces) box.AddFace(f.Select(i => i + at).ToArray(), null, 0);
            var s = Scene(box);
            Assert.Equal(1, Find(s, "scraps")!.Count);
            Assert.Equal(12, ModelCheck.Fix(s, new[] { "scraps" }).Nodes[0].Mesh!.Faces.Count);
        }

        [Fact]
        public void OpenJetPipeIsNotFilled()
        {
            var s = Scene(Tube(96, 0.5, 6));
            Assert.Null(Find(s, "holes"));
            var f = Find(s, "openings")!;
            Assert.Equal(2, f.Count);
            Assert.False(f.CanFix);
            Assert.Equal(96, ModelCheck.Fix(s, new[] { "holes", "flipped", "doubled", "scraps" }).Nodes[0].Mesh!.Faces.Count);
        }

        [Fact]
        public void APanelIsNotAHole()
        {
            var panel = new ModelMesh { Points = { new Vec3(0, 0, 0), new Vec3(2, 0, 0), new Vec3(2, 0.2, 5), new Vec3(0, 0.3, 5) } };
            panel.AddFace(new[] { 0, 1, 2, 3 }, null, 0);
            Assert.Empty(ModelCheck.Look(Scene(panel), ImportOptions.Default));
        }

        [Fact]
        public void SizesInOtherUnits()
        {
            var f = Find(Scene(Box(9000, 4000, 14000)), "size")!;
            Assert.Equal("mm", f.Suggest);
            Assert.Contains("14,000 m long. It looks like millimetres, so it comes in 14 m long.", f.Text);
            Assert.Contains("only 0.3 m", Find(Scene(Box(0.1, 0.1, 0.3)), "size")!.Text);
            Assert.Contains("140 m long. If", Find(Scene(Box(90, 40, 140)), "size", new ImportOptions { Units = "m" })!.Text);
            Assert.Null(Find(Scene(Box(9000, 4000, 14000)), "size", new ImportOptions { Units = "mm" }));
        }

        // ------------------------------------------------------------ which way it points

        /// <summary>A plane of boxes with its nose along +z and y up: body, swept-back wing tips, a fin at the tail.</summary>
        private static ModelScene Plane(Func<Vec3, Vec3>? turn = null, bool mirrored = false)
        {
            var s = Scene(Box(1.5, 1.5, 14), Box(8, 0.2, 2, new Vec3(0, 0, -1)), Box(1, 0.1, 1, new Vec3(4.4, 0, -2.5)), Box(1, 0.1, 1, new Vec3(-4.4, 0, -2.5)), Box(0.2, 3, 2, new Vec3(0, 2, -6)), Box(4, 0.1, 1, new Vec3(0, 0.2, -6.5)));
            if (turn != null) foreach (var n in s.Nodes) n.Mesh!.Points = n.Mesh.Points.Select(turn).ToList();
            return s;
        }

        [Fact]
        public void TheNoseIsFound()
        {
            Assert.Equal("+z", ModelAxes.For(Plane(), ImportOptions.Default).Forward);
            Assert.Equal("-z", ModelAxes.For(Plane(p => new Vec3(-p.X, p.Y, -p.Z)), ImportOptions.Default).Forward);
            Assert.Equal("+x", ModelAxes.For(Plane(p => new Vec3(p.Z, p.Y, -p.X)), ImportOptions.Default).Forward);
            Assert.Equal("-x", ModelAxes.For(Plane(p => new Vec3(-p.Z, p.Y, p.X)), ImportOptions.Default).Forward);
            // Z up, the nose along -y, as Blender's front view has it.
            var blender = Plane(p => new Vec3(p.X, -p.Z, p.Y));
            blender.ZUp = true;
            var axes = ModelAxes.For(blender, ImportOptions.Default);
            Assert.Equal("z", axes.Up);
            Assert.Equal("-y", axes.Forward);
            // A box says nothing: as it always was.
            Assert.Equal("+x", ModelAxes.For(Scene(Box(3, 2, 10)), ImportOptions.Default).Forward);
        }

        [Fact]
        public void ThePlaceMatrixPutsNoseForwardAndFinUp()
        {
            foreach (var turn in new Func<Vec3, Vec3>[] { p => p, p => new Vec3(-p.X, p.Y, -p.Z), p => new Vec3(p.Z, p.Y, -p.X), p => new Vec3(-p.Z, p.Y, p.X) })
            {
                var s = Plane(turn);
                var axes = ModelAxes.For(s, ImportOptions.Default);
                var fin = s.Nodes[4].Mesh!.Points.Aggregate(Vec3.Zero, (a, b) => a + b) / 8;
                var at = Mat4.Apply(axes.Matrix, fin);
                Assert.Equal(-6, at.Z, 6);
                Assert.Equal(2, at.Y, 6);
                Assert.True(Mat4.Det3(axes.Matrix) < 0);   // right-handed files, left-handed planes
            }
            // As the old import had it: the plane's (x, y, z) are the file's (z, y, x).
            var old = Mat4.Apply(ModelAxes.For(Scene(Box(3, 2, 10)), new ImportOptions { Units = "cm" }).Matrix, new Vec3(100, 200, 300));
            Assert.Equal(new Vec3(3, 2, 1).ToString(), old.ToString());
        }

        /// <summary>A file with z up that doesn't say so: the plane stands on its tail until up is turned.</summary>
        [Fact]
        public void StandingOnItsTailIsNoticed()
        {
            var tail = Plane(p => new Vec3(p.X, -p.Z, p.Y));
            var f = Find(tail, "standing")!;
            Assert.Equal("z", f.Suggest);
            Assert.Null(Find(tail, "sideways"));
            var up = new ImportOptions { Up = f.Suggest! };
            Assert.Null(Find(tail, "standing", up));
            Assert.Null(Find(tail, "sideways", up));
            Assert.Equal("-y", ModelAxes.For(tail, up).Forward);
            Assert.Null(Find(Plane(), "standing"));
            Assert.Null(Find(Scene(Box(1, 8, 1)), "standing"));   // (a mast may stand)
        }

        [Fact]
        public void SidewaysIsNoticed()
        {
            var f = Find(Plane(), "sideways", new ImportOptions { Forward = "+x" })!;
            Assert.Equal("+z", f.Suggest);
            Assert.Null(Find(Plane(), "sideways", new ImportOptions { Forward = f.Suggest! }));
            Assert.Null(Find(Plane(), "sideways"));
            var marked = Plane();
            marked.Forward = "-z";   // the file's own mark counts, even when the shape says otherwise
            Assert.Equal("-z", ModelAxes.For(marked, ImportOptions.Default).Forward);
        }
    }
}
