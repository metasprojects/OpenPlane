using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using OpenPlane.Core.Math;

namespace OpenPlane.Core.Builder.Models
{
    /// <summary>Wavefront .obj with its .mtl and pictures as a <see cref="ModelScene"/>: every object (or group) is a part.</summary>
    public static class ObjReader
    {
        private static readonly char[] Gaps = { ' ', '\t' };

        public static ModelScene Read(byte[] data, Func<string, byte[]?>? neighbour = null)
        {
            var scene = new ModelScene();
            var points = new List<Vec3>();
            var uvs = new List<double[]>();
            var materials = new Dictionary<string, int>(StringComparer.Ordinal);
            var parts = new Dictionary<string, (ModelNode node, Dictionary<int, int> map)>(StringComparer.Ordinal);
            string? objectName = null, groupName = null;
            int material = -1, skipped = 0;
            (ModelNode node, Dictionary<int, int> map)? part = null;

            (ModelNode node, Dictionary<int, int> map) Part()
            {
                if (part != null) return part.Value;
                var name = objectName ?? groupName ?? "Model";
                if (!parts.TryGetValue(name, out var p))
                {
                    if (parts.Count >= GltfReader.MaxNodes) throw new MeshOpException($"This model has more than {GltfReader.MaxNodes:N0} parts. Join parts in the program it was made in.");
                    p = (new ModelNode { Name = name.Length > 80 ? name.Substring(0, 80) : name, Mesh = new ModelMesh() }, new Dictionary<int, int>());
                    parts[name] = p;
                    scene.Nodes.Add(p.node);
                }
                part = p;
                return p;
            }

            foreach (var line in Lines(data))
            {
                int gap = line.IndexOfAny(Gaps);
                if (gap <= 0) continue;
                var rest = line.Substring(gap + 1).Trim();
                switch (line.Substring(0, gap))
                {
                    case "v":
                    {
                        var p = rest.Split(Gaps, StringSplitOptions.RemoveEmptyEntries);
                        if (p.Length < 3 || !Num(p[0], out var x) || !Num(p[1], out var y) || !Num(p[2], out var z)) throw new MeshOpException("This .obj file has a point OpenPlane can't read: \"" + Short(line) + "\".");
                        points.Add(new Vec3(x, y, z));
                        break;
                    }
                    case "vt":
                    {
                        var p = rest.Split(Gaps, StringSplitOptions.RemoveEmptyEntries);
                        double u = p.Length > 0 && Num(p[0], out var a) ? a : 0, v = p.Length > 1 && Num(p[1], out var b) ? b : 0;
                        uvs.Add(new[] { u, v });
                        break;
                    }
                    case "o": objectName = rest; part = null; break;
                    case "g": groupName = rest == "off" || rest == "default" ? null : rest; if (objectName == null) part = null; break;
                    case "mtllib": Library(scene, rest, materials, neighbour); break;
                    case "usemtl":
                        if (!materials.TryGetValue(rest, out material))
                        {
                            material = materials[rest] = scene.Materials.Count;
                            scene.Materials.Add(new ModelMaterial { Name = rest.Length > 80 ? rest.Substring(0, 80) : rest });
                        }
                        break;
                    case "f": case "fo":
                    {
                        var (node, map) = Part();
                        var corners = new List<int>();
                        var at = new List<double[]>();
                        bool pictured = true;
                        foreach (var tok in rest.Split(Gaps, StringSplitOptions.RemoveEmptyEntries))
                        {
                            var ids = tok.Split('/');
                            int i = Ref(ids[0], points.Count);
                            if (i == int.MinValue) throw new MeshOpException("This .obj file has a face OpenPlane can't read: \"" + Short(line) + "\".");
                            if (i < 0 || i >= points.Count) throw new MeshOpException("This .obj file has a face that points at a missing point: \"" + Short(line) + "\".");
                            if (!map.TryGetValue(i, out var mine)) { mine = map[i] = node.Mesh!.Points.Count; node.Mesh.Points.Add(points[i]); }
                            if (corners.Count > 0 && corners[corners.Count - 1] == mine) continue;
                            corners.Add(mine);
                            int t = ids.Length > 1 && ids[1].Length > 0 ? Ref(ids[1], uvs.Count) : -1;
                            if (t >= 0 && t < uvs.Count) at.Add(uvs[t]); else pictured = false;
                        }
                        if (corners.Count > 1 && corners[0] == corners[corners.Count - 1]) { corners.RemoveAt(corners.Count - 1); if (pictured) at.RemoveAt(at.Count - 1); }
                        if (corners.Count < 3 || corners.Distinct().Count() != corners.Count) { skipped++; break; }
                        node.Mesh!.AddFace(corners.ToArray(), pictured ? at.ToArray() : null, material);
                        if (node.Mesh.Faces.Count > GltfReader.MaxTriangles) throw new MeshOpException($"This model has more than {GltfReader.MaxTriangles:N0} faces. Reduce it in the program it was made in (in Blender: the Decimate modifier).");
                        break;
                    }
                }
            }
            if (skipped > 0) scene.Note($"{skipped} broken face{(skipped == 1 ? " was" : "s were")} left out.");
            if (scene.Nodes.All(n => n.Mesh!.Faces.Count == 0)) throw new MeshOpException("This .obj file has no faces, so there's no shape to import.");
            return scene;
        }

        /// <summary>The lines of a text file; a line that ends in \ goes on in the next one.</summary>
        private static IEnumerable<string> Lines(byte[] data)
        {
            using var reader = new StreamReader(new MemoryStream(data, writable: false), new UTF8Encoding(false));
            string? line, held = null;
            while ((line = reader.ReadLine()) != null)
            {
                line = held == null ? line.Trim() : held + " " + line.Trim();
                held = null;
                if (line.EndsWith("\\", StringComparison.Ordinal)) { held = line.Substring(0, line.Length - 1).TrimEnd(); continue; }
                if (line.Length > 1 && line[0] != '#') yield return line;
            }
            if (!string.IsNullOrEmpty(held)) yield return held!;
        }

        /// <summary>1 is the first, -1 the last so far; int.MinValue when it isn't a number.</summary>
        private static int Ref(string s, int count) =>
            !int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) || i == 0 ? int.MinValue : i > 0 ? i - 1 : count + i < 0 ? -1 : count + i;

        private static bool Num(string s, out double v) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !double.IsNaN(v) && !double.IsInfinity(v);
        internal static string Short(string s) => s.Length > 60 ? s.Substring(0, 60) + "…" : s;

        // ------------------------------------------------------------ .mtl

        private static void Library(ModelScene scene, string name, Dictionary<string, int> materials, Func<string, byte[]?>? neighbour)
        {
            var data = Beside(name, neighbour);
            if (data == null) { scene.Note($"The material file \"{Short(name)}\" isn't here, so the parts came in without their colours. Pick it together with the .obj."); return; }
            ModelMaterial? m = null;
            foreach (var line in Lines(data))
            {
                int gap = line.IndexOfAny(Gaps);
                if (gap <= 0) continue;
                var key = line.Substring(0, gap).ToLowerInvariant();
                var rest = line.Substring(gap + 1).Trim();
                if (key == "newmtl")
                {
                    m = new ModelMaterial { Name = rest.Length > 80 ? rest.Substring(0, 80) : rest };
                    if (materials.TryGetValue(rest, out var i)) scene.Materials[i] = m;
                    else { materials[rest] = scene.Materials.Count; scene.Materials.Add(m); }
                    continue;
                }
                if (m == null) continue;
                var p = rest.Split(Gaps, StringSplitOptions.RemoveEmptyEntries);
                double At(int i, double otherwise) => i < p.Length && Num(p[i], out var v) ? System.Math.Max(0, System.Math.Min(1, v)) : otherwise;
                switch (key)
                {
                    case "kd": m.Color[0] = At(0, 0.8); m.Color[1] = At(1, m.Color[0]); m.Color[2] = At(2, m.Color[0]); break;
                    case "ke": m.Glow = new[] { At(0, 0), At(1, 0), At(2, 0) }; break;
                    case "d": m.Color[3] = At(p.Length > 1 && p[0] == "-halo" ? 1 : 0, 1); m.SeeThrough = m.Color[3] < 0.99; break;
                    case "tr": m.Color[3] = 1 - At(0, 0); m.SeeThrough = m.Color[3] < 0.99; break;
                    case "ns": if (p.Length > 0 && Num(p[0], out var ns)) m.Roughness = 1 - System.Math.Sqrt(System.Math.Max(0, System.Math.Min(1000, ns)) / 1000); break;   // (as Blender writes and reads it)
                    case "pr": m.Roughness = At(0, m.Roughness); break;
                    case "pm": m.Metallic = At(0, 0); break;
                    case "map_kd": m.ColorImage = Picture(scene, rest, neighbour); if (m.ColorImage >= 0) m.Color = new[] { 1, 1, 1, m.Color[3] }; break;
                    case "norm": case "map_bump": case "bump": m.NormalImage = Picture(scene, rest, neighbour); break;
                    case "map_ke": m.GlowImage = Picture(scene, rest, neighbour); if (m.GlowImage >= 0 && m.Glow.Sum() < 0.01) m.Glow = new double[] { 1, 1, 1 }; break;
                }
            }
        }

        private static readonly Dictionary<string, int> OptionValues = new Dictionary<string, int>
        {
            ["-blendu"] = 1, ["-blendv"] = 1, ["-boost"] = 1, ["-mm"] = 2, ["-o"] = 3, ["-s"] = 3, ["-t"] = 3, ["-texres"] = 1, ["-clamp"] = 1, ["-bm"] = 1, ["-imfchan"] = 1, ["-type"] = 1, ["-cc"] = 1,
        };

        private static int Picture(ModelScene scene, string text, Func<string, byte[]?>? neighbour)
        {
            // Options come before the name ("-bm 1.0 body normal.png"); -o, -s and -t may have one to three numbers.
            var name = text;
            while (name.StartsWith("-", StringComparison.Ordinal))
            {
                var words = name.Split(Gaps, StringSplitOptions.RemoveEmptyEntries);
                if (!OptionValues.TryGetValue(words[0].ToLowerInvariant(), out var most)) break;
                int take = 1;
                while (take <= most && take < words.Length - 1 && (most == 1 || Num(words[take], out _))) take++;
                name = string.Join(" ", words.Skip(take));
            }
            var file = Leaf(name);
            int known = scene.Images.FindIndex(i => i.Name == file);
            if (known >= 0) return known;
            var bytes = Beside(name, neighbour);
            if (bytes == null) { scene.Note($"The picture \"{Short(file)}\" isn't here, so its material came in without it. Pick it together with the .obj."); return -1; }
            if (!GltfReader.IsPicture(bytes)) { scene.Note($"The picture \"{Short(file)}\" isn't a PNG, JPEG, WebP or BMP, so its material came in without it."); return -1; }
            scene.Images.Add(new ModelImage { Name = file, Bytes = bytes });
            return scene.Images.Count - 1;
        }

        internal static string Leaf(string path) => path.Substring(path.LastIndexOfAny(new[] { '/', '\\' }) + 1);

        /// <summary>The file by the name it is given, else one of that name right next to the model (many programs write the full path from their own computer).</summary>
        internal static byte[]? Beside(string name, Func<string, byte[]?>? neighbour) => neighbour == null ? null : neighbour(name) ?? neighbour(Leaf(name));
    }
}
