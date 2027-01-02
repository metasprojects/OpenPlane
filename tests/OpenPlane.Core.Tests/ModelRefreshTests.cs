using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Builder.Models;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;
using Xunit;

namespace OpenPlane.Core.Tests
{
    /// <summary>A model changed in its own program and brought up to date: the file's changes come in, the player's stay.</summary>
    public class ModelRefreshTests
    {
        private static readonly string Old = new string('a', 40) + ".glb", New = new string('b', 40) + ".glb";

        private static ModelMesh Box(double x, double y, double z, double w, double h, double l, int material)
        {
            var m = new ModelMesh(); double[] sx = { -w / 2, w / 2 }, sy = { -h / 2, h / 2 }, sz = { -l / 2, l / 2 };
            foreach (var a in sx) foreach (var b in sy) foreach (var c in sz) m.Points.Add(new Vec3(x + a, y + b, z + c));
            foreach (var f in new[] { new[] { 0, 1, 3, 2 }, new[] { 4, 6, 7, 5 }, new[] { 0, 4, 5, 1 }, new[] { 2, 3, 7, 6 }, new[] { 0, 2, 6, 4 }, new[] { 1, 5, 7, 3 } }) m.AddFace(f, null, material);
            return m;
        }

        /// <summary>A body, a door that swings, an aerial, a lamp and a box the player leaves out.</summary>
        private static ModelScene Scene(Action<ModelScene>? change = null)
        {
            var s = new ModelScene { Forward = "+z" };
            s.Materials.Add(new ModelMaterial { Name = "Grey", Color = new[] { 0.5, 0.5, 0.5, 1 } }); s.Materials.Add(new ModelMaterial { Name = "Red", Color = new[] { 0.8, 0.1, 0.1, 1 } });
            void Add(string name, ModelMesh m) => s.Nodes.Add(new ModelNode { Name = name, Parent = -1, Local = Mat4.Identity, Mesh = m });
            Add("Body", Box(0, 0, 0, 1, 1, 10, 0)); Add("Door", Box(0.4, -0.5, 1, 0.4, 0.05, 1, 0)); Add("Aerial", Box(0, 0.8, -2, 0.05, 0.6, 0.2, 1)); Add("Lamp", Box(0, 0, 5.1, 0.1, 0.1, 0.1, 1)); Add("Stand", Box(0, -2, 0, 1, 0.1, 1, 0));
            var clip = new ModelClip { Name = "Bay door" }; double h = System.Math.Sin(System.Math.PI / 4), c = System.Math.Cos(System.Math.PI / 4);
            clip.Tracks.Add(new ModelTrack { Node = 1, Path = "rotation", Times = new[] { 0.0, 1 }, Values = new[] { new double[] { 0, 0, 0, 1 }, new[] { 0, 0, h, c } } }); s.Clips.Add(clip);
            change?.Invoke(s); return s;
        }

        private static PlaneSpec Plane(ModelScene s)
        {
            var spec = new PlaneSpec(); var placed = ModelPlace.Place(s, new[] { 0, 1, 2, 3 }, new ImportOptions(), file: Old, name: "jet.glb");
            foreach (var x in placed.Shapes) { x.Id = "p-" + x.Name; if (x.MaterialId != null) x.MaterialId = "plane-" + placed.Materials.Single(m => m.Id == x.MaterialId).Name; spec.Shapes.Add(x); }
            foreach (var m in placed.Materials) { m.Id = "plane-" + m.Name; spec.Materials.Add(m); }
            return BuilderJson.Clone(spec);
        }

        private static ShapeSpec Of(PlaneSpec s, string name) => s.Shapes.Single(x => x.Name == name);
        private static ShapeSpec Of(Refreshed r, string name) => r.Shapes.Single(x => x.Name == name);
        private static (Vec3 min, Vec3 max) Bounds(ShapeSpec s) { var m = ShapeMesh.ToMeshData(s); var p = Enumerable.Range(0, m.Vertices.Length / 3).Select(i => new Vec3(m.Vertices[i * 3], m.Vertices[i * 3 + 1], m.Vertices[i * 3 + 2])).ToList(); return ShapeMesh.Bounds(p); }

        [Fact]
        public void AFileThatIsTheSameChangesNothing()
        {
            var spec = Plane(Scene()); var r = ModelRefresh.Run(spec, Old, Scene(), Scene(), New, "jet.glb");
            Assert.Equal(0, r.Changed); Assert.Empty(r.New); Assert.Empty(r.Removed); Assert.Empty(r.Materials); Assert.Empty(r.NewMaterials); Assert.Empty(r.Notes); Assert.Contains("Nothing", r.Message);
            Assert.Equal(4, r.Shapes.Count); Assert.All(r.Shapes, s => Assert.Equal(New, s.ModelRef!.File));
            // Apart from the file's name every part is as it was.
            foreach (var s in r.Shapes) { var was = Of(spec, s.Name); s.ModelRef!.File = Old; Assert.Equal(OplanePackage.ToJson(was), OplanePackage.ToJson(s)); }
        }

        [Fact]
        public void WhatThePlayerDidStaysAndWhatTheFileChangedComesIn()
        {
            var spec = Plane(Scene());
            // The player: the body turned a quarter and moved, the aerial in another colour, the red one darker, the door slower and wider.
            var body = Of(spec, "Body"); body.RotationDeg = new double[] { 0, 90, 0 }; body.Position = new double[] { 1, 2, 3 };
            Of(spec, "Aerial").MaterialId = "mine"; spec.Materials.Add(new MaterialDef { Id = "mine", Name = "Mine" });
            var door = Of(spec, "Door").Motion!; door.Amount = 60; door.Seconds = 4;
            spec.Materials.Single(m => m.Name == "Red").Color = new[] { 0.3, 0, 0, 1 };

            var now = Scene(s =>
            {
                s.Nodes[0].Mesh = Box(0, 0, 1, 1, 1, 12, 0);                                                            // 2 m longer, all of it in front
                s.Nodes[1].Mesh = Box(0.4, -0.5, 1, 0.4, 0.05, 1.4, 0); s.Nodes[2].Mesh = Box(0, 0.9, -2, 0.05, 0.8, 0.2, 1);
                s.Materials[0].Color = new[] { 0.2, 0.3, 0.4, 1 }; s.Materials[1].Color = new[] { 0.1, 0.8, 0.1, 1 };
                s.Nodes.RemoveAt(3);                                                                                       // the lamp is gone (and the stand has another number)
                s.Materials.Add(new ModelMaterial { Name = "Blue", Color = new[] { 0.1, 0.1, 0.9, 1 } }); s.Nodes.Add(new ModelNode { Name = "Fin", Parent = -1, Local = Mat4.Identity, Mesh = Box(0, 1, -4, 0.1, 1, 1, 2) });
            });
            var r = ModelRefresh.Run(spec, Old, Scene(), now, New, "jet.glb");

            // Turned a quarter to the right, the nose looks along +x: the new 2 m are there.
            var (min, max) = Bounds(Of(r, "Body")); Assert.Equal(1 - 5, min.X, 3); Assert.Equal(1 + 7, max.X, 3); Assert.Equal(2.5, min.Z, 3); Assert.Equal(new double[] { 0, 90, 0 }, Of(r, "Body").RotationDeg);
            Assert.Equal("mine", Of(r, "Aerial").MaterialId); Assert.Equal(1.3, Bounds(Of(r, "Aerial")).max.Y, 3);
            Assert.Equal(60, Of(r, "Door").Motion!.Amount); Assert.Equal(4, Of(r, "Door").Motion!.Seconds); var (d0, d1) = Bounds(Of(r, "Door")); Assert.Equal(1.4, d1.Z - d0.Z, 3);
            Assert.Equal(new[] { "p-Lamp" }, r.Removed); var fin = Assert.Single(r.New); Assert.Equal("Fin", fin.Name); Assert.Equal(fin.MaterialId, Assert.Single(r.NewMaterials).Id);   // (the stand was left out, and stays out)
            var grey = Assert.Single(r.Materials); Assert.Equal("plane-Grey", grey.Id); Assert.Equal(0.2, grey.Color[0], 3); Assert.Contains(r.Notes, n => n.Contains("Red"));
            Assert.Equal(3, r.Changed); Assert.Contains("3 parts changed, 1 part new, 1 part gone", r.Message);

            // And once more from there, with nothing changed since.
            spec.Shapes = r.Shapes.Concat(r.New).ToList(); foreach (var m in r.Materials) spec.Materials[spec.Materials.FindIndex(x => x.Id == m.Id)] = m; spec.Materials.AddRange(r.NewMaterials);
            var again = ModelRefresh.Run(BuilderJson.Clone(spec), New, now, now, Old); Assert.Equal(0, again.Changed); Assert.Empty(again.New); Assert.Empty(again.Removed); Assert.Contains("jet.glb", again.Message);
        }

        [Fact]
        public void EditedPartsAndWorkingPartsStay()
        {
            var spec = Plane(Scene()); var body = Of(spec, "Body"); body.Vertices[0] = new double[] { -2, -2, -2 }; Of(spec, "Aerial").Covers = new CoversSpec { Part = "fin-1" }; Of(spec, "Lamp").Covers = new CoversSpec { Part = "fin-1" };
            var r = ModelRefresh.Run(spec, Old, Scene(), Scene(s => { s.Nodes[0].Mesh = Box(0, 0, 0, 3, 3, 10, 0); s.Nodes[2].Mesh = Box(0, 0.9, -2, 0.05, 0.8, 0.2, 1); s.Nodes.RemoveAt(3); }), New);
            Assert.Equal(-2, Of(r, "Body").Vertices[0][0]); Assert.Contains(r.Notes, n => n.Contains("edited") && n.Contains("Body"));
            Assert.Equal(new[] { "fin-1" }, r.Refit); Assert.Equal("fin-1", Of(r, "Aerial").Covers!.Part); Assert.Empty(r.Removed); Assert.Contains(r.Notes, n => n.Contains("Lamp"));
        }

        [Fact]
        public void ARenamedPartIsStillTheSame()
        {
            var spec = Plane(Scene()); Of(spec, "Body").Position = new double[] { 0, 1, 0 };
            var r = ModelRefresh.Run(spec, Old, Scene(), Scene(s => { s.Nodes[0].Name = "Fuselage"; (s.Nodes[2], s.Nodes[3]) = (s.Nodes[3], s.Nodes[2]); }), New);
            Assert.Equal(0, r.Changed); Assert.Empty(r.New); Assert.Empty(r.Removed); Assert.Equal(1, Of(r, "Body").Position[1]);
        }

        [Fact]
        public void AModelInOnePieceAndALighterOneKeepTheirWay()
        {
            // One shape: what is new in the file goes into it.
            var spec = new PlaneSpec(); var still = Scene(s => s.Clips.Clear()); spec.Shapes.AddRange(ModelPlace.Place(still, null, new ImportOptions(), true, Old).Shapes); Assert.Single(spec.Shapes);
            var r = ModelRefresh.Run(BuilderJson.Clone(spec), Old, still, Scene(s => { s.Clips.Clear(); s.Nodes.Add(new ModelNode { Name = "Fin", Parent = -1, Local = Mat4.Identity, Mesh = Box(0, 1, -4, 0.1, 1, 1, 1) }); }), New);
            Assert.Empty(r.New); Assert.Equal(36, Assert.Single(r.Shapes).Faces.Count); Assert.Equal(1.5, Bounds(r.Shapes[0]).max.Y, 3);

            // Fewer triangles: the same limit for the changed part, and it still counts as untouched.
            ModelScene Ball(double size) { var b = new ModelScene { Forward = "+z" }; b.Nodes.Add(new ModelNode { Name = "Ball", Parent = -1, Local = Mat4.Identity, Mesh = Sphere(size) }); return b; }
            var light = new PlaneSpec(); light.Shapes.AddRange(ModelPlace.Place(Ball(3), null, new ImportOptions(), file: Old, most: 400).Shapes); Assert.True(light.Shapes[0].ModelRef!.Limit > 0);
            var n = ModelRefresh.Run(BuilderJson.Clone(light), Old, Ball(3), Ball(3.5), New); Assert.Equal(1, n.Changed); Assert.InRange(ShapeMesh.TriangleCount(n.Shapes[0].Faces), 100, 420); Assert.Equal(3.5, Bounds(n.Shapes[0]).max.X, 1);
            Assert.Equal(0, ModelRefresh.Run(BuilderJson.Clone(light), Old, Ball(3), Ball(3), New).Changed);
        }

        private static ModelMesh Sphere(double r)
        {
            var m = new ModelMesh(); const int A = 32, B = 16;
            for (int j = 0; j <= B; j++) for (int i = 0; i < A; i++) { double a = 2 * System.Math.PI * i / A, b = System.Math.PI * j / B; m.Points.Add(new Vec3(r * System.Math.Sin(b) * System.Math.Cos(a), r * System.Math.Cos(b), r * System.Math.Sin(b) * System.Math.Sin(a))); }
            for (int j = 0; j < B; j++) for (int i = 0; i < A; i++) m.AddFace(new[] { j * A + i, j * A + (i + 1) % A, (j + 1) * A + (i + 1) % A, (j + 1) * A + i }, null, -1);
            return m;
        }
    }
}
