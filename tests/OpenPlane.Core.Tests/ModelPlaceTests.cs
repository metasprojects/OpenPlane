using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Builder.Models;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;
using OpenPlane.Core.Preview;
using OpenPlane.Core.Skin;
using Xunit;

namespace OpenPlane.Core.Tests
{
    /// <summary>A model from another program as parts in the builder, with its materials and pictures, all the way into the plane file.</summary>
    public class ModelPlaceTests
    {
        /// <summary>A real little picture (its colour makes it another one).</summary>
        internal static byte[] Picture(int side = 8, byte red = 200)
        {
            var px = new byte[side * side * 4];
            for (int i = 0; i < px.Length; i += 4) { px[i] = red; px[i + 1] = (byte)(i % 251); px[i + 2] = 30; px[i + 3] = 255; }
            return Png.Encode(side, side, px);
        }

        /// <summary>A box about a middle, in glTF's axes, every face with the same places on the picture.</summary>
        private static ModelMesh Box(Vec3 at, double w, double h, double l, int material, bool uvs = true)
        {
            var m = new ModelMesh();
            for (int i = 0; i < 8; i++) m.Points.Add(at + new Vec3((i & 1) == 0 ? -w / 2 : w / 2, (i & 2) == 0 ? -h / 2 : h / 2, (i & 4) == 0 ? -l / 2 : l / 2));
            foreach (var f in new[] { new[] { 0, 2, 3, 1 }, new[] { 4, 5, 7, 6 }, new[] { 0, 1, 5, 4 }, new[] { 2, 6, 7, 3 }, new[] { 0, 4, 6, 2 }, new[] { 1, 3, 7, 5 } })
                m.AddFace(f, uvs ? new[] { new[] { 0.0, 0 }, new[] { 1.0, 0 }, new[] { 1.0, 1 }, new[] { 0.0, 1 } } : null, material);
            return m;
        }

        /// <summary>Nose along +z: glTF's own way.</summary>
        private static readonly ImportOptions Nose = new ImportOptions { Units = "m", Up = "y", Forward = "+z" };

        private static ModelScene Three()
        {
            var s = new ModelScene();
            s.Images.Add(new ModelImage { Name = "skin.png", Bytes = Picture() });
            s.Materials.Add(new ModelMaterial { Name = "Skin", Color = new double[] { 1, 1, 1, 1 }, Roughness = 0.4, Metallic = 0.1, ColorImage = 0 });
            s.Materials.Add(new ModelMaterial { Name = "Red", Color = new double[] { 0.8, 0.1, 0.1, 1 }, Roughness = 0.7 });
            s.Materials.Add(new ModelMaterial { Name = "Canopy", Color = new double[] { 0.5, 0.6, 0.7, 0.3 }, Roughness = 0.05, SeeThrough = true });
            s.Nodes.Add(new ModelNode { Name = "Body", Mesh = Box(Vec3.Zero, 1.6, 1.4, 12, 0) });
            s.Nodes.Add(new ModelNode { Name = "Wing", Parent = 0, Local = Mat4.Trs(new double[] { 3, 0, -1 }, new double[] { 0, 0, 0, 1 }, new double[] { 1, 1, 1 }), Mesh = Box(Vec3.Zero, 4, 0.2, 2, 1) });
            s.Nodes.Add(new ModelNode { Name = "Glass", Local = Mat4.Trs(new double[] { 0, 1, 3 }, new double[] { 0, 0, 0, 1 }, new double[] { 1, 1, 1 }), Mesh = Box(Vec3.Zero, 0.8, 0.8, 2, 2, false) });
            return s;
        }

        private static PlaneSpec With(PlacedModel p)
        {
            var spec = Templates.Fighter();
            spec.Materials.AddRange(p.Materials);
            spec.Shapes.AddRange(p.Shapes);
            return spec;
        }

        private static string Temp() => Path.Combine(Path.GetTempPath(), "op-place-" + Guid.NewGuid().ToString("N") + ".oplane");

        [Fact]
        public void PartsKeepNamePlaceAndMaterial()
        {
            var p = ModelPlace.Place(Three(), null, Nose);
            Assert.Equal(new[] { "Body", "Wing", "Glass" }, p.Shapes.Select(s => s.Name));
            // The file's right-handed x is the plane's left: seen from behind, the same side as in the other program.
            Assert.Equal(new[] { 0.0, 0, 0 }, p.Shapes[0].Position);
            Assert.Equal(-1, p.Shapes[1].Position[2], 6);
            Assert.Equal(3, System.Math.Abs(p.Shapes[1].Position[0]), 6);
            Assert.Equal(new[] { "Skin", "Red", "Canopy" }, p.Shapes.Select(s => p.Materials.Single(m => m.Id == s.MaterialId).Name));
            var skin = p.Materials[0];
            Assert.Equal(0.6, skin.Smoothness, 6);
            Assert.True(p.Images.ContainsKey(skin.Picture!));
            Assert.NotNull(p.Shapes[0].FaceUvs);
            Assert.Null(p.Shapes[1].FaceUvs);   // no picture on it, so nothing to keep
            Assert.Equal(MaterialDef.Glass, p.Materials[2].Kind);
            Assert.Equal(0.3, p.Materials[2].Color[3], 6);
            foreach (var s in p.Shapes) Assert.True(ShapeMesh.SignedVolume(PolyMesh.FromShape(s)) > 0, s.Name + " is inside out");
            Assert.Empty(p.Notes);
        }

        [Fact]
        public void ChosenPartsOnlyAndAsOne()
        {
            Assert.Equal("Wing", Assert.Single(ModelPlace.Place(Three(), new[] { 1 }, Nose).Shapes).Name);
            var one = ModelPlace.Place(Three(), null, Nose, join: true);
            var shape = Assert.Single(one.Shapes);
            Assert.Null(shape.MaterialId);
            Assert.Equal(3, shape.MaterialIds!.Count);
            Assert.Equal(new[] { 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 1, 1, 2, 2, 2, 2, 2, 2 }, shape.FaceMaterials);
            Assert.Throws<MeshOpException>(() => ModelPlace.Place(Three(), new int[0], Nose));
        }

        [Fact]
        public void SameMaterialOnce()
        {
            var s = Three();
            s.Nodes.Clear();
            for (int i = 0; i < 200; i++) s.Nodes.Add(new ModelNode { Name = "Rivet " + i, Mesh = Box(new Vec3(i % 10, 0, i / 10.0), 0.1, 0.1, 0.1, 1) });
            var p = ModelPlace.Place(s, null, Nose);
            Assert.Equal(200, p.Shapes.Count);
            Assert.Equal("Red", Assert.Single(p.Materials).Name);
            // The same model again gives the same entry, so a second import adds nothing.
            Assert.Equal(p.Materials[0].Id, ModelPlace.Place(s, new[] { 5 }, Nose).Materials[0].Id);
        }

        [Fact]
        public void ThreeHundredMaterialsBecomeSixtyFour()
        {
            var s = new ModelScene();
            for (int i = 0; i < 300; i++)
            {
                s.Materials.Add(new ModelMaterial { Name = "M" + i, Color = new[] { i / 300.0, 0.5, 1 - i / 300.0, 1 } });
                s.Nodes.Add(new ModelNode { Name = "P" + i, Mesh = Box(new Vec3(0, 0, i * 0.03), 1, 1, i < 64 ? 0.02 : 0.01, i) });
            }
            var p = ModelPlace.Place(s, null, Nose);
            Assert.Equal(64, p.Materials.Count);
            Assert.Contains(p.Notes, n => n.Contains("300 materials"));
            Assert.Equal(ModelPlace.MaxParts, p.Shapes.Count);
            Assert.Contains(p.Notes, n => n.Contains("300 parts"));
            var ids = p.Materials.Select(m => m.Id).ToHashSet();
            Assert.All(p.Shapes, x => Assert.True(x.MaterialId != null ? ids.Contains(x.MaterialId) : x.MaterialIds!.All(ids.Contains)));
        }

        [Fact]
        public void PictureTravelsIntoTheFile()
        {
            var p = ModelPlace.Place(Three(), null, Nose);
            var spec = With(p);
            var plane = DesignGenerator.Generate(spec);
            var path = Temp();
            try
            {
                BuilderPackage.Write(path, spec, plane, decalImages: p.Images);
                var back = BuilderPackage.Read(path);
                Assert.True(back.FromBuilderData);
                var body = back.Spec.Shapes.Single(s => s.Name == "Body");
                Assert.Equal(p.Shapes[0].FaceUvs, body.FaceUvs);
                var name = p.Materials[0].Picture!;
                Assert.Equal(p.Images[name], back.Contents.DecalImages[name]);
                var mesh = back.SourceMeshes.Single(m => m.Name == "Body");
                Assert.True(mesh.HasPictureUvs());
                Assert.Equal(20, mesh.Vertices.Length / 3);   // a box's eight corners, split where faces put them on different places of the picture
                Assert.Equal(name, DesignMaterials.ForSlot(back.Contents.Design, mesh, 0).Picture);
                Assert.Equal(SkinTexture.Smooth, DesignMaterials.SkinOf(back.Contents.Design, DesignMaterials.ForSlot(back.Contents.Design, mesh, 0)));
                Assert.Null(back.SourceMeshes.Single(m => m.Name == "Wing").PictureUvs);
                // Only the finished plane, as another program would have it.
                var fixedOnes = SpecFromDesign.Create(back.Contents.Design, back.SourceMeshes);
                var again = DesignGenerator.Generate(fixedOnes, back.SourceMeshes);
                Assert.Equal(mesh.PictureUvs, again.Meshes.Single(m => m.Name == "Body").PictureUvs);
            }
            finally { File.Delete(path); }
        }

        [Fact]
        public void EachCornerKeepsItsPlaceOnThePicture()
        {
            var p = ModelPlace.Place(Three(), new[] { 0 }, Nose);
            var s = p.Shapes[0];
            // The nose face (+z, wound for the file): its first corner is at the picture's bottom left.
            foreach (int levels in new[] { 0, 2 })
            {
                s.Subdivision = levels;
                foreach (var scale in new[] { new[] { 1.0, 1, 1 }, new[] { -1.0, 1, 1 } })
                {
                    s.Scale = scale;
                    var m = ShapeMesh.ToMeshData(s);
                    Assert.True(m.HasPictureUvs());
                    var poly = PolyMesh.FromShape(s);
                    if (levels > 0) continue;
                    for (int f = 0; f < poly.Faces.Count; f++)
                        for (int c = 0; c < 4; c++)
                        {
                            var at = poly.Vertices[poly.Faces[f][c]];
                            double x = at.X * scale[0], u = poly.FaceUvs![f]![c * 2], v = poly.FaceUvs[f]![c * 2 + 1];
                            Assert.Contains(Enumerable.Range(0, m.Vertices.Length / 3), i => System.Math.Abs(m.Vertices[i * 3] - x) < 1e-5 && System.Math.Abs(m.Vertices[i * 3 + 1] - at.Y) < 1e-5
                                && System.Math.Abs(m.Vertices[i * 3 + 2] - at.Z) < 1e-5 && m.PictureUvs![i * 2] == (float)u && m.PictureUvs[i * 2 + 1] == (float)v);
                        }
                }
            }
        }

        [Fact]
        public void CutSkinsKeepTheirPictures()
        {
            // A window with a frame cuts the body's side; what is left still lies right on its picture.
            var spec = With(ModelPlace.Place(Three(), new[] { 0 }, Nose));
            spec.Fuselages.Clear(); spec.Openings.Clear(); spec.Cockpit = null;
            spec.Openings.Add(new OpeningSpec { Id = "w", Name = "Window", Kind = OpeningSpec.Window, Position = new[] { 0.8, 0.1, 2 }, Normal = new double[] { 1, 0, 0 }, WidthM = 0.4, HeightM = 0.3, FrameM = 0.03 });
            var plane = DesignGenerator.Generate(spec);
            Assert.DoesNotContain(plane.Notes, n => n.ItemId == "w");
            var cut = plane.Meshes.Single(m => m.Name == "Body");
            Assert.True(cut.HasPictureUvs());
            Assert.True(cut.Vertices.Length / 3 > 40);
            int skin = plane.Design.Materials.FindIndex(m => m.Picture != null), side = 0, frame = 0;
            for (int t = 0; t < cut.Triangles.Length; t += 3)
            {
                if (cut.Materials![cut.TriangleMaterials[t / 3]] != skin) continue;
                var c = Enumerable.Range(t, 3).Select(k => cut.Triangles[k]).ToList();
                bool flat = c.All(k => System.Math.Abs(cut.Vertices[k * 3] - 0.8f) < 1e-5);
                foreach (int k in c)
                {
                    float y = cut.Vertices[k * 3 + 1], z = cut.Vertices[k * 3 + 2], u = cut.PictureUvs![k * 2], v = cut.PictureUvs[k * 2 + 1];
                    double up = (y + 0.7) / 1.4, along = (z + 6) / 12;
                    if (flat) { side++; Assert.True((System.Math.Abs(u - up) < 1e-3 && System.Math.Abs(v - along) < 1e-3) || (System.Math.Abs(v - up) < 1e-3 && System.Math.Abs(u - along) < 1e-3), $"{y} {z}: {u} {v}"); }
                    // The frame stands a little proud and takes the colour its window has on the picture.
                    else if (System.Math.Abs(z - 2) < 0.4 && System.Math.Abs(y - 0.1) < 0.4 && cut.Vertices[k * 3] > 0.78) { frame++; Assert.InRange(System.Math.Abs(u - v), 0.05, 0.2); }
                }
            }
            Assert.True(side > 12 && frame > 20, $"{side} {frame}");
        }

        [Fact]
        public void OldFilesReadTheSame()
        {
            foreach (var t in Templates.All)
            {
                var plane = DesignGenerator.Generate(t.Create());
                Assert.DoesNotContain("picture", OplanePackage.ToJson(plane.Design));
                Assert.DoesNotContain("picture", OplanePackage.ToJson(plane.Meshes));
            }
            var shape = OplanePackage.ToJson(new ShapeSpec());
            foreach (var key in new[] { "material_ids", "face_materials", "face_uvs", "model_ref" }) Assert.DoesNotContain(key, shape);
        }

        [Fact]
        public void BadPictureUvsAreDropped()
        {
            foreach (var bad in new[] { new float[] { 1, 2 }, null, new float[72] })
            {
                var plane = DesignGenerator.Generate(With(ModelPlace.Place(Three(), new[] { 0 }, Nose)));
                var mesh = plane.Meshes.Single(m => m.Name == "Body");
                if (bad == null) mesh.PictureUvs![3] = float.NaN; else mesh.PictureUvs = bad;
                DesignValidator.Check(plane.Design, plane.Meshes);
                Assert.Null(mesh.PictureUvs);
            }
            // The same in the builder's own data: the shape stays, its picture goes.
            var s = ModelPlace.Place(Three(), new[] { 0 }, Nose).Shapes[0];
            s.FaceUvs![2] = new[] { 1.0, double.NaN, 0, 0, 0, 0, 0, 0 }; s.FaceUvs[3] = new[] { 1.0 };
            var poly = PolyMesh.FromShape(s);
            Assert.Null(poly.FaceUvs![2]); Assert.Null(poly.FaceUvs[3]); Assert.NotNull(poly.FaceUvs[4]);
            s.MaterialIds = new List<string?> { "a" }; s.FaceMaterials = new List<int> { 0 };
            Assert.Null(PolyMesh.FromShape(s).FaceMaterials);
        }

        [Fact]
        public void NamesThatArentPicturesAreDropped()
        {
            var plane = DesignGenerator.Generate(With(ModelPlace.Place(Three(), null, Nose)));
            plane.Design.Materials.First(m => m.Picture != null).NormalPicture = "../../secret.png";
            for (int i = 0; i < 80; i++) plane.Design.Materials.Add(new MaterialDef { Name = "P" + i, Picture = i.ToString("x40") + ".png" });
            DesignValidator.Check(plane.Design, plane.Meshes);
            Assert.All(plane.Design.Materials, m => Assert.Null(m.NormalPicture));
            Assert.Equal(MaterialDef.MaxPictures, plane.Design.Materials.SelectMany(m => m.Pictures()).Distinct().Count());
        }

        [Fact]
        public void PicturesTheGameCantTakeAreNamed()
        {
            var s = Three();
            s.Images.Add(new ModelImage { Name = "huge.png", Bytes = Picture(2100) });
            s.Images.Add(new ModelImage { Name = "odd.webp", Bytes = System.Text.Encoding.ASCII.GetBytes("RIFF....WEBPVP8 ") });
            s.Materials[0].NormalImage = 1; s.Materials[0].GlowImage = 2;
            Assert.Equal(new[] { (1, 2100), (2, 0) }, ModelPlace.Unfit(s).Select(u => (u.Image, u.Width)));
            var p = ModelPlace.Place(s, null, Nose);
            Assert.NotNull(p.Materials[0].Picture);
            Assert.Null(p.Materials[0].NormalPicture);
            Assert.Contains(p.Notes, n => n == "The picture \"huge.png\" is 2100 x 2100 pixels, and the game takes up to 2048, so it was left out.");
            Assert.Contains(p.Notes, n => n.Contains("odd.webp"));
        }

        [Fact]
        public void ModelFileIsLeftOutWhenSharing()
        {
            var model = Enumerable.Range(0, 5000).Select(i => (byte)(i * 7)).ToArray();
            var file = BuilderJson.Sha1(model) + ".glb";
            var p = ModelPlace.Place(Three(), null, Nose, file: file);
            Assert.All(p.Shapes, s => Assert.Equal(file, s.ModelRef!.File));
            Assert.Equal(new[] { 0, 1, 2 }, p.Shapes.Select(s => s.ModelRef!.Node));
            var spec = With(p);
            var path = Temp();
            try
            {
                BuilderPackage.Write(path, spec, DesignGenerator.Generate(spec), decalImages: p.Images, models: new Dictionary<string, byte[]> { [file] = model });
                Assert.Equal(model, BuilderPackage.Read(path).Models[file]);
                var shared = BuilderPackage.WithoutReferences(File.ReadAllBytes(path));
                using (var zip = new ZipArchive(new MemoryStream(shared))) Assert.DoesNotContain(zip.Entries, e => e.FullName.StartsWith("models/"));
                var back = BuilderPackage.Read(new MemoryStream(shared));
                Assert.True(back.FromBuilderData);
                Assert.Empty(back.Models);
                Assert.NotEmpty(back.Contents.DecalImages);   // the pictures are part of the plane
            }
            finally { File.Delete(path); }
        }

        [Fact]
        public void MovingPartsMoveAndHangOnEachOther()
        {
            var s = Three();
            s.Nodes.Add(new ModelNode { Name = "Gear leg", Local = Mat4.Trs(new double[] { 1, -1, 0 }, new double[] { 0, 0, 0, 1 }, new double[] { 1, 1, 1 }), Mesh = Box(new Vec3(0, -0.5, 0), 0.2, 1, 0.2, 1) });
            s.Nodes.Add(new ModelNode { Name = "Gear door", Parent = 3, Local = Mat4.Trs(new double[] { 0.2, 0, 0 }, new double[] { 0, 0, 0, 1 }, new double[] { 1, 1, 1 }), Mesh = Box(new Vec3(0, -0.5, 0), 0.02, 0.8, 0.4, 1) });
            s.Nodes.Add(new ModelNode { Name = "Lamp", Parent = 3, Mesh = Box(new Vec3(0, -0.2, 0.2), 0.1, 0.1, 0.1, 1) });
            ModelTrack Turn(int node, double degrees, int axis)
            {
                var q = new double[4]; q[axis] = System.Math.Sin(degrees * System.Math.PI / 360); q[3] = System.Math.Cos(degrees * System.Math.PI / 360);
                return new ModelTrack { Node = node, Path = "rotation", Times = new double[] { 0, 2 }, Values = new[] { new double[] { 0, 0, 0, 1 }, q } };
            }
            var clip = new ModelClip { Name = "Action" };
            clip.Tracks.Add(Turn(3, 90, 0)); clip.Tracks.Add(Turn(4, 70, 2));
            s.Clips.Add(clip);
            var p = ModelPlace.Place(s, null, Nose);
            ShapeSpec Of(string name) => p.Shapes.Single(x => x.Name == name);
            Assert.Null(Of("Body").Motion);
            Assert.Equal(MotionDef.Gear, Of("Gear leg").Motion!.Driver);
            Assert.Null(Of("Gear leg").Motion!.AttachedTo);
            Assert.Equal(Of("Gear leg").Id, Of("Gear door").Motion!.AttachedTo);
            // The lamp sits on the leg: the same movement about the same hinge.
            Assert.Equal(Of("Gear leg").Motion!.Pivot, Of("Lamp").Motion!.Pivot);
            Assert.Equal(90, System.Math.Abs(Of("Lamp").Motion!.Amount), 1);
            // Joined, the still parts are one and the moving ones stay as they were.
            Assert.Equal(4, ModelPlace.Place(s, null, Nose, join: true).Shapes.Count);
            var plane = DesignGenerator.Generate(With(p));
            Assert.Equal(plane.Meshes.FindIndex(m => m.Name == "Gear leg"), plane.Meshes.Single(m => m.Name == "Gear door").Motion!.ParentMesh);
        }

        [Fact]
        public void FarOffModelsComeToTheMiddle()
        {
            var s = Three();
            s.Nodes[0].Local = Mat4.Trs(new double[] { 500, 0, 0 }, new double[] { 0, 0, 0, 1 }, new double[] { 1, 1, 1 });
            s.Nodes.RemoveAt(2);
            var p = ModelPlace.Place(s, null, Nose);
            Assert.True(p.Shapes.All(x => System.Math.Abs(x.Position[0]) < 6), string.Join(" ", p.Shapes.Select(x => x.Position[0])));
        }
    }
}
