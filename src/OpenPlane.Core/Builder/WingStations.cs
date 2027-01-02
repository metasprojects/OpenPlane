using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;

namespace OpenPlane.Core.Builder
{
    /// <summary>
    /// A point along a wing with its own depth, place, twist and section. What is null follows the straight line between the
    /// wing's root and tip, so a new point changes nothing until it is moved.
    /// </summary>
    public sealed class WingStation
    {
        /// <summary>How far out along the span (percent).</summary>
        public double AtPct { get; set; } = 50;
        /// <summary>The wing's depth there, front to back (m).</summary>
        public double? Chord { get; set; }
        public bool ShouldSerializeChord() => Chord.HasValue;
        /// <summary>How far the front edge sits behind the straight line from root to tip (m; negative is ahead of it).</summary>
        public double Back { get; set; }
        public bool ShouldSerializeBack() => Back != 0;
        /// <summary>How far it stands above that line (m; for a fin: outwards).</summary>
        public double Rise { get; set; }
        public bool ShouldSerializeRise() => Rise != 0;
        /// <summary>Twist against the root (degrees; positive is nose-up).</summary>
        public double? TwistDeg { get; set; }
        public bool ShouldSerializeTwistDeg() => TwistDeg.HasValue;
        public double? ThicknessRatio { get; set; }
        public bool ShouldSerializeThicknessRatio() => ThicknessRatio.HasValue;
        /// <summary>Camber of the section there, as <see cref="WingSection.Camber"/>.</summary>
        public double? Camber { get; set; }
        public bool ShouldSerializeCamber() => Camber.HasValue;
    }

    /// <summary>Works out where a wing with <see cref="WingSpec.Stations"/> is cut into panels. wingstations.js does the same for the builder's view; a test compares the two.</summary>
    public static class WingStations
    {
        /// <summary>Points closer together than this (share of the span) count as one.</summary>
        public const double Least = 0.004;
        public const int Most = 12;

        /// <summary>One place across the wing: its front and back edge there, and its section.</summary>
        public sealed class Cut
        {
            public double S, Twist, Thick, Camber;
            public Vec3 Lead, Trail;
            /// <summary>The wing folds here.</summary>
            public bool Hinge;

            internal double[] Numbers => new[] { Lead.X, Lead.Y, Lead.Z, Trail.X, Trail.Y, Trail.Z, Twist, Thick, Camber };
            internal static Cut Of(double s, double[] v) => new Cut { S = s, Lead = new Vec3(v[0], v[1], v[2]), Trail = new Vec3(v[3], v[4], v[5]), Twist = v[6], Thick = v[7], Camber = v[8] };
        }

        private static bool Turns(WingSpec w) => w.Moving != null && !string.IsNullOrEmpty(w.Moving.Type) && w.Moving.Type != "none";

        /// <summary>Whether the wing's points count: one that turns as a whole, or tilts with its propellers, stays in one piece.</summary>
        public static bool Has(WingSpec w) => w.Kind == WingSpec.WingKind && w.Stations != null && w.Stations.Any(s => s != null) && !Turns(w) && (w.TiltFrom == null || w.Vertical);

        private static double In(double v, double lo, double hi, double other) => double.IsNaN(v) || double.IsInfinity(v) ? other : System.Math.Max(lo, System.Math.Min(hi, v));

        /// <summary>The places from root to tip; just those two for a wing without points of its own.</summary>
        public static List<Cut> Cuts(WingSpec w, (Vec3 rootLE, Vec3 rootTE, Vec3 tipLE, Vec3 tipTE, Vec3 up) plan)
        {
            var (rl, rt, tl, tt, _) = plan; var sec = WingSection.Of(w.Section);
            double thick = In(w.ThicknessRatio, 0.02, 0.3, 0.12), thickTip = sec?.TipThickness ?? thick, camber = sec?.Camber ?? 0, camberTip = sec?.TipCamber ?? camber;
            Cut End(double s, Vec3 l, Vec3 t) => new Cut { S = s, Lead = l, Trail = t, Twist = s * w.TwistDeg, Thick = thick + (thickTip - thick) * s, Camber = camber + (camberTip - camber) * s };
            var cuts = new List<Cut> { End(0, rl, rt) };
            if (!Has(w)) { cuts.Add(End(1, tl, tt)); return cuts; }
            const double deg = System.Math.PI / 180;
            double theta = (w.Vertical ? 90 - w.DihedralDeg : w.DihedralDeg) * deg;
            var u0 = new Vec3(-System.Math.Sin(theta), System.Math.Cos(theta), 0); var c0 = new Vec3(0, 0, -1);
            foreach (var p in w.Stations!.Where(p => p != null).OrderBy(p => In(p.AtPct, 0, 100, 50)).Take(Most))
            {
                double s = In(p.AtPct, 0, 100, 50) / 100;
                if (s < cuts[cuts.Count - 1].S + Least || s > 1 - Least) continue;
                var c = End(s, Vec3.Lerp(rl, tl, s), Vec3.Lerp(rt, tt, s)); var move = c0 * In(p.Back, -30, 30, 0) + u0 * In(p.Rise, -30, 30, 0);
                double depth = (c.Trail - c.Lead).Length;
                c.Lead += move; c.Trail += move;
                if (p.Chord != null || p.TwistDeg != null)
                {
                    if (p.TwistDeg != null) c.Twist = In(p.TwistDeg.Value, -30, 30, 0);
                    double it = (w.IncidenceDeg + c.Twist) * deg;
                    c.Trail = c.Lead + (c0 * System.Math.Cos(it) - u0 * System.Math.Sin(it)) * (p.Chord != null ? In(p.Chord.Value, 0.02, 60, depth) : depth);
                }
                if (p.ThicknessRatio != null) c.Thick = In(p.ThicknessRatio.Value, 0.02, 0.3, c.Thick);
                if (p.Camber != null) c.Camber = In(p.Camber.Value, -WingSection.MostCamber, WingSection.MostCamber, c.Camber);
                cuts.Add(c);
            }
            cuts.Add(End(1, tl, tt));
            var at = w.Curved && cuts.Count > 2 ? Smooth(cuts) : Straight(cuts);
            if (w.Curved && cuts.Count > 2)
                for (int i = cuts.Count - 2; i >= 0; i--)
                {
                    double a = cuts[i].S, b = cuts[i + 1].S; int n = Slices(b - a);
                    for (int k = n - 1; k >= 1; k--) cuts.Insert(i + 1, Cut.Of(a + (b - a) * k / n, at(a + (b - a) * k / n)));
                }
            if (w.Fold != null && !w.Vertical && !(w.Swing != null && w.Swing.SweptDeg > 0))
            {
                double s = WingFold.SafeAt(w.Fold.At); int near = cuts.FindIndex(c => System.Math.Abs(c.S - s) < 0.02 && c.S > 0 && c.S < 1);
                if (near < 0) { near = cuts.FindIndex(c => c.S > s); cuts.Insert(near, Cut.Of(s, at(s))); }
                cuts[near].Hinge = true;
            }
            return cuts;
        }

        /// <summary>How many straight pieces a rounded stretch is made of: enough to look round, few enough to stay a sturdy wing in the game.</summary>
        private static int Slices(double width) => width >= 0.3 ? 3 : width >= 0.12 ? 2 : 1;

        private static System.Func<double, double[]> Straight(List<Cut> cuts)
        {
            var list = cuts.ToList();
            return s =>
            {
                int i = 0; while (i + 2 < list.Count && s > list[i + 1].S) i++;
                double t = (s - list[i].S) / (list[i + 1].S - list[i].S); var a = list[i].Numbers; var b = list[i + 1].Numbers;
                return a.Select((v, k) => v + (b[k] - v) * t).ToArray();
            };
        }

        /// <summary>A curve through every point that never swings past one (Fritsch and Carlson's monotone cubic).</summary>
        private static System.Func<double, double[]> Smooth(List<Cut> cuts)
        {
            var x = cuts.Select(c => c.S).ToArray(); var y = cuts.Select(c => c.Numbers).ToArray(); int n = x.Length, m = y[0].Length;
            var d = Enumerable.Range(0, n).Select(_ => new double[m]).ToArray();
            for (int k = 0; k < m; k++)
            {
                double H(int i) => x[i + 1] - x[i]; double Del(int i) => (y[i + 1][k] - y[i][k]) / H(i);
                for (int i = 1; i + 1 < n; i++)
                {
                    double a = Del(i - 1), b = Del(i), w1 = 2 * H(i) + H(i - 1), w2 = H(i) + 2 * H(i - 1);
                    d[i][k] = a * b <= 0 ? 0 : (w1 + w2) / (w1 / a + w2 / b);
                }
                double Edge(double h0, double h1, double d0, double d1)
                {
                    double e = ((2 * h0 + h1) * d0 - h0 * d1) / (h0 + h1);
                    return e * d0 <= 0 ? 0 : d0 * d1 <= 0 && System.Math.Abs(e) > 3 * System.Math.Abs(d0) ? 3 * d0 : e;
                }
                d[0][k] = Edge(H(0), H(1), Del(0), Del(1)); d[n - 1][k] = Edge(H(n - 2), H(n - 3), Del(n - 2), Del(n - 3));
            }
            return s =>
            {
                int i = 0; while (i + 2 < n && s > x[i + 1]) i++;
                double h = x[i + 1] - x[i], t = (s - x[i]) / h, t2 = t * t, t3 = t2 * t;
                return Enumerable.Range(0, m).Select(k => (2 * t3 - 3 * t2 + 1) * y[i][k] + (t3 - 2 * t2 + t) * h * d[i][k] + (3 * t2 - 2 * t3) * y[i + 1][k] + (t3 - t2) * h * d[i + 1][k]).ToArray();
            };
        }

        /// <summary>The section of the piece between two places.</summary>
        public static WingSection? Between(WingSection? s, Cut a, Cut b)
        {
            var r = WingSection.Copy(s) ?? new WingSection();
            r.Camber = a.Camber; r.TipCamber = System.Math.Abs(b.Camber - a.Camber) > 1e-9 ? b.Camber : (double?)null;
            r.TipThickness = System.Math.Abs(b.Thick - a.Thick) > 1e-9 ? b.Thick : (double?)null;
            return WingSection.Of(r);
        }

        /// <summary>The upper side's direction for the piece between two places: square to its own front edge as seen from ahead.</summary>
        public static Vec3 Up(WingSpec w, Cut a, Cut b)
        {
            var along = b.Lead - a.Lead; double theta = System.Math.Atan2(along.Y, along.X), inc = w.IncidenceDeg * System.Math.PI / 180;
            return (new Vec3(-System.Math.Sin(theta), System.Math.Cos(theta), 0) * System.Math.Cos(inc) + new Vec3(0, 0, -1) * System.Math.Sin(inc)).Normalized;
        }
    }
}
