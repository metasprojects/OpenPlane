using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;

namespace OpenPlane.Core.Builder.Models
{
    /// <summary>What a changed model file changes in the plane.</summary>
    public sealed class Refreshed
    {
        /// <summary>The parts from the file as they should be now, under their own ids.</summary>
        public List<ShapeSpec> Shapes { get; } = new List<ShapeSpec>();
        /// <summary>Parts that are new in the file, with ids of their own (<see cref="PlacedModel"/>).</summary>
        public List<ShapeSpec> New { get; } = new List<ShapeSpec>();
        /// <summary>Ids of the parts that are gone from the file.</summary>
        public List<string> Removed { get; } = new List<string>();
        /// <summary>Palette entries that changed (under the plane's ids), and new ones (under ids of their own).</summary>
        public List<MaterialDef> Materials { get; } = new List<MaterialDef>();
        public List<MaterialDef> NewMaterials { get; } = new List<MaterialDef>();
        public Dictionary<string, byte[]> Images { get; set; } = new Dictionary<string, byte[]>();
        /// <summary>The wings and legs whose model has another shape now.</summary>
        public List<string> Refit { get; } = new List<string>();
        public List<string> Notes { get; } = new List<string>();
        public int Changed { get; set; }
        public string Message { get; set; } = "";
    }

    /// <summary>
    /// A model file that was changed in its own program, brought up to date in the plane. Three things are compared: the file as it came in,
    /// the file now, and the plane. What differs between the first and the plane, the player did, and it stays.
    /// </summary>
    public static class ModelRefresh
    {
        public static Refreshed Run(PlaneSpec spec, string old, ModelScene was, ModelScene now, string file, string? name = null)
        {
            var r = new Refreshed(); void Note(string text) { if (!r.Notes.Contains(text)) r.Notes.Add(text); }
            var mine = (spec.Shapes ?? new List<ShapeSpec>()).Where(s => s?.ModelRef?.File == old).ToList();
            if (mine.Count == 0) throw new MeshOpException("No part of this plane is from that model.");
            var first = mine[0].ModelRef!; name ??= first.Name;
            var ask = new ImportOptions { Units = first.Units, Up = first.Up, Forward = first.Forward, Scale = first.Scale };
            ask.Scale ??= ModelAxes.For(was, ask).Scale;
            if (first.Fix is { Count: > 0 } fix) { was = ModelCheck.Fix(was, fix); now = ModelCheck.Fix(now, fix); }

            // Which part is which: by its path of names, else by a name there is once, else (renamed) by its shape.
            var map = Match(was, now);
            var known = new HashSet<int>(Meshes(was)); var taken = new HashSet<int>(known.Where(map.ContainsKey).Select(n => map[n]));
            var fresh = Meshes(now).Where(n => !taken.Contains(n)).ToList();
            bool whole = mine.All(s => s.ModelRef!.Node < 0 || s.Motion != null) && mine.Any(s => s.ModelRef!.Node < 0);

            // Both files as the plane gets them, read the same way.
            var limits = new Dictionary<int, int>(); double share = 1;
            foreach (var s in mine)
                if (s.ModelRef!.Limit is int l && s.ModelRef.Node >= 0 && s.ModelRef.Node < was.Nodes.Count && map.TryGetValue(s.ModelRef.Node, out int to))
                { limits[to] = l; share = System.Math.Min(share, l / (double)System.Math.Max(1, ShapeMesh.TriangleCount(was.Nodes[s.ModelRef.Node].Mesh?.Faces ?? new List<int[]>()))); }
            var middle = first.Middle is { Length: 3 } m0 ? Vec3.FromArray(m0) : Vec3.Zero;
            var singles = mine.Where(s => s.ModelRef!.Node >= 0).Select(s => s.ModelRef!.Node).Distinct().Where(known.Contains).ToList();
            var before = singles.Count == 0 ? new PlacedModel() : ModelPlace.Place(was, singles, ask, file: old, again: new ModelPlace.Again { Middle = middle });
            var want = singles.Where(map.ContainsKey).Select(n => map[n]).Concat(whole ? Enumerable.Empty<int>() : fresh).Distinct().ToList();
            var after = want.Count == 0 ? new PlacedModel() : ModelPlace.Place(now, want, ask, file: file, name: name, fix: first.Fix, again: new ModelPlace.Again
            {
                Middle = middle, Limit = n => limits.TryGetValue(n, out int l) ? l : share < 1 && fresh.Contains(n) ? System.Math.Max(12, (int)(share * ShapeMesh.TriangleCount(now.Nodes[n].Mesh!.Faces))) : (int?)null,
            });
            var joined = new Dictionary<ShapeSpec, (ShapeSpec was, ShapeSpec now)>();
            foreach (var s in mine.Where(s => s.ModelRef!.Node < 0))
            {
                var parts = s.ModelRef!.Nodes ?? Meshes(was).Where(n => !singles.Contains(n)).ToList(); var still = parts.Where(known.Contains).ToList();
                var next = still.Where(map.ContainsKey).Select(n => map[n]).Concat(whole ? fresh : Enumerable.Empty<int>()).Distinct().ToList(); if (still.Count == 0 || next.Count == 0) continue;
                var a = ModelPlace.Place(was, still, ask, true, old, again: new ModelPlace.Again { Middle = middle }); int? most = s.ModelRef.Limit;
                var b = ModelPlace.Place(now, next, ask, true, file, name: name, fix: first.Fix, again: new ModelPlace.Again { Middle = middle, Limit = _ => most });
                before.Materials.AddRange(a.Materials); after.Materials.AddRange(b.Materials); foreach (var (k, v) in b.Images) after.Images[k] = v;
                joined[s] = (a.Shapes[0], b.Shapes[0]); joined[s].now.ModelRef!.Nodes ??= next; joined[s].now.ModelRef!.Node = -1;
            }
            foreach (var n in after.Notes.Except(before.Notes)) if (!n.StartsWith("It came in with", StringComparison.Ordinal)) Note(n);
            r.Images = after.Images;
            var oldOf = before.Shapes.ToDictionary(s => s.ModelRef!.Node); var newOf = after.Shapes.ToDictionary(s => s.ModelRef!.Node);
            (ShapeSpec? was, ShapeSpec? now) Pair(ShapeSpec s) => joined.TryGetValue(s, out var j) ? j : s.ModelRef!.Node < 0 ? (null, null)
                : (oldOf.TryGetValue(s.ModelRef.Node, out var a) ? a : null, map.TryGetValue(s.ModelRef.Node, out int to) && newOf.TryGetValue(to, out var b) ? b : null);

            var (ids, oldIds) = Palette(spec, mine, Pair, was, now, before, after, r, Note);
            string? Id(string? id) => id != null && ids.TryGetValue(id, out var x) ? x : id;
            var planeId = new Dictionary<string, string>(); foreach (var s in mine) if (Pair(s).now is ShapeSpec n && !joined.ContainsKey(s) && !planeId.ContainsKey(n.Id)) planeId[n.Id] = s.Id;

            var kept = new List<string>();
            foreach (var cur in mine)
            {
                var (o, n) = Pair(cur); var had = cur.ModelRef!;
                bool edited = cur.Recipe != null || (had.Print != null && ModelPlace.Print(cur) != had.Print);
                if (n == null)
                {
                    if (cur.Covers != null) Note($"\"{cur.Name}\" is gone from the file. It stays here, because a working part wears it.");
                    else if (edited) Note($"\"{cur.Name}\" is gone from the file. It stays here, because you edited it.");
                    else r.Removed.Add(cur.Id);
                    continue;
                }
                var next = cur.Copy(); next.ModelRef = n.ModelRef; bool changed = false;
                var was0 = Vec3.FromArray(had.At ?? o?.Position ?? cur.Position); var at = Vec3.FromArray(n.Position);
                // Where a point of the file is once the player has moved, turned and scaled the part.
                var q = FuselageLoft.Rotation(cur.RotationDeg); var k = cur.Scale is { Length: >= 3 } ks ? ks : new double[] { 1, 1, 1 }; var here = Vec3.FromArray(cur.Position);
                Vec3 On(Vec3 p) { var d = p - was0; return here + q * new Vec3(d.X * k[0], d.Y * k[1], d.Z * k[2]); }
                bool shape = had.Print != null ? n.ModelRef!.Print != had.Print : o == null || ModelPlace.Print(o) != n.ModelRef!.Print; bool moved = (at - was0).Length > 2e-5;
                if (edited && (shape || moved)) { kept.Add(cur.Name); next.ModelRef = Same(n.ModelRef!, had); shape = moved = false; }
                if (shape) { next.Vertices = n.Vertices; next.Faces = n.Faces; next.FaceUvs = n.FaceUvs; changed = true; }
                if (moved) { next.Position = Five(On(at)); changed = true; }
                changed |= Paint(cur, next, o, n, shape, edited, Id, x => x != null && oldIds.TryGetValue(x, out var y) ? y : x);
                if (cur.Covers == null && Alike(cur.Motion, o?.Motion, On, q))
                {
                    next.Motion = Turned(n.Motion, On, q, planeId);
                    changed |= !Alike(next.Motion, cur.Motion, p => p, Quat.Identity);
                    if (cur.Motion != null && next.Motion != null && next.Motion.AttachedTo == null) next.Motion.AttachedTo = cur.Motion.AttachedTo;
                }
                if (shape && cur.Covers != null && !r.Refit.Contains(cur.Covers.Part)) r.Refit.Add(cur.Covers.Part);
                if (changed) r.Changed++;
                r.Shapes.Add(next);
            }
            if (kept.Count > 0) Note($"You edited the shape of {Names(kept)} here, so {(kept.Count == 1 ? "it was" : "they were")} left as {(kept.Count == 1 ? "it is" : "they are")}.");
            foreach (int n in whole ? new List<int>() : fresh)
                if (newOf.TryGetValue(n, out var s))
                {
                    var add = s.Copy(); add.MaterialId = Id(s.MaterialId); add.MaterialIds = s.MaterialIds?.Select(Id).ToList();
                    if (add.Motion?.AttachedTo is string to && planeId.TryGetValue(to, out var hangs)) { add.Motion = add.Motion.Clone(); add.Motion.AttachedTo = hangs; }
                    r.New.Add(add);
                }

            var said = new List<string>(); string Parts(int c) => c == 1 ? "1 part" : $"{c:N0} parts";
            if (r.Changed > 0) said.Add(Parts(r.Changed) + " changed"); if (r.New.Count > 0) said.Add(Parts(r.New.Count) + " new"); if (r.Removed.Count > 0) said.Add(Parts(r.Removed.Count) + " gone"); if (r.Materials.Count > 0) said.Add(r.Materials.Count == 1 ? "1 colour or picture new" : $"{r.Materials.Count} colours or pictures new");
            r.Message = said.Count > 0 ? $"\"{name ?? "The model"}\" is up to date: {string.Join(", ", said)}." : $"Nothing you can see here has changed in \"{name ?? "the model"}\".";
            return r;
        }

        private static List<int> Meshes(ModelScene s) => Enumerable.Range(0, s.Nodes.Count).Where(n => s.Nodes[n].Mesh is { } m && m.Faces.Count > 0).ToList();

        private static string Names(List<string> names) => names.Count > 4 ? $"{names.Count} parts" : string.Join(", ", names.Select(n => $"\"{n}\""));

        private static double[] Five(Vec3 v) => v.ToArray().Select(x => System.Math.Round(x, 5) + 0.0).ToArray();

        /// <summary>The new file and part, but still marked as edited by the player.</summary>
        private static ModelRef Same(ModelRef now, ModelRef had)
            => new ModelRef { File = now.File, Node = now.Node, Units = now.Units, Up = now.Up, Forward = now.Forward, Name = now.Name, Scale = now.Scale, Middle = now.Middle, Fix = now.Fix, Nodes = now.Nodes, Limit = now.Limit, At = now.At, Print = had.Print };

        private static Dictionary<int, int> Match(ModelScene was, ModelScene now)
        {
            static Dictionary<int, string> Paths(ModelScene s)
            {
                var path = new Dictionary<int, string>(); var used = new Dictionary<string, int>();
                string Of(int n, int guard)
                {
                    if (path.TryGetValue(n, out var p)) return p;
                    int up = s.Nodes[n].Parent; p = (up >= 0 && guard < 256 ? Of(up, guard + 1) + "/" : "") + ModelPlace.Label(s, n);
                    used[p] = used.TryGetValue(p, out int c) ? c + 1 : 1; return path[n] = used[p] > 1 ? p + "#" + used[p] : p;
                }
                for (int n = 0; n < s.Nodes.Count; n++) Of(n, 0);
                return path;
            }
            var map = new Dictionary<int, int>(); var a = Paths(was); var there = Paths(now).ToDictionary(p => p.Value, p => p.Key); var done = new HashSet<int>();
            void Is(int x, int y) { map[x] = y; done.Add(y); }
            bool Mesh(ModelScene s, int n) => s.Nodes[n].Mesh is { } m && m.Faces.Count > 0;
            foreach (var (n, p) in a) if (there.TryGetValue(p, out int to) && Mesh(was, n) == Mesh(now, to)) Is(n, to);
            void By(Func<ModelScene, int, string> what)
            {
                Dictionary<string, List<int>> Left(ModelScene s, Func<int, bool> free) => Meshes(s).Where(free).GroupBy(n => what(s, n)).ToDictionary(g => g.Key, g => g.ToList());
                var x = Left(was, n => !map.ContainsKey(n)); var y = Left(now, n => !done.Contains(n));
                foreach (var (key, ns) in x) if (ns.Count == 1 && y.TryGetValue(key, out var ms) && ms.Count == 1) Is(ns[0], ms[0]);
            }
            By(ModelPlace.Label);
            By((s, n) => { var m = s.Nodes[n].Mesh!; return m.Faces.Count + " " + BuilderJson.Sha1(string.Join(" ", m.Points.Select(p => $"{System.Math.Round(p.X, 3)},{System.Math.Round(p.Y, 3)},{System.Math.Round(p.Z, 3)}"))); });
            return map;
        }

        // ------------------------------------------------------------ colours

        /// <summary>For each material of the new file, the plane's palette entry for it (or its own id, for a new one); and the same for the old file's.</summary>
        private static (Dictionary<string, string> now, Dictionary<string, string> was) Palette(PlaneSpec spec, List<ShapeSpec> mine, Func<ShapeSpec, (ShapeSpec? was, ShapeSpec? now)> pair, ModelScene was, ModelScene now, PlacedModel before, PlacedModel after, Refreshed r, Action<string> note)
        {
            // Which palette entry each of the old file's materials became: what most parts have in its place.
            var votes = new Dictionary<string, Dictionary<string, int>>();
            foreach (var s in mine)
            {
                if (!(pair(s).was is ShapeSpec o)) continue;
                var a = o.MaterialIds ?? new List<string?> { o.MaterialId }; var b = s.MaterialIds != null && s.MaterialId == null ? s.MaterialIds : new List<string?> { s.MaterialId };
                if (a.Count != b.Count) continue;
                for (int i = 0; i < a.Count; i++)
                    if (a[i] != null && b[i] != null) { if (!votes.TryGetValue(a[i]!, out var v)) votes[a[i]!] = v = new Dictionary<string, int>(); v[b[i]!] = v.TryGetValue(b[i]!, out int c) ? c + 1 : 1; }
            }
            string Raw(ModelScene s, string name) => string.Join("|", s.Materials.Where(m => Named(m.Name) == name).Select(m => string.Join(",", m.Color.Concat(m.Glow).Append(m.Metallic).Append(m.Roughness).Select(x => System.Math.Round(x, 3))) + m.SeeThrough
                + string.Join(",", new[] { m.ColorImage, m.NormalImage, m.MetalRoughImage, m.GlowImage }.Select(i => i >= 0 && i < s.Images.Count ? BuilderJson.Sha1(s.Images[i].Bytes) : "-"))).OrderBy(x => x, StringComparer.Ordinal));
            static string Named(string? n) { var t = (n ?? "").Trim(); if (t.Length > 60) t = t.Substring(0, 60); return t.Length > 0 ? t : "Material"; }

            // (One that still has the material's name, before one the player picked for some part.)
            string? NameOf(string id) => (spec.Materials ?? new List<MaterialDef>()).FirstOrDefault(m => m.Id == id)?.Name;
            var oldIds = votes.ToDictionary(v => v.Key, v => v.Value.OrderByDescending(x => NameOf(x.Key) == before.Materials.FirstOrDefault(m => m.Id == v.Key)?.Name).ThenByDescending(x => x.Value).First().Key); var ids = new Dictionary<string, string>(); var used = new HashSet<string>();
            foreach (var d in after.Materials.GroupBy(m => m.Id).Select(g => g.First()))
            {
                var o = before.Materials.FirstOrDefault(m => m.Id == d.Id) ?? before.Materials.FirstOrDefault(m => m.Name == d.Name && !used.Contains(m.Id!));
                string? mineId = o != null && oldIds.TryGetValue(o.Id!, out var v) ? v : null;
                var cur = mineId == null ? null : (spec.Materials ?? new List<MaterialDef>()).FirstOrDefault(m => m.Id == mineId);
                if (o != null) used.Add(o.Id!);
                if (o == null || cur == null) { ids[d.Id!] = mineId ?? d.Id!; if (mineId == null && r.NewMaterials.All(m => m.Id != d.Id)) r.NewMaterials.Add(d); continue; }
                ids[d.Id!] = mineId!;
                if (Raw(was, d.Name) == Raw(now, d.Name)) continue;
                bool Swapped(string? file, string? here) => file != null && file != here;
                bool byHand = cur.Kind != o.Kind || cur.Finish != o.Finish || (cur.Skin ?? "") != (o.Skin ?? "") || System.Math.Abs(cur.Metallic - o.Metallic) > 0.005 || System.Math.Abs(cur.Smoothness - o.Smoothness) > 0.005
                    || cur.Color.Zip(o.Color, (x, y) => System.Math.Abs(x - y)).Any(x => x > 0.004) || Swapped(o.Picture, cur.Picture) || Swapped(o.NormalPicture, cur.NormalPicture) || Swapped(o.MetalPicture, cur.MetalPicture) || Swapped(o.GlowPicture, cur.GlowPicture);
                if (byHand) { note($"You changed the material \"{cur.Name}\" here, so it stays as you made it."); continue; }
                var next = BuilderJson.Clone(d); next.Id = mineId; r.Materials.Add(next);
            }
            return (ids, oldIds);
        }

        /// <summary>The part's materials: the player's own choice stays, else the file's. True when what is seen changes.</summary>
        private static bool Paint(ShapeSpec cur, ShapeSpec next, ShapeSpec? o, ShapeSpec n, bool shape, bool edited, Func<string?, string?> id, Func<string?, string?> oldId)
        {
            var table = n.MaterialIds?.Select(id).ToList(); var one = id(n.MaterialId);
            bool byHand = o == null || (o.MaterialIds != null ? cur.MaterialId != null || cur.MaterialIds == null || !cur.MaterialIds.SequenceEqual(o.MaterialIds.Select(oldId)) : cur.MaterialId != oldId(o.MaterialId));
            if (edited || (byHand && !shape)) return false;
            next.MaterialIds = table; next.FaceMaterials = n.FaceMaterials;
            next.MaterialId = byHand && cur.MaterialId != null ? cur.MaterialId : one;
            return next.MaterialId != cur.MaterialId || !(next.MaterialIds ?? new List<string?>()).SequenceEqual(cur.MaterialIds ?? new List<string?>());
        }

        // ------------------------------------------------------------ movement

        private static MotionDef? Turned(MotionDef? m, Func<Vec3, Vec3> on, Quat q, Dictionary<string, string> planeId)
        {
            if (m == null) return null;
            var c = m.Clone(); c.Pivot = Five(on(Vec3.FromArray(m.Pivot))); c.Axis = Five(q * Vec3.FromArray(m.Axis));
            c.AttachedTo = m.AttachedTo != null && planeId.TryGetValue(m.AttachedTo, out var to) ? to : null; return c;
        }

        /// <summary>True when the plane's movement is still the file's (moved along with the part).</summary>
        private static bool Alike(MotionDef? mine, MotionDef? file, Func<Vec3, Vec3> on, Quat q)
        {
            if (mine == null || file == null) return mine == null && file == null;
            return mine.Driver == file.Driver && mine.Slide == file.Slide && mine.Reverse == file.Reverse && System.Math.Abs(mine.Amount - file.Amount) < 0.01 && System.Math.Abs(mine.From - file.From) < 0.001 && System.Math.Abs(mine.To - file.To) < 0.001
                && System.Math.Abs(mine.Seconds - file.Seconds) < 0.01 && (Vec3.FromArray(mine.Axis) - q * Vec3.FromArray(file.Axis)).Length < 0.002 && (Vec3.FromArray(mine.Pivot) - on(Vec3.FromArray(file.Pivot))).Length < 0.002;
        }
    }
}
