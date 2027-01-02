using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using OpenPlane.Core.Builder.Models;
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
        /// <summary>Where the nose points in the file: auto (the file's own mark, else worked out from the shape), +x, -x, +y, -y, +z or -z.</summary>
        public string Forward { get; set; } = "auto";

        public static ImportOptions Default => new ImportOptions();

        /// <summary>Metres per file unit that an earlier version of the file came in with; it wins over <see cref="Units"/>.</summary>
        public double? Scale { get; set; }

        /// <summary>Metres per file unit, or 0 for auto.</summary>
        public double UnitMetres => Scale > 0 ? Scale.Value : (Units ?? "auto").ToLowerInvariant() switch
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
        public static readonly string[] ModelExtensions = { ".obj", ".stl", ".glb", ".gltf", ".fbx" };

        /// <summary>A model over <see cref="MaxTriangles"/> is simplified to about this many.</summary>
        public const int SimplifyTarget = 100000;

        /// <summary>Reads a model by its file name's extension (or, without one, by what the file starts with).</summary>
        public static ObjImport ImportModel(byte[] data, string? fileName, ImportOptions? options = null)
        {
            options ??= ImportOptions.Default;
            if (data == null || data.Length == 0) throw new MeshOpException("That model file is empty.");
            switch (KindOf(data, fileName))
            {
                case ".obj":
                    return ImportObj(new UTF8Encoding(false).GetString(data), options);
                case ".stl":
                {
                    var (pts, faces) = ParseStl(data);
                    return FinishImport(ToPlaneAxes(pts, options.ZUp("stl")), Rewound(faces), 0, options, "stl");
                }
                case ".glb": case ".gltf": case ".fbx":
                {
                    var (pts, faces) = ModelReader.Flatten(ModelReader.Read(data, fileName));
                    return FinishImport(ToPlaneAxes(pts, options.ZUp("gltf")), Rewound(faces), 0, options, "glb");
                }
                default: throw Unreadable(fileName);
            }
        }

        /// <summary>The kind of model file (".obj", ".stl", ".glb", ".gltf", ".fbx"), from its name or else from how it starts; "" when it is none of them.</summary>
        internal static string KindOf(byte[] data, string? fileName)
        {
            var ext = Path.GetExtension(fileName ?? "").ToLowerInvariant();
            return ModelExtensions.Contains(ext) ? ext : Sniff(data) ?? "";
        }

        internal static MeshOpException Unreadable(string? fileName)
        {
            var ext = Path.GetExtension(fileName ?? "").ToLowerInvariant();
            return new MeshOpException($"OpenPlane can't read {(ext.Length > 0 ? $"\"{ext}\" files" : "this file")}. Export the model as .glb, .fbx, .obj or .stl.");
        }

        private static string? Sniff(byte[] d)
        {
            if (d.Length >= 4 && d[0] == (byte)'g' && d[1] == (byte)'l' && d[2] == (byte)'T' && d[3] == (byte)'F') return ".glb";
            if (FbxFile.Is(d)) return ".fbx";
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
                var lighter = MeshSimplifier.Reduce(Welded(verts, faces), SimplifyTarget);
                (verts, faces) = (lighter.Vertices, lighter.Faces);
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

        /// <summary>Corners at one place made one (.stl files split every triangle), and the faces that leaves without a middle dropped.</summary>
        internal static PolyMesh Welded(List<Vec3> verts, List<int[]> faces)
        {
            var (min, max) = Bounds(verts); double cell = System.Math.Max(1e-12, (max - min).Length * 1e-7);
            var at = new Dictionary<(long, long, long), int>(verts.Count); var map = new int[verts.Count];
            var m = new PolyMesh();
            for (int i = 0; i < map.Length; i++)
            {
                var p = verts[i] - min; var key = ((long)System.Math.Round(p.X / cell), (long)System.Math.Round(p.Y / cell), (long)System.Math.Round(p.Z / cell));
                if (!at.TryGetValue(key, out map[i])) { at[key] = map[i] = m.Vertices.Count; m.Vertices.Add(verts[i]); }
            }
            m.Faces = faces;
            Rewrite(m, map, out _);
            return m;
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
    }
}
