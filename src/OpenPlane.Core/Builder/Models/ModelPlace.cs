using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;
using OpenPlane.Core.Skin;

namespace OpenPlane.Core.Builder.Models
{
    /// <summary>What a model becomes in the builder: ordinary shape parts, palette materials and their pictures.</summary>
    public sealed class PlacedModel
    {
        public List<ShapeSpec> Shapes { get; } = new List<ShapeSpec>();
        /// <summary>The palette entries the shapes use, by ids of their own (the same look gives the same id).</summary>
        public List<MaterialDef> Materials { get; } = new List<MaterialDef>();
        /// <summary>The materials' pictures, by the names the plane file keeps them under.</summary>
        public Dictionary<string, byte[]> Images { get; } = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        public List<string> Notes { get; } = new List<string>();
        public int Triangles { get; set; }
    }

    /// <summary>A picture of a model that the game can't take as it is.</summary>
    public sealed class UnfitPicture
    {
        /// <summary>Index into <see cref="ModelScene.Images"/>.</summary>
        public int Image { get; set; }
        public string Name { get; set; } = "";
        /// <summary>Its size in pixels; 0 when it isn't known.</summary>
        public int Width { get; set; }
        public int Height { get; set; }
        /// <summary>What is wrong, to go after the picture's name.</summary>
        public string Why { get; set; } = "";
    }

    /// <summary>Turns the chosen parts of a model into shape parts, each at its place, with its materials, pictures and movement.</summary>
    public static class ModelPlace
    {
        /// <summary>The most palette entries one model brings; past it the nearest colours are joined.</summary>
        public const int MaxMaterials = 64;
        /// <summary>The most parts one model becomes; past it the smallest still ones come in as one.</summary>
        public const int MaxParts = 250;

        /// <summary>The pictures the model's materials use that the game can't take: the wrong kind, too many pixels or too many bytes.</summary>
        public static List<UnfitPicture> Unfit(ModelScene s)
        {
            var list = new List<UnfitPicture>();
            foreach (int i in s.Materials.SelectMany(m => new[] { m.ColorImage, m.NormalImage, m.MetalRoughImage, m.GlowImage }).Where(i => i >= 0 && i < s.Images.Count).Distinct())
            {
                var bytes = s.Images[i].Bytes;
                var size = Decals.Size(bytes);
                string? why = Decals.Kind(bytes) == null ? "isn't a PNG or JPEG picture"
                    : size == null ? "is damaged"
                    : System.Math.Max(size.Value.width, size.Value.height) > MaterialDef.MaxPictureSide ? $"is {size.Value.width} x {size.Value.height} pixels, and the game takes up to {MaterialDef.MaxPictureSide}"
                    : bytes.LongLength > Decals.MaxImageBytes ? $"is {bytes.LongLength / (1024.0 * 1024):0.#} MB, and OpenPlane takes up to {Decals.MaxImageBytes / 1024 / 1024} MB" : null;
                if (why != null) list.Add(new UnfitPicture { Image = i, Name = s.Images[i].Name, Width = size?.width ?? 0, Height = size?.height ?? 0, Why = why });
            }
            return list;
        }

        /// <summary>One still or moving piece on its way in: corners in the plane's axes, faces with their materials (the file's numbers) and places on their pictures.</summary>
        private sealed class Piece
        {
            public string Name = "";
            public int Node = -1;
            public PolyMesh Mesh = new PolyMesh();
            public MotionDef? Motion;
            /// <summary>The node that moves it, and the one that moves that (or -1).</summary>
            public int Mover = -1, Under = -1;
            public string Id = "";
            public double Size;
            /// <summary>The file's parts in it, when it is more than one; and the most triangles it was given.</summary>
            public List<int>? Nodes;
            public int? Limit;
        }

        /// <summary>For a file that came in before: how it was read then.</summary>
        public sealed class Again
        {
            public Vec3 Middle;
            /// <summary>The most triangles for a part of the file; null for all of them.</summary>
            public Func<int, int?> Limit = _ => null;
        }

        /// <param name="nodes">The parts to bring in (nodes with a mesh); null for all of them.</param>
        /// <param name="join">One shape for all that sits still, instead of one for each part.</param>
        /// <param name="file">The name the plane file keeps the model under, so its full detail can be fetched again.</param>
        /// <param name="most">About how many triangles to bring in at most, shared out over the parts; 0 for all of them. A part never has more than <see cref="ShapeMesh.MaxTriangles"/>.</param>
        /// <param name="name">The file's own name, for the player.</param>
        /// <param name="fix">The faults that were mended, to do the same when the file has changed.</param>
        /// <param name="again">For a file that came in before (<see cref="ModelRefresh"/>): the same middle and detail, every part by itself.</param>
        public static PlacedModel Place(ModelScene s, IReadOnlyCollection<int>? nodes, ImportOptions o, bool join = false, string? file = null, int most = 0, string? name = null, IReadOnlyCollection<string>? fix = null, Again? again = null)
        {
            var placed = new PlacedModel();
            void Note(string text) { if (!placed.Notes.Contains(text)) placed.Notes.Add(text); }
            foreach (var n in s.Notes) Note(n);
            var axes = ModelAxes.For(s, o);
            var chosen = Enumerable.Range(0, s.Nodes.Count).Where(n => s.Nodes[n].Mesh is ModelMesh m && m.Faces.Count > 0 && (nodes == null || nodes.Contains(n))).ToList();
            if (chosen.Count == 0) throw new MeshOpException(nodes == null || nodes.Count == 0 ? "This model has no faces, so there's nothing to bring in." : "Pick at least one part to bring in.");

            // How each node moves by itself, once for all that hangs on it.
            var moves = new Dictionary<int, MotionDef?>();
            MotionDef? Own(int node)
            {
                if (moves.TryGetValue(node, out var known)) return known;
                var (motion, why) = ClipToMotion.From(s, node, axes.Matrix);
                if (why == ClipToMotion.PickOne) Note($"\"{Label(s, node)}\" moves in the model. {ClipToMotion.PickOne}: it is on the air brake for now.");
                else if (why != null) Note(why);
                return moves[node] = motion;
            }
            int Mover(int node) { for (int guard = 0; node >= 0 && node < s.Nodes.Count && guard < 128; node = s.Nodes[node].Parent, guard++) if (Own(node) != null) return node; return -1; }

            var pieces = new List<Piece>();
            foreach (int n in chosen)
            {
                var piece = new Piece { Name = Label(s, n), Node = n, Mesh = InPlace(s, n, axes.Matrix), Mover = Mover(n) };
                if (piece.Mesh.Faces.Count == 0) continue;
                if (piece.Mover >= 0) { piece.Motion = Own(piece.Mover)!.Clone(); piece.Under = Mover(s.Nodes[piece.Mover].Parent); }
                var (min, max) = ShapeMesh.Bounds(piece.Mesh.Vertices);
                piece.Size = (max - min).Length;
                pieces.Add(piece);
            }
            if (pieces.Count == 0) throw new MeshOpException("This model's faces are all too small to keep, so there's nothing to bring in.");

            if (join) pieces = Joined(pieces, pieces.Where(p => p.Motion == null).ToList(), NameOf(file, s));
            else if (pieces.Count > MaxParts && again == null)
            {
                int before = pieces.Count, movers = pieces.Count(p => p.Motion != null);
                var small = pieces.Where(p => p.Motion == null).OrderBy(p => p.Size).Take(System.Math.Max(0, before - MaxParts + 1)).ToList();
                pieces = Joined(pieces, small, "Small parts");
                if (pieces.Count < before) Note($"The model has {before:N0} parts. The {small.Count:N0} smallest came in as one, \"Small parts\".");
            }

            Lighten(pieces, most, file != null, Note, again);

            // A model made far from its file's middle comes in on the plane's middle; any other keeps its place.
            var all = Box(pieces);
            var centre = (all.min + all.max) / 2; var half = (all.max - all.min) / 2;
            var shift = again != null ? again.Middle : System.Math.Abs(centre.X) > half.X || System.Math.Abs(centre.Y) > half.Y || System.Math.Abs(centre.Z) > half.Z ? centre : Vec3.Zero;

            var ids = Palette(s, pieces, placed, Note);
            for (int i = 0; i < pieces.Count; i++) pieces[i].Id = "model" + (i + 1);
            foreach (var p in pieces)
            {
                var (min, max) = ShapeMesh.Bounds(p.Mesh.Vertices);
                var at = (min + max) / 2;
                for (int i = 0; i < p.Mesh.Vertices.Count; i++) p.Mesh.Vertices[i] -= at;
                var shape = new ShapeSpec { Id = p.Id, Name = p.Name, Position = Round(at - shift), Source = "model" };
                // Its materials: one for the whole part, or a list with a number for each face.
                var used = p.Mesh.FaceMaterials!.Select(m => ids.TryGetValue(m, out var id) ? id : null).ToList();
                var table = used.Distinct().ToList();
                bool pictured = placed.Materials.Any(m => m.Pictures().Any() && table.Contains(m.Id));
                if (!pictured) p.Mesh.FaceUvs = null;
                if (table.Count == 1) { shape.MaterialId = table[0]; p.Mesh.FaceMaterials = null; }
                else { shape.MaterialIds = table; var slot = table.Select((id, k) => (id: id ?? "", k)).ToDictionary(x => x.id, x => x.k); p.Mesh.FaceMaterials = used.Select(id => slot[id ?? ""]).ToList(); }
                p.Mesh.WriteTo(shape);
                if (p.Motion != null)
                {
                    shape.Motion = p.Motion;
                    shape.Motion.Pivot = Round(Vec3.FromArray(shape.Motion.Pivot) - shift);
                    if (p.Under >= 0)
                    {
                        var on = pieces.FirstOrDefault(q => q != p && q.Mover == p.Under);
                        if (on != null) shape.Motion.AttachedTo = on.Id;
                        else Note($"\"{p.Name}\" also moves along with \"{Label(s, p.Under)}\", which has nothing to see of its own; it only makes its own movement.");
                    }
                }
                if (file != null) shape.ModelRef = new ModelRef
                {
                    File = file, Node = p.Node, Units = o.Units, Up = axes.Up, Forward = axes.Forward, Name = name, Scale = axes.Scale, Middle = shift.Length > 0 ? shift.ToArray() : null,
                    Fix = fix != null && fix.Count > 0 ? fix.ToList() : null, Nodes = p.Nodes, Limit = p.Limit, At = (double[])shape.Position.Clone(), Print = Print(shape),
                };
                placed.Triangles += ShapeMesh.TriangleCount(p.Mesh.Faces);
                placed.Shapes.Add(shape);
            }
            return placed;
        }

        /// <summary>A short mark of a shape's corners and faces, to see later whether they were changed.</summary>
        internal static string Print(ShapeSpec s)
        {
            var text = new System.Text.StringBuilder();
            foreach (var v in s.Vertices) foreach (var x in v) text.Append((long)System.Math.Round(x * 1e4)).Append(' ');
            foreach (var f in s.Faces) { foreach (int i in f) text.Append(i).Append(' '); text.Append(';'); }
            return BuilderJson.Sha1(text.ToString()).Substring(0, 12);
        }

        /// <summary>Fewer triangles where there are too many, the same share off every part.</summary>
        private static void Lighten(List<Piece> pieces, int most, bool kept, Action<string> note, Again? again)
        {
            var had = pieces.Select(p => ShapeMesh.TriangleCount(p.Mesh.Faces)).ToArray();
            long all = had.Sum(h => (long)h);
            int Share(int i) => again != null ? System.Math.Min(ShapeMesh.MaxTriangles, again.Limit(pieces[i].Node >= 0 ? pieces[i].Node : pieces[i].Nodes?.FirstOrDefault() ?? -1) ?? int.MaxValue) : System.Math.Min(ShapeMesh.MaxTriangles, most > 0 && all > most ? System.Math.Max(12, (int)((long)had[i] * most / all)) : int.MaxValue);
            Parallel.For(0, pieces.Count, i => { if (had[i] > Share(i)) { pieces[i].Limit = Share(i); pieces[i].Mesh = MeshSimplifier.Reduce(pieces[i].Mesh, Share(i)); } });
            long now = pieces.Sum(p => (long)ShapeMesh.TriangleCount(p.Mesh.Faces));
            if (now < all) note($"It came in with {now:N0} of its {all:N0} triangles." + (kept ? " The full model stays in the plane's file." : ""));
        }

        /// <summary>How wide, high and long the whole model is in the plane's axes (m).</summary>
        public static double[] Size(ModelScene s, ModelAxes axes)
        {
            Vec3 min = new Vec3(double.MaxValue, double.MaxValue, double.MaxValue), max = -min;
            for (int n = 0; n < s.Nodes.Count; n++)
            {
                if (!(s.Nodes[n].Mesh is ModelMesh mesh)) continue;
                var m = Mat4.Multiply(axes.Matrix, s.World(n));
                foreach (var f in mesh.Faces) foreach (int i in f) { var p = Mat4.Apply(m, mesh.Points[i]); min = Vec3.Min(min, p); max = Vec3.Max(max, p); }
            }
            return max.X < min.X ? new double[3] : Round(max - min);
        }

        private static double[] Round(Vec3 v) => v.ToArray().Select(x => System.Math.Round(x, 5) + 0.0).ToArray();

        private static (Vec3 min, Vec3 max) Box(List<Piece> pieces)
        {
            var (min, max) = ShapeMesh.Bounds(pieces[0].Mesh.Vertices);
            foreach (var p in pieces.Skip(1)) { var (a, b) = ShapeMesh.Bounds(p.Mesh.Vertices); min = Vec3.Min(min, a); max = Vec3.Max(max, b); }
            return (min, max);
        }

        internal static string Label(ModelScene s, int node)
        {
            var name = (s.Nodes[node].Name ?? "").Trim();
            if (name.Length > 80) name = name.Substring(0, 80);
            return name.Length > 0 ? name : "Part " + (node + 1);
        }

        private static string NameOf(string? file, ModelScene s)
        {
            int root = s.Nodes.FindIndex(n => n.Parent < 0 && n.Name.Trim().Length > 0);
            return s.Nodes.Count(n => n.Parent < 0) == 1 && root >= 0 ? Label(s, root) : "Model";
        }

        /// <summary>A node's mesh in the plane's axes, at its place, its corners joined and mirrored parts turned right side out.</summary>
        internal static PolyMesh InPlace(ModelScene s, int node, double[] toPlane)
        {
            var mesh = s.Nodes[node].Mesh!;
            var m = Mat4.Multiply(toPlane, s.World(node));
            bool mirrored = Mat4.Det3(m) < 0;
            var poly = new PolyMesh { FaceMaterials = new List<int>(), FaceUvs = mesh.FaceUvs == null ? null : new List<double[]?>() };
            // Corners at one place become one point: files split them wherever the shading or the picture breaks.
            var at = new Dictionary<(long, long, long), int>();
            var map = new int[mesh.Points.Count];
            for (int i = 0; i < map.Length; i++)
            {
                var p = Mat4.Apply(m, mesh.Points[i]);
                var key = ((long)System.Math.Round(p.X * 1e5), (long)System.Math.Round(p.Y * 1e5), (long)System.Math.Round(p.Z * 1e5));
                if (!at.TryGetValue(key, out map[i])) { at[key] = map[i] = poly.Vertices.Count; poly.Vertices.Add(p); }
            }
            for (int f = 0; f < mesh.Faces.Count; f++)
            {
                var corners = mesh.Faces[f];
                var uv = mesh.FaceUvs?[f];
                // (Corners that became one count once.)
                var keep = Enumerable.Range(0, corners.Length).Where(k => map[corners[k]] != map[corners[(k + 1) % corners.Length]]).ToList();
                if (keep.Count < 3 || keep.Select(k => map[corners[k]]).Distinct().Count() < keep.Count) continue;
                if (mirrored) keep.Reverse();
                poly.Faces.Add(keep.Select(k => map[corners[k]]).ToArray());
                poly.FaceMaterials.Add(mesh.FaceMaterials[f]);
                poly.FaceUvs?.Add(uv == null ? null : keep.SelectMany(k => uv[k].Take(2)).ToArray());
            }
            return poly;
        }

        /// <summary>The pieces with some of them made into one, which takes the place of the first.</summary>
        private static List<Piece> Joined(List<Piece> pieces, List<Piece> some, string name)
        {
            if (some.Count < 2) return pieces;
            var one = new Piece { Name = name, Nodes = some.SelectMany(p => p.Nodes ?? new List<int> { p.Node }).ToList(), Mesh = new PolyMesh { FaceMaterials = new List<int>() } };
            if (some.Any(p => p.Mesh.FaceUvs != null)) one.Mesh.FaceUvs = new List<double[]?>();
            foreach (var p in some)
            {
                int first = one.Mesh.Vertices.Count;
                one.Mesh.Vertices.AddRange(p.Mesh.Vertices);
                one.Mesh.Faces.AddRange(p.Mesh.Faces.Select(f => f.Select(i => i + first).ToArray()));
                one.Mesh.FaceMaterials!.AddRange(p.Mesh.FaceMaterials!);
                one.Mesh.FaceUvs?.AddRange(p.Mesh.FaceUvs ?? Enumerable.Repeat<double[]?>(null, p.Mesh.Faces.Count));
            }
            var gone = new HashSet<Piece>(some);
            int place = pieces.FindIndex(gone.Contains);
            var left = pieces.Take(place).ToList();
            left.Add(one);
            left.AddRange(pieces.Skip(place).Where(p => !gone.Contains(p)));
            return left;
        }

        /// <summary>The model's materials as palette entries with their pictures; gives the entry's id for each of the file's materials in use.</summary>
        private static Dictionary<int, string> Palette(ModelScene s, List<Piece> pieces, PlacedModel placed, Action<string> note)
        {
            var unfit = Unfit(s).ToDictionary(u => u.Image);
            var names = new Dictionary<int, string?>();
            string? Name(int image)
            {
                if (image < 0 || image >= s.Images.Count) return null;
                if (names.TryGetValue(image, out var known)) return known;
                if (unfit.TryGetValue(image, out var u)) { note($"The picture \"{u.Name}\" {u.Why}, so it was left out."); return names[image] = null; }
                var bytes = s.Images[image].Bytes;
                var name = BuilderJson.Sha1(bytes) + "." + Decals.Kind(bytes);
                if (!placed.Images.ContainsKey(name))
                {
                    if (placed.Images.Count >= MaterialDef.MaxPictures) { note($"A plane's materials can have up to {MaterialDef.MaxPictures} pictures; the rest were left out."); return names[image] = null; }
                    placed.Images[name] = bytes;
                }
                return names[image] = name;
            }

            // Faces by material, the most used first: those keep their own entry when there are too many.
            var faces = pieces.SelectMany(p => p.Mesh.FaceMaterials!).Where(m => m >= 0 && m < s.Materials.Count).GroupBy(m => m).ToDictionary(g => g.Key, g => g.Count());
            var defs = new List<(MaterialDef def, int count)>();
            var entry = new Dictionary<int, int>();
            foreach (int m in faces.Keys.OrderBy(k => k))
            {
                var def = Look(s.Materials[m], Name);
                int same = defs.FindIndex(d => d.def.Name == def.Name && DesignMaterials.IndexOf(new List<MaterialDef> { d.def }, def) == 0);
                if (same < 0) { same = defs.Count; defs.Add((def, 0)); }
                defs[same] = (defs[same].def, defs[same].count + faces[m]);
                entry[m] = same;
            }
            var keep = Enumerable.Range(0, defs.Count).OrderByDescending(i => defs[i].def.Pictures().Any()).ThenByDescending(i => defs[i].count).ThenBy(i => i).Take(MaxMaterials).OrderBy(i => i).ToList();
            var stand = Enumerable.Range(0, defs.Count).ToDictionary(i => i, i => keep.Contains(i) ? i : keep.OrderBy(k => Apart(defs[k].def, defs[i].def)).First());
            if (keep.Count < defs.Count) note($"The model has {defs.Count:N0} materials. The most used {MaxMaterials} came in, and the others took the nearest colour.");
            foreach (int i in keep)
            {
                defs[i].def.Id = null;
                defs[i].def.Id = "m" + BuilderJson.Sha1(OplanePackage.ToJson(defs[i].def)).Substring(0, 12);
                placed.Materials.Add(defs[i].def);
            }
            return entry.ToDictionary(e => e.Key, e => defs[stand[e.Value]].def.Id!);
        }

        private static MaterialDef Look(ModelMaterial m, Func<int, string?> picture)
        {
            var name = (m.Name ?? "").Trim();
            if (name.Length > 60) name = name.Substring(0, 60);
            double Unit(double v) => double.IsNaN(v) ? 0 : System.Math.Round(System.Math.Max(0, System.Math.Min(1, v)), 4);
            var def = new MaterialDef
            {
                Name = name.Length > 0 ? name : "Material", Color = m.Color.Take(3).Select(Unit).Concat(new[] { 1.0 }).ToArray(),
                Metallic = Unit(m.Metallic), Smoothness = Unit(1 - m.Roughness), Skin = SkinTexture.Smooth,   // (as it was made: no panel lines on top)
                Picture = picture(m.ColorImage), NormalPicture = picture(m.NormalImage), MetalPicture = picture(m.MetalRoughImage), GlowPicture = picture(m.GlowImage),
            };
            double clear = m.Color.Length > 3 ? Unit(m.Color[3]) : 1, glow = m.Glow.Length > 2 ? m.Glow.Take(3).Max() : 0;
            if (m.SeeThrough && clear < 0.98) { def.Kind = MaterialDef.Glass; def.Color[3] = clear; def.Skin = null; }
            else if (glow > 0.2 && def.GlowPicture == null && m.GlowImage < 0 && def.Picture == null) { def.Kind = MaterialDef.Light; def.Color = m.Glow.Take(3).Select(Unit).Concat(new[] { 1.0 }).ToArray(); def.Skin = null; }
            return def;
        }

        /// <summary>How different two materials look.</summary>
        private static double Apart(MaterialDef a, MaterialDef b)
        {
            double d = 0;
            for (int i = 0; i < 3; i++) d += (a.Color[i] - b.Color[i]) * (a.Color[i] - b.Color[i]);
            d += 0.25 * (a.Metallic - b.Metallic) * (a.Metallic - b.Metallic) + 0.25 * (a.Smoothness - b.Smoothness) * (a.Smoothness - b.Smoothness);
            return d + (a.Kind == b.Kind ? 0 : 10) + (DesignMaterials.SamePictures(a, b) ? 0 : 3);
        }
    }
}
