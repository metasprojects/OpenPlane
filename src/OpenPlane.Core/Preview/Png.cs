using System;
using System.IO;
using System.IO.Compression;

namespace OpenPlane.Core.Preview
{
    /// <summary>Writes PNG pictures with no outside libraries.</summary>
    public static class Png
    {
        /// <summary>A PNG from pixels (r, g, b, a; rows from the top).</summary>
        public static byte[] Encode(int w, int h, byte[] px, CompressionLevel level = CompressionLevel.Optimal)
        {
            int row = w * 4;
            var raw = new byte[(row + 1) * h];
            for (int y = 0; y < h; y++)
            {
                raw[y * (row + 1)] = 0; // filter: none
                Buffer.BlockCopy(px, y * row, raw, y * (row + 1) + 1, row);
            }
            byte[] deflated;
            using (var ms = new MemoryStream())
            {
                using (var ds = new DeflateStream(ms, level, leaveOpen: true)) ds.Write(raw, 0, raw.Length);
                deflated = ms.ToArray();
            }
            uint adler = Adler32(raw);
            var zlib = new byte[deflated.Length + 6];
            zlib[0] = 0x78; zlib[1] = 0x9C;
            Buffer.BlockCopy(deflated, 0, zlib, 2, deflated.Length);
            zlib[zlib.Length - 4] = (byte)(adler >> 24); zlib[zlib.Length - 3] = (byte)(adler >> 16);
            zlib[zlib.Length - 2] = (byte)(adler >> 8); zlib[zlib.Length - 1] = (byte)adler;

            using (var png = new MemoryStream())
            {
                png.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, 0, 8);
                var ihdr = new byte[13];
                WriteBE(ihdr, 0, (uint)w); WriteBE(ihdr, 4, (uint)h);
                ihdr[8] = 8; ihdr[9] = 6; ihdr[10] = 0; ihdr[11] = 0; ihdr[12] = 0; // 8-bit RGBA
                Chunk(png, "IHDR", ihdr);
                Chunk(png, "IDAT", zlib);
                Chunk(png, "IEND", new byte[0]);
                return png.ToArray();
            }
        }

        /// <summary>
        /// A PNG's pixels (r, g, b, a; rows from the top), or null when it isn't a plain 8-bit picture of at most
        /// <paramref name="maxSide"/> pixels a side. Damaged files throw InvalidDataException.
        /// </summary>
        public static byte[]? Decode(byte[] png, int maxSide, out int w, out int h)
        {
            w = h = 0;
            if (png.Length < 33 || png[0] != 137 || png[1] != 80 || png[2] != 78 || png[3] != 71) return null;
            uint BE(int o) => ((uint)png[o] << 24) | ((uint)png[o + 1] << 16) | ((uint)png[o + 2] << 8) | png[o + 3];
            int kind = 0; byte[]? palette = null, clear = null;
            using (var idat = new MemoryStream())
            {
                for (int at = 8; at + 12 <= png.Length;)
                {
                    long len = BE(at); string type = System.Text.Encoding.ASCII.GetString(png, at + 4, 4);
                    if (at + 12 + len > png.Length) break;
                    if (type == "IHDR")
                    {
                        uint ww = BE(at + 8), hh = BE(at + 12); kind = png[at + 17];
                        if (len < 13 || ww < 1 || hh < 1 || ww > maxSide || hh > maxSide || png[at + 16] != 8 || png[at + 20] != 0) return null;
                        w = (int)ww; h = (int)hh;
                    }
                    else if (type == "PLTE") { palette = new byte[len]; Buffer.BlockCopy(png, at + 8, palette, 0, (int)len); }
                    else if (type == "tRNS") { clear = new byte[len]; Buffer.BlockCopy(png, at + 8, clear, 0, (int)len); }
                    else if (type == "IDAT") idat.Write(png, at + 8, (int)len);
                    else if (type == "IEND") break;
                    at += 12 + (int)len;
                }
                int step = kind == 6 ? 4 : kind == 2 ? 3 : kind == 4 ? 2 : kind == 0 || kind == 3 ? 1 : 0;
                if (w == 0 || step == 0 || idat.Length < 3 || (kind == 3 && palette == null)) return null;
                idat.Position = 2;      // past zlib's own header
                var px = new byte[w * h * 4];
                var row = new byte[w * step]; var prev = new byte[w * step];
                using (var ds = new DeflateStream(idat, CompressionMode.Decompress))
                    for (int y = 0; y < h; y++)
                    {
                        int filter = ds.ReadByte();
                        for (int got = 0; got < row.Length;)
                        {
                            int n = ds.Read(row, got, row.Length - got);
                            if (n <= 0) throw new InvalidDataException("The picture is cut short.");
                            got += n;
                        }
                        if (filter < 0 || filter > 4) throw new InvalidDataException("The picture is damaged.");
                        if (filter == 1) for (int i = step; i < row.Length; i++) row[i] += row[i - step];
                        else if (filter == 2) for (int i = 0; i < row.Length; i++) row[i] += prev[i];
                        else if (filter != 0)
                            for (int i = 0; i < row.Length; i++)
                            {
                                int a = i >= step ? row[i - step] : 0, b = prev[i], c = i >= step ? prev[i - step] : 0, add;
                                if (filter == 3) add = (a + b) / 2;
                                else { int p = a + b - c, pa = System.Math.Abs(p - a), pb = System.Math.Abs(p - b), pc = System.Math.Abs(p - c); add = pa <= pb && pa <= pc ? a : pb <= pc ? b : c; }
                                row[i] = (byte)(row[i] + add);
                            }
                        int o = y * w * 4;
                        if (step == 4) Buffer.BlockCopy(row, 0, px, o, row.Length);
                        else
                            for (int x = 0; x < w; x++, o += 4)
                            {
                                if (kind == 3)
                                {
                                    int e = row[x] * 3; if (e + 2 >= palette!.Length) continue;
                                    px[o] = palette[e]; px[o + 1] = palette[e + 1]; px[o + 2] = palette[e + 2]; px[o + 3] = clear != null && row[x] < clear.Length ? clear[row[x]] : (byte)255;
                                }
                                else if (kind == 2) { px[o] = row[x * 3]; px[o + 1] = row[x * 3 + 1]; px[o + 2] = row[x * 3 + 2]; px[o + 3] = 255; }
                                else { px[o] = px[o + 1] = px[o + 2] = row[x * step]; px[o + 3] = kind == 4 ? row[x * 2 + 1] : (byte)255; }
                            }
                        var t = prev; prev = row; row = t;
                    }
                return px;
            }
        }

        private static void Chunk(Stream s, string type, byte[] data)
        {
            var len = new byte[4]; WriteBE(len, 0, (uint)data.Length); s.Write(len, 0, 4);
            var t = System.Text.Encoding.ASCII.GetBytes(type); s.Write(t, 0, 4);
            s.Write(data, 0, data.Length);
            uint crc = Crc32(t, 0xFFFFFFFFu); crc = Crc32(data, crc) ^ 0xFFFFFFFFu;
            var c = new byte[4]; WriteBE(c, 0, crc); s.Write(c, 0, 4);
        }

        private static void WriteBE(byte[] b, int o, uint v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }

        // Built once, before first use, by the runtime (thread-safe). A lazily filled table let a second thread read
        // it half-built, which wrote wrong checksums and made browsers refuse the picture.
        private static readonly uint[] CrcTable = MakeCrcTable();

        private static uint[] MakeCrcTable()
        {
            var table = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                uint c = n;
                for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                table[n] = c;
            }
            return table;
        }

        private static uint Crc32(byte[] data, uint crc)
        {
            foreach (var b in data) crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
            return crc;
        }

        private static uint Adler32(byte[] data)
        {
            uint a = 1, b = 0;
            foreach (var d in data) { a = (a + d) % 65521; b = (b + a) % 65521; }
            return (b << 16) | a;
        }
    }
}
