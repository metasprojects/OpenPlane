using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using OpenPlane.Core.Math;

namespace OpenPlane.Core.Builder
{
    /// <summary>How to read a model file: the units it was made in and which way is up in it.</summary>
    public sealed class ImportOptions
    {
        /// <summary>auto (shrunk by tens until it is under 60 m long), m, cm, mm, in or ft.</summary>
        public string Units { get; set; } = "auto";
        /// <summary>auto (z for .stl, which CAD programs mostly write Z up; y for the rest), y or z.</summary>
        public string Up { get; set; } = "auto";

        public static ImportOptions Default => new ImportOptions();

        /// <summary>Metres per file unit, or 0 for auto.</summary>
        public double UnitMetres => (Units ?? "auto").ToLowerInvariant() switch
        {
            "m" => 1, "cm" => 0.01, "mm" => 0.001, "in" => 0.0254, "ft" => 0.3048, _ => 0,
        };

        internal bool ZUp(string kind) => (Up ?? "auto").ToLowerInvariant() switch { "z" => true, "y" => false, _ => kind == "stl" };
    }

    /// <summary>
    /// Model files besides .obj: .stl (binary or text) and glTF (.glb, or .gltf with its data inside). Every format ends in
    /// the same place as .obj: the plane's axes, welded, simplified when it has too many triangles, sized, centred and
    /// turned outwards.
    /// </summary>
    public static partial class ShapeMesh
    {
        /// <summary>The model files the builder imports.</summary>
        public static readonly string[] ModelExtensions = { ".obj", ".stl", ".glb", ".gltf" };

        /// <summary>A model over <see cref="MaxTriangles"/> is simplified to about this many.</summary>
        public const int SimplifyTarget = 100000;

        /// <summary>Reads a model by its file name's extension (or, without one, by what the file starts with).</summary>
        public static ObjImport ImportModel(byte[] data, string? fileName, ImportOptions? options = null)
        {
            options ??= ImportOptions.Default;
            if (data == null || data.Length == 0) throw new MeshOpException("That model file is empty.");
            var ext = Path.GetExtension(fileName ?? "").ToLowerInvariant();
            if (!ModelExtensions.Contains(ext)) ext = Sniff(data) ?? ext;
            switch (ext)
            {
                case ".obj":
                    return ImportObj(new UTF8Encoding(false).GetString(data), options);
                case ".stl":
                {
                    var (pts, faces) = ParseStl(data);
                    return FinishImport(ToPlaneAxes(pts, options.ZUp("stl")), Rewound(faces), 0, options, "stl");
                }
                case ".glb":
                {
                    var (pts, faces) = ParseGlb(data);
                    return FinishImport(ToPlaneAxes(pts, options.ZUp("gltf")), Rewound(faces), 0, options, "glb");
                }
                case ".gltf":
                {
                    JObject json;
                    try { json = JObject.Parse(new UTF8Encoding(false).GetString(data)); }
                    catch (Exception) { throw new MeshOpException("This .gltf file isn't readable glTF (it should be JSON)."); }
                    var (pts, faces) = ParseGltf(json, null);
                    return FinishImport(ToPlaneAxes(pts, options.ZUp("gltf")), Rewound(faces), 0, options, "gltf");
                }
                default:
                    throw new MeshOpException($"OpenPlane can't read {(ext.Length > 0 ? $"\"{ext}\" files" : "this file")}. Export the model as .obj, .stl or .glb.");
            }
        }

        private static string? Sniff(byte[] d)
        {
            if (d.Length >= 4 && d[0] == (byte)'g' && d[1] == (byte)'l' && d[2] == (byte)'T' && d[3] == (byte)'F') return ".glb";
            if (IsBinaryStl(d)) return ".stl";
            var head = Encoding.ASCII.GetString(d, 0, System.Math.Min(d.Length, 4096)).TrimStart();
            if (head.StartsWith("solid", StringComparison.OrdinalIgnoreCase)) return ".stl";
            if (head.StartsWith("{", StringComparison.Ordinal)) return ".gltf";
            if (head.Contains("\nv ") || head.StartsWith("v ", StringComparison.Ordinal)) return ".obj";
            return null;
        }

        /// <summary>
        /// A file's points in the plane's axes. Y up: the plane's (x, y, z) = the file's (z, y, x), as for .obj. Z up: the
        /// file is first turned Y up ((x, y, z) to (x, z, -y), a turn, not a mirror), then the same.
        /// </summary>
        internal static List<Vec3> ToPlaneAxes(List<Vec3> pts, bool zUp) =>
            pts.Select(p => zUp ? new Vec3(-p.Y, p.Z, p.X) : new Vec3(p.Z, p.Y, p.X)).ToList();

        /// <summary>The axis swap mirrors the model, so every face is rewound.</summary>
        private static List<int[]> Rewound(List<int[]> faces) => faces.Select(f => Enumerable.Reverse(f).ToArray()).ToList();

        /// <summary>The steps every format shares, from points in the plane's axes and faces wound for them.</summary>
        internal static ObjImport FinishImport(List<Vec3> verts, List<int[]> faces, int skipped, ImportOptions options, string kind)
        {
            var notes = new List<string>();
            if (faces.Count == 0) throw new MeshOpException($"This .{kind} file has no faces, so there's no shape to import.");
            int triangles = TriangleCount(faces);
            if (triangles > MaxTriangles)
            {
                int before = triangles;
                (verts, faces) = SimplifyByClustering(verts, faces, SimplifyTarget);
                triangles = TriangleCount(faces);
                notes.Add($"It had {before:N0} triangles, more than OpenPlane takes ({MaxTriangles:N0}), so it was simplified to {triangles:N0}; small details may be lost.");
            }
            if (skipped > 0) notes.Add($"{skipped} broken face{(skipped == 1 ? " was" : "s were")} left out.");

            var m = new PolyMesh { Vertices = verts, Faces = faces };
            // Weld exact duplicates (some exporters split every face, and .stl always does), so the shape is closed where the model is.
            m = MergeByDistance(m, 1e-7).Mesh;
            Compact(m);
            if (m.Faces.Count == 0) throw new MeshOpException($"This .{kind} file's faces are all too small to keep, so there's no shape to import.");

            var (min, max) = Bounds(m.Vertices);
            var size = max - min;
            double longest = System.Math.Max(size.X, System.Math.Max(size.Y, size.Z));
            double scale = options.UnitMetres;
            if (scale > 0)
            {
                if (longest * scale > 200) notes.Add($"In {options.Units} it is {longest * scale:N0} m long; if that's wrong, import it again with other units.");
            }
            else
            {
                scale = 1;
                while (longest * scale > 60) scale /= 10;
                if (scale < 1) notes.Add($"It was {longest:0.#} m long, so it was shrunk to {scale * 100:0.##} % (it was probably made in other units; you can pick them when importing).");
            }
            var centre = (min + max) / 2;
            for (int i = 0; i < m.Vertices.Count; i++) m.Vertices[i] = (m.Vertices[i] - centre) * scale;
            if (triangles > WarnTriangles) notes.Add($"It has {triangles:N0} triangles, which is a lot for one part; the builder may slow down. A simpler model helps.");
            OrientOutward(m);
            return new ObjImport(m, triangles, notes);
        }

        /// <summary>
        /// Fewer triangles by vertex clustering: points in the same grid cell become one (their average) and triangles that
        /// collapse are dropped; the cells grow until at most <paramref name="target"/> triangles are left. Rough, but it
        /// keeps the outline of a dense CAD or scanned model.
        /// </summary>
        public static (List<Vec3> verts, List<int[]> faces) SimplifyByClustering(List<Vec3> verts, List<int[]> faces, int target)
        {
            var tris = new List<(int a, int b, int c)>();
            foreach (var f in faces) for (int i = 1; i + 1 < f.Length; i++) tris.Add((f[0], f[i], f[i + 1]));
            var (min, max) = Bounds(verts);
            var size = max - min;
            double longest = System.Math.Max(size.X, System.Math.Max(size.Y, size.Z));
            if (longest <= 0 || tris.Count <= target) return (verts, faces);

            int n = System.Math.Max(4, (int)System.Math.Sqrt(target / 2.0));
            while (true)
            {
                double cell = longest / n;
                var cellIndex = new Dictionary<(long, long, long), int>();
                var sums = new List<Vec3>();
                var counts = new List<int>();
                var map = new int[verts.Count];
                for (int i = 0; i < verts.Count; i++)
                {
                    var p = verts[i] - min;
                    var key = ((long)System.Math.Floor(p.X / cell), (long)System.Math.Floor(p.Y / cell), (long)System.Math.Floor(p.Z / cell));
                    if (!cellIndex.TryGetValue(key, out var k)) { k = sums.Count; cellIndex[key] = k; sums.Add(Vec3.Zero); counts.Add(0); }
                    map[i] = k;
                    sums[k] += verts[i];
                    counts[k]++;
                }
                var seen = new HashSet<(int, int, int)>();
                var kept = new List<int[]>();
                foreach (var (ta, tb, tc) in tris)
                {
                    int a = map[ta], b = map[tb], c = map[tc];
                    if (a == b || b == c || a == c) continue;
                    // The same triangle twice (either way round) is one too many.
                    var sorted = new[] { a, b, c };
                    Array.Sort(sorted);
                    if (!seen.Add((sorted[0], sorted[1], sorted[2]))) continue;
                    kept.Add(new[] { a, b, c });
                }
                if (kept.Count <= target || n <= 4)
                {
                    var outVerts = sums.Select((s, k) => s / counts[k]).ToList();
                    return (outVerts, kept);
                }
                n = System.Math.Max(4, (int)(n * 0.85));
            }
        }

        // ------------------------------------------------------------ .stl

        private static bool IsBinaryStl(byte[] d) =>
            d.Length >= 84 && 84L + 50L * BitConverter.ToUInt32(d, 80) == d.Length;

        /// <summary>An .stl's triangles (each with its own three points; welding joins them later).</summary>
        internal static (List<Vec3> pts, List<int[]> faces) ParseStl(byte[] d)
        {
            var pts = new List<Vec3>();
            var faces = new List<int[]>();
            bool binary = IsBinaryStl(d);
            if (!binary)
            {
                var head = Encoding.ASCII.GetString(d, 0, System.Math.Min(d.Length, 256)).TrimStart();
                if (!head.StartsWith("solid", StringComparison.OrdinalIgnoreCase))
                {
                    // Some exporters leave bytes after the triangles; take it as binary when the count fits.
                    if (d.Length >= 84 && 84L + 50L * BitConverter.ToUInt32(d, 80) <= d.Length) binary = true;
                    else throw new MeshOpException("This .stl file is damaged or isn't an STL file.");
                }
            }
            if (binary)
            {
                long count = BitConverter.ToUInt32(d, 80);
                for (long t = 0; t < count; t++)
                {
                    int off = (int)(84 + t * 50 + 12);
                    int start = pts.Count;
                    for (int v = 0; v < 3; v++)
                    {
                        float x = BitConverter.ToSingle(d, off + v * 12), y = BitConverter.ToSingle(d, off + v * 12 + 4), z = BitConverter.ToSingle(d, off + v * 12 + 8);
                        if (float.IsNaN(x) || float.IsNaN(y) || float.IsNaN(z) || float.IsInfinity(x) || float.IsInfinity(y) || float.IsInfinity(z))
                            throw new MeshOpException("This .stl file has a point with no proper position.");
                        pts.Add(new Vec3(x, y, z));
                    }
                    faces.Add(new[] { start, start + 1, start + 2 });
                }
            }
            else
            {
                var text = new UTF8Encoding(false).GetString(d);
                var tokens = text.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                var corner = new List<int>(3);
                for (int i = 0; i < tokens.Length; i++)
                {
                    if (tokens[i].Equals("vertex", StringComparison.OrdinalIgnoreCase))
                    {
                        if (i + 3 >= tokens.Length || !TryNum(tokens[i + 1], out var x) || !TryNum(tokens[i + 2], out var y) || !TryNum(tokens[i + 3], out var z))
                            throw new MeshOpException("This .stl file has a point OpenPlane can't read.");
                        corner.Add(pts.Count);
                        pts.Add(new Vec3(x, y, z));
                        i += 3;
                    }
                    else if (tokens[i].Equals("endloop", StringComparison.OrdinalIgnoreCase))
                    {
                        if (corner.Count == 3) faces.Add(corner.ToArray());
                        corner.Clear();
                    }
                }
            }
            if (faces.Count == 0) throw new MeshOpException("This .stl file has no triangles, so there's no shape to import.");
            return (pts, faces);
        }

        // ------------------------------------------------------------ glTF (.glb and .gltf)

        internal static (List<Vec3> pts, List<int[]> faces) ParseGlb(byte[] d)
        {
            if (d.Length < 20 || BitConverter.ToUInt32(d, 0) != 0x46546C67) throw new MeshOpException("This .glb file is damaged or isn't a glTF file.");
            uint version = BitConverter.ToUInt32(d, 4);
            if (version != 2) throw new MeshOpException($"This .glb file is glTF version {version}; OpenPlane reads version 2. Export it again from a current program.");
            string? json = null;
            byte[]? bin = null;
            int off = 12;
            while (off + 8 <= d.Length)
            {
                long len = BitConverter.ToUInt32(d, off);
                uint type = BitConverter.ToUInt32(d, off + 4);
                off += 8;
                if (off + len > d.Length) throw new MeshOpException("This .glb file is cut short.");
                if (type == 0x4E4F534A && json == null) json = new UTF8Encoding(false).GetString(d, off, (int)len);
                else if (type == 0x004E4942 && bin == null) { bin = new byte[len]; Buffer.BlockCopy(d, off, bin, 0, (int)len); }
                off += (int)len;
            }
            if (json == null) throw new MeshOpException("This .glb file has no model description in it.");
            JObject g;
            try { g = JObject.Parse(json); }
            catch (Exception) { throw new MeshOpException("This .glb file's model description is damaged."); }
            return ParseGltf(g, bin);
        }

        /// <summary>Every triangle the default scene draws, placed by its nodes' transforms (glTF axes: Y up, metres).</summary>
        internal static (List<Vec3> pts, List<int[]> faces) ParseGltf(JObject g, byte[]? glbBin)
        {
            var required = (g["extensionsRequired"] as JArray)?.Select(x => (string?)x).ToList() ?? new List<string?>();
            if (required.Any(x => x != null && (x.Contains("draco") || x.Contains("meshopt"))))
                throw new MeshOpException("This model is compressed (Draco or meshopt), which OpenPlane can't read. Export it again without compression.");

            var buffers = new List<byte[]>();
            foreach (var b in (g["buffers"] as JArray) ?? new JArray())
            {
                var uri = (string?)b["uri"];
                if (uri == null)
                {
                    buffers.Add(glbBin ?? throw new MeshOpException("This model's data is missing."));
                }
                else if (uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && uri.Contains(";base64,"))
                {
                    try { buffers.Add(Convert.FromBase64String(uri.Substring(uri.IndexOf(";base64,", StringComparison.Ordinal) + 8))); }
                    catch (FormatException) { throw new MeshOpException("This .gltf file's data inside is damaged."); }
                }
                else throw new MeshOpException($"This .gltf file keeps its data in another file (\"{Short(uri)}\"). Export the model as .glb, which keeps everything in one file.");
            }
            var views = (g["bufferViews"] as JArray) ?? new JArray();
            var accessors = (g["accessors"] as JArray) ?? new JArray();
            var meshes = (g["meshes"] as JArray) ?? new JArray();
            var nodes = (g["nodes"] as JArray) ?? new JArray();

            JToken Item(JArray list, JToken? index, string what)
            {
                int i = index?.Type == JTokenType.Integer ? (int)index : -1;
                if (i < 0 || i >= list.Count) throw new MeshOpException($"This model points at a {what} that isn't in it.");
                return list[i];
            }
            (byte[] buf, int start, int stride, int count) View(JToken acc, int elementBytes)
            {
                int count = (int?)acc["count"] ?? 0;
                if (acc["bufferView"] == null) return (Array.Empty<byte>(), 0, elementBytes, 0);
                var bv = Item(views, acc["bufferView"], "data block");
                var buf = buffers.ElementAtOrDefault((int?)bv["buffer"] ?? -1) ?? throw new MeshOpException("This model points at data that isn't in it.");
                int start = ((int?)bv["byteOffset"] ?? 0) + ((int?)acc["byteOffset"] ?? 0);
                int stride = (int?)bv["byteStride"] ?? elementBytes;
                if (count < 0 || start < 0 || (count > 0 && (long)start + (long)stride * (count - 1) + elementBytes > buf.Length))
                    throw new MeshOpException("This model's data is cut short.");
                return (buf, start, stride, count);
            }
            List<Vec3> Positions(JToken? index)
            {
                var acc = Item(accessors, index, "point list");
                if ((int?)acc["componentType"] != 5126 || (string?)acc["type"] != "VEC3")
                    throw new MeshOpException("This model stores its points packed (mesh quantization), which OpenPlane can't read. Export it again without that option.");
                var (buf, start, stride, count) = View(acc, 12);
                var list = new List<Vec3>(count);
                for (int i = 0; i < count; i++)
                {
                    int o = start + i * stride;
                    float x = BitConverter.ToSingle(buf, o), y = BitConverter.ToSingle(buf, o + 4), z = BitConverter.ToSingle(buf, o + 8);
                    if (float.IsNaN(x) || float.IsNaN(y) || float.IsNaN(z) || float.IsInfinity(x) || float.IsInfinity(y) || float.IsInfinity(z))
                        throw new MeshOpException("This model has a point with no proper position.");
                    list.Add(new Vec3(x, y, z));
                }
                return list;
            }
            int[] Indices(JToken? index)
            {
                var acc = Item(accessors, index, "corner list");
                int size = (int?)acc["componentType"] switch { 5121 => 1, 5123 => 2, 5125 => 4, _ => 0 };
                if (size == 0) throw new MeshOpException("This model's corner list is in a form OpenPlane can't read.");
                var (buf, start, stride, count) = View(acc, size);
                var list = new int[count];
                for (int i = 0; i < count; i++)
                {
                    int o = start + i * stride;
                    list[i] = size == 1 ? buf[o] : size == 2 ? BitConverter.ToUInt16(buf, o) : (int)System.Math.Min(int.MaxValue, BitConverter.ToUInt32(buf, o));
                }
                return list;
            }

            var pts = new List<Vec3>();
            var faces = new List<int[]>();
            void AddMesh(JToken mesh, double[] world)
            {
                bool mirrored = Det3(world) < 0;
                foreach (var prim in (mesh["primitives"] as JArray) ?? new JArray())
                {
                    int mode = (int?)prim["mode"] ?? 4;
                    var posIndex = prim["attributes"]?["POSITION"];
                    if (posIndex == null || mode < 4 || mode > 6) continue; // points and lines have no faces
                    var local = Positions(posIndex);
                    var idx = prim["indices"] != null ? Indices(prim["indices"]) : Enumerable.Range(0, local.Count).ToArray();
                    int baseIndex = pts.Count;
                    foreach (var p in local) pts.Add(Apply(world, p));
                    void Tri(int a, int b, int c)
                    {
                        if (a < 0 || b < 0 || c < 0 || a >= local.Count || b >= local.Count || c >= local.Count)
                            throw new MeshOpException("This model has a face that points at a missing point.");
                        if (a == b || b == c || a == c) return;
                        faces.Add(mirrored ? new[] { baseIndex + a, baseIndex + c, baseIndex + b } : new[] { baseIndex + a, baseIndex + b, baseIndex + c });
                    }
                    if (mode == 4) for (int i = 0; i + 2 < idx.Length; i += 3) Tri(idx[i], idx[i + 1], idx[i + 2]);
                    else if (mode == 5) for (int i = 0; i + 2 < idx.Length; i++) { if (i % 2 == 0) Tri(idx[i], idx[i + 1], idx[i + 2]); else Tri(idx[i + 1], idx[i], idx[i + 2]); }
                    else for (int i = 1; i + 1 < idx.Length; i++) Tri(idx[0], idx[i], idx[i + 1]);
                }
            }
            void Visit(int nodeIndex, double[] parent, int depth)
            {
                if (depth > 64 || nodeIndex < 0 || nodeIndex >= nodes.Count) return;
                var node = nodes[nodeIndex];
                var world = Multiply(parent, LocalMatrix(node));
                if (node["mesh"] != null) AddMesh(Item(meshes, node["mesh"], "mesh"), world);
                foreach (var c in (node["children"] as JArray) ?? new JArray()) if (c.Type == JTokenType.Integer) Visit((int)c, world, depth + 1);
            }

            var identity = new double[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };
            var scenes = g["scenes"] as JArray;
            int sceneIndex = (int?)g["scene"] ?? 0;
            IEnumerable<int> roots;
            if (scenes != null && sceneIndex >= 0 && sceneIndex < scenes.Count)
                roots = ((scenes[sceneIndex]["nodes"] as JArray) ?? new JArray()).Where(x => x.Type == JTokenType.Integer).Select(x => (int)x);
            else
            {
                var children = new HashSet<int>(nodes.SelectMany(n => ((n["children"] as JArray) ?? new JArray()).Where(x => x.Type == JTokenType.Integer).Select(x => (int)x)));
                roots = Enumerable.Range(0, nodes.Count).Where(i => !children.Contains(i));
            }
            foreach (var r in roots) Visit(r, identity, 0);
            if (nodes.Count == 0) foreach (var m in meshes) AddMesh(m, identity);
            if (faces.Count == 0) throw new MeshOpException("This model has no triangles to import (points and lines only, or an empty scene).");
            return (pts, faces);
        }

        // 4x4 matrices in glTF's order: column by column.
        private static double[] LocalMatrix(JToken node)
        {
            if (node["matrix"] is JArray m && m.Count == 16) return m.Select(x => (double)x).ToArray();
            var t = (node["translation"] as JArray)?.Select(x => (double)x).ToArray() ?? new double[] { 0, 0, 0 };
            var r = (node["rotation"] as JArray)?.Select(x => (double)x).ToArray() ?? new double[] { 0, 0, 0, 1 };
            var s = (node["scale"] as JArray)?.Select(x => (double)x).ToArray() ?? new double[] { 1, 1, 1 };
            if (t.Length < 3 || r.Length < 4 || s.Length < 3) return new double[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };
            double x = r[0], y = r[1], z = r[2], w = r[3];
            // Rotation columns times the scale, then the translation.
            return new[]
            {
                (1 - 2 * (y * y + z * z)) * s[0], (2 * (x * y + z * w)) * s[0], (2 * (x * z - y * w)) * s[0], 0,
                (2 * (x * y - z * w)) * s[1], (1 - 2 * (x * x + z * z)) * s[1], (2 * (y * z + x * w)) * s[1], 0,
                (2 * (x * z + y * w)) * s[2], (2 * (y * z - x * w)) * s[2], (1 - 2 * (x * x + y * y)) * s[2], 0,
                t[0], t[1], t[2], 1,
            };
        }

        private static double[] Multiply(double[] a, double[] b)
        {
            var r = new double[16];
            for (int col = 0; col < 4; col++)
                for (int row = 0; row < 4; row++)
                {
                    double sum = 0;
                    for (int k = 0; k < 4; k++) sum += a[k * 4 + row] * b[col * 4 + k];
                    r[col * 4 + row] = sum;
                }
            return r;
        }

        private static Vec3 Apply(double[] m, Vec3 p) => new Vec3(
            m[0] * p.X + m[4] * p.Y + m[8] * p.Z + m[12],
            m[1] * p.X + m[5] * p.Y + m[9] * p.Z + m[13],
            m[2] * p.X + m[6] * p.Y + m[10] * p.Z + m[14]);

        private static double Det3(double[] m) =>
            m[0] * (m[5] * m[10] - m[9] * m[6]) - m[4] * (m[1] * m[10] - m[9] * m[2]) + m[8] * (m[1] * m[6] - m[5] * m[2]);
    }
}
