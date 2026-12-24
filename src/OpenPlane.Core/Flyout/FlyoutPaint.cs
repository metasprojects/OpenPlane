using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;
using OpenPlane.Core.Preview;

namespace OpenPlane.Core.Flyout
{
    /// <summary>
    /// What was painted on a craft in Flyout. Each part has a picture of its own, most of it see-through. The painted areas are cut
    /// out and packed into one sheet for the whole plane, and each body and wing panel gets its places on the sheet.
    /// <para>Bodies: across the picture the part's rings run from first to last by the length of its centre line, and up it the
    /// points of a ring go once round by the length of that ring. Wings: the upper side is the bottom left quarter and the underside the bottom right
    /// one, root to the left, the front edges towards the outside of the picture and towards its middle. Leading edges and control
    /// surfaces: the upper side above the middle, the underside below it, the front at the middle.</para>
    /// (Worked out from 13 craft: badges come out round and markings run on across the joints.)
    /// </summary>
    internal sealed class FlyoutPaint
    {
        private const int MaxSheet = 4096, Border = 2, Solid = 20;
        private const double PixelsPerMetre = 400;

        /// <summary>A place on the sheet: left, right, top and bottom, up from the bottom left corner.</summary>
        private delegate void Placed(double left, double right, double top, double bottom);

        private sealed class Item
        {
            public int CropW, CropH, W, H, X, Y;
            /// <summary>The piece's own picture, packed: a plane can have hundreds, megabytes each when open, and most of it empty. Only the part of each row with paint is kept.</summary>
            private byte[] _packed = new byte[0];
            private int[] _from = new int[0], _to = new int[0];
            /// <summary>Its paint in a few numbers (how much, and its colour, in each quarter): alike pictures have alike ones.</summary>
            public double[] Gist = new double[16];
            public double[] Base = new double[0];
            public readonly List<Placed> Users = new List<Placed>();

            public void Keep(byte[] crop)
            {
                _from = new int[CropH]; _to = new int[CropH];
                var sum = new long[16];
                using var to = new MemoryStream();
                using (var z = new System.IO.Compression.DeflateStream(to, System.IO.Compression.CompressionLevel.Fastest, true))
                    for (int y = 0; y < CropH; y++)
                    {
                        int start = y * CropW * 4, l = 0, r = CropW;
                        while (l < r && crop[start + l * 4 + 3] == 0) l++;
                        while (r > l && crop[start + r * 4 - 1] == 0) r--;
                        _from[y] = l; _to[y] = r;
                        if (r == l) continue;
                        for (int x = l, p = start + l * 4; x < r; x++, p += 4)
                        {
                            int a = crop[p + 3]; if (a == 0) continue;
                            int q = (y * 2 / CropH * 2 + x * 2 / CropW) * 4;
                            sum[q] += a * 255; sum[q + 1] += a * crop[p]; sum[q + 2] += a * crop[p + 1]; sum[q + 3] += a * crop[p + 2];
                        }
                        z.Write(crop, start + l * 4, (r - l) * 4);
                    }
                _packed = to.ToArray();
                for (int k = 0; k < 16; k++) Gist[k] = sum[k] / (255.0 * 255);
            }

            public byte[] Open()
            {
                var crop = new byte[CropW * CropH * 4];
                using var z = new System.IO.Compression.DeflateStream(new MemoryStream(_packed), System.IO.Compression.CompressionMode.Decompress);
                for (int y = 0; y < CropH; y++)
                    for (int at = (y * CropW + _from[y]) * 4, end = (y * CropW + _to[y]) * 4, n; at < end && (n = z.Read(crop, at, end - at)) > 0;) at += n;
                return crop;
            }
        }

        private readonly string _folder;
        private readonly List<Item> _items = new List<Item>();
        private int _unreadable, _pieces;
        /// <summary>Pictures (by what is in the file) with no paint at all: Flyout saves one for every piece, and most are the same empty one.</summary>
        private readonly HashSet<string> _empty = new HashSet<string>();

        public FlyoutPaint(string? craftFolder) { _folder = string.IsNullOrEmpty(craftFolder) ? "" : Path.Combine(craftFolder!, "Textures"); }

        private byte[]? Load(FlyoutPart part, out int w, out int h)
        {
            w = h = 0;
            var block = part.Module("Paintable");
            var file = block?.Get("path");
            if (_folder.Length == 0 || block == null || !block.GetBool("enabled") || string.IsNullOrWhiteSpace(file)) return null;
            // Only a plain file name in the craft's own folder: the text comes from a stranger's file.
            if (file!.IndexOfAny(new[] { '/', '\\', ':' }) >= 0 || file.Contains("..")) return null;
            byte[]? px = null;
            try
            {
                var path = Path.Combine(_folder, file);
                if (!File.Exists(path)) return null;
                if (new FileInfo(path).Length <= 32 * 1024 * 1024)
                {
                    var bytes = File.ReadAllBytes(path);
                    string print; using (var sha = SHA1.Create()) print = Convert.ToBase64String(sha.ComputeHash(bytes));
                    if (_empty.Contains(print)) return null;
                    px = Png.Decode(bytes, MaxSheet, out w, out h);
                    if (px != null && !AnyPaint(px)) { _empty.Add(print); return null; }
                }
            }
            catch (ArgumentException) { return null; }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidDataException) { px = null; }
            if (px == null) _unreadable++;
            return px;
        }

        private static bool AnyPaint(byte[] px)
        {
            for (int i = 3; i < px.Length; i += 4) if (px[i] > Solid) return true;
            return false;
        }

        /// <summary>A body made of rings of points (<paramref name="local"/>, in the part's own space), the mesh's corners in that order (a second, mirrored half may follow).</summary>
        public void AddBody(FlyoutPart part, List<Vec3> local, MeshData mesh, int rings, int points, double[] baseColor)
        {
            var px = Load(part, out int w, out int h);
            if (px == null) return;
            var (across, up) = Unwrap(part, local, rings, points);
            // What is painted, and the rings and points round it.
            int x0 = w, x1 = -1, y0 = h, y1 = -1;
            for (int y = 0; y < h; y++)
            {
                int first = -1, last = -1;
                for (int x = 0, a = y * w * 4 + 3; x < w; x++, a += 4) if (px[a] > Solid) { if (first < 0) first = x; last = x; }
                if (first < 0) continue;
                x0 = System.Math.Min(x0, first); x1 = System.Math.Max(x1, last); y0 = System.Math.Min(y0, y); y1 = y;
            }
            if (x1 < 0) return;      // nothing painted
            // (Paint up to the picture's edge covers a flat nose or tail too: those rings all lie on the edge.)
            double uFrom = x0 == 0 ? 0 : (x0 + 0.5) / w, uTo = x1 == w - 1 ? 1 : (x1 + 0.5) / w, vFrom = (h - y1 - 0.5) / h, vTo = (h - y0 - 0.5) / h;
            int r0 = 0, r1 = rings - 1, s0 = points - 1, s1 = 0;
            while (r0 < rings - 2 && across[r0 + 1] < uFrom) r0++;
            while (r1 > r0 + 1 && across[r1 - 1] > uTo) r1--;
            for (int r = r0; r <= r1; r++)
            {
                int a = 0, b = points - 1;
                while (a < points - 2 && up[r * points + a + 1] < vFrom) a++;
                while (b > a + 1 && up[r * points + b - 1] > vTo) b--;
                s0 = System.Math.Min(s0, a); s1 = System.Math.Max(s1, b);
            }
            double left0 = across[r0], right0 = across[r1], low = 1, high = 0;
            if (right0 - left0 < 1e-9) return;
            for (int r = r0; r <= r1; r++) { low = System.Math.Min(low, up[r * points + s0]); high = System.Math.Max(high, up[r * points + s1]); }
            Vec3 P(int r, int s) { int i = (r * points + s) * 3; return new Vec3(mesh.Vertices[i], mesh.Vertices[i + 1], mesh.Vertices[i + 2]); }
            double along = 0, round = 0; int ms = (s0 + s1) / 2;
            for (int r = r0; r < r1; r++) along += (P(r + 1, ms) - P(r, ms)).Length;
            for (int r = r0; r <= r1; r++) { double l = 0; for (int s = s0; s < s1; s++) l += (P(r, s + 1) - P(r, s)).Length; round = System.Math.Max(round, l); }
            bool any = Cut(px, w, h, left0, 1 - high, right0, 1 - low, along, round, baseColor, (left, right, top, bottom) =>
            {
                var uv = new float[mesh.Vertices.Length / 3 * 2];
                for (int i = 0; i < uv.Length / 2; i++)
                {
                    int at = i % (rings * points), r = at / points, s = at % points;
                    bool on = r >= r0 && r <= r1 && s >= s0 && s <= s1;
                    uv[i * 2] = on ? (float)(left + (right - left) * (across[r] - left0) / (right0 - left0)) : -1;
                    uv[i * 2 + 1] = on ? (float)(bottom + (top - bottom) * (up[at] - low) / (high - low)) : -1;
                }
                mesh.Uvs = uv;
            });
            if (any) _pieces++;
        }

        /// <summary>Where a body's rings lie across its picture, and each ring's points up it (0..1).</summary>
        private static (double[] Across, double[] Up) Unwrap(FlyoutPart part, List<Vec3> local, int rings, int points)
        {
            double Length(int a, int b) => (local[b] - local[a]).Length;
            var centres = part.Module("EditableFuselage")?.ChildrenNamed("segment").Select(b => b.GetVec3("offset")).ToArray() ?? new Vec3[0];
            var across = new double[rings];
            for (int r = 1; r < rings; r++) across[r] = across[r - 1] + (r < centres.Length ? (centres[r] - centres[r - 1]).Length : 0);
            if (across[rings - 1] < 1e-6)      // a flat piece: its rings lie inside each other
                for (int r = 1; r < rings; r++)
                {
                    double l = 0; for (int s = 0; s < points; s++) l += Length((r - 1) * points + s, r * points + s) / points;
                    across[r] = across[r - 1] + l;
                }
            Share(across, 0, rings);
            var up = new double[rings * points];
            for (int r = 0; r < rings; r++)
            {
                for (int s = 1; s < points; s++) up[r * points + s] = up[r * points + s - 1] + Length(r * points + s - 1, r * points + s);
                Share(up, r * points, points);
            }
            return (across, up);
        }

        /// <summary>Running lengths as shares of the whole; even steps where there is no length (a ring drawn together to a point).</summary>
        private static void Share(double[] of, int from, int count)
        {
            double all = of[from + count - 1];
            for (int i = 0; i < count; i++) of[from + i] = all > 1e-9 ? of[from + i] / all : (double)i / (count - 1);
        }

        /// <summary>A wing panel, or a strip on its edge (<paramref name="kind"/> ProcWing2, LeadingEdge or ControlSurf); its span and chord in metres.</summary>
        public void AddWing(FlyoutPart part, string kind, double span, double chord, double[] baseColor, Action<PaintPatch> use)
        {
            var px = Load(part, out int w, out int h);
            if (px == null) return;
            const double P = 512;
            var (l, r, t0, t1, l2, r2, u0, u1) = kind == "ProcWing2" ? (0, 244 / P, 268 / P, 1.0, 268 / P, 1.0, 268 / P, 1.0)
                : kind == "LeadingEdge" ? (0, 268 / P, 18 / P, 268 / P, 0, 268 / P, 268 / P, 1.0)
                : (135 / P, 377 / P, 0.0, 253 / P, 135 / P, 377 / P, 259 / P, 1.0);
            var patch = new PaintPatch();
            bool top = Cut(px, w, h, l, t0, r, t1, span, chord, baseColor, (a, b, c, d) => patch.Top = new[] { R(a), R(d), R(b), R(c) });
            bool under = Cut(px, w, h, l2, u0, r2, u1, span, chord, baseColor, (a, b, c, d) => patch.Under = new[] { R(a), R(c), R(b), R(d) });
            if (!top && !under) return;
            _pieces++;
            use(patch);
        }
        private static double R(double v) => System.Math.Round(v, 6);

        /// <summary>Takes a part of a picture (0..1 across and down) for the sheet; false when there is no paint on it.</summary>
        private bool Cut(byte[] px, int w, int h, double x0, double y0, double x1, double y1, double wideM, double highM, double[] baseColor, Placed use)
        {
            int ax = (int)System.Math.Round(x0 * w), bx = System.Math.Min(w, System.Math.Max(ax + 1, (int)System.Math.Round(x1 * w)));
            int ay = (int)System.Math.Round(y0 * h), by = System.Math.Min(h, System.Math.Max(ay + 1, (int)System.Math.Round(y1 * h)));
            var it = new Item { CropW = bx - ax, CropH = by - ay, Base = baseColor };
            if (it.CropW < 1 || it.CropH < 1) return false;
            int painted = 0;
            for (int y = ay; y < by; y++) for (int i = (y * w + ax) * 4 + 3, end = (y * w + bx) * 4; i < end; i += 4) if (px[i] > Solid) painted++;
            if (painted < 3) return false;
            var crop = new byte[it.CropW * it.CropH * 4];
            for (int y = 0; y < it.CropH; y++) Buffer.BlockCopy(px, ((ay + y) * w + ax) * 4, crop, y * it.CropW * 4, it.CropW * 4);
            it.Keep(crop);
            // As sharp as the picture, but no sharper than anyone can see; small placards keep enough to be read.
            it.W = Clamp(wideM * PixelsPerMetre, it.CropW); it.H = Clamp(highM * PixelsPerMetre, it.CropH);
            // The same paint on both sides of the plane is kept once (Flyout saves a picture for each side), so the two stay twins.
            var same = _items.FirstOrDefault(o => Same(o, it, crop));
            if (same == null) _items.Add(same = it);
            else { same.W = System.Math.Max(same.W, it.W); same.H = System.Math.Max(same.H, it.H); }
            same.Users.Add(use);
            return true;
        }

        private static int Clamp(double wanted, int have) => System.Math.Min(have, System.Math.Max(System.Math.Min(192, have), (int)System.Math.Min(2048, wanted)));

        private static bool Same(Item a, Item b, byte[] bCrop)
        {
            if (a.CropW != b.CropW || a.CropH != b.CropH || !a.Base.SequenceEqual(b.Base)) return false;
            // A few pixels may differ where a brush ran along the centre line, but a letter or a number may not.
            int differ = 0, most = System.Math.Max(2, a.CropW * a.CropH / 2000);
            // (Pixels that pass as alike are off by up to 24 of 255.)
            double loose = most + a.CropW * a.CropH * 0.25 * 24 / 255;
            for (int k = 0; k < a.Gist.Length; k++) if (System.Math.Abs(a.Gist[k] - b.Gist[k]) > loose) return false;
            var aCrop = a.Open();
            for (int i = 0; i < aCrop.Length; i += 4)
            {
                int aa = aCrop[i + 3], ba = bCrop[i + 3], d = System.Math.Abs(aa - ba);
                for (int k = 0; k < 3; k++) d = System.Math.Max(d, System.Math.Abs(aCrop[i + k] * aa - bCrop[i + k] * ba) / 255);
                if (d > 24 && ++differ > most) return false;
            }
            return true;
        }

        /// <summary>The sheet (a PNG and its name), after giving every piece its places on it; null when nothing was painted.</summary>
        public (string name, byte[] png)? Finish(ImportReport report)
        {
            if (_unreadable > 0) report.Problem($"{_unreadable} paint picture{(_unreadable == 1 ? "" : "s")} couldn't be read; {(_unreadable == 1 ? "that piece comes" : "those pieces come")} in plain colours.");
            if (_items.Count == 0) return null;
            double scale = 1;
            for (int round = 0; round < 14; round++)
            {
                var placed = Pack(scale);
                if (placed == null) { scale *= 0.85; continue; }
                var (w, h, sizes) = placed.Value;
                var sheet = new byte[w * h * 4];
                // (Each piece has its own place on the sheet, so they can be drawn side by side.)
                Parallel.ForEach(sizes, new ParallelOptions { MaxDegreeOfParallelism = 4 }, s => Draw(s.Item1, s.Item2, s.Item3, sheet, w));
                var png = Png.Encode(w, h, sheet);
                if (png.LongLength > Decals.MaxImageBytes) { scale *= System.Math.Min(0.9, 0.95 * System.Math.Sqrt((double)Decals.MaxImageBytes / png.LongLength)); continue; }
                foreach (var (it, iw, ih) in sizes)
                    foreach (var use in it.Users) use((double)it.X / w, (double)(it.X + iw) / w, 1 - (double)it.Y / h, 1 - (double)(it.Y + ih) / h);
                string name;
                using (var sha = SHA1.Create()) name = string.Concat(sha.ComputeHash(png).Select(b => b.ToString("x2"))) + ".png";
                report.Info($"Paint carried over: what was painted on {_pieces} piece{(_pieces == 1 ? "" : "s")} in Flyout is in the same places here.");
                return (name, png);
            }
            report.Approximated("The paint pictures are too big to carry over; the pieces come in their plain colours.");
            return null;
        }

        /// <summary>Rows of pictures, tallest first, on the smallest sheet that holds them.</summary>
        private (int w, int h, List<(Item, int, int)>)? Pack(double scale)
        {
            var sizes = _items.Select(i => (item: i, w: System.Math.Max(4, (int)(i.W * scale)), h: System.Math.Max(4, (int)(i.H * scale)))).OrderByDescending(x => x.h).ToList();
            foreach (var (w, h) in new[] { (256, 256), (512, 256), (512, 512), (1024, 512), (1024, 1024), (2048, 1024), (2048, 2048), (4096, 2048), (MaxSheet, MaxSheet) })
            {
                int x = 0, y = 0, row = 0; bool fits = true;
                foreach (var (item, iw, ih) in sizes)
                {
                    int bw = iw + 2 * Border, bh = ih + 2 * Border;
                    if (x + bw > w) { x = 0; y += row; row = 0; }
                    if (bw > w || y + bh > h) { fits = false; break; }
                    item.X = x + Border; item.Y = y + Border; x += bw; row = System.Math.Max(row, bh);
                }
                if (fits) return (w, h, sizes.Select(s => (s.item, s.w, s.h)).ToList());
            }
            return null;
        }

        private static void Draw(Item it, int iw, int ih, byte[] sheet, int w)
        {
            var crop = it.Open();
            int fw = iw + 2 * Border, fh = ih + 2 * Border;
            var a = new float[fw * fh * 3]; var on = new bool[fw * fh];
            for (int y = 0; y < fh; y++)
                for (int x = 0; x < fw; x++)
                {
                    int cx = System.Math.Max(0, System.Math.Min(iw - 1, x - Border)), cy = System.Math.Max(0, System.Math.Min(ih - 1, y - Border));
                    int ax = (int)((long)cx * it.CropW / iw), bx = System.Math.Max(ax + 1, (int)((long)(cx + 1) * it.CropW / iw));
                    int ay = (int)((long)cy * it.CropH / ih), by = System.Math.Max(ay + 1, (int)((long)(cy + 1) * it.CropH / ih));
                    // Averaged over the pixel's area, on the piece's own colour where the paint is thin (soft brushes, smooth edges):
                    // the sheet itself is either solid or see-through, so it needs no blending in the game.
                    double r = 0, g = 0, b = 0, s = 0;
                    for (int j = ay; j < by; j++)
                        for (int i = ax, p = (j * it.CropW + ax) * 4; i < bx; i++, p += 4) { double k = crop[p + 3] / 255.0; r += crop[p] * k; g += crop[p + 1] * k; b += crop[p + 2] * k; s += k; }
                    double n = (bx - ax) * (by - ay), rest = 255 * (1 - s / n);
                    int at = y * fw + x;
                    on[at] = s / n > 0.06;
                    if (!on[at]) continue;
                    a[at * 3] = (float)(r / n + it.Base[0] * rest); a[at * 3 + 1] = (float)(g / n + it.Base[1] * rest); a[at * 3 + 2] = (float)(b / n + it.Base[2] * rest);
                }
            // See-through pixels beside paint take its colour, or a dark rim would show where the picture is drawn smaller.
            var known = (bool[])on.Clone();
            for (int pass = 0; pass < 4; pass++)
            {
                var next = (bool[])known.Clone();
                for (int y = 0; y < fh; y++)
                    for (int x = 0; x < fw; x++)
                    {
                        if (known[y * fw + x]) continue;
                        float r = 0, g = 0, b = 0; int n = 0;
                        for (int j = System.Math.Max(0, y - 1); j <= System.Math.Min(fh - 1, y + 1); j++)
                            for (int i = System.Math.Max(0, x - 1); i <= System.Math.Min(fw - 1, x + 1); i++)
                                if (known[j * fw + i]) { int p = (j * fw + i) * 3; r += a[p]; g += a[p + 1]; b += a[p + 2]; n++; }
                        if (n > 0) { int o = (y * fw + x) * 3; a[o] = r / n; a[o + 1] = g / n; a[o + 2] = b / n; next[y * fw + x] = true; }
                    }
                known = next;
            }
            for (int y = 0; y < fh; y++)
                for (int x = 0; x < fw; x++)
                {
                    int o = ((it.Y - Border + y) * w + it.X - Border + x) * 4, at = y * fw + x;
                    for (int k = 0; k < 3; k++) sheet[o + k] = (byte)System.Math.Max(0, System.Math.Min(255, System.Math.Round(a[at * 3 + k])));
                    sheet[o + 3] = on[at] ? (byte)255 : (byte)0;
                }
        }
    }
}
