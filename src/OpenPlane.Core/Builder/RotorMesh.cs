using System.Collections.Generic;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;

namespace OpenPlane.Core.Builder
{
    /// <summary>
    /// What a helicopter's rotor looks like: the mast with its swash plate and the actuators that tip it (they stand still), the head with an arm,
    /// a grip, a damper and a pitch link for every blade, and the blades with their root cut-out, taper, swept or round tips and painted ends. The
    /// builder, the pictures and the game draw the same shapes. The rotor's axis is +z, its hub the origin; a placer turns x to cross(forward, axis)
    /// for a main rotor and to cross(up, axis) for a tail rotor, as for engines (<see cref="Frame"/>).
    /// </summary>
    public static class RotorMesh
    {
        /// <summary>What a triangle is made of (<see cref="Materials"/>).</summary>
        public const int Metal = 0, Bright = 1, Rubber = 2, Skin = 3, Tips = 4, Paint = 5, Edge = 6;

        /// <summary>The rotor's materials; <paramref name="paint"/> is the plane's own, for fairings and a fan's duct.</summary>
        public static List<MaterialDef> Materials(RotorDef r, MaterialDef? paint = null)
        {
            MaterialDef M(string name, double[] c, double metal, double smooth)
                => new MaterialDef { Name = name, Kind = MaterialDef.Paint, Color = new[] { c[0], c[1], c[2], 1 }, Metallic = metal, Smoothness = smooth, Skin = OpenPlane.Core.Skin.SkinTexture.Smooth };
            var look = LookOf(r); var blade = Rgb(look.BladeColor) ?? new[] { 0.082, 0.086, 0.088 };
            return new List<MaterialDef>
            {
                M("Rotor head", new[] { 0.150, 0.155, 0.158 }, 0.45, 0.42), M("Rotor steel", new[] { 0.60, 0.61, 0.62 }, 0.9, 0.66), M("Rotor rubber", new[] { 0.035, 0.035, 0.036 }, 0, 0.2),
                M("Rotor blade", blade, 0.05, 0.30), M("Blade tip", Rgb(look.TipColor) ?? blade, 0, 0.35),
                M("Rotor fairing", Rgb(paint?.Color) ?? new[] { 0.45, 0.46, 0.46 }, paint?.Metallic ?? 0.05, paint?.Smoothness ?? 0.35), M("Blade edge", new[] { 0.30, 0.30, 0.31 }, 0.75, 0.5),
            };
        }

        private static double[]? Rgb(double[]? c) => c != null && c.Length >= 3 ? c : null;
        private static RotorLook LookOf(RotorDef r) => r.Look ?? Plain;
        private static readonly RotorLook Plain = new RotorLook();

        /// <summary>The axes a rotor's shapes are placed along: at + x·X + y·Y + z·Z.</summary>
        public static (Vec3 x, Vec3 y, Vec3 z) Frame(RotorDef r)
        {
            var z = r.Axis != null && r.Axis.Length >= 3 ? Vec3.FromArray(r.Axis).Normalized : Vec3.Up; if (z.LengthSquared < 0.5) z = Vec3.Up;
            var x = Vec3.Cross(System.Math.Abs(z.Y) > 0.9 ? Vec3.Forward : Vec3.Up, z).Normalized;
            return (x, Vec3.Cross(z, x), z);
        }

        /// <summary>Which way the angle in a rotor's frame goes as it turns: counter-clockwise seen against its axis is -1 (the plane's space is left-handed).</summary>
        public static int Sense(RotorDef r) => r.Direction == "cw" ? 1 : -1;
        /// <summary>How many blades are drawn, and where blade <paramref name="i"/> stands at rest (radians in the rotor's frame).</summary>
        public static int Blades(RotorDef r) => System.Math.Max(2, System.Math.Min(r.Role == RotorDef.Fan ? 13 : 8, r.Blades));
        public static double Angle(RotorDef r, int i) => (r.Role == RotorDef.Main ? System.Math.PI / 2 : 0.35) + 2 * System.Math.PI * i / Blades(r) + Sense(r) * LookOf(r).StartDeg * System.Math.PI / 180;

        private static double Radius(RotorDef r) => System.Math.Max(0.1, r.RadiusM);
        private static double Chord(RotorDef r) => System.Math.Max(0.03, System.Math.Min(r.ChordM, Radius(r) * 0.4));
        /// <summary>The head's measure: about a blade's chord.</summary>
        public static double Unit(RotorDef r) => 0.6 * Chord(r) + 0.035 * Radius(r);
        /// <summary>Where the blade itself begins (m from the axis).</summary>
        public static double RootM(RotorDef r)
        {
            double R = Radius(r), most = 0.45 * R;
            if (r.Role == RotorDef.Fan) return 0.38 * R;
            return System.Math.Min(most, System.Math.Max(System.Math.Max(0.08, System.Math.Min(0.4, LookOf(r).RootCutPct / 100)) * R, 2.1 * Unit(r)));
        }
        /// <summary>The head that is drawn: what was picked, or what fits the rotor.</summary>
        public static string Head(RotorDef r)
        {
            string h = LookOf(r).Head;
            if (h == RotorLook.Seesaw && Blades(r) != 2) h = RotorLook.Auto;
            return h == RotorLook.Hinged || h == RotorLook.Plates || h == RotorLook.Seesaw || h == RotorLook.Cap ? h : Blades(r) == 2 ? RotorLook.Seesaw : RotorLook.Hinged;
        }
        /// <summary>How far under the hub the swash plate turns on a mast this tall; 0: too short to show one.</summary>
        private static double Swash(double u, double mast) => mast < 0.95 * u ? 0 : System.Math.Min(1.35 * u, 0.62 * mast);

        /// <summary>Everything of a rotor at rest, in the order still, head, blades; each null when it has none.</summary>
        public static (MeshData? still, MeshData? head, MeshData? blades) All(RotorDef r, double mastM, double fairingM)
            => r.Role == RotorDef.Notar ? (null, null, null) : (Still(r, mastM, fairingM), Turning(r, mastM), BladeSet(r));

        /// <summary>Every rotor of a design that is drawn, with its mast down to the skin it stands on.</summary>
        public static IEnumerable<(RotorDef rotor, MeshData? still, MeshData? head, MeshData? blades)> Of(AircraftDesign d, IList<MeshData> meshes)
        {
            var rotors = d.Rotors ?? new List<RotorDef>(); if (rotors.Count == 0) yield break;
            var masts = OpenPlane.Core.Skin.Seats.Masts(d, meshes); int main = 0;
            foreach (var r in rotors)
            {
                if (r == null) continue;
                var seat = r.Role == RotorDef.Main && main < masts.Count ? masts[main++] : null;
                if (r.Role == RotorDef.Notar || r.Position == null || r.Position.Length < 3 || !(r.RadiusM > 0)) continue;
                var (still, head, blades) = All(r, seat != null ? System.Math.Max(0.1, r.Position[1] - seat.FootY) : 0.6, seat?.FairingM ?? 0);
                yield return (r, still, head, blades);
            }
        }

        // ---------------------------------------------------------------- what stands still

        /// <summary>A main rotor's mast, swash plate, actuators and fairing (<paramref name="mastM"/> from the hub down to the skin; <paramref name="fairingM"/>
        /// half the fairing's length at its foot, 0 for none); a tail rotor's gearbox; a fan's duct and vanes.</summary>
        public static MeshData? Still(RotorDef r, double mastM, double fairingM)
        {
            if (r.Role == RotorDef.Notar) return null;
            var b = new SolidMesh(Metal); double u = Unit(r), R = Radius(r);
            if (r.Role == RotorDef.Fan) { Duct(b, R); return b.ToMesh("still"); }
            if (r.Role == RotorDef.Tail)
            {
                double deep = System.Math.Max(0.12, System.Math.Min(0.8, System.Math.Abs(r.Position?[0] ?? 0.2)));
                b.Lathe(new List<(double, double, int)> { (-0.34 * u, 0.20 * u, Bright), (-0.46 * u, 0.24 * u, Metal), (-0.52 * u, 0.50 * u, Metal), (-0.66 * u, 0.54 * u, Metal), (-deep * 0.6 - 0.3 * u, 0.50 * u, Metal), (-deep - 0.3 * u, 0.72 * u, Metal) }, 20);
                return b.ToMesh("still");
            }
            double mast = System.Math.Max(0.05, mastM), swash = Swash(u, mast);
            b.Lathe(new List<(double, double, int)> { (-0.26 * u, 0.165 * u, Bright), (-mast, 0.175 * u, Bright) }, 20);
            bool tower = LookOf(r).Fairing != RotorLook.None && fairingM > 0;
            double foot = mast, housing = swash > 0 ? System.Math.Min(mast, swash + 0.75 * u) : System.Math.Min(mast, 0.55 * u);
            if (swash > 0)
            {
                // The ring that only tips, its three actuators and the link that keeps it from turning.
                b.Lathe(new List<(double, double, int)> { (-swash - 0.11 * u, 0.30 * u, Metal), (-swash - 0.115 * u, 0.60 * u, Metal), (-swash - 0.15 * u, 0.635 * u, Metal), (-swash - 0.21 * u, 0.635 * u, Metal), (-swash - 0.25 * u, 0.58 * u, Metal), (-swash - 0.27 * u, 0.30 * u, Metal) }, 28);
                double down = System.Math.Min(mast, housing + 0.12 * u);
                for (int i = 0; i < 3; i++)
                {
                    double a = System.Math.PI * (1.0 / 6 + 2.0 / 3 * i); Vec3 P(double rad, double z) => new Vec3(rad * System.Math.Cos(a), rad * System.Math.Sin(a), z);
                    var top = P(0.66 * u, -swash - 0.18 * u); var low = P(0.60 * u, -down);
                    Rod(b, top, top + (low - top) * 0.45, 0.035 * u, 0.035 * u, Bright, 10); Rod(b, top + (low - top) * 0.40, low, 0.075 * u, 0.085 * u, Metal, 12);
                    Ball(b, top, 0.065 * u, Metal);
                }
                double at = -0.5 * System.Math.PI; Vec3 Q(double rad, double z, double side) => new Vec3(rad * System.Math.Cos(at) - side * System.Math.Sin(at), rad * System.Math.Sin(at) + side * System.Math.Cos(at), z);
                double knee = (swash + 0.2 * u + housing) / 2;
                Rod(b, Q(0.58 * u, -swash - 0.2 * u, 0), Q(0.86 * u, -knee, 0), 0.05 * u, 0.035 * u, Metal, 8); Rod(b, Q(0.86 * u, -knee, 0), Q(0.42 * u, -housing, 0), 0.035 * u, 0.05 * u, Metal, 8);
            }
            if (tower && mast - housing > 0.10)
            {
                // A tower in the plane's paint up to just under the swash plate: round in front, drawn out to the back.
                double tall = mast - housing, half = System.Math.Max(0.62 * u, System.Math.Min(0.95, fairingM)), wide = System.Math.Max(0.56 * u, half * 0.52);
                const int n = 32, rings = 7; var cuts = new List<Vec3[]>(); var mats = new List<int>();
                for (int k = 0; k <= rings + 1; k++)
                {
                    double t = System.Math.Min(1, (double)k / rings), flare = (1 - t) * (1 - t), s = 1 - 0.30 * t + 0.22 * flare * flare - (k == rings ? 0.02 : k > rings ? 0.12 : 0), z = -mast - 0.04 + (tall + 0.04) * t + (k > rings ? 0.05 * u : 0); var cut = new Vec3[n];
                    for (int i = 0; i < n; i++)
                    {
                        double a = 2 * System.Math.PI * i / n, along = System.Math.Cos(a), side = System.Math.Sin(a);
                        double back = along < 0 ? 1.45 - 0.35 * t : 0.85; // (+y is forward)
                        cut[i] = new Vec3(side * wide * s * (along < 0 ? System.Math.Sqrt(System.Math.Max(0, 1 - 0.28 * along * along)) : 1), along * half * s * back, z);
                    }
                    cuts.Add(cut); mats.Add(Paint);
                }
                b.Loft(cuts, mats); foot = housing;
            }
            // The gearbox's neck, down to the skin or into the tower.
            b.Lathe(new List<(double, double, int)> { (-housing + 0.06 * u, 0.20 * u, Metal), (-housing + 0.05 * u, 0.40 * u, Metal), (-housing, 0.46 * u, Metal), (-housing - 0.10 * u, 0.44 * u, Metal), (-System.Math.Max(foot, housing + 0.12 * u) - (tower ? 0.1 * u : 0), 0.62 * u, Metal) }, 24);
            return b.ToMesh("still");
        }

        private static void Duct(SolidMesh b, double R)
        {
            // A ring with a thick round lip on both sides, a hub fairing and the vanes that hold it (behind the blades).
            double deep = 0.30 * R; var ring = new List<(double z, double r, int mat)>();
            for (int i = 0; i <= 24; i++) { double a = System.Math.PI - 2 * System.Math.PI * i / 24, c = System.Math.Cos(a), s = System.Math.Sin(a); ring.Add((deep * System.Math.Sign(s) * System.Math.Pow(System.Math.Abs(s), 0.6), 1.125 * R + 0.11 * R * System.Math.Sign(c) * System.Math.Pow(System.Math.Abs(c), 0.55), Paint)); }
            b.Wall(ring, 48);
            b.Lathe(new List<(double, double, int)> { (-0.05 * R, 0.30 * R, Metal), (-deep * 0.9, 0.30 * R, Paint), (-deep * 1.05, 0.24 * R, Paint), (-deep * 1.15, 0.05 * R, Paint) }, 28);
            for (int i = 0; i < 9; i++) Vane(b, 2 * System.Math.PI * (i + 0.5) / 9, 0.27 * R, 1.03 * R, -deep * 0.62, 0.22 * R, 0.018 * R);
        }

        private static void Vane(SolidMesh b, double at, double from, double to, double z, double deep, double thick)
        {
            Vec3[] Cut(double r) { Vec3 P(double side, double zz) => new Vec3(r * System.Math.Cos(at) - side * System.Math.Sin(at), r * System.Math.Sin(at) + side * System.Math.Cos(at), z + zz); return new[] { P(0, deep / 2), P(thick, deep * 0.15), P(0, -deep / 2), P(-thick, deep * 0.15) }; }
            b.Loft(new[] { Cut(from), Cut(to) }, new[] { Paint, Paint });
        }

        // ---------------------------------------------------------------- the head

        /// <summary>The turning head, without the blades.</summary>
        public static MeshData? Turning(RotorDef r, double mastM)
        {
            if (r.Role == RotorDef.Notar) return null;
            var b = new SolidMesh(Metal); double u = Unit(r), R = Radius(r), root = RootM(r), c = Chord(r); int n = Blades(r), sense = Sense(r);
            if (r.Role == RotorDef.Fan)
            {
                b.Lathe(new List<(double, double, int)> { (0.135 * R, 0.07 * R, Metal), (0.125 * R, 0.15 * R, Metal), (0.085 * R, 0.24 * R, Metal), (0.03 * R, 0.29 * R, Metal), (-0.04 * R, 0.295 * R, Metal) }, 32);
                for (int i = 0; i < n; i++) { double a = Angle(r, i); Vec3 P(double x) => new Vec3(x * System.Math.Cos(a), x * System.Math.Sin(a), 0); Rod(b, P(0.27 * R), P(root + 0.02 * R), 0.035 * R, 0.022 * R, Bright, 10); }
                return b.ToMesh("head");
            }
            bool main = r.Role == RotorDef.Main; string head = Head(r); double swash = main ? Swash(u, System.Math.Max(0.05, mastM)) : 0;
            if (swash > 0) b.Lathe(new List<(double, double, int)> { (-swash + 0.07 * u, 0.30 * u, Bright), (-swash + 0.065 * u, 0.56 * u, Bright), (-swash + 0.03 * u, 0.60 * u, Bright), (-swash - 0.06 * u, 0.60 * u, Bright), (-swash - 0.095 * u, 0.56 * u, Bright), (-swash - 0.10 * u, 0.30 * u, Bright) }, 28);

            // The middle: a barrel on the mast with its nut; flat under a seesaw, two star plates, or a cap in the plane's paint over it all.
            if (head == RotorLook.Plates)
            {
                foreach (int s in new[] { 1, -1 }) b.Lathe(new List<(double, double, int)> { ((s * 0.155 + 0.035) * u, 0.40 * u, Metal), ((s * 0.155 + 0.025) * u, 0.47 * u, Metal), ((s * 0.155 - 0.025) * u, 0.47 * u, Metal), ((s * 0.155 - 0.035) * u, 0.40 * u, Metal) }, 28);
                b.Lathe(new List<(double, double, int)> { (0.36 * u, 0.09 * u, Bright), (0.34 * u, 0.16 * u, Bright), (0.25 * u, 0.17 * u, Bright), (0.245 * u, 0.25 * u, Metal), (-0.20 * u, 0.27 * u, Metal), (-0.36 * u, 0.20 * u, Metal) }, 24);
            }
            else if (head == RotorLook.Seesaw)
                b.Lathe(new List<(double, double, int)> { (0.44 * u, 0.07 * u, Bright), (0.42 * u, 0.14 * u, Bright), (0.30 * u, 0.15 * u, Bright), (0.29 * u, 0.22 * u, Metal), (0.10 * u, 0.24 * u, Metal), (-0.16 * u, 0.24 * u, Metal), (-0.30 * u, 0.19 * u, Metal) }, 24);
            else
                b.Lathe(new List<(double, double, int)> { (0.35 * u, 0.07 * u, Bright), (0.34 * u, 0.15 * u, Bright), (0.27 * u, 0.16 * u, Bright), (0.265 * u, 0.30 * u, Metal), (0.22 * u, 0.40 * u, Metal), (0.14 * u, 0.44 * u, Metal), (-0.13 * u, 0.45 * u, Metal), (-0.20 * u, 0.38 * u, Metal), (-0.34 * u, 0.22 * u, Metal) }, 28);
            if (head == RotorLook.Cap)
            {
                var dome = new List<(double z, double r, int mat)>();
                for (int i = 1; i <= 8; i++) { double t = i / 8.0; dome.Add((0.52 * u - 0.30 * u * (1 - System.Math.Sqrt(1 - 0.96 * t * t)), 1.02 * u * t, Paint)); }
                dome.Add((0.235 * u, 1.05 * u, Paint)); dome.Add((0.19 * u, 1.04 * u, Paint)); b.Lathe(dome, 40);
            }

            for (int i = 0; i < n; i++)
            {
                double a = Angle(r, i), ca = System.Math.Cos(a), sa = System.Math.Sin(a);
                // Out along the blade, towards its leading edge, up the mast.
                Vec3 P(double x, double lead, double z) => new Vec3(x * ca - lead * sense * sa, x * sa + lead * sense * ca, z);
                Vec3[] Bar(double x, double w, double h, double z = 0, double k = 0.72) => new[] { P(x, w, z + h * k), P(x, w * k, z + h), P(x, -w * k, z + h), P(x, -w, z + h * k), P(x, -w, z - h * k), P(x, -w * k, z - h), P(x, w * k, z - h), P(x, w, z - h * k) };
                double grip = 1.02 * u, rw = System.Math.Min(0.30 * c, 0.30 * u) + 0.02 * u, rh = 0.105 * u;
                if (head == RotorLook.Plates)
                {
                    foreach (int s in new[] { 1, -1 })
                    {
                        b.Loft(new[] { Bar(0.25 * u, 0.30 * u, 0.028 * u, s * 0.155 * u), Bar(0.62 * u, 0.215 * u, 0.028 * u, s * 0.155 * u), Bar(1.02 * u, 0.185 * u, 0.028 * u, s * 0.155 * u), Bar(1.12 * u, 0.12 * u, 0.026 * u, s * 0.155 * u) }, new[] { Metal, Metal, Metal, Metal });
                    }
                    foreach (double w in new[] { 0.10, -0.10 }) Rod(b, P(0.94 * u, w * u, -0.235 * u), P(0.94 * u, w * u, 0.235 * u), 0.038 * u, 0.038 * u, Bright, 8);
                    b.Loft(new[] { Bar(0.56 * u, 0.15 * u, 0.115 * u), Bar(1.04 * u, 0.155 * u, 0.115 * u) }, new[] { Rubber, Rubber });
                    grip = 0.80 * u;
                }
                else if (head == RotorLook.Seesaw)
                {
                    b.Loft(new[] { Bar(0, 0.17 * u, 0.065 * u, 0.02 * u), Bar(0.45 * u, 0.20 * u, 0.075 * u, 0.01 * u), Bar(1.10 * u, 0.15 * u, 0.065 * u) }, new[] { Metal, Metal, Metal });
                    Ball(b, P(0.02 * u, 0.25 * u, 0.16 * u), 0.075 * u, Bright);
                }
                else
                {
                    // The arm with its hinge fork, the round bearing in the fork and the boot on it.
                    b.Loft(new[] { Bar(0.34 * u, 0.24 * u, 0.13 * u), Bar(0.70 * u, 0.165 * u, 0.115 * u), Bar(0.92 * u, 0.17 * u, 0.125 * u) }, new[] { Metal, Metal, Metal });
                    Rod(b, P(0.80 * u, 0, -0.205 * u), P(0.80 * u, 0, 0.205 * u), 0.085 * u, 0.085 * u, Bright, 14);
                    Rod(b, P(0.90 * u, 0, 0), P(1.06 * u, 0, 0), 0.155 * u, 0.135 * u, Rubber, 16);
                }
                // The grip: round at the hinge, flat where it holds the blade between its two cheeks, with the bolts through them.
                double gw = 0.15 * u, hold = root + 0.30 * u, mid = (grip + root) / 2;
                b.Loft(new[] { Bar(grip, gw, 0.120 * u, 0, 0.55), Bar(grip + 0.10 * u, gw * 1.18, 0.135 * u, 0, 0.6), Bar(mid, 0.17 * u, 0.115 * u, 0, 0.66), Bar(root - 0.16 * u, rw, rh, 0, 0.8), Bar(root + 0.02 * u, rw, rh * 0.94, 0, 0.8) }, new[] { Metal, Metal, Metal, Metal, Metal });
                foreach (int s in new[] { 1, -1 }) b.Loft(new[] { Bar(root - 0.04 * u, rw * 0.96, 0.020 * u, s * 0.088 * u), Bar(hold - 0.06 * u, rw * 0.80, 0.018 * u, s * 0.082 * u), Bar(hold, rw * 0.50, 0.014 * u, s * 0.080 * u) }, new[] { Metal, Metal, Metal });
                foreach (double w in new[] { 0.52, -0.52 }) Rod(b, P(root + 0.10 * u, rw * w, -0.145 * u), P(root + 0.10 * u, rw * w, 0.145 * u), 0.034 * u, 0.034 * u, Bright, 8);
                if (head == RotorLook.Cap)   // (a smooth sleeve over the grip)
                {
                    Vec3[] Oval(double x, double w, double h) { var o = new Vec3[14]; for (int k = 0; k < 14; k++) { double t = 2 * System.Math.PI * k / 14; o[k] = P(x, w * System.Math.Cos(t), h * System.Math.Sin(t)); } return o; }
                    b.Loft(new[] { Oval(0.72 * u, 0.24 * u, 0.20 * u), Oval(1.15 * u, 0.30 * u, 0.20 * u), Oval(root - 0.1 * u, rw * 1.25, 0.15 * u), Oval(root + 0.22 * u, rw * 1.15, 0.10 * u) }, new[] { Paint, Paint, Paint, Paint });
                }
                // The pitch horn ahead of the grip; its link goes down to the swash plate (or to the spider outside a tail rotor).
                double hx = grip + 0.16 * u, hl = 0.40 * u; var horn = P(hx - 0.10 * u, hl, -0.06 * u);
                b.Loft(new[] { Bar(hx, 0.12 * u, 0.07 * u, -0.04 * u), new[] { P(hx - 0.04 * u, hl + 0.05 * u, -0.03 * u), P(hx - 0.06 * u, hl + 0.06 * u, -0.01 * u), P(hx - 0.14 * u, hl + 0.06 * u, -0.01 * u), P(hx - 0.16 * u, hl + 0.05 * u, -0.03 * u), P(hx - 0.16 * u, hl + 0.05 * u, -0.07 * u), P(hx - 0.14 * u, hl + 0.06 * u, -0.09 * u), P(hx - 0.06 * u, hl + 0.06 * u, -0.09 * u), P(hx - 0.04 * u, hl + 0.05 * u, -0.07 * u) } }, new[] { Metal, Metal });
                if (main)
                {
                    var end = swash > 0 ? P(0.60 * u, 0.36 * u, -swash - 0.01 * u) : P(0.34 * u, 0.24 * u, -System.Math.Max(0.3 * u, mastM));
                    Link(b, horn, end, u);
                    if (swash > 0) b.Loft(new[] { Bar(0.50 * u, 0.10 * u, 0.045 * u, -swash - 0.01 * u), new[] { P(0.62 * u, 0.40 * u, -swash + 0.03 * u), P(0.58 * u, 0.42 * u, -swash + 0.04 * u), P(0.52 * u, 0.34 * u, -swash + 0.04 * u), P(0.50 * u, 0.30 * u, -swash + 0.03 * u), P(0.50 * u, 0.30 * u, -swash - 0.05 * u), P(0.52 * u, 0.34 * u, -swash - 0.06 * u), P(0.58 * u, 0.42 * u, -swash - 0.06 * u), P(0.62 * u, 0.40 * u, -swash - 0.05 * u) } }, new[] { Bright, Bright });
                }
                else
                {
                    var end = P(0.52 * u, 0.30 * u, 0.58 * u); Link(b, horn, end, u);
                    Rod(b, P(0.06 * u, 0, 0.58 * u), end, 0.075 * u, 0.05 * u, Metal, 8);
                }
                // A damper from the barrel to the back of the grip.
                if (main && (head == RotorLook.Hinged))
                {
                    var from = P(0.40 * u, -0.34 * u, 0.02 * u); var to = P(grip + 0.34 * u, -0.27 * u, 0.02 * u); var way = to - from;
                    Rod(b, from, from + way * 0.62, 0.068 * u, 0.068 * u, Metal, 12); Rod(b, from + way * 0.60, to, 0.030 * u, 0.030 * u, Bright, 8); Ball(b, from, 0.085 * u, Metal); Ball(b, to, 0.062 * u, Metal);
                    b.Loft(new[] { Bar(grip + 0.34 * u, 0.06 * u, 0.045 * u, 0.02 * u), new[] { P(grip + 0.39 * u, -0.25 * u, 0.045 * u), P(grip + 0.38 * u, -0.28 * u, 0.055 * u), P(grip + 0.30 * u, -0.28 * u, 0.055 * u), P(grip + 0.29 * u, -0.25 * u, 0.045 * u), P(grip + 0.29 * u, -0.25 * u, -0.005 * u), P(grip + 0.30 * u, -0.28 * u, -0.015 * u), P(grip + 0.38 * u, -0.28 * u, -0.015 * u), P(grip + 0.39 * u, -0.25 * u, -0.005 * u) } }, new[] { Metal, Metal });
                }
            }
            if (!main) b.Lathe(new List<(double, double, int)> { (0.72 * u, 0.06 * u, Bright), (0.70 * u, 0.13 * u, Metal), (0.50 * u, 0.15 * u, Metal), (0.48 * u, 0.09 * u, Bright), (0.20 * u, 0.09 * u, Bright) }, 16);
            return b.ToMesh("head");
        }

        private static void Link(SolidMesh b, Vec3 top, Vec3 low, double u)
        {
            var w = low - top; Ball(b, top, 0.058 * u, Metal); Ball(b, low, 0.058 * u, Metal);
            Rod(b, top, low, 0.028 * u, 0.028 * u, Bright, 8); Rod(b, top + w * 0.28, top + w * 0.72, 0.045 * u, 0.045 * u, Metal, 10);
        }

        // ---------------------------------------------------------------- the blades

        /// <summary>All blades at rest, hanging a little under their own weight.</summary>
        public static MeshData? BladeSet(RotorDef r)
        {
            if (r.Role == RotorDef.Notar) return null;
            var b = new SolidMesh(Skin); for (int i = 0, n = Blades(r); i < n; i++) OneBlade(b, r, Angle(r, i), RestDroop(r), 0, 2);
            return b.ToMesh("blades");
        }

        /// <summary>One blade along +x without its droop; from and to (shares of the radius) cut a piece out of it for a game rotor that bends in pieces.</summary>
        public static MeshData? Blade(RotorDef r, double from = 0, double to = 2)
        {
            if (r.Role == RotorDef.Notar) return null;
            var b = new SolidMesh(Skin); OneBlade(b, r, 0, 0, from, to); return b.ToMesh("blade");
        }

        private static double RestDroop(RotorDef r) => r.Role == RotorDef.Main ? System.Math.Max(0, System.Math.Min(8, LookOf(r).DroopDeg)) : 0;

        /// <summary>How much lower than the hub a resting blade is, x m from the axis.</summary>
        public static double DroopAt(RotorDef r, double x) { double R = Radius(r), from = 0.9 * Unit(r), t = System.Math.Max(0, (x - from) / System.Math.Max(0.1, R - from)); return R * System.Math.Tan(RestDroop(r) * System.Math.PI / 180) * (0.25 * t + 0.75 * t * t); }

        // A section's outline: along the chord from the quarter point (+ to the leading edge, share of the chord), and its height (share of the thickness).
        private static readonly double[][] Cut = { new[] { 0.25, 0.0 }, new[] { 0.235, 0.22 }, new[] { 0.19, 0.40 }, new[] { 0.10, 0.54 }, new[] { -0.05, 0.60 }, new[] { -0.28, 0.46 }, new[] { -0.54, 0.22 }, new[] { -0.75, 0.03 }, new[] { -0.75, -0.02 }, new[] { -0.54, -0.11 }, new[] { -0.28, -0.24 }, new[] { -0.05, -0.36 }, new[] { 0.10, -0.38 }, new[] { 0.19, -0.31 }, new[] { 0.235, -0.18 } };

        private static void OneBlade(SolidMesh b, RotorDef r, double a, double droopDeg, double from, double to)
        {
            var look = LookOf(r); double R = Radius(r), c = Chord(r), root = RootM(r), sense = Sense(r), thin = System.Math.Max(0.4, System.Math.Min(1.2, look.TipChordPct / 100)); bool main = r.Role == RotorDef.Main, fan = r.Role == RotorDef.Fan;
            double paintFrom = Rgb(look.TipColor) == null || fan ? 9 : 1 - System.Math.Max(0.045, System.Math.Min(0.14, 0.16 / R));
            string tip = fan ? RotorLook.Square : look.Tip; double bend = tip == RotorLook.Square ? 0.985 : tip == RotorLook.Wide ? 0.86 : tip == RotorLook.Rounded ? 0.95 : 0.93;
            // Place along the radius, chord and thickness (shares), how far the leading edge moves forward (share of the chord).
            (double chord, double thick, double lead) At(double x)
            {
                double s = (x - root / R) / (1 - root / R), plan = 1 + (thin - 1) * System.Math.Max(0, s), thick = (fan ? 0.10 : 0.155 - 0.045 * s), lead = 0;
                if (!fan && s < 0.10) { double k = System.Math.Max(0, s / 0.10); k = k * k * (3 - 2 * k); plan *= 0.52 + 0.48 * k; thick = thick / (0.52 + 0.48 * k) * (1 + 0.35 * (1 - k)); }
                double t = System.Math.Max(0, (x - bend) / (1 - bend));
                if (tip == RotorLook.Swept && t > 0) { plan *= 1 - 0.38 * t; lead = -0.62 * t; }
                else if (tip == RotorLook.Rounded && t > 0) { double k = System.Math.Sqrt(System.Math.Max(0.02, 1 - t * t)); plan *= k; lead = -0.10 * (1 - k); }
                else if (tip == RotorLook.Wide && t > 0) { double grow = System.Math.Min(1, t / 0.3), end = System.Math.Max(0, (t - 0.55) / 0.45); grow = grow * grow * (3 - 2 * grow); plan *= (1 + 0.28 * grow) * System.Math.Sqrt(System.Math.Max(0.06, 1 - 0.9 * end * end)); lead = 0.16 * grow - 0.55 * end * end; }
                return (plan * c, thick, lead);
            }
            var xs = new SortedSet<double> { root / R };
            foreach (double s in new[] { 0.03, 0.065, 0.10, 0.22, 0.36, 0.50, 0.64, 0.78, 0.90 }) { double x = root / R + s * (1 - root / R); if (x < bend - 0.01) xs.Add(x); }
            foreach (double t in tip == RotorLook.Square ? new[] { 0.0, 1 } : tip == RotorLook.Swept ? new[] { 0.0, 0.5, 1 } : new[] { 0.0, 0.15, 0.3, 0.5, 0.7, 0.85, 0.95, 1 }) xs.Add(bend + t * (1 - bend));
            if (paintFrom < 1) { xs.Add(paintFrom); xs.Add(paintFrom - 0.0008); }
            if (main) { xs.Add(0.60); xs.Add(0.601); }
            if (from > root / R) xs.Add(from); if (to < 1) xs.Add(to);
            double ca = System.Math.Cos(a), sa = System.Math.Sin(a), twist = main ? -9 : -7, set = main ? 3.5 : fan ? 32 : 9;
            var cuts = new List<Vec3[]>(); var at = new List<double>();
            foreach (double x in xs)
            {
                if (x < from - 1e-9 || x > to + 1e-9) continue;
                var (ch, th, lead) = At(x); double pitch = (set + twist * (x - 0.75)) * System.Math.PI / 180, cp = System.Math.Cos(pitch), sp = System.Math.Sin(pitch), m = x * R, drop = droopDeg > 0 ? DroopAt(r, m) : 0;
                var cut = new Vec3[Cut.Length];
                for (int k = 0; k < Cut.Length; k++)
                {
                    double along = Cut[k][0] * ch + lead * c, up = Cut[k][1] * th * ch, s = (along * cp - up * sp) * sense, z = along * sp + up * cp - drop;
                    cut[k] = new Vec3(m * ca - s * sa, m * sa + s * ca, z);
                }
                cuts.Add(cut); at.Add(x);
            }
            if (cuts.Count < 2) return;
            // The leading edge wears a strip of metal on the outer half, the end its colour.
            b.Loft(cuts, (i, k) => at[i] >= paintFrom - 1e-9 ? Tips : main && at[i] >= 0.6005 && (k == 0 || k == Cut.Length - 1 || k == 1 || k == Cut.Length - 2) ? Edge : Skin);
        }

        // ---------------------------------------------------------------- rods and balls

        private static void Rod(SolidMesh b, Vec3 from, Vec3 to, double r0, double r1, int mat, int sides)
        {
            var z = (to - from).Normalized; if (z.LengthSquared < 0.5) return;
            var x = Vec3.Cross(System.Math.Abs(z.Z) > 0.9 ? new Vec3(1, 0, 0) : new Vec3(0, 0, 1), z).Normalized; var y = Vec3.Cross(z, x);
            Vec3[] Ring(Vec3 at, double rad) { var p = new Vec3[sides]; for (int i = 0; i < sides; i++) { double a = 2 * System.Math.PI * i / sides; p[i] = at + x * (rad * System.Math.Cos(a)) + y * (rad * System.Math.Sin(a)); } return p; }
            b.Loft(new[] { Ring(from, r0), Ring(to, r1) }, new[] { mat, mat });
        }

        private static void Ball(SolidMesh b, Vec3 at, double rad, int mat)
        {
            var cuts = new List<Vec3[]>(); var mats = new List<int>();
            for (int k = 0; k <= 6; k++)
            {
                double t = System.Math.PI * (0.06 + 0.88 * k / 6), ring = rad * System.Math.Sin(t); var p = new Vec3[10];
                for (int i = 0; i < 10; i++) { double a = 2 * System.Math.PI * i / 10; p[i] = at + new Vec3(ring * System.Math.Cos(a), ring * System.Math.Sin(a), rad * System.Math.Cos(t)); }
                cuts.Add(p); mats.Add(mat);
            }
            b.Loft(cuts, mats);
        }
    }
}
