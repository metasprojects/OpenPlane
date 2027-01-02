namespace OpenPlane.Core.Design
{
    /// <summary>
    /// The shape of a wing seen from its tip, besides its thickness: how much its middle line is curved (camber), where, and
    /// whether its nose is round or sharp. A wing without one has the plain symmetric section every plane had before 0.2.4.
    /// The lines are the NACA four-digit ones; the numbers follow from them by thin-aerofoil theory.
    /// </summary>
    public sealed class WingSection
    {
        public const double MostCamber = 0.09;

        /// <summary>Height of the middle line's curve as a share of the chord (0.02 is a light plane's); negative curves it down.</summary>
        public double Camber { get; set; }
        /// <summary>Where the curve is highest, as a share of the chord from the nose.</summary>
        public double CamberAt { get; set; } = 0.4;
        /// <summary>Turns the back of the middle line up again (share of the chord): a tailless plane's wing balances itself with it.</summary>
        public double Reflex { get; set; }
        public bool ShouldSerializeReflex() => Reflex != 0;
        /// <summary>A sharp-nosed lens instead of a round nose: less drag past the speed of sound, an earlier stall.</summary>
        public bool Sharp { get; set; }
        public bool ShouldSerializeSharp() => Sharp;
        /// <summary>Thickness at the tip as a share of the chord there; null is the same as at the root.</summary>
        public double? TipThickness { get; set; }
        /// <summary>Camber at the tip; null is the same as at the root.</summary>
        public double? TipCamber { get; set; }
        public bool ShouldSerializeTipCamber() => TipCamber.HasValue;
        /// <summary>The camber halfway out: what counts for the panel's lift.</summary>
        internal double MeanCamber => TipCamber is double t ? (Camber + t) / 2 : Camber;

        public bool IsPlain => Camber == 0 && Reflex == 0 && !Sharp && TipThickness == null && TipCamber == null;

        /// <summary>The section with every number in range; null when it is the plain one.</summary>
        public static WingSection? Of(WingSection? s)
        {
            if (s == null) return null;
            double In(double v, double lo, double hi, double other) => double.IsNaN(v) || double.IsInfinity(v) ? other : System.Math.Max(lo, System.Math.Min(hi, v));
            var r = new WingSection
            {
                Camber = In(s.Camber, -MostCamber, MostCamber, 0), CamberAt = In(s.CamberAt, 0.15, 0.8, 0.4), Reflex = In(s.Reflex, 0, 0.03, 0),
                Sharp = s.Sharp, TipThickness = s.TipThickness == null ? (double?)null : In(s.TipThickness.Value, 0.02, 0.3, 0.1),
                TipCamber = s.TipCamber == null ? (double?)null : In(s.TipCamber.Value, -MostCamber, MostCamber, 0),
            };
            return r.IsPlain ? null : r;
        }

        /// <summary>Height of the middle line over the chord line at x (0 nose, 1 end), as a share of the chord.</summary>
        public double Line(double x) => Line(x, Camber);
        /// <summary>The same with the camber at some place along the panel.</summary>
        public double Line(double x, double camber)
        {
            double p = CamberAt, y = x < p ? camber / (p * p) * (2 * p * x - x * x) : camber / ((1 - p) * (1 - p)) * (1 - 2 * p + 2 * p * x - x * x);
            return y - Reflex * Back(x);
        }

        /// <summary>How steeply the middle line rises at x.</summary>
        public double Slope(double x) => Slope(x, Camber);
        public double Slope(double x, double camber)
        {
            double p = CamberAt, k = x < p ? 2 * camber / (p * p) * (p - x) : 2 * camber / ((1 - p) * (1 - p)) * (p - x);
            return k - Reflex * BackSlope(x);
        }

        // The reflex: a dip over the last half of the chord, level where it starts and back on the chord line at the end.
        private static double Back(double x) { if (x <= 0.5) return 0; double t = (x - 0.5) * 2; return 6.75 * t * t * (1 - t); }
        private static double BackSlope(double x) { if (x <= 0.5) return 0; double t = (x - 0.5) * 2; return 13.5 * (2 * t - 3 * t * t); }

        /// <summary>The angle of attack (radians) at which the section stops lifting: below zero for a cambered one.</summary>
        public double ZeroLiftAngle()
        {
            const int n = 180; double sum = 0;
            for (int i = 0; i < n; i++) { double a = System.Math.PI * (i + 0.5) / n; sum += Slope((1 - System.Math.Cos(a)) / 2, MeanCamber) * (System.Math.Cos(a) - 1); }
            return -sum / n;
        }

        /// <summary>What the section adds to the most lift a wing can give (its lift coefficient at the stall).</summary>
        public double MoreLift() => System.Math.Max(-0.4, System.Math.Min(0.45, 5 * MeanCamber)) - (Sharp ? 0.2 : 0);

        /// <summary>A wing's lift direction with its section's camber in it: turned nose-up by the angle the camber is worth.</summary>
        public static double[] LiftUp(WingPanel w)
        {
            // (A fin's camber is only looks: it would push the plane sideways all the time.)
            if (w.Section == null || w.Section.MeanCamber == 0 && w.Section.Reflex == 0 || System.Math.Abs(w.Up[0]) > System.Math.Abs(w.Up[1])) return w.Up;
            double a = -w.Section.ZeroLiftAngle();
            var up = Math.Vec3.FromArray(w.Up).Normalized;
            var ahead = (Math.Vec3.FromArray(w.RootLeading) - Math.Vec3.FromArray(w.RootTrailing)) + (Math.Vec3.FromArray(w.TipLeading) - Math.Vec3.FromArray(w.TipTrailing));
            ahead -= up * Math.Vec3.Dot(ahead, up);
            if (ahead.LengthSquared < 1e-12) return w.Up;
            return (up * System.Math.Cos(a) - ahead.Normalized * System.Math.Sin(a)).ToArray();
        }

        public static bool Same(WingSection? a, WingSection? b)
            => a == null || b == null ? a == b : a.Camber == b.Camber && a.CamberAt == b.CamberAt && a.Reflex == b.Reflex && a.Sharp == b.Sharp && a.TipThickness == b.TipThickness && a.TipCamber == b.TipCamber;
        public static WingSection? Copy(WingSection? s) => s == null ? null : (WingSection)s.MemberwiseClone();
    }
}
