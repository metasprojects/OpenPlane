using System.Linq;
using OpenPlane.Core.Design;

namespace OpenPlane.Core.Physics
{
    /// <summary>
    /// Can it lift its nose to take off? On its wheels a plane turns about the last ones that touch, so its pitch controls have to lever up its weight
    /// over them, whatever the legs in between do. Checked against runs in the game: planes that lift their nose ask 0.8 to 1.6 of their controls at
    /// take-off speed; a bomber with rows of wheels up to 3.4 m behind its balance point asked 5, ran 2.5 km and flew off flat.
    /// </summary>
    public sealed class NoseLift
    {
        /// <summary>The most lift per area a control gives in the game, with some to spare over what was measured.</summary>
        private const double MostControlLift = 2.2, GoodControlLift = 1.5;

        /// <summary>Lift the pitch controls would have to make at take-off speed (a lift coefficient) to raise the nose.</summary>
        public double Needed { get; private set; }
        /// <summary>How far its last wheels stand behind the balance point, and how far they may (m).</summary>
        public double BehindM { get; private set; }
        public double MostBehindM { get; private set; }
        public bool Stuck => Needed > MostControlLift;

        /// <summary>Null where the sum doesn't apply: no wheels behind the balance point, a helicopter, one that lifts itself, or a plane that stands with its nose up (a tail wheel).</summary>
        public static NoseLift? Of(AircraftDesign d, FlightReport r)
        {
            if (d.Gear.Count < 2 || d.IsHelicopter() || !(r.GrossMassKg > 0) || !(r.StallSpeedMs > 0) || double.IsInfinity(r.StallSpeedMs) || TiltRotors.Any(d)
                || r.HoverLiftKg > 0 && r.HoverLiftKg >= r.GrossMassKg) return null;
            double cg = r.CenterOfMass[2];
            var feet = d.Gear.Select(g => (z: g.Position[2], y: g.Position[1] - g.StrutLength - g.WheelRadius)).OrderBy(f => f.z).ToList();
            var last = feet[0]; var first = feet[feet.Count - 1];
            if (last.z >= cg || first.z - last.z < 0.1 || (last.y - first.y) / (first.z - last.z) > System.Math.Tan(4 * System.Math.PI / 180)) return null;

            // Each pitch control's area, and that times its lever: a tail pushes down behind the wheels, a foreplane lifts ahead of them; elevons ahead of the last wheels push the wrong way.
            double area = 0, lever = 0, reach = 0;
            void Add(double a, double z) { area += a; lever += a * (z < cg ? last.z - z : z - last.z); reach += a * (z < cg ? cg - z : z - cg); }
            foreach (var w in d.Wings)
            {
                double up = w.Up[1] * w.Up[1];
                if (up < 0.1) continue;
                if ((w.Inputs ?? new System.Collections.Generic.List<InputLink>()).Any(i => i.Axis == "pitch"))
                    Add(up * DesignStats.QuadArea(w.RootLeading, w.RootTrailing, w.TipTrailing, w.TipLeading), 0.375 * (w.RootLeading[2] + w.TipLeading[2]) + 0.125 * (w.RootTrailing[2] + w.TipTrailing[2]));
                foreach (var s in w.Surfaces.Where(s => s.Inputs.Any(i => i.Axis == "pitch")))
                    Add(up * DesignStats.QuadArea(s.RootLeading, s.RootTrailing, s.TipTrailing, s.TipLeading), (s.RootLeading[2] + s.RootTrailing[2] + s.TipTrailing[2] + s.TipLeading[2]) / 4);
            }
            if (!(area > 0)) return null;
            double v = 1.15 * r.StallSpeedMs, q = 0.5 * FlightModel.SeaLevelDensity * v * v, weight = r.GrossMassKg * FlightModel.Gravity, good = GoodControlLift * q;
            return new NoseLift
            {
                BehindM = cg - last.z,
                Needed = lever > 0 ? weight * (cg - last.z) / (q * lever) : double.PositiveInfinity,
                MostBehindM = good * reach / (weight + good * area),
            };
        }
    }
}
