using OpenPlane.Core.Design;

namespace OpenPlane.Core.Physics
{
    using Math = System.Math;

    /// <summary>
    /// How the plane answers the stick, as the design asks for it (<see cref="HandlingDef"/>): the same limits for the flight in the
    /// app, the FlightGear file and the game.
    /// </summary>
    public static class StickFeel
    {
        public const double LeastRollDps = 20, MostRollDps = 720, LeastAnswer = 0.4, MostAnswer = 2.5, MostSmoothingS = 1;

        /// <summary>The fastest roll the flight computer gives, radians a second: the design's own, or what a pilot of its kind asks for.</summary>
        public static double RollRate(HandlingDef? h, double mostG)
            => Own(h?.RollRateDps) is double own ? Math.Max(LeastRollDps, Math.Min(MostRollDps, own)) * Math.PI / 180 : mostG >= 7 ? 4.2 : mostG >= 4.5 ? 2.6 : 1.0;

        /// <summary>How much quicker than usual it answers: nose, roll, rudder. 1 for what isn't set.</summary>
        public static double[] Answer(HandlingDef? h) => new[] { One(h?.PitchAnswer), One(h?.RollAnswer), One(h?.YawAnswer) };

        /// <summary>Seconds the stick's movements are spread over; 0 for none.</summary>
        public static double Smoothing(HandlingDef? h) => Own(h?.StickSmoothingS) is double s ? Math.Min(MostSmoothingS, s) : 0;

        /// <summary>The flight computer's share in moving the nose: 1 it flies, 0 the stick moves the surfaces.</summary>
        public static double Computer(HandlingDef? h) => h?.Computer is double c && !double.IsNaN(c) ? Math.Max(0, Math.Min(1, c)) : 1;

        private static double? Own(double? v) => v is double x && x > 0 && !double.IsInfinity(x) ? x : (double?)null;
        private static double One(double? v) => Own(v) is double x ? Math.Max(LeastAnswer, Math.Min(MostAnswer, x)) : 1;
    }
}
