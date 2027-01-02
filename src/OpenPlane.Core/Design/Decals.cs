using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using OpenPlane.Core.Math;
using OpenPlane.Core.Skin;

namespace OpenPlane.Core.Design
{
    /// <summary>
    /// A decal: a picture (roundel, number, nose art) projected onto the plane's skin, body and wings alike. Its picture is
    /// stored in the .oplane as decals/&lt;sha1&gt;.png or .jpg.
    /// </summary>
    public sealed class DecalDef
    {
        public string Name { get; set; } = "Decal";
        /// <summary>The picture's file name: &lt;40 hex digits&gt;.png or .jpg (the file is decals/&lt;name&gt; in the .oplane).</summary>
        public string Image { get; set; } = "";
        /// <summary>The picture's centre (aircraft space), on or near the skin.</summary>
        public double[] Position { get; set; } = new double[3];
        /// <summary>The way the picture faces (out of the skin, towards someone looking at it), unit vector.</summary>
        public double[] Normal { get; set; } = new double[] { 1, 0, 0 };
        /// <summary>The picture's up (unit vector across <see cref="Normal"/>).</summary>
        public double[] Up { get; set; } = new double[] { 0, 1, 0 };
        public double WidthM { get; set; } = 1;
        public double HeightM { get; set; } = 1;
        /// <summary>How far in front of and behind the centre the picture reaches the skin (m).</summary>
        public double DepthM { get; set; } = 0.5;
        /// <summary>The picture mirrored left to right (the mirrored copy of a decal on the other side, so it reads the same).</summary>
        public bool FlipX { get; set; }
        public double Opacity { get; set; } = 1;
        public bool ShouldSerializeFlipX() => FlipX;
    }

    /// <summary>A decal's own mesh: the skin's triangles inside its box, with picture coordinates.</summary>
    public sealed class DecalMesh
    {
        public float[] Vertices { get; set; } = new float[0];
        public float[] Uvs { get; set; } = new float[0];
        public int[] Triangles { get; set; } = new int[0];
        public int TriangleCount => Triangles.Length / 3;
    }

    public static class Decals
    {
        public const string Folder = "decals/";
        public const int MaxDecals = 64;
        public const int MaxImages = 16;
        public const long MaxImageBytes = 4L * 1024 * 1024;
        public const int MaxTrianglesEach = 20000;
        /// <summary>How far a decal sits off the skin (m), so it never flickers into it.</summary>
        public const double Lift = 0.004;

        private static readonly Regex NameRe = new Regex("^[0-9a-f]{40}\\.(png|jpg)$", RegexOptions.CultureInvariant);

        public static bool IsImageName(string? name) => name != null && NameRe.IsMatch(name);

        /// <summary>PNG or JPEG by its first bytes; null for anything else.</summary>
        public static string? Kind(byte[]? b)
        {
            if (b == null || b.Length < 8) return null;
            if (b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return "png";
            if (b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return "jpg";
            return null;
        }

        /// <summary>Pixel size of a PNG or JPEG, from its header; null when it can't be read.</summary>
        public static (int width, int height)? Size(byte[]? b)
        {
            try
            {
                var kind = Kind(b);
                if (kind == "png" && b!.Length >= 24) return At((b[16] << 24) | (b[17] << 16) | (b[18] << 8) | b[19], (b[20] << 24) | (b[21] << 16) | (b[22] << 8) | b[23]);
                for (int i = 2; kind == "jpg" && i + 9 < b!.Length;)
                {
                    if (b[i] != 0xFF) { i++; continue; }
                    byte marker = b[i + 1];
                    if (marker >= 0xC0 && marker <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC) return At((b[i + 7] << 8) | b[i + 8], (b[i + 5] << 8) | b[i + 6]);
                    i += marker == 0xFF ? 1 : 2 + ((b[i + 2] << 8) | b[i + 3]);
                }
            }
            catch (IndexOutOfRangeException) { }
            return null;

            static (int, int)? At(int w, int h) => w > 0 && h > 0 ? (w, h) : ((int, int)?)null;
        }

        /// <summary>
        /// The skin triangles a decal can land on: the body's outside meshes, and each wing panel as the game draws it.
        /// </summary>
        public static IEnumerable<(Vec3 a, Vec3 b, Vec3 c)> Skin(IEnumerable<MeshData> meshes, IEnumerable<WingPanel> wings)
        {
            foreach (var m in meshes ?? Enumerable.Empty<MeshData>())
            {
                if (m == null || m.Role == MeshData.Interior || m.Motion != null || m.Covers?.Surface != null) continue;   // (a moving piece would turn away from under it)
                var v = m.Vertices;
                for (int t = 0; t + 2 < m.Triangles.Length; t += 3)
                {
                    int i = m.Triangles[t] * 3, j = m.Triangles[t + 1] * 3, k = m.Triangles[t + 2] * 3;
                    if (i + 2 >= v.Length || j + 2 >= v.Length || k + 2 >= v.Length) continue;
                    yield return (new Vec3(v[i], v[i + 1], v[i + 2]), new Vec3(v[j], v[j + 1], v[j + 2]), new Vec3(v[k], v[k + 1], v[k + 2]));
                }
            }
            // The wings as the game draws them: the panel and its fixed strips (a moving surface would turn away from under a picture).
            var worn = CoverDef.Worn(meshes ?? Enumerable.Empty<MeshData>());
            int at = -1;
            foreach (var w in wings ?? Enumerable.Empty<WingPanel>())
            {
                at++;
                if (w == null || worn.Contains((at, -1))) continue;   // (its model is above)
                var shape = new WingShape(w, false);
                foreach (var m in w.Surfaces.Where(s => s.Inputs == null || s.Inputs.Count == 0).Select(s => shape.Surface(s, false)).Prepend(shape.Panel()))
                    for (int t = 0; t + 2 < m.Triangles.Count; t += 3)
                        yield return (m.P(m.Triangles[t]), m.P(m.Triangles[t + 1]), m.P(m.Triangles[t + 2]));
            }
        }

        /// <summary>The decal's frame: right, up and out (right = out × up, so the picture reads correctly from outside).</summary>
        public static (Vec3 right, Vec3 up, Vec3 normal) Frame(DecalDef d)
        {
            var n = Vec3.FromArray(d.Normal).Normalized;
            if (n.Length < 1e-9) n = Vec3.Right;
            var up = Vec3.FromArray(d.Up);
            up = (up - n * Vec3.Dot(up, n)).Normalized;
            if (up.Length < 1e-9) up = (System.Math.Abs(n.Y) < 0.9 ? Vec3.Up : Vec3.Forward) - n * Vec3.Dot(System.Math.Abs(n.Y) < 0.9 ? Vec3.Up : Vec3.Forward, n);
            up = up.Normalized;
            return (Vec3.Cross(n, up).Normalized, up, n);
        }

        /// <summary>
        /// Projects a decal onto the skin: every triangle facing it inside its box, clipped to the box, lifted a little off the
        /// skin, with picture coordinates (0..1 across the box). Triangles turned away from it (the far side of a body) are left out.
        /// </summary>
        public static DecalMesh Project(DecalDef d, IEnumerable<(Vec3 a, Vec3 b, Vec3 c)> skin)
        {
            var (r, u, n) = Frame(d);
            var c = Vec3.FromArray(d.Position);
            double hw = System.Math.Max(0.01, d.WidthM) / 2, hh = System.Math.Max(0.01, d.HeightM) / 2, depth = System.Math.Max(0.02, d.DepthM);
            var verts = new List<float>(); var uvs = new List<float>(); var tris = new List<int>();
            Vec3 ToLocal(Vec3 p) { var q = p - c; return new Vec3(Vec3.Dot(q, r), Vec3.Dot(q, u), Vec3.Dot(q, n)); }
            foreach (var (a, b, cc) in skin)
            {
                if (tris.Count / 3 >= MaxTrianglesEach) break;
                var fn = Vec3.Cross(b - a, cc - a);
                double len = fn.Length;
                if (len < 1e-12 || Vec3.Dot(fn / len, n) < 0.25) continue;
                var poly = new List<Vec3> { ToLocal(a), ToLocal(b), ToLocal(cc) };
                // Quick reject, then clip to the box's six sides.
                if (poly.All(p => p.X < -hw) || poly.All(p => p.X > hw) || poly.All(p => p.Y < -hh) || poly.All(p => p.Y > hh) || poly.All(p => p.Z < -depth) || poly.All(p => p.Z > depth)) continue;
                poly = Clip(poly, p => p.X + hw); poly = Clip(poly, p => hw - p.X);
                poly = Clip(poly, p => p.Y + hh); poly = Clip(poly, p => hh - p.Y);
                poly = Clip(poly, p => p.Z + depth); poly = Clip(poly, p => depth - p.Z);
                if (poly.Count < 3) continue;
                int start = verts.Count / 3;
                foreach (var p in poly)
                {
                    var w = c + r * p.X + u * p.Y + n * (p.Z + Lift);
                    verts.Add((float)w.X); verts.Add((float)w.Y); verts.Add((float)w.Z);
                    double s = p.X / (2 * hw) + 0.5;
                    uvs.Add((float)(d.FlipX ? 1 - s : s)); uvs.Add((float)(p.Y / (2 * hh) + 0.5));
                }
                for (int k = 1; k + 1 < poly.Count; k++) { tris.Add(start); tris.Add(start + k); tris.Add(start + k + 1); }
            }
            return new DecalMesh { Vertices = verts.ToArray(), Uvs = uvs.ToArray(), Triangles = tris.ToArray() };
        }

        /// <summary>Sutherland-Hodgman against one plane: keeps the side where <paramref name="inside"/> is ≥ 0.</summary>
        private static List<Vec3> Clip(List<Vec3> poly, Func<Vec3, double> inside)
        {
            if (poly.Count == 0) return poly;
            var output = new List<Vec3>(poly.Count + 2);
            for (int i = 0; i < poly.Count; i++)
            {
                var a = poly[i]; var b = poly[(i + 1) % poly.Count];
                double da = inside(a), db = inside(b);
                if (da >= 0) output.Add(a);
                if ((da >= 0) != (db >= 0)) output.Add(Vec3.Lerp(a, b, da / (da - db)));
            }
            return output;
        }

        /// <summary>The mirror image of a decal on the other side of the plane (it reads the same way when <paramref name="readSame"/>).</summary>
        public static DecalDef Mirror(DecalDef d, bool readSame = true) => new DecalDef
        {
            Name = d.Name + " (left)", Image = d.Image,
            Position = new[] { -d.Position[0], d.Position[1], d.Position[2] }, Normal = new[] { -d.Normal[0], d.Normal[1], d.Normal[2] },
            Up = new[] { -d.Up[0], d.Up[1], d.Up[2] }, WidthM = d.WidthM, HeightM = d.HeightM, DepthM = d.DepthM, Opacity = d.Opacity,
            // The frame is rebuilt from the mirrored normal and up (right = out x up), so the picture already reads the same
            // way from outside; flipping it makes a true mirror image (nose art that points forward on both sides).
            FlipX = readSame ? d.FlipX : !d.FlipX,
        };
    }
}
