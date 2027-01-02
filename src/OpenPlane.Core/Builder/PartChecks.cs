using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;
using OpenPlane.Core.Physics;
using OpenPlane.Core.Skin;

namespace OpenPlane.Core.Builder
{
    /// <summary>
    /// Faults a player can see but the flight check doesn't: parts that hang in the air, guns and stations with nothing behind them, a nozzle without
    /// an engine, an arrestor hook that can't reach, hinges that are broken. Every one is a <see cref="BuilderNote"/> on its part, most with a Fix.
    /// </summary>
    public static class PartChecks
    {
        /// <summary>Parts this close count as touching (a smaller gap is hard to see, and a tail that turns as a whole needs one), and how deep a fix sets one into the other (m).</summary>
        public const double Touch = 0.03, Sink = 0.015;
        /// <summary>A longer way than this between two parts is no gap any more: the part floats (m).</summary>
        public const double Gap = 0.3;
        private const int Most = 12;

        private sealed class Node
        {
            public string? Id; public string Name = "";
            public PartSkin Skin = null!;
            /// <summary>How far it may be from the plane and still count as held by it (the app or the game draws what is between).</summary>
            public double Slack = Touch;
            /// <summary>Body: a fuselage or an outer shape. Solid: that or a wing.</summary>
            public bool Body, Solid, Left, Inside, Moves;
            public string? On;
        }

        public static List<BuilderNote> Run(PlaneSpec spec, GeneratedPlane plane, double centreZ)
        {
            var notes = new List<BuilderNote>(); var nodes = Nodes(spec, plane);
            if (!nodes.Any(n => n.Body)) return notes;
            Loose(spec, plane, nodes, notes);
            Guns(spec, plane, nodes, notes);
            Stations(spec, plane, nodes, notes);
            Nozzles(spec, plane, nodes, notes);
            Hook(spec, plane, centreZ, notes);
            Hinges(spec, plane, nodes, notes);
            return notes.Take(Most).ToList();
        }

        private static string M(double v) => v < 1 ? System.Math.Max(1, System.Math.Round(v * 100)).ToString("0", CultureInfo.InvariantCulture) + " cm" : v.ToString("0.0", CultureInfo.InvariantCulture) + " m";
        private static BuilderNote Warn(string? id, string message, string? fix = null) => new BuilderNote { Level = "warning", ItemId = id, Message = message, Fix = fix };
        private static double[] Round(Vec3 v) => new[] { System.Math.Round(v.X, 4), System.Math.Round(v.Y, 4), System.Math.Round(v.Z, 4) };
        private static bool Three(double[]? p) => p != null && p.Length == 3;

        // ---------------------------------------------------------------- the plane's pieces

        private static List<Node> Nodes(PlaneSpec spec, GeneratedPlane plane)
        {
            var list = new List<Node>(); var d = plane.Design; var meshes = plane.Meshes;
            // The plane is checked after every change, and most parts are as they were: their trees are kept from one time to the next.
            var had = _had; var now = new Dictionary<(int, long), PartSkin>();
            PartSkin Skin(IReadOnlyList<(IReadOnlyList<float> v, IReadOnlyList<int> t)> parts)
            {
                long h = 1469598103934665603; int n = 0;
                unchecked
                {
                    foreach (var (v, t) in parts) { n += t.Count; for (int i = 0; i < v.Count; i++) h = (h ^ System.BitConverter.SingleToInt32Bits(v[i])) * 1099511628211; for (int i = 0; i < t.Count; i++) h = (h ^ t[i]) * 1099511628211; }
                }
                return now[(n, h)] = had.TryGetValue((n, h), out var old) ? old : new PartSkin(parts);
            }
            void Mesh(string id, string name, bool inside, string? on)
            {
                if (string.IsNullOrEmpty(id) || !plane.MeshIndexByItem.TryGetValue(id, out int at) || at < 0 || at >= meshes.Count) return;
                for (int i = at; i <= at + 1 && i < meshes.Count; i++)
                {
                    if (i > at && meshes[i].Name != meshes[at].Name + " (left)") break;
                    var skin = Skin(new[] { ((IReadOnlyList<float>)meshes[i].Vertices, (IReadOnlyList<int>)meshes[i].Triangles) }); if (skin.Count == 0) continue;
                    list.Add(new Node { Id = id, Name = name, Skin = skin, Body = !inside, Solid = !inside, Left = i > at, Inside = inside, Slack = inside ? 0.5 : Touch, On = on, Moves = meshes[i].Motion != null });
                }
            }
            foreach (var f in spec.Fuselages) Mesh(f.Id, f.Name, false, null);
            foreach (var s in spec.Shapes ?? new List<ShapeSpec>()) Mesh(s.Id, s.Name, s.Interior, string.IsNullOrEmpty(s.Covers?.Part) ? null : s.Covers!.Part);

            var wings = WingShape.Of(d);
            foreach (var w in spec.Wings)
            {
                if (string.IsNullOrEmpty(w.Id) || !plane.PanelsByItem.TryGetValue(w.Id, out var part)) continue;
                var sides = new[] { new List<(IReadOnlyList<float>, IReadOnlyList<int>)>(), new List<(IReadOnlyList<float>, IReadOnlyList<int>)>() };
                for (int i = part.first; i < part.first + part.count && i < wings.Count; i++)
                {
                    var p = d.Wings[i]; var side = sides[p.Name.EndsWith(" (left)") ? 1 : 0];
                    void Add(SkinMesh m) { if (m.Triangles.Count > 0) side.Add((m.Positions, m.Triangles)); }
                    Add(wings[i].Panel()); foreach (var s in p.Surfaces) Add(wings[i].Surface(s, false));
                }
                for (int k = 0; k < 2; k++) if (sides[k].Count > 0) list.Add(new Node { Id = w.Id, Name = w.Name, Skin = Skin(sides[k]), Left = k == 1, Solid = true });
            }

            int e = 0;
            foreach (var es in spec.Engines)
                for (int k = 0; k < (es.Mirror && Three(es.Position) && System.Math.Abs(es.Position[0]) > DesignGenerator.CentreTolerance ? 2 : 1) && e < d.Engines.Count; k++, e++)
                {
                    var at = d.Engines[e].Position; if (!Three(at)) continue;
                    var made = new[] { EngineMesh.Body(d.Engines[e]), EngineMesh.Turning(d.Engines[e]), EngineMesh.Spinner(d.Engines[e]) }.Where(m => m != null && m.Triangles.Length > 2)
                        .Select(m => ((IReadOnlyList<float>)m!.Vertices.Select((v, i) => (float)(v + at[i % 3])).ToArray(), (IReadOnlyList<int>)m.Triangles)).ToList();
                    list.Add(new Node { Id = es.Id, Name = es.Name, Left = k == 1, Slack = 0.5, Skin = made.Count > 0 ? new PartSkin(made) : PartSkin.Bar(Vec3.FromArray(at), Vec3.FromArray(at), 0.25) });
                }

            int n = 0;
            foreach (var g in spec.Gear)
                for (int k = 0; k < (g.Mirror && Three(g.Position) && System.Math.Abs(g.Position[0]) > DesignGenerator.CentreTolerance ? 2 : 1) && n < d.Gear.Count; k++, n++)
                {
                    var leg = d.Gear[n]; if (!Three(leg.Position)) continue;
                    var top = Vec3.FromArray(leg.Position); var up = Seats.LegTop(leg, meshes);
                    list.Add(new Node { Id = g.Id, Name = g.Name, Left = k == 1, Slack = up != null ? 0.15 : 0.5, Skin = PartSkin.Bar(up != null ? Vec3.FromArray(up) : top, top - Vec3.Up * System.Math.Max(0.05, leg.StrutLength), 0.05) });
                }

            // What the app and the game draw by themselves: pylons, masts and hubs. Nothing is said about these, but parts may hang on them.
            foreach (var p in Pylon.For(d, meshes)) if (p != null && p.Triangles.Length > 2) list.Add(new Node { Skin = PartSkin.Of(p.Vertices, p.Triangles), Slack = 0.1 });
            var rotors = (d.Rotors ?? new List<RotorDef>()).Where(r => r != null).ToList(); var masts = Seats.Masts(d, meshes); int main = 0;
            foreach (var r in rotors)
            {
                var mast = r.Role == RotorDef.Main && main < masts.Count ? masts[main++] : null; if (!Three(r.Position)) continue;
                var hub = Vec3.FromArray(r.Position); list.Add(new Node { Slack = 0.5, Skin = PartSkin.Bar(mast != null ? new Vec3(hub.X, mast.FootY, hub.Z) : hub - Vec3.Up * 0.3, hub + Vec3.Up * 0.2, 0.2) });
            }
            _had = now;
            return list;
        }

        private static volatile Dictionary<(int, long), PartSkin> _had = new Dictionary<(int, long), PartSkin>();

        /// <summary>Whether part a holds part b.</summary>
        private static bool Joined(Node a, Node b)
        {
            if (a.On != null && a.On == b.Id || b.On != null && b.On == a.Id) return true;
            double slack = b.Slack;
            if (a.Skin.BoxApart(b.Skin) > slack) return false;
            if (a.Skin.To(b.Skin, slack + 1e-6, slack, out _, out _) <= slack) return true;
            return Within(a.Skin, b.Skin) || Within(b.Skin, a.Skin);
        }

        /// <summary>Whether a part lies wholly in another (they don't cut each other).</summary>
        private static bool Within(PartSkin small, PartSkin big)
        {
            if (small.Lo.X < big.Lo.X || small.Lo.Y < big.Lo.Y || small.Lo.Z < big.Lo.Z || small.Hi.X > big.Hi.X || small.Hi.Y > big.Hi.Y || small.Hi.Z > big.Hi.Z) return false;
            return Share(small.Points(5), p => big.Holds(p)) > 0.5;
        }

        private static double Share(List<Vec3> points, System.Func<Vec3, bool> has) => points.Count == 0 ? 0 : points.Count(has) / (double)points.Count;

        /// <summary>How far a place is from the nearest skin (0 inside a part), and where that is.</summary>
        private static double Near(IEnumerable<Node> nodes, Vec3 p, double within, out Vec3 at, out Node? part)
        {
            double best = within; at = p; part = null;
            foreach (var n in nodes)
            {
                if (n.Skin.Holds(p)) { at = p; part = n; return 0; }
                double d = n.Skin.To(p, best, out var q); if (d < best) { best = d; at = q; part = n; }
            }
            return part == null ? double.PositiveInfinity : best;
        }

        // ---------------------------------------------------------------- parts that hang in the air

        private static void Loose(PlaneSpec spec, GeneratedPlane plane, List<Node> nodes, List<BuilderNote> notes)
        {
            var anchor = nodes.Where(n => n.Body).OrderByDescending(n => spec.Fuselages.Any(f => f.Id == n.Id) ? 1 : 0).ThenByDescending(n => n.Skin.Area).First();
            var rest = new HashSet<Node>(nodes);
            List<Node> Reach(Node from)
            {
                var found = new List<Node> { from }; rest.Remove(from);
                for (int i = 0; i < found.Count; i++) foreach (var n in rest.Where(n => Joined(found[i], n)).ToList()) { rest.Remove(n); found.Add(n); }
                return found;
            }
            var held = Reach(anchor); var groups = new List<List<Node>>();
            while (rest.Count > 0) groups.Add(Reach(rest.First()));
            foreach (var g in groups)
            {
                // A mirrored part is its right side; the left one goes with it.
                var right = g.Where(n => n.Id != null && !n.Left).ToList(); if (right.Count == 0) continue;
                double far = Between(g, held, Vec3.Zero, out var from, out var to, out var other); if (double.IsInfinity(far) || other == null) continue;
                var first = right.OrderByDescending(n => n.Skin.Area).First(); var ids = right.Select(n => n.Id!).Distinct().ToList();
                var note = Warn(first.Id, (far <= Gap ? $"There is a gap of {M(far)} between \"{first.Name}\" and \"{(other.Id == null ? "the plane" : other.Name)}\"" : $"\"{first.Name}\" hangs in the air, {M(far)} from the rest of the plane")
                    + (ids.Count > 1 ? $" ({(ids.Count == 2 ? "1 more part" : ids.Count - 1 + " more parts")} with it)." : "."));
                // Both sides in one piece, or a part in the middle: it stays in the middle.
                bool middle = g.Any(n => n.Left) || System.Math.Abs(g.Min(n => n.Skin.Lo.X) + g.Max(n => n.Skin.Hi.X)) < 0.02;
                var move = Vec3.Zero; bool good = false;
                for (int i = 0; i < 6 && !good; i++)
                {
                    var way = to - from; if (middle) way = new Vec3(0, way.Y, way.Z); if (way.Length < 1e-6) break;
                    move += way + way.Normalized * Sink;
                    far = Between(g, held, move, out from, out to, out _); good = far <= 0.005 || g.Any(n => { var m = Moved(n, move); return held.Any(h => Within(h.Skin, m.Skin) || Within(m.Skin, h.Skin)); });
                }
                if (good) { note.Fix = BuilderNote.MoveTo; note.Move = Round(move); note.Items = ids; }
                notes.Add(note);
            }

            // A wing that is held at some other place while its root stands off the body.
            foreach (var w in spec.Wings.Where(w => w.Kind == WingSpec.WingKind && Three(w.Root)))
            {
                var own = held.FirstOrDefault(n => n.Id == w.Id && !n.Left); if (own == null || !plane.PanelsByItem.TryGetValue(w.Id, out var part) || part.count == 0) continue;
                var p = plane.Design.Wings[part.first]; Vec3 a = Vec3.FromArray(p.RootLeading), b = Vec3.FromArray(p.RootTrailing); var others = held.Where(n => n != own && n.Solid).ToList();
                // (a fin that goes through a tailplane, or a wing on a body of its own, sits well)
                if (others.Any(n => (!n.Body || spec.Fuselages.Any(f => f.Id == n.Id)) && Joined(own, n))) continue;
                double best = double.MaxValue; Vec3 off = Vec3.Zero; string name = "";
                foreach (double f in new[] { 0.05, 0.25, 0.5, 0.75, 0.95 })
                {
                    var at = Vec3.Lerp(a, b, f); double d = Near(others, at, 0.6, out var q, out var n);
                    if (d < best) { best = d; off = q - at; name = n?.Name ?? ""; }
                }
                if (best < 0.05 || best > Gap) continue;
                var note = Warn(w.Id, $"There is a gap of {M(best)} between the root of \"{w.Name}\" and \"{name}\".", BuilderNote.MoveTo);
                note.Move = Round(off + off.Normalized * 0.03); note.Items = new List<string> { w.Id }; notes.Add(note);
            }
        }

        private static Node Moved(Node n, Vec3 by) => new Node { Id = n.Id, Name = n.Name, On = n.On, Slack = n.Slack, Inside = n.Inside, Skin = n.Skin.Moved(p => p + by) };

        /// <summary>The smallest way from one group of parts, moved by <paramref name="by"/>, to another.</summary>
        private static double Between(List<Node> g, List<Node> held, Vec3 by, out Vec3 from, out Vec3 to, out Node? other)
        {
            double best = double.PositiveInfinity; from = to = Vec3.Zero; other = null;
            foreach (var n in g)
            {
                var skin = by.Length > 0 ? n.Skin.Moved(p => p + by) : n.Skin;
                foreach (var h in held.OrderBy(h => h.Skin.BoxApart(skin)))
                {
                    if (h.Skin.BoxApart(skin) >= best) break;
                    double d = skin.To(h.Skin, double.IsInfinity(best) ? 1e6 : best, 0, out var p, out var q);
                    if (d < best) { best = d; from = p; to = q; other = h; }
                }
            }
            return best;
        }

        // ---------------------------------------------------------------- guns and weapon stations

        private static readonly Regex DrawnGun = new Regex(@"\b(gun|cannon)s?\b", RegexOptions.IgnoreCase), NoGun = new Regex(@"sight|camera|pod|door|seat|control|rack|ammo|bay|cover|panel|deck", RegexOptions.IgnoreCase);

        private static void Guns(PlaneSpec spec, GeneratedPlane plane, List<Node> nodes, List<BuilderNote> notes)
        {
            foreach (var g in spec.Guns.Where(g => Three(g.Position)))
            {
                var at = Vec3.FromArray(g.Position); double far = Near(nodes.Where(n => n.Solid), at, 50, out var q, out _), may = string.IsNullOrEmpty(g.Turret) ? 0.3 : 1.5; if (far <= may || double.IsInfinity(far)) continue;
                var note = Warn(g.Id, $"\"{g.Name}\" hangs in the air, {M(far)} from the rest of the plane.", BuilderNote.MoveTo);
                note.Move = Round(q - at); note.Items = new List<string> { g.Id }; notes.Add(note);
            }
            // A gun that is only drawn.
            if (spec.Guns.Count > 0) return;
            var drawn = (spec.Shapes ?? new List<ShapeSpec>()).FirstOrDefault(s => DrawnGun.IsMatch(s.Name ?? "") && !NoGun.IsMatch(s.Name ?? "") && !s.Interior);
            var part = drawn == null ? null : nodes.FirstOrDefault(n => n.Id == drawn.Id && !n.Left); if (part == null) return;
            var mid = (part.Skin.Lo + part.Skin.Hi) / 2;
            var only = Warn(drawn!.Id, $"\"{drawn.Name}\" is only drawn: the plane has no gun, so nothing fires from it.", BuilderNote.AddGun);
            only.At = Round(new Vec3(mid.X, mid.Y, part.Skin.Hi.Z)); notes.Add(only);
        }

        private static void Stations(PlaneSpec spec, GeneratedPlane plane, List<Node> nodes, List<BuilderNote> notes)
        {
            var bodies = nodes.Where(n => n.Solid && !n.Moves).ToList();
            foreach (var h in spec.Hardpoints.Where(h => Three(h.Position)))
            {
                var at = Vec3.FromArray(h.Position); double far = Near(bodies, at, 50, out var q, out _); if (double.IsInfinity(far)) continue;
                double may = h.Internal ? 0.3 : Pylon.MostM;
                if (far <= may) continue;
                var note = Warn(h.Id, h.Internal ? $"\"{h.Name}\" is set to be inside the plane, but it is {M(far)} away from it." : $"\"{h.Name}\" hangs in the air, {M(far)} from the rest of the plane: what it carries would hang there too.", BuilderNote.MoveTo);
                // Outside: a hand's width off the skin, where the game's pylon reaches it. Inside: into the body.
                double up = h.Internal ? double.PositiveInfinity : bodies.Min(n => n.Skin.Ahead(at, Vec3.Up));
                note.Move = Round(up < 10 ? Vec3.Up * (up - 0.2) : q - at + (q - at).Normalized * (h.Internal ? 0.25 : -0.2)); note.Items = new List<string> { h.Id }; notes.Add(note);
            }
        }

        // ---------------------------------------------------------------- nozzles, the hook

        private static void Nozzles(PlaneSpec spec, GeneratedPlane plane, List<Node> nodes, List<BuilderNote> notes)
        {
            var d = plane.Design; if (d.Engines.Any(e => !EngineExits.IsJet(e)) || (d.Rotors?.Count ?? 0) > 0) return;       // (radiators and exhausts of propeller planes)
            foreach (var f in spec.Fuselages.Where(f => f.Kind != FuselageSpec.MeshKind && f.OpenTail >= FuselageLoft.LeastOpen))
            {
                var part = nodes.FirstOrDefault(n => n.Id == f.Id && !n.Left); if (part == null || !plane.MeshIndexByItem.TryGetValue(f.Id, out int at)) continue;
                // The rim: the last few centimetres of the body.
                var v = plane.Meshes[at].Vertices; double end = part.Skin.Lo.Z; Vec3 lo = new Vec3(1e9, 1e9, end), hi = new Vec3(-1e9, -1e9, end);
                for (int i = 0; i + 2 < v.Length; i += 3) if (v[i + 2] < end + 0.03) { var p = new Vec3(v[i], v[i + 1], end); lo = Vec3.Min(lo, p); hi = Vec3.Max(hi, p); }
                var mid = (lo + hi) / 2; double wide = (hi.X - lo.X) / 2, tall = (hi.Y - lo.Y) / 2; if (System.Math.Max(wide, tall) < 0.12) continue;
                if (d.Engines.Any(e => System.Math.Abs(e.Position[0] - mid.X) < wide + 0.3 && System.Math.Abs(e.Position[1] - mid.Y) < tall + 0.3 && e.Position[2] > end - 1.5)) continue;
                double size = System.Math.Max(0.3, System.Math.Min(wide, tall) * 2), length = System.Math.Max(1.2, size * 3);
                var note = Warn(f.Id, $"\"{f.Name}\" has a nozzle at its end, but there is no engine in front of it.", BuilderNote.AddEngine);
                note.At = Round(new Vec3(mid.X, mid.Y, end + length / 2 + 0.05)); note.By = System.Math.Round(size, 2); notes.Add(note);
            }

            // A nozzle put together from drawn parts: petals, a ring, a shroud.
            var loose = nodes.Where(n => n.Body && n.Id != null && DrawnNozzle.IsMatch(n.Name) && !NoNozzle.IsMatch(n.Name)).ToList();
            while (loose.Count > 0)
            {
                var g = new List<Node> { loose[0] }; loose.RemoveAt(0);
                for (int i = 0; i < g.Count; i++) foreach (var n in loose.Where(n => n.Skin.BoxApart(g[i].Skin) < 0.5).ToList()) { loose.Remove(n); g.Add(n); }
                var first = g.FirstOrDefault(n => !n.Left); if (first == null) continue;
                var lo = g.Select(n => n.Skin.Lo).Aggregate(Vec3.Min); var hi = g.Select(n => n.Skin.Hi).Aggregate(Vec3.Max); var mid = (lo + hi) / 2; var half = (hi - lo) / 2;
                if (System.Math.Max(half.X, half.Y) < 0.12 || d.Engines.Any(e => System.Math.Abs(e.Position[0] - mid.X) < half.X + 0.3 && System.Math.Abs(e.Position[1] - mid.Y) < half.Y + 0.3 && e.Position[2] > lo.Z - 1)) continue;
                if (notes.Any(n => n.Fix == BuilderNote.AddEngine && System.Math.Abs(n.At![0] - mid.X) < half.X + 0.3 && System.Math.Abs(n.At[1] - mid.Y) < half.Y + 0.3)) continue;
                double size = System.Math.Max(0.3, System.Math.Min(half.X, half.Y) * 1.9), length = System.Math.Max(1.2, size * 3);
                var note = Warn(first.Id, $"\"{first.Name}\" is part of a nozzle, but there is no engine in front of it.", BuilderNote.AddEngine);
                note.At = Round(new Vec3(System.Math.Abs(mid.X) < 0.02 ? 0 : mid.X, mid.Y, lo.Z + length / 2)); note.By = System.Math.Round(size, 2); notes.Add(note);
            }
        }

        private static readonly Regex DrawnNozzle = new Regex(@"\bnozzles?\b", RegexOptions.IgnoreCase), NoNozzle = new Regex(@"hover|lift|puffer|reaction|vernier|control|refuel|fuel|spray|guide|vane|fairing", RegexOptions.IgnoreCase);

        private static void Hook(PlaneSpec spec, GeneratedPlane plane, double centreZ, List<BuilderNote> notes)
        {
            var s = (spec.Shapes ?? new List<ShapeSpec>()).FirstOrDefault(x => HookPlace.IsHook(new MeshData { Name = x.Name }));
            var d = plane.Design; if (s == null || !plane.MeshIndexByItem.TryGetValue(s.Id, out int at) || !(GearPlacer.GroundLevel(d) is double ground)) return;
            var mains = d.Gear.Where(g => g.Position[2] < centreZ).ToList(); if (mains.Count == 0) return;
            // The game's own hook on its carrier planes: how far it gets below its hinge with the nose 10 degrees up, and its length.
            const double reach = 1.0, length = 1.8; double mainZ = mains.Average(g => g.Position[2]);
            var spot = HookPlace.Find(d, plane.Meshes, ground, mainZ, reach, length); if (spot?.Own == true) return;
            var v = plane.Meshes[at].Vertices; double front = double.MinValue, top = double.MinValue, side = 0;
            for (int i = 0; i + 2 < v.Length; i += 3) { front = System.Math.Max(front, v[i + 2]); top = System.Math.Max(top, v[i + 1]); side += v[i] / (v.Length / 3); }
            string why = front >= mainZ ? "it sits in front of the main wheels" : System.Math.Abs(side) >= 0.5 ? "it isn't in the middle of the plane" : "it is too high above the ground";
            // (with a better place under the tail the game hangs its own hook there and leaves the drawn one out)
            var note = Warn(s.Id, spot == null ? $"\"{s.Name}\" can't catch the wire on a carrier: {why}. The tail is too high for any hook; shorter main legs or main wheels further back help."
                : $"\"{s.Name}\" can't work where it is: {why}. In the game another hook hangs under the tail instead.");
            if (spot != null) note.Level = "note";
            if (spot != null)
            {
                note.Fix = BuilderNote.MoveTo; note.Items = new List<string> { s.Id };
                note.Move = Round(new Vec3(System.Math.Abs(side) < 0.5 ? 0 : -side, spot.Position[1] - top, spot.Position[2] - front));
            }
            notes.Add(note);
        }

        // ---------------------------------------------------------------- hinges

        private static void Hinges(PlaneSpec spec, GeneratedPlane plane, List<Node> nodes, List<BuilderNote> notes)
        {
            var shapes = spec.Shapes ?? new List<ShapeSpec>(); var bodies = nodes.Where(n => n.Body && !n.Moves && n.Skin.Across > 1).ToList();
            foreach (var s in shapes.Where(s => s.Motion != null))
            {
                var m = s.Motion!; var part = nodes.FirstOrDefault(n => n.Id == s.Id && !n.Left); if (part == null) continue;
                BuilderNote Say(string message, System.Action<MotionDef> mend) { var n = Warn(s.Id, message, BuilderNote.Hinge); n.Motion = m.Clone(); mend(n.Motion); notes.Add(n); return n; }
                if (!string.IsNullOrEmpty(m.AttachedTo) && !shapes.Any(x => x.Id == m.AttachedTo)) { Say($"\"{s.Name}\" should move with a part that isn't there any more.", x => x.AttachedTo = null); continue; }
                if (m.Driver != MotionDef.None && m.Driver != MotionDef.Tilt && m.Amount == 0) { Say($"\"{s.Name}\" is set to move, but by nothing at all.", x => x.Amount = m.Slide ? 0.3 : m.Driver == MotionDef.Spin ? 60 : 45); continue; }
                if (m.Slide || m.Driver == MotionDef.None || m.Driver == MotionDef.Tilt || m.Driver == MotionDef.Spin || !Three(m.Pivot) || !Three(m.Axis)) continue;

                // The hinge line, and how far it is from the part.
                Vec3 at = Vec3.FromArray(m.Pivot), axis = Vec3.FromArray(m.Axis).Normalized; if (axis.Length < 0.5) axis = Vec3.Right;
                var mid = (part.Skin.Lo + part.Skin.Hi) / 2; var foot = at + axis * Vec3.Dot(mid - at, axis); double reach = (mid - foot).Length, size = part.Skin.Across;
                if (reach > 1.5 * size + 1)
                {
                    double near = part.Skin.To(foot, 1e6, out var q);
                    Say($"The hinge of \"{s.Name}\" is {M(near)} away from it, so it swings through the air.", x => x.Pivot = Round(q)); continue;
                }
                bool opens = m.Driver == MotionDef.Gear || m.Driver == MotionDef.Airbrake || m.Driver == MotionDef.Canopy || m.Driver == MotionDef.Bay;
                if (!opens || m.Reverse || s.Interior || s.Covers != null || !string.IsNullOrEmpty(m.AttachedTo) || System.Math.Abs(m.Amount) >= 150) continue;
                var points = part.Skin.Points(40); var others = bodies.Where(n => n != part).ToList();
                double In(double share) => Share(points.Select(p => m.Place(p, share)).ToList(), p => others.Any(b => b.Skin.Holds(p)));
                double open = In(1); if (open < 0.7) continue;
                double back = In(-1); if (back > open - 0.4) continue;
                Say($"\"{s.Name}\" swings into the plane instead of out of it.", x => x.Amount = -m.Amount);
            }
        }
    }
}
