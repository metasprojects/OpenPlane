using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;

namespace OpenPlane.Core.Builder
{
    /// <summary>
    /// "Make this a wing": fits a working part into model parts and makes them its look (<see cref="ShapeSpec.Covers"/>). The answer is
    /// what changes in the plane: parts new or changed, and what each shape is the look of.
    /// </summary>
    public static partial class MakePart
    {
        public const string Wing = "wing", Tail = "tail", Fin = "fin", Gear = "gear", Body = "body";
        public static readonly string[] Controls = { "aileron", "flap", "elevator", "rudder", "elevon", "flaperon", "ruddervator", "slat", "airbrake" };
        /// <summary>A shape on the other side counts as a part's twin when it is its mirror image within this share of its size.</summary>
        private const double TwinWithin = 0.02;

        public sealed class ShapeChange
        {
            public string Id { get; set; } = "";
            public CoversSpec? Covers { get; set; }
            public MotionDef? Motion { get; set; }
        }

        public sealed class Result
        {
            public List<WingSpec> Wings { get; } = new List<WingSpec>();
            public List<GearSpec> Gear { get; } = new List<GearSpec>();
            public List<FuselageSpec> Fuselages { get; } = new List<FuselageSpec>();
            public List<ShapeChange> Shapes { get; } = new List<ShapeChange>();
            /// <summary>Shapes that a body made of rings took the place of.</summary>
            public List<string> Remove { get; } = new List<string>();
            /// <summary>The part to select, "wing:&lt;id&gt;".</summary>
            public string Select { get; set; } = "";
            public string Message { get; set; } = "";
            public List<string> Notes { get; } = new List<string>();
        }

        private static readonly Regex Named = new Regex("(aileron|flaperon|ruddervator|elevon|elevator|rudder|slat|flap)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>The control surface a part's name says it is; null when it doesn't.</summary>
        public static string? ControlNamed(string? name) => name != null && Named.Match(name) is { Success: true } m ? m.Value.ToLowerInvariant() : null;

        public static Result Make(PlaneSpec spec, IEnumerable<string> ids, string kind)
        {
            var wanted = new HashSet<string>(ids);
            var shapes = (spec.Shapes ?? new List<ShapeSpec>()).Where(s => s != null && wanted.Contains(s.Id)).ToList();
            if (shapes.Count == 0) throw new MeshOpException("Pick a part of the model first.");
            if (kind == Body) return MakeBody(shapes);
            shapes.AddRange(Twins(spec, shapes));
            if (kind == Gear) return MakeGear(spec, shapes);
            if (Controls.Contains(kind)) return MakeControl(spec, shapes, kind);
            if (kind != Wing && kind != Tail && kind != Fin) throw new MeshOpException("OpenPlane doesn't know that kind of part.");
            return MakeWing(spec, shapes, kind);
        }

        /// <summary>Fits a wing again to the model it wears: after its model changed, or when the numbers were changed too far.</summary>
        public static Result FitAgain(PlaneSpec spec, string wingId)
        {
            var w = spec.Wings.FirstOrDefault(x => x.Id == wingId) ?? throw new MeshOpException("That wing isn't there any more.");
            var worn = Worn(spec, w.Id).ToList();
            if (worn.Count == 0) throw new MeshOpException($"\"{w.Name}\" doesn't wear a model.");
            var r = new Result { Select = "wing:" + w.Id };
            var again = Copy(w);
            Fit(again, worn, r);
            foreach (var s in again.Surfaces.Where(s => s.Id != null)) Place(again, s, worn.Where(x => x.Covers!.Surface == s.Id).ToList());
            r.Wings.Add(again); r.Message = Words(again);
            return r;
        }

        private static IEnumerable<ShapeSpec> Worn(PlaneSpec spec, string part) => (spec.Shapes ?? new List<ShapeSpec>()).Where(s => s?.Covers != null && s.Covers.Part == part);

        // ---------------------------------------------------------------- wings

        private static Result MakeWing(PlaneSpec spec, List<ShapeSpec> shapes, string kind)
        {
            var r = new Result();
            var w = new WingSpec
            {
                Id = NewId("wing"), Vertical = kind == Fin, Name = kind == Fin ? "Fin" : kind == Tail ? "Tailplane" : "Wing", Mirror = true,
                Panels = new List<WingPanel>(), Surfaces = new List<SurfaceSpec>(),
            };
            var tris = Triangles(shapes);
            if (kind != Fin && Upright(tris)) { w.Vertical = true; if (kind == Wing) w.Name = "Fin"; }
            Fit(w, shapes, r, tris);
            // Its flaps and ailerons, when they are parts of their own and say so; else the ones a new wing gets.
            var named = shapes.Where(s => ControlNamed(s.Name) != null).ToList();
            if (named.Count == shapes.Count) named.Clear();
            foreach (var s in shapes.Except(named)) r.Shapes.Add(new ShapeChange { Id = s.Id, Covers = new CoversSpec { Part = w.Id } });
            foreach (var g in named.GroupBy(s => (ControlNamed(s.Name)!, Row(s)))) AddControl(w, g.ToList(), g.Key.Item1, r);
            if (w.Surfaces.Count == 0)
            {
                if (w.Vertical) w.Surfaces.Add(new SurfaceSpec { Type = "rudder", FromPct = 5, ToPct = 92, ChordPct = 28 });
                else if (kind == Tail) w.Moving = new SurfaceSpec { Type = "elevator" };
                else
                {
                    w.Surfaces.Add(new SurfaceSpec { Type = "flap", FromPct = 5, ToPct = 55, ChordPct = 22 });
                    w.Surfaces.Add(new SurfaceSpec { Type = "aileron", FromPct = 58, ToPct = 94, ChordPct = 22 });
                }
            }
            r.Wings.Add(w); r.Select = "wing:" + w.Id; r.Message = Words(w);
            return r;
        }

        /// <summary>Which of several flaps of a kind it is: by its place across the span, the same on both sides.</summary>
        private static int Row(ShapeSpec s) { var c = FuselageLoft.BoundsCenter(ShapeMesh.ToMeshData(s)); return (int)System.Math.Round((System.Math.Abs(c.X) + System.Math.Abs(c.Y)) / 0.3); }

        private static Result MakeControl(PlaneSpec spec, List<ShapeSpec> shapes, string kind)
        {
            var at = OneSide(Triangles(shapes), out _);
            var c = at.Aggregate(Vec3.Zero, (a, b) => a + b) / System.Math.Max(1, at.Count);
            // The wing it sits on: the one whose outline it touches, or nearly.
            WingSpec? on = null; double best = double.MaxValue;
            foreach (var x in spec.Wings.Where(x => x.Kind == WingSpec.WingKind))
            {
                var (t, f, h) = Where(x, c);
                double off = (System.Math.Max(0, System.Math.Max(-t, t - 1)) * x.Span) + System.Math.Max(0, System.Math.Max(-f, f - 1)) * System.Math.Max(x.RootChord, x.TipChord) + System.Math.Abs(h);
                if (off < best) { best = off; on = x; }
            }
            if (on == null || best > 0.6 * on.RootChord + 0.3)
                throw new MeshOpException($"There is no working wing or tail next to it yet. Make that part of the model a wing (or tail, or fin) first, then this its {Label(kind)}.");
            var r = new Result(); var w = Copy(on);
            var worn = Worn(spec, w.Id).Where(s => shapes.All(x => x.Id != s.Id)).ToList();
            // A wing whose model has no trailing edge there was measured without it: measure the two together.
            if (worn.Count > 0) Fit(w, worn.Concat(shapes).ToList(), r);
            AddControl(w, shapes, kind, r);
            foreach (var s in w.Surfaces.Where(s => s.Id != null && worn.Any(x => x.Covers!.Surface == s.Id))) Place(w, s, worn.Where(x => x.Covers!.Surface == s.Id).ToList());
            var made = w.Surfaces.Last();
            r.Wings.Add(w); r.Select = "wing:" + w.Id;
            r.Message = $"It is the {Label(kind)} of \"{w.Name}\" now: {made.FromPct:0} to {made.ToPct:0} % of the span, {made.ChordPct:0} % of the chord. It moves in the game.";
            return r;
        }

        private static string Label(string kind) => kind == "airbrake" ? "airbrake" : kind;

        /// <summary>A control surface with a model of its own; the ones without that it overlaps make room.</summary>
        private static void AddControl(WingSpec w, List<ShapeSpec> shapes, string kind, Result r)
        {
            var s = new SurfaceSpec { Id = NewId("surface"), Type = kind, Edge = kind == "slat" ? "leading" : "trailing" };
            Place(w, s, shapes);
            w.Surfaces.RemoveAll(x => x.Id == null && DesignGenerator.IsLeadingSurface(x) == DesignGenerator.IsLeadingSurface(s) && (x.Type == kind || System.Math.Min(x.ToPct, s.ToPct) - System.Math.Max(x.FromPct, s.FromPct) > 1));
            if (w.Moving != null && w.Moving.Type == kind) w.Moving = null;
            w.Surfaces.Add(s);
            foreach (var x in shapes) { r.Shapes.RemoveAll(y => y.Id == x.Id); r.Shapes.Add(new ShapeChange { Id = x.Id, Covers = new CoversSpec { Part = w.Id, Surface = s.Id } }); }
        }

        /// <summary>Puts a surface where its model lies on the wing.</summary>
        private static void Place(WingSpec w, SurfaceSpec s, List<ShapeSpec> shapes)
        {
            if (shapes.Count == 0) return;
            var pts = OneSide(Triangles(shapes), out _).Select(p => Where(w, p)).ToList();
            if (pts.Count == 0) return;
            double from = Share(pts.Select(p => p.t), 0.01), to = Share(pts.Select(p => p.t), 0.99);
            bool lead = DesignGenerator.IsLeadingSurface(s);
            // Its hinge: how far in it reaches, at places all along it.
            var reach = Enumerable.Range(0, 8).Select(i => pts.Where(p => p.t >= from + (to - from) * i / 8 && p.t <= from + (to - from) * (i + 1) / 8).Select(p => lead ? p.f : 1 - p.f).DefaultIfEmpty(double.NaN).Max())
                .Where(x => !double.IsNaN(x)).ToList();
            s.FromPct = System.Math.Round(100 * System.Math.Max(0, System.Math.Min(0.98, from)), 1); s.ToPct = System.Math.Round(100 * System.Math.Max(0.02, System.Math.Min(1, to)), 1);
            s.ChordPct = System.Math.Round(System.Math.Max(5, System.Math.Min(60, 100 * WingFit.Median(reach))), 1);
        }

        private static double Share(IEnumerable<double> of, double at) { var l = of.OrderBy(x => x).ToList(); return l[(int)System.Math.Round((l.Count - 1) * at)]; }

        /// <summary>Where a point lies on a wing's right panel: along the span and back along the chord (0 to 1 inside it), and metres off its plane.</summary>
        private static (double t, double f, double h) Where(WingSpec w, Vec3 p)
        {
            var (rl, rt, tl, tt, up) = DesignGenerator.Planform(w);
            var across = Vec3.Cross((rt - rl).Normalized, up); if (Vec3.Dot(across, tl - rl) < 0) across = across * -1;
            double t = Vec3.Dot(p - rl, across) / System.Math.Max(1e-6, Vec3.Dot(tl - rl, across));
            var l = Vec3.Lerp(rl, tl, t); var b = Vec3.Lerp(rt, tt, t); var c = b - l;
            return (t, Vec3.Dot(p - l, c) / System.Math.Max(1e-9, c.LengthSquared), Vec3.Dot(p - l, up));
        }

        /// <summary>Gives the wing the shape of these model parts.</summary>
        private static void Fit(WingSpec w, List<ShapeSpec> shapes, Result r, List<Vec3>? all = null)
        {
            var one = OneSide(all ?? Triangles(shapes), out bool both, w.Vertical);
            var f = WingFit.Of(one, w.Vertical) ?? throw new MeshOpException("That doesn't look like a wing: it has no span and chord to measure. Pick the wing's part of the model.");
            if (f.Span < 0.05 || f.RootChord < 0.05) throw new MeshOpException("That is too small to be a wing (under 5 cm).");
            w.Mirror = both;
            double R(double v, int d = 3) => System.Math.Round(v, d);
            w.Root = new[] { R(f.Root.X), R(f.Root.Y), R(f.Root.Z) };
            if (!both && w.Vertical && System.Math.Abs(f.Root.X) < 0.03) w.Root[0] = 0;
            w.Span = R(f.Span); w.RootChord = R(f.RootChord); w.TipChord = R(f.TipChord); w.SweepDeg = R(f.SweepDeg, 1);
            w.DihedralDeg = System.Math.Abs(f.LeanDeg) < 0.3 ? 0 : R(f.LeanDeg, 1); w.IncidenceDeg = R(f.IncidenceDeg, 2); w.TwistDeg = R(f.TwistDeg, 1);
            w.ThicknessRatio = R(f.RootThickness);
            var section = new WingSection { Camber = R(f.Camber), CamberAt = f.Camber == 0 ? 0.4 : R(f.CamberAt, 2) };
            if (System.Math.Abs(f.TipThickness - f.RootThickness) > 0.012) section.TipThickness = R(f.TipThickness);
            w.Section = WingSection.Of(section);
            if (f.Match < 0.9) r.Notes.Add($"Its outline has a kink or a strake; the straight wing in it covers {100 * f.Match:0} % of it. That is what it flies with, and you can change the numbers.");
        }

        private static string Words(WingSpec w)
        {
            double area = w.Span * (w.RootChord + w.TipChord) / 2 * (w.Mirror ? 2 : 1);
            string size = w.Vertical ? $"{w.Span:0.##} m high" : $"{Tip(w):0.##} m tip to tip";
            string moves = w.Moving != null ? "All of it moves." : w.Surfaces.Count == 0 ? "" : $"Its {string.Join(" and ", w.Surfaces.Select(s => s.Type).Distinct())} move" + (w.Surfaces.Select(s => s.Type).Distinct().Count() == 1 ? "s." : ".");
            return $"\"{w.Name}\" works now: {area:0.#} m², {size}, {100 * w.ThicknessRatio:0.#} % thick. {moves}".Trim();
        }

        private static double Tip(WingSpec w) { var (_, _, tl, _, _) = DesignGenerator.Planform(w); return (w.Mirror ? 2 : 1) * System.Math.Abs(tl.X); }

        /// <summary>Whether it stands more than it lies: which way its faces look.</summary>
        private static bool Upright(List<Vec3> tris)
        {
            double x = 0, y = 0;
            for (int i = 0; i + 2 < tris.Count; i += 3) { var n = Vec3.Cross(tris[i + 1] - tris[i], tris[i + 2] - tris[i]); x += System.Math.Abs(n.X); y += System.Math.Abs(n.Y); }
            return x > 1.2 * y;
        }

        // ---------------------------------------------------------------- landing gear

        private static Result MakeGear(PlaneSpec spec, List<ShapeSpec> shapes)
        {
            var pts = OneSide(Triangles(shapes), out bool both);
            double low = pts.Min(p => p.Y), top = pts.Max(p => p.Y), high = top - low;
            if (high < 0.1) throw new MeshOpException("That is too small to be a landing gear leg (under 10 cm high).");
            // The wheel from its side view: how wide the leg is at each height over its lowest point. One circle, or two behind each other.
            const int Bins = 40; double reach = System.Math.Min(high, 1.6);
            var min = Enumerable.Repeat(double.MaxValue, Bins).ToArray(); var max = Enumerable.Repeat(double.MinValue, Bins).ToArray();
            for (int i = 0; i + 2 < pts.Count; i += 3)
                for (int e = 0; e < 3; e++)
                {
                    Vec3 a = pts[i + e], b = pts[i + (e + 1) % 3];
                    double lo = System.Math.Min(a.Y, b.Y), hi = System.Math.Max(a.Y, b.Y);
                    for (int k = System.Math.Max(0, (int)System.Math.Ceiling((lo - low) / reach * Bins - 0.5)); k < Bins && low + (k + 0.5) * reach / Bins <= hi; k++)
                    {
                        double y = low + (k + 0.5) * reach / Bins, z = System.Math.Abs(b.Y - a.Y) < 1e-9 ? a.Z : a.Z + (b.Z - a.Z) * (y - a.Y) / (b.Y - a.Y);
                        min[k] = System.Math.Min(min[k], z); max[k] = System.Math.Max(max[k], z);
                    }
                }
            double radius = 0.3, apart = 0, best = double.MaxValue;
            for (double q = 0.05; q <= System.Math.Min(1.2, high * 0.75); q *= 1.03)
                for (int bogie = 0; bogie <= 20; bogie++)
                {
                    double miss = 0; int n = 0;
                    double c = bogie * 0.1 * q;
                    for (int k = 0; k < Bins; k++)
                    {
                        double h = (k + 0.5) * reach / Bins; if (h > 1.1 * q) break;
                        if (max[k] < min[k]) { miss += q * q; n++; continue; }
                        double d = (max[k] - min[k]) / 2 - c - System.Math.Sqrt(System.Math.Max(0, 2 * q * h - h * h));
                        miss += d * d; n++;
                    }
                    // Bigger circles are tried on more of the leg, so the fit is judged for its size.
                    if (n < 3) continue;
                    miss = System.Math.Sqrt(miss / n) / q + 0.004 * bogie;
                    if (miss < best) { best = miss; radius = q; apart = c; }
                }
            var wheel = pts.Where(p => p.Y < low + 2 * radius).ToList();
            double wx = (wheel.Min(p => p.X) + wheel.Max(p => p.X)) / 2, wz = (wheel.Min(p => p.Z) + wheel.Max(p => p.Z)) / 2;
            if (!both && System.Math.Abs(wx) < 0.12) wx = 0;
            var mount = pts.Where(p => p.Y > top - 0.12 * high).ToList();
            var pivot = new Vec3(mount.Average(p => p.X), top - 0.04 * high, mount.Average(p => p.Z)); if (wx == 0) pivot = new Vec3(0, pivot.Y, pivot.Z);

            var stats = DesignGenerator.Generate(Bare(spec, shapes)); double mid = Balance(stats);
            string kind = wx == 0 ? wz > mid ? "nose" : "tail" : "main";
            var g = new GearSpec
            {
                Id = NewId("gear"), Name = kind == "nose" ? "Nose gear" : kind == "tail" ? "Tail wheel" : "Main gear", Kind = kind, Mirror = both,
                Position = new[] { System.Math.Round(wx, 3), System.Math.Round(top, 3), System.Math.Round(wz, 3) },
                StrutLength = System.Math.Round(System.Math.Max(0.05, high - radius), 3), WheelRadius = System.Math.Round(radius, 3), Travel = System.Math.Round(System.Math.Max(0.08, System.Math.Min(0.35, 0.18 * high)), 2),
                Steerable = kind != "main", Brakes = kind == "main", Retractable = true,
            };
            var r = new Result { Select = "gear:" + g.Id };
            var (axis, amount, way, share) = Folds(stats.Meshes, pts, pivot, kind);
            var motion = new MotionDef { Driver = MotionDef.Gear, Pivot = pivot.ToArray(), Axis = axis.ToArray(), Amount = amount, Seconds = 3, Reverse = true };
            foreach (var s in shapes)
            {
                bool left = !s.Mirror && both && FuselageLoft.BoundsCenter(ShapeMesh.ToMeshData(s)).X < 0;
                r.Shapes.Add(new ShapeChange { Id = s.Id, Covers = new CoversSpec { Part = g.Id }, Motion = left ? motion.Mirrored() : motion.Clone() });
            }
            r.Gear.Add(g);
            r.Message = $"\"{g.Name}\" works now: a wheel {2 * radius * 100:0} cm across{(apart > 0.3 * radius ? ", several behind each other" : "")}, and it folds {way}.";
            if (share < 0.7 && stats.Meshes.Count > 0) r.Notes.Add("Folded away, part of it still sticks out of the body. Change its hinge under Moves in flight, or untick Retractable to leave it down.");
            return r;
        }

        private static double Balance(GeneratedPlane p) { var v = p.Meshes.Where(m => m.IsBody()).SelectMany(m => Enumerable.Range(0, m.Vertices.Length / 3).Select(i => (double)m.Vertices[i * 3 + 2])).ToList(); return v.Count == 0 ? 0 : (v.Min() + v.Max()) / 2; }

        /// <summary>The plane without these shapes and without what doesn't make its body.</summary>
        private static PlaneSpec Bare(PlaneSpec spec, List<ShapeSpec> shapes) => new PlaneSpec
        {
            Fuselages = spec.Fuselages, Materials = spec.Materials, Wings = new List<WingSpec>(), Engines = new List<EngineSpec>(), Gear = new List<GearSpec>(),
            Shapes = (spec.Shapes ?? new List<ShapeSpec>()).Where(s => s != null && !shapes.Contains(s) && s.Covers == null && s.Motion == null && !s.Interior).ToList(),
        };

        /// <summary>The way a leg folds: forward, back, in or out, whichever leaves the most of it inside the body.</summary>
        private static (Vec3 axis, double amount, string way, double share) Folds(List<MeshData> meshes, List<Vec3> pts, Vec3 pivot, string kind)
        {
            var body = meshes.Where(m => m.IsBody()).ToList();
            var some = Enumerable.Range(0, 48).Select(i => pts[(int)((long)i * (pts.Count - 1) / 47)]).ToList();
            var ways = new List<(Vec3 axis, double amount, string way)> { (Vec3.Right, -92, "forward"), (Vec3.Right, 92, "back") };
            if (kind == "main") { ways.Add((Vec3.Forward, -88, "inward")); ways.Add((Vec3.Forward, 88, "outward")); }
            (Vec3, double, string, double) best = (ways[0].axis, ways[0].amount, ways[0].way, 0);
            if (body.Count == 0) return best;
            double most = -1;
            foreach (var (axis, amount, way) in ways)
            {
                var q = Quat.AngleAxis(amount, axis); int inside = 0;
                foreach (var p in some)
                {
                    var at = pivot + q * (p - pivot);
                    var h = OpenPlane.Core.Skin.Seats.Heights(body, at.X, at.Z);
                    if (h.Count > 1 && h.Min() - 0.03 < at.Y && h.Max() + 0.03 > at.Y) inside++;
                }
                double share = inside / (double)some.Count;
                if (share > most + 0.03) { most = share; best = (axis, amount, way, share); }
            }
            return best;
        }

        // ---------------------------------------------------------------- bodies

        /// <summary>A body made of rings in the model's place, cut across where its shape changes.</summary>
        private static Result MakeBody(List<ShapeSpec> shapes)
        {
            var tris = Triangles(shapes);
            double lo = tris.Min(p => p.Z), hi = tris.Max(p => p.Z), length = hi - lo;
            if (length < 0.1) throw new MeshOpException("That is too short to be a body (under 10 cm).");
            const int Sides = 32, Fine = 48;
            var rings = new List<(double z, Vec3 c, double[] r)>();
            for (int k = 0; k <= Fine; k++)
            {
                double z = lo + length * System.Math.Max(0.002, System.Math.Min(0.998, k / (double)Fine));
                var edge = new List<(Vec3 a, Vec3 b)>();
                for (int i = 0; i + 2 < tris.Count; i += 3)
                {
                    Vec3 p = default, q = default; int found = 0;
                    for (int e = 0; e < 3 && found < 2; e++)
                    {
                        Vec3 a = tris[i + e], b = tris[i + (e + 1) % 3];
                        if ((a.Z <= z) == (b.Z <= z)) continue;
                        var x = Vec3.Lerp(a, b, (z - a.Z) / (b.Z - a.Z)); if (found++ == 0) p = x; else q = x;
                    }
                    if (found == 2) edge.Add((p, q));
                }
                if (edge.Count == 0) continue;
                double x0 = edge.Min(e => System.Math.Min(e.a.X, e.b.X)), x1 = edge.Max(e => System.Math.Max(e.a.X, e.b.X)), y0 = edge.Min(e => System.Math.Min(e.a.Y, e.b.Y)), y1 = edge.Max(e => System.Math.Max(e.a.Y, e.b.Y));
                var c = new Vec3((x0 + x1) / 2, (y0 + y1) / 2, z); var r = new double[Sides];
                for (int s = 0; s < Sides; s++)
                {
                    // The farthest skin that way: point 0 at the top, then towards +x (FuselageLoft.RingPoints).
                    double turn = 2 * System.Math.PI * s / Sides, dx = System.Math.Sin(turn), dy = System.Math.Cos(turn);
                    foreach (var (a, b) in edge)
                    {
                        double ax = a.X - c.X, ay = a.Y - c.Y, ex = b.X - a.X, ey = b.Y - a.Y, det = ex * dy - ey * dx;
                        if (System.Math.Abs(det) < 1e-12) continue;
                        double u = (ay * dx - ax * dy) / det, t = (ex * ay - ey * ax) / det;
                        if (u >= -1e-9 && u <= 1 + 1e-9 && t > r[s]) r[s] = t;
                    }
                }
                rings.Add((z, c, r));
            }
            if (rings.Count < 2) throw new MeshOpException("That can't be cut into rings.");
            // Only the rings a straight line between their neighbours would miss.
            double Off(int a, int m, int b)
            {
                double t = (rings[m].z - rings[a].z) / (rings[b].z - rings[a].z), most = System.Math.Max(System.Math.Abs(rings[a].c.X + (rings[b].c.X - rings[a].c.X) * t - rings[m].c.X), System.Math.Abs(rings[a].c.Y + (rings[b].c.Y - rings[a].c.Y) * t - rings[m].c.Y));
                for (int s = 0; s < Sides; s++) most = System.Math.Max(most, System.Math.Abs(rings[a].r[s] + (rings[b].r[s] - rings[a].r[s]) * t - rings[m].r[s]));
                return most;
            }
            var keep = new SortedSet<int> { 0, rings.Count - 1 };
            while (keep.Count < 24)
            {
                int add = -1; double most = 0.004 * length; var list = keep.ToList();
                for (int i = 0; i + 1 < list.Count; i++) for (int m = list[i] + 1; m < list[i + 1]; m++) { double o = Off(list[i], m, list[i + 1]); if (o > most) { most = o; add = m; } }
                if (add < 0) break;
                keep.Add(add);
            }
            double R(double v) => System.Math.Round(v, 4);
            double midX = rings.Average(x => x.c.X), midZ = (lo + hi) / 2; if (System.Math.Abs(midX) < 0.02) midX = 0;
            bool mirror = shapes.All(s => s.Mirror) && midX != 0;
            var f = new FuselageSpec { Id = NewId("fus"), Name = shapes[0].Name, Kind = FuselageSpec.LoftKind, Position = new[] { R(midX), 0, R(midZ) }, Sides = Sides, Mirror = mirror };
            foreach (int k in keep.Reverse())
            {
                var (z, c, q) = rings[k];
                f.Rings.Add(new FuselageRing
                {
                    Z = R(z - midZ), Y = R(c.Y), Roundness = 1, Width = R(2 * q.Max()), Height = R(2 * q.Max()),
                    Points = Enumerable.Range(0, Sides).Select(s => { double turn = 2 * System.Math.PI * s / Sides; return new[] { R(q[s] * System.Math.Sin(turn) + c.X - midX), R(q[s] * System.Math.Cos(turn)), 0.0 }; }).ToList(),
                });
                var pts = f.Rings[f.Rings.Count - 1].Points!; f.Rings[f.Rings.Count - 1].Width = R(pts.Max(p => p[0]) - pts.Min(p => p[0])); f.Rings[f.Rings.Count - 1].Height = R(pts.Max(p => p[1]) - pts.Min(p => p[1]));
            }
            f.MaterialId = shapes[0].MaterialId;
            var made = new Result { Select = "fuselage:" + f.Id, Message = $"\"{f.Name}\" is a body of {f.Rings.Count} rings now. Press Tab to pull them into shape." };
            made.Fuselages.Add(f); made.Remove.AddRange(shapes.Select(s => s.Id));
            made.Notes.Add("The rings follow its outside. Intakes, windows and pictures of the model aren't in them; Undo brings the model back.");
            return made;
        }

        // ---------------------------------------------------------------- the model's triangles

        /// <summary>The corners of the shapes' triangles as the plane has them, mirrored copies too, three in a row.</summary>
        private static List<Vec3> Triangles(IEnumerable<ShapeSpec> shapes)
        {
            var made = new List<Vec3>();
            foreach (var s in shapes)
            {
                var m = ShapeMesh.ToMeshData(s);
                foreach (int i in m.Triangles) made.Add(new Vec3(m.Vertices[i * 3], m.Vertices[i * 3 + 1], m.Vertices[i * 3 + 2]));
                if (!s.Mirror || FuselageLoft.IsSelfMirrored(m)) continue;
                for (int i = 0; i + 2 < m.Triangles.Length; i += 3)
                    foreach (int c in new[] { 0, 2, 1 }) { int k = m.Triangles[i + c]; made.Add(new Vec3(-m.Vertices[k * 3], m.Vertices[k * 3 + 1], m.Vertices[k * 3 + 2])); }
            }
            if (made.Count == 0) throw new MeshOpException("That part has no faces.");
            return made;
        }

        /// <summary>
        /// The right half of a part that is on both sides (cut at the centre line), or all of a part on one side, brought to the right.
        /// A part on the centre line (a fin, a nose leg) is one part, not two halves.
        /// </summary>
        private static List<Vec3> OneSide(List<Vec3> tris, out bool both, bool fin = false)
        {
            double lo = tris.Min(p => p.X), hi = tris.Max(p => p.X), size = hi - lo, high = tris.Max(p => p.Y) - tris.Min(p => p.Y);
            both = lo < -ModelCut.BothSides && hi > ModelCut.BothSides && System.Math.Abs(lo + hi) < 0.15 * size;
            if (both)
            {
                // Is there anything between its two halves' middles? A fin or a nose leg is all near the centre line.
                double area = 0, off = 0;
                for (int i = 0; i + 2 < tris.Count; i += 3) { double a = Vec3.Cross(tris[i + 1] - tris[i], tris[i + 2] - tris[i]).Length; area += a; off += a * System.Math.Abs((tris[i].X + tris[i + 1].X + tris[i + 2].X) / 3); }
                if (area > 0 && off / area < 0.12 * high && (fin || size < 0.6 * high)) both = false;
            }
            if (!both) return lo + hi < -1e-6 && hi < ModelCut.BothSides ? tris.Select(p => new Vec3(-p.X, p.Y, p.Z)).ToList() : tris;
            var right = new List<Vec3>(); var poly = new List<Vec3>(4);
            for (int i = 0; i + 2 < tris.Count; i += 3)
            {
                poly.Clear();
                for (int e = 0; e < 3; e++)
                {
                    Vec3 a = tris[i + e], b = tris[i + (e + 1) % 3];
                    if (a.X >= 0) poly.Add(a);
                    if ((a.X >= 0) != (b.X >= 0)) poly.Add(Vec3.Lerp(a, b, a.X / (a.X - b.X)));
                }
                for (int k = 1; k + 1 < poly.Count; k++) { right.Add(poly[0]); right.Add(poly[k]); right.Add(poly[k + 1]); }
            }
            return right;
        }

        /// <summary>The same parts on the plane's other side, when the model has them as parts of their own.</summary>
        private static List<ShapeSpec> Twins(PlaneSpec spec, List<ShapeSpec> shapes)
        {
            var made = new List<ShapeSpec>(); var box = new Dictionary<ShapeSpec, (Vec3 lo, Vec3 hi)>();
            (Vec3 lo, Vec3 hi) Box(ShapeSpec s)
            {
                if (box.TryGetValue(s, out var b)) return b;
                var m = ShapeMesh.ToMeshData(s); var lo = new Vec3(1e9, 1e9, 1e9); var hi = new Vec3(-1e9, -1e9, -1e9);
                for (int i = 0; i + 2 < m.Vertices.Length; i += 3) { var p = new Vec3(m.Vertices[i], m.Vertices[i + 1], m.Vertices[i + 2]); lo = Vec3.Min(lo, p); hi = Vec3.Max(hi, p); }
                return box[s] = (lo, hi);
            }
            foreach (var s in shapes)
            {
                if (s.Mirror) continue;
                var (lo, hi) = Box(s); double near = 0.02 + TwinWithin * (hi - lo).Length;
                if (lo.X < 0 && hi.X > 0 && System.Math.Abs(lo.X + hi.X) < near) continue;
                var twin = spec.Shapes!.FirstOrDefault(o => o != null && !o.Mirror && !shapes.Contains(o) && !made.Contains(o) && o.Covers == null && Close(Box(o)));
                if (twin != null) made.Add(twin);
                bool Close((Vec3 lo, Vec3 hi) b) => (new Vec3(-b.hi.X, b.lo.Y, b.lo.Z) - lo).Length < near && (new Vec3(-b.lo.X, b.hi.Y, b.hi.Z) - hi).Length < near;
            }
            return made;
        }

        private static WingSpec Copy(WingSpec w) => Newtonsoft.Json.JsonConvert.DeserializeObject<WingSpec>(Newtonsoft.Json.JsonConvert.SerializeObject(w))!;
        private static string NewId(string kind) => kind + "-" + Guid.NewGuid().ToString("N").Substring(0, 6);
    }
}
