using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;
using OpenPlane.Core.Physics;
using OpenPlane.Core.Preview;
using OpenPlane.Core.Skin;

namespace OpenPlane.Core.Builder.Models
{
    /// <summary>
    /// A plane as a model for other programs: every part a node with its name, everything that moves a node at its hinge whose own X axis
    /// is the hinge, a clip for each movement, and the paint as ordinary pictures. Nose +Z, up +Y, right wing -X (glTF's own rule).
    /// The game's own parts (its cockpit, landing gear legs and weapons) are not in it.
    /// </summary>
    public sealed class PlaneModel
    {
        public ModelScene Scene { get; } = new ModelScene();
        public List<string> Notes { get; } = new List<string>();
        public static JObject Mark => new JObject { ["openplane"] = new JObject { ["version"] = 1, ["forward"] = "+z" } };

        private readonly AircraftDesign _d; private readonly IList<MeshData> _meshes; private readonly IDictionary<string, byte[]> _images;
        private readonly Dictionary<(string, bool), int> _looks = new Dictionary<(string, bool), int>(); private readonly Dictionary<MaterialDef, string> _keys = new Dictionary<MaterialDef, string>(); private readonly Dictionary<string, int> _pictures = new Dictionary<string, int>();
        private readonly Dictionary<string, List<(int node, Move move)>> _clips = new Dictionary<string, List<(int, Move)>>();
        private readonly List<(Vec3 at, Quat turn)> _rest = new List<(Vec3, Quat)>(); private readonly HashSet<string> _names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private byte[]? _sheet; private int _sheetW, _sheetH; private bool _twice;

        /// <summary>One movement of a node: how far it is (degrees, or metres for a slide) at moments of its clip.</summary>
        private sealed class Move { public bool Slide; public double Seconds; public List<(double at, double amount)> Keys = new List<(double, double)>(); }

        private PlaneModel(AircraftDesign d, IList<MeshData> meshes, IDictionary<string, byte[]>? images) { _d = d; _meshes = meshes; _images = images ?? new Dictionary<string, byte[]>(); }

        public static PlaneModel Of(AircraftDesign d, IList<MeshData> meshes, IDictionary<string, byte[]>? images = null)
        {
            var m = new PlaneModel(d, meshes, images);
            m.Build();
            return m;
        }

        /// <summary>
        /// The same model with about this share of each part's triangles, for seeing it from farther away; parts smaller than
        /// <paramref name="leaveOutM"/> across are left out (their names stay).
        /// </summary>
        public ModelScene Lighter(double keep, double leaveOutM = 0)
        {
            var s = new ModelScene();
            foreach (var n in Scene.Nodes) s.Nodes.Add(new ModelNode { Name = n.Name, Parent = n.Parent, Local = n.Local, Extras = (JObject?)n.Extras?.DeepClone(), Mesh = n.Mesh == null || Across(n.Mesh) < leaveOutM ? null : Lighter(n.Mesh, keep) });
            s.Materials.AddRange(Scene.Materials); s.Images.AddRange(Scene.Images); s.Clips.AddRange(Scene.Clips);
            return s;
        }

        private static double Across(ModelMesh m) { if (m.Points.Count == 0) return 0; Vec3 a = m.Points[0], b = a; foreach (var p in m.Points) { a = Vec3.Min(a, p); b = Vec3.Max(b, p); } return (b - a).Length; }

        public static int Triangles(ModelScene s) => s.Nodes.Where(n => n.Mesh != null).Sum(n => n.Mesh!.Faces.Sum(f => f.Length - 2));

        /// <summary>Who built the Flyout craft a converted plane came from.</summary>
        public static string? CraftBy(AircraftDesign d) => string.Equals(d.Origin?.Source, "flyout", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(d.Origin!.Builder) ? d.Origin.Builder : null;

        /// <summary>A point or direction of the plane in the file.</summary>
        internal static Vec3 Out(Vec3 p) => new Vec3(-p.X, p.Y, p.Z);

        // ---------------------------------------------------------------- the parts

        private void Build()
        {
            if (_d.PaintSheet is string sheet && _images.TryGetValue(sheet, out var png)) _sheet = Png.Decode(png, 4096, out _sheetW, out _sheetH);
            var about = new JObject { ["name"] = _d.Name, ["author"] = _d.Author }; if (CraftBy(_d) is string by) about["from_flyout_craft_by"] = by;
            int root = Node(string.IsNullOrWhiteSpace(_d.Name) ? "Plane" : _d.Name, -1, Vec3.Zero, Quat.Identity, about);
            var nodeOf = new Dictionary<int, int>();
            var order = Enumerable.Range(0, _meshes.Count).ToList();
            // Bodies, interiors and landing gear legs that are models; what hangs on another part comes after it.
            int Body(int i, int depth)
            {
                if (nodeOf.TryGetValue(i, out int had)) return had;
                var m = _meshes[i]; var motion = MotionDef.Of(m.Motion); int parent = root;
                if (motion?.ParentMesh is int on && on >= 0 && on < _meshes.Count && on != i && depth < 16 && _meshes[on].Covers?.Wing == null) parent = Body(on, depth + 1);
                int node = nodeOf[i] = Moving(Name(m.Name, "Body"), parent, motion, m.Role == MeshData.Interior ? "interior" : m.Covers?.Gear != null ? "gear" : "body");
                Fill(node, m);
                return node;
            }
            foreach (int i in order.Where(i => _meshes[i].Covers?.Wing == null)) Body(i, 0);
            Wings(root);
            Engines(root); Legs(root); Rotors(root); Stickers(root);
            foreach (var c in _clips.OrderBy(c => c.Key)) Scene.Clips.Add(Clip(c.Key, c.Value));
            if (_twice) Notes.Add("Parts with pictures of their own keep those; paint brushed over them stays behind.");
        }

        private int Moving(string name, int parent, MotionDef? motion, string part)
        {
            var extras = new JObject { ["part"] = part };
            if (motion == null || motion.Driver == MotionDef.None) return Node(name, parent, Vec3.Zero, Quat.Identity, extras);
            var axis = Vec3.FromArray(motion.Axis).Normalized;
            extras["driver"] = motion.Driver;
            int node = Node(name, parent, Out(Vec3.FromArray(motion.Pivot)), Along(motion.Slide ? Out(axis) : Spin(axis)), extras);
            bool stick = MotionDef.IsStick(motion.Driver), spin = motion.Driver == MotionDef.Spin; double full = spin ? 360 : motion.Amount;
            var move = new Move { Slide = motion.Slide, Seconds = stick ? 4 : System.Math.Max(0.5, motion.Seconds) };
            if (stick) move.Keys.AddRange(new[] { (0, 0), (0.25, full), (0.75, -full), (1, 0.0) });
            else
                foreach (double v in new[] { 0, motion.From, motion.To, 1 }.Where(v => v >= 0 && v <= 1).Distinct().OrderBy(v => v))
                {
                    double share = motion.Share(v); if (motion.Reverse) share = 1 - share;
                    // The landing gear's clip folds it away: from out to in.
                    move.Keys.Add((motion.Driver == MotionDef.Gear ? 1 - v : v, full * share));
                }
            move.Keys = move.Keys.OrderBy(k => k.at).ToList();
            Add(ClipName(motion.Driver), node, move);
            return node;
        }

        private static string ClipName(string driver) => driver switch
        {
            MotionDef.Gear => "Gear up", MotionDef.Airbrake => "Airbrake", MotionDef.Canopy => "Canopy", MotionDef.Bay => "Bay doors", MotionDef.Throttle => "Throttle", MotionDef.Speed => "Speed",
            MotionDef.Pitch => "Pitch", MotionDef.Roll => "Roll", MotionDef.Yaw => "Yaw", MotionDef.Spin => "Spin", MotionDef.Tilt => "Tilt", _ => driver,
        };

        private void Wings(int root)
        {
            var shapes = WingShape.Of(_d); var worn = CoverDef.Worn(_meshes);
            var looks = _meshes.Where(m => m.Covers?.Wing != null).ToLookup(m => (m.Covers!.Wing!.Value, m.Covers.Surface ?? -1));
            var up = WingFold.Beyond(_d.Wings);
            for (int i = 0; i < _d.Wings.Count; i++)
            {
                var w = _d.Wings[i]; var extras = new JObject { ["part"] = "wing" }; int panel; string name = Name(w.Name, "Wing");
                if (w.Inputs is { Count: > 0 })
                {
                    Vec3 a = Vec3.Lerp(V(w.RootLeading), V(w.RootTrailing), 0.25), b = Vec3.Lerp(V(w.TipLeading), V(w.TipTrailing), 0.25);
                    panel = Hinged(name, root, a, b, (V(w.RootLeading) + V(w.RootTrailing) + V(w.TipLeading) + V(w.TipTrailing)) / 4, w.Inputs, w.MinDeg, w.MaxDeg, extras);
                }
                else if (w.Swing != null)
                {
                    panel = Node(name, root, Out(V(w.Swing.Pivot)), Along(Spin(Vec3.Up)), extras);
                    Add("Wing sweep", panel, To(w.Swing.SweptDeg * (w.Swing.Pivot[0] >= 0 ? 1 : -1), 3));
                }
                else if (up.TryGetValue(i, out int on))
                {
                    var (at, axis) = WingFold.Hinge(_d.Wings[on]); double fold = _d.Wings[on].FoldDeg!.Value;
                    panel = Node(name, root, Out(at), Along(Spin(axis.Normalized)), extras);
                    Add("Wing fold", panel, To(fold, 4));
                }
                else panel = Node(name, root, Vec3.Zero, Quat.Identity, extras);
                foreach (var m in looks[(i, -1)]) Fill(panel, m);
                if (!worn.Contains((i, -1))) Fill(panel, shapes[i].Panel(), DesignMaterials.At(_d, w.Material), w.Paint);
                for (int si = 0; si < w.Surfaces.Count; si++)
                {
                    var s = w.Surfaces[si]; bool moves = !(w.Inputs is { Count: > 0 }) && ModelCut.Moves(s); int node = panel;
                    if (moves)
                    {
                        bool lead = s.Edge == "leading"; Vec3 a = V(lead ? s.RootTrailing : s.RootLeading), b = V(lead ? s.TipTrailing : s.TipLeading);
                        node = Hinged(Name($"{w.Name} {s.Role}", "Surface"), panel, a, b, (V(s.RootLeading) + V(s.RootTrailing) + V(s.TipLeading) + V(s.TipTrailing)) / 4, s.Inputs, s.MinDeg, s.MaxDeg, new JObject { ["part"] = s.Role });
                    }
                    foreach (var m in looks[(i, si)]) Fill(node, m);
                    if (!CoverDef.Wears(worn, w, i, si)) Fill(node, shapes[i].Surface(s, moves), DesignMaterials.At(_d, s.Material ?? w.Material), s.Paint);
                }
            }
        }

        private int Hinged(string name, int parent, Vec3 a, Vec3 b, Vec3 mid, List<InputLink> inputs, double min, double max, JObject extras)
        {
            var axis = (b - a).Normalized; double most = System.Math.Max(System.Math.Abs(min), System.Math.Abs(max));
            extras["hinge"] = new JObject { ["min_deg"] = min, ["max_deg"] = max };
            int node = Node(name, parent, Out(a), Along(Spin(axis)), extras);
            foreach (var i in inputs)
            {
                double amount = Helps(axis, a, mid, i.Axis) * System.Math.Min(System.Math.Abs(i.Gain), most > 0 ? most : 90);
                if (i.Axis == "roll" || i.Axis == "pitch" || i.Axis == "yaw") Add(ClipName(i.Axis), node, new Move { Seconds = 4, Keys = { (0, 0), (0.25, amount), (0.75, -amount), (1, 0) } });
                else if (i.Axis == "flaps" || i.Axis == "brake") Add(i.Axis == "flaps" ? "Flaps" : "Airbrake", node, To(amount, i.Axis == "flaps" ? 3 : 1));
            }
            return node;
        }

        /// <summary>
        /// Which way about its hinge a control surface goes (1 or -1) for stick right, stick back, right pedal, flaps down or airbrake out:
        /// the way that helps, as the builder's own sliders have it (motion.js, deflection).
        /// </summary>
        public static int Helps(Vec3 axis, Vec3 hinge, Vec3 mid, string input)
        {
            var goes = Quat.AngleAxis(1, axis) * (mid - hinge) - (mid - hinge); var push = goes * -1;
            double helps = input switch
            {
                "roll" => mid.Y * push.X - mid.X * push.Y, "pitch" => mid.Z * push.Y, "yaw" => mid.Z * push.X, "flaps" => -goes.Y, _ => goes.Y != 0 ? goes.Y : System.Math.Abs(goes.X),
            };
            return helps < 0 ? -1 : 1;
        }

        private static Move To(double amount, double seconds) => new Move { Seconds = seconds, Keys = { (0, 0), (1, amount) } };

        private void Engines(int root)
        {
            if (string.Equals(_d.Origin?.Source, "flyout", StringComparison.OrdinalIgnoreCase)) return;   // (converted planes have theirs as shapes)
            var made = EngineMesh.Materials();
            for (int i = 0; i < _d.Engines.Count; i++)
            {
                var e = _d.Engines[i]; if (e.Position == null || e.Position.Length < 3) continue;
                var at = V(e.Position); var z = e.ThrustDirection is { Length: >= 3 } ? V(e.ThrustDirection).Normalized : Vec3.Forward; if (z.LengthSquared < 0.5) z = Vec3.Forward;
                var x = Vec3.Cross(System.Math.Abs(z.Y) > 0.9 ? Vec3.Forward : Vec3.Up, z).Normalized; var y = Vec3.Cross(z, x);
                Vec3 Place(Vec3 p) => at + x * p.X + y * p.Y + z * p.Z;
                bool prop = EngineMesh.IsProp(e); string label = prop ? "Propeller engine" : "Engine";
                if (EngineMesh.Body(e) is MeshData body) Fill(Node(Name(label, label), root, Vec3.Zero, Quat.Identity, new JObject { ["part"] = "engine" }), body, Place, slot => made[slot]);
                int turns = -1;
                foreach (var part in new[] { EngineMesh.Spinner(e), EngineMesh.Turning(e) })
                {
                    if (part == null) continue;
                    if (turns < 0)
                    {
                        turns = Node(Name(prop ? "Propeller" : "Fan", "Fan"), root, Out(at), Along(Spin(z)), new JObject { ["part"] = prop ? "propeller" : "fan" });
                        Add("Spin", turns, To(360, 1));
                    }
                    Fill(turns, part, Place, slot => made[slot]);
                }
            }
        }

        /// <summary>Plain legs where the plane has no model for one: a strut and a wheel, as the builder draws them.</summary>
        private void Legs(int root)
        {
            var strut = new MaterialDef { Name = "Strut", Color = new[] { 0.75, 0.77, 0.79, 1 }, Metallic = 0.6, Smoothness = 0.5 }; var tyre = new MaterialDef { Name = "Tyre", Color = new[] { 0.09, 0.09, 0.09, 1 }, Smoothness = 0.15 };
            var has = new HashSet<int>(_meshes.Where(m => m.Covers?.Gear != null).Select(m => m.Covers!.Gear!.Value)); bool any = false;
            for (int i = 0; i < _d.Gear.Count; i++)
            {
                var g = _d.Gear[i]; if (has.Contains(i) || g.Skid || g.WheelRadius <= 0) continue;
                var top = V(g.Position); var hub = top - Vec3.Up * g.StrutLength; any = true;
                Vec3? folds = g.Retractable ? Folds(top, g.StrutLength) : (Vec3?)null;
                int node = Node(Name("Landing gear leg", "Leg"), root, Out(folds is Vec3 way ? Hinge(top, hub, g.WheelRadius, way) : top), folds is Vec3 axis ? Along(Spin(axis)) : Quat.Identity, new JObject { ["part"] = "gear" });
                // (folded before the doors have shut behind it)
                if (folds != null) Add(ClipName(MotionDef.Gear), node, new Move { Seconds = 4, Keys = { (0, 0), (0.7, 90), (1, 90) } });
                Tube(node, top, hub, System.Math.Max(0.03, g.WheelRadius * 0.16), strut); Wheels(node, hub, g, strut, tyre);
            }
            if (any) Notes.Add("The landing gear legs are plain ones: the detailed legs belong to the game.");
        }

        /// <summary>A plain leg's wheels: one, a pair, or pairs on a beam.</summary>
        private void Wheels(int node, Vec3 hub, GearDef g, MaterialDef strut, MaterialDef tyre)
        {
            if (g.Wheels < 2) { Tube(node, hub - Vec3.Right * g.WheelRadius * 0.28, hub + Vec3.Right * g.WheelRadius * 0.28, g.WheelRadius, tyre); return; }
            var (side, axles, width) = GearDef.WheelPlaces(g.Wheels, g.WheelRadius); var ahead = new Vec3(0, 0, 1); double rod = g.WheelRadius * 0.12;
            if (axles.Length > 1) Tube(node, hub + ahead * axles[0], hub + ahead * axles[axles.Length - 1], rod, strut);
            foreach (double z in axles)
            {
                var at = hub + ahead * z; Tube(node, at - Vec3.Right * side, at + Vec3.Right * side, rod, strut);
                foreach (int s in new[] { -1, 1 }) Tube(node, at + Vec3.Right * (s * side - width / 2), at + Vec3.Right * (s * side + width / 2), g.WheelRadius, tyre);
            }
        }

        /// <summary>The axis a plain leg folds about: forward, back or inward, wherever its wheel ends up deepest inside the body.</summary>
        /// <summary>Where a leg turns so that the wheel ends up behind the skin: a hinge beside its top lifts it while it folds, as a real one's links do.</summary>
        private Vec3 Hinge(Vec3 top, Vec3 hub, double radius, Vec3 axis)
        {
            var turn = Quat.AngleAxis(90, axis); var wheel = top + turn * (hub - top);
            bool flat = System.Math.Abs(axis.Z) > 0.7; double half = radius * 0.28; double lift = 0, room = double.PositiveInfinity;
            foreach (double a in new[] { -0.95, -0.6, 0, 0.6, 0.95 })
                foreach (double b in new[] { -0.95, 0, 0.95 })
                {
                    double x = wheel.X + (flat ? a * radius : b * half), z = wheel.Z + (flat ? b * radius : a * radius), down = flat ? half : radius * System.Math.Sqrt(1 - a * a);
                    var (low, high) = Skin(x, z); if (low > high) continue;
                    lift = System.Math.Max(lift, low + 0.02 - (wheel.Y - down)); room = System.Math.Min(room, high - 0.02 - (wheel.Y + down));
                }
            if (lift > room) lift = (lift + room) / 2;
            lift = System.Math.Max(0, System.Math.Min(lift, radius * 1.5)); var up = Vec3.Up * lift;
            return top + (up + turn * up) * 0.5;
        }

        /// <summary>The lowest and the highest skin above one spot of the ground, doors shut; low over high when there's none.</summary>
        private (double low, double high) Skin(double x, double z)
        {
            _skin ??= _meshes.Where(m => m.Covers?.Gear == null && m.Role != MeshData.Interior && m.Vertices != null && m.Triangles != null).Select(m => ((IReadOnlyList<float>)m.Vertices, (IReadOnlyList<int>)m.Triangles))
                .Concat(WingShape.Of(_d).Select(w => w.Panel()).Select(m => ((IReadOnlyList<float>)m.Positions, (IReadOnlyList<int>)m.Triangles))).ToList();
            double low = double.PositiveInfinity, high = double.NegativeInfinity;
            foreach (var (v, t) in _skin)
            {
                for (int i = 0; i + 2 < t.Count; i += 3)
                {
                    int a = t[i] * 3, b = t[i + 1] * 3, c = t[i + 2] * 3;
                    if (v[a] < x && v[b] < x && v[c] < x || v[a] > x && v[b] > x && v[c] > x || v[a + 2] < z && v[b + 2] < z && v[c + 2] < z || v[a + 2] > z && v[b + 2] > z && v[c + 2] > z) continue;
                    double d = (v[b + 2] - v[c + 2]) * (v[a] - v[c]) + (v[c] - v[b]) * (v[a + 2] - v[c + 2]); if (System.Math.Abs(d) < 1e-9) continue;
                    double p = ((v[b + 2] - v[c + 2]) * (x - v[c]) + (v[c] - v[b]) * (z - v[c + 2])) / d, q = ((v[c + 2] - v[a + 2]) * (x - v[c]) + (v[a] - v[c]) * (z - v[c + 2])) / d;
                    if (p < 0 || q < 0 || p + q > 1) continue;
                    double y = p * v[a + 1] + q * v[b + 1] + (1 - p - q) * v[c + 1]; low = System.Math.Min(low, y); high = System.Math.Max(high, y);
                }
            }
            return (low, high);
        }
        private List<(IReadOnlyList<float>, IReadOnlyList<int>)>? _skin;

        private Vec3 Folds(Vec3 top, double length)
        {
            var ways = new List<Vec3> { Vec3.Right * -1, Vec3.Right }; if (System.Math.Abs(top.X) > 0.2) ways.Add(Vec3.Forward * (top.X > 0 ? -1 : 1));
            double Deep(Vec3 axis)
            {
                var hub = top + Quat.AngleAxis(90, axis) * (Vec3.Up * -length); var s = BodySection.At(_meshes, hub.Z);
                return System.Math.Min(System.Math.Min(hub.X - s.MinX, s.MaxX - hub.X), System.Math.Min(hub.Y - s.MinY, s.MaxY - hub.Y));
            }
            return ways.OrderByDescending(w => { double d = Deep(w); return double.IsNaN(d) || double.IsInfinity(d) ? -1000 : System.Math.Min(d, 0.5); }).First();
        }

        private void Tube(int node, Vec3 a, Vec3 b, double r, MaterialDef look)
        {
            const int N = 20; var z = (b - a).Normalized; var x = Vec3.Cross(System.Math.Abs(z.Y) > 0.9 ? Vec3.Forward : Vec3.Up, z).Normalized; var y = Vec3.Cross(z, x); var m = new MeshData { Name = "" };
            m.Vertices = new[] { a, b }.SelectMany(c => Enumerable.Range(0, N).Select(i => c + (x * System.Math.Cos(2 * System.Math.PI * i / N) + y * System.Math.Sin(2 * System.Math.PI * i / N)) * r)).SelectMany(p => new[] { (float)p.X, (float)p.Y, (float)p.Z }).ToArray();
            var t = new List<int>();
            for (int i = 0; i < N; i++) { int j = (i + 1) % N; t.AddRange(new[] { i, j, N + j, i, N + j, N + i }); if (i > 1) { t.AddRange(new[] { 0, i, i - 1, N, N + i - 1, N + i }); } }
            m.Triangles = t.ToArray();
            Fill(node, m, p => p, _ => look);
        }

        private void Rotors(int root)
        {
            foreach (var (r, still, head, blades) in RotorMesh.Of(_d, _meshes))
            {
                var at = V(r.Position); var (x, y, z) = RotorMesh.Frame(r); var made = RotorMesh.Materials(r, DesignMaterials.PaintOf(_d));
                Vec3 Place(Vec3 p) => at + x * p.X + y * p.Y + z * p.Z;
                string label = r.Title ?? "Rotor";
                if (still != null) Fill(Node(Name(label + " mast", "Rotor mast"), root, Vec3.Zero, Quat.Identity, new JObject { ["part"] = "rotor-mast" }), still, Place, slot => made[slot]);
                int node = Node(Name(label, "Rotor"), root, Out(at), Along(Spin(z)), new JObject { ["part"] = "rotor" });
                Add("Spin", node, To(r.Direction == "cw" ? 360 : -360, 1));
                foreach (var part in new[] { head, blades }) if (part != null) Fill(node, part, Place, slot => made[slot]);
            }
        }

        private void Stickers(int root)
        {
            if (_d.Decals == null || _d.Decals.Count == 0) return;
            var skin = Decals.Skin(_meshes, _d.Wings).ToList();
            foreach (var s in _d.Decals)
            {
                if (Picture(s.Image) is not int picture) continue;
                var cut = Decals.Project(s, skin); if (cut.TriangleCount == 0) continue;
                Scene.Materials.Add(new ModelMaterial { Name = s.Name, Color = new[] { 1, 1, 1, s.Opacity }, Roughness = 0.6, SeeThrough = true, ColorImage = picture });
                int look = Scene.Materials.Count - 1, node = Node(Name(s.Name, "Sticker"), root, Vec3.Zero, Quat.Identity, new JObject { ["part"] = "sticker" });
                var m = Scene.Nodes[node].Mesh = new ModelMesh { FaceUvs = new List<double[][]?>() };
                for (int i = 0; i < cut.Vertices.Length; i += 3) m.Points.Add(Out(new Vec3(cut.Vertices[i], cut.Vertices[i + 1], cut.Vertices[i + 2])));
                for (int i = 0; i + 2 < cut.Triangles.Length; i += 3) { int a = cut.Triangles[i], b = cut.Triangles[i + 2], c = cut.Triangles[i + 1]; m.AddFace(new[] { a, b, c }, new[] { a, b, c }.Select(k => new double[] { cut.Uvs[k * 2], cut.Uvs[k * 2 + 1] }).ToArray(), look); }
            }
        }

        // ---------------------------------------------------------------- nodes, clips

        private static Vec3 V(double[] p) => Vec3.FromArray(p);
        /// <summary>A turn about this axis of the plane, seen in the file: the mirror turns it round.</summary>
        private static Vec3 Spin(Vec3 axis) => new Vec3(axis.X, -axis.Y, -axis.Z);
        /// <summary>The way a node lies whose own X axis goes along this direction.</summary>
        private static Quat Along(Vec3 x)
        {
            if (x.LengthSquared < 0.5) return Quat.Identity;
            var z = Vec3.Cross(x, System.Math.Abs(x.Y) > 0.9 ? Vec3.Forward : Vec3.Up).Normalized;
            return GltfWriter.Turn(x, Vec3.Cross(z, x), z);
        }
        private static Quat Back(Quat q) => new Quat(-q.X, -q.Y, -q.Z, q.W);

        private string Name(string? wanted, string otherwise)
        {
            string name = string.IsNullOrWhiteSpace(wanted) ? otherwise : wanted!.Trim(); string made = name;
            for (int n = 2; !_names.Add(made); n++) made = $"{name} {n}";
            return made;
        }

        private int Node(string name, int parent, Vec3 at, Quat turn, JObject extras)
        {
            var (t, r) = parent < 0 ? (at, turn) : (Back(_rest[parent].turn) * (at - _rest[parent].at), Back(_rest[parent].turn) * turn);
            Scene.Nodes.Add(new ModelNode { Name = name, Parent = parent, Local = Mat4.Trs(t.ToArray(), r.ToArray(), new[] { 1.0, 1, 1 }), Extras = new JObject { ["openplane"] = extras } });
            _rest.Add((at, turn)); _names.Add(name);
            return Scene.Nodes.Count - 1;
        }

        private void Add(string clip, int node, Move move) { if (!_clips.TryGetValue(clip, out var l)) _clips[clip] = l = new List<(int, Move)>(); l.Add((node, move)); }

        private ModelClip Clip(string name, List<(int node, Move move)> moves)
        {
            var clip = new ModelClip { Name = name }; double seconds = moves.Max(m => m.move.Seconds);
            foreach (var part in moves.GroupBy(m => m.node))
            {
                var move = part.First().move; var (t, r) = GltfWriter.Rigid(Scene.Nodes[part.Key].Local); var keys = new List<(double at, double amount)>();
                foreach (var k in move.Keys)
                {
                    // No more than a quarter turn between two keys, or a program may take the short way round.
                    if (keys.Count > 0 && !move.Slide) { var (at, amount) = keys[keys.Count - 1]; int cuts = (int)System.Math.Ceiling(System.Math.Abs(k.amount - amount) / 90 - 1e-9); for (int i = 1; i < cuts; i++) keys.Add((at + (k.at - at) * i / cuts, amount + (k.amount - amount) * i / cuts)); }
                    keys.Add(k);
                }
                clip.Tracks.Add(new ModelTrack
                {
                    Node = part.Key, Path = move.Slide ? "translation" : "rotation", Times = keys.Select(k => k.at * seconds).ToArray(),
                    Values = keys.Select(k => move.Slide ? (t + r * (Vec3.Right * k.amount)).ToArray() : (r * Quat.AngleAxis(k.amount, Vec3.Right)).ToArray()).ToArray(),
                });
            }
            return clip;
        }

        // ---------------------------------------------------------------- faces and paint

        private void Fill(int node, MeshData m)
        {
            var slots = new Dictionary<int, MaterialDef>();
            Fill(node, m, p => p, slot => slots.TryGetValue(slot, out var had) ? had : slots[slot] = DesignMaterials.ForSlot(_d, m, slot));
        }

        private void Fill(int node, MeshData m, Func<Vec3, Vec3> place, Func<int, MaterialDef> look)
        {
            int n = m.Vertices.Length / 3; var sheet = m.Uvs != null && m.Uvs.Length == n * 2 ? m.Uvs : null; var own = m.HasPictureUvs() ? m.PictureUvs : null; var add = Adder(node);
            Vec3 P(int i) => place(new Vec3(m.Vertices[i * 3], m.Vertices[i * 3 + 1], m.Vertices[i * 3 + 2]));
            double[] At(float[] of, int i) => new double[] { of[i * 2], of[i * 2 + 1] };
            for (int t = 0; t + 2 < m.Triangles.Length; t += 3)
            {
                int a = m.Triangles[t], b = m.Triangles[t + 1], c = m.Triangles[t + 2];
                add(P(a), P(b), P(c), look(m.TriangleMaterials != null && t / 3 < m.TriangleMaterials.Length ? m.TriangleMaterials[t / 3] : 0),
                    sheet == null ? null : new[] { At(sheet, a), At(sheet, b), At(sheet, c) }, own == null ? null : new[] { At(own, a), At(own, b), At(own, c) });
            }
        }

        private void Fill(int node, SkinMesh m, MaterialDef look, PaintPatch? patch)
        {
            var add = Adder(node);
            for (int t = 0; t + 2 < m.Triangles.Count; t += 3)
            {
                var c = new[] { m.Triangles[t], m.Triangles[t + 1], m.Triangles[t + 2] }; float side = m.Places[c[0] * 3 + 2]; bool top = side == SkinMesh.End ? patch?.Top != null : side > 0;
                var on = patch == null || side == 0 ? null : c.Select(k => patch.At(m.Places[k * 3], m.Places[k * 3 + 1], top)).ToArray();
                add(m.P(c[0]), m.P(c[1]), m.P(c[2]), look, on == null || on.Any(x => x == null) ? null : on.Select(x => new[] { x!.Value.u, x.Value.v }).ToArray(), null);
            }
        }

        private Action<Vec3, Vec3, Vec3, MaterialDef, double[][]?, double[][]?> Adder(int node)
        {
            var mesh = Scene.Nodes[node].Mesh ??= new ModelMesh { FaceUvs = new List<double[][]?>() }; var (at, turn) = _rest[node]; var back = Back(turn);
            var known = new Dictionary<(long, long, long), int>(); MaterialDef? last = null; bool pictures = false; int[] looks = { -1, -1 };
            int Point(Vec3 p)
            {
                var q = back * (Out(p) - at); var key = ((long)System.Math.Round(q.X * 5e4), (long)System.Math.Round(q.Y * 5e4), (long)System.Math.Round(q.Z * 5e4));
                if (!known.TryGetValue(key, out int i)) { known[key] = i = mesh.Points.Count; mesh.Points.Add(q); }
                return i;
            }
            return (a, b, c, look, sheet, own) =>
            {
                int i = Point(a), j = Point(b), k = Point(c); if (i == j || j == k || i == k) return;
                if (!ReferenceEquals(look, last)) { last = look; looks[0] = looks[1] = -1; pictures = look.Kind != MaterialDef.Glass && look.Pictures().Any(p => Picture(p) != null); }
                bool painted = _sheet != null && look.Kind == MaterialDef.Paint && sheet != null && sheet.All(u => u[0] >= 0 && u[1] >= 0) && OnSheet(sheet);
                if (painted && pictures) { painted = false; _twice = true; }
                var uv = painted ? sheet : !pictures ? null : own ?? Metres(a, b, c);
                mesh.AddFace(new[] { i, k, j }, uv == null ? null : new[] { uv[0], uv[2], uv[1] }, looks[painted ? 1 : 0] >= 0 ? looks[painted ? 1 : 0] : looks[painted ? 1 : 0] = Look(look, painted));
            };
        }

        /// <summary>Whether the paint sheet has any paint where a face lies on it (its corners, edges and middle are asked).</summary>
        private bool OnSheet(double[][] uv)
        {
            bool At(double u, double v)
            {
                int x = System.Math.Max(0, System.Math.Min(_sheetW - 1, (int)(u * _sheetW))), y = System.Math.Max(0, System.Math.Min(_sheetH - 1, (int)((1 - v) * _sheetH)));
                return _sheet![(y * _sheetW + x) * 4 + 3] > 0;
            }
            for (int i = 0; i <= 4; i++) for (int j = 0; i + j <= 4; j++)
            {
                double a = i / 4.0, b = j / 4.0, c = 1 - a - b;
                if (At(uv[0][0] * a + uv[1][0] * b + uv[2][0] * c, uv[0][1] * a + uv[1][1] * b + uv[2][1] * c)) return true;
            }
            return false;
        }

        /// <summary>Where a face lies on a repeating picture: along the plane and across the face, seen from the axis it faces most.</summary>
        private static double[][] Metres(Vec3 a, Vec3 b, Vec3 c)
        {
            var n = Vec3.Cross(b - a, c - a); double x = System.Math.Abs(n.X), y = System.Math.Abs(n.Y), z = System.Math.Abs(n.Z), k = 1 / MaterialDef.PictureM;
            return new[] { a, b, c }.Select(p => z > 2 * System.Math.Max(x, y) ? new[] { p.Y * k, p.X * k } : new[] { p.Z * k, (x > y ? p.Y : p.X) * k }).ToArray();
        }

        private int? Picture(string? name)
        {
            if (name == null) return null;
            if (_pictures.TryGetValue(name, out int had)) return had < 0 ? (int?)null : had;
            if (!_images.TryGetValue(name, out var bytes)) { _pictures[name] = -1; return null; }
            Scene.Images.Add(new ModelImage { Name = name.Split('/').Last(), Bytes = bytes }); return _pictures[name] = Scene.Images.Count - 1;
        }

        private int Look(MaterialDef m, bool painted)
        {
            // Paints by what they are: the plane's own paint is made anew each time it is asked for.
            if (!_keys.TryGetValue(m, out var key)) _keys[m] = key = OplanePackage.ToDenseJson(m);
            if (_looks.TryGetValue((key, painted), out int had)) return had;
            bool glass = m.Kind == MaterialDef.Glass, light = m.Kind == MaterialDef.Light; var c = m.Color;
            var made = new ModelMaterial
            {
                Name = (string.IsNullOrWhiteSpace(m.Name) ? "Paint" : m.Name) + (painted ? " (painted)" : ""), Color = new[] { c[0], c[1], c[2], glass ? System.Math.Max(0.15, System.Math.Min(0.75, c.Length > 3 ? c[3] : 0.4)) : 1 },
                Metallic = glass ? 0 : m.Metallic, Roughness = glass ? 0.05 : 1 - m.Smoothness, SeeThrough = glass,
            };
            if (light) made.Glow = new[] { c[0], c[1], c[2] };
            if (painted) { made.Color = new double[] { 1, 1, 1, 1 }; made.ColorImage = Painted(m); Relief(m, made); }
            else if (!glass)
            {
                made.ColorImage = Picture(m.Picture) ?? -1; made.NormalImage = Picture(m.NormalPicture) ?? -1; made.MetalRoughImage = Picture(m.MetalPicture) ?? -1; made.GlowImage = Picture(m.GlowPicture) ?? -1;
                if (made.GlowImage >= 0) made.Glow = new double[] { 1, 1, 1 };
            }
            Scene.Materials.Add(made); return _looks[(key, painted)] = Scene.Materials.Count - 1;
        }

        /// <summary>The paint's bumps and shine as the two pictures other programs know: a normal map, and roughness (green) with metal (blue).</summary>
        private void Relief(MaterialDef m, ModelMaterial made)
        {
            if (_d.PaintRelief == null || !_images.TryGetValue(_d.PaintRelief, out var png)) return;
            if (_bumps < 0)
            {
                _relief = Png.Decode(png, 4096, out _reliefW, out _reliefH); if (_relief == null) return;
                var px = new byte[_relief.Length];
                for (int i = 0; i < px.Length; i += 4)
                {
                    double x = (_relief[i] - 128) / 127.0, y = (_relief[i + 1] - 128) / 127.0;
                    px[i] = _relief[i]; px[i + 1] = _relief[i + 1]; px[i + 2] = (byte)(128 + 127 * System.Math.Sqrt(System.Math.Max(0, 1 - x * x - y * y))); px[i + 3] = 255;
                }
                Scene.Images.Add(new ModelImage { Name = "Paint bumps.png", Bytes = Png.Encode(_reliefW, _reliefH, px) }); _bumps = Scene.Images.Count - 1;
            }
            if (_relief == null) return;
            var shine = new byte[_relief.Length];
            var look = Enumerable.Range(0, 256).Select(b => OpenPlane.Core.Skin.PaintShine.At(b, m.Metallic, m.Smoothness)).ToArray();
            for (int i = 0; i < shine.Length; i += 4) { var (metal, smooth) = look[_relief[i + 2]]; shine[i] = 255; shine[i + 1] = (byte)(255 * (1 - smooth)); shine[i + 2] = (byte)(255 * metal); shine[i + 3] = 255; }
            Scene.Images.Add(new ModelImage { Name = (string.IsNullOrWhiteSpace(m.Name) ? "Paint" : m.Name) + " shine.png", Bytes = Png.Encode(_reliefW, _reliefH, shine) });
            made.NormalImage = _bumps; made.MetalRoughImage = Scene.Images.Count - 1; made.Metallic = 1; made.Roughness = 1;
        }

        private byte[]? _relief;
        private int _reliefW, _reliefH, _bumps = -1;

        /// <summary>The paint sheet laid over a paint's own colour, as one picture nothing shows through.</summary>
        private int Painted(MaterialDef m)
        {
            var px = _sheet!; string sheet = _d.PaintSheet!;
            bool full = true; for (int i = 3; i < px.Length && full; i += 4) full = px[i] == 255;
            if (full && Picture(sheet) is int same) return same;
            var into = new byte[px.Length]; double L(double v) => System.Math.Pow(v, 2.2); var under = m.Color.Take(3).Select(v => L(System.Math.Max(0, System.Math.Min(1, v)))).ToArray();
            var lin = Enumerable.Range(0, 256).Select(i => L(i / 255.0)).ToArray(); var back = Enumerable.Range(0, 4097).Select(i => (byte)System.Math.Round(255 * System.Math.Pow(i / 4096.0, 1 / 2.2))).ToArray();
            for (int i = 0; i < px.Length; i += 4)
            {
                double a = px[i + 3] / 255.0;
                for (int k = 0; k < 3; k++) into[i + k] = a >= 1 ? px[i + k] : back[(int)((under[k] * (1 - a) + lin[px[i + k]] * a) * 4096)];
                into[i + 3] = 255;
            }
            Scene.Images.Add(new ModelImage { Name = (string.IsNullOrWhiteSpace(m.Name) ? "Paint" : m.Name) + ".png", Bytes = Png.Encode(_sheetW, _sheetH, into) });
            return Scene.Images.Count - 1;
        }

        private static ModelMesh Lighter(ModelMesh m, double keep)
        {
            int target = System.Math.Max(90, (int)(m.Faces.Count * keep)); if (target >= m.Faces.Count) return m;
            var p = MeshSimplifier.Reduce(new PolyMesh { Vertices = m.Points, Faces = m.Faces, FaceMaterials = m.FaceMaterials, FaceUvs = m.FaceUvs?.Select(f => f?.SelectMany(x => x).ToArray()).ToList() }, target);
            var made = new ModelMesh { Points = p.Vertices, FaceUvs = new List<double[][]?>() };
            for (int f = 0; f < p.Faces.Count; f++) made.AddFace(p.Faces[f], p.FaceUvs?[f] is double[] uv ? Enumerable.Range(0, uv.Length / 2).Select(k => new[] { uv[k * 2], uv[k * 2 + 1] }).ToArray() : null, p.FaceMaterials != null ? p.FaceMaterials[f] : 0);
            return made;
        }
    }
}
