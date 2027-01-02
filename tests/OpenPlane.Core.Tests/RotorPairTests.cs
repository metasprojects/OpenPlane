using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using Xunit;

namespace OpenPlane.Core.Tests
{
    /// <summary>Two main rotors: what each lifts, and which way the helicopter goes for each stick. Signs as in the game: pitch + nose down, roll + right, yaw + nose right.</summary>
    public class RotorPairTests
    {
        private static RotorDef Rotor(double x, double y, double z, string turns, double radius = 8, int blades = 3)
            => new RotorDef { Role = RotorDef.Main, Position = new[] { x, y, z }, Direction = turns, RadiusM = radius, Blades = blades, Rpm = 270 };

        private static RotorPair Pair(RotorDef a, RotorDef b, double x = 0, double z = 0) => RotorPair.Of(new List<RotorDef> { a, b }, new[] { x, 0, z })!;

        private static RotorPair Tandem(double z = 0) => Pair(Rotor(0, 1, 5, "ccw"), Rotor(0, 2, -5, "cw"), 0, z);

        /// <summary>
        /// The moments on the helicopter for a stick: each rotor's lift and tilt at its own hub. A tilted rotor pulls the way it tilts, and turns the
        /// body over its hub too, partly across the tilt (the other way for a rotor turning the other way).
        /// </summary>
        private static (double noseDown, double right, double noseRight) Body(RotorPair p, RotorDef[] r, double bx, double bz, double pitch, double roll, double yaw, double torque = 0)
        {
            var (a, b) = p.Mix(pitch, roll, yaw, 0.4, torque);
            double down = 0, right = 0, turn = 0;
            for (int i = 0; i < 2; i++)
            {
                var s = i == 0 ? a : b; var at = r[i == 0 ? p.First : p.Second].Position;
                double x = at[0] - bx, z = at[2] - bz, share = 2 * p.Share[i], lift = 93 * share * s.Collective, way = p.Turns[i];
                down += -z * lift + share * (55.5 * s.Pitch + 39.6 * way * s.Roll);
                right += -x * lift + share * (55.5 * s.Roll - 39.6 * way * s.Pitch);
                turn += z * 6.36 * share * s.Roll - x * 6.36 * share * s.Pitch;
            }
            return (down, right, turn);
        }

        [Fact]
        public void EachLiftsTheShareItsPlaceGivesIt()
        {
            Assert.Equal(0.5, Tandem().Share[0], 6);
            // The balance point a metre ahead of the middle of ten: the front one lifts six tenths.
            Assert.Equal(0.6, Tandem(1).Share[0], 6);
            Assert.Equal(0.4, Tandem(1).Share[1], 6);
            // Lifts and distances balance, whatever the place.
            foreach (var z in new[] { -2.0, -0.7, 0, 1.3, 2.4 })
            {
                var p = Tandem(z);
                Assert.Equal(0, p.Share[0] * (5 - z) + p.Share[1] * (-5 - z), 6);
            }
            // Under one rotor or outside both: held at three quarters, and told.
            Assert.Equal(0.75, Tandem(6).Share[0], 6);
            Assert.True(Tandem(6).TrueShare > 1);
        }

        [Fact]
        public void LayoutsAreTold()
        {
            Assert.Equal(RotorPair.Tandem, Tandem().Layout);
            Assert.Equal(RotorPair.SideBySide, Pair(Rotor(-5, 1, 0, "cw"), Rotor(5, 1, 0.2, "ccw")).Layout);
            var coax = Pair(Rotor(0, 1, 0, "ccw"), Rotor(0, 2, 0, "cw"));
            Assert.Equal(RotorPair.Coaxial, coax.Layout);
            Assert.False(coax.Separate);
            // The first is the front one, the left one or the upper one, whichever was added first.
            Assert.Equal(1, Pair(Rotor(0, 2, -5, "cw"), Rotor(0, 1, 5, "ccw")).First);
            Assert.Equal(1, Pair(Rotor(5, 1, 0, "cw"), Rotor(-5, 1, 0, "ccw")).First);
            Assert.Null(RotorPair.Of(new List<RotorDef> { Rotor(0, 1, 0, "ccw") }, new double[3]));
        }

        [Fact]
        public void TheyAlwaysTurnOppositeWays()
        {
            Assert.Equal(new[] { -1, 1 }, Tandem().Turns);
            var same = Pair(Rotor(0, 1, 5, "cw"), Rotor(0, 2, -5, "cw"));
            Assert.Equal(new[] { 1, -1 }, same.Turns);
            Assert.True(same.TurnedBack);
            Assert.False(Tandem().TurnedBack);
        }

        public static IEnumerable<object[]> Pairs() => new[]
        {
            new object[] { new[] { Rotor(0, 1, 5, "ccw"), Rotor(0, 2, -5, "cw") }, 0.0, 0.0 },
            new object[] { new[] { Rotor(0, 1, 5, "cw"), Rotor(0, 2, -5, "ccw") }, 0.0, 0.9 },
            new object[] { new[] { Rotor(0, 2, -6, "cw", 9), Rotor(0, 1, 4, "ccw", 7) }, 0.0, -0.8 },
            new object[] { new[] { Rotor(-5, 1, 0, "cw"), Rotor(5, 1, 0, "ccw") }, 0.0, 0.0 },
            new object[] { new[] { Rotor(-5, 1, 0, "ccw"), Rotor(5, 1, 0, "cw") }, 0.6, 0.0 },
        };

        [Theory]
        [MemberData(nameof(Pairs))]
        public void TheStickGoesTheWayItShould(RotorDef[] r, double x, double z)
        {
            var p = RotorPair.Of(r, new[] { x, 0, z })!;
            var still = Body(p, r, x, z, 0, 0, 0);
            Assert.InRange(still.noseDown, -0.5, 0.5);
            Assert.InRange(still.right, -0.5, 0.5);
            Assert.InRange(still.noseRight, -0.5, 0.5);
            // Each stick does its own thing, as hard as on the game's own helicopter (111 kN·m), and little else.
            var d = Body(p, r, x, z, 1, 0, 0);
            Assert.InRange(d.noseDown, 70, 160); Assert.InRange(d.right, -25, 25); Assert.InRange(d.noseRight, -10, 10);
            var s = Body(p, r, x, z, 0, 1, 0);
            Assert.InRange(s.right, 70, 160); Assert.InRange(s.noseDown, -25, 25); Assert.InRange(s.noseRight, -10, 10);
            var t = Body(p, r, x, z, 0, 0, 1);
            Assert.InRange(t.noseRight, 30, 90); Assert.InRange(t.noseDown, -25, 25); Assert.InRange(t.right, -25, 25);
            // The other way round for the other stick.
            Assert.True(Body(p, r, x, z, -1, 0, 0).noseDown < -70 && Body(p, r, x, z, 0, -1, 0).right < -70 && Body(p, r, x, z, 0, 0, -1).noseRight < -30);
            // Steering doesn't make it climb.
            foreach (var (q, o, w) in new[] { (1.0, 0.0, 0.0), (0, 1, 0), (0, 0, 1) })
            {
                var (a, b) = p.Mix(q, o, w, 0.4);
                Assert.InRange(p.Share[0] * a.Collective + p.Share[1] * b.Collective, 0.36, 0.44);
            }
        }

        [Fact]
        public void LeftoverTorqueIsHeldByALittleTilt()
        {
            var r = new[] { Rotor(0, 1, 5, "ccw"), Rotor(0, 2, -5, "cw") };
            var p = RotorPair.Of(r, new[] { 0, 0, 1.0 })!;
            // 10 kN·m left over that turns the nose right: the rotors push it left as hard.
            Assert.Equal(-10, Body(p, r, 0, 1, 0, 0, 0, 10).noseRight, 1);
            Assert.Equal(10, Body(p, r, 0, 1, 0, 0, 0, -10).noseRight, 1);
            // Never more than half the tilt.
            Assert.InRange(System.Math.Abs(p.Mix(0, 0, 0, 0.4, 500).first.Roll), 0.3, 0.51);
        }

        [Theory]
        [InlineData(0.64, 0.36, 400, 400)]
        [InlineData(0.4, 0.6, 400, 400)]
        [InlineData(0.5, 0.5, 300, 420)]
        public void TheGearboxLeavesNoTorqueOnTheBody(double first, double second, double rpm1, double rpm2)
        {
            // What the mod sets: power by what each lifts, then made even as torque (power by speed).
            var turns = new[] { -1, 1 }; var torque = new[] { first / rpm1, second / rpm2 };
            var even = RotorGear.Even(turns, torque);
            Assert.Equal(torque[0] * even[0], torque[1] * even[1], 9);
            Assert.Equal(torque.Sum(), torque[0] * even[0] + torque[1] * even[1], 9);
            // Three: the one alone its way takes half.
            var three = RotorGear.Even(new[] { -1, 1, -1 }, new double[] { 2, 5, 1 });
            Assert.Equal(5 * three[1], 2 * three[0] + 1 * three[2], 9); Assert.Equal(three[0], three[2]);
            // All one way, nothing to even out.
            Assert.Equal(new double[] { 1, 1 }, RotorGear.Even(new[] { 1, 1 }, torque));
        }

        [Fact]
        public void HalfAYawStickTiltsThemAllTheWay()
        {
            var p = Tandem(); double far = System.Math.Max(System.Math.Abs(p.Mix(0, 0, 1, 0.4).first.Roll), System.Math.Abs(p.Mix(0, 0, 1, 0.4).second.Roll));
            Assert.Equal(1, far, 6);
            foreach (double way in new[] { 1.0, -1 })
            {
                Assert.Equal(p.Mix(0, 0, way, 0.4).first.Roll, p.Mix(0, 0, way / 2, 0.4).first.Roll, 6);
                Assert.Equal(p.Mix(0, 0, way, 0.4).first.Roll / 2, p.Mix(0, 0, way / 4, 0.4).first.Roll, 6);
            }
        }

        [Fact]
        public void OneMastSteersLikeTheStockPair()
        {
            var (a, b) = Pair(Rotor(0, 1, 0, "ccw"), Rotor(0, 2, 0, "cw")).Mix(0.3, -0.2, 0.5, 0.6, 9);
            foreach (var s in new[] { a, b }) { Assert.Equal(0.3, s.Pitch); Assert.Equal(-0.2, s.Roll); Assert.Equal(0.6, s.Collective); }
        }

        [Fact]
        public void TheNumbersKeptOnTheHelicopterFlyTheSame()
        {
            foreach (var p in new[] { Tandem(0.7), Pair(Rotor(-5, 1, 0, "cw"), Rotor(5, 1, 0, "ccw"), 0.4) })
            {
                var q = RotorPair.From(p.Numbers().Select(x => (double)(float)x).ToArray())!;
                Assert.Equal(p.Layout, q.Layout);
                var (a, b) = p.Mix(0.4, -0.3, 0.2, 0.5, 3); var (c, d) = q.Mix(0.4, -0.3, 0.2, 0.5, 3);
                foreach (var (x, y) in new[] { (a.Collective, c.Collective), (b.Collective, d.Collective), (a.Roll, c.Roll), (b.Pitch, d.Pitch) }) Assert.InRange(x - y, -1e-5, 1e-5);
            }
            Assert.Null(RotorPair.From(new double[2]));
        }

        [Theory]
        [InlineData(3, 0, 0)]
        [InlineData(3, -60, 17)]
        [InlineData(4, 10, 45)]
        [InlineData(2, 0, 90)]
        public void BladesPassBetweenEachOther(int blades, double first, double second)
        {
            foreach (var (p, toSecond) in new[] { (Tandem(), 180.0), (Pair(Rotor(-5, 1, 0, "cw"), Rotor(5, 1, 0, "ccw")), 90.0) })
            {
                double set = p.BladeOffset(blades, first, second), gap = 360.0 / blades;
                double Off(double angle, double at) { double d = (angle - at) % gap; if (d < 0) d += gap; return System.Math.Min(d, gap - d); }
                for (double turn = 0; turn < 360; turn += 1)
                    // How far the nearest blade of each is from the line between the hubs: never both near it.
                    Assert.True(Off(first + turn, toSecond) + Off(second + set - turn, toSecond + 180) > gap / 2 - 0.01);
            }
        }

        [Fact]
        public void TheBuilderSaysWhatEachLifts()
        {
            var s = Templates.UtilityHelicopter();
            s.Rotors.RemoveAll(r => r.Role != RotorDef.Main);
            var g0 = DesignGenerator.Generate(s);
            double z = FlightModel.Analyze(g0.Design, g0.Meshes).CenterOfMass[2];
            var front = s.Rotors[0]; double hub = front.Position[2], top = front.Position[1];
            front.Position = new[] { 0, top, z + 5 }; front.Direction = "ccw";
            s.Rotors.Add(new RotorSpec { Id = "rear", Name = "Rear rotor", Role = RotorDef.Main, Position = new[] { 0, top + 1, z - 5 }, RadiusM = front.RadiusM, Blades = front.Blades, ChordM = front.ChordM, Rpm = front.Rpm, Direction = "cw" });
            var g = DesignGenerator.Generate(s);
            var f = FlightModel.Analyze(g.Design, g.Meshes);
            Assert.Equal("UtilityHelo1", g.Design.Donor);
            Assert.Equal("tandem", f.Hover!.Layout);
            Assert.Contains(f.Checks, c => c.Message.Contains("each lifts its part") && c.Message.Contains("% the front one"));
            Assert.DoesNotContain(f.Checks, c => c.Message.Contains("does the lifting") || c.Message.Contains("moved over it"));
        }

        [Fact]
        public void ALightHelicopterCarriesFewerRounds()
        {
            Assert.Equal(1200, Helicopter.Rounds(1200, 1));
            Assert.Equal(1200, Helicopter.Rounds(1200, 0.95));
            Assert.Equal(600, Helicopter.Rounds(1200, 0.5));
            Assert.Equal(60, Helicopter.Rounds(1200, 0.01));
            Assert.Equal(40, Helicopter.Rounds(40, 0.5));
        }
    }
}
