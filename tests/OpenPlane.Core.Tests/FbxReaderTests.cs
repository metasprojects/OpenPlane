using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Builder.Models;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;
using Xunit;

namespace OpenPlane.Core.Tests
{
    /// <summary>.fbx files: the same Blender scene saved as .fbx and .glb must come in alike, and text files with 3ds Max pivots too.</summary>
    public class FbxReaderTests
    {
        private static byte[] Data(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Data", name));

        /// <summary>A part's points as the plane gets them, in metres.</summary>
        private static List<Vec3> Placed(ModelScene s, string part, string forward)
        {
            int n = s.Nodes.FindIndex(x => x.Name == part); Assert.True(n >= 0, part); var m = Mat4.Multiply(ModelAxes.For(s, new ImportOptions { Forward = forward }).Matrix, s.World(n));
            return s.Nodes[n].Mesh!.Points.Select(p => Mat4.Apply(m, p)).ToList();
        }

        private static double Apart(List<Vec3> a, List<Vec3> b) => a.Max(p => b.Min(q => (p - q).Length));

        [Theory]
        [InlineData("model.fbx", "+z")]
        [InlineData("model-zup.fbx", "-y")]
        public void ABlenderSceneComesInTheSameAsItsGlb(string file, string forward)
        {
            var fbx = ModelReader.Read(Data(file), file); var glb = ModelReader.Read(Data("model.glb"), "model.glb");
            Assert.Equal(file == "model-zup.fbx", fbx.ZUp);
            foreach (var name in glb.Nodes.Where(n => n.Mesh != null).Select(n => n.Name))
            {
                var a = Placed(fbx, name, forward); var b = Placed(glb, name, "+z");
                Assert.True(Apart(a, b) < 0.0005 && Apart(b, a) < 0.0005, $"{name}: {Apart(a, b)} {Apart(b, a)}");
            }
            // A part on another part hangs on it.
            Assert.Equal("Wing left", fbx.Nodes[fbx.Nodes.Single(n => n.Name == "Lamp").Parent].Name);

            foreach (var g in glb.Materials)
            {
                var f = fbx.Materials.Single(m => m.Name == g.Name);
                if (g.ColorImage < 0) for (int i = 0; i < 4; i++) Assert.Equal(g.Color[i], f.Color[i], 2);
                Assert.Equal(g.Roughness, f.Roughness, 2); Assert.Equal(g.Metallic, f.Metallic, 2); Assert.Equal(g.SeeThrough, f.SeeThrough); for (int i = 0; i < 3; i++) Assert.Equal(g.Glow[i], f.Glow[i], 2);
            }
            // Two materials on one part.
            var body = fbx.Nodes.Single(n => n.Name == "Body").Mesh!; Assert.Equal(new[] { "Paint", "Steel" }, body.FaceMaterials.Distinct().Select(i => fbx.Materials[i].Name).OrderBy(x => x));
        }

        [Fact]
        public void PicturesInsideTheFileAndBesideItComeAlong()
        {
            var inside = FbxReader.Read(Data("model.fbx")); var m = inside.Materials.Single(x => x.Name == "Stripes");
            Assert.True(m.ColorImage >= 0); Assert.True(GltfReader.IsPicture(inside.Images[m.ColorImage].Bytes)); Assert.Empty(inside.Notes);
            var wing = inside.Nodes.Single(n => n.Name == "Wing left").Mesh!; Assert.All(wing.FaceUvs!, uv => Assert.NotNull(uv));

            var beside = FbxReader.Read(Data("model-zup.fbx"), name => name == "stripes.png" ? inside.Images[0].Bytes : null); Assert.Single(beside.Images);
            var gone = FbxReader.Read(Data("model-zup.fbx")); Assert.Empty(gone.Images); Assert.Contains("stripes.png", Assert.Single(gone.Notes));
        }

        [Fact]
        public void DoorsAndSlidesInTheFileMove()
        {
            foreach (var (file, forward) in new[] { ("model.fbx", "+z"), ("model.glb", "+z") })
            {
                // (Blender's .fbx has each movement on each moving part; only a part's own may stay.)
                var s = ModelReader.Read(Data(file), file); Assert.Equal(new[] { "Gear doorAction", "ProbeAction" }, s.Clips.Select(c => c.Name).OrderBy(n => n)); Assert.All(s.Clips, c => Assert.Single(c.Tracks.Select(t => t.Node).Distinct()));
                var to = ModelAxes.For(s, new ImportOptions { Forward = forward }).Matrix;
                var door = ClipToMotion.From(s, s.Nodes.FindIndex(n => n.Name == "Gear door"), to).motion!;
                Assert.False(door.Slide); Assert.Equal(95, System.Math.Abs(door.Amount), 1); Assert.Equal(1, System.Math.Abs(door.Axis[2]), 3); Assert.Equal(0.4, System.Math.Abs(door.Pivot[0]), 3); Assert.Equal(0.35, door.Pivot[1], 3);
                var probe = ClipToMotion.From(s, s.Nodes.FindIndex(n => n.Name == "Probe"), to).motion!;
                Assert.True(probe.Slide); Assert.Equal(1.2, probe.Amount, 2); Assert.Equal(1, probe.Axis[2], 3);
            }
        }

        // As 3ds Max writes them: inches, Z up, pivots, a pre-turn, a shape off its own middle, colours as seen on a screen.
        private const string Max = @"; FBX 7.4.0 project file
FBXHeaderExtension:  {
	FBXHeaderVersion: 1003
	FBXVersion: 7400
	Creator: ""FBX SDK/FBX Plugins version 2020.3""
}
GlobalSettings:  {
	Version: 1000
	Properties70:  {
		P: ""UpAxis"", ""int"", ""Integer"", """",2
		P: ""UnitScaleFactor"", ""double"", ""Number"", """",2.54
	}
}
Objects:  {
	Geometry: 100, ""Geometry::"", ""Mesh"" {
		Vertices: *24 {
			a: 0,0,0,100,0,0,100,50,0,0,50,0,
0,0,10,100,0,10,100,50,10,0,50,10
		}
		PolygonVertexIndex: *24 {
			a: 0,3,2,-2,4,5,6,-8,0,1,5,-5,1,2,6,-6,2,3,7,-7,3,0,4,-8
		}
		LayerElementMaterial: 0 {
			MappingInformationType: ""AllSame""
			ReferenceInformationType: ""IndexToDirect""
			Materials: *1 {
				a: 0
			}
		}
	}
	Model: 200, ""Model::Box001"", ""Mesh"" {
		Properties70:  {
			P: ""RotationPivot"", ""Vector3D"", ""Vector"", """",100,0,0
			P: ""PreRotation"", ""Vector3D"", ""Vector"", """",0,0,90
			P: ""Lcl Translation"", ""Lcl Translation"", """", ""A"",10,20,30
			P: ""Lcl Rotation"", ""Lcl Rotation"", """", ""A"",0,0,-90
			P: ""Lcl Scaling"", ""Lcl Scaling"", """", ""A"",2,1,1
			P: ""GeometricTranslation"", ""Vector3D"", ""Vector"", """",0,-25,0
		}
	}
	Material: 300, ""Material::Grey &quot;one&quot;"", """" {
		ShadingModel: ""phong""
		Properties70:  {
			P: ""DiffuseColor"", ""Color"", """", ""A"",0.5,0.25,0.125
			P: ""TransparencyFactor"", ""Number"", """", ""A"",1
			P: ""TransparentColor"", ""Color"", """", ""A"",0,0,0
		}
	}
	AnimationStack: 400, ""AnimStack::Take 001"", """" {
	}
	AnimationLayer: 401, ""AnimLayer::BaseLayer"", """" {
	}
	AnimationCurveNode: 402, ""AnimCurveNode::R"", """" {
	}
	AnimationCurve: 403, ""AnimCurve::"", """" {
		KeyTime: *2 {
			a: 0,92372316000
		}
		KeyValueFloat: *2 {
			a: -90,-30
		}
	}
}
Connections:  {
	C: ""OO"",200,0
	C: ""OO"",100,200
	C: ""OO"",300,200
	C: ""OO"",401,400
	C: ""OO"",402,401
	C: ""OP"",402,200, ""Lcl Rotation""
	C: ""OP"",403,402, ""d|Z""
}
";

        [Fact]
        public void ATextFileFrom3dsMaxStandsWhereItsPivotsPutIt()
        {
            var s = ModelReader.Read(Encoding.UTF8.GetBytes(Max), "thing"); Assert.True(s.ZUp); Assert.Equal(0.0254, s.UnitMetres, 6);
            int n = s.Nodes.FindIndex(x => x.Name == "Box001"); var w = s.World(n); var p = s.Nodes[n].Mesh!.Points.Select(q => Mat4.Apply(w, q)).ToList();
            // The turn and the pre-turn cancel out; twice as long along x, half its width to each side, moved by 10, 20, 30.
            Assert.Equal(10, p.Min(q => q.X), 6); Assert.Equal(210, p.Max(q => q.X), 6); Assert.Equal(-5, p.Min(q => q.Y), 6); Assert.Equal(45, p.Max(q => q.Y), 6); Assert.Equal(30, p.Min(q => q.Z), 6); Assert.Equal(40, p.Max(q => q.Z), 6);
            var m = Assert.Single(s.Materials); Assert.Equal("Grey \"one\"", m.Name); Assert.Equal(new[] { 0.5, 0.25, 0.125, 1 }, m.Color); Assert.False(m.SeeThrough);
            // It turns about its pivot: 100 along its own x, which is 110, 20 in the scene.
            var turn = ClipToMotion.From(s, n, Mat4.Identity).motion!; Assert.Equal(60, System.Math.Abs(turn.Amount), 2); Assert.Equal(110, turn.Pivot[0], 2); Assert.Equal(20, turn.Pivot[1], 2);
        }

        [Fact]
        public void DamagedAndOldFilesSaySo()
        {
            string Says(byte[] d) => Assert.Throws<MeshOpException>(() => ModelReader.Read(d, "x.fbx")).Message;
            var whole = Data("model.fbx"); var random = new Random(5);
            foreach (int cut in new[] { 30, 500, 5000, whole.Length / 2 }) Says(whole.Take(cut).ToArray());
            // Broken anywhere: it reads or it says why, and nothing else.
            for (int i = 0; i < 150; i++) { var bad = (byte[])whole.Clone(); for (int k = 0; k < 6; k++) bad[random.Next(27, bad.Length)] = (byte)random.Next(256); try { ModelReader.Read(bad, "x.fbx"); } catch (MeshOpException) { } }
            var old = (byte[])whole.Clone(); old[23] = 0xD4; old[24] = 0x17; Assert.Contains("6.1", Says(old));
            Assert.Contains("6.1", Says(Encoding.UTF8.GetBytes("; FBX 6.1.0 project file\nFBXHeaderExtension:  {\n FBXVersion: 6100\n}\n")));
            Says(Encoding.UTF8.GetBytes("; FBX 7.4.0 project file\nObjects: {")); Says(new byte[] { 1, 2, 3 });
        }
    }
}
