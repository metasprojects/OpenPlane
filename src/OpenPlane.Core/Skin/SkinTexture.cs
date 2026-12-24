using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace OpenPlane.Core.Skin
{
    /// <summary>
    /// The skin detail drawn over a plane's paint: panel lines, rivets, hatches, dirt and streaks, as a square tile that
    /// repeats every <see cref="TileM"/> metres. Made by OpenPlane from nothing but numbers (no pictures), the same in the
    /// builder's preview and in the game. The first direction (columns) runs towards the nose, the second (rows) across.
    /// </summary>
    public sealed class SkinTexture
    {
        public const double TileM = 4;
        public const string Smooth = "smooth", Panels = "panels", Riveted = "riveted", Stealth = "stealth";
        public static readonly string[] Styles = { Smooth, Panels, Riveted, Stealth };
        /// <summary>A spot in the tile (metres) that is kept level and clean, for pieces drawn without skin detail.</summary>
        public const double PlainAt = 0.08;
        /// <summary>Unmarked paint is this bright in <see cref="Shade"/> and this shiny in <see cref="Shine"/>, leaving room above.</summary>
        public const double Level = 0.95, ShineLevel = 0.9;
        /// <summary>0 factory new, 1 in service, 2 worn.</summary>
        public const int MaxWear = 2;

        public int Size;
        /// <summary>What the paint colour is multiplied by: r, g, b per pixel, rows from the bottom.</summary>
        public byte[] Shade = new byte[0];
        /// <summary>The surface's direction: x, y, z per pixel (128 = level), rows from the bottom.</summary>
        public byte[] Normal = new byte[0];
        /// <summary>What the paint's shine is multiplied by.</summary>
        public byte[] Shine = new byte[0];

        /// <summary>
        /// How much of what lies under it each pixel hides: the shade as see-through black, clear where the paint is unmarked.
        /// Laid over painted colours it gives them the skin's panel lines, rivets and dirt.
        /// </summary>
        public byte[] Dark()
        {
            double Linear(double v) => v <= 0.04045 ? v / 12.92 : System.Math.Pow((v + 0.055) / 1.055, 2.4);
            var of = new double[256];
            for (int i = 0; i < 256; i++) of[i] = Linear(i / 255.0) / Linear(Level);
            var a = new byte[Shade.Length / 3];
            for (int i = 0; i < a.Length; i++)
                a[i] = (byte)System.Math.Round(255 * System.Math.Max(0, 1 - (0.2126 * of[Shade[i * 3]] + 0.7152 * of[Shade[i * 3 + 1]] + 0.0722 * of[Shade[i * 3 + 2]])));
            return a;
        }

        private int _n;
        private double _px;   // pixels per metre
        private float[] _h = new float[0], _s = new float[0], _d = new float[0], _g = new float[0];

        private sealed class Rng
        {
            private uint _x;
            public Rng(uint seed) { _x = seed; }
            public double Next() { _x ^= _x << 13; _x ^= _x >> 17; _x ^= _x << 5; return (_x & 0xFFFFFF) / (double)0x1000000; }
            public double Range(double a, double b) => a + (b - a) * Next();
        }

        private struct Rect
        {
            public double X0, Y0, X1, Y1;
            /// <summary>The edges that are only light joints, not main seams.</summary>
            public bool LightX0, LightX1, LightY0, LightY1;
            public double W => X1 - X0;
            public double H => Y1 - Y0;
        }

        public static bool IsStyle(string? s) => s != null && Array.IndexOf(Styles, s) >= 0;

        /// <summary>The tile for a style and wear; null for a smooth skin. <paramref name="size"/> is its side in pixels.</summary>
        public static SkinTexture? Make(string style, int wear, int size = 2048)
        {
            if (style == Smooth || !IsStyle(style)) return null;
            var t = new SkinTexture { Size = size, _n = size, _px = size / TileM };
            t.Draw(style, System.Math.Max(0, System.Math.Min(MaxWear, wear)));
            return t;
        }

        private void Draw(string style, int wear)
        {
            int n = _n;
            _h = new float[n * n];   // height, metres
            _s = new float[n * n];   // paint brightness, 1 = as chosen
            _d = new float[n * n];   // dirt, 0..1
            _g = new float[n * n];   // shine, 1 = as chosen
            for (int i = 0; i < _s.Length; i++) { _s[i] = 1; _g[i] = 1; }
            var r = new Rng(style == Riveted ? 0x51A7u : style == Stealth ? 0xBEEF1u : 0x2C9277u);

            var panels = new List<Rect>();
            if (style == Panels)
            {
                // Frames right round the body and long joints along it, as on a real airframe; most of the cells between them
                // are one panel, some are cut once more by a lighter joint.
                double[] frames = { 0.0, 1.24, 2.02, 3.3, 4 }, joints = { 0.0, 0.94, 2.3, 2.94, 4 };
                for (int a = 0; a + 1 < frames.Length; a++)
                    for (int b = 0; b + 1 < joints.Length; b++)
                    {
                        var q = new Rect { X0 = frames[a], X1 = frames[a + 1], Y0 = joints[b], Y1 = joints[b + 1] };
                        if (a + b == 0 || q.W * q.H < 0.7 || r.Next() < 0.35) { panels.Add(q); continue; }
                        var u = q; var v = q;
                        if (q.W >= q.H) { double x = Snap(q.X0 + q.W * r.Range(0.35, 0.65)); u.X1 = v.X0 = x; u.LightX1 = v.LightX0 = true; }
                        else { double y = Snap(q.Y0 + q.H * r.Range(0.35, 0.65)); u.Y1 = v.Y0 = y; u.LightY1 = v.LightY0 = true; }
                        panels.Add(u); panels.Add(v);
                    }
            }
            else
            {
                // Bays a metre or two long, each cut into sheets of uneven sizes.
                double most = style == Stealth ? 2.2 : 0.75;
                double[] bays = style == Stealth ? new[] { 0.0, 2.05, 4 } : new[] { 0.0, 1.06, 1.94, 3.04, 4 };
                for (int b = 0; b + 1 < bays.Length; b++) Split(new Rect { X0 = bays[b], X1 = bays[b + 1], Y0 = 0, Y1 = TileM }, most, r, panels, 0);
            }

            double tone = wear == 0 ? 0.012 : wear == 1 ? 0.035 : 0.07;
            for (int i = 0; i < panels.Count; i++) Panel(panels[i], style, wear, tone, r, i == 0);
            Weather(style, wear);
            // The plain spot, in the first panel (which has no hatches).
            int at = (int)(PlainAt * _px), size = System.Math.Max(3, n / 340);
            for (int y = at - size; y <= at + size; y++) for (int x = at - size; x <= at + size; x++) { int i = y * n + x; _h[i] = 0; _s[i] = 1; _g[i] = 1; _d[i] = 0; }
            Finish(style, wear);
            _h = _s = _d = _g = new float[0];
        }

        private static void Split(Rect q, double most, Rng r, List<Rect> into, int depth)
        {
            double area = q.W * q.H;
            bool stop = depth > 9 || area < most * 0.42 || (area < most && r.Next() < 0.45);
            if (stop && q.H < 2.6 * q.W + 0.4) { into.Add(q); return; }
            bool acrossY = q.H > q.W * r.Range(0.8, 1.5);
            double f = r.Range(0.34, 0.66);
            var a = q; var b = q;
            if (acrossY) { double y = Snap(q.Y0 + q.H * f); a.Y1 = y; b.Y0 = y; } else { double x = Snap(q.X0 + q.W * f); a.X1 = x; b.X0 = x; }
            Split(a, most, r, into, depth + 1); Split(b, most, r, into, depth + 1);
        }

        private static double Snap(double v) => System.Math.Round(v / 0.02) * 0.02;
        private int Wrap(int i) { i %= _n; return i < 0 ? i + _n : i; }
        private static double Step(double a, double b, double x) { double t = (x - a) / (b - a); t = t < 0 ? 0 : t > 1 ? 1 : t; return t * t * (3 - 2 * t); }

        private void Panel(Rect p, string style, int wear, double tone, Rng r, bool first)
        {
            float bright = (float)(1 + r.Range(-tone, tone * 0.6)), shine = (float)(1 + r.Range(-1.6, 1.2) * System.Math.Max(0.02, tone));
            // The seam: half of it lies in each panel next to it.
            double half = style == Stealth ? 0.0035 : 0.0021, soft = 1.0 / _px;
            double depth = style == Riveted ? 0.0011 : 0.0016;
            // Riveted sheet pulls in a little along its rows, so it reflects unevenly between them.
            bool sheet = style == Riveted;
            int cx = sheet ? System.Math.Max(1, (int)System.Math.Round(p.W / 0.24)) : 1, cy = sheet ? System.Math.Max(1, (int)System.Math.Round(p.H / 0.17)) : 1;
            double wave = sheet ? 0.00055 : style == Stealth ? 0 : 0.0003;
            double lap = sheet && r.Next() < 0.5 ? 0.0006 : 0;   // one sheet lying over the next
            double tape = style == Stealth ? 0.028 : 0;
            int x0 = (int)System.Math.Round(p.X0 * _px), x1 = (int)System.Math.Round(p.X1 * _px), y0 = (int)System.Math.Round(p.Y0 * _px), y1 = (int)System.Math.Round(p.Y1 * _px);
            var wx = new float[x1 - x0];
            for (int x = x0; x < x1; x++) wx[x - x0] = (float)System.Math.Abs(System.Math.Sin(System.Math.PI * cx * ((x + 0.5) / _px - p.X0) / p.W));
            for (int y = y0; y < y1; y++)
            {
                double my = (y + 0.5) / _px, dy = System.Math.Min(my - p.Y0, p.Y1 - my);
                double wy = System.Math.Abs(System.Math.Sin(System.Math.PI * cy * (my - p.Y0) / p.H));
                int row = Wrap(y) * _n;
                for (int x = x0; x < x1; x++)
                {
                    int i = row + Wrap(x);
                    double mx = (x + 0.5) / _px, dx = System.Math.Min(mx - p.X0, p.X1 - mx), d = dx < dy ? dx : dy;
                    bool light = dx < dy ? (mx - p.X0 < p.X1 - mx ? p.LightX0 : p.LightX1) : (my - p.Y0 < p.Y1 - my ? p.LightY0 : p.LightY1);
                    double h = wave * wx[x - x0] * wy + lap;
                    float s = bright, g = shine;
                    if (d < half + soft)
                    {
                        double k = 1 - Step(half - soft, half + soft, d);
                        h -= depth * k;
                        s *= (float)(1 - (light ? 0.26 : style == Panels ? 0.46 : 0.58) * k); g *= (float)(1 - 0.5 * k);
                    }
                    else if (tape > 0 && d < tape) { s *= 0.93f; g *= 0.86f; h += 0.00025 * Step(tape, tape - 0.004, d); }
                    _h[i] = (float)h; _s[i] = s; _g[i] = g;
                    // Dirt gathers along seams.
                    if (d < 0.09) _d[i] = (float)System.Math.Max(_d[i], (light ? 0.35 : 1) * System.Math.Exp(-d / 0.022));
                }
            }

            if (style == Riveted)
            {
                double inset = 0.017, pitch = 0.032;
                Rows(p, inset, pitch, 0.0042, 0.0011, 0.16);
                // Rows over the ribs and stringers inside.
                for (int k = 1; k < cx; k++) Row(p.X0 + p.W * k / cx, p.Y0 + inset, p.X0 + p.W * k / cx, p.Y1 - inset, pitch * 1.25, 0.0038, 0.0009, 0.12);
                for (int k = 1; k < cy; k++) Row(p.X0 + inset, p.Y0 + p.H * k / cy, p.X1 - inset, p.Y0 + p.H * k / cy, pitch * 1.25, 0.0038, 0.0009, 0.12);
            }
            else if (style == Panels)
            {
                double pick = r.Next();
                if (pick < 0.7) Rows(p, 0.018, pick < 0.3 ? 0.05 : 0.08, 0.0034, -0.0006, 0.3);
            }

            // Hatches, filler caps and vents.
            double what = r.Next();
            double chance = style == Panels ? 0.75 : style == Riveted ? 0.28 : 0.12;
            if (!first && what < chance && p.W > 0.3 && p.H > 0.3)
            {
                double mx = r.Range(p.X0 + 0.13, p.X1 - 0.13), my = r.Range(p.Y0 + 0.13, p.Y1 - 0.13);
                if (what < chance * 0.35) Round(mx, my, r.Range(0.035, 0.07));
                else
                {
                    double w = System.Math.Min(r.Range(0.1, 0.34), 2 * System.Math.Min(mx - p.X0, p.X1 - mx) - 0.09), h = System.Math.Min(r.Range(0.08, 0.24), 2 * System.Math.Min(my - p.Y0, p.Y1 - my) - 0.09);
                    if (w > 0.06 && h > 0.06) Hatch(mx, my, w, h, (float)(1 + r.Range(-tone, tone)), style == Stealth);
                }
            }
        }

        private void Rows(Rect p, double inset, double pitch, double radius, double height, double dark)
        {
            Row(p.X0 + inset, p.Y0 + inset, p.X1 - inset, p.Y0 + inset, pitch, radius, height, dark);
            Row(p.X0 + inset, p.Y1 - inset, p.X1 - inset, p.Y1 - inset, pitch, radius, height, dark);
            Row(p.X0 + inset, p.Y0 + inset, p.X0 + inset, p.Y1 - inset, pitch, radius, height, dark);
            Row(p.X1 - inset, p.Y0 + inset, p.X1 - inset, p.Y1 - inset, pitch, radius, height, dark);
        }

        private void Row(double xa, double ya, double xb, double yb, double pitch, double radius, double height, double dark)
        {
            double len = System.Math.Sqrt((xb - xa) * (xb - xa) + (yb - ya) * (yb - ya));
            if (!(len > pitch)) return;
            int n = (int)System.Math.Round(len / pitch);
            for (int i = 0; i <= n; i++) Rivet(xa + (xb - xa) * i / n, ya + (yb - ya) * i / n, radius, height, dark);
        }

        /// <summary>A rivet or screw head: raised (or sunk, for a negative height) with a shadow line round it.</summary>
        private void Rivet(double mx, double my, double radius, double height, double dark)
        {
            double rim = radius + 0.9 / _px;
            int c0 = (int)((mx - rim) * _px) - 1, c1 = (int)((mx + rim) * _px) + 1, r0 = (int)((my - rim) * _px) - 1, r1 = (int)((my + rim) * _px) + 1;
            for (int y = r0; y <= r1; y++)
                for (int x = c0; x <= c1; x++)
                {
                    double dx = (x + 0.5) / _px - mx, dy = (y + 0.5) / _px - my, d = System.Math.Sqrt(dx * dx + dy * dy);
                    if (d > rim) continue;
                    int i = Wrap(y) * _n + Wrap(x);
                    double q = d / radius;
                    if (q < 1) _h[i] += (float)(height * (1 - q * q));
                    _s[i] *= (float)(1 - dark * Step(0.35, 0.95, q) * (1 - Step(1, rim / radius, q)));
                    _d[i] = System.Math.Max(_d[i], 0.35f);
                }
        }

        private void Hatch(double mx, double my, double w, double h, float tone, bool plain)
        {
            double corner = 0.022, half = 0.0022, soft = 1.0 / _px;
            int c0 = (int)((mx - w / 2) * _px) - 2, c1 = (int)((mx + w / 2) * _px) + 2, r0 = (int)((my - h / 2) * _px) - 2, r1 = (int)((my + h / 2) * _px) + 2;
            for (int y = r0; y <= r1; y++)
                for (int x = c0; x <= c1; x++)
                {
                    // Signed distance to a rounded rectangle.
                    double qx = System.Math.Abs((x + 0.5) / _px - mx) - w / 2 + corner, qy = System.Math.Abs((y + 0.5) / _px - my) - h / 2 + corner;
                    double d = System.Math.Sqrt(System.Math.Max(qx, 0) * System.Math.Max(qx, 0) + System.Math.Max(qy, 0) * System.Math.Max(qy, 0)) + System.Math.Min(System.Math.Max(qx, qy), 0) - corner;
                    Seam(Wrap(y) * _n + Wrap(x), d, half, soft, tone);
                }
            if (plain) return;
            double e = 0.014;
            foreach (int sx in new[] { -1, 1 })
                foreach (int sy in new[] { -1, 1 }) Rivet(mx + sx * (w / 2 - e), my + sy * (h / 2 - e), 0.004, -0.0007, 0.4);
            for (int k = 1; k < (int)(w / 0.09); k++) foreach (int sy in new[] { -1, 1 }) Rivet(mx - w / 2 + w * k / (int)(w / 0.09), my + sy * (h / 2 - e), 0.004, -0.0007, 0.4);
        }

        private void Round(double mx, double my, double radius)
        {
            int c0 = (int)((mx - radius) * _px) - 3, c1 = (int)((mx + radius) * _px) + 3, r0 = (int)((my - radius) * _px) - 3, r1 = (int)((my + radius) * _px) + 3;
            for (int y = r0; y <= r1; y++)
                for (int x = c0; x <= c1; x++)
                {
                    double dx = (x + 0.5) / _px - mx, dy = (y + 0.5) / _px - my;
                    Seam(Wrap(y) * _n + Wrap(x), System.Math.Sqrt(dx * dx + dy * dy) - radius, 0.0022, 1.0 / _px, 0.97f);
                }
            for (int k = 0; k < 6; k++) Rivet(mx + (radius - 0.013) * System.Math.Cos(k * System.Math.PI / 3), my + (radius - 0.013) * System.Math.Sin(k * System.Math.PI / 3), 0.0036, -0.0007, 0.4);
        }

        private void Seam(int i, double d, double half, double soft, float inside)
        {
            if (d < 0) _s[i] *= inside;
            double k = 1 - Step(half - soft, half + soft, System.Math.Abs(d));
            if (k > 0) { _h[i] -= (float)(0.0013 * k); _s[i] *= (float)(1 - 0.5 * k); _g[i] *= (float)(1 - 0.4 * k); }
            if (d > 0 && d < 0.02) _d[i] = (float)System.Math.Max(_d[i], 0.6 * System.Math.Exp(-d / 0.008));
        }

        // ---------------------------------------------------------------- dirt, fading and streaks

        private const int NoiseN = 256;
        private static float[] MakeNoise(uint seed)
        {
            var r = new Rng(seed);
            var a = new float[NoiseN * NoiseN];
            for (int i = 0; i < a.Length; i++) a[i] = (float)r.Next();
            return a;
        }

        /// <summary>Smooth noise that repeats: x and y in noise cells, wrapping every <paramref name="wx"/> and <paramref name="wy"/> cells.</summary>
        private static float Noise(float[] a, double x, double y, int wx, int wy)
        {
            int x0 = (int)System.Math.Floor(x), y0 = (int)System.Math.Floor(y);
            float fx = (float)(x - x0), fy = (float)(y - y0);
            fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy);
            int xa = x0 % wx, xb = (x0 + 1) % wx, ya = (y0 % wy) % NoiseN * NoiseN, yb = ((y0 + 1) % wy) % NoiseN * NoiseN;
            xa %= NoiseN; xb %= NoiseN;
            float t = a[ya + xa] + (a[ya + xb] - a[ya + xa]) * fx, b = a[yb + xa] + (a[yb + xb] - a[yb + xa]) * fx;
            return t + (b - t) * fy;
        }

        private void Weather(string style, int wear)
        {
            var a = MakeNoise(0x9E37u); var b = MakeNoise(0x7F4Au);
            float seam = wear == 0 ? 0.05f : wear == 1 ? 0.2f : 0.42f, blotch = wear == 0 ? 0.012f : wear == 1 ? 0.05f : 0.11f, streak = wear == 0 ? 0f : wear == 1 ? 0.09f : 0.24f;
            if (style == Stealth) { seam *= 0.5f; streak *= 0.6f; }
            int n = _n;
            Parallel.For(0, n, y =>
            {
                double v = y / (double)n;
                for (int x = 0; x < n; x++)
                {
                    int i = y * n + x;
                    double u = x / (double)n;
                    float big = 0.6f * Noise(a, u * 7, v * 7, 7, 7) + 0.4f * Noise(b, u * 19, v * 19, 19, 19);
                    float fine = Noise(a, u * 90, v * 90, 90, 90);
                    // Streaks run back from the nose: fine across, long along.
                    float run = streak > 0 ? Noise(b, u * 5, v * 150, 5, 150) * Noise(a, u * 11 + 3, v * 61 + 7, 11, 61) : 0;
                    float dirt = seam * _d[i] * (0.45f + 0.9f * big) + streak * System.Math.Max(0, run - 0.28f) * 1.6f;
                    float fade = blotch * (big - 0.5f) + blotch * 0.35f * (fine - 0.5f);
                    _s[i] *= 1 + fade;
                    _g[i] *= 1 - 1.2f * dirt - 1.5f * System.Math.Abs(fade) + (wear == 0 ? 0 : 0.05f * (fine - 0.5f));
                    _d[i] = dirt < 0 ? 0 : dirt > 1 ? 1 : dirt;
                }
            });
        }

        private void Finish(string style, int wear)
        {
            int n = _n;
            Shade = new byte[n * n * 3]; Normal = new byte[n * n * 3]; Shine = new byte[n * n];
            float per = (float)(_px / 2);   // central difference: two pixels
            const float level = (float)Level, shine = (float)ShineLevel;
            Parallel.For(0, n, y =>
            {
                int up = (y + 1 == n ? 0 : y + 1) * n, down = (y == 0 ? n - 1 : y - 1) * n, row = y * n;
                for (int x = 0; x < n; x++)
                {
                    int i = row + x, l = row + (x == 0 ? n - 1 : x - 1), rr = row + (x + 1 == n ? 0 : x + 1);
                    float nx = (_h[l] - _h[rr]) * per, ny = (_h[down + x] - _h[up + x]) * per;
                    float inv = 1 / (float)System.Math.Sqrt(nx * nx + ny * ny + 1);
                    Normal[i * 3] = B(nx * inv * 0.5f + 0.5f); Normal[i * 3 + 1] = B(ny * inv * 0.5f + 0.5f); Normal[i * 3 + 2] = B(inv * 0.5f + 0.5f);
                    float s = _s[i] * level, d = _d[i];
                    // Dirt is a dark warm grey-brown.
                    Shade[i * 3] = B(s * (1 - 0.72f * d)); Shade[i * 3 + 1] = B(s * (1 - 0.77f * d)); Shade[i * 3 + 2] = B(s * (1 - 0.84f * d));
                    Shine[i] = B(_g[i] * shine);
                }
            });
        }

        private static byte B(float v) => v <= 0 ? (byte)0 : v >= 1 ? (byte)255 : (byte)(v * 255 + 0.5f);
    }
}
