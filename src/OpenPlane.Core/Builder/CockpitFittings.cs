using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;

namespace OpenPlane.Core.Builder
{
    /// <summary>
    /// The modelled parts of a cockpit, placed from the pilot's eye (metres): panel and glare shield, screens' bezels with their
    /// keys, dial plates with screws, side consoles full of switches, seat, pedals. Parts of the same thing in the same material
    /// make one shape, so a whole cockpit is about a dozen items in the parts list.
    /// </summary>
    internal sealed class CockpitFittings
    {
        public const string Grey = "cockpit", Black = "ck-black", Fabric = "ck-fabric", Strap = "ck-strap", Yellow = "ck-yellow", Red = "ck-red", Metal = "ck-metal", White = "ck-white";

        private static readonly Dictionary<string, (string name, double r, double g, double b, double metal, double smooth)> Colours =
            new Dictionary<string, (string, double, double, double, double, double)>
            {
                [Grey] = ("Cockpit grey", 0.17, 0.18, 0.19, 0.1, 0.35),
                [Black] = ("Panel black", 0.05, 0.05, 0.055, 0.05, 0.25),
                [Fabric] = ("Seat cushion", 0.19, 0.20, 0.145, 0, 0.12),
                [Strap] = ("Harness webbing", 0.40, 0.37, 0.28, 0, 0.15),
                [Yellow] = ("Warning yellow", 0.80, 0.58, 0.04, 0, 0.4),
                [Red] = ("Guard red", 0.52, 0.05, 0.04, 0, 0.45),
                [Metal] = ("Bare metal", 0.52, 0.53, 0.55, 0.85, 0.6),
                [White] = ("Switch grey", 0.62, 0.63, 0.62, 0.1, 0.45),
            };

        private readonly PlaneSpec _s;
        private readonly double[] _eye;
        private readonly List<(string id, string name, string material, KitMesh mesh)> _parts = new List<(string, string, string, KitMesh)>();

        /// <summary>In front of every name: the second seat's parts are told apart by it.</summary>
        private readonly string _of;

        public CockpitFittings(PlaneSpec s, double[] eye, string of = "") { _s = s; _eye = eye; _of = of; }

        private KitMesh Part(string id, string name, string material)
        {
            var had = _parts.FirstOrDefault(p => p.id == id);
            if (had.mesh != null) return had.mesh;
            var m = new KitMesh();
            _parts.Add((id, name, material, m));
            return m;
        }

        /// <summary>Puts everything made so far in the plane, with the materials it uses.</summary>
        public void Finish(string idPrefix)
        {
            foreach (var (id, name, material, mesh) in _parts)
            {
                if (mesh.IsEmpty) continue;
                if (!_s.Materials.Any(m => m.Id == material))
                {
                    var c = Colours[material];
                    _s.Materials.Add(new MaterialDef { Id = material, Name = c.name, Color = new[] { c.r, c.g, c.b, 1.0 }, Metallic = c.metal, Smoothness = c.smooth });
                }
                _s.Shapes.Add(mesh.ToShape(idPrefix + id, _of.Length == 0 ? name : _of + char.ToLowerInvariant(name[0]) + name.Substring(1), _eye, material));
            }
        }

        // ------------------------------------------------------------------ the panel

        private Dictionary<string, int> _before = new Dictionary<string, int>();
        private int _dials;

        /// <summary>The panel starts here: everything up to <see cref="EndPanel"/> belongs to it.</summary>
        public void BeginPanel() { _before = _parts.ToDictionary(p => p.id, p => p.mesh.Count); _dials = _s.Instruments.Count; }

        /// <summary>Makes the panel, its dials and screens smaller together (<paramref name="k"/> of their size), hung from the glare shield.</summary>
        public void EndPanel(double k, double top, double face)
        {
            if (k >= 0.999) return;
            foreach (var (id, _, _, mesh) in _parts)
                mesh.Move(_before.TryGetValue(id, out int from) ? from : 0, p => new Math.Vec3(p.X * k, top + (p.Y - top) * k, face + (p.Z - face) * k));
            for (int i = _dials; i < _s.Instruments.Count; i++)
            {
                var ins = _s.Instruments[i]; var p = ins.Position;
                ins.Position = new[] { _eye[0] + (p[0] - _eye[0]) * k, _eye[1] + top + (p[1] - _eye[1] - top) * k, _eye[2] + face + (p[2] - _eye[2] - face) * k };
                ins.Size = System.Math.Max(0.01, ins.Size * k);   // (the least a file may hold)
            }
        }

        /// <summary>Everything <paramref name="make"/> puts in goes this far to the side: the place of a second pilot next to the first.</summary>
        public void Beside(double dx, System.Action make)
        {
            var before = _parts.ToDictionary(p => p.id, p => p.mesh.Count); int dials = _s.Instruments.Count;
            make();
            foreach (var (id, _, _, mesh) in _parts)
                mesh.Move(before.TryGetValue(id, out int from) ? from : 0, p => new Math.Vec3(p.X + dx, p.Y, p.Z));
            for (int i = dials; i < _s.Instruments.Count; i++) _s.Instruments[i].Position[0] += dx;
        }

        private static double Arch(double x, double half) => -0.055 * System.Math.Pow(System.Math.Abs(x) / half, 2.2);

        /// <summary>The instrument board, its top following the glare shield's arch, and the glare shield over it.</summary>
        /// <param name="top">The glare shield's top at its lip.</param>
        /// <param name="face">Where the board's face is (forward of the eye).</param>
        /// <param name="level">Straight across, as low as an arched one is at its ends: the piece that joins two of those.</param>
        public void Board(double top, double bottom, double face, double half, string material, bool level = false)
        {
            double Bend(double x, double to) => Arch(level ? to : x, to);
            Part("panel", "Instrument panel", material)
                .Across(new[] { new[] { top - 0.035, face }, new[] { top - 0.035, face + 0.05 }, new[] { bottom, face + 0.05 }, new[] { bottom, face } }, half, 16, (k, x) => k < 2 ? Bend(x, half) : 0);
            // It falls away ahead of the pilot, so it doesn't stand between them and the runway.
            double lip = face - 0.125;
            Part("glare", "Glare shield", Black)
                .Across(new[] { new[] { top - 0.036, lip + 0.008 }, new[] { top - 0.006, lip }, new[] { top, lip + 0.012 }, new[] { top - 0.045, face + 0.17 }, new[] { top - 0.075, face + 0.17 } }, half + 0.012, 16, (k, x) => Bend(x, half + 0.012));
        }

        private KitMesh Trim => Part("fittings", "Panel fittings", Grey);
        private KitMesh Keys => Part("keys", "Keys and switches", White);
        private KitMesh Dark => Part("plates", "Switch plates", Black);
        private KitMesh Steel => Part("metal", "Screws and metal parts", Metal);
        private KitMesh Guard => Part("guards", "Switch guards", Red);

        /// <summary>A screen's raised bezel with keys all round it (the screen itself is <paramref name="size"/> wide and three quarters as high).</summary>
        public void Bezel(double x, double y, double face, double size)
        {
            double w = size / 2 + 0.002, h = size * 0.375 + 0.002, z = face - 0.004;
            var t = Trim;
            t.Box(x, y + h + 0.012, z, 2 * w + 0.028, 0.024, 0.022, 0.003).Box(x, y - h - 0.012, z, 2 * w + 0.028, 0.024, 0.022, 0.003);
            t.Box(x - w - 0.007, y, z, 0.014, 2 * h, 0.022, 0.003).Box(x + w + 0.007, y, z, 0.014, 2 * h, 0.022, 0.003);
            for (int i = -2; i <= 2; i++)
                foreach (int s in new[] { -1, 1 })
                {
                    Keys.Box(x + i * size * 0.17, y + s * (h + 0.012), z - 0.0125, 0.013, 0.009, 0.005, 0.0012);
                    if (i > -2) Keys.Box(x + s * (w + 0.007), y + (i - 0.5) * size * 0.16, z - 0.0125, 0.007, 0.013, 0.005, 0.0012);
                }
            // Brightness and contrast knobs in the lower corners.
            foreach (int s in new[] { -1, 1 }) Dark.Round(x + s * (w + 0.004), y - h - 0.012, z - 0.016, 0.0065, 0.012, 'z', sides: 10);
        }

        private KitMesh Print => Part("placards", "Placards", White);

        /// <summary>Lettering on the panel (facing the pilot).</summary>
        public void Say(string text, double x, double y, double z, double height) => Print.Text(text, x, y, z - 0.0022, height);

        /// <summary>A strike fighter's board: the hood runs right round its top corners, and the lower part is narrower, between the pilot's knees.</summary>
        public void HoodedBoard(double top, double middle, double bottom, double face, double half, double low)
        {
            double Drop(double x, double to) => HoodDrop(x, to);
            var board = Part("panel", "Instrument panel", Black);
            board.Across(new[] { new[] { top - 0.035, face }, new[] { top - 0.035, face + 0.05 }, new[] { middle, face + 0.05 }, new[] { middle, face } }, half, 28, (k, x) => k < 2 ? Drop(x, half) : 0);
            board.Box(0, (middle + bottom) / 2 + 0.003, face + 0.027, 2 * low, middle - bottom + 0.006, 0.05, 0.004);
            double lip = face - 0.085, o = half + 0.014;
            Part("glare", "Glare shield", Black).Across(new[] { new[] { top - 0.034, lip + 0.012 }, new[] { top - 0.020, lip }, new[] { top - 0.004, lip + 0.004 }, new[] { top, lip + 0.022 }, new[] { top - 0.030, face + 0.17 }, new[] { top - 0.060, face + 0.17 } }, o, 28, (k, x) => Drop(x, o));
            // The seam along its padding and the screws of the board.
            foreach (int s in new[] { -1, 1 })
                foreach (var (x, y) in new[] { (half - 0.012, middle + 0.012), (low - 0.010, bottom + 0.012), (0.107, middle + 0.010), (half - 0.012, top - 0.235) }) Steel.Round(s * x, y, face - 0.002, 0.0032, 0.004, 'z', sides: 8);
        }

        /// <summary>How far the wrapped hood comes down at its sides.</summary>
        public static double HoodDrop(double x, double to) => -0.165 * System.Math.Pow(System.Math.Min(1, System.Math.Abs(x) / to), 5);

        /// <summary>How far a plain glare shield comes down at its sides.</summary>
        public static double ShieldDrop(double x, double to) => Arch(x, to);

        /// <summary>
        /// What a panel stands in, so that it doesn't float: a cowl from under the glare shield down to the body's edge and forward
        /// to the nose under the windscreen, and quarter panels with an air vent from the board out to the tub's walls. Made after
        /// <see cref="EndPanel"/>, from the body itself. <paramref name="inner"/>: half the board's width at its foot;
        /// <paramref name="under"/>, <paramref name="end"/>: how far the shield's underside lies below its top, at the board and at its far end.
        /// </summary>
        /// <param name="nose">False for a panel with a seat ahead of it instead of the nose: only the quarter panels.</param>
        public void Cowl(CockpitRoom room, Skin.CockpitOpening o, double wall, double top, double bottom, double face, double half, double inner, double k, double under, double end, System.Func<double, double, double> drop, bool nose = true)
        {
            double ex = _eye[0], ey = _eye[1], ez = _eye[2], edge = System.Math.Min(0.40, System.Math.Min(o.X1 - ex, ex - o.X0) - 0.004);
            if (edge < 0.15) return;
            double Sill(double z)
            {
                double low = double.PositiveInfinity;
                foreach (int s in new[] { -1, 1 }) if (o.SkinAt(ex + s * edge, ez + z) is double h) low = System.Math.Min(low, h - ey);
                return (double.IsPositiveInfinity(low) ? o.SideSill(ez + z) - ey : low) - 0.012;
            }
            double Under(double z) => top - k * (under + (end - under) * System.Math.Max(0, System.Math.Min(1, (z - face) / (0.17 * k))));
            double z0 = face + 0.012, z1 = face + 0.62, sill = Sill(z0);
            while (z1 > face + 0.25 && o.SkinAt(ex, ez + z1) == null) z1 -= 0.05;
            if (nose && sill < Under(z0) - 0.04)
            {
                bool roofed = !double.IsPositiveInfinity(room.Half(-0.10, 0.20));
                const int Long = 14, Round = 18;
                var rows = new List<Math.Vec3[]>();
                // Ahead of the opening it lies on the skin as far out as the glass stands, so its edge runs under the canopy's rail and not across the nose.
                double hole = o.Z1 - ez;
                double Skin(double x, double z) => (o.SkinAt(ex + x, ez + z) ?? double.NaN) - ey;
                double Foot(double z)
                {
                    double x = System.Math.Min(edge, 0.12);
                    for (int i = 0; i < 6; i++)
                    {
                        double y = System.Math.Min(Skin(-x, z), Skin(x, z));
                        if (double.IsNaN(y)) return 0;
                        double now = System.Math.Min(room.Half(y + 0.03, z), 0.48);
                        if (System.Math.Abs(now - x) < 0.002) return now;
                        x = now;
                    }
                    return x;
                }
                while (roofed && z1 > hole + 0.06 && (double.IsPositiveInfinity(room.Half(Skin(0, z1) + 0.03, z1)) || Foot(z1) < 0.06)) z1 -= 0.02;
                var along = Enumerable.Range(0, Long + 1).Select(i => z0 + (z1 - z0) * i / Long).ToList();
                if (hole > z0 + 0.01 && hole < z1 - 0.01) { along.RemoveAll(z => System.Math.Abs(z - hole) < 0.012); along.Add(hole - 0.004); along.Add(hole + 0.004); along.Sort(); }
                foreach (double z in along)
                {
                    double t = (z - z0) / (z1 - z0), low = Sill(z), mid = (o.SkinAt(ex, ez + z) ?? ey + low) - ey, fall = System.Math.Max(0, (t - 0.28) / 0.72);
                    double high = System.Math.Max(mid + 0.012, Under(z) + (mid + 0.012 - Under(z)) * fall * fall * (3 - 2 * fall));
                    while (roofed && high > mid + 0.012 && double.IsPositiveInfinity(room.Half(high + 0.02, z))) high -= 0.02;
                    double wide = System.Math.Min(edge + 0.005, half * k + 0.03) - 0.10 * fall;
                    if (roofed && z > hole && Foot(z) is double stands && stands > 0.03)
                    {
                        // (The last row goes under the skin, and so does every row's edge.)
                        double side = System.Math.Min(Skin(-stands, z), Skin(stands, z)); bool tip = z >= along[along.Count - 1] - 1e-9;
                        rows.Add(Enumerable.Range(0, Round + 1).Select(n =>
                        {
                            double a = System.Math.PI * n / Round, c = System.Math.Cos(a), x = System.Math.Sign(c) * System.Math.Pow(System.Math.Abs(c), 0.42) * stands, on = Skin(x, z);
                            if (double.IsNaN(on)) on = side;
                            double y = side + (high - side) * System.Math.Pow(System.Math.Max(0, System.Math.Sin(a)), 0.62);
                            if (z < face + 0.20 * k) y = System.Math.Min(y, Under(z) + k * drop(System.Math.Abs(x) / k, half));
                            y = tip || n == 0 || n == Round ? on - 0.012 : System.Math.Max(y, on + 0.004);
                            return new Math.Vec3(System.Math.Sign(x) * System.Math.Min(System.Math.Abs(x), room.Half(System.Math.Max(y, on + 0.03), z)), y, z);
                        }).ToArray());
                        continue;
                    }
                    rows.Add(Enumerable.Range(0, Round + 1).Select(n =>
                    {
                        double a = System.Math.PI * n / Round, c = System.Math.Cos(a), y = low + (high - low) * System.Math.Pow(System.Math.Max(0, System.Math.Sin(a)), 0.62), x = System.Math.Pow(System.Math.Abs(c), 0.42) * wide;
                        x = System.Math.Min(x, room.Half(y, z));
                        // (Under the shield, whose sides come down.)
                        if (z < face + 0.20 * k) y = System.Math.Max(low, System.Math.Min(y, Under(z) + k * drop(x / k, half)));
                        return new Math.Vec3(System.Math.Sign(c) * x, y, z);
                    }).ToArray());
                }
                Part("cowl", "Panel surround", Black).Loft(rows);
            }
            double foot = top + (bottom - top) * k, head = System.Math.Min(sill + 0.03, Under(z0) + k * drop(half, half)), from = inner * k - 0.010, to = wall - 0.003;
            if (to - from < 0.03 || sill - 0.10 < foot) return;
            double shoulder = System.Math.Min(sill - 0.06, head - 0.005), reach = System.Math.Max(from + 0.01, System.Math.Min(to, edge));
            foreach (int s in new[] { -1, 1 })
            {
                var outline = new[] { (from, head), (reach, head), (to, shoulder), (to, foot), (from, foot) };
                Part("cowl", "Panel surround", Black).Loft(new[] { face + 0.004, face + 0.045 }.Select(z => outline.Select(p => new Math.Vec3(s * p.Item1, p.Item2, z)).ToArray()).ToList());
                foreach (var (x, y) in new[] { (from + 0.018, foot + 0.014), (to - 0.016, foot + 0.014), (to - 0.016, shoulder - 0.016) }) Steel.Round(s * x, y, face + 0.002, 0.0032, 0.004, 'z', sides: 6);
                double r = System.Math.Min(0.034, System.Math.Min((to - from) * 0.24, (shoulder - foot) * 0.24)), mx = s * (from + to) / 2, my = foot + (shoulder - foot) * 0.46;
                if (r < 0.018) continue;
                Dark.Round(mx, my, face - 0.001, r, 0.016, 'z', sides: 24); Steel.Round(mx, my, face - 0.008, r * 0.77, 0.014, 'z', sides: 24); Dark.Round(mx, my, face - 0.012, r * 0.62, 0.010, 'z', sides: 24);
                for (int i = -1; i <= 1; i++) Steel.Box(mx, my + i * r * 0.32, face - 0.0175, r * 1.1, 0.003, 0.004);
            }
        }

        /// <summary>A square screen's thick frame: five keys on each side, a rocker in each upper corner and a knob in the middle of its foot.</summary>
        public void KeyedBezel(double x, double y, double face, double size)
        {
            double w = size / 2 + 0.0015, z = face - 0.006, rim = 0.0195; var t = Trim;
            t.Box(x, y + w + rim / 2, z, 2 * (w + rim), rim, 0.028, 0.004).Box(x, y - w - rim / 2, z, 2 * (w + rim), rim, 0.028, 0.004);
            t.Box(x - w - rim / 2, y, z, rim, 2 * w, 0.028, 0.004).Box(x + w + rim / 2, y, z, rim, 2 * w, 0.028, 0.004);
            for (int i = -2; i <= 2; i++)
                foreach (int s in new[] { -1, 1 })
                {
                    double a = i * size * 0.178;
                    Dark.Box(x + a, y + s * (w + rim * 0.5), z - 0.0145, 0.0155, 0.0130, 0.003, 0.0008).Box(x + s * (w + rim * 0.5), y + a, z - 0.0145, 0.0130, 0.0155, 0.003, 0.0008);
                    Keys.Box(x + a, y + s * (w + rim * 0.5), z - 0.0170, 0.0115, 0.0092, 0.005, 0.0014).Box(x + s * (w + rim * 0.5), y + a, z - 0.0170, 0.0092, 0.0115, 0.005, 0.0014);
                }
            foreach (int s in new[] { -1, 1 })
            {
                Dark.Round(x + s * (w + rim * 0.45), y - w - rim * 0.45, z - 0.0200, 0.0062, 0.012, 'z', 0.0052, 12);
                Dark.Box(x + s * (w + rim * 0.45), y + w + rim * 0.45, z - 0.0165, 0.0085, 0.0120, 0.006, 0.0015);
                Steel.Round(x + s * (w + rim * 0.8), y + s * (w * 0.62), z - 0.0145, 0.0022, 0.002, 'z', sides: 6);
            }
        }

        /// <summary>The keypad between the two upper screens: a readout along its top (a screen goes there), number keys with their figures, function keys and four knobs.</summary>
        public void Keypad(double x, double y, double face, double w, double h)
        {
            double z = face - 0.010, front = z - 0.016;
            Trim.Box(x, y, z, w, h, 0.032, 0.005);
            string[] keys = { "1", "2", "3", "4", "5", "6", "7", "8", "9", "CL", "0", "EN" };
            double kw = w * 0.150, kh = h * 0.150, left = x - w * 0.335, top = y + h * 0.125;
            for (int i = 0; i < 12; i++)
            {
                double kx = left + i % 3 * kw * 1.18, ky = top - i / 3 * kh * 1.18;
                Dark.Box(kx, ky, front - 0.0015, kw, kh, 0.006, 0.0015);
                Say(keys[i], kx, ky, front - 0.0045, kh * 0.50);
            }
            string[] modes = { "A/P", "IFF", "TCN", "ILS", "D/L", "BCN", "HUD", "ON" };
            for (int i = 0; i < 8; i++)
            {
                double kx = x + w * 0.205 + i % 2 * kw * 1.32, ky = top - i / 2 * kh * 1.18;
                Dark.Box(kx, ky, front - 0.0015, kw * 1.20, kh * 0.86, 0.006, 0.0015);
                Say(modes[i], kx, ky, front - 0.0045, kh * 0.34);
            }
        }

        /// <summary>A row of knobs with their names under them.</summary>
        public void Knobs(double x, double y, double face, double w, params string[] names)
        {
            Dark.Box(x, y, face - 0.0005, w, 0.036, 0.007, 0.002);
            for (int i = 0; i < names.Length; i++)
            {
                double px = x + (names.Length == 1 ? 0 : (i / (names.Length - 1.0) - 0.5) * (w - 0.030));
                Trim.Round(px, y + 0.005, face - 0.008, 0.0100, 0.008, 'z', 0.0092, 16); Trim.Round(px, y + 0.005, face - 0.015, 0.0068, 0.010, 'z', 0.0060, 14);
                Keys.Box(px, y + 0.0085, face - 0.0205, 0.0014, 0.0058, 0.0014);
                Say(names[i], px, y - 0.0125, face - 0.004, 0.0040);
            }
        }

        /// <summary>A small black plate with words on it, as wide as they are, and a screw at each end.</summary>
        public void Placard(string text, double height)
        {
            double w = text.Length * height * 5.6 / 6 + height * 3.2;
            Dark.Box(0, 0, -0.0010, w, height * 2.1, 0.003, 0.0008);
            Say(text, 0, 0, -0.0010, height);
            foreach (int s in new[] { -1, 1 }) Steel.Round(s * (w / 2 - height * 0.7), 0, -0.0028, height * 0.28, 0.0012, 'z', sides: 6);
        }

        /// <summary>A plate edged with black and yellow stripes, for handles that throw things away.</summary>
        public void Hazard(double x, double y, double face, double w, double h)
        {
            var yellow = Part("handles", "Warning handles", Yellow);
            yellow.Box(x, y, face - 0.0005, w, h, 0.006);
            int n = System.Math.Max(3, (int)System.Math.Round((w + h) / 0.0125)); double step = (w + h) / n, z = face - 0.0050;
            for (int i = 0; i < n; i++)
            {
                // Each stripe leans over by the plate's height and is cut off at its ends.
                double a = x - w / 2 - h + i * step, b = a + step / 2, lo = y - h / 2, l = x - w / 2, r = x + w / 2;
                var p = new List<double[]>();
                foreach (var q in new[] { new[] { a, lo }, new[] { b, lo }, new[] { b + h, lo + h }, new[] { a + h, lo + h } }) p.Add(q);
                p = Clip(Clip(p, l, 1), r, -1);
                if (p.Count >= 3) Part("guards-dark", "Stripes", Black).Plate(z, 0.0016, p.ToArray());
            }
        }

        private static List<double[]> Clip(List<double[]> p, double at, int keep)
        {
            var o = new List<double[]>();
            for (int i = 0; i < p.Count; i++)
            {
                var a = p[i]; var b = p[(i + 1) % p.Count]; double da = (a[0] - at) * keep, db = (b[0] - at) * keep;
                if (da >= 0) o.Add(a);
                if (da > 1e-9 && db < -1e-9 || da < -1e-9 && db > 1e-9) { double t = da / (da - db); o.Add(new[] { at, a[1] + t * (b[1] - a[1]) }); }
            }
            return o;
        }

        /// <summary>The arming panel at the panel's left edge: two lit mode keys, the arming switch under its guard, and the jettison button in its stripes.</summary>
        public void ArmPanel(double x, double y, double face)
        {
            Dark.Box(x, y, face - 0.0005, 0.070, 0.112, 0.007, 0.002);
            foreach (var (name, dy) in new[] { ("A/A", 0.042), ("A/G", 0.021) }) { Trim.Box(x - 0.014, y + dy, face - 0.007, 0.030, 0.0175, 0.009, 0.0015); Say(name, x - 0.014, y + dy, face - 0.0117, 0.0072); }
            Say("ARM", x + 0.021, y + 0.049, face - 0.004, 0.0052); Say("SAFE", x + 0.021, y + 0.009, face - 0.004, 0.0052);
            Steel.Round(x + 0.021, y + 0.029, face - 0.006, 0.0062, 0.006, 'z', sides: 12); Guard.Box(x + 0.021, y + 0.034, face - 0.015, 0.0125, 0.024, 0.016, 0.003);
            Hazard(x, y - 0.026, face - 0.003, 0.046, 0.046);
            Dark.Round(x, y - 0.026, face - 0.010, 0.0165, 0.010, 'z', sides: 22); Guard.Round(x, y - 0.026, face - 0.017, 0.0105, 0.008, 'z', 0.0095, 18);
            Say("EMERG JETT", x, y - 0.0520, face - 0.004, 0.0044);
        }

        /// <summary>The hook and brake handles at the panel's right edge, with three toggles; <paramref name="live"/> leaves the places of those free for switches that work.</summary>
        public void HandlePanel(double x, double y, double face, bool live = false)
        {
            Dark.Box(x, y, face - 0.0005, 0.070, 0.112, 0.007, 0.002);
            Hazard(x + 0.014, y + 0.012, face - 0.003, 0.028, 0.066);
            var h = Part("handles", "Warning handles", Yellow);
            Steel.Tube(0.0036, 8, new[] { x + 0.014, y + 0.032, face - 0.004 }, new[] { x + 0.014, y + 0.030, face - 0.040 });
            h.Box(x + 0.014, y + 0.024, face - 0.044, 0.017, 0.040, 0.011, 0.004);
            Say("HOOK", x + 0.014, y - 0.029, face - 0.004, 0.0056);
            if (!live)
            {
                for (int i = 0; i < 3; i++) { Steel.Round(x - 0.020, y + 0.036 - i * 0.032, face - 0.005, 0.0046, 0.004, 'z', sides: 10); Keys.Round(x - 0.020, y + 0.040 - i * 0.032, face - 0.013, 0.0017, 0.016, 'z', 0.0026, 8, tilt: 25); }
                Say("PARK", x - 0.020, y + 0.0505, face - 0.004, 0.0044); Say("PROBE", x - 0.018, y + 0.0185, face - 0.004, 0.0044); Say("ECM", x - 0.020, y - 0.0135, face - 0.004, 0.0044); Say("OFF", x - 0.020, y - 0.0420, face - 0.004, 0.0044);
                return;
            }
            Say("ENG", x - 0.020, y + 0.0505, face - 0.004, 0.0044); Say("RADAR", x - 0.018, y + 0.0185, face - 0.004, 0.0044); Say("LIGHTS", x - 0.018, y - 0.0135, face - 0.004, 0.0044); Say("OFF", x - 0.020, y - 0.0420, face - 0.004, 0.0044);
        }

        /// <summary>A row of round guarded buttons (which engine burns, which pylon drops), each with its name.</summary>
        public void Buttons(double x, double y, double face, double w, params string[] names)
        {
            Dark.Box(x, y, face - 0.0005, w, 0.036, 0.007, 0.002);
            for (int i = 0; i < names.Length; i++)
            {
                double px = x + (names.Length == 1 ? 0 : (i / (names.Length - 1.0) - 0.5) * (w - 0.028));
                Trim.Round(px, y + 0.004, face - 0.007, 0.0092, 0.008, 'z', sides: 18); (i == 0 ? Guard : Keys).Round(px, y + 0.004, face - 0.012, 0.0066, 0.006, 'z', 0.0060, 16);
                Say(names[i], px, y - 0.0125, face - 0.004, 0.0040);
            }
        }

        /// <summary>The head-up display on its projector: two leaning struts on each side, the lens in the hood, and the camera on its shelf.</summary>
        public void StrutHud(double glassY, double glassZ, double width, double shieldTop)
        {
            double half = width / 2, up = glassY + width * 0.37;
            // Its housing is sunk in the hood; solid cheeks carry the glass.
            Math.Vec3[] Row(double z, double head, double w) => new[] { new Math.Vec3(-w, shieldTop - 0.040, z), new Math.Vec3(w, shieldTop - 0.040, z), new Math.Vec3(w, shieldTop + head, z), new Math.Vec3(-w, shieldTop + head, z) };
            double body = half + 0.003;
            // Its top falls away with the pilot's look over the nose: level, it stood in the way from 9 degrees down.
            const double near = 0.010, far = -0.009;
            double Lid(double ahead) => shieldTop + near + (far - near) * (ahead + 0.005) / 0.120;
            Dark.Loft(new[] { Row(glassZ - 0.033, -0.002, body), Row(glassZ - 0.005, near, body), Row(glassZ + 0.115, far, body), Row(glassZ + 0.195, -0.026, body * 0.85) });
            var cheek = new[] { (shieldTop, glassZ - 0.017), (shieldTop, glassZ + 0.105), (shieldTop + 0.030, glassZ + 0.095), (glassY + 0.030, glassZ + 0.017), (glassY + 0.030, glassZ - 0.005) };
            foreach (int s in new[] { -1, 1 })
                Dark.Loft(new[] { -0.003, 0.003 }.Select(w => cheek.Select(p => new Math.Vec3(s * (half + 0.004) + w, p.Item1, p.Item2)).ToArray()).ToList());
            // The lens lies in that slope.
            Steel.Loft(new[] { -0.002, 0.0012 }.Select(h => Enumerable.Range(0, 24).Select(i => i * System.Math.PI / 12).Select(a => (x: System.Math.Cos(a) * width * 0.28, z: 0.042 - System.Math.Sin(a) * width * 0.28))
                .Select(c => new Math.Vec3(c.x, Lid(c.z) + h, glassZ + c.z)).ToArray()).ToList());
            foreach (int s in new[] { -1, 1 })
            {
                double x = s * (half + 0.006);
                Trim.Tube(0.0050, 8, new[] { x, up, glassZ }, new[] { x, glassY - width * 0.10, glassZ - 0.004 }, new[] { s * half * 0.86, shieldTop - 0.012, glassZ - 0.030 });
                Trim.Tube(0.0050, 8, new[] { x, up - 0.004, glassZ + 0.004 }, new[] { x, glassY - width * 0.10, glassZ + 0.024 }, new[] { s * half * 0.86, shieldTop - 0.012, glassZ + 0.070 });
                Trim.Tube(0.0032, 6, new[] { x, up, glassZ }, new[] { s * half * 0.62, up + width * 0.085, glassZ + 0.002 }, new[] { 0, up + width * 0.105, glassZ + 0.002 });
                Steel.Round(x, up - 0.004, glassZ, 0.0070, 0.006, 'x', sides: 10); Steel.Round(x, glassY - width * 0.10, glassZ, 0.0060, 0.006, 'x', sides: 10);
            }
        }

        /// <summary>The plate a round dial sits in, with a screw in each corner.</summary>
        public void DialPlate(double x, double y, double face, double size)
        {
            double half = size * 0.62;
            Dark.Box(x, y, face - 0.0005, 2 * half, 2 * half, 0.007, 0.0025);
            foreach (int sx in new[] { -1, 1 })
                foreach (int sy in new[] { -1, 1 })
                    Steel.Round(x + sx * half * 0.86, y + sy * half * 0.86, face - 0.005, 0.0028, 0.003, 'z', sides: 6);
        }

        /// <summary>The keypad under the head-up display: a small readout, number keys and a knob at each end.</summary>
        public void UpFrontPanel(double y, double z)
        {
            Trim.Box(0, y, z, 0.20, 0.056, 0.05, 0.004);
            double f = z - 0.026;
            Dark.Box(0, y + 0.015, f, 0.13, 0.015, 0.004, 0.001);
            for (int r = 0; r < 2; r++)
                for (int c = 0; c < 8; c++) Keys.Box(-0.0595 + c * 0.017, y - 0.003 - r * 0.0135, f - 0.001, 0.0125, 0.010, 0.005, 0.0012);
            foreach (int s in new[] { -1, 1 }) Dark.Round(s * 0.083, y - 0.002, f - 0.006, 0.0095, 0.016, 'z', 0.008, 12);
        }

        /// <summary>The head-up display's foot, let into the glare shield so the pilot sees over it, and the two struts that hold its glass.</summary>
        public void HudStand(double glassY, double glassZ, double width, double shieldTop)
        {
            double half = width / 2, low = System.Math.Min(glassY - width * 0.4 - 0.015, shieldTop - 0.009);
            Dark.Box(0, shieldTop - 0.026, glassZ + 0.035, width * 0.72, 0.034, 0.11, 0.006);
            Steel.Round(0, shieldTop - 0.007, glassZ + 0.045, width * 0.27, 0.006, 'y', sides: 20);
            foreach (int s in new[] { -1, 1 })
                Trim.Box(s * (half + 0.004), (glassY + width * 0.36 + low) / 2, glassZ, 0.006, glassY + width * 0.36 - low + 0.02, 0.022, 0.0015);
        }

        /// <summary>A small plate with rows of breakers, toggles or keys, for the ends of the panel.</summary>
        public void PanelSwitches(double x, double y, double face, double w, double h, int columns, int rows, bool toggles)
        {
            Dark.Box(x, y, face - 0.0005, w, h, 0.007, 0.002);
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < columns; c++)
                {
                    double px = x + (columns == 1 ? 0 : (c / (columns - 1.0) - 0.5) * (w - 0.022)), py = y + (rows == 1 ? 0 : (0.5 - r / (rows - 1.0)) * (h - 0.026));
                    if (toggles) { Steel.Round(px, py, face - 0.005, 0.0045, 0.004, 'z', sides: 8); Keys.Round(px, py + 0.004, face - 0.013, 0.0016, 0.016, 'z', 0.0024, 6, tilt: 25); }
                    else Keys.Round(px, py, face - 0.007, 0.0042, 0.009, 'z', sides: 8);
                }
        }

        // ------------------------------------------------------------------ the consoles

        /// <summary>A console beside the seat, its top covered in plates of knobs, switches and keys.</summary>
        /// <param name="kinds">The plates, front to back: k knobs, t toggles, n number keys, g guarded switches, s the lever's slot, a an armrest, - a blank.</param>
        public void Console(double x, double top, double width, double front, double back, string kinds, params string[] names)
        {
            var body = Part("console", "Side consoles", Grey);
            body.Box(x, top - 0.09, (front + back) / 2, width, 0.18, front - back, 0.008);
            double step = (front - back - 0.02) / kinds.Length;
            for (int i = 0; i < kinds.Length; i++)
            {
                double z = front - 0.01 - step * (i + 0.5), y = top + 0.0025, w = width - 0.022, l = step - 0.006;
                Dark.Box(x, y, z, w, 0.006, l, 0.002);
                foreach (int sx in new[] { -1, 1 })
                    foreach (int sz in new[] { -1, 1 }) Steel.Round(x + sx * (w / 2 - 0.007), y + 0.0035, z + sz * (l / 2 - 0.007), 0.0028, 0.002, 'y', sides: 6);
                y += 0.003;
                if (i < names.Length && names[i].Length > 0) Print.Text(names[i], x, y + 0.0022, z + l / 2 - 0.0075, 0.0058, flat: true);
                switch (kinds[i])
                {
                    case 'k':
                        foreach (int s in new[] { -1, 0, 1 })
                        {
                            Trim.Round(x + s * w * 0.29, y + 0.003, z + l * 0.16, 0.0145, 0.006, 'y', 0.013, 14);
                            Dark.Round(x + s * w * 0.29, y + 0.012, z + l * 0.16, 0.0105, 0.016, 'y', 0.009, 12);
                            Keys.Box(x + s * w * 0.29, y + 0.0205, z + l * 0.16 + 0.004, 0.0018, 0.0015, 0.009);
                            Keys.Box(x + s * w * 0.29, y + 0.002, z - l * 0.27, 0.014, 0.004, 0.009, 0.001);
                        }
                        break;
                    case 't':
                        for (int r = 0; r < 2; r++)
                            for (int c = 0; c < 4; c++)
                            {
                                double px = x + (c - 1.5) * w * 0.22, pz = z + (0.5 - r) * l * 0.44;
                                Steel.Round(px, y + 0.002, pz, 0.0052, 0.004, 'y', sides: 8);
                                Keys.Round(px, y + 0.011, pz, 0.0017, 0.017, 'y', 0.0027, 6, tilt: (c + r) % 3 == 0 ? -22 : 22);
                            }
                        break;
                    case 'n':
                        Trim.Box(x, y + 0.004, z + l * 0.3, w * 0.7, 0.008, l * 0.22, 0.002);
                        for (int r = 0; r < 3; r++)
                            for (int c = 0; c < 5; c++) Keys.Box(x + (c - 2) * w * 0.165, y + 0.003, z + l * (0.06 - r * 0.17), w * 0.125, 0.006, l * 0.12, 0.0012);
                        break;
                    case 'g':
                        foreach (int s in new[] { -1, 1 })
                        {
                            Guard.Box(x + s * w * 0.24, y + 0.010, z + l * 0.12, 0.020, 0.018, 0.036, 0.003);
                            Steel.Round(x + s * w * 0.24, y + 0.004, z - l * 0.28, 0.007, 0.008, 'y', sides: 10);
                        }
                        Dark.Round(x, y + 0.010, z, 0.016, 0.020, 'y', 0.013, 14);
                        break;
                    case 's':
                        // The slot a lever runs in, between two rails.
                        foreach (int s in new[] { -1, 1 }) Trim.Box(x + s * 0.014, y + 0.004, z, 0.008, 0.010, l * 0.96, 0.002);
                        for (int c = 0; c < 4; c++) Keys.Box(x + w * 0.33, y + 0.002, z + (c - 1.5) * l * 0.2, 0.012, 0.004, 0.007, 0.001);
                        break;
                    case 'a':
                        Trim.Box(x, y + 0.016, z, 0.05, 0.032, l * 0.85, 0.006);
                        Part("cushions", "Seat cushions", Fabric).Box(x, y + 0.040, z, 0.07, 0.022, l * 0.98, 0.008);
                        break;
                }
            }
        }

        /// <summary>The pedestal between the pilot's legs: two air vents and a few knobs.</summary>
        public void Pedestal(double y, double face, double w, double h)
        {
            Part("console", "Side consoles", Grey).Box(0, y, face + 0.06, w, h, 0.12, 0.008);
            foreach (int s in new[] { -1, 1 })
            {
                Dark.Round(s * w * 0.27, y + h * 0.27, face - 0.004, 0.022, 0.012, 'z', sides: 16);
                for (int i = -1; i <= 1; i++) Trim.Box(s * w * 0.27, y + h * 0.27 + i * 0.011, face - 0.011, 0.036, 0.003, 0.004);
                Dark.Round(s * w * 0.27, y - h * 0.08, face - 0.008, 0.010, 0.016, 'z', 0.0085, 12);
            }
            for (int c = 0; c < 4; c++) Keys.Box((c - 1.5) * w * 0.2, y - h * 0.32, face - 0.002, w * 0.13, 0.012, 0.006, 0.0015);
        }

        // ------------------------------------------------------------------ seat and pedals

        /// <summary>The pilot's seat, leaning back <paramref name="lean"/> degrees; an ejection seat has rails, headbox, tubes and the yellow handle.</summary>
        public void Seat(double lean, bool ejection)
        {
            var shell = Part("seat", ejection ? "Ejection seat" : "Seat", Black);
            var soft = Part("cushions", "Seat cushions", Fabric);
            var webbing = Part("harness", "Harness", Strap);
            double t = -lean, sin = System.Math.Sin(lean * System.Math.PI / 180), cos = System.Math.Cos(lean * System.Math.PI / 180);
            // Along the seat back: up from the hip (0, -0.80, -0.27) and out of it, towards the pilot.
            (double y, double z) Back(double up, double toPilot) => (-0.80 + up * cos + toPilot * sin, -0.27 - up * sin + toPilot * cos);
            void Slab(KitMesh m, double x, double up, double toPilot, double w, double h, double thick, double bevel)
            { var p = Back(up, toPilot); m.Box(x, p.y, p.z, w, h, thick, bevel, t); }

            Slab(shell, 0, 0.33, -0.03, 0.43, 0.70, 0.05, 0.012);
            foreach (int s in new[] { -1, 1 }) Slab(shell, s * 0.215, 0.36, 0.015, 0.03, 0.56, 0.09, 0.008);
            Slab(soft, 0, 0.17, 0.018, 0.35, 0.25, 0.05, 0.016);
            Slab(soft, 0, 0.44, 0.014, 0.33, 0.27, 0.045, 0.016);
            Slab(shell, 0, 0.745, 0.0, ejection ? 0.30 : 0.24, 0.20, 0.10, 0.018);
            Slab(soft, 0, 0.745, 0.058, 0.20, 0.15, 0.022, 0.009);
            // Pan, its raised sides and the cushion.
            shell.Box(0, -0.885, -0.09, 0.43, 0.10, 0.44, 0.012, 4);
            foreach (int s in new[] { -1, 1 }) shell.Box(s * 0.215, -0.815, -0.10, 0.035, 0.15, 0.42, 0.010, 4);
            soft.Box(0, -0.818, -0.075, 0.36, 0.055, 0.40, 0.018, 5);
            // Shoulder straps over the back cushions, lap straps and the round buckle.
            foreach (int s in new[] { -1, 1 })
            {
                Slab(webbing, s * 0.075, 0.42, 0.043, 0.042, 0.42, 0.006, 0);
                webbing.Box(s * 0.105, -0.775, -0.12, 0.155, 0.005, 0.042, 0, 5, s * 12);
                Steel.Box(s * 0.075, Back(0.27, 0.05).y, Back(0.27, 0.05).z, 0.05, 0.022, 0.006, 0.002, t);
            }
            Steel.Round(0, -0.777, -0.115, 0.026, 0.016, 'y', 0.022, 16, 5);
            if (!ejection) return;
            foreach (int s in new[] { -1, 1 })
            {
                var lo = Back(-0.12, -0.085); var hi = Back(0.92, -0.085);
                Trim.Tube(0.016, 6, new[] { s * 0.13, lo.y, lo.z }, new[] { s * 0.13, hi.y, hi.z });
                var a = Back(0.30, -0.075); var b = Back(0.80, -0.075);
                Steel.Tube(0.024, 12, new[] { s * 0.185, a.y, a.z }, new[] { s * 0.185, b.y, b.z });
                // The canopy breakers standing up at each side of the headbox.
                var c = Back(0.80, 0.0); var d = Back(0.90, 0.0);
                Steel.Tube(0.008, 6, new[] { s * 0.13, c.y, c.z }, new[] { s * 0.13, d.y, d.z });
            }
            Slab(shell, 0, 0.80, -0.075, 0.27, 0.17, 0.07, 0.012);
            // The ejection handle between the knees, and the arming lever.
            var pull = Part("handles", "Warning handles", Yellow);
            pull.Tube(0.0075, 8, new[] { -0.045, -0.80, 0.125 }, new[] { -0.05, -0.735, 0.13 }, new[] { -0.02, -0.712, 0.13 }, new[] { 0.02, -0.712, 0.13 }, new[] { 0.05, -0.735, 0.13 }, new[] { 0.045, -0.80, 0.125 });
            pull.Box(-0.232, -0.735, 0.03, 0.012, 0.018, 0.09, 0.004);
        }

        /// <summary>Rudder pedals with toe brakes, on their arms.</summary>
        public void Pedals(double y, double z)
        {
            var m = Part("pedals", "Rudder pedals", Metal);
            foreach (int s in new[] { -1, 1 })
            {
                m.Box(s * 0.12, y, z, 0.085, 0.125, 0.014, 0.004, 28);
                for (int i = -2; i <= 2; i++) Dark.Box(s * 0.12, y + i * 0.022, z - 0.009 + i * 0.0115, 0.075, 0.006, 0.006, 0, 28);
                m.Box(s * 0.12, y - 0.065, z - 0.055, 0.085, 0.012, 0.06, 0.003);
                m.Tube(0.010, 8, new[] { s * 0.12, y - 0.04, z + 0.01 }, new[] { s * 0.12, y + 0.10, z + 0.10 }, new[] { s * 0.05, y + 0.12, z + 0.11 });
            }
        }

        /// <summary>Fuse panels on the side walls, over the consoles.</summary>
        public void WallPanels(double x, System.Func<double, double> top, double front, double back)
        {
            foreach (int s in new[] { -1, 1 })
                for (int i = 0; i < 3; i++)
                {
                    double l = (front - back) / 3 - 0.012, z = front - (front - back) * (i + 0.5) / 3, y = top(z) - 0.052;
                    Part("console", "Side consoles", Grey).Box(s * x, y, z, 0.010, 0.066, l, 0.003);
                    foreach (int a in new[] { -1, 1 }) foreach (int b in new[] { -1, 1 }) Steel.Round(s * (x - 0.0055), y + a * 0.027, z + b * (l / 2 - 0.007), 0.0026, 0.002, 'x', sides: 6);
                    if (i == 1) { Dark.Box(s * (x - 0.010), y, z, 0.014, 0.046, l * 0.8, 0.004); continue; }
                    for (int r = 0; r < 3; r++)
                        for (int c = 0; c < 7; c++) { double pz = z + (c - 3) * l * 0.115, py = y + (r - 1) * 0.018; Dark.Round(s * (x - 0.007), py, pz, 0.0046, 0.005, 'x', sides: 8); if ((r * 7 + c) % 5 != 2) Keys.Round(s * (x - 0.0105), py, pz, 0.0022, 0.004, 'x', sides: 6); }
                }
        }

        /// <summary>Pipes and wiring along the side walls, a grab handle and the canopy's lever.</summary>
        public void WallLines(double x, System.Func<double, double> y, double front, double back, bool canopyLever)
        {
            double middle = (front + back) / 2;
            var hoses = Part("hoses", "Hoses and wiring", Black);
            foreach (int s in new[] { -1, 1 })
            {
                hoses.Tube(0.007, 6, new[] { s * x, y(front), front }, new[] { s * x, y(middle) + 0.01, middle }, new[] { s * x, y(back) - 0.03, back });
                hoses.Tube(0.0045, 6, new[] { s * (x - 0.004), y(front) - 0.022, front }, new[] { s * (x - 0.004), y(middle) - 0.012, middle }, new[] { s * (x - 0.004), y(back) - 0.052, back });
                for (int i = 0; i < 4; i++) Steel.Box(s * x, y(front + (back - front) * (i + 0.5) / 4) - 0.012 + (i == 3 ? -0.012 : 0.0), front + (back - front) * (i + 0.5) / 4, 0.008, 0.044, 0.012, 0.002);
            }
            // The pilot's air hose, from the left console to the harness.
            hoses.Tube(0.0125, 8, new[] { -x + 0.07, -0.60, -0.16 }, new[] { -0.26, -0.55, -0.15 }, new[] { -0.17, -0.545, -0.19 }, new[] { -0.09, -0.56, -0.235 });
            if (canopyLever)
                Part("handles", "Warning handles", Yellow).Tube(0.0065, 8, new[] { -x + 0.01, y(front - 0.10) + 0.03, front - 0.10 }, new[] { -x + 0.045, y(front - 0.12) + 0.035, front - 0.12 }, new[] { -x + 0.045, y(front - 0.21) + 0.035, front - 0.21 }, new[] { -x + 0.01, y(front - 0.23) + 0.03, front - 0.23 });
        }
    }
}
