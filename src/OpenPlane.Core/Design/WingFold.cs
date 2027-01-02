using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Math;

namespace OpenPlane.Core.Design
{
    /// <summary>A folding wing, as carrier planes have: the outer part turns up on a hinge along the chord when the plane is parked.</summary>
    public sealed class FoldDef
    {
        /// <summary>Where the hinge is: the share of the panel's span from its root (0.2 to 0.9).</summary>
        public double At { get; set; } = 0.6;
        /// <summary>How far the outer part turns up (degrees, 10 to 170).</summary>
        public double AngleDeg { get; set; } = 120;
        public FoldDef Clone() => new FoldDef { At = At, AngleDeg = AngleDeg };
    }

    public static class WingFold
    {
        public static double SafeAt(double at) => double.IsNaN(at) ? 0.6 : System.Math.Max(0.2, System.Math.Min(0.9, at));
        public static double SafeAngle(double deg) => double.IsNaN(deg) ? 120 : System.Math.Max(10, System.Math.Min(170, deg));

        /// <summary>A panel cut across at a share of its span: the part that stays and the part that folds, each with its own
        /// lengths of the control surfaces. Together they are the same wing.</summary>
        public static (WingPanel inner, WingPanel outer) Split(WingPanel p, double at, double deg)
        {
            at = SafeAt(at);
            var a = Vec3.FromArray(Between(p.RootLeading, p.TipLeading, at));
            var b = Vec3.FromArray(Between(p.RootTrailing, p.TipTrailing, at));
            var across = Vec3.Cross(b - a, Vec3.FromArray(p.Up)).Normalized;
            if (Vec3.Dot(across, Vec3.FromArray(p.TipLeading) - a) < 0) across = across * -1;
            double Past(double[] q) => Vec3.Dot(across, Vec3.FromArray(q) - a);

            var inner = Part(p, 0, at); var outer = Part(p, at, 1);
            outer.FoldDeg = SafeAngle(deg);
            foreach (var s in p.Surfaces)
            {
                double r = Past(s.RootLeading), t = Past(s.TipLeading);
                double cut = t <= 1e-6 ? 1 : r >= -1e-6 ? 0 : r / (r - t);
                if (cut > 0.002) inner.Surfaces.Add(Part(s, 0, cut > 0.998 ? 1 : cut));
                if (cut < 0.998) outer.Surfaces.Add(Part(s, cut < 0.002 ? 0 : cut, 1));
            }
            return (inner, outer);
        }

        /// <summary>
        /// The panels that are two lengths of one wing (cut where it folds, or where its tilting part begins), and that wing in
        /// one piece. The balance is worked out for the wing as a whole, so that cutting it never changes how the plane flies.
        /// </summary>
        public static IEnumerable<(int inner, int outer, WingPanel whole)> Cuts(IList<WingPanel> wings)
        {
            bool Meet(double[] a, double[] b) => (Vec3.FromArray(a) - Vec3.FromArray(b)).Length < 1e-3;
            for (int o = 0; o < wings.Count; o++)
            {
                var outer = wings[o];
                if (!outer.FoldDeg.HasValue && outer.TiltPivot == null) continue;
                for (int i = 0; i < wings.Count; i++)
                {
                    var inner = wings[i];
                    if (i == o || !Meet(inner.TipLeading, outer.RootLeading) || !Meet(inner.TipTrailing, outer.RootTrailing)) continue;
                    if (Bends(inner, outer)) break;   // (a wing with points of its own: each length is a wing piece like any other)
                    var whole = new WingPanel
                    {
                        ItemId = inner.ItemId, Side = inner.Side, RootLeading = inner.RootLeading, RootTrailing = inner.RootTrailing, TipLeading = outer.TipLeading, TipTrailing = outer.TipTrailing,
                        Up = inner.Up, ThicknessRatio = inner.ThicknessRatio, Surfaces = inner.Surfaces.ToList(),
                    };
                    foreach (var s in outer.Surfaces)
                    {
                        int at = whole.Surfaces.FindIndex(x => x.Role == s.Role && x.Edge == s.Edge && Meet(x.TipLeading, s.RootLeading) && Meet(x.TipTrailing, s.RootTrailing));
                        if (at < 0) { whole.Surfaces.Add(s); continue; }
                        var x0 = whole.Surfaces[at];
                        whole.Surfaces[at] = new SurfaceDef { Role = s.Role, Edge = s.Edge, RootLeading = x0.RootLeading, RootTrailing = x0.RootTrailing, TipLeading = s.TipLeading, TipTrailing = s.TipTrailing };
                    }
                    yield return (i, o, whole);
                    break;
                }
            }
        }

        /// <summary>Whether the edges turn where two lengths meet, so they aren't one straight wing.</summary>
        private static bool Bends(WingPanel i, WingPanel o)
        {
            bool Edge(double[] a, double[] m, double[] b)
            {
                Vec3 x = Vec3.FromArray(b) - Vec3.FromArray(a), y = Vec3.FromArray(m) - Vec3.FromArray(a);
                return (y - x * (Vec3.Dot(x, y) / System.Math.Max(1e-9, x.LengthSquared))).Length > 0.01;
            }
            return Edge(i.RootLeading, i.TipLeading, o.TipLeading) || Edge(i.RootTrailing, i.TipTrailing, o.TipTrailing);
        }

        private static double[] Between(double[] a, double[] b, double t)
            => t <= 0 ? (double[])a.Clone() : t >= 1 ? (double[])b.Clone() : a.Select((v, i) => v + (b[i] - v) * t).ToArray();

        private static PaintPatch? Between(PaintPatch? p, double t0, double t1)
        {
            double[]? Side(double[]? r) => r == null ? null : new[] { r[0] + (r[2] - r[0]) * t0, r[1], r[0] + (r[2] - r[0]) * t1, r[3] };
            return p == null ? null : new PaintPatch { Top = Side(p.Top), Under = Side(p.Under) };
        }

        private static WingPanel Part(WingPanel p, double t0, double t1)
        {
            var section = WingSection.Copy(p.Section);
            double thick = p.ThicknessRatio, tip = section?.TipThickness ?? thick;
            if (section?.TipThickness != null) section.TipThickness = thick + (tip - thick) * t1;
            if (section?.TipCamber is double far) { double near = section.Camber; section.Camber = near + (far - near) * t0; section.TipCamber = near + (far - near) * t1; }
            return new WingPanel
            {
                Name = p.Name, SourcePartId = p.SourcePartId, ItemId = p.ItemId, Side = p.Side,
                RootLeading = Between(p.RootLeading, p.TipLeading, t0), RootTrailing = Between(p.RootTrailing, p.TipTrailing, t0),
                TipLeading = Between(p.RootLeading, p.TipLeading, t1), TipTrailing = Between(p.RootTrailing, p.TipTrailing, t1),
                Up = (double[])p.Up.Clone(), RootTwistDeg = p.RootTwistDeg + (p.TipTwistDeg - p.RootTwistDeg) * t0, TipTwistDeg = p.RootTwistDeg + (p.TipTwistDeg - p.RootTwistDeg) * t1,
                ThicknessRatio = thick + (tip - thick) * t0, Section = section, FuelTank = p.FuelTank, HoldsG = p.HoldsG, Material = p.Material, Paint = Between(p.Paint, t0, t1),
            };
        }

        private static SurfaceDef Part(SurfaceDef s, double t0, double t1) => new SurfaceDef
        {
            SourcePartId = s.SourcePartId, ItemId = s.ItemId, Role = s.Role, Edge = s.Edge,
            RootLeading = Between(s.RootLeading, s.TipLeading, t0), RootTrailing = Between(s.RootTrailing, s.TipTrailing, t0),
            TipLeading = Between(s.RootLeading, s.TipLeading, t1), TipTrailing = Between(s.RootTrailing, s.TipTrailing, t1),
            MinDeg = s.MinDeg, MaxDeg = s.MaxDeg, ServoDegPerSec = s.ServoDegPerSec, Material = s.Material, Paint = Between(s.Paint, t0, t1),
            Inputs = s.Inputs.Select(i => new InputLink { Axis = i.Axis, Gain = i.Gain }).ToList(),
        };

        /// <summary>The hinge of a folding part: a point on it and its direction, such that a positive turn (Unity's way round) lifts the tip.</summary>
        public static (Vec3 at, Vec3 axis) Hinge(WingPanel outer)
        {
            var a = Vec3.FromArray(outer.RootLeading); var b = Vec3.FromArray(outer.RootTrailing);
            var axis = (a - b).Normalized;
            if (Vec3.Dot(Vec3.Cross(axis, Vec3.FromArray(outer.TipLeading) - a), Vec3.FromArray(outer.Up)) < 0) axis = axis * -1;
            return ((a + b) * 0.5, axis);
        }

        /// <summary>For each panel that goes up with a folding wing, the panel whose root is the hinge: that one itself and every length further out on it.</summary>
        public static Dictionary<int, int> Beyond(IList<WingPanel> wings)
        {
            var r = new Dictionary<int, int>(); bool Meet(double[] a, double[] b) => (Vec3.FromArray(a) - Vec3.FromArray(b)).Length < 1e-3;
            for (int h = 0; h < wings.Count; h++)
            {
                if (!wings[h].FoldDeg.HasValue) continue;
                r[h] = h;
                for (int at = h; at >= 0;)
                {
                    int next = -1;
                    for (int i = 0; i < wings.Count && next < 0; i++)
                        if (!r.ContainsKey(i) && !wings[i].FoldDeg.HasValue && Meet(wings[at].TipLeading, wings[i].RootLeading) && Meet(wings[at].TipTrailing, wings[i].RootTrailing)) next = i;
                    if (next >= 0) r[next] = h;
                    at = next;
                }
            }
            return r;
        }

        /// <summary>A point of the folding part where it is with the wing folded.</summary>
        public static Vec3 Folded(WingPanel outer, double[] point)
        {
            var (at, axis) = Hinge(outer);
            var v = Vec3.FromArray(point) - at;
            double a = (outer.FoldDeg ?? 0) * System.Math.PI / 180;
            return at + v * System.Math.Cos(a) + Vec3.Cross(axis, v) * System.Math.Sin(a) + axis * (Vec3.Dot(axis, v) * (1 - System.Math.Cos(a)));
        }

        /// <summary>How wide the wings are with the outer parts folded (m), tip to tip; null when nothing folds.</summary>
        public static double? FoldedWidth(AircraftDesign d)
        {
            if (!d.Wings.Any(w => w.FoldDeg.HasValue)) return null;
            double most = 0; var up = Beyond(d.Wings);
            for (int i = 0; i < d.Wings.Count; i++)
            {
                var w = d.Wings[i];
                foreach (var q in new[] { w.RootLeading, w.RootTrailing, w.TipLeading, w.TipTrailing })
                    most = System.Math.Max(most, System.Math.Abs(up.TryGetValue(i, out int on) ? Folded(d.Wings[on], q).X : q[0]));
            }
            return 2 * most;
        }
    }
}
