using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace OpenPlane.Core.Builder.Models
{
    /// <summary>One entry of an .fbx file: a name, its values, and the entries inside it.</summary>
    internal sealed class FbxRecord
    {
        public string Name = "";
        public readonly List<object> Values = new List<object>();
        public readonly List<FbxRecord> Inside = new List<FbxRecord>();

        public FbxRecord? this[string name] { get { foreach (var r in Inside) if (r.Name == name) return r; return null; } }
        public IEnumerable<FbxRecord> All(string name) => Inside.Where(r => r.Name == name);

        public string Text(int i) => i < Values.Count && Values[i] is string s ? s : "";
        public long Whole(int i) => i >= Values.Count ? 0 : Values[i] switch { long l => l, double d when d > -9e18 && d < 9e18 => (long)d, _ => 0 };
        public double Number(int i) => i >= Values.Count ? 0 : Values[i] switch { double d => d, long l => l, _ => 0 };
        /// <summary>The numbers of this entry: one list, or one after the other.</summary>
        public double[] Numbers() => Values.Count == 1 && Values[0] is double[] a ? a : Values.Where(v => v is double || v is long).Select(v => v is double d ? d : (long)v).ToArray();
    }

    /// <summary>Reads the bones of an .fbx file, binary (version 7) or text, without knowing what they mean.</summary>
    internal static class FbxFile
    {
        private const string Mark = "Kaydara FBX Binary  ";
        private const int Deepest = 64;
        private const long MostNumbers = 60_000_000;

        public static bool Is(byte[] d)
        {
            if (Starts(d, Mark)) return true;
            var head = Encoding.ASCII.GetString(d, 0, System.Math.Min(d.Length, 2048));
            return head.Contains("FBXHeaderExtension") || head.TrimStart().StartsWith("; FBX ", StringComparison.Ordinal);
        }

        private static bool Starts(byte[] d, string s) { if (d.Length < s.Length) return false; for (int i = 0; i < s.Length; i++) if (d[i] != s[i]) return false; return true; }
        internal static MeshOpException Damaged() => new MeshOpException("This .fbx file is damaged or cut off. Export it again.");

        public static (FbxRecord root, int version) Read(byte[] d)
        {
            var root = new FbxRecord(); int version;
            if (Starts(d, Mark))
            {
                if (d.Length < 40) throw Damaged();
                version = BitConverter.ToInt32(d, 23);
                if (version < 7000) throw Old(version);
                long numbers = 0; int at = 27;
                while (at < d.Length - 13) { var r = Binary(d, ref at, version >= 7500, 0, ref numbers); if (r == null) break; root.Inside.Add(r); }
            }
            else
            {
                new TextReader(d).Into(root, 0);
                version = (int)(root["FBXHeaderExtension"]?["FBXVersion"]?.Whole(0) ?? 0);
                if (version < 7000) throw version > 0 ? Old(version) : Damaged();
            }
            return (root, version);
        }

        private static MeshOpException Old(int version) => new MeshOpException($"This .fbx file is in an old form (version {version / 1000.0:0.0}). Export it again as \"FBX 2011\" or newer, or as .glb.");

        // ------------------------------------------------------------ binary

        private static FbxRecord? Binary(byte[] d, ref int at, bool wide, int depth, ref long numbers)
        {
            int start = at, head = wide ? 25 : 13; if (depth > Deepest || at + head > d.Length) throw Damaged();
            long end = wide ? BitConverter.ToInt64(d, at) : BitConverter.ToUInt32(d, at), count = wide ? BitConverter.ToInt64(d, at + 8) : BitConverter.ToUInt32(d, at + 4); int name = d[at + head - 1];
            at += head;
            if (end == 0) return null;
            if (end <= start || end > d.Length || count < 0 || count > 10_000_000 || at + name > end) throw Damaged();
            var r = new FbxRecord { Name = Encoding.ASCII.GetString(d, at, name) }; at += name;
            void Need(long n) { if (n < 0 || n > end) throw Damaged(); }
            for (long i = 0; i < count; i++)
            {
                Need(at + 1L); char kind = (char)d[at++];
                switch (kind)
                {
                    case 'Y': Need(at + 2L); r.Values.Add((long)BitConverter.ToInt16(d, at)); at += 2; break;
                    case 'C': case 'B': Need(at + 1L); r.Values.Add((long)d[at]); at += 1; break;
                    case 'I': Need(at + 4L); r.Values.Add((long)BitConverter.ToInt32(d, at)); at += 4; break;
                    case 'F': Need(at + 4L); r.Values.Add((double)BitConverter.ToSingle(d, at)); at += 4; break;
                    case 'D': Need(at + 8L); r.Values.Add(BitConverter.ToDouble(d, at)); at += 8; break;
                    case 'L': Need(at + 8L); r.Values.Add(BitConverter.ToInt64(d, at)); at += 8; break;
                    case 'S': case 'R':
                    {
                        Need(at + 4L); long n = BitConverter.ToUInt32(d, at); at += 4; Need(at + n);
                        if (kind == 'S') r.Values.Add(Encoding.UTF8.GetString(d, at, (int)n)); else { var raw = new byte[n]; Buffer.BlockCopy(d, at, raw, 0, (int)n); r.Values.Add(raw); }
                        at += (int)n; break;
                    }
                    case 'f': case 'd': case 'l': case 'i': case 'b': case 'c':
                    {
                        Need(at + 12L); long n = BitConverter.ToUInt32(d, at), packed = BitConverter.ToUInt32(d, at + 4), bytes = BitConverter.ToUInt32(d, at + 8); at += 12;
                        int each = kind == 'd' || kind == 'l' ? 8 : kind == 'b' || kind == 'c' ? 1 : 4; if ((numbers += n) > MostNumbers) throw new MeshOpException("This .fbx file holds more than OpenPlane can take. Reduce the model in the program it was made in.");
                        long stored = packed == 1 ? bytes : n * each; Need(at + stored);
                        if (kind == 'l') r.Values.Add(Longs(Raw(d, at, (int)stored, packed == 1, n * 8), n)); else r.Values.Add(Doubles(Raw(d, at, (int)stored, packed == 1, n * each), kind, n));
                        at += (int)stored; break;
                    }
                    default: throw Damaged();
                }
            }
            while (at < end) { var k = Binary(d, ref at, wide, depth + 1, ref numbers); if (k == null) break; r.Inside.Add(k); }
            at = (int)end;
            return r;
        }

        private static byte[] Raw(byte[] d, int at, int stored, bool packed, long full)
        {
            var into = new byte[full];
            if (!packed) { Buffer.BlockCopy(d, at, into, 0, (int)full); return into; }
            if (stored < 6) { if (full == 0) return into; throw Damaged(); }
            try
            {
                using var z = new DeflateStream(new MemoryStream(d, at + 2, stored - 2, false), CompressionMode.Decompress); int got = 0;
                for (int n; got < full && (n = z.Read(into, got, (int)full - got)) > 0;) got += n;
                if (got < full) throw Damaged();
            }
            catch (InvalidDataException) { throw Damaged(); }
            return into;
        }

        private static double[] Doubles(byte[] b, char kind, long n)
        {
            var r = new double[n];
            for (int i = 0; i < n; i++) r[i] = kind == 'd' ? BitConverter.ToDouble(b, i * 8) : kind == 'f' ? BitConverter.ToSingle(b, i * 4) : kind == 'i' ? BitConverter.ToInt32(b, i * 4) : b[i];
            return r;
        }

        // (Times need all their digits, so they stay whole numbers.)
        private static long[] Longs(byte[] b, long n) { var r = new long[n]; Buffer.BlockCopy(b, 0, r, 0, (int)n * 8); return r; }

        // ------------------------------------------------------------ text

        private sealed class TextReader
        {
            private readonly byte[] _d; private int _at; private long _numbers;
            public TextReader(byte[] d) { _d = d; }

            private void Gap(bool lines)
            {
                while (_at < _d.Length)
                {
                    byte c = _d[_at];
                    if (c == ';') { while (_at < _d.Length && _d[_at] != '\n') _at++; }
                    else if (c == ' ' || c == '\t' || c == '\r' || (lines && c == '\n')) _at++;
                    else break;
                }
            }
            private string Word() { int from = _at; while (_at < _d.Length && _d[_at] > ' ' && _d[_at] != ',' && _d[_at] != ':' && _d[_at] != '{' && _d[_at] != '}') _at++; return Encoding.ASCII.GetString(_d, from, _at - from); }

            public void Into(FbxRecord parent, int depth)
            {
                if (depth > Deepest) throw Damaged();
                for (; ; )
                {
                    Gap(true);
                    if (_at >= _d.Length) { if (depth > 0) throw Damaged(); return; }
                    if (_d[_at] == '}') { _at++; if (depth == 0) throw Damaged(); return; }
                    var r = new FbxRecord { Name = Word() }; Gap(false);
                    if (r.Name.Length == 0 || _at >= _d.Length || _d[_at] != ':') throw Damaged();
                    _at++; Gap(false);
                    bool list = false;
                    while (_at < _d.Length && _d[_at] != '\n' && _d[_at] != '{' && _d[_at] != '}')
                    {
                        if (_d[_at] == ',') { _at++; Gap(true); continue; }
                        if (_d[_at] == '*') { _at++; Word(); list = true; Gap(false); continue; }
                        if (_d[_at] == '"')
                        {
                            int from = ++_at; while (_at < _d.Length && _d[_at] != '"') _at++; if (_at >= _d.Length) throw Damaged();
                            r.Values.Add(Encoding.UTF8.GetString(_d, from, _at - from).Replace("&quot;", "\"").Replace("&cr;", "\r").Replace("&lf;", "\n")); _at++;
                        }
                        else
                        {
                            var w = Word(); if (w.Length == 0) throw Damaged();
                            if (long.TryParse(w, NumberStyles.Integer, CultureInfo.InvariantCulture, out long l)) r.Values.Add(l);
                            else if (double.TryParse(w, NumberStyles.Float, CultureInfo.InvariantCulture, out double x)) r.Values.Add(x);
                            else r.Values.Add(w);
                        }
                        Gap(false);
                    }
                    if (_at < _d.Length && _d[_at] == '{') { _at++; if (list) r.Values.Add(List()); else Into(r, depth + 1); }
                    parent.Inside.Add(r);
                }
            }

            /// <summary>"a: 1,2,3 }": the numbers of a list, whole ones as whole numbers when all of them are.</summary>
            private object List()
            {
                Gap(true); if (_at < _d.Length && _d[_at] == 'a') { _at++; Gap(true); if (_at < _d.Length && _d[_at] == ':') _at++; }
                var doubles = new List<double>(); var longs = new List<long>(); bool whole = true;
                for (; ; )
                {
                    Gap(true); if (_at >= _d.Length) throw Damaged();
                    if (_d[_at] == ',') { _at++; continue; }
                    if (_d[_at] == '}') { _at++; break; }
                    var w = Word(); if (w.Length == 0 || ++_numbers > MostNumbers) throw Damaged();
                    if (whole && long.TryParse(w, NumberStyles.Integer, CultureInfo.InvariantCulture, out long l)) longs.Add(l); else whole = false;
                    if (!double.TryParse(w, NumberStyles.Float, CultureInfo.InvariantCulture, out double x)) throw Damaged(); doubles.Add(x);
                }
                // (Only times are bigger than a double holds exactly.)
                return whole && longs.Any(l => l > 1L << 50 || l < -(1L << 50)) ? longs.ToArray() : (object)doubles.ToArray();
            }
        }
    }
}
