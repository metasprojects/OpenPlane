using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;

namespace OpenPlane.Core.Builder
{
    public static partial class MakePart
    {
        public const string All = "all";

        private static Regex Rx(string words) => new Regex(words, RegexOptions.CultureInvariant);
        // Names are compared as plain words ("Main_Wing.L" is "main wing l"), so "wingtip rail" is no wing.
        private static readonly Regex Side = Rx("\\b(left|right|port|starboard|l|r|lh|rh|lft|rgt)\\b"), Number = Rx("\\b\\d+\\b"),
            // Things that sit on wings and legs, or are only named after them.
            OnlyNear = Rx("\\b(tips?|winglets?|rails?|pylons?|lights?|lamps?|wicks?|doors?|fairings?|pods?|fences?|hinges?|bays?|wells?|vanes?|antennas?|aerials?|racks?|launchers?|tanks?|missiles?|bombs?|tracks?|hooks?|cones?|booms?|pipes?|nozzles?|bumpers?|skids?|handles?|levers?|pedals?|sticks?|seats?|covers?|hydraulics?|actuators?|decals?|stripes?|roots?|boxe?s?|spars?|ribs?|bolts?|screws?|rivets?|logos?|walk\\w*|pits?|mirrors?|sensors?|cameras?)\\b"),
            IsWing = Rx("\\b(wings?|main ?planes?|mainplanes?)\\b"), IsCanard = Rx("\\b(canards?|fore ?planes?)\\b"),
            IsTail = Rx("\\b(stabili[sz]ers?|stabilators?|stabs?|hstabs?|h stabs?|tail ?planes?|tail ?wings?|horizontal tails?|tails?)\\b"),
            IsFin = Rx("\\b(fins?|tail ?fins?|vertical (tails?|stab\\w*)|vstabs?|v stabs?)\\b"),
            IsGear = Rx("\\b(gears?|landing ?gears?|undercarriages?|wheels?|tyres?|tires?|struts?|oleos?|legs?|main ?gears?|nose ?gears?|nose ?wheels?|main ?wheels?|tail ?wheels?)\\b");

        private static string Plain(string? name) => Regex.Replace(Regex.Replace(name ?? "", "([a-z0-9])([A-Z])", "$1 $2").ToLowerInvariant(), "[^a-z0-9]+", " ").Trim();

        /// <summary>What a part's name says it is: a kind for <see cref="Make"/>; null when it doesn't say.</summary>
        public static string? KindNamed(string? name)
        {
            string n = Plain(name);
            if (n.Length == 0 || OnlyNear.IsMatch(n)) return null;
            if (ControlNamed(n) is string control) return control;
            if (IsGear.IsMatch(n)) return Gear;
            if (IsCanard.IsMatch(n)) return Tail;
            if (IsFin.IsMatch(n)) return Fin;
            return IsTail.IsMatch(n) ? Tail : IsWing.IsMatch(n) ? Wing : null;
        }

        /// <summary>
        /// Makes everything of a model work whose name says what it is: its wings, tails and fins, then the flaps on them, then its
        /// landing gear. Changes <paramref name="spec"/> and returns all that changed. <paramref name="ids"/>: only these shapes (none: all).
        /// </summary>
        public static Result MakeAll(PlaneSpec spec, ICollection<string>? ids = null)
        {
            var parts = (spec.Shapes ?? new List<ShapeSpec>()).Where(s => s != null && s.Covers == null && !s.Interior && (ids == null || ids.Count == 0 || ids.Contains(s.Id)))
                .Select(s => (kind: KindNamed(s.Name)!, s)).Where(x => x.kind != null).Select(x => new Piece(x.kind, x.s)).Where(p => p.Points > 0).ToList();
            if (parts.Count == 0) throw new MeshOpException("None of the model's parts is named after what it is, like \"Wing\", \"Fin\" or \"Main gear\". Select its wing and press Wing under \"Make it work as\".");
            var all = new Result(); var done = new HashSet<string>();
            void Do(IEnumerable<Piece> group, string kind, string? name = null)
            {
                var shapes = group.SelectMany(p => p.Shapes).Where(s => !done.Contains(s.Id)).ToList();
                if (shapes.Count == 0) return;
                Result r;
                try { r = Make(spec, shapes.Select(s => s.Id), kind); }
                catch (MeshOpException e) { all.Notes.Add($"\"{shapes[0].Name}\": {e.Message}"); return; }
                if (name != null) foreach (var w in r.Wings) w.Name = name;
                Put(spec, r); done.UnionWith(r.Shapes.Select(x => x.Id));
                foreach (var w in r.Wings) { all.Wings.RemoveAll(x => x.Id == w.Id); all.Wings.Add(w); }
                all.Gear.AddRange(r.Gear); all.Shapes.AddRange(r.Shapes);
                foreach (string n in r.Notes) all.Notes.Add($"{(r.Wings.FirstOrDefault()?.Name ?? r.Gear.FirstOrDefault()?.Name ?? shapes[0].Name)}: {n}");
            }

            foreach (string kind in new[] { Wing, Tail, Fin })
                foreach (var g in Pairs(parts.Where(p => p.Kind == kind)))
                {
                    // "Stabilizer" and "tail" can be either; the way it stands decides.
                    bool up = kind != Fin && Upright(Triangles(g.SelectMany(p => p.Shapes).ToList()));
                    Do(g, up ? Fin : kind, !up && IsCanard.IsMatch(Plain(g[0].Shapes[0].Name)) ? "Canard" : null);
                }
            var controls = new HashSet<string>();
            foreach (var p in parts.Where(p => Controls.Contains(p.Kind)).GroupBy(p => p.Kind))
                foreach (var g in Pairs(p)) Do(g, p.Key);
            // A model with flaps of its own has the ones it has; the ones a new wing gets are for the others.
            foreach (var w in all.Wings.Where(w => w.Surfaces.Any(s => s.Id != null))) w.Surfaces.RemoveAll(s => s.Id == null);
            // A leg is all the parts called so that touch: its wheel, its strut, its fork.
            foreach (var g in Pairs(Touching(parts.Where(p => p.Kind == Gear).ToList()))) Do(g, Gear);

            if (all.Wings.Count + all.Gear.Count == 0) throw new MeshOpException("That didn't work. " + string.Join(" ", all.Notes.Take(2)));
            all.Select = all.Wings.Count > 0 ? "wing:" + all.Wings[0].Id : "gear:" + all.Gear[0].Id;
            var named = all.Wings.Select(w => (w.Name, n: w.Vertical && w.Mirror ? 2 : 1)).Concat(all.Gear.Select(g => (g.Name, n: 1))).GroupBy(x => x.Name).Select(x => (name: x.Key, n: x.Sum(y => y.n))).ToList();
            var says = named.Select(x => x.n == 1 ? x.name.ToLowerInvariant() : $"{x.n} {x.name.ToLowerInvariant()}s").ToList();
            var moves = all.Wings.SelectMany(w => w.Surfaces).Select(s => s.Type + "s").Distinct().ToList();
            all.Message = $"These work now: {List(says)}." + (moves.Count > 0 ? $" The {List(moves)} move." : "");
            return all;
        }

        private static string List(List<string> of) => of.Count < 2 ? string.Concat(of) : string.Join(", ", of.Take(of.Count - 1)) + " and " + of[of.Count - 1];

        /// <summary>Puts what <see cref="Make"/> answered into the plane.</summary>
        public static void Put(PlaneSpec spec, Result r)
        {
            foreach (var w in r.Wings) { int at = spec.Wings.FindIndex(x => x.Id == w.Id); if (at < 0) spec.Wings.Add(w); else spec.Wings[at] = w; }
            spec.Gear.AddRange(r.Gear.Where(g => spec.Gear.All(x => x.Id != g.Id))); spec.Fuselages.AddRange(r.Fuselages.Where(f => spec.Fuselages.All(x => x.Id != f.Id)));
            spec.Shapes?.RemoveAll(s => s != null && r.Remove.Contains(s.Id));
            foreach (var c in r.Shapes) if (spec.Shapes?.FirstOrDefault(x => x?.Id == c.Id) is ShapeSpec s) { s.Covers = c.Covers; if (c.Motion != null) s.Motion = c.Motion; }
        }

        /// <summary>Parts of a model that belong together, with the box they fill.</summary>
        private sealed class Piece
        {
            public readonly string Kind; public readonly List<ShapeSpec> Shapes; public readonly int Points; public Vec3 Lo, Hi;
            public Piece(string kind, ShapeSpec s)
            {
                Kind = kind; Shapes = new List<ShapeSpec> { s };
                var v = ShapeMesh.ToMeshData(s).Vertices; Points = v.Length / 3; if (Points == 0) return;
                double Edge(int k, bool top) { double at = v[k]; for (int i = k; i < v.Length; i += 3) at = top ? System.Math.Max(at, v[i]) : System.Math.Min(at, v[i]); return at; }
                Lo = new Vec3(Edge(0, false), Edge(1, false), Edge(2, false)); Hi = new Vec3(Edge(0, true), Edge(1, true), Edge(2, true));
            }
            public Vec3 Middle => (Lo + Hi) / 2;
            public bool Touches(Piece b, double by) => Lo.X - by < b.Hi.X && b.Lo.X - by < Hi.X && Lo.Y - by < b.Hi.Y && b.Lo.Y - by < Hi.Y && Lo.Z - by < b.Hi.Z && b.Lo.Z - by < Hi.Z;
            public void Take(Piece b)
            {
                Shapes.AddRange(b.Shapes);
                Lo = new Vec3(System.Math.Min(Lo.X, b.Lo.X), System.Math.Min(Lo.Y, b.Lo.Y), System.Math.Min(Lo.Z, b.Lo.Z)); Hi = new Vec3(System.Math.Max(Hi.X, b.Hi.X), System.Math.Max(Hi.Y, b.Hi.Y), System.Math.Max(Hi.Z, b.Hi.Z));
            }
        }

        /// <summary>The right and left of the same thing together, also when they aren't exact mirror images.</summary>
        private static List<List<Piece>> Pairs(IEnumerable<Piece> pieces)
        {
            var left = pieces.OrderByDescending(p => p.Middle.X).ToList(); var made = new List<List<Piece>>();
            while (left.Count > 0)
            {
                var p = left[0]; left.RemoveAt(0); var g = new List<Piece> { p }; made.Add(g);
                double near = 0.1 + 0.05 * (p.Hi - p.Lo).Length;
                var other = left.FirstOrDefault(b => (new Vec3(-b.Middle.X, b.Middle.Y, b.Middle.Z) - p.Middle).Length < near && System.Math.Abs((b.Hi - b.Lo).Length - (p.Hi - p.Lo).Length) < near);
                if (other != null && p.Middle.X > 0.05) { g.Add(other); left.Remove(other); }
            }
            return made;
        }

        private static List<Piece> Touching(List<Piece> pieces)
        {
            for (int i = 0; i < pieces.Count; i++)
                for (int j = i + 1; j < pieces.Count; j++)
                    if (pieces[i].Touches(pieces[j], 0.06)) { pieces[i].Take(pieces[j]); pieces.RemoveAt(j); i = -1; break; }
            return pieces;
        }
    }
}
