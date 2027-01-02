using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using OpenPlane.Core.Math;

namespace OpenPlane.Core.Builder.Models
{
    /// <summary>Something wrong with a model, in plain words.</summary>
    public sealed class ModelFault
    {
        /// <summary>holes, openings, flipped, doubled, scraps, size, standing or sideways.</summary>
        public string Kind { get; set; } = "";
        /// <summary>The parts it is in.</summary>
        public List<int> Nodes { get; set; } = new List<int>();
        public int Count { get; set; }
        public string Text { get; set; } = "";
        /// <summary>True when <see cref="ModelCheck.Fix"/> mends it.</summary>
        public bool CanFix { get; set; }
        /// <summary>For size the units, for standing the axis that is up and for sideways the nose direction that would be right.</summary>
        public string? Suggest { get; set; }
    }

    /// <summary>Finds what is wrong with a model from another program and mends a copy of it.</summary>
    public static class ModelCheck
    {
        /// <summary>An opening with more corners than this stays open: a jet pipe or an intake is meant to be.</summary>
        public const int BiggestHole = 64;

        private static readonly string[] Mendable = { "holes", "flipped", "doubled", "scraps" };

        public static List<ModelFault> Look(ModelScene s, ImportOptions o)
        {
            var found = new Dictionary<string, ModelFault>();
            void Add(string kind, int node, int count)
            {
                if (count == 0) return;
                if (!found.TryGetValue(kind, out var f)) found[kind] = f = new ModelFault { Kind = kind, CanFix = Mendable.Contains(kind) };
                f.Count += count;
                f.Nodes.Add(node);
            }
            var known = Search(s);
            for (int n = 0; n < s.Nodes.Count; n++)
            {
                var mesh = s.Nodes[n].Mesh;
                if (mesh == null) continue;
                var f = known[mesh];
                Add("holes", n, f.Holes.Count);
                Add("openings", n, f.Openings);
                Add("flipped", n, f.Flipped.Count);
                Add("doubled", n, f.Doubled.Count);
                Add("scraps", n, f.Scraps.Count);
            }
            string One(int c, string one, string many) => c == 1 ? "1 " + one : $"{c:N0} {many}";
            foreach (var f in found.Values)
            {
                var where = f.Nodes.Count == 1 ? $" in \"{s.Nodes[f.Nodes[0]].Name}\"" : $" in {f.Nodes.Count:N0} parts";
                f.Text = f.Kind switch
                {
                    "holes" => One(f.Count, "hole", "holes") + where + ".",
                    "openings" => One(f.Count, "large opening", "large openings") + where + " (like a jet pipe). They stay open.",
                    "flipped" => One(f.Count, "face points inward", "faces point inward") + where + ", so you'd look right through " + (f.Count == 1 ? "it." : "them."),
                    "doubled" => One(f.Count, "face is there twice", "faces are there twice") + where + ", which flickers.",
                    _ => One(f.Count, "stray bit", "stray bits") + where + ", too small to see.",
                };
                if (f.Kind == "openings" && f.Count == 1) f.Text = f.Text.Replace("They stay", "It stays");
            }
            var list = found.Values.OrderBy(f => Array.IndexOf(new[] { "flipped", "holes", "doubled", "scraps", "openings" }, f.Kind)).ToList();

            var axes = ModelAxes.For(s, o);
            double metres = axes.Longest * axes.Scale;
            bool guessed = o.UnitMetres <= 0 && axes.Scale < 1 && System.Math.Abs(axes.Scale - s.UnitMetres) > 1e-12;
            if (guessed || metres > 60 || (metres > 0 && metres < 2))
            {
                var units = axes.Scale == 1 || o.UnitMetres > 0 ? null : axes.Scale == 0.01 ? "cm" : System.Math.Abs(axes.Scale - 0.001) < 1e-9 ? "mm" : null;
                list.Insert(0, new ModelFault
                {
                    Kind = "size", Count = 1, Suggest = units,
                    Text = guessed
                        ? $"The file says it is {axes.Longest * (s.UnitMetres > 0 ? s.UnitMetres : 1):N0} m long. " + (units == null ? $"It comes in {metres:0.#} m long." : $"It looks like {(units == "cm" ? "centimetres" : "millimetres")}, so it comes in {metres:0.#} m long.")
                        : metres > 60 ? $"It is {metres:N0} m long. If that's wrong, pick other units." : $"It is only {metres:0.##} m long. If it's a whole plane, pick other units.",
                });
            }
            if (axes.LooksUp != null && metres >= 4)
                list.Insert(0, new ModelFault { Kind = "standing", Count = 1, Suggest = axes.LooksUp, Text = $"It looks like it stands on its tail or lies on its side: up seems to be {axes.LooksUp.ToUpperInvariant()} in this file." });
            else if (axes.Looks != null && axes.Looks[1] != axes.Forward[1])
                list.Insert(0, new ModelFault { Kind = "sideways", Count = 1, Suggest = axes.Looks, Text = "It looks like it comes in sideways." });
            return list;
        }

        /// <summary>What is wrong with each mesh (the same one may hang in many places), several at a time.</summary>
        private static ConcurrentDictionary<ModelMesh, Findings> Search(ModelScene s)
        {
            var known = new ConcurrentDictionary<ModelMesh, Findings>();
            Parallel.ForEach(s.Nodes.Select(n => n.Mesh).OfType<ModelMesh>().Distinct().OrderByDescending(m => m.Faces.Count), m => known[m] = new Findings(m));
            return known;
        }

        /// <summary>A mended copy; the model itself stays as it was. Kinds that aren't mendable are left alone.</summary>
        public static ModelScene Fix(ModelScene s, IReadOnlyCollection<string> kinds)
        {
            var copy = new ModelScene { ZUp = s.ZUp, Forward = s.Forward };
            copy.Materials.AddRange(s.Materials);
            copy.Images.AddRange(s.Images);
            copy.Clips.AddRange(s.Clips);
            copy.Notes.AddRange(s.Notes);
            var known = Search(s); var mended = new Dictionary<ModelMesh, ModelMesh>();
            foreach (var n in s.Nodes)
            {
                ModelMesh? mesh = null;
                if (n.Mesh != null && !mended.TryGetValue(n.Mesh, out mesh)) mended[n.Mesh] = mesh = Mend(n.Mesh, known[n.Mesh], kinds);
                copy.Nodes.Add(new ModelNode { Name = n.Name, Parent = n.Parent, Local = (double[])n.Local.Clone(), Mesh = mesh });
            }
            return copy;
        }

        private static ModelMesh Mend(ModelMesh m, Findings f, IReadOnlyCollection<string> kinds)
        {
            var gone = new HashSet<int>();
            if (kinds.Contains("doubled")) gone.UnionWith(f.Doubled);
            if (kinds.Contains("scraps")) foreach (var piece in f.Scraps) gone.UnionWith(piece);
            var turned = kinds.Contains("flipped") ? new HashSet<int>(f.Flipped) : new HashSet<int>();
            var mended = new ModelMesh { Points = m.Points };
            for (int i = 0; i < m.Faces.Count; i++)
            {
                if (gone.Contains(i)) continue;
                var face = (int[])m.Faces[i].Clone();
                var uvs = m.FaceUvs?[i]?.ToArray();
                if (turned.Contains(i)) { Array.Reverse(face); if (uvs != null) Array.Reverse(uvs); }
                mended.AddFace(face, uvs, m.FaceMaterials[i]);
            }
            if (kinds.Contains("holes"))
                foreach (var (loop, beside) in f.Holes)
                {
                    // The lid faces the way its neighbour does once the neighbour is mended.
                    bool turn = f.Turned(beside) && !turned.Contains(beside);
                    foreach (var t in Lid(m.Points, loop)) mended.AddFace(turn ? new[] { t[2], t[1], t[0] } : t, null, m.FaceMaterials[beside]);
                }
            return mended;
        }

        /// <summary>A flat-ish loop cut into triangles, corner by corner.</summary>
        internal static List<int[]> Lid(IReadOnlyList<Vec3> pts, IReadOnlyList<int> loop)
        {
            var normal = AreaOf(pts, loop).Normalized;
            var across = System.Math.Abs(normal.Y) < 0.9 ? Vec3.Cross(Vec3.Up, normal).Normalized : Vec3.Cross(Vec3.Right, normal).Normalized;
            var other = Vec3.Cross(normal, across);
            var flat = loop.Select(i => (x: Vec3.Dot(pts[i], across), y: Vec3.Dot(pts[i], other))).ToArray();
            double Turn((double x, double y) a, (double x, double y) b, (double x, double y) c) => (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
            var left = Enumerable.Range(0, loop.Count).ToList();
            var tris = new List<int[]>();
            while (left.Count > 3)
            {
                int ear = -1;
                double best = 0;
                for (int k = 0; k < left.Count; k++)
                {
                    int a = left[(k + left.Count - 1) % left.Count], b = left[k], c = left[(k + 1) % left.Count];
                    double area = Turn(flat[a], flat[b], flat[c]);
                    if (area <= 0) continue;
                    bool free = left.All(p => p == a || p == b || p == c || Turn(flat[a], flat[b], flat[p]) < 0 || Turn(flat[b], flat[c], flat[p]) < 0 || Turn(flat[c], flat[a], flat[p]) < 0);
                    if (!free) continue;
                    // The roundest ear first, so no slivers.
                    double dx = flat[c].x - flat[a].x, dy = flat[c].y - flat[a].y, round = area / System.Math.Max(1e-12, dx * dx + dy * dy);
                    if (ear < 0 || round > best) { ear = k; best = round; }
                }
                if (ear < 0) ear = 0;   // (a loop that crosses itself: any order will do)
                tris.Add(new[] { loop[left[(ear + left.Count - 1) % left.Count]], loop[left[ear]], loop[left[(ear + 1) % left.Count]] });
                left.RemoveAt(ear);
            }
            tris.Add(new[] { loop[left[0]], loop[left[1]], loop[left[2]] });
            return tris;
        }

        /// <summary>The area inside a loop as a vector at right angles to it.</summary>
        private static Vec3 AreaOf(IReadOnlyList<Vec3> pts, IReadOnlyList<int> loop)
        {
            var sum = Vec3.Zero;
            var from = pts[loop[0]];
            for (int i = 1; i + 1 < loop.Count; i++) sum += Vec3.Cross(pts[loop[i]] - from, pts[loop[i + 1]] - from);
            return sum * 0.5;
        }

        /// <summary>What is wrong with one mesh, by its faces.</summary>
        private sealed class Findings
        {
            /// <summary>Corner loops of the holes, in the direction their lids face, with a face beside each.</summary>
            public readonly List<(List<int> loop, int beside)> Holes = new List<(List<int>, int)>();
            public int Openings;
            public readonly List<int> Flipped = new List<int>();
            public readonly List<int> Doubled = new List<int>();
            public readonly List<List<int>> Scraps = new List<List<int>>();
            private readonly bool[] _turned;
            public bool Turned(int face) => _turned[face];

            private static long Key(int a, int b) => a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;

            public Findings(ModelMesh m)
            {
                var pts = m.Points;
                int nf = m.Faces.Count;
                _turned = new bool[nf];
                if (nf == 0) return;

                // Points in the same place count as one (glTF splits them wherever the picture or the shading breaks).
                var (min, max) = ShapeMesh.Bounds(pts);
                double cell = System.Math.Max((max - min).Length * 1e-6, 1e-12);
                var place = new Dictionary<(long, long, long), int>();
                var weld = new int[pts.Count];
                for (int i = 0; i < pts.Count; i++)
                {
                    var p = pts[i] - min;
                    var key = ((long)System.Math.Round(p.X / cell), (long)System.Math.Round(p.Y / cell), (long)System.Math.Round(p.Z / cell));
                    if (!place.TryGetValue(key, out var w)) place[key] = w = i;
                    weld[i] = w;
                }
                var faces = m.Faces.Select(f => f.Select(i => weld[i]).ToArray()).ToArray();
                var area = m.Faces.Select(f => AreaOf(pts, f).Length).ToArray();
                double whole = area.Sum();

                var skip = new bool[nf];   // (left out of the search for holes)
                var seenFaces = new HashSet<string>(); var seenTriangles = new HashSet<(int, int, int)>();
                for (int f = 0; f < nf; f++)
                {
                    if (faces[f].Distinct().Count() < 3) { skip[f] = true; continue; }
                    int at = Array.IndexOf(faces[f], faces[f].Min());
                    bool first = faces[f].Length == 3 ? seenTriangles.Add((faces[f][at], faces[f][(at + 1) % 3], faces[f][(at + 2) % 3])) : seenFaces.Add(string.Join(",", faces[f].Skip(at).Concat(faces[f].Take(at))));
                    if (!first) { Doubled.Add(f); skip[f] = true; }
                }
                seenFaces.Clear(); seenTriangles.Clear();

                // Loose pieces: faces that share points.
                var root = Enumerable.Range(0, pts.Count).ToArray();
                int Root(int i) { while (root[i] != i) i = root[i] = root[root[i]]; return i; }
                for (int f = 0; f < nf; f++) for (int k = 1; k < faces[f].Length; k++) root[Root(faces[f][k])] = Root(faces[f][0]);
                foreach (var piece in Enumerable.Range(0, nf).GroupBy(f => Root(faces[f][0])))
                {
                    var list = piece.ToList();
                    if (list.Count > 4 || list.Sum(f => area[f]) >= whole * 0.001) continue;
                    Scraps.Add(list);
                    foreach (var f in list) skip[f] = true;
                }

                // Which faces meet at each edge: two for a clean one, one at an opening.
                var edges = new Dictionary<long, (int a, int b)>(ShapeMesh.EdgeKeys.Same);
                for (int f = 0; f < nf; f++)
                {
                    if (skip[f]) continue;
                    var c = faces[f];
                    for (int k = 0; k < c.Length; k++)
                    {
                        if (c[k] == c[(k + 1) % c.Length]) continue;
                        long key = Key(c[k], c[(k + 1) % c.Length]);
                        edges[key] = !edges.TryGetValue(key, out var e) ? (f, -1) : e.b == -1 ? (e.a, f) : (e.a, -2);
                    }
                }
                bool Goes(int f, int a, int b) { var c = faces[f]; for (int k = 0; k < c.Length; k++) if (c[k] == a && c[(k + 1) % c.Length] == b) return true; return false; }

                // Skin by skin (faces joined over clean edges): all faces turned the same way, then outward when it is closed.
                var skin = Enumerable.Repeat(-1, nf).ToArray();
                for (int s = 0, id = 0; s < nf; s++)
                {
                    if (skip[s] || skin[s] >= 0) continue;
                    var mine = new List<int>();
                    var open = new List<(int from, int to, int face)>();
                    bool rough = false;
                    var queue = new Queue<int>();
                    queue.Enqueue(s);
                    skin[s] = id;
                    while (queue.Count > 0)
                    {
                        int f = queue.Dequeue();
                        mine.Add(f);
                        var c = faces[f];
                        for (int k = 0; k < c.Length; k++)
                        {
                            int u = c[k], v = c[(k + 1) % c.Length];
                            if (u == v) continue;
                            if (_turned[f]) (u, v) = (v, u);
                            var (a, b) = edges[Key(u, v)];
                            if (b == -2) { rough = true; continue; }
                            if (b == -1) { open.Add((v, u, f)); continue; }
                            int g = a == f ? b : a;
                            if (skin[g] >= 0) continue;
                            skin[g] = id;
                            _turned[g] = Goes(g, u, v);
                            queue.Enqueue(g);
                        }
                    }
                    id++;
                    double around = mine.Sum(f => area[f]);
                    bool inward;
                    if (open.Count == 0 && !rough)
                    {
                        var mid = pts[faces[s][0]];
                        double volume = 0;
                        foreach (var f in mine)
                        {
                            var c = m.Faces[f];
                            double v = 0;
                            for (int i = 1; i + 1 < c.Length; i++) v += Vec3.Dot(pts[c[0]] - mid, Vec3.Cross(pts[c[i]] - mid, pts[c[i + 1]] - mid));
                            volume += _turned[f] ? -v : v;
                        }
                        inward = volume < 0 && System.Math.Abs(volume) > 1e-9 * System.Math.Pow(around, 1.5);
                    }
                    else inward = mine.Count(f => _turned[f]) * 2 > mine.Count;   // (an open one, like a duct, may well face inward: as most of it does)
                    if (inward) { foreach (var f in mine) _turned[f] = !_turned[f]; open = open.Select(e => (e.to, e.from, e.face)).ToList(); }
                    foreach (var f in mine) if (_turned[f]) Flipped.Add(f);

                    // The loops around its openings.
                    var next = new Dictionary<int, List<(int to, int face)>>();
                    foreach (var (from, to, face) in open) { if (!next.TryGetValue(from, out var l)) next[from] = l = new List<(int, int)>(); l.Add((to, face)); }
                    var loops = new List<(List<int> loop, int beside)>();
                    foreach (var start in next.Keys.ToList())
                        while (next[start].Count > 0)
                        {
                            var loop = new List<int>();
                            int at = start, beside = next[start][0].face;
                            bool closed = false;
                            while (next.TryGetValue(at, out var ways) && ways.Count > 0)
                            {
                                loop.Add(at);
                                at = ways[ways.Count - 1].to;
                                ways.RemoveAt(ways.Count - 1);
                                if (at == start) { closed = true; break; }
                            }
                            if (closed && loop.Count > 2 && loop.Distinct().Count() == loop.Count) loops.Add((loop, beside));
                        }
                    // A sheet (a panel, a disc, a decal) has an edge all around, which is no hole: its lid would be the sheet again.
                    if (loops.Sum(l => AreaOf(pts, l.loop).Length) > 0.6 * around) continue;
                    foreach (var l in loops)
                    {
                        if (AreaOf(pts, l.loop).Length < 1e-9 * whole) continue;
                        if (l.loop.Count > BiggestHole) Openings++; else Holes.Add(l);
                    }
                }
            }
        }
    }
}
