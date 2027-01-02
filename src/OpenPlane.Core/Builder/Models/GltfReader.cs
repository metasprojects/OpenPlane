using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using OpenPlane.Core.Math;

namespace OpenPlane.Core.Builder.Models
{
    /// <summary>
    /// glTF 2.0 (.glb, or .gltf with its data inside or in files next to it) as a <see cref="ModelScene"/>. The file isn't
    /// trusted: every index, count and length is checked before it is used.
    /// </summary>
    public static class GltfReader
    {
        public const int MaxTriangles = 8000000;
        public const int MaxNodes = 20000;

        /// <summary>Reads either form. <paramref name="neighbour"/> gives the bytes of a file named in a .gltf, or null.</summary>
        public static ModelScene Read(byte[] data, Func<string, byte[]?>? neighbour = null)
        {
            if (data.Length >= 4 && BitConverter.ToUInt32(data, 0) == 0x46546C67) return ReadGlb(data, neighbour);
            JObject json;
            try { json = JObject.Parse(new UTF8Encoding(false).GetString(data)); }
            catch (Exception) { throw new MeshOpException("This .gltf file isn't readable glTF (it should be JSON)."); }
            return ReadJson(json, null, neighbour);
        }

        internal static ModelScene ReadGlb(byte[] d, Func<string, byte[]?>? neighbour)
        {
            if (d.Length < 20 || BitConverter.ToUInt32(d, 0) != 0x46546C67) throw new MeshOpException("This .glb file is damaged or isn't a glTF file.");
            uint version = BitConverter.ToUInt32(d, 4);
            if (version != 2) throw new MeshOpException($"This .glb file is glTF version {version}; OpenPlane reads version 2. Export it again from a current program.");
            string? json = null;
            byte[]? bin = null;
            long off = 12;
            while (off + 8 <= d.Length)
            {
                long len = BitConverter.ToUInt32(d, (int)off);
                uint type = BitConverter.ToUInt32(d, (int)off + 4);
                off += 8;
                if (off + len > d.Length) throw new MeshOpException("This .glb file is cut short.");
                if (type == 0x4E4F534A && json == null) json = new UTF8Encoding(false).GetString(d, (int)off, (int)len);
                else if (type == 0x004E4942 && bin == null) { bin = new byte[len]; Buffer.BlockCopy(d, (int)off, bin, 0, (int)len); }
                off += len;
            }
            if (json == null) throw new MeshOpException("This .glb file has no model description in it.");
            JObject g;
            try { g = JObject.Parse(json); }
            catch (Exception) { throw new MeshOpException("This .glb file's model description is damaged."); }
            return ReadJson(g, bin, neighbour);
        }

        internal static ModelScene ReadJson(JObject g, byte[]? glbBin, Func<string, byte[]?>? neighbour)
        {
            // Numbers and lists of the wrong kind anywhere in the description end in one clear sentence.
            try { return new Reading(g, glbBin, neighbour).Run(); }
            catch (Exception e) when (e is InvalidCastException || e is FormatException || e is OverflowException || e is ArgumentException || e is IndexOutOfRangeException)
            {
                throw new MeshOpException("This model's description is damaged.");
            }
        }

        private sealed class Reading
        {
            private readonly JObject _g;
            private readonly byte[]? _bin;
            private readonly Func<string, byte[]?>? _neighbour;
            private readonly ModelScene _scene = new ModelScene();
            private readonly List<byte[]> _buffers = new List<byte[]>();
            private readonly JArray _views, _accessors, _meshes, _nodes, _materials, _textures, _images, _skins;
            private readonly Dictionary<int, ModelMesh?> _read = new Dictionary<int, ModelMesh?>();
            private readonly Dictionary<int, int> _nodeOf = new Dictionary<int, int>();   // glTF node to ours
            private readonly Dictionary<int, int> _imageOf = new Dictionary<int, int>();  // glTF image to ours
            private int _triangles;

            public Reading(JObject g, byte[]? bin, Func<string, byte[]?>? neighbour)
            {
                _g = g; _bin = bin; _neighbour = neighbour;
                _views = List("bufferViews"); _accessors = List("accessors"); _meshes = List("meshes"); _nodes = List("nodes");
                _materials = List("materials"); _textures = List("textures"); _images = List("images"); _skins = List("skins");
            }

            private JArray List(string name) => _g[name] as JArray ?? new JArray();

            public ModelScene Run()
            {
                var required = List("extensionsRequired").Select(x => (string?)x ?? "").ToList();
                if (required.Any(x => x.Contains("draco") || x.Contains("meshopt")))
                    throw new MeshOpException("This model is compressed (Draco or meshopt), which OpenPlane can't read. Export it again without compression.");
                foreach (var b in List("buffers")) _buffers.Add(Buffer(b));
                foreach (var m in _materials) _scene.Materials.Add(Material(m));

                if ((string?)(_g["asset"]?["extras"]?["openplane"]?["up"] as JValue) == "z") { _scene.ZUp = true; _scene.UnitMetres = 1; }   // (a CAD file made into a .glb by the page, cad.js: its units are known)
                if (_g["asset"]?["extras"]?["openplane"]?["forward"] is JValue f && f.Value is string way && (way == "+x" || way == "-x" || way == "+z" || way == "-z")) _scene.Forward = way;

                if (_nodes.Count > MaxNodes) throw new MeshOpException($"This model has {_nodes.Count:N0} parts, more than OpenPlane takes ({MaxNodes:N0}). Join parts in the program it was made in.");
                foreach (var r in Roots()) Visit(r, -1, 0);
                if (_nodes.Count == 0)
                    for (int i = 0; i < _meshes.Count; i++) _scene.Nodes.Add(new ModelNode { Name = NameOf(_meshes[i], $"Part {i + 1}"), Mesh = Mesh(i) });
                foreach (var kv in _nodeOf.ToList()) if (_nodes[kv.Key]["skin"] is JToken skin) Pose(kv.Key, kv.Value, skin);
                foreach (var a in List("animations")) Clip(a);
                if (_scene.Nodes.All(n => n.Mesh == null || n.Mesh.Faces.Count == 0)) throw new MeshOpException("This model has no triangles to import (points and lines only, or an empty scene).");
                return _scene;
            }

            private static string NameOf(JToken t, string otherwise) => t["name"] is JValue v && v.Value is string s && s.Trim().Length > 0 ? (s.Trim().Length > 80 ? s.Trim().Substring(0, 80) : s.Trim()) : otherwise;

            private static int Index(JToken? t) => t?.Type == JTokenType.Integer && (long)t >= 0 && (long)t < int.MaxValue ? (int)t : -1;

            private static JToken Item(JArray list, JToken? index, string what)
            {
                int i = Index(index);
                if (i < 0 || i >= list.Count) throw new MeshOpException($"This model points at a {what} that isn't in it.");
                return list[i];
            }

            // ------------------------------------------------------------ data

            private byte[] Buffer(JToken b)
            {
                var uri = (string?)b["uri"];
                if (uri == null) return _bin ?? throw new MeshOpException("This model's data is missing.");
                if (Inside(uri) is byte[] inside) return inside;
                return Beside(uri) ?? throw new MeshOpException($"This .gltf file keeps its data in another file (\"{Short(uri)}\"), which isn't here. Pick both files together, or export the model as .glb, which keeps everything in one file.");
            }

            private static byte[]? Inside(string uri)
            {
                if (!uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return null;
                int at = uri.IndexOf(";base64,", StringComparison.Ordinal);
                if (at < 0) throw new MeshOpException("This .gltf file's data inside is damaged.");
                try { return Convert.FromBase64String(uri.Substring(at + 8)); }
                catch (FormatException) { throw new MeshOpException("This .gltf file's data inside is damaged."); }
            }

            private byte[]? Beside(string uri)
            {
                string name;
                try { name = Uri.UnescapeDataString(uri); } catch (UriFormatException) { name = uri; }
                return _neighbour?.Invoke(name);
            }

            private static string Short(string s) => s.Length > 60 ? s.Substring(0, 57) + "..." : s;

            private ArraySegment<byte> ViewBytes(JToken? index)
            {
                var bv = Item(_views, index, "data block");
                int bi = Index(bv["buffer"]);
                if (bi < 0 || bi >= _buffers.Count) throw new MeshOpException("This model points at data that isn't in it.");
                long start = (long?)bv["byteOffset"] ?? 0, length = (long?)bv["byteLength"] ?? 0;
                if (start < 0 || length < 0 || start + length > _buffers[bi].Length) throw new MeshOpException("This model's data is cut short.");
                return new ArraySegment<byte>(_buffers[bi], (int)start, (int)length);
            }

            private static int Parts(string? type) => type switch { "SCALAR" => 1, "VEC2" => 2, "VEC3" => 3, "VEC4" => 4, "MAT4" => 16, _ => 0 };
            private static int SizeOf(int component) => component switch { 5120 => 1, 5121 => 1, 5122 => 2, 5123 => 2, 5125 => 4, 5126 => 4, _ => 0 };

            private static double Number(byte[] b, int o, int component, bool normalized)
            {
                switch (component)
                {
                    case 5120: { double v = (sbyte)b[o]; return normalized ? System.Math.Max(v / 127.0, -1) : v; }
                    case 5121: return normalized ? b[o] / 255.0 : b[o];
                    case 5122: { double v = BitConverter.ToInt16(b, o); return normalized ? System.Math.Max(v / 32767.0, -1) : v; }
                    case 5123: { double v = BitConverter.ToUInt16(b, o); return normalized ? v / 65535.0 : v; }
                    case 5125: return BitConverter.ToUInt32(b, o);
                    default: return BitConverter.ToSingle(b, o);
                }
            }

            /// <summary>An accessor's rows as numbers (packed kinds and sparse ones too).</summary>
            private double[][] Rows(JToken? index, int parts, string what)
            {
                var acc = Item(_accessors, index, what);
                int component = (int?)acc["componentType"] ?? 0, size = SizeOf(component);
                if (Parts((string?)acc["type"]) != parts || size == 0) throw new MeshOpException($"This model's {what} is in a form OpenPlane can't read.");
                long count = (long?)acc["count"] ?? 0;
                if (count < 0 || count > 50000000) throw new MeshOpException("This model's data is cut short.");
                bool normalized = (bool?)acc["normalized"] ?? false;
                double[][] rows;
                if (acc["bufferView"] != null)
                {
                    var view = ViewBytes(acc["bufferView"]);
                    long start = (long?)acc["byteOffset"] ?? 0;
                    int stride = (int?)Item(_views, acc["bufferView"], "data block")["byteStride"] ?? 0, row = size * parts;
                    if (stride == 0) stride = row;
                    if (start < 0 || stride < 0 || (count > 0 && start + stride * (count - 1) + row > view.Count)) throw new MeshOpException("This model's data is cut short.");
                    rows = new double[count][];
                    for (int i = 0; i < count; i++)
                    {
                        var r = rows[i] = new double[parts];
                        int o = view.Offset + (int)start + i * stride;
                        for (int k = 0; k < parts; k++) r[k] = Number(view.Array!, o + k * size, component, normalized);
                    }
                }
                else
                {
                    if (count > 0 && acc["sparse"] == null) count = 0;   // (no data at all: nothing to draw, as before)
                    if (count > 5000000) throw new MeshOpException("This model's data is cut short.");
                    rows = new double[count][];
                    for (int i = 0; i < count; i++) rows[i] = new double[parts];
                }
                if (acc["sparse"] is JObject sparse)
                {
                    int n = (int?)sparse["count"] ?? 0;
                    int ic = (int?)sparse["indices"]?["componentType"] ?? 0, isz = SizeOf(ic);
                    var iv = ViewBytes(sparse["indices"]?["bufferView"]);
                    var vv = ViewBytes(sparse["values"]?["bufferView"]);
                    long io = (long?)sparse["indices"]?["byteOffset"] ?? 0, vo = (long?)sparse["values"]?["byteOffset"] ?? 0;
                    if (n < 0 || isz == 0 || io < 0 || vo < 0 || io + (long)n * isz > iv.Count || vo + (long)n * size * parts > vv.Count) throw new MeshOpException("This model's data is cut short.");
                    for (int i = 0; i < n; i++)
                    {
                        double at = Number(iv.Array!, iv.Offset + (int)io + i * isz, ic, false);
                        if (at < 0 || at >= rows.Length) throw new MeshOpException("This model points at a point that isn't in it.");
                        for (int k = 0; k < parts; k++) rows[(int)at][k] = Number(vv.Array!, vv.Offset + (int)vo + (i * parts + k) * size, component, normalized);
                    }
                }
                return rows;
            }

            private List<Vec3> Points(JToken? index)
            {
                var rows = Rows(index, 3, "point list");
                var list = new List<Vec3>(rows.Length);
                foreach (var r in rows)
                {
                    if (!Mat4.IsFinite(r)) throw new MeshOpException("This model has a point with no proper position.");
                    list.Add(new Vec3(r[0], r[1], r[2]));
                }
                return list;
            }

            private int[] Corners(JToken? index)
            {
                var acc = Item(_accessors, index, "corner list");
                int c = (int?)acc["componentType"] ?? 0;
                if (c != 5121 && c != 5123 && c != 5125) throw new MeshOpException("This model's corner list is in a form OpenPlane can't read.");
                return Rows(index, 1, "corner list").Select(r => r[0] > int.MaxValue ? int.MaxValue : (int)r[0]).ToArray();
            }

            // ------------------------------------------------------------ parts

            private IEnumerable<int> Roots()
            {
                var scenes = List("scenes");
                int at = _g["scene"] == null ? 0 : Index(_g["scene"]);
                if (at >= 0 && at < scenes.Count) return ((scenes[at]["nodes"] as JArray) ?? new JArray()).Select(Index).Where(i => i >= 0).ToList();
                var children = new HashSet<int>(_nodes.SelectMany(n => ((n["children"] as JArray) ?? new JArray()).Select(Index)));
                return Enumerable.Range(0, _nodes.Count).Where(i => !children.Contains(i)).ToList();
            }

            private void Visit(int index, int parent, int depth)
            {
                if (depth > 100 || index < 0 || index >= _nodes.Count || _nodeOf.ContainsKey(index)) return;   // (a node hangs in one place only)
                var n = _nodes[index];
                var mine = new ModelNode { Parent = parent, Local = Local(n) };
                if (!Mat4.IsFinite(mine.Local) || mine.Local.Any(v => System.Math.Abs(v) > 1e9)) throw new MeshOpException("This model has a part with no proper position.");
                _nodeOf[index] = _scene.Nodes.Count;
                _scene.Nodes.Add(mine);
                if (n["mesh"] != null)
                {
                    int m = Index(n["mesh"]);
                    mine.Name = NameOf(n, NameOf(Item(_meshes, n["mesh"], "mesh"), $"Part {_scene.Nodes.Count}"));
                    mine.Mesh = Mesh(m);
                    if (mine.Mesh != null && (_triangles += mine.Mesh.Faces.Count) > MaxTriangles)
                        throw new MeshOpException($"This model has more than {MaxTriangles:N0} triangles. Reduce it in the program it was made in (in Blender: the Decimate modifier).");
                }
                else mine.Name = NameOf(n, $"Part {_scene.Nodes.Count}");
                if (n["extensions"]?["EXT_mesh_gpu_instancing"] != null) _scene.Note($"\"{mine.Name}\" is repeated in a way OpenPlane can't read; only one of it came in.");
                int at = _scene.Nodes.Count - 1;
                foreach (var c in (n["children"] as JArray) ?? new JArray()) Visit(Index(c), at, depth + 1);
            }

            private static double[]? Numbers(JToken? t, int count) => t is JArray a && a.Count == count ? a.Select(x => (double)x).ToArray() : null;

            private static double[] Local(JToken n) => Numbers(n["matrix"], 16)
                ?? Mat4.Trs(Numbers(n["translation"], 3) ?? new double[3], Numbers(n["rotation"], 4) ?? new double[] { 0, 0, 0, 1 }, Numbers(n["scale"], 3) ?? new double[] { 1, 1, 1 });

            private ModelMesh? Mesh(int index)
            {
                if (_read.TryGetValue(index, out var known)) return known;
                var m = new ModelMesh();
                bool drawn = false;
                foreach (var prim in (_meshes[index]["primitives"] as JArray) ?? new JArray())
                {
                    int mode = (int?)prim["mode"] ?? 4;
                    var pos = prim["attributes"]?["POSITION"];
                    if (pos == null) continue;
                    if (mode < 4 || mode > 6) { _scene.Note("Loose points and lines were left out; OpenPlane builds with faces."); continue; }
                    if (prim["extensions"]?["KHR_draco_mesh_compression"] != null && Item(_accessors, pos, "point list")["bufferView"] == null)
                        throw new MeshOpException("This model is compressed (Draco or meshopt), which OpenPlane can't read. Export it again without compression.");
                    var pts = Points(pos);
                    var idx = prim["indices"] != null ? Corners(prim["indices"]) : Enumerable.Range(0, pts.Count).ToArray();
                    int material = Index(prim["material"]);
                    if (material >= _materials.Count) material = -1;
                    if (prim["attributes"]!["COLOR_0"] != null) _scene.Note("Colours painted on single points were left out.");
                    var uvs = Uvs(prim, material, pts.Count);
                    int first = m.Points.Count;
                    m.Points.AddRange(pts);
                    drawn = true;
                    void Tri(int a, int b, int c)
                    {
                        if (a < 0 || b < 0 || c < 0 || a >= pts.Count || b >= pts.Count || c >= pts.Count) throw new MeshOpException("This model has a face that points at a missing point.");
                        if (a == b || b == c || a == c) return;
                        m.AddFace(new[] { first + a, first + b, first + c }, uvs == null ? null : new[] { uvs[a], uvs[b], uvs[c] }, material);
                    }
                    if (mode == 4) for (int i = 0; i + 2 < idx.Length; i += 3) Tri(idx[i], idx[i + 1], idx[i + 2]);
                    else if (mode == 5) for (int i = 0; i + 2 < idx.Length; i++) { if (i % 2 == 0) Tri(idx[i], idx[i + 1], idx[i + 2]); else Tri(idx[i + 1], idx[i], idx[i + 2]); }
                    else for (int i = 1; i + 1 < idx.Length; i++) Tri(idx[0], idx[i], idx[i + 1]);
                }
                return _read[index] = drawn && m.Faces.Count > 0 ? m : null;
            }

            /// <summary>Where the points sit on the material's picture, from the bottom left; null without one.</summary>
            private double[][]? Uvs(JToken prim, int material, int points)
            {
                int set = 0;
                JToken? shift = null;
                if (material >= 0)
                {
                    var mat = _materials[material];
                    var tex = mat["pbrMetallicRoughness"]?["baseColorTexture"] ?? mat["extensions"]?["KHR_materials_pbrSpecularGlossiness"]?["diffuseTexture"]
                        ?? mat["normalTexture"] ?? mat["emissiveTexture"] ?? mat["pbrMetallicRoughness"]?["metallicRoughnessTexture"];
                    set = System.Math.Max(0, Index(tex?["texCoord"]));
                    shift = tex?["extensions"]?["KHR_texture_transform"];
                    if (shift?["texCoord"] != null) set = System.Math.Max(0, Index(shift["texCoord"]));
                }
                var at = prim["attributes"]?["TEXCOORD_" + set] ?? prim["attributes"]?["TEXCOORD_0"];
                if (at == null) return null;
                var rows = Rows(at, 2, "picture position list");
                if (rows.Length < points) return null;
                var offset = Numbers(shift?["offset"], 2) ?? new double[2];
                var scale = Numbers(shift?["scale"], 2) ?? new double[] { 1, 1 };
                double turn = (double?)shift?["rotation"] ?? 0, cos = System.Math.Cos(turn), sin = System.Math.Sin(turn);
                foreach (var r in rows)
                {
                    double u = r[0] * scale[0], v = r[1] * scale[1];
                    r[0] = cos * u + sin * v + offset[0];
                    r[1] = 1 - (-sin * u + cos * v + offset[1]);   // glTF counts from the top left
                    if (!Mat4.IsFinite(r)) { r[0] = r[1] = 0; }
                }
                return rows;
            }

            /// <summary>
            /// A mesh on a skeleton stands as the file poses it at rest. Its points are then placed in the whole model by their
            /// bones, so it hangs on nothing.
            /// </summary>
            private void Pose(int gltfNode, int node, JToken skinIndex)
            {
                var mesh = _scene.Nodes[node].Mesh;
                if (mesh == null) return;
                var skin = Item(_skins, skinIndex, "skeleton");
                var bones = ((skin["joints"] as JArray) ?? new JArray()).Select(j => _nodeOf.TryGetValue(Index(j), out var n) ? n : -1).ToArray();
                var inverse = skin["inverseBindMatrices"] != null ? Rows(skin["inverseBindMatrices"], 16, "skeleton") : null;
                if (bones.Length == 0 || bones.Any(b => b < 0) || (inverse != null && inverse.Length < bones.Length)) return;
                var place = bones.Select((b, i) => inverse == null ? _scene.World(b) : Mat4.Multiply(_scene.World(b), inverse[i])).ToArray();
                var points = new List<Vec3>(mesh.Points.Count);
                foreach (var prim in (_meshes[Index(_nodes[gltfNode]["mesh"])]["primitives"] as JArray) ?? new JArray())
                {
                    int mode = (int?)prim["mode"] ?? 4;
                    var pos = prim["attributes"]?["POSITION"];
                    if (pos == null || mode < 4 || mode > 6) continue;
                    if (prim["attributes"]!["JOINTS_0"] == null || prim["attributes"]!["WEIGHTS_0"] == null) return;
                    var pts = Points(pos);
                    var joints = Rows(prim["attributes"]!["JOINTS_0"], 4, "skeleton");
                    var weights = Rows(prim["attributes"]!["WEIGHTS_0"], 4, "skeleton");
                    if (joints.Length < pts.Count || weights.Length < pts.Count) return;
                    for (int i = 0; i < pts.Count; i++)
                    {
                        var sum = Vec3.Zero;
                        double total = 0;
                        for (int k = 0; k < 4; k++)
                        {
                            int b = (int)joints[i][k];
                            double w = weights[i][k];
                            if (w <= 0 || b < 0 || b >= place.Length) continue;
                            sum += Mat4.Apply(place[b], pts[i]) * w;
                            total += w;
                        }
                        points.Add(total > 1e-6 ? sum / total : pts[i]);
                    }
                }
                if (points.Count != mesh.Points.Count) return;
                _scene.Nodes[node].Mesh = null;
                _scene.Nodes.Add(new ModelNode { Name = _scene.Nodes[node].Name, Mesh = new ModelMesh { Points = points, Faces = mesh.Faces, FaceUvs = mesh.FaceUvs, FaceMaterials = mesh.FaceMaterials } });
                _scene.Note($"\"{_scene.Nodes[node].Name}\" hangs on a skeleton. It came in standing still, as the file poses it.");
            }

            // ------------------------------------------------------------ materials and pictures

            private static double Srgb(double linear)
            {
                double c = System.Math.Max(0, System.Math.Min(1, linear));
                return System.Math.Round(c <= 0.0031308 ? c * 12.92 : 1.055 * System.Math.Pow(c, 1 / 2.4) - 0.055, 6);
            }

            private static double Unit(double v) => double.IsNaN(v) ? 0 : System.Math.Max(0, System.Math.Min(1, v));

            private ModelMaterial Material(JToken t)
            {
                var pbr = t["pbrMetallicRoughness"];
                var old = t["extensions"]?["KHR_materials_pbrSpecularGlossiness"];
                var color = Numbers(old?["diffuseFactor"] ?? pbr?["baseColorFactor"], 4) ?? new double[] { 1, 1, 1, 1 };
                var glow = Numbers(t["emissiveFactor"], 3) ?? new double[3];
                double strength = (double?)t["extensions"]?["KHR_materials_emissive_strength"]?["emissiveStrength"] ?? 1;
                double through = (double?)t["extensions"]?["KHR_materials_transmission"]?["transmissionFactor"] ?? 0;
                bool blend = (string?)t["alphaMode"] == "BLEND";
                return new ModelMaterial
                {
                    Name = NameOf(t, $"Material {_scene.Materials.Count + 1}"),
                    Color = new[] { Srgb(color[0]), Srgb(color[1]), Srgb(color[2]), Unit(through > 0 ? System.Math.Min(color[3], 1 - 0.75 * Unit(through)) : color[3]) },
                    Metallic = old != null ? 0 : Unit((double?)pbr?["metallicFactor"] ?? 1),
                    Roughness = old != null ? 1 - Unit((double?)old["glossinessFactor"] ?? 1) : Unit((double?)pbr?["roughnessFactor"] ?? 1),
                    Glow = glow.Select(v => Srgb(v * strength)).ToArray(),
                    SeeThrough = blend || through > 0.05,
                    ColorImage = Picture(old?["diffuseTexture"] ?? pbr?["baseColorTexture"]),
                    NormalImage = Picture(t["normalTexture"]),
                    MetalRoughImage = Picture(pbr?["metallicRoughnessTexture"]),
                    GlowImage = Picture(t["emissiveTexture"]),
                };
            }

            private int Picture(JToken? info)
            {
                int ti = Index(info?["index"]);
                if (ti < 0 || ti >= _textures.Count) return -1;
                int source = Index(_textures[ti]["source"]);
                if (source < 0) source = Index(_textures[ti]["extensions"]?["EXT_texture_webp"]?["source"]);   // (the page makes it a PNG)
                if (source < 0 || source >= _images.Count)
                {
                    _scene.Note("Some pictures are in a form OpenPlane can't read (KTX2). Export the model with PNG or JPEG pictures.");
                    return -1;
                }
                if (_imageOf.TryGetValue(source, out var known)) return known;
                var img = _images[source];
                byte[]? bytes = null;
                var uri = (string?)img["uri"];
                if (img["bufferView"] != null) bytes = ViewBytes(img["bufferView"]).ToArray();
                else if (uri != null) bytes = Inside(uri) ?? Beside(uri);
                var name = NameOf(img, uri != null && !uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ? Short(uri) : $"Picture {source + 1}");
                if (bytes == null) { _scene.Note($"The picture \"{name}\" isn't here, so its material came in without it. Pick it together with the model, or export as .glb."); return _imageOf[source] = -1; }
                if (!IsPicture(bytes)) { _scene.Note($"The picture \"{name}\" isn't a PNG, JPEG, WebP or BMP, so its material came in without it."); return _imageOf[source] = -1; }
                _scene.Images.Add(new ModelImage { Name = name, Bytes = bytes });
                return _imageOf[source] = _scene.Images.Count - 1;
            }

            // ------------------------------------------------------------ clips

            private void Clip(JToken a)
            {
                var clip = new ModelClip { Name = NameOf(a, $"Clip {_scene.Clips.Count + 1}") };
                var samplers = a["samplers"] as JArray ?? new JArray();
                foreach (var c in a["channels"] as JArray ?? new JArray())
                {
                    var path = (string?)c["target"]?["path"] ?? "";
                    if (!_nodeOf.TryGetValue(Index(c["target"]?["node"]), out var node)) continue;
                    if (path != "translation" && path != "rotation" && path != "scale") { _scene.Note($"\"{_scene.Nodes[node].Name}\" changes its shape in a clip; it came in standing still."); continue; }
                    var s = Item(samplers, c["sampler"], "clip");
                    var times = Rows(s["input"], 1, "clip").Select(r => r[0]).ToArray();
                    var values = Rows(s["output"], path == "rotation" ? 4 : 3, "clip");
                    if ((string?)s["interpolation"] == "CUBICSPLINE") values = values.Where((_, i) => i % 3 == 1).ToArray();   // (between its two tangents)
                    if (times.Length == 0 || values.Length < times.Length || !Mat4.IsFinite(times) || values.Any(v => !Mat4.IsFinite(v))) throw new MeshOpException("This model's clip is damaged.");
                    clip.Tracks.Add(new ModelTrack { Node = node, Path = path, Times = times, Values = values.Take(times.Length).ToArray() });
                }
                if (clip.Tracks.Count > 0) _scene.Clips.Add(clip);
            }
        }

        /// <summary>A picture the game takes (PNG or JPEG) or the page can turn into one (WebP or BMP), by how the file starts.</summary>
        public static bool IsPicture(byte[] b) =>
            b.Length >= 12 && ((b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) || (b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF)
                || (b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P') || (b[0] == 'B' && b[1] == 'M'));
    }
}
