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
