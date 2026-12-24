using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;

namespace OpenPlane.Core.Physics
{
    /// <summary>
    /// Propellers that tilt up to hover (<see cref="EngineDef.Hover"/> on a propeller engine), with the nacelles and wing parts that turn with
    /// them. Everything that tilts turns nose up about a line across the plane through its engine's pivot, on the wing.
    /// </summary>
    public static class TiltRotors
    {
        /// <summary>Thrust over weight a plane needs to climb away from a hover with some control left.</summary>
        public const double LiftMargin = 1.08;

        public static bool Tilts(EngineDef? e) => e != null && e.Hover == true && (e.PowerKw ?? 0) > 0 && e.Type != null && e.Type.EndsWith("prop", System.StringComparison.Ordinal);
        public static bool Any(AircraftDesign d) => d.Engines != null && d.Engines.Any(Tilts);
        /// <summary>What the tilting propellers lift standing still (N).</summary>
        public static double LiftN(AircraftDesign d) => d.Engines.Where(Tilts).Sum(e => e.MaxThrustN);

        /// <summary>Gives every tilting engine its pivot, and what turns with it the pivot of the nearest one. Without a tilting engine nothing tilts.</summary>
        public static void Place(AircraftDesign d, IList<MeshData> meshes)
        {
            var engines = d.Engines.Where(Tilts).ToList();
            foreach (var e in d.Engines) e.TiltPivot = Tilts(e) ? PivotOf(e, d.Wings) : null;
            foreach (var w in d.Wings)
                if (w.TiltPivot != null) w.TiltPivot = Nearest(engines, (w.RootLeading[0] + w.TipLeading[0]) / 2, (w.RootLeading[2] + w.RootTrailing[2]) / 2);
            foreach (var m in meshes)
            {
                if (m.Motion == null || m.Motion.Driver != MotionDef.Tilt) continue;
                var (x, z) = Middle(m);
                var at = Nearest(engines, x, z);
                if (at == null) { m.Motion.Driver = MotionDef.None; continue; }
                m.Motion.Slide = false; m.Motion.Pivot = at; m.Motion.Axis = new double[] { 1, 0, 0 }; m.Motion.Amount = -90; m.Motion.From = 0; m.Motion.To = 1; m.Motion.Seconds = 0;
            }
        }

        private static (double x, double z) Middle(MeshData m)
        {
            if (m.Vertices == null || m.Vertices.Length < 3) return (0, 0);
            float x0 = float.MaxValue, x1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue;
            for (int i = 0; i + 2 < m.Vertices.Length; i += 3)
            {
                x0 = System.Math.Min(x0, m.Vertices[i]); x1 = System.Math.Max(x1, m.Vertices[i]);
                z0 = System.Math.Min(z0, m.Vertices[i + 2]); z1 = System.Math.Max(z1, m.Vertices[i + 2]);
            }
            return ((x0 + x1) / 2, (z0 + z1) / 2);
        }

        /// <summary>The pivot of the nearest tilting engine, one on the same side first.</summary>
        private static double[]? Nearest(List<EngineDef> engines, double x, double z)
        {
            var best = engines.Where(e => e.TiltPivot != null)
                .OrderBy(e => System.Math.Abs(x) > 0.3 && e.Position[0] * x < -0.01 ? 1 : 0)
                .ThenBy(e => System.Math.Abs(System.Math.Abs(e.Position[0]) - System.Math.Abs(x)) + System.Math.Abs(e.Position[2] - z)).FirstOrDefault();
            return (double[]?)best?.TiltPivot?.Clone();
        }

        /// <summary>Where an engine turns: 40 % back on the wing it sits on (or at the tip of), else a little behind its propeller.</summary>
        public static double[] PivotOf(EngineDef e, IList<WingPanel> wings)
        {
            var at = Vec3.FromArray(e.Position);
            Vec3? best = null; double near = System.Math.Max(4, (e.PropDiameterM ?? 0) * 0.6);
            foreach (var w in wings)
            {
                if (System.Math.Abs(w.Up[1]) < 0.7) continue;   // a fin
                double r = w.RootLeading[0], t = w.TipLeading[0];
                if (System.Math.Abs(t - r) < 0.05) continue;
                double s = (at.X - r) / (t - r);
                double off = s < 0 ? -s * System.Math.Abs(t - r) : s > 1 ? (s - 1) * System.Math.Abs(t - r) : 0;
                if (off > 1.5) continue;
                s = System.Math.Max(0, System.Math.Min(1, s));
                var lead = Vec3.FromArray(w.RootLeading) + (Vec3.FromArray(w.TipLeading) - Vec3.FromArray(w.RootLeading)) * s;
                var trail = Vec3.FromArray(w.RootTrailing) + (Vec3.FromArray(w.TipTrailing) - Vec3.FromArray(w.RootTrailing)) * s;
                var p = lead + (trail - lead) * 0.4;
                double far = (p - at).Length;
                if (far < near) { near = far; best = p; }
            }
            var pivot = best ?? at - new Vec3(0, 0, System.Math.Max(0.6, (e.PropDiameterM ?? 2) * 0.25));
            return new[] { at.X, pivot.Y, pivot.Z };
        }

        /// <summary>What the builder says about hovering.</summary>
        public static IEnumerable<FlightCheck> Checks(AircraftDesign d, FlightReport r)
        {
            if (!Any(d)) yield break;
            double most = LiftN(d) / (FlightModel.Gravity * LiftMargin), spare = most - r.EmptyMassKg;
            if (spare <= 0)
                yield return new FlightCheck { Level = CheckLevel.Problem, Message = $"Too weak to hover: its propellers lift {most:#,0} kg and it weighs {r.EmptyMassKg:#,0} kg empty. More power, bigger propellers or less weight fixes it." };
            else if (most < r.GrossMassKg)
                yield return new FlightCheck { Level = CheckLevel.Warning, Message = $"It hovers only when light: up to {spare:#,0} kg of fuel and weapons. Heavier, it needs a short runway." };
            else
                yield return new FlightCheck { Level = CheckLevel.Note, Message = $"It hovers with full fuel and up to {most - r.GrossMassKg:#,0} kg of weapons." };
            if (!(d.Engines.Any(e => Tilts(e) && e.Position[0] > 0.3) && d.Engines.Any(e => Tilts(e) && e.Position[0] < -0.3)))
                yield return new FlightCheck { Level = CheckLevel.Warning, Message = "Tilting propellers belong on both sides of the plane: tick \"Mirror on the other side\"." };
        }
    }
}
