namespace OpenPlane.Core.Physics
{
    /// <summary>
    /// Split rudders (drag rudders), the way flying wings steer without a fin: a surface at the wingtip splits into an upper and
    /// a lower half that open apart, and the drag on that side yaws the plane. Both open fully at idle throttle as an airbrake.
    /// The game has them (its ControlSurface split): drag = splitAmount × splitDrag × air density × speed², splitAmount being
    /// how far each half has opened (degrees).
    /// </summary>
    public static class SplitRudder
    {
        public const string Role = "split-rudder";

        /// <summary>Drag coefficient of the open pair (on the surface's area): each half is a flat plate at <paramref name="halfDeg"/>
        /// to the air, normal force about 1.17 sin a, its drag share sin a.</summary>
        public static double DragCoefficient(double halfDeg)
        {
            double s = System.Math.Sin(System.Math.Max(0, System.Math.Min(90, halfDeg)) * System.Math.PI / 180);
            return 2 * 1.17 * s * s;
        }

        /// <summary>The game's splitDrag for a surface of <paramref name="areaM2"/> opening up to <paramref name="maxHalfDeg"/>: its
        /// drag force is linear in the opening, matching the flat-plate drag when fully open.</summary>
        public static double SplitDrag(double areaM2, double maxHalfDeg)
            => areaM2 > 0 && maxHalfDeg > 0 ? 0.5 * areaM2 * DragCoefficient(maxHalfDeg) / maxHalfDeg : 0;

        /// <summary>Drag force (N) of a surface opened <paramref name="halfDeg"/>, as the game computes it.</summary>
        public static double Force(double splitDrag, double halfDeg, double airDensity, double speed) => splitDrag * halfDeg * airDensity * speed * speed;
    }
}
