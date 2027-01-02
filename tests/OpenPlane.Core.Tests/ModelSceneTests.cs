using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Builder.Models;
using OpenPlane.Core.Math;
using Xunit;

namespace OpenPlane.Core.Tests
{
    /// <summary>Whole models: parts with their names and places, materials, pictures and moving clips, from glTF and .obj.</summary>
    public class ModelSceneTests
    {
        private static readonly byte[] Png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4 };

        /// <summary>Puts together a small glTF: data blocks go in one after the other.</summary>
        private sealed class Gltf
        {
            private readonly MemoryStream _bin = new MemoryStream();
            public readonly JObject Json = new JObject
            {
                ["asset"] = new JObject { ["version"] = "2.0" }, ["scene"] = 0,
                ["scenes"] = new JArray(new JObject { ["nodes"] = new JArray(0) }), ["nodes"] = new JArray(), ["meshes"] = new JArray(),
                ["bufferViews"] = new JArray(), ["accessors"] = new JArray(), ["buffers"] = new JArray(new JObject()),
            };

            public int View(byte[] data)
            {
                while (_bin.Length % 4 != 0) _bin.WriteByte(0);
                ((JArray)Json["bufferViews"]!).Add(new JObject { ["buffer"] = 0, ["byteOffset"] = _bin.Length, ["byteLength"] = data.Length });
                _bin.Write(data, 0, data.Length);
                return ((JArray)Json["bufferViews"]!).Count - 1;
            }

            public int Floats(string type, params float[] v)
            {
                var b = new byte[v.Length * 4];
                Buffer.BlockCopy(v, 0, b, 0, b.Length);
                int per = type switch { "SCALAR" => 1, "VEC2" => 2, "VEC3" => 3, "VEC4" => 4, _ => 16 };
                return Accessor(b, 5126, v.Length / per, type);
            }

            public int Accessor(byte[] data, int component, int count, string type, bool normalized = false)
            {
                var a = new JObject { ["bufferView"] = View(data), ["componentType"] = component, ["count"] = count, ["type"] = type };
                if (normalized) a["normalized"] = true;
                ((JArray)Json["accessors"]!).Add(a);
                return ((JArray)Json["accessors"]!).Count - 1;
            }

            public int Mesh(JObject attributes, int? material = null, int? indices = null)
            {
                var p = new JObject { ["attributes"] = attributes };
                if (material is int m) p["material"] = m;
                if (indices is int i) p["indices"] = i;
                ((JArray)Json["meshes"]!).Add(new JObject { ["primitives"] = new JArray(p) });
                return ((JArray)Json["meshes"]!).Count - 1;
            }

            public int Node(JObject n) { ((JArray)Json["nodes"]!).Add(n); return ((JArray)Json["nodes"]!).Count - 1; }

            public byte[] Glb()
            {
                var bin = _bin.ToArray();
                Json["buffers"]![0]!["byteLength"] = bin.Length;
                return ModelSceneTests.Glb(Json, bin);
            }

            public byte[] Data => _bin.ToArray();
        }

        private static byte[] Glb(JObject json, byte[] bin)
        {
            var j = Encoding.UTF8.GetBytes(json.ToString(Newtonsoft.Json.Formatting.None));
            int jPad = (4 - j.Length % 4) % 4, bPad = (4 - bin.Length % 4) % 4;
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            w.Write(0x46546C67u); w.Write(2u); w.Write((uint)(12 + 8 + j.Length + jPad + 8 + bin.Length + bPad));
            w.Write((uint)(j.Length + jPad)); w.Write(0x4E4F534Au); w.Write(j); for (int i = 0; i < jPad; i++) w.Write((byte)' ');
            w.Write((uint)(bin.Length + bPad)); w.Write(0x004E4942u); w.Write(bin); for (int i = 0; i < bPad; i++) w.Write((byte)0);
            w.Flush();
            return ms.ToArray();
        }

        private static readonly float[] Triangle = { 0, 0, 0, 1, 0, 0, 0, 1, 0 };

        /// <summary>A body with a flap 2 m back on it; the flap is painted, pictured and swings.</summary>
        private static Gltf BodyWithFlap()
        {
            var g = new Gltf();
            int pos = g.Floats("VEC3", Triangle), uv = g.Floats("VEC2", 0, 0, 1, 0, 0, 1);
            int body = g.Mesh(new JObject { ["POSITION"] = pos }), flap = g.Mesh(new JObject { ["POSITION"] = pos, ["TEXCOORD_0"] = uv }, material: 0);
            g.Node(new JObject { ["name"] = "Body", ["mesh"] = body, ["translation"] = new JArray(10, 0, 0), ["children"] = new JArray(1) });
            g.Node(new JObject { ["name"] = "Flap", ["mesh"] = flap, ["translation"] = new JArray(-2, 0, 0) });
            g.Json["images"] = new JArray(new JObject { ["name"] = "flap paint", ["mimeType"] = "image/png", ["bufferView"] = g.View(Png) });
            g.Json["textures"] = new JArray(new JObject { ["source"] = 0 });
            g.Json["materials"] = new JArray(new JObject
            {
                ["name"] = "Grey", ["alphaMode"] = "BLEND", ["emissiveFactor"] = new JArray(1, 0, 0),
                ["pbrMetallicRoughness"] = new JObject { ["baseColorFactor"] = new JArray(0.2140411, 1, 0, 0.5), ["metallicFactor"] = 0.25, ["roughnessFactor"] = 0.75, ["baseColorTexture"] = new JObject { ["index"] = 0 } },
            });
            double h = System.Math.Sqrt(0.5);
            int time = g.Floats("SCALAR", 0, 1), turn = g.Floats("VEC4", 0, 0, 0, 1, 0, 0, (float)h, (float)h);
            g.Json["animations"] = new JArray(new JObject
            {
                ["name"] = "Flap down",
                ["samplers"] = new JArray(new JObject { ["input"] = time, ["output"] = turn }),
                ["channels"] = new JArray(new JObject { ["sampler"] = 0, ["target"] = new JObject { ["node"] = 1, ["path"] = "rotation" } }),
            });
            return g;
        }

        [Fact]
        public void NodesKeepNamesPlacesAndParents()
        {
            var s = GltfReader.Read(BodyWithFlap().Glb());
            Assert.Equal(new[] { "Body", "Flap" }, s.Nodes.Select(n => n.Name));
            Assert.Equal(-1, s.Nodes[0].Parent);
            Assert.Equal(0, s.Nodes[1].Parent);
            Assert.Equal(8, Mat4.Apply(s.World(1), Vec3.Zero).X, 6);   // 10 with the body, 2 back on it
            Assert.False(s.ZUp);
            Assert.Null(s.Forward);
        }

        [Fact]
        public void ForwardComesFromOpenPlanesOwnFiles()
        {
            var g = BodyWithFlap();
            g.Json["asset"]!["extras"] = new JObject { ["openplane"] = new JObject { ["forward"] = "+z" } };
            Assert.Equal("+z", GltfReader.Read(g.Glb()).Forward);
            g.Json["asset"]!["extras"]!["openplane"]!["forward"] = "up a bit";
            Assert.Null(GltfReader.Read(g.Glb()).Forward);
        }

        [Fact]
        public void MaterialsAndPicturesAreRead()
        {
            var s = GltfReader.Read(BodyWithFlap().Glb());
            var m = Assert.Single(s.Materials);
            Assert.Equal("Grey", m.Name);
            Assert.Equal(0.5, m.Color[0], 3);   // 0.214 of the light is half way for the eye
            Assert.Equal(new[] { 1.0, 0, 0.5 }, m.Color.Skip(1));
            Assert.Equal(0.25, m.Metallic, 6);
            Assert.Equal(0.75, m.Roughness, 6);
            Assert.Equal(new[] { 1.0, 0, 0 }, m.Glow);
            Assert.True(m.SeeThrough);
            Assert.Equal(0, m.ColorImage);
            Assert.Equal(-1, m.NormalImage);
            Assert.Equal(Png, Assert.Single(s.Images).Bytes);

            Assert.Equal(-1, Assert.Single(s.Nodes[0].Mesh!.FaceMaterials));
            Assert.Null(s.Nodes[0].Mesh!.FaceUvs);
            Assert.Equal(0, Assert.Single(s.Nodes[1].Mesh!.FaceMaterials));
            var uv = Assert.Single(s.Nodes[1].Mesh!.FaceUvs!)!;
            Assert.Equal(new[] { 0.0, 1 }, uv[0]);   // glTF counts from the top left, OpenPlane from the bottom left
            Assert.Equal(new[] { 0.0, 0 }, uv[2]);
        }

        /// <summary>As Blender writes WebP: the picture only hangs on the extension. The page makes it a PNG.</summary>
        [Fact]
        public void WebPPicturesAreKeptForThePageToTurn()
        {
            var webp = new byte[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F', 4, 0, 0, 0, (byte)'W', (byte)'E', (byte)'B', (byte)'P', 1, 2 };
            var g = BodyWithFlap();
            g.Json["images"] = new JArray(new JObject { ["mimeType"] = "image/webp", ["bufferView"] = g.View(webp) });
            g.Json["textures"] = new JArray(new JObject { ["extensions"] = new JObject { ["EXT_texture_webp"] = new JObject { ["source"] = 0 } } });
            var s = GltfReader.Read(g.Glb());
            Assert.Equal(0, s.Materials[0].ColorImage);
            Assert.Equal(webp, Assert.Single(s.Images).Bytes);
            Assert.Equal("isn't a PNG or JPEG picture", Assert.Single(ModelPlace.Unfit(s)).Why);
            g.Json["textures"] = new JArray(new JObject { ["extensions"] = new JObject { ["KHR_texture_basisu"] = new JObject { ["source"] = 0 } } });
            Assert.Contains(GltfReader.Read(g.Glb()).Notes, n => n.Contains("KTX2"));
        }

        [Fact]
        public void PackedPointsReadLikePlainOnes()
        {
            // The same triangle as signed shorts of 1/32767 (KHR_mesh_quantization), the scale on the node.
            var g = new Gltf();
            var packed = new short[] { 0, 0, 0, 0, 32767, 0, 0, 0, 0, 32767, 0, 0 };   // (each point padded to 8 bytes)
            var bytes = new byte[packed.Length * 2];
            Buffer.BlockCopy(packed, 0, bytes, 0, bytes.Length);
            int a = g.Accessor(bytes, 5122, 3, "VEC3", normalized: true);
            g.Json["bufferViews"]![(int)g.Json["accessors"]![a]!["bufferView"]!]!["byteStride"] = 8;
            g.Json["extensionsRequired"] = new JArray("KHR_mesh_quantization");
            g.Node(new JObject { ["mesh"] = g.Mesh(new JObject { ["POSITION"] = a }), ["scale"] = new JArray(4, 4, 4) });
            var s = GltfReader.Read(g.Glb());
            var (pts, faces) = ModelReader.Flatten(s);
            Assert.Single(faces);
            Assert.Equal(4, pts[1].X, 6);
            Assert.Equal(4, pts[2].Y, 6);
        }

        [Fact]
        public void SparsePointsAreMoved()
        {
            var g = new Gltf();
            int a = g.Floats("VEC3", Triangle);
            int at = g.View(new byte[] { 2, 0 });
            var moved = new byte[12];
            Buffer.BlockCopy(new float[] { 0, 7, 0 }, 0, moved, 0, 12);
            int to = g.View(moved);
            g.Json["accessors"]![a]!["sparse"] = new JObject { ["count"] = 1, ["indices"] = new JObject { ["bufferView"] = at, ["componentType"] = 5123 }, ["values"] = new JObject { ["bufferView"] = to } };
            g.Node(new JObject { ["mesh"] = g.Mesh(new JObject { ["POSITION"] = a }) });
            Assert.Equal(7, GltfReader.Read(g.Glb()).Nodes[0].Mesh!.Points[2].Y, 6);
        }

        [Fact]
        public void ClipsAreRead()
        {
            var c = Assert.Single(GltfReader.Read(BodyWithFlap().Glb()).Clips);
            Assert.Equal("Flap down", c.Name);
            var t = Assert.Single(c.Tracks);
            Assert.Equal(1, t.Node);
            Assert.Equal("rotation", t.Path);
            Assert.Equal(new[] { 0.0, 1 }, t.Times);
            Assert.Equal(0.7071, t.Values[1][2], 3);
        }

        [Fact]
        public void APosedModelComesInPosed()
        {
            // One bone, 5 m up; the bind matrix takes the mesh to the bone's own place first.
            var g = new Gltf();
            int pos = g.Floats("VEC3", Triangle);
            int joints = g.Accessor(new byte[12], 5121, 3, "VEC4"), weights = g.Floats("VEC4", 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0);
            int bind = g.Floats("MAT4", 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, -3, 0, 0, 1);
            g.Node(new JObject { ["name"] = "Leg", ["mesh"] = g.Mesh(new JObject { ["POSITION"] = pos, ["JOINTS_0"] = joints, ["WEIGHTS_0"] = weights }), ["skin"] = 0, ["translation"] = new JArray(100, 0, 0) });
            g.Node(new JObject { ["name"] = "Bone", ["translation"] = new JArray(0, 5, 0) });
            g.Json["scenes"]![0]!["nodes"] = new JArray(0, 1);
            g.Json["skins"] = new JArray(new JObject { ["joints"] = new JArray(1), ["inverseBindMatrices"] = bind });
            var s = GltfReader.Read(g.Glb());
            var (pts, _) = ModelReader.Flatten(s);
            Assert.Equal(3, pts.Count);
            Assert.Equal(-3, pts[0].X, 5);   // (the mesh's own node doesn't count on a skeleton)
            Assert.Equal(5, pts[0].Y, 5);
            Assert.Contains(s.Notes, n => n.Contains("skeleton"));
        }

        [Fact]
        public void HostileFilesAreRefused()
        {
            void Refused(byte[] data) => Assert.Throws<MeshOpException>(() => ModelReader.Read(data, "x.glb"));
            // Points past the end, a mesh that isn't there, numbers where lists belong, words where numbers belong, negative sizes.
            void With(Action<JObject> spoil) { var g = BodyWithFlap(); var glb = g.Glb(); spoil(g.Json); Refused(Glb(g.Json, g.Data)); Assert.NotNull(glb); }
            With(j => j["accessors"]![0]!["count"] = 2000000000);
            With(j => j["accessors"]![0]!["count"] = -1);
            With(j => j["accessors"]![0]!["byteOffset"] = -4);
            With(j => j["accessors"]![0]!["byteOffset"] = 4000000000);
            With(j => j["bufferViews"]![0]!["byteLength"] = 4000000000);
            With(j => j["bufferViews"]![0]!["buffer"] = 7);
            With(j => j["nodes"]![0]!["mesh"] = 99);
            With(j => j["nodes"]![0]!["translation"] = new JArray("far", "far", "away"));
            With(j => j["nodes"]![0]!["matrix"] = new JArray(Enumerable.Repeat((object)double.MaxValue, 16)));
            With(j => j["accessors"]![0]!["componentType"] = "float");
            With(j => j["animations"]![0]!["samplers"]![0]!["output"] = 0);
            Refused(BodyWithFlap().Glb().Take(200).ToArray());

            // A part that hangs on itself is read once, not for ever.
            var loop = BodyWithFlap();
            loop.Json["nodes"]![1]!["children"] = new JArray(0, 1);
            Assert.Equal(2, GltfReader.Read(loop.Glb()).Nodes.Count);
            // Far too many parts.
            var many = BodyWithFlap();
            many.Json["nodes"] = new JArray(Enumerable.Range(0, GltfReader.MaxNodes + 1).Select(_ => new JObject()));
            Assert.Contains("parts", Assert.Throws<MeshOpException>(() => GltfReader.Read(many.Glb())).Message);
        }

        [Fact]
        public void GltfWithFilesNextToIt()
        {
            var g = BodyWithFlap();
            g.Json["buffers"]![0]!["uri"] = "jet%20data.bin";
            g.Json["images"] = new JArray(new JObject { ["uri"] = "textures/flap.png" });
            var data = Encoding.UTF8.GetBytes(g.Json.ToString());
            var s = ModelReader.Read(data, "jet.gltf", NeighbourFiles.Of(new Dictionary<string, byte[]> { ["jet data.bin"] = g.Data, ["flap.png"] = Png }));
            Assert.Equal(Png, Assert.Single(s.Images).Bytes);
            Assert.Empty(s.Notes);

            // Without the picture it still comes in, and says so; without the data it can't.
            s = ModelReader.Read(data, "jet.gltf", NeighbourFiles.Of(new Dictionary<string, byte[]> { ["jet data.bin"] = g.Data }));
            Assert.Equal(-1, s.Materials[0].ColorImage);
            Assert.Contains("flap.png", Assert.Single(s.Notes));
            Assert.Contains("jet%20data.bin", Assert.Throws<MeshOpException>(() => ModelReader.Read(data, "jet.gltf")).Message);
        }

        // ------------------------------------------------------------ .obj

        private const string Obj = @"# two parts
mtllib jet paint.mtl
v 0 0 0
v 1 0 0
v 1 1 0
v 0 1 0
vt 0 0
vt 1 0
vt 1 1
vt 0 1
o Body
usemtl Grey paint
f 1/1 2/2 3/3 4/4
o Canopy
usemtl Glass
f -4 -3 \
  -2
f 1 1 2
";
        private const string Mtl = @"newmtl Grey paint
Kd 0.4 0.42 0.45
Ns 250
map_Kd -s 1 1 1 -bm 0.5 C:\work\body colour.png
newmtl Glass
Kd 0 0 0
d 0.3
Ke 0 1 0
";

        [Fact]
        public void ObjWithMaterials()
        {
            var files = new Dictionary<string, byte[]> { ["jet paint.mtl"] = Encoding.UTF8.GetBytes(Mtl), ["body colour.png"] = Png };
            var s = ModelReader.Read(Encoding.UTF8.GetBytes(Obj), "jet.obj", NeighbourFiles.Of(files));
            Assert.Equal(new[] { "Body", "Canopy" }, s.Nodes.Select(n => n.Name));
            Assert.Equal(4, s.Nodes[0].Mesh!.Points.Count);
            Assert.Equal(3, s.Nodes[1].Mesh!.Points.Count);
            Assert.Equal(4, Assert.Single(s.Nodes[0].Mesh!.Faces).Length);   // a four-cornered face stays one
            Assert.Equal(new[] { 1.0, 1 }, s.Nodes[0].Mesh!.FaceUvs![0]![2]);
            Assert.Null(s.Nodes[1].Mesh!.FaceUvs);

            var grey = s.Materials[s.Nodes[0].Mesh!.FaceMaterials[0]];
            Assert.Equal("Grey paint", grey.Name);
            Assert.Equal(0.5, grey.Roughness, 6);
            Assert.Equal(Png, s.Images[grey.ColorImage].Bytes);
            Assert.Equal(1, grey.Color[0]);   // (the picture says the colour)
            var glass = s.Materials[s.Nodes[1].Mesh!.FaceMaterials[0]];
            Assert.True(glass.SeeThrough);
            Assert.Equal(0.3, glass.Color[3], 6);
            Assert.Equal(1, glass.Glow[1]);
            Assert.Equal("1 broken face was left out.", Assert.Single(s.Notes));

            var alone = ModelReader.Read(Encoding.UTF8.GetBytes(Obj), "jet.obj");
            Assert.Equal("Glass", alone.Materials[alone.Nodes[1].Mesh!.FaceMaterials[0]].Name);
            Assert.Contains(alone.Notes, n => n.Contains("jet paint.mtl"));
        }

        [Fact]
        public void GroupsArePartsWhenThereAreNoObjects()
        {
            var s = ModelReader.Read(Encoding.UTF8.GetBytes("v 0 0 0\nv 1 0 0\nv 0 1 0\ng wing\nf 1 2 3\ng tail\nf 1 3 2\ng wing\nf 1 2 3\n"), "a.obj");
            Assert.Equal(new[] { "wing", "tail" }, s.Nodes.Select(n => n.Name));
            Assert.Equal(2, s.Nodes[0].Mesh!.Faces.Count);
        }

        [Fact]
        public void PathsCannotLeaveTheFolder()
        {
            foreach (var bad in new[] { "../../secret.png", @"..\secret.png", "a/../../b.png", "/etc/passwd", @"C:\x.png", @"\\server\share\x.png", "file:///c:/x", "a//b.png", "", "a\0b", ". ." })
                Assert.Null(NeighbourFiles.Plain(bad));
            Assert.Equal("textures/body.png", NeighbourFiles.Plain(@".\textures\body.png"));

            var folder = Path.Combine(Path.GetTempPath(), "op-near-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(folder, "model", "textures"));
            try
            {
                File.WriteAllBytes(Path.Combine(folder, "secret.png"), Png);
                File.WriteAllBytes(Path.Combine(folder, "model", "textures", "body.png"), Png);
                var near = NeighbourFiles.In(Path.Combine(folder, "model"));
                Assert.Equal(Png, near("textures/body.png"));
                Assert.Null(near("../secret.png"));
                Assert.Null(near(Path.Combine(folder, "secret.png")));
                Assert.Null(near("textures"));
                Assert.Null(near("missing.png"));
            }
            finally { Directory.Delete(folder, true); }
        }

        [Fact]
        public void StlIsOnePartNamedAfterTheFile()
        {
            var s = ModelReader.Read(Encoding.ASCII.GetBytes("solid a\nfacet normal 0 0 1\nouter loop\nvertex 0 0 0\nvertex 1 0 0\nvertex 0 1 0\nendloop\nendfacet\nendsolid"), "Left gear leg.stl");
            Assert.True(s.ZUp);
            Assert.Equal("Left gear leg", Assert.Single(s.Nodes).Name);
            Assert.Equal(-1, Assert.Single(s.Nodes[0].Mesh!.FaceMaterials));
        }
    }
}
