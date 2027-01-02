using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using OpenPlane.Core.Math;

namespace OpenPlane.Core.Builder.Models
{
    /// <summary>Writes a scene as one .glb file (glTF 2.0): named nodes, materials with their pictures, and movement clips. Nodes only move and turn.</summary>
    public static class GltfWriter
    {
        /// <summary>Faces meeting at less than about 40 degrees are shaded as one round surface, as in the builder and the game.</summary>
        private const double Crease = 0.77;

        public static byte[] Write(ModelScene s, JObject? extras = null)
        {
            var bin = new MemoryStream(); var views = new JArray(); var accessors = new JArray();
            int View(byte[] bytes, int? target)
            {
                while (bin.Length % 4 != 0) bin.WriteByte(0);
                var v = new JObject { ["buffer"] = 0, ["byteOffset"] = bin.Length, ["byteLength"] = bytes.Length };
                if (target != null) v["target"] = target;
                bin.Write(bytes, 0, bytes.Length); views.Add(v); return views.Count - 1;
            }
            int Floats(List<float> of, int each, string type, int? target, bool range)
            {
                var bytes = new byte[of.Count * 4]; Buffer.BlockCopy(of.ToArray(), 0, bytes, 0, bytes.Length);
                var a = new JObject { ["bufferView"] = View(bytes, target), ["componentType"] = 5126, ["count"] = of.Count / each, ["type"] = type };
                if (range) foreach (bool top in new[] { false, true })
                    a[top ? "max" : "min"] = new JArray(Enumerable.Range(0, each).Select(k => { float at = of[k]; for (int i = k; i < of.Count; i += each) at = top ? System.Math.Max(at, of[i]) : System.Math.Min(at, of[i]); return (object)at; }).ToArray());
                accessors.Add(a); return accessors.Count - 1;
            }
            int Indices(List<int> of, int points)
            {
                byte[] bytes;
                if (points <= 65535) { bytes = new byte[of.Count * 2]; Buffer.BlockCopy(of.Select(i => (ushort)i).ToArray(), 0, bytes, 0, bytes.Length); }
                else { bytes = new byte[of.Count * 4]; Buffer.BlockCopy(of.ToArray(), 0, bytes, 0, bytes.Length); }
                accessors.Add(new JObject { ["bufferView"] = View(bytes, 34963), ["componentType"] = points <= 65535 ? 5123 : 5125, ["count"] = of.Count, ["type"] = "SCALAR" });
                return accessors.Count - 1;
            }

            var meshes = new JArray(); var nodes = new JArray(); var children = new Dictionary<int, List<int>>(); var roots = new List<int>();
            for (int i = 0; i < s.Nodes.Count; i++)
            {
                int up = s.Nodes[i].Parent;
                if (up < 0) roots.Add(i); else { if (!children.TryGetValue(up, out var l)) children[up] = l = new List<int>(); l.Add(i); }
            }
            for (int i = 0; i < s.Nodes.Count; i++)
            {
                var n = s.Nodes[i]; var made = new JObject { ["name"] = n.Name };
                var (t, r) = Rigid(n.Local);
                if (t.Length > 1e-9) made["translation"] = new JArray(t.X, t.Y, t.Z);
                if (System.Math.Abs(r.W) < 1 - 1e-12) made["rotation"] = new JArray(r.X, r.Y, r.Z, r.W);
                if (children.TryGetValue(i, out var under)) made["children"] = new JArray(under);
                if (n.Extras != null) made["extras"] = n.Extras;
                if (n.Mesh != null && Primitives(n.Mesh, Floats, Indices) is { Count: > 0 } prims) { made["mesh"] = meshes.Count; meshes.Add(new JObject { ["name"] = n.Name, ["primitives"] = prims }); }
                nodes.Add(made);
            }

            var g = new JObject
            {
                ["asset"] = new JObject { ["version"] = "2.0", ["generator"] = "OpenPlane" }, ["scene"] = 0, ["scenes"] = new JArray(new JObject { ["nodes"] = new JArray(roots) }), ["nodes"] = nodes,
            };
            if (extras != null) g["asset"]!["extras"] = extras;
            if (meshes.Count > 0) g["meshes"] = meshes;
            if (s.Images.Count > 0)
            {
                g["images"] = new JArray(s.Images.Select(x => new JObject { ["name"] = x.Name, ["mimeType"] = x.Bytes.Length > 1 && x.Bytes[0] == 0xFF ? "image/jpeg" : "image/png", ["bufferView"] = View(x.Bytes, null) }));
                g["samplers"] = new JArray(new JObject { ["magFilter"] = 9729, ["minFilter"] = 9987, ["wrapS"] = 10497, ["wrapT"] = 10497 });
                g["textures"] = new JArray(Enumerable.Range(0, s.Images.Count).Select(i => new JObject { ["sampler"] = 0, ["source"] = i }));
            }
            if (s.Materials.Count > 0) g["materials"] = new JArray(s.Materials.Select(Material));
            if (s.Clips.Count > 0)
                g["animations"] = new JArray(s.Clips.Select(c =>
                {
                    var samplers = new JArray(); var channels = new JArray();
                    foreach (var k in c.Tracks)
                    {
                        channels.Add(new JObject { ["sampler"] = samplers.Count, ["target"] = new JObject { ["node"] = k.Node, ["path"] = k.Path } });
                        samplers.Add(new JObject
                        {
                            ["input"] = Floats(k.Times.Select(x => (float)x).ToList(), 1, "SCALAR", null, true), ["interpolation"] = "LINEAR",
                            ["output"] = Floats(k.Values.SelectMany(v => v.Select(x => (float)x)).ToList(), k.Path == "rotation" ? 4 : 3, k.Path == "rotation" ? "VEC4" : "VEC3", null, false),
                        });
                    }
                    return new JObject { ["name"] = c.Name, ["samplers"] = samplers, ["channels"] = channels };
                }));
            g["accessors"] = accessors; g["bufferViews"] = views;
            while (bin.Length % 4 != 0) bin.WriteByte(0);
            g["buffers"] = new JArray(new JObject { ["byteLength"] = bin.Length });

            var json = Encoding.UTF8.GetBytes(g.ToString(Newtonsoft.Json.Formatting.None)); int pad = (4 - json.Length % 4) % 4;
            var all = new MemoryStream(); var w = new BinaryWriter(all);
            w.Write(0x46546C67u); w.Write(2u); w.Write((uint)(12 + 8 + json.Length + pad + 8 + bin.Length));
            w.Write((uint)(json.Length + pad)); w.Write(0x4E4F534Au); w.Write(json); for (int i = 0; i < pad; i++) w.Write((byte)0x20);
            w.Write((uint)bin.Length); w.Write(0x004E4942u); w.Flush(); bin.WriteTo(all);
            return all.ToArray();
        }

        private static JObject Material(ModelMaterial m)
        {
            double L(double v) => v <= 0.04045 ? v / 12.92 : System.Math.Pow((v + 0.055) / 1.055, 2.4);
            JObject Tex(int i) => new JObject { ["index"] = i };
            var pbr = new JObject { ["baseColorFactor"] = new JArray(L(m.Color[0]), L(m.Color[1]), L(m.Color[2]), m.Color[3]), ["metallicFactor"] = m.Metallic, ["roughnessFactor"] = m.Roughness };
            if (m.ColorImage >= 0) pbr["baseColorTexture"] = Tex(m.ColorImage);
            if (m.MetalRoughImage >= 0) pbr["metallicRoughnessTexture"] = Tex(m.MetalRoughImage);
            var o = new JObject { ["name"] = m.Name, ["pbrMetallicRoughness"] = pbr };
            if (m.NormalImage >= 0) o["normalTexture"] = Tex(m.NormalImage);
            if (m.GlowImage >= 0) o["emissiveTexture"] = Tex(m.GlowImage);
            if (m.GlowImage >= 0 || m.Glow.Any(v => v > 0)) o["emissiveFactor"] = new JArray(m.Glow.Select(v => (object)System.Math.Min(1, L(v))).ToArray());
            if (m.SeeThrough) { o["alphaMode"] = "BLEND"; o["doubleSided"] = true; }
            return o;
        }

        /// <summary>The faces by material, each corner with its shading direction and its place on the pictures.</summary>
        private static JArray Primitives(ModelMesh m, Func<List<float>, int, string, int?, bool, int> floats, Func<List<int>, int, int> indices)
        {
            var sum = new Vec3[m.Points.Count]; var own = new Vec3[m.Faces.Count];
            for (int f = 0; f < m.Faces.Count; f++)
            {
                var c = m.Faces[f]; var n = Vec3.Zero;
                for (int k = 1; k + 1 < c.Length; k++) n += Vec3.Cross(m.Points[c[k]] - m.Points[c[0]], m.Points[c[k + 1]] - m.Points[c[0]]);
                own[f] = n.Normalized; foreach (int i in c) sum[i] += n;
            }
            var made = new JArray();
            foreach (var group in Enumerable.Range(0, m.Faces.Count).Where(f => own[f].LengthSquared > 0.5).GroupBy(f => f < m.FaceMaterials.Count ? m.FaceMaterials[f] : -1).OrderBy(x => x.Key))
            {
                bool pictures = m.FaceUvs != null && group.Any(f => m.FaceUvs[f] != null);
                var p = new List<float>(); var nn = new List<float>(); var uv = new List<float>(); var ix = new List<int>(); var known = new Dictionary<(int, int, int, int, float, float), int>();
                foreach (int f in group)
                {
                    var c = m.Faces[f]; var at = pictures ? m.FaceUvs![f] : null; var corner = new int[c.Length];
                    for (int k = 0; k < c.Length; k++)
                    {
                        var n = sum[c[k]].Normalized; if (Vec3.Dot(n, own[f]) <= Crease) n = own[f];
                        float u = at != null ? (float)at[k][0] : 0, v = at != null ? (float)(1 - at[k][1]) : 0;
                        var key = (c[k], (int)System.Math.Round(n.X * 500), (int)System.Math.Round(n.Y * 500), (int)System.Math.Round(n.Z * 500), u, v);
                        if (!known.TryGetValue(key, out corner[k]))
                        {
                            known[key] = corner[k] = p.Count / 3; var q = m.Points[c[k]];
                            p.Add((float)q.X); p.Add((float)q.Y); p.Add((float)q.Z); nn.Add((float)n.X); nn.Add((float)n.Y); nn.Add((float)n.Z); uv.Add(u); uv.Add(v);
                        }
                    }
                    for (int k = 1; k + 1 < c.Length; k++) if (corner[0] != corner[k] && corner[k] != corner[k + 1] && corner[0] != corner[k + 1]) { ix.Add(corner[0]); ix.Add(corner[k]); ix.Add(corner[k + 1]); }
                }
                if (ix.Count == 0) continue;
                var attributes = new JObject { ["POSITION"] = floats(p, 3, "VEC3", 34962, true), ["NORMAL"] = floats(nn, 3, "VEC3", 34962, false) };
                if (pictures) attributes["TEXCOORD_0"] = floats(uv, 2, "VEC2", 34962, false);
                var prim = new JObject { ["attributes"] = attributes, ["indices"] = indices(ix, p.Count / 3) };
                if (group.Key >= 0) prim["material"] = group.Key;
                made.Add(prim);
            }
            return made;
        }

        /// <summary>A matrix that only moves and turns, as a move and a turn.</summary>
        public static (Vec3 t, Quat r) Rigid(double[] m) => (new Vec3(m[12], m[13], m[14]), Turn(new Vec3(m[0], m[1], m[2]), new Vec3(m[4], m[5], m[6]), new Vec3(m[8], m[9], m[10])));

        /// <summary>The turn that brings the three axes to these three directions.</summary>
        public static Quat Turn(Vec3 x, Vec3 y, Vec3 z)
        {
            double t = x.X + y.Y + z.Z, w, a, b, c;
            if (t > 0) { double k = System.Math.Sqrt(t + 1) * 2; w = k / 4; a = (y.Z - z.Y) / k; b = (z.X - x.Z) / k; c = (x.Y - y.X) / k; }
            else if (x.X > y.Y && x.X > z.Z) { double k = System.Math.Sqrt(1 + x.X - y.Y - z.Z) * 2; w = (y.Z - z.Y) / k; a = k / 4; b = (y.X + x.Y) / k; c = (z.X + x.Z) / k; }
            else if (y.Y > z.Z) { double k = System.Math.Sqrt(1 + y.Y - x.X - z.Z) * 2; w = (z.X - x.Z) / k; a = (y.X + x.Y) / k; b = k / 4; c = (z.Y + y.Z) / k; }
            else { double k = System.Math.Sqrt(1 + z.Z - x.X - y.Y) * 2; w = (x.Y - y.X) / k; a = (z.X + x.Z) / k; b = (z.Y + y.Z) / k; c = k / 4; }
            return new Quat(a, b, c, w).Normalized;
        }
    }
}
