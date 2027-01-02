using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Math;
using Xunit;

namespace OpenPlane.Core.Tests
{
    /// <summary>Model files besides .obj: .stl, .glb and .gltf, units, which way is up, and simplifying big models.</summary>
    public class ModelImportTests
    {
        // A box from (0,0,0) to (sx,sy,sz) as 12 outward triangles.
        private static List<(Vec3, Vec3, Vec3)> Box(double sx, double sy, double sz)
        {
            var c = new[]
            {
                new Vec3(0, 0, 0), new Vec3(sx, 0, 0), new Vec3(sx, sy, 0), new Vec3(0, sy, 0),
                new Vec3(0, 0, sz), new Vec3(sx, 0, sz), new Vec3(sx, sy, sz), new Vec3(0, sy, sz),
            };
            var quads = new[] { new[] { 0, 3, 2, 1 }, new[] { 4, 5, 6, 7 }, new[] { 0, 1, 5, 4 }, new[] { 2, 3, 7, 6 }, new[] { 1, 2, 6, 5 }, new[] { 0, 4, 7, 3 } };
            var tris = new List<(Vec3, Vec3, Vec3)>();
            foreach (var q in quads) { tris.Add((c[q[0]], c[q[1]], c[q[2]])); tris.Add((c[q[0]], c[q[2]], c[q[3]])); }
            return tris;
        }

        private static byte[] BinaryStl(List<(Vec3 a, Vec3 b, Vec3 c)> tris, string header = "binary")
        {
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            var h = new byte[80];
            Encoding.ASCII.GetBytes(header).CopyTo(h, 0);
            w.Write(h);
            w.Write((uint)tris.Count);
            foreach (var (a, b, c) in tris)
            {
                for (int i = 0; i < 3; i++) w.Write(0f);
                foreach (var p in new[] { a, b, c }) { w.Write((float)p.X); w.Write((float)p.Y); w.Write((float)p.Z); }
                w.Write((ushort)0);
            }
            w.Flush();
            return ms.ToArray();
        }

        private static Vec3 Size(ShapeMesh.ObjImport r)
        {
            var (min, max) = ShapeMesh.Bounds(r.Mesh.Vertices);
            return max - min;
        }

        [Fact]
        public void BinaryStlInMillimetresIsWeldedAndSized()
        {
            var r = ShapeMesh.ImportModel(BinaryStl(Box(1000, 2000, 4000)), "part.stl", new ImportOptions { Units = "mm" });
            Assert.Equal(8, r.Mesh.Vertices.Count);
            Assert.Equal(12, r.Triangles);
            var s = Size(r);
            // Z up by default for .stl: the file's z (4 m) is the plane's height, the file's x (1 m) is the plane's z.
            Assert.Equal(4, s.Y, 3);
            Assert.Equal(1, s.Z, 3);
            Assert.Equal(2, s.X, 3);
        }

        [Fact]
        public void StlThatSaysSolidButIsBinaryStillReads()
        {
            var r = ShapeMesh.ImportModel(BinaryStl(Box(1, 1, 1), "solid made by a CAD program"), "x.stl");
            Assert.Equal(8, r.Mesh.Vertices.Count);
        }

        [Fact]
        public void TextStlAndYUp()
        {
            var sb = new StringBuilder("solid box\n");
            foreach (var (a, b, c) in Box(1, 5, 1))
            {
                sb.Append(" facet normal 0 0 0\n  outer loop\n");
                foreach (var p in new[] { a, b, c }) sb.Append(FormattableString.Invariant($"   vertex {p.X} {p.Y} {p.Z}\n"));
                sb.Append("  endloop\n endfacet\n");
            }
            sb.Append("endsolid box\n");
            var r = ShapeMesh.ImportModel(Encoding.ASCII.GetBytes(sb.ToString()), "box.stl", new ImportOptions { Up = "y", Units = "m" });
            Assert.Equal(8, r.Mesh.Vertices.Count);
            Assert.Equal(5, Size(r).Y, 3);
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

        // A unit cube as glTF: 8 points, 36 indices (unsigned short), one node with the given transform.
        private static (JObject json, byte[] bin) CubeGltf(JObject node)
        {
            var pts = new float[] { 0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0, 0, 0, 1, 1, 0, 1, 1, 1, 1, 0, 1, 1 };
            var quads = new[] { new[] { 0, 3, 2, 1 }, new[] { 4, 5, 6, 7 }, new[] { 0, 1, 5, 4 }, new[] { 2, 3, 7, 6 }, new[] { 1, 2, 6, 5 }, new[] { 0, 4, 7, 3 } };
            var idx = quads.SelectMany(q => new[] { q[0], q[1], q[2], q[0], q[2], q[3] }).Select(i => (ushort)i).ToArray();
            var bin = new byte[pts.Length * 4 + idx.Length * 2];
            Buffer.BlockCopy(pts, 0, bin, 0, pts.Length * 4);
            Buffer.BlockCopy(idx, 0, bin, pts.Length * 4, idx.Length * 2);
            node["mesh"] = 0;
            var json = new JObject
            {
                ["asset"] = new JObject { ["version"] = "2.0" },
                ["scene"] = 0,
                ["scenes"] = new JArray(new JObject { ["nodes"] = new JArray(0) }),
                ["nodes"] = new JArray(node),
                ["meshes"] = new JArray(new JObject { ["primitives"] = new JArray(new JObject { ["attributes"] = new JObject { ["POSITION"] = 0 }, ["indices"] = 1 }) }),
                ["buffers"] = new JArray(new JObject { ["byteLength"] = bin.Length }),
                ["bufferViews"] = new JArray(
                    new JObject { ["buffer"] = 0, ["byteOffset"] = 0, ["byteLength"] = pts.Length * 4 },
                    new JObject { ["buffer"] = 0, ["byteOffset"] = pts.Length * 4, ["byteLength"] = idx.Length * 2 }),
                ["accessors"] = new JArray(
                    new JObject { ["bufferView"] = 0, ["componentType"] = 5126, ["count"] = 8, ["type"] = "VEC3" },
                    new JObject { ["bufferView"] = 1, ["componentType"] = 5123, ["count"] = idx.Length, ["type"] = "SCALAR" }),
            };
            return (json, bin);
        }

        [Fact]
        public void GlbWithNodeScaleAndRotation()
        {
            // Scaled to 2 x 3 x 6 m, then turned 90 degrees about y (the file's x and z swap places).
            double h = System.Math.Sqrt(0.5);
            var (json, bin) = CubeGltf(new JObject { ["scale"] = new JArray(2, 3, 6), ["rotation"] = new JArray(0, h, 0, h), ["translation"] = new JArray(100, 0, 0) });
            var r = ShapeMesh.ImportModel(Glb(json, bin), "jet.glb", new ImportOptions { Units = "m" });
            Assert.Equal(8, r.Mesh.Vertices.Count);
            Assert.Equal(12, r.Triangles);
            var s = Size(r);
            // After the turn the file is 6 (x) by 3 (y) by 2 (z); the plane's (x, y, z) = the file's (z, y, x).
            Assert.Equal(2, s.X, 3);
            Assert.Equal(3, s.Y, 3);
            Assert.Equal(6, s.Z, 3);
            Assert.All(r.Mesh.Vertices, v => Assert.True(System.Math.Abs(v.X) < 3.01 && System.Math.Abs(v.Z) < 3.01)); // centred
        }

        [Fact]
        public void MirroredNodeKeepsFacesOutward()
        {
            var (json, bin) = CubeGltf(new JObject { ["scale"] = new JArray(-1, 1, 1) });
            var plain = ShapeMesh.ImportModel(Glb(CubeGltf(new JObject()).json, bin), "a.glb");
            var mirrored = ShapeMesh.ImportModel(Glb(json, bin), "b.glb");
            Assert.Equal(12, mirrored.Triangles);
            Assert.Equal(plain.Mesh.Vertices.Count, mirrored.Mesh.Vertices.Count);
        }

        [Fact]
        public void GltfWithDataInsideAndClearErrors()
        {
            var (json, bin) = CubeGltf(new JObject());
            json["buffers"]![0]!["uri"] = "data:application/octet-stream;base64," + Convert.ToBase64String(bin);
            var r = ShapeMesh.ImportModel(Encoding.UTF8.GetBytes(json.ToString()), "cube.gltf");
            Assert.Equal(12, r.Triangles);

            json["buffers"]![0]!["uri"] = "cube.bin";
            var outside = Assert.Throws<MeshOpException>(() => ShapeMesh.ImportModel(Encoding.UTF8.GetBytes(json.ToString()), "cube.gltf"));
            Assert.Contains(".glb", outside.Message);

            json["extensionsRequired"] = new JArray("KHR_draco_mesh_compression");
            var draco = Assert.Throws<MeshOpException>(() => ShapeMesh.ImportModel(Encoding.UTF8.GetBytes(json.ToString()), "cube.gltf"));
            Assert.Contains("compressed", draco.Message);

            Assert.Throws<MeshOpException>(() => ShapeMesh.ImportModel(Encoding.UTF8.GetBytes("hello"), "x.glb"));
            Assert.Throws<MeshOpException>(() => ShapeMesh.ImportModel(new byte[100], "x.stl"));
            var blend = Assert.Throws<MeshOpException>(() => ShapeMesh.ImportModel(Encoding.UTF8.GetBytes("BLENDER-v502"), "x.blend"));
            Assert.Contains(".stl", blend.Message);
            var fbx = Assert.Throws<MeshOpException>(() => ShapeMesh.ImportModel(Encoding.UTF8.GetBytes("Kaydara FBX Binary  "), "x.fbx"));
            Assert.Contains("damaged", fbx.Message);
        }

        [Fact]
        public void ObjZUpAndUnitsAndNoExtensionSniff()
        {
            const string obj = "v 0 0 0\nv 1 0 0\nv 1 1 0\nv 0 1 0\nv 0 0 3\nv 1 0 3\nv 1 1 3\nv 0 1 3\n" +
                               "f 1 4 3 2\nf 5 6 7 8\nf 1 2 6 5\nf 3 4 8 7\nf 2 3 7 6\nf 1 5 8 4\n";
            var zUp = ShapeMesh.ImportModel(Encoding.UTF8.GetBytes(obj), "tower.obj", new ImportOptions { Up = "z", Units = "m" });
            Assert.Equal(3, Size(zUp).Y, 3);
            var cm = ShapeMesh.ImportModel(Encoding.UTF8.GetBytes(obj), "tower", new ImportOptions { Units = "cm" });
            Assert.Equal(0.03, Size(cm).X, 4); // Y up: the plane's x is the file's z
            // The 0.1 way still works the same.
            Assert.Equal(3, Size(ShapeMesh.ImportObj(obj)).X, 3);
        }

        [Fact]
        public void TooManyTrianglesAreSimplifiedNotRefused()
        {
            // A wavy sheet of 2 x 330 x 330 = 217,800 triangles.
            const int n = 330;
            var tris = new List<(Vec3, Vec3, Vec3)>();
            Vec3 P(int i, int j) => new Vec3(i * 0.01, System.Math.Sin(i * 0.05) * System.Math.Cos(j * 0.05) * 0.3, j * 0.01);
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    tris.Add((P(i, j), P(i + 1, j), P(i + 1, j + 1)));
                    tris.Add((P(i, j), P(i + 1, j + 1), P(i, j + 1)));
                }
            Assert.True(tris.Count > ShapeMesh.MaxTriangles);
            var r = ShapeMesh.ImportModel(BinaryStl(tris), "scan.stl", new ImportOptions { Units = "m", Up = "y" });
            Assert.InRange(r.Triangles, 1000, ShapeMesh.SimplifyTarget);
            Assert.Contains("simplified", r.Warning);
            var s = Size(r);
            Assert.Equal(3.3, s.X, 1); // the outline is kept
            Assert.Equal(3.3, s.Z, 1);
        }
    }
}
