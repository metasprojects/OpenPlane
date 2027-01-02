using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;

namespace OpenPlane.Core.Builder.Models
{
    /// <summary>
    /// A model for the import window, as numbers a graphics card takes: every part in the plane's axes, with smooth shading that
    /// breaks at sharp edges. The file is a length, that many bytes of JSON (filled up with spaces to a multiple of four), then
    /// the numbers: for each part its corners (place, direction and picture place: 8 floats) and three corner numbers a triangle.
    /// </summary>
    public static class ModelPreview
    {
        /// <summary>Edges that turn more than this many degrees look sharp.</summary>
        private const double SharpDeg = 40;

        private sealed class Part
        {
            public int Node { get; set; }
            /// <summary>Where its numbers start (bytes after the JSON) and how many corners and triangles there are.</summary>
            public long At { get; set; }
            public int Corners { get; set; }
            public int Triangles { get; set; }
            /// <summary>Runs of triangles in one material: its number (-1 for none), the first triangle, how many.</summary>
            public List<int[]> Materials { get; set; } = new List<int[]>();
        }

        public static byte[] Pack(ModelScene s, ImportOptions o)
        {
            var axes = ModelAxes.For(s, o);
            var parts = new List<Part>(); var data = new MemoryStream();
            var known = new Dictionary<int, byte[]>();
            for (int n = 0; n < s.Nodes.Count; n++)
            {
                if (s.Nodes[n].Mesh == null) continue;
                var mesh = ModelPlace.InPlace(s, n, axes.Matrix);
                if (mesh.Faces.Count == 0) continue;
                var part = new Part { Node = n, At = data.Length };
                Write(mesh, part, data);
                parts.Add(part);
            }
            var json = OplanePackage.ToDenseJson(new
            {
                Parts = parts,
                Materials = s.Materials.Select(m => new { m.Name, m.Color, m.Metallic, m.Roughness, m.Glow, m.SeeThrough, Picture = m.ColorImage }).ToList(),
            });
            var head = new UTF8Encoding(false).GetBytes(json);
            int full = (head.Length + 3) / 4 * 4;
            var all = new byte[4 + full + data.Length];
            BitConverter.GetBytes(full).CopyTo(all, 0);
            for (int i = 0; i < full; i++) all[4 + i] = i < head.Length ? head[i] : (byte)' ';
            data.Position = 0;
            for (int at = 4 + full, n; (n = data.Read(all, at, all.Length - at)) > 0;) at += n;
            return all;
        }

        private static void Write(PolyMesh m, Part part, Stream to)
        {
            int faces = m.Faces.Count, points = m.Vertices.Count;
            var normal = new Vec3[faces];
            var first = new int[points + 1];
            for (int f = 0; f < faces; f++) { normal[f] = ShapeMesh.Newell(m, m.Faces[f]); foreach (int i in m.Faces[f]) first[i + 1]++; }
            for (int i = 0; i < points; i++) first[i + 1] += first[i];
            var next = (int[])first.Clone(); var ring = new int[first[points]];
            for (int f = 0; f < faces; f++) foreach (int i in m.Faces[f]) ring[next[i]++] = f;

            double limit = System.Math.Cos(SharpDeg * System.Math.PI / 180);
            var corners = new List<float>(points * 8); var triangles = new List<int>(faces * 3);
            var at = new Dictionary<(int, int, int, int, int, int), int>(points);
            foreach (var group in Enumerable.Range(0, faces).GroupBy(f => m.FaceMaterials?[f] ?? -1).OrderBy(g => g.Key))
            {
                int start = triangles.Count / 3;
                foreach (int f in group)
                {
                    var c = m.Faces[f]; var uv = m.FaceUvs?[f]; var own = normal[f].Length > 1e-14 ? normal[f].Normalized : Vec3.Zero;
                    var ids = new int[c.Length];
                    for (int k = 0; k < c.Length; k++)
                    {
                        var sum = Vec3.Zero;
                        for (int i = first[c[k]]; i < first[c[k] + 1]; i++) { var n = normal[ring[i]]; double l = n.Length; if (l > 1e-14 && Vec3.Dot(n, own) >= limit * l) sum += n; }
                        var up = sum.Length > 1e-14 ? sum.Normalized : own;
                        float u = uv == null ? 0 : (float)uv[k * 2], v = uv == null ? 0 : (float)uv[k * 2 + 1];
                        var key = (c[k], (int)System.Math.Round(up.X * 500), (int)System.Math.Round(up.Y * 500), (int)System.Math.Round(up.Z * 500), u.GetHashCode(), v.GetHashCode());
                        if (!at.TryGetValue(key, out ids[k]))
                        {
                            at[key] = ids[k] = corners.Count / 8;
                            var p = m.Vertices[c[k]];
                            corners.Add((float)p.X); corners.Add((float)p.Y); corners.Add((float)p.Z); corners.Add((float)up.X); corners.Add((float)up.Y); corners.Add((float)up.Z); corners.Add(u); corners.Add(v);
                        }
                    }
                    for (int k = 1; k + 1 < ids.Length; k++) { triangles.Add(ids[0]); triangles.Add(ids[k]); triangles.Add(ids[k + 1]); }
                }
                part.Materials.Add(new[] { group.Key, start, triangles.Count / 3 - start });
            }
            part.Corners = corners.Count / 8; part.Triangles = triangles.Count / 3;
            var bytes = new byte[corners.Count * 4 + triangles.Count * 4];
            Buffer.BlockCopy(corners.ToArray(), 0, bytes, 0, corners.Count * 4);
            Buffer.BlockCopy(triangles.ToArray(), 0, bytes, corners.Count * 4, triangles.Count * 4);
            to.Write(bytes, 0, bytes.Length);
        }
    }
}
