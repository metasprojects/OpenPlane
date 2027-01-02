using System;
using System.Collections.Generic;

namespace OpenPlane.Core.Preview
{
    /// <summary>
    /// A JPEG at an eighth of its size: one pixel for each 8 x 8 block, its average colour, which the file keeps as a number of
    /// its own. Enough for a plane's little picture, and it needs nothing but the file's bytes. Baseline and progressive.
    /// </summary>
    internal static class JpegSmall
    {
        private sealed class Part
        {
            public int Id, H, V, Table, Wide, High, Across, Last, Dc, Ac;
            public int[] Value = new int[0];
        }

        private sealed class Codes
        {
            public readonly int[] First = new int[18], From = new int[18], Count = new int[18];
            public byte[] Symbols = new byte[0];
        }

        private sealed class Bits
        {
            private readonly byte[] _b; private int _held, _bits;
            public int At;
            public Bits(byte[] b, int at) { _b = b; At = at; }

            public int One()
            {
                if (_bits == 0)
                {
                    int next = At < _b.Length ? _b[At] : 0xFF;
                    if (next == 0xFF)
                    {
                        if (At + 1 < _b.Length && _b[At + 1] == 0) At += 2;
                        else next = 0;      // (a marker: the scan's bits are over)
                    }
                    else At++;
                    _held = next; _bits = 8;
                }
                return _held >> --_bits & 1;
            }

            public int Take(int n) { int v = 0; while (n-- > 0) v = v << 1 | One(); return v; }
            public int Signed(int n) { if (n == 0) return 0; int v = Take(n); return v < 1 << (n - 1) ? v - (1 << n) + 1 : v; }

            public int Symbol(Codes c)
            {
                int code = 0;
                for (int l = 1; l <= 16; l++)
                {
                    code = code << 1 | One();
                    if (code - c.First[l] < c.Count[l]) return c.Symbols[c.From[l] + code - c.First[l]];
                }
                throw new FormatException();
            }

            /// <summary>On to just after the next restart marker.</summary>
            public void Restart()
            {
                _bits = 0;
                while (At + 1 < _b.Length && !(_b[At] == 0xFF && _b[At + 1] >= 0xD0 && _b[At + 1] <= 0xD7)) { if (_b[At] == 0xFF && _b[At + 1] >= 0xC0 && _b[At + 1] != 0xFF) return; At++; }
                At += 2;
            }
        }

        /// <summary>RGBA, rows from the top; null for a file that can't be read.</summary>
        public static byte[]? Decode(byte[] b, out int width, out int height)
        {
            width = height = 0;
            try { return Read(b, out width, out height); }
            catch (Exception e) when (e is IndexOutOfRangeException || e is FormatException || e is NullReferenceException || e is OverflowException || e is ArgumentException) { return null; }
        }

        private static byte[]? Read(byte[] b, out int width, out int height)
        {
            width = height = 0;
            if (b.Length < 4 || b[0] != 0xFF || b[1] != 0xD8) return null;
            var parts = new List<Part>(); var level = new int[4]; var dc = new Codes[4]; var ac = new Codes[4];
            int W = 0, H = 0, most = 1, tall = 1, every = 0; bool progressive = false, plain = false, any = false;
            for (int at = 2; at + 3 < b.Length;)
            {
                if (b[at] != 0xFF) { at++; continue; }
                int marker = b[at + 1];
                if (marker == 0xFF) { at++; continue; }
                if (marker == 0xD9) break;
                if (marker == 0 || marker == 1 || marker >= 0xD0 && marker <= 0xD8) { at += 2; continue; }
                int end = at + 2 + (b[at + 2] << 8 | b[at + 3]), i = at + 4;
                if (end > b.Length) break;
                if (marker == 0xDB)
                    while (i < end) { int k = b[i++]; bool wide = k >> 4 != 0; level[k & 3] = wide ? b[i] << 8 | b[i + 1] : b[i]; i += wide ? 128 : 64; }
                else if (marker == 0xC4)
                    while (i < end)
                    {
                        int k = b[i++]; var c = new Codes(); int code = 0, sum = 0;
                        for (int l = 1; l <= 16; l++) { c.Count[l] = b[i++]; c.First[l] = code; c.From[l] = sum; code = code + c.Count[l] << 1; sum += c.Count[l]; }
                        c.Symbols = new byte[sum]; Array.Copy(b, i, c.Symbols, 0, sum); i += sum;
                        (k >> 4 == 0 ? dc : ac)[k & 3] = c;
                    }
                else if (marker == 0xDD) every = b[i] << 8 | b[i + 1];
                else if (marker == 0xEE && end - i >= 12 && b[i] == 'A' && b[i + 1] == 'd') plain = b[i + 11] == 0;   // (its colours are RGB as they are)
                else if (marker == 0xC0 || marker == 0xC1 || marker == 0xC2)
                {
                    progressive = marker == 0xC2;
                    if (b[i] != 8 || parts.Count > 0) return null;
                    H = b[i + 1] << 8 | b[i + 2]; W = b[i + 3] << 8 | b[i + 4];
                    int n = b[i + 5]; i += 6;
                    if (W == 0 || H == 0 || (n != 1 && n != 3) || (long)W * H > 1L << 28) return null;
                    for (int k = 0; k < n; k++, i += 3) parts.Add(new Part { Id = b[i], H = b[i + 1] >> 4, V = b[i + 1] & 15, Table = b[i + 2] & 3 });
                    foreach (var p in parts) { if (p.H < 1 || p.V < 1 || p.H > 4 || p.V > 4) return null; most = System.Math.Max(most, p.H); tall = System.Math.Max(tall, p.V); }
                    int mw = (W + 8 * most - 1) / (8 * most), mh = (H + 8 * tall - 1) / (8 * tall);
                    foreach (var p in parts)
                    {
                        p.Across = mw * p.H; p.Value = new int[p.Across * mh * p.V];
                        p.Wide = ((W * p.H + most - 1) / most + 7) / 8; p.High = ((H * p.V + tall - 1) / tall + 7) / 8;
                    }
                }
                else if (marker >= 0xC3 && marker <= 0xCF && marker != 0xC8 && marker != 0xCC) return null;   // (kinds nobody uses)
                else if (marker == 0xDA)
                {
                    int n = b[i++]; var scan = new List<Part>();
                    for (int k = 0; k < n; k++, i += 2) { var p = parts.Find(x => x.Id == b[i]) ?? throw new FormatException(); p.Dc = b[i + 1] >> 4 & 3; p.Ac = b[i + 1] & 3; scan.Add(p); }
                    int from = b[i], high = b[i + 2] >> 4, low = b[i + 2] & 15;
                    at = end;
                    if (progressive && from > 0) continue;   // (finer detail than wanted; the walk goes on to the next marker)
                    var bits = new Bits(b, end);
                    foreach (var p in scan) p.Last = 0;
                    void Block(Part p, int x, int y)
                    {
                        int to = y * p.Across + x;
                        if (progressive && high > 0) { if (bits.One() == 1) p.Value[to] |= 1 << low; return; }
                        p.Last += bits.Signed(bits.Symbol(dc[p.Dc]) & 15);
                        p.Value[to] = p.Last * (1 << low);
                        if (progressive) return;
                        for (int k = 1; k < 64; k++)
                        {
                            int s = bits.Symbol(ac[p.Ac]), run = s >> 4, size = s & 15;
                            if (size == 0) { if (run < 15) break; k += 15; continue; }
                            k += run; bits.Take(size);
                        }
                    }
                    bool one = scan.Count == 1;
                    int wide = one ? scan[0].Wide : (W + 8 * most - 1) / (8 * most), rows = one ? scan[0].High : (H + 8 * tall - 1) / (8 * tall);
                    for (int m = 0; m < wide * rows; m++)
                    {
                        if (every > 0 && m > 0 && m % every == 0) { bits.Restart(); foreach (var p in scan) p.Last = 0; }
                        int x = m % wide, y = m / wide;
                        if (one) Block(scan[0], x, y);
                        else foreach (var p in scan) for (int v = 0; v < p.V; v++) for (int h = 0; h < p.H; h++) Block(p, x * p.H + h, y * p.V + v);
                    }
                    any = true; at = bits.At;
                    continue;
                }
                at = end;
            }
            if (!any) return null;
            width = (W + 7) / 8; height = (H + 7) / 8;
            var px = new byte[width * height * 4];
            byte Byte(double v) => (byte)System.Math.Max(0, System.Math.Min(255, System.Math.Round(v)));
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    double Of(int k) { var p = parts[k]; return p.Value[System.Math.Min(p.High - 1, y * p.V / tall) * p.Across + System.Math.Min(p.Wide - 1, x * p.H / most)] * level[p.Table] / 8.0 + 128; }
                    double l = Of(0), r = l, g = l, bl = l;
                    if (parts.Count == 3)
                    {
                        double u = Of(1), v = Of(2);
                        if (plain) { g = u; bl = v; }
                        else { u -= 128; v -= 128; r = l + 1.402 * v; g = l - 0.344136 * u - 0.714136 * v; bl = l + 1.772 * u; }
                    }
                    int at = (y * width + x) * 4;
                    px[at] = Byte(r); px[at + 1] = Byte(g); px[at + 2] = Byte(bl); px[at + 3] = 255;
                }
            return px;
        }
    }
}
