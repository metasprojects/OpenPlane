using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;

namespace OpenPlane.Core.Physics
{
    /// <summary>What one rotor is told: its own stick (nose down, right roll, each -1 to 1) and its own collective.</summary>
    public struct RotorStick
    {
        public double Pitch, Roll, Collective;
    }

    /// <summary>
    /// The gearbox main rotors share. The game turns the body by what the engine puts into each shaft, so the shafts that turn one way get as much torque together
    /// as those that turn the other, whatever each rotor lifts: nothing is left over that turns the helicopter, and the shaft between them hands each rotor what it needs.
    /// </summary>
    public static class RotorGear
    {
        /// <summary>For each shaft what its torque (<paramref name="torque"/>) is multiplied by, so that both ways get the same; all together stay as strong.</summary>
        public static double[] Even(IList<int> turns, IList<double> torque)
        {
            double cw = torque.Where((t, i) => turns[i] > 0).Sum(), ccw = torque.Where((t, i) => turns[i] <= 0).Sum();
            if (!(cw > 0) || !(ccw > 0)) return turns.Select(_ => 1.0).ToArray();
            return turns.Select(t => (cw + ccw) / 2 / (t > 0 ? cw : ccw)).ToArray();
        }
    }

    /// <summary>
    /// Two main rotors turning opposite ways, each with its own shaft in the game: what each one lifts, and how the two steer together.
    /// Front and back (tandem) and side by side: each rotor carries the share of the weight its distance from the balance point
    /// gives it. The rotors lean along the line between them by lifting more on one and less on the other, across it by both
    /// tilting the same way, and the helicopter yaws by tilting them opposite ways. On one mast (coaxial) both do the same, and yaw
    /// comes from their torque. Signs as in the game: pitch + is nose down, roll + is right, yaw + is nose right; x right, z ahead.
    /// </summary>
    public sealed class RotorPair
    {
        public const string Coaxial = "coaxial", Tandem = "tandem", SideBySide = "side by side";

        // A rotor of the game's two-rotor helicopter at full stick, worked out from its blades' numbers: moment at the hub the way the stick
        // goes and across it (kN·m), sideways force (kN), and lift from no collective to all of it (kN).
        private const double HubMoment = 55.5, AcrossMoment = 39.6, SideForce = 6.36, LiftPerCollective = 93;
        /// <summary>The least one rotor is made to lift: nearer the balance point than this, the other would be next to useless.</summary>
        private const double LeastShare = 0.25;

        public string Layout { get; private set; } = Coaxial;
        /// <summary>The two rotors, the first ahead of (or left of, or above) the other, as numbers in the list of main rotors.</summary>
        public int First { get; private set; }
        public int Second { get; private set; }
        /// <summary>How much of the weight each lifts (adds up to 1).</summary>
        public double[] Share { get; private set; } = { 0.5, 0.5 };
        /// <summary>The share before it was held between a quarter and three quarters: outside that, the balance point is not between the hubs.</summary>
        public double TrueShare { get; private set; } = 0.5;
        /// <summary>1 turns clockwise seen from above, -1 the other way.</summary>
        public int[] Turns { get; private set; } = { -1, 1 };
        /// <summary>The design turned both the same way: the second is turned back, or it would spin.</summary>
        public bool TurnedBack { get; private set; }
        /// <summary>Collective added on one rotor and taken off the other at full stick.</summary>
        public double Lever { get; private set; }
        /// <summary>Yaw stick that cancels one kN·m of leftover torque.</summary>
        public double YawPerTorque { get; private set; }

        private double[] _side = { 0, 0 };
        private double _lean;

        public bool Separate => Layout != Coaxial;

        /// <summary>On one mast: the hubs are less than half the smaller rotor apart.</summary>
        public static bool OneMast(RotorDef a, RotorDef b)
        {
            double dx = a.Position[0] - b.Position[0], dz = a.Position[2] - b.Position[2];
            return System.Math.Sqrt(dx * dx + dz * dz) < 0.5 * System.Math.Min(a.RadiusM, b.RadiusM);
        }

        /// <summary>
        /// The pair among these main rotors (the two biggest), or null with fewer than two. <paramref name="balance"/> is the balance point and
        /// <paramref name="stockRadius"/> the radius of the stock rotor each is made from.
        /// </summary>
        public static RotorPair? Of(IList<RotorDef> mains, IList<double> balance, double stockRadius = 7.99)
        {
            var two = mains.Select((r, i) => (r, i)).Where(x => x.r.Position != null && x.r.Position.Length == 3).OrderByDescending(x => x.r.RadiusM).ThenBy(x => x.i).Take(2).ToList();
            if (two.Count < 2) return null;
            var (a, b) = (two[0], two[1]);
            double dx = a.r.Position[0] - b.r.Position[0], dz = a.r.Position[2] - b.r.Position[2];
            bool fore = System.Math.Abs(dz) >= System.Math.Abs(dx);
            var p = new RotorPair { Layout = OneMast(a.r, b.r) ? Coaxial : fore ? Tandem : SideBySide };
            if (p.Layout == Tandem ? dz < 0 : p.Layout == SideBySide ? dx > 0 : a.r.Position[1] < b.r.Position[1]) (a, b) = (b, a);
            p.First = a.i; p.Second = b.i;
            p.Turns = new[] { Turn(a.r), Turn(b.r) };
            if (p.Turns[0] == p.Turns[1]) { p.TurnedBack = true; p.Turns[1] = -p.Turns[0]; }
            if (!p.Separate) return p;

            int axis = p.Layout == Tandem ? 2 : 0;
            double pa = a.r.Position[axis], pb = b.r.Position[axis];
            p.TrueShare = (balance[axis] - pb) / (pa - pb);
            double share = System.Math.Max(LeastShare, System.Math.Min(1 - LeastShare, p.TrueShare));
            p.Share = new[] { share, 1 - share };
            // Arms for the steering: the distance between the hubs, shared out by the lift.
            double apart = System.Math.Abs(pa - pb);
            var arm = new[] { apart * (1 - share), apart * share };
            double far = System.Math.Max(arm[0], arm[1]);
            p._side = new[] { arm[0] / far, -arm[1] / far };
            // Full stick turns it over as hard as both rotors' tilt would, so the game's stability system flies it as it flies its own.
            double Size(RotorDef r) => stockRadius > 0.1 ? r.RadiusM / stockRadius : 1;
            double moment = HubMoment * 2 * (p.Share[0] * Size(a.r) + p.Share[1] * Size(b.r));
            double lift = LiftPerCollective * 2 * (p.Share[0] * arm[0] * arm[0] + p.Share[1] * arm[1] * arm[1]) / far;
            p.Lever = System.Math.Max(0.04, System.Math.Min(0.35, moment / System.Math.Max(1, lift)));
            // Tilted opposite ways, both rotors also lean it along the line between them (a blade answers a third of a turn late): taken out again.
            p._lean = 0.9 * AcrossMoment / HubMoment * (p.Share[0] * p.Turns[0] * p._side[0] + p.Share[1] * p.Turns[1] * p._side[1]);
            p.YawPerTorque = 1 / System.Math.Max(1, SideForce * 2 * (p.Share[0] * arm[0] * p._side[0] - p.Share[1] * arm[1] * p._side[1]));
            return p;
        }

        /// <summary>What <see cref="Mix"/> needs, as plain numbers, for the mod to keep on the helicopter.</summary>
        public double[] Numbers() => new[] { Layout == Tandem ? 1 : Layout == SideBySide ? 2 : 0, _side[0], _side[1], _lean, Lever, YawPerTorque };

        /// <summary>The pair back from <see cref="Numbers"/>; null when they aren't one.</summary>
        public static RotorPair? From(IList<double> n)
            => n.Count != 6 ? null : new RotorPair { Layout = n[0] == 1 ? Tandem : n[0] == 2 ? SideBySide : Coaxial, _side = new[] { n[1], n[2] }, _lean = n[3], Lever = n[4], YawPerTorque = n[5] };

        private static int Turn(RotorDef r) => r.Direction == "cw" ? 1 : -1;

        /// <summary>
        /// What each rotor does for the pilot's stick. <paramref name="torque"/> is the leftover torque on the body (kN·m at the stock rotors' weight, + turns the nose right), held by a little tilt.
        /// </summary>
        public (RotorStick first, RotorStick second) Mix(double pitch, double roll, double yaw, double throttle, double torque = 0)
        {
            RotorStick For(int i)
            {
                double side = _side[i];
                double turn = Turning(yaw) - System.Math.Max(-0.5, System.Math.Min(0.5, torque * YawPerTorque));
                if (Layout == Tandem)
                    return new RotorStick { Pitch = 0, Roll = Clamp(roll + turn * side), Collective = throttle - Lever * (pitch - _lean * turn) * side };
                if (Layout == SideBySide)
                    return new RotorStick { Pitch = Clamp(pitch + turn * side), Roll = 0, Collective = throttle + Lever * (roll + _lean * turn) * side };
                return new RotorStick { Pitch = pitch, Roll = roll, Collective = throttle };
            }
            return (For(0), For(1));
        }

        /// <summary>
        /// How far rotors that stand apart tilt round for the yaw stick: all the way from half stick on. Their sideways pull turns it more slowly than it pitches
        /// and rolls, and the game's stability system asks for little stick.
        /// </summary>
        internal static double Turning(double yaw) => Clamp(2 * yaw);

        private static double Clamp(double v) => System.Math.Max(-1, System.Math.Min(1, v));

        /// <summary>
        /// How far round the second rotor is set against the first (degrees) so their blades pass between each other where the discs meet, like gears:
        /// the second's angle is always this minus the first's. <paramref name="firstBlade"/> and <paramref name="secondBlade"/>: where a blade of each stands with its hub at nought.
        /// </summary>
        public double BladeOffset(int blades, double firstBlade, double secondBlade)
        {
            double toSecond = Layout == SideBySide ? 90 : 180;
            return 180.0 / System.Math.Max(1, blades) + toSecond + (toSecond + 180) - firstBlade - secondBlade;
        }
    }
}
