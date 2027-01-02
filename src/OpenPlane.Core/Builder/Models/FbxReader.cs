using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;

namespace OpenPlane.Core.Builder.Models
{
    /// <summary>
    /// .fbx models (Blender, Maya, 3ds Max, Unreal, Unity and most model shops) as a <see cref="ModelScene"/>: parts with their places,
    /// materials with their pictures, and clips. Written from the file's own structure; it needs nothing of Autodesk's.
    /// </summary>
    public static class FbxReader
    {
        private const double Second = 46186158000.0;
        private const int MostMoments = 2000;

        public static ModelScene Read(byte[] data, Func<string, byte[]?>? neighbour = null) => new Work(FbxFile.Read(data).root, neighbour).Run();

        private sealed class Work
        {
            private readonly FbxRecord _root; private readonly Func<string, byte[]?>? _neighbour; private readonly ModelScene _s = new ModelScene();
            private readonly Dictionary<long, FbxRecord> _byId = new Dictionary<long, FbxRecord>();
            private readonly Dictionary<long, List<(long child, string way)>> _under = new Dictionary<long, List<(long, string)>>();
            private readonly Dictionary<long, int> _nodeOf = new Dictionary<long, int>(), _materialOf = new Dictionary<long, int>(), _pictureOf = new Dictionary<long, int>();
            private readonly Dictionary<long, Props> _props = new Dictionary<long, Props>();
            private readonly bool _blender; private int _triangles;

            public Work(FbxRecord root, Func<string, byte[]?>? neighbour)
            {
                _root = root; _neighbour = neighbour;
                var maker = (_root["Creator"]?.Text(0) ?? "") + " " + (_root["FBXHeaderExtension"]?["Creator"]?.Text(0) ?? ""); _blender = maker.IndexOf("Blender", StringComparison.OrdinalIgnoreCase) >= 0;
            }

            public ModelScene Run()
            {
                foreach (var r in _root["Objects"]?.Inside ?? new List<FbxRecord>()) if (r.Values.Count > 0) _byId[r.Whole(0)] = r;
                foreach (var c in _root["Connections"]?.All("C") ?? Enumerable.Empty<FbxRecord>())
                {
                    if (!_under.TryGetValue(c.Whole(2), out var l)) _under[c.Whole(2)] = l = new List<(long, string)>();
                    l.Add((c.Whole(1), c.Text(0) == "OP" ? c.Text(3) : ""));
                }
                var axes = new Props(_root["GlobalSettings"]);
                _s.ZUp = (int)axes.One("UpAxis", 1) == 2; _s.UnitMetres = axes.One("UnitScaleFactor", 1) / 100;
                if (!(_s.UnitMetres > 1e-6 && _s.UnitMetres < 1e6)) _s.UnitMetres = 0;

                foreach (var (id, _) in Under(0)) Model(id, -1, 0);
                // (Some programs leave the link to the top out.)
                foreach (var r in _byId.Where(r => r.Value.Name == "Model" && !_nodeOf.ContainsKey(r.Key)).ToList()) if (!_under.Any(u => u.Key != 0 && _byId.TryGetValue(u.Key, out var p) && p.Name == "Model" && u.Value.Any(c => c.child == r.Key))) Model(r.Key, -1, 0);
                if (_s.Nodes.All(n => n.Mesh == null)) throw new MeshOpException(_byId.Values.Any(r => r.Name == "Geometry" && r.Text(2).StartsWith("Nurbs", StringComparison.Ordinal))
                    ? "This .fbx file only has smooth CAD surfaces (NURBS), not a mesh. Convert them to polygons in the program it was made in, then export again." : "There is no 3D shape in this .fbx file.");
                if (_byId.Values.Any(r => r.Name == "Deformer" && r.Text(2) == "Skin")) _s.Note("This model bends with bones. Its shape came in as it was made; bones don't move OpenPlane's parts.");
                Clips();
                return _s;
            }

            /// <summary>"Gear door" and "Gear up", "Flaperon" and "Flaps": a word that starts the same.</summary>
            private static bool Alike(string part, string action)
            {
                static IEnumerable<string> Starts(string s) => System.Text.RegularExpressions.Regex.Split(s.ToLowerInvariant().Replace("slat", "flap"), "[^a-z]+").Where(w => w.Length >= 4).Select(w => w.Substring(0, 4));
                return Starts(part).Intersect(Starts(action)).Any();
            }

            private static string? Does(string action)
            {
                var low = action.ToLowerInvariant();
                return ClipToMotion.DriverFromName(action) ?? (low.Contains("roll") ? MotionDef.Roll : low.Contains("pitch") ? MotionDef.Pitch : low.Contains("yaw") ? MotionDef.Yaw : null);
            }

            private IEnumerable<(long child, string way)> Under(long id) => _under.TryGetValue(id, out var l) ? l : Enumerable.Empty<(long, string)>();
            private Props Of(long id) => _props.TryGetValue(id, out var p) ? p : _props[id] = new Props(_byId[id]);

            private static string Name(FbxRecord r)
            {
                var n = r.Text(1); int cut = n.IndexOf('\0'); if (cut >= 0) n = n.Substring(0, cut);
                int colon = n.IndexOf("::", StringComparison.Ordinal); if (colon >= 0) n = n.Substring(colon + 2);
                return n.Length > 80 ? n.Substring(0, 80) : n;
            }

            // ------------------------------------------------------------ parts

            private void Model(long id, int parent, int depth)
            {
                if (_nodeOf.ContainsKey(id) || depth > 200 || !_byId.TryGetValue(id, out var r) || r.Name != "Model") return;
                if (_s.Nodes.Count >= GltfReader.MaxNodes) throw new MeshOpException($"This model has more than {GltfReader.MaxNodes:N0} parts. Join parts in the program it was made in.");
                var p = Of(id); int at = _nodeOf[id] = _s.Nodes.Count; var name = Name(r);
                var node = new ModelNode { Name = name.Length > 0 ? name : "Part", Parent = parent, Local = Local(p, p.Three("Lcl Translation", 0), p.Three("Lcl Rotation", 0), p.Three("Lcl Scaling", 1)) };
                _s.Nodes.Add(node);
                foreach (var (child, _) in Under(id)) if (_byId.TryGetValue(child, out var g) && g.Name == "Geometry" && g["Vertices"] != null) { node.Mesh = Mesh(g, id, p); break; }
                foreach (var (child, _) in Under(id)) Model(child, at, depth + 1);
            }

            /// <summary>Where a part is in its parent, with the pivots and offsets of 3ds Max and Maya.</summary>
            private static double[] Local(Props p, double[] move, double[] turn, double[] size)
            {
                double[] M(string name, int sign = 1) { var v = p.Three(name, 0); return Shift(v[0] * sign, v[1] * sign, v[2] * sign); }
                var pre = Turn(p.Three("PreRotation", 0), 0); var post = Turn(p.Three("PostRotation", 0), 0);
                // (A turn's inverse is itself on its side.)
                var back = new[] { post[0], post[4], post[8], 0, post[1], post[5], post[9], 0, post[2], post[6], post[10], 0, 0, 0, 0, 1 };
                var chain = new[]
                {
                    Shift(move[0], move[1], move[2]), M("RotationOffset"), M("RotationPivot"), pre, Turn(turn, (int)p.One("RotationOrder", 0)), back, M("RotationPivot", -1),
                    M("ScalingOffset"), M("ScalingPivot"), new[] { size[0], 0, 0, 0, 0, size[1], 0, 0, 0, 0, size[2], 0, 0, 0, 0, 1 }, M("ScalingPivot", -1),
                };
                return chain.Aggregate(Mat4.Multiply);
            }

            private static double[] Shift(double x, double y, double z) => new[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, x, y, z, 1 };

            private static double[] Turn(double[] deg, int order)
            {
                double[] R(int axis)
                {
                    double a = deg[axis] * System.Math.PI / 180, c = System.Math.Cos(a), s = System.Math.Sin(a);
                    return axis == 0 ? new[] { 1, 0, 0, 0, 0, c, s, 0, 0, -s, c, 0, 0, 0, 0, 1 } : axis == 1 ? new[] { c, 0, -s, 0, 0, 1, 0, 0, s, 0, c, 0, 0, 0, 0, 1 } : new[] { c, s, 0, 0, -s, c, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };
                }
                // "XYZ": about x first, then y, then z.
                var o = order switch { 1 => new[] { 0, 2, 1 }, 2 => new[] { 1, 2, 0 }, 3 => new[] { 1, 0, 2 }, 4 => new[] { 2, 0, 1 }, 5 => new[] { 2, 1, 0 }, _ => new[] { 0, 1, 2 } };
                return Mat4.Multiply(R(o[2]), Mat4.Multiply(R(o[1]), R(o[0])));
            }

            private ModelMesh Mesh(FbxRecord g, long model, Props p)
            {
                var v = g["Vertices"]!.Numbers(); var corners = g["PolygonVertexIndex"]?.Numbers() ?? new double[0]; var m = new ModelMesh();
                double[] move = p.Three("GeometricTranslation", 0), turn = p.Three("GeometricRotation", 0), size = p.Three("GeometricScaling", 1);
                double[]? own = move.Any(x => x != 0) || turn.Any(x => x != 0) || size.Any(x => x != 1) ? Mat4.Multiply(Mat4.Multiply(Shift(move[0], move[1], move[2]), Turn(turn, 0)), new[] { size[0], 0, 0, 0, 0, size[1], 0, 0, 0, 0, size[2], 0, 0, 0, 0, 1 }) : null;
                for (int i = 0; i + 2 < v.Length; i += 3)
                {
                    var q = new Vec3(v[i], v[i + 1], v[i + 2]); if (double.IsNaN(q.X + q.Y + q.Z) || double.IsInfinity(q.X + q.Y + q.Z)) throw FbxFile.Damaged();
                    m.Points.Add(own == null ? q : Mat4.Apply(own, q));
                }
                bool flip = own != null && Mat4.Det3(own) < 0;

                var uv = g["LayerElementUV"]; var uvs = uv?["UV"]?.Numbers(); var uvIndex = uv?["UVIndex"]?.Numbers(); string uvBy = uv?["MappingInformationType"]?.Text(0) ?? "";
                double[]? Uv(int corner, int point)
                {
                    int i = uvBy == "ByPolygonVertex" ? corner : uvBy == "ByVertice" || uvBy == "ByVertex" ? point : uvBy == "AllSame" ? 0 : -1;
                    if (i >= 0 && uvIndex != null && uvIndex.Length > 0) i = i < uvIndex.Length ? (int)uvIndex[i] : -1;
                    return i >= 0 && i * 2 + 1 < uvs!.Length ? new[] { uvs[i * 2], uvs[i * 2 + 1] } : null;
                }
                var paint = g["LayerElementMaterial"]; var paints = paint?["Materials"]?.Numbers(); bool each = paint?["MappingInformationType"]?.Text(0) == "ByPolygon";
                var mine = Under(model).Where(c => _byId.TryGetValue(c.child, out var x) && x.Name == "Material").Select(c => Material(c.child)).ToList();
                int Paint(int face) { int i = paints == null || paints.Length == 0 ? 0 : (int)paints[each ? System.Math.Min(face, paints.Length - 1) : 0]; return i >= 0 && i < mine.Count ? mine[i] : -1; }

                var f = new List<int>(); int first = 0, faces = 0; bool pictures = uvs != null && uvs.Length > 1; if (pictures) m.FaceUvs = new List<double[][]?>();
                for (int i = 0; i < corners.Length; i++)
                {
                    int c = (int)corners[i]; bool last = c < 0; if (last) c = ~c;
                    if (c >= m.Points.Count) throw FbxFile.Damaged();
                    f.Add(c); if (!last) continue;
                    if (f.Count >= 3)
                    {
                        var on = pictures ? f.Select((q, k) => Uv(first + k, q)).ToArray() : null; var made = f.ToArray(); var at = on == null || on.Any(x => x == null) ? null : on.Select(x => x!).ToArray();
                        if (flip) { Array.Reverse(made); if (at != null) Array.Reverse(at); }
                        m.AddFace(made, at, Paint(faces));
                        if ((_triangles += f.Count - 2) > GltfReader.MaxTriangles) throw new MeshOpException($"This model has more than {GltfReader.MaxTriangles:N0} triangles. Reduce it in the program it was made in (in Blender: Decimate).");
                    }
                    f.Clear(); first = i + 1; faces++;
                }
                return m;
            }

            // ------------------------------------------------------------ materials

            private int Material(long id)
            {
                if (_materialOf.TryGetValue(id, out int had)) return had;
                var p = Of(id); var m = new ModelMaterial { Name = Name(_byId[id]) };
                // Blender writes plain light, the others colours as a screen shows them.
                double Seen(double c) { c = System.Math.Max(0, System.Math.Min(1, c)); return !_blender ? c : c <= 0.0031308 ? c * 12.92 : 1.055 * System.Math.Pow(c, 1 / 2.4) - 0.055; }
                var color = p.Ending("|base_color", "|basecolor") ?? p.Try("DiffuseColor") ?? p.Try("Diffuse") ?? new[] { 0.8, 0.8, 0.8 }; double much = p.One("DiffuseFactor", 1);
                double clear = p.Try("Opacity") is { Length: > 0 } o ? 1 - o[0] : p.One("TransparencyFactor", 0) * (p.Try("TransparentColor") is { Length: >= 3 } t ? (t[0] + t[1] + t[2]) / 3 : 1);
                // (Some programs write "fully clear" for parts that aren't.)
                double alpha = clear >= 0.995 || clear < 0 || double.IsNaN(clear) ? 1 : 1 - clear;
                if (color.Length < 3) color = new[] { 0.8, 0.8, 0.8 };
                m.Color = new[] { Seen(color[0] * much), Seen(color[1] * much), Seen(color[2] * much), alpha }; m.SeeThrough = alpha < 0.98;
                double shine = p.One("Shininess", p.One("ShininessExponent", 20));
                m.Roughness = Unit(p.Ending("|roughness") is { Length: > 0 } rough ? rough[0] : 1 - System.Math.Sqrt(System.Math.Max(0, System.Math.Min(100, shine))) / 10);
                m.Metallic = Unit(p.Ending("|metalness", "|metallic") is { Length: > 0 } metal ? metal[0] : _blender ? p.One("ReflectionFactor", 0) : 0);
                var glow = p.Try("EmissiveColor") ?? new double[3]; double bright = p.One("EmissiveFactor", 1); if (glow.Length >= 3) m.Glow = new[] { Seen(glow[0] * bright), Seen(glow[1] * bright), Seen(glow[2] * bright) };
                foreach (var (child, way) in Under(id))
                {
                    if (!_byId.TryGetValue(child, out var x) || (x.Name != "Texture" && x.Name != "LayeredTexture")) continue;
                    long texture = x.Name == "Texture" ? child : Under(child).Select(c => c.child).FirstOrDefault(c => _byId.TryGetValue(c, out var y) && y.Name == "Texture"); if (texture == 0) continue;
                    var low = way.ToLowerInvariant();
                    if (low.Contains("normal") || low.Contains("bump")) m.NormalImage = Picture(texture);
                    else if (low.Contains("emissi")) { m.GlowImage = Picture(texture); if (m.GlowImage >= 0) m.Glow = new double[] { 1, 1, 1 }; }
                    else if (low.Contains("rough") || low.Contains("metal") || low.Contains("shini") || low.Contains("specular") || low.Contains("reflect") || low.Contains("ao") || low.Contains("occlusion") || low.Contains("displace"))
                        _s.Note("Pictures for roughness and metal can't come in from .fbx; colours and bumps did. A .glb of the same model brings them all.");
                    else if (low.Contains("transparen") || low.Contains("opacity")) { }
                    else if (low.Contains("diffuse") || low.Contains("color")) { m.ColorImage = Picture(texture); if (m.ColorImage >= 0) m.Color = new[] { 1, 1, 1, m.Color[3] }; }
                }
                _s.Materials.Add(m); return _materialOf[id] = _s.Materials.Count - 1;
            }

            private static double Unit(double v) => double.IsNaN(v) ? 0.5 : System.Math.Max(0, System.Math.Min(1, v));

            private int Picture(long texture)
            {
                if (_pictureOf.TryGetValue(texture, out int had)) return had;
                var t = _byId[texture]; var video = Under(texture).Select(c => c.child).Where(c => _byId.TryGetValue(c, out var v) && v.Name == "Video").Select(c => _byId[c]).FirstOrDefault();
                var names = new[] { t["RelativeFilename"], t["FileName"], video?["RelativeFilename"], video?["Filename"], video?["FileName"] }.Select(r => r?.Text(0) ?? "").Where(n => n.Length > 0).Distinct().ToList();
                var file = names.Count > 0 ? ObjReader.Leaf(names[0]) : Name(t); byte[]? bytes = null;
                if (video?["Content"] is FbxRecord inside)
                {
                    bytes = inside.Values.OfType<byte[]>().FirstOrDefault(b => b.Length > 0);
                    if (bytes == null) try { var text = string.Concat(inside.Values.OfType<string>()); if (text.Length > 0) bytes = Convert.FromBase64String(text); } catch (FormatException) { }
                }
                foreach (var n in names) bytes ??= ObjReader.Beside(n, _neighbour);
                if (bytes == null) { _s.Note($"The picture \"{ObjReader.Short(file)}\" isn't here, so its material came in without it. Pick it together with the .fbx."); return _pictureOf[texture] = -1; }
                if (!GltfReader.IsPicture(bytes)) { _s.Note($"The picture \"{ObjReader.Short(file)}\" isn't a PNG, JPEG, WebP or BMP, so its material came in without it."); return _pictureOf[texture] = -1; }
                int same = _s.Images.FindIndex(i => i.Name == file && i.Bytes.Length == bytes.Length); if (same >= 0) return _pictureOf[texture] = same;
                _s.Images.Add(new ModelImage { Name = file, Bytes = bytes }); return _pictureOf[texture] = _s.Images.Count - 1;
            }

            // ------------------------------------------------------------ clips

            private void Clips()
            {
                foreach (var stack in _byId.Where(r => r.Value.Name == "AnimationStack"))
                {
                    var clip = new ModelClip { Name = Name(stack.Value).Replace('|', ' ') };
                    var curves = new Dictionary<long, Dictionary<string, (long[] times, double[] values)?[]>>();
                    foreach (var (layer, _) in Under(stack.Key))
                        foreach (var (node, _) in Under(layer))
                        {
                            if (!_byId.TryGetValue(node, out var cn) || cn.Name != "AnimationCurveNode") continue;
                            foreach (var (model, way) in _under.Where(u => _nodeOf.ContainsKey(u.Key)).SelectMany(u => u.Value.Where(c => c.child == node).Select(c => (u.Key, c.way))))
                            {
                                if (way != "Lcl Translation" && way != "Lcl Rotation" && way != "Lcl Scaling") continue;
                                if (!curves.TryGetValue(model, out var of)) curves[model] = of = new Dictionary<string, (long[], double[])?[]>();
                                if (!of.TryGetValue(way, out var three)) of[way] = three = new (long[], double[])?[3];
                                foreach (var (curve, axis) in Under(node))
                                {
                                    int i = axis == "d|X" ? 0 : axis == "d|Y" ? 1 : axis == "d|Z" ? 2 : -1; if (i < 0 || !_byId.TryGetValue(curve, out var c)) continue;
                                    var times = c["KeyTime"]?.Values.FirstOrDefault() switch { long[] l => l, double[] d => d.Select(x => (long)x).ToArray(), _ => null }; var values = c["KeyValueFloat"]?.Numbers();
                                    if (times != null && values != null && times.Length > 0 && times.Length <= values.Length) three[i] = (times, values);
                                }
                            }
                        }
                    long start = curves.Values.SelectMany(o => o.Values).SelectMany(a => a).Where(c => c != null).Select(c => c!.Value.times[0]).DefaultIfEmpty(0).Min();
                    foreach (var model in curves) Track(clip, model.Key, model.Value, start);
                    if (clip.Tracks.Count > 0) _s.Clips.Add(clip);
                }
                if (_blender) Owned();
            }

            /// <summary>
            /// Blender writes every movement once for every part that moves at all ("Probe|Gear doorAction" too). Each part keeps its
            /// own: the one named after it, else one that passes through where the part stands, best with a name that suits it ("Fan" and
            /// "Spin") or that no other part has just the same. Then one clip per movement again.
            /// </summary>
            private void Owned()
            {
                var all = _s.Clips.Select(c =>
                {
                    int node = c.Tracks[0].Node; var name = _s.Nodes[node].Name; bool one = c.Tracks.All(t => t.Node == node) && c.Name.Length > name.Length + 1 && c.Name.StartsWith(name + " ", StringComparison.Ordinal);
                    return (clip: c, node, action: one ? c.Name.Substring(name.Length + 1) : null);
                }).ToList();
                var parts = all.Where(c => c.action != null).Select(c => c.node).Distinct().ToList();
                if (parts.Count < 2) return;
                bool Has(int node, string action) => action.IndexOf(_s.Nodes[node].Name, StringComparison.OrdinalIgnoreCase) >= 0;
                bool Named(int node, string action) => Has(node, action) && !parts.Any(p => _s.Nodes[p].Name.Length > _s.Nodes[node].Name.Length && Has(p, action));
                bool Through(ModelClip c, int node)
                {
                    var (t, r, _) = ClipToMotion.Split(_s.Nodes[node].Local); var at = c.Tracks.First(x => x.Path == "translation").Values; var turned = c.Tracks.First(x => x.Path == "rotation").Values;
                    double near = 0.002 * (1 + System.Math.Sqrt(t.Sum(v => v * v)));
                    return Enumerable.Range(0, at.Length).Any(i => Enumerable.Range(0, 3).All(k => System.Math.Abs(at[i][k] - t[k]) < near) && System.Math.Abs(Enumerable.Range(0, 4).Sum(k => turned[i][k] * r[k])) > 0.9999);
                }
                bool Same(ModelClip a, ModelClip b) => a.Tracks.Count == b.Tracks.Count && a.Tracks.Zip(b.Tracks, (x, y) => x.Path == y.Path && x.Values.Length == y.Values.Length && (x.Path != "rotation" || x.Values.Zip(y.Values, (p, q) => p.Zip(q, (u, v) => System.Math.Abs(u - v)).Max()).All(d => d < 1e-4))).All(ok => ok);
                var keep = all.Where(c => c.action == null).Select(c => c.clip).ToList();
                foreach (var part in parts)
                {
                    var mine = all.Where(c => c.action != null && c.node == part).ToList();
                    var own = mine.Where(c => Named(part, c.action!)).ToList();
                    var free = mine.Where(c => !parts.Any(p => p != part && Named(p, c.action!))).ToList();
                    if (own.Count == 0) own = free.Where(c => Through(c.clip, part)).ToList();
                    if (own.Count == 0) own = mine.Where(c => Through(c.clip, part)).ToList();
                    if (own.Count == 0) own = mine;
                    if (mine.Count > 1 && free.Count != 1 && !own.Any(c => Named(part, c.action!)))
                    {
                        // (Its own movement is there by name, but with another part's numbers: better still than wrong.)
                        var name = _s.Nodes[part].Name; var does = ClipToMotion.DriverFromName(name); if (!own.Any(c => Alike(name, c.action!)) && mine.Any(c => Alike(name, c.action!))) own.Clear();
                        var suits = own.Where(c => Alike(name, c.action!)).ToList(); if (suits.Count == 0 && does != null) suits = own.Where(c => Does(c.action!) == does).ToList();
                        if (suits.Count == 0) suits = own;
                        _s.Note("Blender's .fbx mixes up which part makes which movement. OpenPlane went by their names and left some still. Look at Moves in flight, or save the model as .glb, which has them right.");
                        var alone = suits.Where(c => !all.Any(o => o.node != part && o.action == c.action && Same(o.clip, c.clip))).ToList();
                        own = alone.Count > 0 ? alone : suits;
                    }
                    foreach (var c in own)
                    {
                        var same = keep.Find(k => k.Name == c.action); if (same == null) keep.Add(same = new ModelClip { Name = c.action! });
                        same.Tracks.AddRange(c.clip.Tracks);
                    }
                }
                _s.Clips.Clear(); _s.Clips.AddRange(keep);
            }

            /// <summary>A part's curves as where it is from moment to moment, pivots and all.</summary>
            private void Track(ModelClip clip, long model, Dictionary<string, (long[] times, double[] values)?[]> curves, long start)
            {
                var p = Of(model); var ways = new[] { "Lcl Translation", "Lcl Rotation", "Lcl Scaling" };
                var rest = ways.Select((w, i) => p.Three(w, i == 2 ? 1 : 0)).ToArray();
                bool still = true;
                foreach (var three in curves.Values) foreach (var c in three) if (c != null && c.Value.values.Take(c.Value.times.Length).Any(v => System.Math.Abs(v - c.Value.values[0]) > 1e-5)) still = false;
                if (still) return;
                double[] At(long time) => ways.SelectMany((w, k) => Enumerable.Range(0, 3).Select(i => curves.TryGetValue(w, out var three) && three[i] is (long[], double[]) c ? Value(c, time) : rest[k][i])).ToArray();
                var keys = curves.Values.SelectMany(x => x).Where(c => c != null).SelectMany(c => c!.Value.times).Distinct().OrderBy(t => t).ToList();
                if (keys.Count > MostMoments) { int step = keys.Count / MostMoments + 1; keys = keys.Where((_, i) => i % step == 0 || i == keys.Count - 1).ToList(); }
                var moments = new List<(long time, double[] v)>();
                foreach (var t in keys)
                {
                    var v = At(t);
                    if (moments.Count > 0)
                    {
                        // Turns in small steps: half a circle keeps its direction, and a part goes round a far pivot, not across.
                        var (t0, v0) = moments[moments.Count - 1]; int cuts = (int)System.Math.Min(512, System.Math.Ceiling(Enumerable.Range(3, 3).Max(i => System.Math.Abs(v[i] - v0[i])) / 8));
                        for (int k = 1; k < cuts; k++) { long between = t0 + (long)((t - t0) * (double)k / cuts); moments.Add((between, At(between))); }
                    }
                    moments.Add((t, v));
                }
                var places = moments.Select(m => ClipToMotion.Split(Local(p, m.v.Take(3).ToArray(), m.v.Skip(3).Take(3).ToArray(), m.v.Skip(6).ToArray()))).ToList(); var seconds = moments.Select(m => (m.time - start) / Second).ToArray(); int node = _nodeOf[model];
                clip.Tracks.Add(new ModelTrack { Node = node, Path = "translation", Times = seconds, Values = places.Select(x => x.t).ToArray() });
                clip.Tracks.Add(new ModelTrack { Node = node, Path = "rotation", Times = seconds, Values = places.Select(x => x.r).ToArray() });
                clip.Tracks.Add(new ModelTrack { Node = node, Path = "scale", Times = seconds, Values = places.Select(x => x.s).ToArray() });
            }

            private static double Value((long[] times, double[] values) c, long time)
            {
                int n = c.times.Length; if (time <= c.times[0]) return c.values[0]; if (time >= c.times[n - 1]) return c.values[n - 1];
                int i = Array.BinarySearch(c.times, time); if (i >= 0) return c.values[i]; i = ~i;
                double k = (time - c.times[i - 1]) / (double)System.Math.Max(1, c.times[i] - c.times[i - 1]); return c.values[i - 1] + (c.values[i] - c.values[i - 1]) * k;
            }
        }

        /// <summary>"Properties70": what an object says about itself, by name.</summary>
        private sealed class Props
        {
            private readonly Dictionary<string, double[]> _of = new Dictionary<string, double[]>(StringComparer.Ordinal);
            public Props(FbxRecord? r)
            {
                foreach (var p in r?["Properties70"]?.All("P") ?? Enumerable.Empty<FbxRecord>())
                {
                    var v = Enumerable.Range(4, System.Math.Max(0, p.Values.Count - 4)).Where(i => p.Values[i] is double || p.Values[i] is long).Select(p.Number).ToArray();
                    if (v.Length > 0 && v.All(x => !double.IsNaN(x) && !double.IsInfinity(x))) _of[p.Text(0)] = v;
                }
            }
            public double[]? Try(string name) => _of.TryGetValue(name, out var v) ? v : null;
            public double One(string name, double otherwise) => _of.TryGetValue(name, out var v) ? v[0] : otherwise;
            public double[] Three(string name, double otherwise) => _of.TryGetValue(name, out var v) && v.Length >= 3 ? v : new[] { otherwise, otherwise, otherwise };
            public double[]? Ending(params string[] ends) => _of.Where(p => ends.Any(e => p.Key.EndsWith(e, StringComparison.OrdinalIgnoreCase))).Select(p => p.Value).FirstOrDefault();
        }
    }
}
