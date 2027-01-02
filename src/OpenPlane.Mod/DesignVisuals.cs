using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;
using OpenPlane.Core.Skin;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace OpenPlane.Mod
{
    /// <summary>
    /// Draws a design as it was made: its meshes and wings grouped by palette material (paint, glass, glowing lights), its
    /// interior pieces, its instruments (which work) and its lights. Materials are copies of the game's own URP materials,
    /// so they use shader variants the game ships.
    /// </summary>
    internal static partial class DesignVisuals
    {
        /// <summary>The design's meshes split by role, each with one submesh per material.</summary>
        internal sealed class Group
        {
            public Mesh? Mesh;
            /// <summary>For each submesh: the palette index (-1 the plane's paint, -2 old-style glass).</summary>
            public readonly List<int> Keys = new List<int>();
        }

        internal const int PaintKey = -1, LegacyGlassKey = -2, BayKey = -3, BayRibKey = -4, BayRailKey = -5, BayPipeKey = -6;
        private static bool IsBay(int key) => key <= BayKey && key >= BayPipeKey;

        /// <summary>Faces meeting at more than this angle keep a hard edge; gentler ones are shaded smooth, as in Flyout.</summary>
        private const float CreaseDeg = 50f;

        private sealed class Builder
        {
            public readonly List<Vector3> V = new List<Vector3>();
            public readonly Dictionary<int, List<int>> T = new Dictionary<int, List<int>>();
            /// <summary>Wing pieces: finished meshes with their own normals and skin coordinates.</summary>
            private readonly List<(int key, SkinMesh mesh)> _pieces = new List<(int, SkinMesh)>();
            public bool Empty => V.Count == 0 && _pieces.Count == 0;
            /// <summary>For each triangle: no skin detail (interiors, wheels and other small pieces).</summary>
            private readonly List<bool> _plain = new List<bool>();
            /// <summary>Where the triangles whose material has pictures lie on them, by triangle.</summary>
            private readonly Dictionary<int, (Vector2 a, Vector2 b, Vector2 c)> _pictures = new Dictionary<int, (Vector2, Vector2, Vector2)>();
            public void Add(int key, Vector3 a, Vector3 b, Vector3 c, bool plain = false, (Vector2 a, Vector2 b, Vector2 c)? picture = null)
            {
                // (On a part without places of its own the pictures repeat every so many metres.)
                if (Pictured.Contains(key)) { var n = Vector3.Cross(b - a, c - a); float k = 1f / (float)MaterialDef.PictureM; _pictures[_plain.Count] = picture ?? (SkinUv(a, n) * k, SkinUv(b, n) * k, SkinUv(c, n) * k); }
                _plain.Add(plain);
                if (!T.TryGetValue(key, out var list)) T[key] = list = new List<int>();
                int i = V.Count;
                V.Add(a); V.Add(b); V.Add(c);
                list.Add(i); list.Add(i + 1); list.Add(i + 2);
            }

            public void Add(int key, SkinMesh piece) { if (piece.Triangles.Count > 0) _pieces.Add((key, piece)); }

            public IEnumerable<Vector3> Points()
            {
                foreach (var p in V) yield return p;
                foreach (var (_, m) in _pieces) for (int i = 0; i + 2 < m.Positions.Count; i += 3) yield return new Vector3(m.Positions[i], m.Positions[i + 1], m.Positions[i + 2]);
            }

            /// <summary>
            /// Smooth normals with hard creases: each corner averages the faces around its point that turn less than
            /// <see cref="CreaseDeg"/> from its own face (a lofted fuselage shades round, a wing's edge stays sharp).
            /// </summary>
            private List<Vector3> Normals()
            {
                int corners = V.Count;
                var face = new Vector3[corners / 3];
                var unit = new Vector3[corners / 3];
                for (int t = 0; t < face.Length; t++)
                {
                    // Unity's front face winds clockwise; Cross(b - a, c - a) points out of it (as RecalculateNormals does).
                    face[t] = Vector3.Cross(V[t * 3 + 1] - V[t * 3], V[t * 3 + 2] - V[t * 3]);
                    unit[t] = Facing(face[t], Vector3.zero);
                }
                var at = new Dictionary<(long, long, long), List<int>>();
                (long, long, long) Key(Vector3 p) => ((long)Math.Round(p.x * 2000), (long)Math.Round(p.y * 2000), (long)Math.Round(p.z * 2000));
                for (int i = 0; i < corners; i++)
                {
                    var k = Key(V[i]);
                    if (!at.TryGetValue(k, out var list)) at[k] = list = new List<int>();
                    list.Add(i);
                }
                float cos = Mathf.Cos(CreaseDeg * Mathf.Deg2Rad);
                var normals = new List<Vector3>(corners);
                for (int i = 0; i < corners; i++)
                {
                    var own = unit[i / 3];
                    var sum = Vector3.zero;
                    foreach (int j in at[Key(V[i])])
                        if (Vector3.Dot(unit[j / 3], own) >= cos) sum += face[j / 3];
                    normals.Add(Facing(sum, own == Vector3.zero ? Vector3.up : own));
                }
                return normals;
            }

            /// <summary>
            /// The mesh, one submesh per material. Skin coordinates are metres along the surface (panel lines and rivets keep
            /// their size on every part); in the stock livery they are the plane seen from above instead, as the game's skins expect.
            /// </summary>
            public Group Build(string name, Bounds uvBounds, bool livery)
            {
                var g = new Group();
                if (Empty) return g;
                var normals = Normals();
                var uv = new List<Vector2>(V.Count);
                for (int i = 0; i < V.Count; i += 3)
                {
                    if (_pictures.TryGetValue(i / 3, out var on)) { uv.Add(on.a); uv.Add(on.b); uv.Add(on.c); continue; }
                    var n = Vector3.Cross(V[i + 1] - V[i], V[i + 2] - V[i]);
                    for (int k = 0; k < 3; k++) uv.Add(_plain[i / 3] ? new Vector2((float)SkinTexture.PlainAt, (float)SkinTexture.PlainAt) : SkinUv(V[i + k], n));
                }
                var points = new List<Vector3>(V);
                var tris = T.ToDictionary(k => k.Key, k => new List<int>(k.Value));
                foreach (var (key, m) in _pieces)
                {
                    int at = points.Count; float scale = Pictured.Contains(key) ? 1f / (float)MaterialDef.PictureM : 1f;
                    for (int i = 0; i + 2 < m.Positions.Count; i += 3)
                    {
                        points.Add(new Vector3(m.Positions[i], m.Positions[i + 1], m.Positions[i + 2]));
                        normals.Add(new Vector3(m.Normals[i], m.Normals[i + 1], m.Normals[i + 2]));
                        uv.Add(new Vector2(m.Uvs[i / 3 * 2], m.Uvs[i / 3 * 2 + 1]) * scale);
                    }
                    if (!tris.TryGetValue(key, out var list)) tris[key] = list = new List<int>();
                    foreach (int i in m.Triangles) list.Add(at + i);
                }
                if (livery)
                {
                    var size = uvBounds.size;
                    for (int i = 0; i < uv.Count; i++)
                        uv[i] = new Vector2(size.x > 0 ? (points[i].x - uvBounds.min.x) / size.x : 0, size.z > 0 ? (points[i].z - uvBounds.min.z) / size.z : 0);
                }
                var mesh = new Mesh { name = name };
                if (points.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
                mesh.SetVertices(points);
                mesh.SetNormals(normals);
                mesh.SetUVs(0, uv);
                mesh.subMeshCount = tris.Count;
                int s = 0;
                foreach (var kv in tris.OrderBy(k => k.Key))
                {
                    mesh.SetTriangles(kv.Value, s++);
                    g.Keys.Add(kv.Key);
                }
                mesh.RecalculateBounds();
                mesh.RecalculateTangents();
                g.Mesh = mesh;
                return g;
            }

            /// <summary>Metres along the plane and across the face, looking at it from the axis it faces most (the builder's
            /// preview does the same: skin.js, boxUv). Lines across the body then meet all the way round it.</summary>
            internal static Vector2 SkinUv(Vector3 p, Vector3 n)
            {
                float x = Mathf.Abs(n.x), y = Mathf.Abs(n.y), z = Mathf.Abs(n.z);
                if (z > 2f * Mathf.Max(x, y)) return new Vector2(p.y, p.x);
                return x > y ? new Vector2(p.z, p.y) : new Vector2(p.z, p.x);
            }
        }

        /// <summary>
        /// A control surface (or an all-moving panel) drawn on its own so it can turn: its mesh in design space and its hinge
        /// line (design space). Key: "w{wing}" for a whole panel, "w{wing}s{surface}" for a strip.
        /// </summary>
        internal sealed class MovingPiece
        {
            public string Key = "";
            public Group Group = new Group();
            public Vector3 HingeA, HingeB;
        }

        /// <summary>Whether the moving piece "part{n}" of the last <see cref="Build"/> belongs to the cockpit (drawn there, like the other interior pieces).</summary>
        internal static bool IsCabinPiece(string key) => LastMoverIndex.Zip(LastMovers, (i, m) => (i, m)).Any(x => key == "part" + x.i && x.m.Role == MeshData.Interior);

        /// <summary>The control surfaces and all-moving panels of the last <see cref="Build"/>, drawn apart from the wings.</summary>
        internal static List<MovingPiece> LastMoving = new List<MovingPiece>();

        /// <summary>The weapon bays of the last <see cref="Build"/>: their doors are in <see cref="LastMoving"/> as "bay{n}L" and "bay{n}R".</summary>
        internal static List<WeaponBay> LastBays = new List<WeaponBay>();

        /// <summary>The pieces of the last <see cref="Build"/> that move in flight: in <see cref="LastMoving"/> as "part{n}", n being their place in the plane's meshes.</summary>
        internal static List<MeshData> LastMovers = new List<MeshData>();
        internal static List<int> LastMoverIndex = new List<int>();

        /// <summary>The meshes of the last <see cref="Build"/> as drawn: bay doors and the cockpit's opening cut out.</summary>
        internal static List<MeshData> LastSkin = new List<MeshData>();
        /// <summary>The painted wing pieces of the last <see cref="Build"/>, each with the moving piece it belongs to ("" for the fixed wings).</summary>
        internal static List<(string key, SkinMesh mesh, PaintPatch paint)> LastWingPaint = new List<(string, SkinMesh, PaintPatch)>();
        /// <summary>The models that wings of the last <see cref="Build"/> wear, with the piece each is on ("" for the fixed wings).</summary>
        internal static List<(string key, MeshData mesh)> LastWingCovers = new List<(string, MeshData)>();
        /// <summary>Whether a wing panel of the last <see cref="Build"/> is drawn by a model.</summary>
        internal static bool WearsModel(int wing) => LastWingCovers.Any(c => c.mesh.Covers!.Wing == wing && c.mesh.Covers.Surface == null);

        /// <summary>The palette entries of the plane being drawn that have pictures of their own.</summary>
        private static HashSet<int> Pictured = new HashSet<int>();

        /// <summary>Exterior body, interior pieces and wings, each grouped by material. Moving surfaces go to <see cref="LastMoving"/>.</summary>
        public static (Group body, Group interior, Group wings) Build(AircraftDesign design, List<MeshData> meshes)
        {
            Pictured = new HashSet<int>((design.Materials ?? new List<MaterialDef>()).Select((m, i) => (m, i)).Where(x => x.m.Kind != MaterialDef.Glass && x.m.Pictures().Any()).Select(x => x.i));
            var body = new Builder(); var interior = new Builder(); var wings = new Builder();
            var moving = new List<(string key, Builder b, Vector3 a, Vector3 c)>();
            // A jump jet's nozzles swing down, each on a pivot of its own.
            for (int ni = 0; ni < (design.HoverNozzles?.Count ?? 0); ni++)
            {
                var n = design.HoverNozzles![ni];
                if (n.MeshIndex < 0 || n.MeshIndex >= meshes.Count || meshes[n.MeshIndex].Role != MeshData.Hover) continue;
                var b = new Builder();
                AddMesh(b, meshes[n.MeshIndex], true);
                var at = new Vector3((float)n.Position[0], (float)n.Position[1], (float)n.Position[2]);
                moving.Add(($"hover{ni}", b, at, at));
            }
            if (meshes.Any(m => m.Role == MeshData.Hover)) meshes = meshes.Where(m => m.Role != MeshData.Hover).ToList();
            // Weapon bays: the doors are cut out of the belly and turn on hinges of their own, with the bay behind them.
            LastBays = new List<WeaponBay>();
            try { (meshes, LastBays) = WeaponBay.Cut(design, meshes); }
            catch (Exception e) { Plugin.Log.LogWarning("weapon bay doors not cut: " + e.Message); }
            for (int bi = 0; bi < LastBays.Count; bi++)
            {
                var bay = LastBays[bi];
                if (!bay.HasDoors) continue;
                AddMesh(body, bay.Inside, true, BayKey); AddMesh(body, bay.Ribs, true, BayRibKey); AddMesh(body, bay.Rails, true, BayRailKey); AddMesh(body, bay.Pipes, true, BayPipeKey);
                foreach (var (side, skin, inner, ribs, a, c) in new[] { ("L", bay.Left, bay.LeftInside, bay.LeftRibs, bay.LeftHingeA, bay.LeftHingeB), ("R", bay.Right, bay.RightInside, bay.RightRibs, bay.RightHingeA, bay.RightHingeB) })
                {
                    var door = new Builder();
                    foreach (var m in skin) AddMesh(door, m, false);
                    AddMesh(door, inner, true, BayKey); AddMesh(door, ribs, true, BayRibKey);
                    moving.Add(($"bay{bi}{side}", door, new Vector3((float)a[0], (float)a[1], (float)a[2]), new Vector3((float)c[0], (float)c[1], (float)c[2])));
                }
            }
            // An open cockpit: the skin round the seat goes, and the tub and its sill are drawn in the hole.
            try
            {
                CockpitOpening? open;
                (meshes, open) = CockpitOpening.Cut(design, meshes);
                if (open != null)
                {
                    int grey = design.Materials?.FindIndex(m => m.Id == "cockpit") ?? -1, black = design.Materials?.FindIndex(m => m.Id == "ck-black") ?? -1;
                    AddMesh(interior, open.Tub, true, grey >= 0 ? grey : BayKey);
                    AddMesh(interior, open.Sill, true, black >= 0 ? black : BayKey);
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("cockpit not opened: " + e.Message); }
            // Pieces that move in flight, each on a pivot of its own (PartMover).
            LastMovers = new List<MeshData>();
            var still = new List<MeshData>();
            for (int mi = 0; mi < meshes.Count; mi++)
            {
                var m = meshes[mi];
                if (m.Role == MeshData.Cover && m.Covers?.Wing != null) continue;   // (drawn with its wing below)
                if (m.Motion == null) { still.Add(m); continue; }
                var b = new Builder();
                AddMesh(b, m, IsPlain(m));
                var at = new Vector3((float)m.Motion.Pivot[0], (float)m.Motion.Pivot[1], (float)m.Motion.Pivot[2]);
                moving.Add(($"part{mi}", b, at, at));
                LastMovers.Add(m);
            }
            LastMoverIndex = LastMovers.Select(m => meshes.IndexOf(m)).ToList();
            var looks = meshes.Where(m => m.Role == MeshData.Cover && m.Covers?.Wing != null).ToList();
            var worn = CoverDef.Worn(looks);
            LastWingCovers = new List<(string, MeshData)>();
            void Wear(Builder on, string key, int wing, int? surface)
            {
                foreach (var m in looks.Where(m => m.Covers!.Wing == wing && m.Covers.Surface == surface)) { AddMesh(on, m, IsPlain(m)); LastWingCovers.Add((key, m)); }
            }
            meshes = still;
            LastSkin = meshes;
            foreach (var m in meshes)
            {
                AddMesh(m.Role == MeshData.Interior ? interior : body, m, IsPlain(m));
            }
            Vector3 V3(double[] p) => new Vector3((float)p[0], (float)p[1], (float)p[2]);
            LastShapes = WingShape.Of(design);
            LastWingPaint = new List<(string, SkinMesh, PaintPatch)>();
            LastLivery = DesignMaterials.WearsStockLivery(design);
            for (int wi = 0; wi < design.Wings.Count; wi++)
            {
                var w = design.Wings[wi];
                int wk = w.Material ?? PaintKey;
                bool wholePanel = w.Inputs != null && w.Inputs.Count > 0, tilts = !wholePanel && w.TiltPivot != null;
                // An all-moving panel turns about its quarter-chord line, its strips with it.
                var panelB = wings;
                // A panel that tilts up with the propellers turns about their line; its strips hang on it (HideSkinAndDraw).
                if (tilts)
                {
                    panelB = new Builder();
                    var pivot = V3(w.TiltPivot!);
                    moving.Add(($"w{wi}", panelB, pivot - Vector3.right, pivot + Vector3.right));
                }
                if (wholePanel)
                {
                    panelB = new Builder();
                    moving.Add(($"w{wi}", panelB, Vector3.Lerp(V3(w.RootLeading), V3(w.RootTrailing), 0.25f), Vector3.Lerp(V3(w.TipLeading), V3(w.TipTrailing), 0.25f)));
                }
                var panelMesh = LastShapes[wi].Panel();
                bool wears = worn.Contains((wi, -1));
                if (wears) Wear(panelB, wholePanel || tilts ? $"w{wi}" : "", wi, null);
                else panelB.Add(wk, panelMesh);
                if (w.Paint != null && !wears) LastWingPaint.Add((wholePanel || tilts ? $"w{wi}" : "", panelMesh, w.Paint));
                for (int si = 0; si < w.Surfaces.Count; si++)
                {
                    var s = w.Surfaces[si];
                    var target = panelB;
                    bool turns = false;
                    if (!wholePanel && s.Role != "fixed" && s.Inputs != null && s.Inputs.Count > 0)
                    {
                        // A hinged strip turns about its edge against the wing: its leading edge, or a slat's trailing edge.
                        target = new Builder();
                        turns = true;
                        bool lead = s.Edge == "leading";
                        moving.Add(($"w{wi}s{si}", target, V3(lead ? s.RootTrailing : s.RootLeading), V3(lead ? s.TipTrailing : s.TipLeading)));
                    }
                    if (CoverDef.Wears(worn, w, wi, si))
                    {
                        if (turns) Wear(target, $"w{wi}s{si}", wi, si);
                        continue;   // (a fixed strip is in the panel's model)
                    }
                    var strip = LastShapes[wi].Surface(s, turns);
                    target.Add(s.Material ?? wk, strip);
                    if (s.Paint != null) LastWingPaint.Add((turns ? $"w{wi}s{si}" : wholePanel || tilts ? $"w{wi}" : "", strip, s.Paint));
                }
            }
            var all = new Bounds(); bool any = false;
            foreach (var b in new[] { body, interior, wings }.Concat(moving.Select(m => m.b)))
                foreach (var p in b.Points()) { if (!any) { all = new Bounds(p, Vector3.zero); any = true; } else all.Encapsulate(p); }
            LastUvBounds = all;
            LastMoving = moving.Select(m => new MovingPiece { Key = m.key, Group = m.b.Build($"{design.Name} surface {m.key} (OpenPlane)", all, LastLivery), HingeA = m.a, HingeB = m.c })
                               .Where(m => m.Group.Mesh != null).ToList();
            return (body.Build(design.Name + " (OpenPlane)", all, LastLivery), interior.Build(design.Name + " interior (OpenPlane)", all, LastLivery), wings.Build(design.Name + " wings (OpenPlane)", all, LastLivery));
        }

        private static void AddMesh(Builder target, MeshData m, bool plain, int? material = null)
        {
            var v = m.Vertices; var t = m.Triangles;
            Vector3 P(int k) => new Vector3(v[k * 3], v[k * 3 + 1], v[k * 3 + 2]);
            var on = material == null && m.HasPictureUvs() ? m.PictureUvs : null;
            Vector2 On(int k) => new Vector2(on![k * 2], on[k * 2 + 1]);
            for (int i = 0; i + 2 < t.Length; i += 3)
            {
                int slot = m.TriangleMaterials != null && i / 3 < m.TriangleMaterials.Length ? m.TriangleMaterials[i / 3] : 0;
                int key = material ?? (m.Materials != null && slot >= 0 && slot < m.Materials.Length ? m.Materials[slot] : slot == 0 ? PaintKey : LegacyGlassKey);
                target.Add(key, P(t[i]), P(t[i + 1]), P(t[i + 2]), plain, on == null ? ((Vector2, Vector2, Vector2)?)null : (On(t[i]), On(t[i + 1]), On(t[i + 2])));
            }
        }

        /// <summary>Corner-to-corner size of a mesh's points.</summary>
        /// <summary>Whether a piece is drawn without panel lines and rivets: the interior and small parts.</summary>
        internal static bool IsPlain(MeshData m) => m.Role == MeshData.Interior || SizeOf(m.Vertices) < DesignMaterials.PlainBelowM;

        /// <summary>Where a point of a face lies on the skin's panel lines (metres).</summary>
        internal static Vector2 SkinPlace(Vector3 p, Vector3 normal) => Builder.SkinUv(p, normal);

        private static float SizeOf(float[] v)
        {
            if (v.Length < 3) return 0;
            var lo = new Vector3(v[0], v[1], v[2]); var hi = lo;
            for (int i = 3; i + 2 < v.Length; i += 3) { var p = new Vector3(v[i], v[i + 1], v[i + 2]); lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
            return (hi - lo).magnitude;
        }

        /// <summary>Whether a palette key is drawn as the plane's paint (as opposed to glass or a light).</summary>
        public static bool IsPaint(AircraftDesign d, int key)
            => key != LegacyGlassKey && !IsBay(key) && (key == PaintKey || DesignMaterials.At(d, key).Kind == MaterialDef.Paint);

        /// <summary>A mesh with only some of another's submeshes (sharing its points).</summary>
        public static Mesh Subset(Mesh source, IList<int> submeshes, string name)
        {
            var m = new Mesh { name = name, indexFormat = source.indexFormat };
            m.vertices = source.vertices;
            m.normals = source.normals;
            m.uv = source.uv;
            m.tangents = source.tangents;
            m.subMeshCount = submeshes.Count;
            for (int i = 0; i < submeshes.Count; i++) m.SetTriangles(source.GetTriangles(submeshes[i]), i);
            m.RecalculateBounds();
            return m;
        }

        /// <summary>The same surface as one piece: the game's livery and damage shading only reach a renderer's first piece.</summary>
        public static Mesh OnePiece(Mesh source)
        {
            if (source.subMeshCount < 2) return source;
            var m = Subset(source, new int[0], source.name);
            m.subMeshCount = 1;
            m.SetTriangles(Enumerable.Range(0, source.subMeshCount).SelectMany(i => source.GetTriangles(i)).ToArray(), 0);
            m.RecalculateBounds();
            return m;
        }

        /// <summary>The same surface seen from the other side (for the inside of the hull from the cockpit).</summary>
        public static Mesh Inside(Mesh source, string name)
        {
            var m = new Mesh { name = name, indexFormat = source.indexFormat };
            m.vertices = source.vertices;
            m.normals = source.normals.Select(n => -n).ToArray();
            m.uv = source.uv;
            var tris = new List<int>();
            for (int s = 0; s < source.subMeshCount; s++)
            {
                var t = source.GetTriangles(s);
                for (int i = 0; i + 2 < t.Length; i += 3) { tris.Add(t[i]); tris.Add(t[i + 2]); tris.Add(t[i + 1]); }
            }
            m.SetTriangles(tris, 0);
            m.RecalculateBounds();
            return m;
        }

        /// <summary>The box around the whole design at the last <see cref="Build"/>, for the stock livery's texture mapping.</summary>
        internal static Bounds LastUvBounds;
        /// <summary>The wing shapes of the last <see cref="Build"/>, by wing panel, and whether it wears the stock livery.</summary>
        internal static List<WingShape> LastShapes = new List<WingShape>();
        internal static bool LastLivery;

        /// <summary>Parts of one wing panel (each quad with its palette key), one mesh grouped by material: a plane's own wing part.</summary>
        internal static Group WingPieces(int wing, IEnumerable<(Vector3[] quad, int key)> quads, string name)
        {
            var b = new Builder();
            Vec3 D(Vector3 v) => new Vec3(v.x, v.y, v.z);
            foreach (var (q, key) in quads) b.Add(key, LastShapes[wing].Piece(D(q[0]), D(q[1]), D(q[2]), D(q[3]), false, false));
            return b.Build(name, LastUvBounds, LastLivery);
        }

        /// <summary>
        /// The model a wing wears, shared out over the parts the wing is made of in the game (root to tip, from <paramref name="root"/> to
        /// <paramref name="tip"/>): each triangle goes with the part it lies on, so what breaks off takes its look along.
        /// </summary>
        internal static List<MeshData> CoverPieces(int wing, int part, int parts, Vector3 root, Vector3 tip)
        {
            var along = tip - root; float full = Mathf.Max(1e-6f, along.sqrMagnitude);
            var made = new List<MeshData>();
            foreach (var (_, m) in LastWingCovers.Where(c => c.mesh.Covers!.Wing == wing && c.mesh.Covers.Surface == null))
            {
                if (parts < 2) { made.Add(m); continue; }
                var t = new List<int>(); var slots = new List<int>(); var v = m.Vertices;
                for (int i = 0; i + 2 < m.Triangles.Length; i += 3)
                {
                    int a = m.Triangles[i] * 3, b = m.Triangles[i + 1] * 3, c = m.Triangles[i + 2] * 3;
                    var mid = new Vector3(v[a] + v[b] + v[c], v[a + 1] + v[b + 1] + v[c + 1], v[a + 2] + v[b + 2] + v[c + 2]) / 3f;
                    if (Mathf.Clamp((int)(Mathf.Clamp01(Vector3.Dot(mid - root, along) / full) * parts), 0, parts - 1) != part) continue;
                    t.Add(m.Triangles[i]); t.Add(m.Triangles[i + 1]); t.Add(m.Triangles[i + 2]); slots.Add(i / 3 < m.TriangleMaterials.Length ? m.TriangleMaterials[i / 3] : 0);
                }
                if (t.Count > 0) made.Add(new MeshData { Name = m.Name, Vertices = v, Triangles = t.ToArray(), TriangleMaterials = slots.ToArray(), Materials = m.Materials, Role = m.Role, Uvs = m.Uvs, PictureUvs = m.PictureUvs });
            }
            return made;
        }

        internal static Group CoverGroup(List<MeshData> pieces, string name)
        {
            var b = new Builder();
            foreach (var m in pieces) AddMesh(b, m, false);
            return b.Build(name, LastUvBounds, LastLivery);
        }

        /// <summary>The painted skin of parts of one wing panel (see <see cref="WingPieces"/>), with its places on the paint sheet.</summary>
        internal static List<(SkinMesh mesh, PaintPatch paint)> WingPiecePaint(WingPanel w, int wing, IEnumerable<Vector3[]> quads)
        {
            var made = new List<(SkinMesh, PaintPatch)>();
            Vec3 D(Vector3 v) => new Vec3(v.x, v.y, v.z);
            var from = w.Surfaces.Where(s => s.Paint != null).Select(s => (paint: s.Paint!, rl: s.RootLeading, rt: s.RootTrailing, tl: s.TipLeading, tt: s.TipTrailing)).ToList();
            if (w.Paint != null) from.Insert(0, (w.Paint, w.RootLeading, w.RootTrailing, w.TipLeading, w.TipTrailing));
            foreach (var q in quads)
                foreach (var f in from)
                {
                    // Where the quad's corners lie in the painted piece; a quad of another piece reaches outside it.
                    var at = q.Take(4).Select(c => WingShape.PlaceIn(D(c), Vec3.FromArray(f.rl), Vec3.FromArray(f.rt), Vec3.FromArray(f.tl), Vec3.FromArray(f.tt))).ToArray();
                    if (at.Any(a => a.t < -0.03 || a.t > 1.03 || a.f < -0.03 || a.f > 1.03)) continue;
                    var m = LastShapes[wing].Piece(D(q[0]), D(q[1]), D(q[2]), D(q[3]), false, false);
                    for (int i = 0; i < m.Places.Count; i += 3)
                    {
                        // The quad runs root leading, root trailing, tip trailing, tip leading.
                        double t = m.Places[i], c = m.Places[i + 1];
                        double L(Func<(double t, double f), double> x) => (x(at[0]) * (1 - c) + x(at[1]) * c) * (1 - t) + (x(at[3]) * (1 - c) + x(at[2]) * c) * t;
                        double nt = L(x => x.t), nf = L(x => x.f);
                        m.Places[i] = Mathf.Clamp01((float)nt); m.Places[i + 1] = Mathf.Clamp01((float)nf);
                    }
                    made.Add((m, f.paint));
                    break;
                }
            return made;
        }

        // ---------------------------------------------------------------- materials

        /// <summary>Makes Unity materials for palette entries from the game's own materials found in the stock prefab.</summary>
        internal sealed class MaterialFactory
        {
            private readonly Material? _lit, _glass, _skin;
            private readonly Dictionary<string, Material> _made = new Dictionary<string, Material>();

            public MaterialFactory(GameObject prefab, Material? skin)
            {
                _skin = skin;
                var mats = prefab.GetComponentsInChildren<Renderer>(true).SelectMany(r => r.sharedMaterials ?? new Material[0]).Where(m => m != null && m.shader != null).Distinct().ToList();
                _lit = mats.FirstOrDefault(m => m.shader.name == "Universal Render Pipeline/Lit" && m.renderQueue < 2500)
                       ?? mats.FirstOrDefault(m => m.shader.name.IndexOf("Lit", StringComparison.OrdinalIgnoreCase) >= 0 && m.renderQueue < 2500);
                _glass = mats.FirstOrDefault(m => m.renderQueue >= 2900 && (m.name.IndexOf("glass", StringComparison.OrdinalIgnoreCase) >= 0 || m.name.IndexOf("canopy", StringComparison.OrdinalIgnoreCase) >= 0))
                         ?? mats.FirstOrDefault(m => m.renderQueue >= 2900 && m.shader.name.IndexOf("Particle", StringComparison.OrdinalIgnoreCase) < 0);
                if (_lit == null)
                {
                    var shader = Shader.Find("Universal Render Pipeline/Lit");
                    if (shader != null) _lit = new Material(shader);
                }
            }

            public bool CanPaint => _lit != null;

            /// <summary>The plane's pictures by name, for materials that have some.</summary>
            public IReadOnlyDictionary<string, byte[]>? Images;

            /// <summary>A bay's inside: nearly white unless the design says otherwise, its frames a shade darker, its rails dark and its pipes bare metal.</summary>
            private Material Bay(AircraftDesign d, int key)
            {
                if (key == BayRailKey) return Solid(new Color(0.16f, 0.17f, 0.18f), 0.3f, 0.35f);
                if (key == BayPipeKey) return Solid(new Color(0.42f, 0.43f, 0.43f), 0.7f, 0.5f);
                var own = d.BayDoors?.Color; var c = own != null && own.Length >= 3 ? new Color((float)own[0], (float)own[1], (float)own[2]) : new Color(0.78f, 0.79f, 0.77f);
                return Solid(key == BayRibKey ? new Color(c.r * 0.8f, c.g * 0.8f, c.b * 0.8f) : c, 0f, 0.35f);
            }

            /// <summary>The material for a palette key. <paramref name="stockLivery"/> keeps the stock skin for paint.</summary>
            public Material For(AircraftDesign d, int key, bool stockLivery, bool twoSided)
            {
                if (IsBay(key)) return _lit != null ? Bay(d, key) : _skin!;
                var def = key == LegacyGlassKey ? DesignMaterials.GlassOf(d) : DesignMaterials.At(d, key);
                if (def.Kind == MaterialDef.Paint && (stockLivery || _lit == null) && _skin != null) return _skin;
                string id = $"{d.Id}|{key}|{twoSided}|{stockLivery}";
                if (_made.TryGetValue(id, out var made)) return made;
                Material m;
                var c = new Color((float)def.Color[0], (float)def.Color[1], (float)def.Color[2], def.Color.Length > 3 ? (float)def.Color[3] : 1f);
                if (def.Kind == MaterialDef.Glass)
                    m = Tint(c, def.Name, (float)def.Smoothness);
                else
                {
                    m = Plain($"OpenPlane {def.Name}", new Color(c.r, c.g, c.b, 1));
                    if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", (float)def.Metallic);
                    if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", (float)def.Smoothness);
                    if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", (float)def.Smoothness);
                    if (def.Pictures().Any()) { if (!stockLivery) MaterialPictures.Lay(m, def, c, Images); }
                    else if (!twoSided && !stockLivery) AddSkin(m, def, c, SkinTextures.Get(DesignMaterials.SkinOf(d, def), DesignMaterials.WearOf(d)));
                    if (def.Kind == MaterialDef.Light)
                    {
                        m.EnableKeyword("_EMISSION");
                        if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", new Color(c.r, c.g, c.b) * 4f);
                        m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
                    }
                    if (twoSided && m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);
                }
                _made[id] = m;
                return m;
            }

            /// <summary>Panel lines, rivets and wear over a paint: the shade over its colour, the bumps, and how metallic and shiny it is
            /// (the game ships the lit shader with these maps together: _METALLICSPECGLOSSMAP and _NORMALMAP).</summary>
            private static void AddSkin(Material m, MaterialDef def, Color c, SkinTextures.Tile? tile)
            {
                if (tile == null || !m.HasProperty("_BaseMap") || !m.HasProperty("_BumpMap") || !m.HasProperty("_MetallicGlossMap")) return;
                m.SetTexture("_BaseMap", tile.Shade);
                m.SetTextureScale("_BaseMap", Vector2.one / (float)SkinTexture.TileM);
                m.SetTextureOffset("_BaseMap", Vector2.zero);
                float k = 1f / (float)SkinTexture.Level;
                SetColor(m, new Color(c.r * k, c.g * k, c.b * k, 1));
                m.SetTexture("_BumpMap", tile.Normal);
                if (m.HasProperty("_BumpScale")) m.SetFloat("_BumpScale", 1f);
                m.EnableKeyword("_NORMALMAP");
                m.SetTexture("_MetallicGlossMap", SkinTextures.MetalMap(tile, def.Metallic));
                m.EnableKeyword("_METALLICSPECGLOSSMAP");
                if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", Mathf.Min(1f, (float)(def.Smoothness / SkinTexture.ShineLevel)));
            }

            /// <summary>A copy of the game's lit material in a plain colour, without the stock textures.</summary>
            private Material Plain(string name, Color c)
            {
                var m = new Material(_lit ?? _skin!) { name = name };
                foreach (var tex in new[] { "_BaseMap", "_MainTex" }) if (m.HasProperty(tex)) m.SetTexture(tex, Texture2D.whiteTexture);
                foreach (var tex in new[] { "_BumpMap", "_MetallicGlossMap", "_OcclusionMap", "_EmissionMap", "_DetailAlbedoMap", "_DetailNormalMap" }) if (m.HasProperty(tex)) m.SetTexture(tex, null);
                foreach (var kw in new[] { "_NORMALMAP", "_METALLICSPECGLOSSMAP", "_OCCLUSIONMAP", "_DETAIL_MULX2", "_DETAIL_SCALED", "_PARALLAXMAP", "_SPECULAR_SETUP",
                                           "_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A" }) m.DisableKeyword(kw);
                SetColor(m, c);
                return m;
            }

            /// <summary>See-through tinted glass (canopies, HUD combiners); alpha is the opacity.</summary>
            public Material Tint(Color c, string name = "glass", float smoothness = 0.95f)
            {
                string id = $"tint|{c}|{smoothness}";
                if (_made.TryGetValue(id, out var made)) return made;
                Material m;
                if (_glass != null)
                {
                    m = new Material(_glass) { name = $"OpenPlane glass {name}" };
                    SetColor(m, c);
                }
                else
                {
                    m = Plain($"OpenPlane glass {name}", c);
                    if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0.1f);
                    if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
                    MakeTransparent(m);
                }
                _made[id] = m;
                return m;
            }

            /// <summary>A faint see-through colour (a spinning propeller's blur): the plain lit material, made transparent.</summary>
            public Material Haze(Color c)
            {
                string id = $"haze|{c}";
                if (_made.TryGetValue(id, out var made)) return made;
                var m = Plain("OpenPlane haze", c);
                if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.15f);
                if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f);
                MakeTransparent(m);
                if (m.HasProperty("_SrcBlendAlpha")) m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
                if (m.HasProperty("_DstBlendAlpha")) m.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
                m.SetOverrideTag("RenderType", "Transparent");
                m.DisableKeyword("_ALPHATEST_ON");
                _made[id] = m;
                return m;
            }

            /// <summary>A glowing material in a colour (lights, instrument needles and faces).</summary>
            public Material Glow(Color c, float strength = 3f)
            {
                string id = $"glow|{c}|{strength}";
                if (_made.TryGetValue(id, out var made)) return made;
                var m = Plain("OpenPlane light", c);
                m.EnableKeyword("_EMISSION");
                if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", c * strength);
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
                _made[id] = m;
                return m;
            }

            /// <summary>A plain solid colour (instrument bodies, the inside of the hull).</summary>
            public Material Solid(Color c, float metallic = 0.2f, float smooth = 0.4f)
            {
                string id = $"solid|{c}|{metallic}|{smooth}";
                if (_made.TryGetValue(id, out var made)) return made;
                var m = Plain("OpenPlane solid", c);
                if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
                if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smooth);
                _made[id] = m;
                return m;
            }

            internal static void SetColor(Material m, Color c)
            {
                if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
                if (m.HasProperty("_Color")) m.SetColor("_Color", c);
            }

            private static void MakeTransparent(Material m)
            {
                if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
                if (m.HasProperty("_Blend")) m.SetFloat("_Blend", 0f);
                if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
                if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.renderQueue = (int)RenderQueue.Transparent;
            }
        }

        // ---------------------------------------------------------------- instruments and lights
        //
        // Every instrument is built in its own frame: the face looks along local +z (towards the pilot) and its 12 o'clock
        // is local +y. Seen from the pilot, local -x is to the right, so turning a needle clockwise is a positive turn about z.

        /// <summary>A flat disc facing local +z (wound so it is seen from +z).</summary>
        private static Mesh Disc(float radius, int seg, float z)
        {
            var v = new List<Vector3> { new Vector3(0, 0, z) };
            var t = new List<int>();
            for (int i = 0; i <= seg; i++) { float a = 2 * Mathf.PI * i / seg; v.Add(new Vector3(radius * Mathf.Cos(a), radius * Mathf.Sin(a), z)); }
            for (int i = 1; i <= seg; i++) { t.Add(0); t.Add(i); t.Add(i + 1); }
            var m = new Mesh { name = "openplane-disc" };
            m.SetVertices(v); m.SetTriangles(t, 0);
            m.SetNormals(Enumerable.Repeat(Vector3.forward, v.Count).ToList());
            m.RecalculateBounds();
            return m;
        }

        private static Mesh Box(Vector3 size, Vector3 shift = default)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var mesh = Object.Instantiate(go.GetComponent<MeshFilter>().sharedMesh);
            Object.DestroyImmediate(go);
            var v = mesh.vertices;
            for (int i = 0; i < v.Length; i++) v[i] = Vector3.Scale(v[i], size) + shift;
            mesh.vertices = v; mesh.RecalculateBounds();
            return mesh;
        }

        private static GameObject Part(Transform parent, string name, Mesh mesh, Material mat, Vector3 localPos, Quaternion localRot)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            // 0.2.1: no shadows on cockpit parts either. The sun's shadow maps cover kilometres, so on parts a few millimetres
            // apart they crawled and flickered as the plane moved (player report, 2026-12-05).
            mr.receiveShadows = false;
            return go;
        }

        /// <summary>
        /// Builds the design's instruments under <paramref name="parent"/> (which sits at the design's origin). A face looks
        /// along its rotation's up axis and its 12 o'clock is the rotation's forward axis (a gauge lying face up with its
        /// top towards the nose, tipped back towards the pilot, reads the right way up).
        /// </summary>
        public static int AddInstruments(Transform parent, AircraftDesign d, MaterialFactory mats)
        {
            int n = 0;
            var bezel = mats.Solid(new Color(0.08f, 0.08f, 0.09f), 0.6f, 0.5f);
            var face = mats.Solid(new Color(0.02f, 0.02f, 0.025f), 0f, 0.2f);
            var marks = mats.Glow(new Color(0.95f, 0.95f, 0.85f), 1.5f);
            var north = mats.Glow(new Color(1f, 0.25f, 0.2f), 1.5f);
            var sky = mats.Glow(new Color(0.18f, 0.42f, 0.78f), 0.6f);
            var ground = mats.Glow(new Color(0.42f, 0.27f, 0.13f), 0.6f);
            var screen = mats.Glow(new Color(0.05f, 0.2f, 0.08f), 0.8f);
            var hud = mats.Tint(new Color(0.62f, 0.85f, 0.72f, 0.07f), "HUD");
            var leverDark = mats.Solid(new Color(0.045f, 0.045f, 0.05f), 0.05f, 0.4f);
            var leverMetal = mats.Solid(new Color(0.52f, 0.53f, 0.55f), 0.85f, 0.6f);
            var leverLight = mats.Solid(new Color(0.72f, 0.73f, 0.72f), 0.05f, 0.45f);
            var leverRed = mats.Solid(new Color(0.6f, 0.05f, 0.04f), 0.05f, 0.45f);
            var mirror = mats.Solid(new Color(0.85f, 0.88f, 0.9f), 1f, 0.97f);
            // Local +z (the face normal) to the rotation's +y, local +y (12 o'clock) to the rotation's +z.
            var frame = Quaternion.LookRotation(Vector3.up, Vector3.forward);
            foreach (var ins in d.Instruments ?? new List<InstrumentDef>())
            {
                var root = new GameObject("OpenPlane instrument " + ins.Name).transform;
                root.SetParent(parent, false);
                root.localPosition = new Vector3((float)ins.Position[0], (float)ins.Position[1], (float)ins.Position[2]);
                var q = new Quaternion((float)ins.Rotation[0], (float)ins.Rotation[1], (float)ins.Rotation[2], (float)ins.Rotation[3]);
                root.localRotation = q * frame;
                float r = (float)ins.Size / 2;
                float size = (float)ins.Size;
                switch (ins.Kind)
                {
                    case "gauge":
                    case "compass":
                    {
                        bool compass = ins.Kind == "compass";
                        Part(root, "bezel", DialRing(r), bezel, Vector3.zero, Quaternion.identity);
                        Part(root, "face", Disc(r, 32, -0.002f), face, Vector3.zero, Quaternion.identity);
                        DrawScale(root, ins, r, compass, mats, marks);
                        // The needle points to 12 o'clock from its pivot; a compass needle is red and points north.
                        var needle = Part(root, "needle", NeedleMesh(r), compass ? north : marks, Vector3.zero, Quaternion.identity);
                        Part(root, "hub", Disc(r * 0.11f, 16, 0.004f), bezel, Vector3.zero, Quaternion.identity);
                        var drive = needle.AddComponent<InstrumentDriver>();
                        drive.Kind = ins.Kind; drive.Reads = ins.Reads ?? (compass ? "heading" : "airspeed");
                        drive.Min = (float)ins.Min; drive.Max = (float)ins.Max; drive.MinDeg = (float)ins.MinDeg; drive.MaxDeg = (float)ins.MaxDeg;
                        break;
                    }
                    case "attitude":
                    {
                        Part(root, "bezel", DialRing(r), bezel, Vector3.zero, Quaternion.identity);
                        var ball = Part(root, "horizon", new Mesh { name = "openplane-horizon" }, sky, Vector3.zero, Quaternion.identity);
                        ball.GetComponent<MeshRenderer>().sharedMaterials = new[] { sky, ground };
                        var att = ball.AddComponent<AttitudeFace>();
                        att.Radius = r;
                        Part(root, "wings", Box(new Vector3(r * 0.9f, r * 0.06f, 0.002f)), marks, new Vector3(0, 0, 0.002f), Quaternion.identity);
                        Part(root, "dot", Box(new Vector3(r * 0.08f, r * 0.08f, 0.002f)), marks, new Vector3(0, 0, 0.002f), Quaternion.identity);
                        break;
                    }
                    case "screen":
                    {
                        float high = (float)ins.ScreenHeight();
                        Part(root, "frame", Box(new Vector3(size * 1.1f, high + size * 0.1f, 0.01f)), bezel, new Vector3(0, 0, -0.006f), Quaternion.identity);
                        // A screen with a page is dark behind it, so the page reads; a plain screen glows green.
                        var pages = ins.AllPages();
                        void Page(Transform on, string page) { if (page == InstrumentDef.OwnPage) AddOwnPage(on, ins, size, high, mats); else AddScreenPage(on, page, size, high, mats); }
                        Part(root, "display", Box(new Vector3(size, high, 0.002f)), pages.Count == 0 ? screen : face, Vector3.zero, Quaternion.identity);
                        try
                        {
                            if (pages.Count == 1) Page(root, pages[0]);
                            else if (pages.Count > 1)
                            {
                                // Each page on its own; the screen-page key shows the next one.
                                var made = new List<GameObject>();
                                foreach (var page in pages)
                                {
                                    var pr = new GameObject("page " + page).transform;
                                    pr.SetParent(root, false);
                                    Page(pr, page);
                                    made.Add(pr.gameObject);
                                }
                                root.gameObject.AddComponent<PageCycler>().Pages = made.ToArray();
                                var turn = root.gameObject.AddComponent<CockpitControl>();
                                turn.Works = "page"; turn.Size = size;
                            }
                        }
                        catch (Exception e) { Plugin.Log.LogWarning($"Cockpit display \"{ins.Name}\" left plain: {e.Message}"); }
                        break;
                    }
                    case "warning":
                    {
                        // A lamp in a dark housing; the lamp lights when its condition holds (WarningDriver).
                        var colour = ins.Reads == "gear" ? new Color(0.2f, 1f, 0.3f) : ins.Reads == "master" || ins.Reads == "fuel-low" ? new Color(1f, 0.7f, 0.1f) : new Color(1f, 0.12f, 0.08f);
                        Part(root, "housing", Disc(r * 1.2f, 16, -0.003f), bezel, Vector3.zero, Quaternion.identity);
                        Part(root, "lens", Disc(r, 16, -0.001f), mats.Glow(colour * 0.25f, 0.4f), Vector3.zero, Quaternion.identity);
                        var lit = Part(root, "lit", Disc(r, 16, 0.001f), mats.Glow(colour, 4f), Vector3.zero, Quaternion.identity);
                        var wd = root.gameObject.AddComponent<WarningDriver>();
                        wd.Reads = ins.Reads ?? "master"; wd.Lit = lit.GetComponent<MeshRenderer>();
                        break;
                    }
                    case "hud":
                        // A see-through combiner glass in a thin dark frame: the game's own HUD symbols still show through it.
                        Part(root, "combiner", Box(new Vector3(size, size * 0.8f, 0.002f)), hud, Vector3.zero, Quaternion.identity);
                        foreach (int side in new[] { -1, 1 })
                            Part(root, "frame", Box(new Vector3(size + 0.004f, 0.003f, 0.004f)), bezel, new Vector3(0, side * size * 0.4f, 0), Quaternion.identity);
                        try { AddOwnPage(root, ins, size, size * 0.8f, mats); } catch (Exception e) { Plugin.Log.LogWarning($"Head-up display \"{ins.Name}\" left empty: {e.Message}"); }
                        break;
                    case "mirror":
                        Part(root, "mirror", Box(new Vector3(size, size * 0.4f, 0.006f)), mirror, Vector3.zero, Quaternion.identity);
                        break;
                    case "lever":
                        foreach (var (key, mesh) in LeverMesh.Build(ins.Reads, ins.Size))
                            Part(root, "lever " + key, FlatMesh(mesh), key == "light" ? leverLight : key == "metal" ? leverMetal : key == "red" ? leverRed : leverDark, Vector3.zero, Quaternion.identity);
                        if (!string.IsNullOrEmpty(ins.Reads))
                            try { AddLeverMotion(root, ins.Reads!, size); } catch (Exception e) { Plugin.Log.LogWarning($"Lever \"{ins.Name}\" left still: {e.Message}"); }
                        break;
                }
                n++;
            }
            return n;
        }

        /// <summary>Builds the design's lights: glowing lamps (and strips); strobes and beacons blink.</summary>
        public static int AddLights(Transform parent, AircraftDesign d, MaterialFactory mats)
        {
            int n = 0;
            var sphere = SphereMesh();
            foreach (var l in d.Lights ?? new List<LightDef>())
            {
                var c = new Color((float)l.Color[0], (float)l.Color[1], (float)l.Color[2], 1);
                var pos = new Vector3((float)l.Position[0], (float)l.Position[1], (float)l.Position[2]);
                var rot = new Quaternion((float)l.Rotation[0], (float)l.Rotation[1], (float)l.Rotation[2], (float)l.Rotation[3]);
                var mesh = l.Kind == "strip" ? Box(new Vector3((float)l.Size, 0.015f, 0.04f)) : sphere;
                var go = Part(parent, "OpenPlane light " + l.Name, mesh, mats.Glow(c, l.Kind == "landing" ? 6f : 4f), pos, rot);
                if (l.Kind != "strip") go.transform.localScale = Vector3.one * (float)l.Size;
                if (l.Kind == "strobe" || l.Kind == "beacon")
                {
                    var blink = go.AddComponent<LightBlinker>();
                    blink.Period = l.Kind == "strobe" ? 1.2f : 1.0f;
                    blink.OnFraction = l.Kind == "strobe" ? 0.08f : 0.4f;
                }
                n++;
            }
            return n;
        }

        /// <summary>True when an engine drives a propeller (rotors are left to the stock plane).</summary>
        public static bool IsProp(EngineDef e)
            => e != null && e.Type != "rotor" && (e.Type == "piston-prop" || e.Type == "turboprop" || e.Type == "electric-prop" || (e.PropDiameterM ?? 0) > 0);

        /// <summary>
        /// A propeller for each of the design's propeller engines, as the builder shows it (<see cref="EngineMesh"/>): a spinner, twisted blades and a
        /// see-through disc that stands in for the blades once they turn fast (PropSpinner turns them with the engine).
        /// </summary>
        public static int AddPropellers(Transform parent, AircraftDesign d, MaterialFactory mats)
        {
            int n = 0;
            var blurMat = mats.Haze(new Color(0.5f, 0.51f, 0.53f, 0.24f));
            foreach (var e in d.Engines ?? new List<EngineDef>())
            {
                if (!IsProp(e) || e.Position == null || e.Position.Length < 3) continue;
                float dia = Mathf.Clamp((float)(e.PropDiameterM ?? 2.0), 0.3f, 12f);
                var dir = e.ThrustDirection != null && e.ThrustDirection.Length >= 3
                    ? new Vector3((float)e.ThrustDirection[0], (float)e.ThrustDirection[1], (float)e.ThrustDirection[2]) : Vector3.forward;
                if (dir.sqrMagnitude < 1e-6f || float.IsNaN(dir.x)) dir = Vector3.forward;
                dir.Normalize();
                var hub = new GameObject("OpenPlane propeller");
                var on = parent; var pivot = Vector3.zero;
                if (Core.Physics.TiltRotors.Tilts(e) && e.TiltPivot != null && e.TiltPivot.Length == 3)
                {
                    pivot = new Vector3((float)e.TiltPivot[0], (float)e.TiltPivot[1], (float)e.TiltPivot[2]);
                    on = new GameObject("OpenPlane tilting propeller").transform;
                    on.SetParent(parent, false);
                    on.localPosition = pivot;
                    TiltFollower.Add(on, pivot);
                }
                hub.transform.SetParent(on, false);
                hub.transform.localPosition = new Vector3((float)e.Position[0], (float)e.Position[1], (float)e.Position[2]) - pivot;
                hub.transform.localRotation = Quaternion.LookRotation(dir, Mathf.Abs(dir.y) > 0.9f ? Vector3.forward : Vector3.up);
                Engine(hub.transform, "spinner", EngineMesh.Spinner(e), mats);
                Engine(hub.transform, "blades", EngineMesh.Turning(e), mats);
                var blur = new GameObject("blur").transform;
                blur.SetParent(hub.transform, false);
                var disc = Disc(dia / 2, 48, 0);
                Part(blur, "front", disc, blurMat, Vector3.zero, Quaternion.identity);
                Part(blur, "back", disc, blurMat, Vector3.zero, Quaternion.Euler(0, 180f, 0));
                hub.AddComponent<PropSpinner>();
                n++;
            }
            return n;
        }

        /// <summary>
        /// The jet engines of a plane built in OpenPlane, as the builder shows them: a cowl along the thrust line with its
        /// lip, a turning fan and a nozzle (petals with an afterburner). Converted planes carry their own nacelles, so
        /// they get none.
        /// </summary>
        public static int AddJets(Transform parent, AircraftDesign d, MaterialFactory mats)
        {
            if (string.Equals(d.Origin?.Source, "flyout", StringComparison.OrdinalIgnoreCase)) return 0;
            int n = 0;
            foreach (var e in d.Engines ?? new List<EngineDef>())
            {
                if (IsProp(e) || e.Type == "rotor" || e.Position == null || e.Position.Length < 3) continue;
                var dir = e.ThrustDirection != null && e.ThrustDirection.Length >= 3
                    ? new Vector3((float)e.ThrustDirection[0], (float)e.ThrustDirection[1], (float)e.ThrustDirection[2]) : Vector3.forward;
                if (dir.sqrMagnitude < 1e-6f || float.IsNaN(dir.x)) dir = Vector3.forward;
                dir.Normalize();
                var eng = new GameObject("OpenPlane jet engine");
                eng.transform.SetParent(parent, false);
                eng.transform.localPosition = new Vector3((float)e.Position[0], (float)e.Position[1], (float)e.Position[2]);
                eng.transform.localRotation = Quaternion.LookRotation(dir, Mathf.Abs(dir.y) > 0.9f ? Vector3.forward : Vector3.up);
                Engine(eng.transform, "casing", EngineMesh.Body(e), mats);
                if (Engine(eng.transform, "fan", EngineMesh.Turning(e), mats) is GameObject fan) fan.AddComponent<FanSpinner>();
                n++;
            }
            return n;
        }

        /// <summary>One piece of an engine; null when this kind of engine hasn't got it.</summary>
        private static GameObject? Engine(Transform parent, string name, MeshData? shape, MaterialFactory mats)
        {
            if (shape == null) return null;
            var (mesh, materials) = Solid(shape, EngineMesh.Materials(), name, "openplane-engine", mats);
            var go = Part(parent, name, mesh, materials[0], Vector3.zero, Quaternion.identity);
            go.GetComponent<MeshRenderer>().sharedMaterials = materials;
            return go;
        }

        private static Mesh SphereMesh()
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            var mesh = go.GetComponent<MeshFilter>().sharedMesh;
            Object.DestroyImmediate(go);
            return mesh;
        }
    }

    /// <summary>Turns an instrument's needle from the plane it sits in (clockwise from 12 o'clock, seen from the face).</summary>
    internal sealed class InstrumentDriver : MonoBehaviour
    {
        public string Kind = "gauge";
        public string Reads = "airspeed";
        public float Min, Max = 1, MinDeg = 30, MaxDeg = 330;
        private Aircraft? _aircraft;

        private void Start() { _aircraft = LivePlane.Of(this); }

        private void LateUpdate()
        {
            var a = _aircraft;
            if (a == null) return;
            try
            {
                float value = Value(a, Reads, out float naturalMin, out float naturalMax);
                float deg;
                if (Kind == "compass") deg = 360f - value;   // the needle points north
                else
                {
                    float lo = Min, hi = Max;
                    // A dial left at 0 to 1 by its maker shows the reading's natural range.
                    if (Mathf.Abs(hi - lo) <= 1.0001f && Reads != "throttle" && Reads != "fuel") { lo = naturalMin; hi = naturalMax; }
                    float f = hi > lo ? Mathf.Clamp01((value - lo) / (hi - lo)) : 0;
                    deg = Mathf.Lerp(MinDeg, MaxDeg, f);
                }
                transform.localRotation = Quaternion.Euler(0, 0, deg);
            }
            catch { enabled = false; }
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Aircraft, Turbojet[]> _jetTable = new System.Runtime.CompilerServices.ConditionalWeakTable<Aircraft, Turbojet[]>();

        /// <summary>How fast its engines turn (1 = full speed): what turns propellers, fans and rotors if it has any, else its jets.</summary>
        internal static float EngineShare(Aircraft a)
        {
            float best = 0;
            if (a.engines != null && a.engines.Count > 0) { foreach (var e in a.engines) if (e != null) best = Mathf.Max(best, e.GetRPMRatio()); }
            else if (a.engineStates != null) foreach (var e in a.engineStates) if (e != null) best = Mathf.Max(best, e.GetRPMRatio());
            return best;
        }

        internal static float Value(Aircraft a, string reads, out float lo, out float hi)
        {
            lo = 0; hi = 1;
            switch (reads)
            {
                case "airspeed": lo = 0; hi = 1000; return a.speed * 3.6f;
                case "altitude": lo = 0; hi = 10000; return a.transform.position.GlobalY();
                case "radar-altitude": lo = 0; hi = 1000; return a.radarAlt;
                case "vertical-speed": lo = -50; hi = 50; return a.rb != null ? a.rb.velocity.y : 0;
                case "rpm":
                {
                    lo = 0; hi = 110;
                    float best = EngineShare(a);
                    // Jet engines (Turbojet) never join aircraft.engines (only propellers, fans and rotors do): read them directly.
                    // They sit on parts, which are off the plane's root in full physics. The list is kept once the plane has its parts.
                    if (!_jetTable.TryGetValue(a, out var jets))
                    {
                        jets = LivePlane.All<Turbojet>(a);
                        if (a.partLookup != null && a.partLookup.Count > 0) _jetTable.Add(a, jets);
                    }
                    foreach (var j in jets) if (j != null) best = Mathf.Max(best, j.GetRPMRatio());
                    return best * 100;
                }
                case "throttle": return a.controlInputs.throttle;
                case "fuel": return a.GetFuelLevel();
                case "g": lo = -3; hi = 9; return a.pilots != null && a.pilots.Length > 0 && a.pilots[0] != null
                    ? Vector3.Dot(a.pilots[0].GetAccel() + Vector3.up, a.transform.up) : 1f;   // the game's own G meter's sum
                case "aoa":
                {
                    lo = -10; hi = 30;
                    var v = a.rb != null ? a.transform.InverseTransformDirection(a.rb.velocity) : Vector3.forward;
                    return v.sqrMagnitude > 1 ? Mathf.Atan2(-v.y, v.z) * Mathf.Rad2Deg : 0;
                }
                case "heading":
                {
                    lo = 0; hi = 360;
                    var f = Vector3.ProjectOnPlane(a.transform.forward, Vector3.up);
                    return f.sqrMagnitude > 1e-6f ? (Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg + 360) % 360 : 0;
                }
                case "clock": lo = 0; hi = 12; return (float)(DateTime.Now.TimeOfDay.TotalHours % 12);
            }
            return 0;
        }
    }

    /// <summary>
    /// An artificial horizon: a round face split into sky and ground along the horizon line, which tilts against the
    /// plane's bank and drops as the nose rises (redrawn when the attitude changes).
    /// </summary>
    internal sealed class AttitudeFace : MonoBehaviour
    {
        public float Radius = 0.04f;
        private const int Segments = 36;
        private Aircraft? _aircraft;
        private Mesh? _mesh;
        private float _lastBank = float.NaN, _lastDrop = float.NaN;
        private readonly List<Vector3> _v = new List<Vector3>();
        private readonly List<int> _sky = new List<int>(), _ground = new List<int>();

        private void Start()
        {
            _aircraft = LivePlane.Of(this);
            _mesh = GetComponent<MeshFilter>().mesh;
            Draw(0, 0);
        }

        private void LateUpdate()
        {
            var a = _aircraft;
            if (a == null || _mesh == null) return;
            var t = a.transform;
            // Bank: positive with the right wing down. Pitch: positive nose up.
            float bank = Mathf.Atan2(-Vector3.Dot(t.right, Vector3.up), Vector3.Dot(t.up, Vector3.up));
            float pitch = Mathf.Asin(Mathf.Clamp(Vector3.Dot(t.forward, Vector3.up), -1, 1)) * Mathf.Rad2Deg;
            float drop = Mathf.Clamp(pitch / 45f, -1, 1) * Radius * 0.9f;
            if (Mathf.Abs(bank - _lastBank) < 0.003f && Mathf.Abs(drop - _lastDrop) < Radius * 0.004f) return;
            Draw(bank, drop);
        }

        /// <summary>Sky is where dot(p, n) &gt; -drop; n points to the sky, turned with the bank (seen from the pilot,
        /// banking right turns the horizon anticlockwise).</summary>
        private void Draw(float bank, float drop)
        {
            _lastBank = bank; _lastDrop = drop;
            var n = new Vector2(Mathf.Sin(bank), Mathf.Cos(bank));
            var circle = new List<Vector2>(Segments);
            for (int i = 0; i < Segments; i++) { float ang = 2 * Mathf.PI * i / Segments; circle.Add(new Vector2(Radius * Mathf.Cos(ang), Radius * Mathf.Sin(ang))); }
            _v.Clear(); _sky.Clear(); _ground.Clear();
            Fill(Clip(circle, n, drop), _sky);
            Fill(Clip(circle, -n, -drop), _ground);
            var m = _mesh!;
            m.Clear();
            m.SetVertices(_v);
            m.SetNormals(Enumerable.Repeat(Vector3.forward, _v.Count).ToList());
            m.subMeshCount = 2;
            m.SetTriangles(_sky, 0);
            m.SetTriangles(_ground, 1);
            m.RecalculateBounds();
        }

        /// <summary>The part of a convex polygon where dot(p, n) + d &gt;= 0 (Sutherland-Hodgman, one edge).</summary>
        private static List<Vector2> Clip(List<Vector2> poly, Vector2 n, float d)
        {
            var o = new List<Vector2>();
            for (int i = 0; i < poly.Count; i++)
            {
                var a = poly[i]; var b = poly[(i + 1) % poly.Count];
                float fa = Vector2.Dot(a, n) + d, fb = Vector2.Dot(b, n) + d;
                if (fa >= 0) o.Add(a);
                if ((fa >= 0) != (fb >= 0)) o.Add(a + (b - a) * (fa / (fa - fb)));
            }
            return o;
        }

        /// <summary>A fan over a convex polygon wound anticlockwise in x-y, so it faces +z.</summary>
        private void Fill(List<Vector2> poly, List<int> tris)
        {
            if (poly.Count < 3) return;
            int start = _v.Count;
            foreach (var p in poly) _v.Add(new Vector3(p.x, p.y, 0));
            for (int i = 1; i + 1 < poly.Count; i++) { tris.Add(start); tris.Add(start + i); tris.Add(start + i + 1); }
        }
    }

    /// <summary>Blinks a lamp (strobes and beacons).</summary>
    internal sealed class LightBlinker : MonoBehaviour
    {
        public float Period = 1.2f, OnFraction = 0.1f;
        private Renderer? _r;
        private float _phase;
        private void Start() { _r = GetComponent<Renderer>(); _phase = UnityEngine.Random.value * Period; }
        private void Update()
        {
            if (_r == null) return;
            _r.enabled = ((Time.time + _phase) % Period) < Period * OnFraction;
        }
    }

    /// <summary>
    /// Turns a design propeller with the plane's engines: the blades turn while the engine is slow, and above that the
    /// see-through disc shows instead (as the stock propellers do).
    /// </summary>
    internal sealed class PropSpinner : MonoBehaviour
    {
        private Aircraft? _aircraft;
        private Transform? _blades;
        private Renderer[] _bladeRenderers = new Renderer[0], _blurRenderers = new Renderer[0];
        private MeshFilter? _disc;
        private List<Mesh>? _stockBlur;
        private float _rpm, _radius;
        private bool _blurred = true, _ready;
        private string _why = "";

        private void Start()
        {
            _aircraft = LivePlane.Of(this);
            _blades = transform.Find("blades");
            _bladeRenderers = _blades != null ? _blades.GetComponentsInChildren<Renderer>(true) : new Renderer[0];
            var blur = transform.Find("blur");
            _blurRenderers = blur != null ? blur.GetComponentsInChildren<Renderer>(true) : new Renderer[0];
            _disc = blur != null ? blur.Find("front")?.GetComponent<MeshFilter>() : null;
            _radius = _disc != null && _disc.sharedMesh != null ? _disc.sharedMesh.bounds.extents.x : 1f;
            Show(blurred: false);
        }

        /// <summary>
        /// When the stock plane has a propeller, its own blur discs (the game's material and meshes, which turn from faint
        /// to solid with the engine's speed) are used for this one, scaled to its diameter.
        /// </summary>
        private void Init()
        {
            _ready = true;
            var a = _aircraft;
            if (a == null || _disc == null || a.partLookup == null) return;
            var places = new List<Transform> { a.transform };
            foreach (var part in a.partLookup) if (part != null) places.Add(part.transform);
            var stock = places.SelectMany(t => t.GetComponentsInChildren<ConstantSpeedProp>(true)).FirstOrDefault();
            if (stock == null) return;
            var t0 = HarmonyLib.Traverse.Create(stock);
            var meshes = t0.Field("propDiscMeshes").GetValue<List<Mesh>>();
            var stockDisc = t0.Field("propDisc").GetValue<MeshFilter>();
            var mat = stockDisc != null && stockDisc.GetComponent<Renderer>() is Renderer sr ? sr.sharedMaterial : null;
            // (The first one may be empty: that is where the blades show.)
            if (meshes == null || mat == null || meshes.All(m => m == null))
            {
                _why = $" ({(meshes == null ? "no list of discs" : meshes.Count + " discs, " + meshes.Count(m => m == null) + " empty")}, {(stockDisc == null ? "no disc object" : mat == null ? "no material" : "material")})";
                return;
            }
            float stockRadius = meshes.Where(m => m != null).Max(m => Mathf.Max(m.bounds.extents.x, m.bounds.extents.y));
            if (!(stockRadius > 0.05f)) return;
            _stockBlur = meshes;
            var r = _disc.GetComponent<Renderer>();
            if (r != null) r.sharedMaterial = mat;
            _disc.transform.localScale = Vector3.one * (_radius / stockRadius);
            // One disc, as the game draws it (the back copy was for the plain see-through colour).
            foreach (var other in _blurRenderers) if (other != null && other != r) { other.forceRenderingOff = true; }
            _blurRenderers = r != null ? new[] { r } : new Renderer[0];
            _blurred = true;
            Show(blurred: false);
        }

        private void Show(bool blurred)
        {
            if (blurred == _blurred) return;
            _blurred = blurred;
            foreach (var r in _bladeRenderers) if (r != null) r.forceRenderingOff = blurred;
            // The game's blur discs stay on (the slowest one is nearly clear); a plain disc shows only when blurred.
            foreach (var r in _blurRenderers) if (r != null) r.forceRenderingOff = _stockBlur == null && !blurred;
        }

        private void LateUpdate()
        {
            if (_aircraft == null || _blades == null) return;
            if (!_ready && _aircraft.partLookup != null && _aircraft.partLookup.Count > 0)
            {
                try { Init(); } catch (Exception e) { Plugin.Log.LogWarning("OpenPlane propeller: " + e.Message); }
                StockPieces.Once(_aircraft, "propeller", $"its propeller turns with the engine ({_bladeRenderers.Length} blades, " +
                                 (_stockBlur != null ? $"the stock plane's {_stockBlur.Count} blur discs" : "a plain blur disc" + _why) + ")");
            }
            float ratio = 0f;
            try { ratio = InstrumentDriver.EngineShare(_aircraft); } catch { }
            ratio = Mathf.Clamp01(ratio);
            // About 2,200 rpm at full power; it spins up and down over a second or two.
            _rpm = Mathf.MoveTowards(_rpm, ratio * 2200f, 1500f * Time.deltaTime);
            if (_stockBlur != null && _disc != null)
            {
                // The game's own rule: the blur disc for the speed, the blades only below the first blur.
                int index = Mathf.Clamp(Mathf.FloorToInt(_stockBlur.Count * (_rpm / 2200f * 0.55f * Time.timeScale + 0.25f)), 0, _stockBlur.Count - 1);
                if (_disc.sharedMesh != _stockBlur[index]) _disc.sharedMesh = _stockBlur[index];
                Show(blurred: index > 0);
            }
            else Show(blurred: _rpm > 450f);
            if (!_blurred) _blades.Rotate(0f, 0f, -_rpm * 6f * Time.deltaTime, Space.Self);
        }
    }

    /// <summary>A drawn jet's fan, turning with the plane's engines.</summary>
    internal sealed class FanSpinner : MonoBehaviour
    {
        private Aircraft? _aircraft;
        private float _speed;

        private void Start() { _aircraft = LivePlane.Of(this); }

        private void LateUpdate()
        {
            if (_aircraft == null) return;
            float ratio = InstrumentDriver.EngineShare(_aircraft);
            _speed = Mathf.MoveTowards(_speed, Mathf.Clamp01(ratio) * 2600f, 700f * Time.deltaTime);
            if (_speed > 1f) transform.Rotate(0f, 0f, -_speed * Time.deltaTime, Space.Self);
        }
    }

    /// <summary>
    /// Stock pieces the game switches on and off itself, hidden on an OpenPlane plane: the stock propeller (the design draws
    /// its own; its blades stay in place for the game's physics) and the landing gear while it is stowed (in the stock
    /// plane's wells it would poke through the design's wings). It uses forceRenderingOff, which the game never sets.
    /// </summary>
    internal sealed class StockPieces : MonoBehaviour
    {
        public bool HideProps = true;
        private Aircraft? _aircraft;
        private readonly List<Renderer> _gear = new List<Renderer>();
        private readonly List<Renderer> _props = new List<Renderer>();
        private bool _gearHidden;
        private static readonly HashSet<string> Logged = new HashSet<string>();

        /// <summary>One line in the log per plane type and topic (every spawn of a plane would repeat it).</summary>
        internal static void Once(Aircraft? a, string topic, string what)
        {
            try
            {
                var name = a != null && a.definition != null ? a.definition.unitName : "?";
                if (Logged.Add(name + "|" + topic)) Plugin.Log.LogInfo($"{name}: {what}.");
            }
            catch { }
        }

        private bool _ready;

        private void Start()
        {
            _aircraft = LivePlane.Of(this);
            if (_aircraft == null) Plugin.Log.LogWarning("OpenPlane stock pieces: no plane above " + name);
        }

        /// <summary>
        /// Finds the pieces once the plane is set up. A flying plane's parts are separate objects (the game takes each part
        /// off the plane's root so it moves on its own joint), so they are found through the plane's list of parts.
        /// </summary>
        private bool Init()
        {
            var a = _aircraft!;
            if (a.partLookup == null || a.partLookup.Count == 0) return false;
            var places = new List<Transform> { a.transform };
            foreach (var part in a.partLookup) if (part != null && !places.Contains(part.transform)) places.Add(part.transform);
            T[] All<T>() where T : Component => places.SelectMany(t => t.GetComponentsInChildren<T>(true)).Distinct().ToArray();
            if (HideProps)
            {
                foreach (var p in All<ConstantSpeedProp>())
                {
                    Collect(p.transform);
                    // The blades, hub and blur disc by the propeller's own references, wherever they sit.
                    var t = HarmonyLib.Traverse.Create(p);
                    if (t.Field("blades").GetValue() is System.Collections.IEnumerable blades)
                        foreach (var b in blades) if (b != null && HarmonyLib.Traverse.Create(b).Field("renderer").GetValue() is Renderer br) Add(br);
                    if (t.Field("hubVisible").GetValue() is GameObject hub) Collect(hub.transform);
                    if (t.Field("propDisc").GetValue() is MeshFilter disc && disc.GetComponent<Renderer>() is Renderer dr) Add(dr);
                }
                foreach (var p in All<PropFan>()) Collect(p.transform);
            }
            // Weapon stations (and what hangs on them) never count as gear, even under a leg's branch.
            var stations = new List<Transform>();
            var wm = a.weaponManager;
            if (wm?.hardpointSets != null)
                foreach (var set in wm.hardpointSets)
                    if (set?.hardpoints != null)
                        foreach (var hp in set.hardpoints)
                            if (hp?.transform != null) stations.Add(hp.transform);
            foreach (var g in All<LandingGear>())
            {
                // (Wheels that stay down show all the time, though the game counts them as folded.)
                if (g.GetComponent<FixedLeg>() != null) continue;
                var leg = g.transform;
                while (leg.parent != null && leg.parent != a.transform && leg.parent.GetComponent<UnitPart>() == null) leg = leg.parent;
                foreach (var r in leg.GetComponentsInChildren<Renderer>(true))
                    if ((r is MeshRenderer || r is SkinnedMeshRenderer) && !r.transform.IsChildOf(transform) && !_gear.Contains(r)
                        && !stations.Any(st => r.transform == st || r.transform.IsChildOf(st)))
                        _gear.Add(r);
            }
            Once(a, "pieces", $"{_props.Count} stock propeller pieces hidden, {_gear.Count} landing-gear pieces hide when it is stowed");
            return true;
        }

        private void Collect(Transform t)
        {
            foreach (var r in t.GetComponentsInChildren<Renderer>(true)) Add(r);
        }

        private void Add(Renderer r)
        {
            if (r != null && !r.transform.IsChildOf(transform) && !_props.Contains(r)) _props.Add(r);
        }

        private void LateUpdate()
        {
            if (_aircraft == null) return;
            if (!_ready) { try { _ready = Init(); } catch (Exception e) { _ready = true; Plugin.Log.LogWarning("OpenPlane stock pieces: " + e.Message); } }
            // The game never sets forceRenderingOff, but keep it set (cheap) in case anything resets it.
            for (int i = 0; i < _props.Count; i++) if (_props[i] != null && !_props[i].forceRenderingOff) _props[i].forceRenderingOff = true;
            if (_gear.Count == 0) return;
            bool stowed = _aircraft.gearState == LandingGear.GearState.LockedRetracted;
            if (stowed == _gearHidden) return;
            _gearHidden = stowed;
            foreach (var r in _gear) if (r != null) r.forceRenderingOff = stowed;
            if (stowed) Once(_aircraft, "gear", $"its stowed landing gear is hidden ({_gear.Count} pieces)");
        }
    }
}
