using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;
using OpenPlane.Core.Skin;

namespace OpenPlane.Core.Preview
{
    /// <summary>
    /// A plane's picture for its card: seen from ahead, above and to one side, lit, in its own colours, on a see-through background.
    /// Drawn here without a graphics card, so the app can make it wherever it runs.
    /// </summary>
    public static partial class PlanePicture
    {
        /// <summary>Width over height; the cards leave a space of this shape.</summary>
        public const double Aspect = 2.2;
        private const int Fine = 2;   // drawn this many times larger and averaged down, for smooth edges

        private struct Corner { public Vec3 P, N; public float U, V, X, Y; }   // u, v: its place on the painted sheet, -1 without paint; x, y: on its material's own picture

        private sealed class Paint
        {
            public double R, G, B, Metal, Smooth, Alpha = 1;
            public bool Glows;
            public Picture? Colours, Metals;

            /// <summary>The paint as its own pictures have it at a place (they repeat past their edges).</summary>
            public Paint At(double u, double v)
            {
                var p = new Paint { R = R, G = G, B = B, Metal = Metal, Smooth = Smooth, Alpha = Alpha, Glows = Glows };
                if (Colours != null) { int i = Colours.Of(u, v); p.R *= In(Colours.Px[i] / 255.0); p.G *= In(Colours.Px[i + 1] / 255.0); p.B *= In(Colours.Px[i + 2] / 255.0); }
                if (Metals != null) { int i = Metals.Of(u, v); p.Metal *= Metals.Px[i + 2] / 255.0; p.Smooth = 1 - (1 - p.Smooth) * (Metals.Px[i + 1] / 255.0); }
                return p;
            }
        }

        private sealed class Picture
        {
            public byte[] Px = new byte[0]; public int W, H;
            public int Of(double u, double v)
            {
                u -= System.Math.Floor(u); v -= System.Math.Floor(v);
                return (System.Math.Min(H - 1, (int)((1 - v) * H)) * W + System.Math.Min(W - 1, (int)(u * W))) * 4;
            }

            /// <summary>A material's picture, no bigger than the little drawing needs; null when it can't be read.</summary>
            public static Picture? Read(string? name, IDictionary<string, byte[]>? images)
            {
                if (name == null || images == null || !images.TryGetValue(name, out var bytes)) return null;
                var p = new Picture();
                if (Decals.Kind(bytes) == "jpg") { var small = JpegSmall.Decode(bytes, out p.W, out p.H); if (small == null) return null; p.Px = small; return p; }
                try { if (!(Png.Decode(bytes, 4096, out p.W, out p.H) is byte[] all)) return null; p.Px = all; } catch (System.IO.InvalidDataException) { return null; }
                int by = System.Math.Max(1, System.Math.Max(p.W, p.H) / 512);
                if (by == 1) return p;
                int w = p.W / by, h = p.H / by; var px = new byte[w * h * 4];
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                        for (int c = 0; c < 4; c++)
                        {
                            int sum = 0;
                            for (int j = 0; j < by; j++) for (int k = 0; k < by; k++) sum += p.Px[((y * by + j) * p.W + x * by + k) * 4 + c];
                            px[(y * w + x) * 4 + c] = (byte)(sum / (by * by));
                        }
                return new Picture { Px = px, W = w, H = h };
            }
        }

        private sealed class Scene
        {
            public readonly List<Corner> Corners = new List<Corner>();   // three to a triangle
            public readonly List<Paint> Paints = new List<Paint>();      // one to a triangle
            public readonly List<int> Pieces = new List<int>();          // which piece of the plane a triangle is of
            public int Piece;
            public byte[]? Sheet; public int SheetW, SheetH;             // what was painted on it by hand (rows from the top)

            public void Add(Vec3 a, Vec3 b, Vec3 c, Vec3 na, Vec3 nb, Vec3 nc, Paint p, Func<int, (double u, double v)?>? sheet = null, Func<int, (double u, double v)>? own = null)
            {
                bool pictured = p.Colours != null || p.Metals != null;
                var turn = pictured && own == null ? Vec3.Cross(b - a, c - a) : Vec3.Zero;
                Corner C(Vec3 at, Vec3 n, int k)
                {
                    var uv = sheet?.Invoke(k); var on = !pictured ? (0, 0) : own != null ? own(k) : Metres(at, turn);
                    return new Corner { P = at, N = n, U = (float)(uv?.u ?? -1), V = (float)(uv?.v ?? -1), X = (float)on.Item1, Y = (float)on.Item2 };
                }
                Corners.Add(C(a, na, 0)); Corners.Add(C(b, nb, 1)); Corners.Add(C(c, nc, 2));
                Paints.Add(p); Pieces.Add(Piece);
            }

            /// <summary>Along the plane and across the face, looking at it from the axis it faces most (as the builder and the game lay skin detail).</summary>
            private static (double u, double v) Metres(Vec3 p, Vec3 n)
            {
                double x = System.Math.Abs(n.X), y = System.Math.Abs(n.Y), z = System.Math.Abs(n.Z), k = 1 / MaterialDef.PictureM;
                return z > 2 * System.Math.Max(x, y) ? (p.Y * k, p.X * k) : (p.Z * k, (x > y ? p.Y : p.X) * k);
            }

            /// <summary>The paint with what the sheet has at a place laid over it.</summary>
            public Paint Painted(Paint p, double u, double v)
            {
                int x = System.Math.Max(0, System.Math.Min(SheetW - 1, (int)(u * SheetW))), y = System.Math.Max(0, System.Math.Min(SheetH - 1, (int)((1 - v) * SheetH))), i = (y * SheetW + x) * 4;
                double a = Sheet![i + 3] / 255.0;
                if (a <= 0) return p;
                double Mix(double under, byte over) => under * (1 - a) + In(over / 255.0) * a;
                return new Paint { R = Mix(p.R, Sheet[i]), G = Mix(p.G, Sheet[i + 1]), B = Mix(p.B, Sheet[i + 2]), Metal = p.Metal * (1 - a), Smooth = p.Smooth };
            }
        }

        /// <param name="images">The plane's pictures by name; its hand-painted sheet is one of them.</param>
        public static byte[] RenderPng(AircraftDesign design, IList<MeshData> meshes, IDictionary<string, byte[]>? images = null, int height = 290)
        {
            var scene = Collect(design, meshes, images);
            if (design.PaintSheet != null && images != null && images.TryGetValue(design.PaintSheet, out var sheet))
                try { scene.Sheet = Png.Decode(sheet, 4096, out scene.SheetW, out scene.SheetH); } catch (System.IO.InvalidDataException) { /* a damaged sheet: the plane in its plain colours */ }
            int w = (int)System.Math.Round(height * Aspect), W = w * Fine, H = height * Fine;
            var px = new byte[w * height * 4];
            if (scene.Paints.Count == 0) return Png.Encode(w, height, px);

            // From ahead and above, the nose to the left. (x is the plane's right, y up, z ahead.)
            const double yaw = 48 * System.Math.PI / 180, pitch = 21 * System.Math.PI / 180;
            var to = new Vec3(-System.Math.Sin(yaw) * System.Math.Cos(pitch), System.Math.Sin(pitch), System.Math.Cos(yaw) * System.Math.Cos(pitch));
            var ahead = -to;
            var right = Vec3.Cross(Vec3.Up, ahead).Normalized; var up = Vec3.Cross(ahead, right);
            var min = scene.Corners[0].P; var max = min;
            foreach (var c in scene.Corners) { min = Vec3.Min(min, c.P); max = Vec3.Max(max, c.P); }
            var middle = (min + max) / 2; double size = System.Math.Max(0.1, (max - min).Length), away = 1.9 * size;

            int n = scene.Corners.Count;
            var sx = new double[n]; var sy = new double[n]; var sz = new double[n];
            double x0 = double.MaxValue, x1 = double.MinValue, y0 = double.MaxValue, y1 = double.MinValue;
            for (int i = 0; i < n; i++)
            {
                var p = scene.Corners[i].P - middle; double near = 1 / (away + Vec3.Dot(p, ahead));
                sx[i] = Vec3.Dot(p, right) * near; sy[i] = -Vec3.Dot(p, up) * near; sz[i] = near;
                x0 = System.Math.Min(x0, sx[i]); x1 = System.Math.Max(x1, sx[i]); y0 = System.Math.Min(y0, sy[i]); y1 = System.Math.Max(y1, sy[i]);
            }
            double scale = System.Math.Min(W * 0.94 / System.Math.Max(1e-9, x1 - x0), H * 0.90 / System.Math.Max(1e-9, y1 - y0));
            for (int i = 0; i < n; i++) { sx[i] = W / 2.0 + (sx[i] - (x0 + x1) / 2) * scale; sy[i] = H / 2.0 + (sy[i] - (y0 + y1) / 2) * scale; }

            // Solid parts first, then the nearest glass over them.
            var depth = new float[W * H]; var color = new float[W * H * 3]; var glassDepth = new float[W * H]; var glass = new float[W * H * 4]; var solid = new bool[W * H];
            var key = (right * -0.45 + up * 0.80 + to * 0.55).Normalized;
            foreach (bool clear in new[] { false, true })
                for (int t = 0; t < scene.Paints.Count; t++)
                {
                    var paint = scene.Paints[t];
                    if (paint.Alpha < 1 != clear) continue;
                    int a = t * 3, b = a + 1, c = a + 2;
                    double area = (sx[b] - sx[a]) * (sy[c] - sy[a]) - (sy[b] - sy[a]) * (sx[c] - sx[a]);
                    if (System.Math.Abs(area) < 1e-6) continue;
                    int left = System.Math.Max(0, (int)System.Math.Floor(System.Math.Min(sx[a], System.Math.Min(sx[b], sx[c])))), end = System.Math.Min(W - 1, (int)System.Math.Ceiling(System.Math.Max(sx[a], System.Math.Max(sx[b], sx[c]))));
                    int top = System.Math.Max(0, (int)System.Math.Floor(System.Math.Min(sy[a], System.Math.Min(sy[b], sy[c])))), low = System.Math.Min(H - 1, (int)System.Math.Ceiling(System.Math.Max(sy[a], System.Math.Max(sy[b], sy[c]))));
                    for (int y = top; y <= low; y++)
                        for (int x = left; x <= end; x++)
                        {
                            double qx = x + 0.5, qy = y + 0.5;
                            double wb = ((qx - sx[a]) * (sy[c] - sy[a]) - (qy - sy[a]) * (sx[c] - sx[a])) / area;
                            double wc = ((sx[b] - sx[a]) * (qy - sy[a]) - (sy[b] - sy[a]) * (qx - sx[a])) / area;
                            double wa = 1 - wb - wc;
                            if (wa < -1e-6 || wb < -1e-6 || wc < -1e-6) continue;
                            float z = (float)(wa * sz[a] + wb * sz[b] + wc * sz[c]);   // larger is nearer
                            int i = y * W + x;
                            if (z <= depth[i] || clear && z <= glassDepth[i]) continue;
                            var normal = (scene.Corners[a].N * wa + scene.Corners[b].N * wb + scene.Corners[c].N * wc).Normalized;
                            var own = paint;
                            if (paint.Colours != null || paint.Metals != null)
                                own = paint.At((wa * scene.Corners[a].X * sz[a] + wb * scene.Corners[b].X * sz[b] + wc * scene.Corners[c].X * sz[c]) / z,
                                               (wa * scene.Corners[a].Y * sz[a] + wb * scene.Corners[b].Y * sz[b] + wc * scene.Corners[c].Y * sz[c]) / z);
                            if (scene.Sheet != null && !clear && scene.Corners[a].U >= 0 && scene.Corners[b].U >= 0 && scene.Corners[c].U >= 0)
                            {
                                // (Far corners count less, as in any picture with depth.)
                                double u = (wa * scene.Corners[a].U * sz[a] + wb * scene.Corners[b].U * sz[b] + wc * scene.Corners[c].U * sz[c]) / z;
                                double v = (wa * scene.Corners[a].V * sz[a] + wb * scene.Corners[b].V * sz[b] + wc * scene.Corners[c].V * sz[c]) / z;
                                own = scene.Painted(own, u, v);
                            }
                            var (r, g, bl) = Light(own, normal, to, key);
                            if (clear)
                            {
                                double rim = System.Math.Pow(1 - System.Math.Abs(Vec3.Dot(normal, to)), 3);
                                glassDepth[i] = z; glass[i * 4] = (float)r; glass[i * 4 + 1] = (float)g; glass[i * 4 + 2] = (float)bl; glass[i * 4 + 3] = (float)System.Math.Min(0.92, paint.Alpha + 0.5 * rim);
                            }
                            else { depth[i] = z; color[i * 3] = (float)r; color[i * 3 + 1] = (float)g; color[i * 3 + 2] = (float)bl; solid[i] = true; }
                        }
                }

            for (int y = 0; y < height; y++)
                for (int x = 0; x < w; x++)
                {
                    double r = 0, g = 0, b = 0, cover = 0;
                    for (int j = 0; j < Fine; j++)
                        for (int k = 0; k < Fine; k++)
                        {
                            int i = (y * Fine + j) * W + x * Fine + k;
                            double a = solid[i] ? 1 : 0, cr = color[i * 3] * a, cg = color[i * 3 + 1] * a, cb = color[i * 3 + 2] * a;
                            if (glassDepth[i] > depth[i]) { double o = glass[i * 4 + 3]; cr = cr * (1 - o) + glass[i * 4] * o; cg = cg * (1 - o) + glass[i * 4 + 1] * o; cb = cb * (1 - o) + glass[i * 4 + 2] * o; a = a * (1 - o) + o; }
                            r += cr; g += cg; b += cb; cover += a;
                        }
                    if (cover <= 0) continue;
                    int at = (y * w + x) * 4;
                    px[at] = Out(r / cover); px[at + 1] = Out(g / cover); px[at + 2] = Out(b / cover); px[at + 3] = (byte)System.Math.Round(255 * cover / (Fine * Fine));
                }
            return Png.Encode(w, height, px);
        }

        /// <summary>Bright parts ease towards white instead of washing out.</summary>
        private static byte Out(double v)
        {
            v = System.Math.Max(0, v) * 0.82;
            if (v > 0.45) v = 0.45 + 0.55 * (1 - System.Math.Exp(-(v - 0.45) / 0.55));
            return (byte)System.Math.Round(255 * System.Math.Pow(v, 1 / 2.2));
        }

        private static double In(double v) => System.Math.Pow(System.Math.Min(1, System.Math.Max(0, v)), 2.2);

        /// <summary>A bright sky above, dim ground below, the sun over the viewer's left shoulder and an outline of light, so dark planes read on a dark page.</summary>
        private static (double r, double g, double b) Light(Paint p, Vec3 n, Vec3 to, Vec3 key)
        {
            if (p.Glows) return (p.R, p.G, p.B);
            if (Vec3.Dot(n, to) < 0) n = -n;
            double sun = System.Math.Max(0, Vec3.Dot(n, key)), sky = 0.5 + 0.5 * n.Y, facing = System.Math.Max(0, Vec3.Dot(n, to)), rim = System.Math.Pow(1 - facing, 4);
            double diffuse = 0.20 + 0.42 * sky + 1.0 * sun, matte = 1 - 0.65 * p.Metal;
            double shine = System.Math.Pow(System.Math.Max(0, Vec3.Dot(n, (key + to).Normalized)), 6 + 160 * p.Smooth * p.Smooth) * (0.08 + 0.9 * p.Smooth * p.Smooth);
            // What it mirrors: the sky's brightness in the direction it reflects.
            var back = n * (2 * Vec3.Dot(n, to)) - to;
            double seen = back.Y > 0 ? 0.55 + 0.45 * back.Y : 0.22 + 0.33 * System.Math.Max(0, 1 + 4 * back.Y);
            double mirror = (0.04 + 0.5 * p.Metal + 0.35 * rim) * (0.25 + 0.75 * p.Smooth) * seen;
            double One(double c, double tint) => c * diffuse * matte + (p.Metal * c + (1 - p.Metal)) * (mirror * tint + shine) + 0.05 * rim;
            return (One(p.R, 0.92), One(p.G, 0.97), One(p.B, 1.06));
        }

        private static Scene Collect(AircraftDesign d, IList<MeshData> meshes, IDictionary<string, byte[]>? images)
        {
            var s = new Scene();
            var read = new Dictionary<string, Picture?>();
            Picture? Read(string? name) { if (name == null) return null; if (!read.TryGetValue(name, out var had)) read[name] = had = Picture.Read(name, images); return had; }
            var known = new Dictionary<MaterialDef, Paint>();
            Paint Of(MaterialDef m)
            {
                if (known.TryGetValue(m, out var had)) return had;
                bool glass = m.Kind == MaterialDef.Glass;
                return known[m] = new Paint
                {
                    R = In(m.Color[0]), G = In(m.Color[1]), B = In(m.Color[2]), Metal = glass ? 0 : m.Metallic, Smooth = glass ? 0.95 : m.Smoothness,
                    Alpha = glass ? System.Math.Max(0.25, System.Math.Min(0.75, m.Color.Length > 3 ? m.Color[3] : 0.4)) : 1, Glows = m.Kind == MaterialDef.Light,
                    Colours = glass ? null : Read(m.Picture), Metals = glass ? null : Read(m.MetalPicture),
                };
            }
            foreach (var m in meshes)
                if (m.Role != MeshData.Hover)
                    Solid(s, m, p => p, slot => Of(DesignMaterials.ForSlot(d, m, slot)));

            var shapes = WingShape.Of(d); var worn = CoverDef.Worn(meshes);
            for (int i = 0; i < d.Wings.Count; i++)
            {
                if (!worn.Contains((i, -1))) Smooth(s, shapes[i].Panel(), Of(DesignMaterials.At(d, d.Wings[i].Material)), d.Wings[i].Paint);
                foreach (var f in d.Wings[i].Surfaces.Where((_, si) => !CoverDef.Wears(worn, d.Wings[i], i, si))) Smooth(s, shapes[i].Surface(f, false), Of(DesignMaterials.At(d, f.Material ?? d.Wings[i].Material)), f.Paint);
            }

            // Converted planes bring their own engines along as shapes.
            if (!string.Equals(d.Origin?.Source, "flyout", StringComparison.OrdinalIgnoreCase))
            {
                var made = EngineMesh.Materials().Select(Of).ToArray();
                foreach (var e in d.Engines)
                {
                    if (e.Position == null || e.Position.Length < 3) continue;
                    var at = Vec3.FromArray(e.Position); var z = e.ThrustDirection != null && e.ThrustDirection.Length >= 3 ? Vec3.FromArray(e.ThrustDirection).Normalized : Vec3.Forward;
                    if (z.LengthSquared < 0.5) z = Vec3.Forward;
                    var x = Vec3.Cross(System.Math.Abs(z.Y) > 0.9 ? Vec3.Forward : Vec3.Up, z).Normalized; var y = Vec3.Cross(z, x);
                    foreach (var part in new[] { EngineMesh.Body(e), EngineMesh.Spinner(e), EngineMesh.Turning(e) })
                        if (part != null) Solid(s, part, p => at + x * p.X + y * p.Y + z * p.Z, slot => made[slot]);
                }
            }
            foreach (var (r, still, head, blades) in RotorMesh.Of(d, meshes))
            {
                var made = RotorMesh.Materials(r, DesignMaterials.PaintOf(d)).Select(Of).ToArray(); var at = Vec3.FromArray(r.Position); var (x, y, z) = RotorMesh.Frame(r);
                foreach (var part in new[] { still, head, blades }) if (part != null) Solid(s, part, p => at + x * p.X + y * p.Y + z * p.Z, slot => made[slot]);
            }
            return s;
        }

        /// <summary>A mesh with smooth shading where its faces meet at less than about 40 degrees.</summary>
        private static void Solid(Scene s, MeshData m, Func<Vec3, Vec3> place, Func<int, Paint> paint)
        {
            s.Piece++;
            int n = m.Vertices.Length / 3; var uvs = m.Uvs != null && m.Uvs.Length == n * 2 ? m.Uvs : null; var pictures = m.HasPictureUvs() ? m.PictureUvs : null;
            var p = new Vec3[n]; var same = new int[n]; var first = new Dictionary<(long, long, long), int>(n);
            for (int i = 0; i < n; i++)
            {
                var v = new Vec3(m.Vertices[i * 3], m.Vertices[i * 3 + 1], m.Vertices[i * 3 + 2]);
                var key = ((long)System.Math.Round(v.X * 5000), (long)System.Math.Round(v.Y * 5000), (long)System.Math.Round(v.Z * 5000));
                if (!first.TryGetValue(key, out same[i])) first[key] = same[i] = i;
                p[i] = place(v);
            }
            int count = m.Triangles.Length / 3;
            var face = new Vec3[count]; var sum = new Vec3[n];
            for (int t = 0; t < count; t++)
            {
                int a = m.Triangles[t * 3], b = m.Triangles[t * 3 + 1], c = m.Triangles[t * 3 + 2];
                face[t] = Vec3.Cross(p[b] - p[a], p[c] - p[a]);
                foreach (int k in new[] { a, b, c }) sum[same[k]] += face[t];
            }
            for (int t = 0; t < count; t++)
            {
                int a = m.Triangles[t * 3], b = m.Triangles[t * 3 + 1], c = m.Triangles[t * 3 + 2];
                var own = face[t].Normalized; if (own.LengthSquared < 0.5) continue;
                Vec3 N(int k) { var all = sum[same[k]].Normalized; return Vec3.Dot(all, own) > 0.77 ? all : own; }
                s.Add(p[a], p[b], p[c], N(a), N(b), N(c), paint(m.TriangleMaterials != null && t < m.TriangleMaterials.Length ? m.TriangleMaterials[t] : 0),
                      uvs == null ? null : (Func<int, (double, double)?>)(k => { int at = (k == 0 ? a : k == 1 ? b : c) * 2; return (uvs[at], uvs[at + 1]); }),
                      pictures == null ? null : (Func<int, (double, double)>)(k => { int at = (k == 0 ? a : k == 1 ? b : c) * 2; return (pictures[at], pictures[at + 1]); }));
            }
        }

        private static void Smooth(Scene s, SkinMesh m, Paint paint, PaintPatch? patch)
        {
            s.Piece++;
            for (int t = 0; t + 2 < m.Triangles.Count; t += 3)
            {
                int a = m.Triangles[t], b = m.Triangles[t + 1], c = m.Triangles[t + 2];
                // Each corner knows its place along the span and the chord, and whether it is on top.
                float side = m.Places[a * 3 + 2]; bool top = side == SkinMesh.End ? patch?.Top != null : side > 0;
                s.Add(m.P(a), m.P(b), m.P(c), m.N(a), m.N(b), m.N(c), paint, patch == null || side == 0 ? null
                      : (Func<int, (double, double)?>)(k => { int at = (k == 0 ? a : k == 1 ? b : c) * 3; return patch.At(m.Places[at], m.Places[at + 1], top); }));
            }
        }
    }
}
