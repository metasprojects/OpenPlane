using System.Collections.Generic;
using System.Linq;

namespace OpenPlane.Core.Design
{
    /// <summary>
    /// A swing wing (variable sweep): the panel turns back about a pivot (around the plane's up axis), from its drawn position
    /// (forward) to <see cref="SweptDeg"/> more sweep. Saved on each panel; the left panel's pivot is the right one's mirror.
    /// </summary>
    public sealed class SwingDef
    {
        public const string Auto = "auto";
        public const string Manual = "manual";

        /// <summary>The pivot (aircraft space), usually in the wing glove near the root.</summary>
        public double[] Pivot { get; set; } = new double[3];
        /// <summary>How much further back the panel sweeps when fully swept (degrees).</summary>
        public double SweptDeg { get; set; } = 40;
        /// <summary>"auto": by speed (forward below <see cref="ForwardMach"/>, fully swept above <see cref="SweptMach"/>);
        /// "manual": the pilot sweeps it.</summary>
        public string Mode { get; set; } = Auto;
        public double ForwardMach { get; set; } = 0.6;
        public double SweptMach { get; set; } = 0.9;

        public SwingDef Clone() => new SwingDef { Pivot = (double[])Pivot.Clone(), SweptDeg = SweptDeg, Mode = Mode, ForwardMach = ForwardMach, SweptMach = SweptMach };
    }

    public static class SwingWing
    {
        /// <summary>How far swept (0 forward, 1 fully swept) at a Mach number, in automatic mode.</summary>
        public static double Fraction(SwingDef s, double mach)
        {
            if (s == null) return 0;
            double lo = System.Math.Max(0, s.ForwardMach), hi = System.Math.Max(lo + 0.01, s.SweptMach);
            return mach <= lo ? 0 : mach >= hi ? 1 : (mach - lo) / (hi - lo);
        }

        /// <summary>
        /// A point turned back about the pivot by <paramref name="deg"/> around the up axis: on the right side (pivot x ≥ 0) the
        /// tip moves aft (towards −z), on the left side the mirror.
        /// </summary>
        public static double[] Turn(double[] p, double[] pivot, double deg)
        {
            double a = deg * System.Math.PI / 180 * (pivot[0] >= 0 ? 1 : -1);
            double x = p[0] - pivot[0], z = p[2] - pivot[2];
            double c = System.Math.Cos(a), s = System.Math.Sin(a);
            return new[] { pivot[0] + x * c + z * s, p[1], pivot[2] - x * s + z * c };
        }

        /// <summary>The panel as it sits at <paramref name="fraction"/> of its full swing (a copy; its surfaces go with it).</summary>
        public static WingPanel Swept(WingPanel p, double fraction)
        {
            var s = p.Swing;
            if (s == null || fraction <= 0) return p;
            double deg = s.SweptDeg * System.Math.Min(1, fraction);
            double[] T(double[] q) => Turn(q, s.Pivot, deg);
            return new WingPanel
            {
                Name = p.Name, SourcePartId = p.SourcePartId, ItemId = p.ItemId, Side = p.Side,
                RootLeading = T(p.RootLeading), RootTrailing = T(p.RootTrailing), TipLeading = T(p.TipLeading), TipTrailing = T(p.TipTrailing),
                Up = (double[])p.Up.Clone(), RootTwistDeg = p.RootTwistDeg, TipTwistDeg = p.TipTwistDeg, ThicknessRaw = p.ThicknessRaw,
                ThicknessRatio = p.ThicknessRatio, Section = p.Section, FuelTank = p.FuelTank, HoldsG = p.HoldsG, Material = p.Material, Inputs = p.Inputs, MinDeg = p.MinDeg, MaxDeg = p.MaxDeg,
                ServoDegPerSec = p.ServoDegPerSec, Swing = s, Paint = p.Paint,
                Surfaces = p.Surfaces.Select(x => new SurfaceDef
                {
                    SourcePartId = x.SourcePartId, Role = x.Role, Edge = x.Edge, RootLeading = T(x.RootLeading), RootTrailing = T(x.RootTrailing),
                    TipLeading = T(x.TipLeading), TipTrailing = T(x.TipTrailing), MinDeg = x.MinDeg, MaxDeg = x.MaxDeg, ServoDegPerSec = x.ServoDegPerSec,
                    Inputs = x.Inputs, Material = x.Material, Paint = x.Paint,
                }).ToList(),
            };
        }

        /// <summary>The leading-edge sweep of a panel (degrees, positive swept back).</summary>
        public static double LeadingEdgeSweepDeg(WingPanel p)
        {
            double dx = System.Math.Abs(p.TipLeading[0] - p.RootLeading[0]), dz = p.RootLeading[2] - p.TipLeading[2];
            return dx < 1e-6 ? 0 : System.Math.Atan2(dz, dx) * 180 / System.Math.PI;
        }

        public static bool Any(AircraftDesign d) => d.Wings.Any(w => w?.Swing != null);
    }
}
