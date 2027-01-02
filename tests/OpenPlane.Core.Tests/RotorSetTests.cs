using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using Xunit;

namespace OpenPlane.Core.Tests
{
    /// <summary>Three main rotors or more: what each lifts, which way it turns, and which way the helicopter goes for each stick. Signs as in RotorPairTests.</summary>
    public class RotorSetTests
    {
        private static RotorDef Rotor(double x, double y, double z, string turns, double radius = 5, int blades = 3)
            => new RotorDef { Role = RotorDef.Main, Position = new[] { x, y, z }, Direction = turns, RadiusM = radius, Blades = blades, Rpm = 400 };

        private static readonly Dictionary<string, RotorDef[]> Layouts = new Dictionary<string, RotorDef[]>
        {
            ["four"] = new[] { Rotor(-5, 2, 5, "ccw"), Rotor(5, 2, 5, "cw"), Rotor(-5, 2, -5, "cw"), Rotor(5, 2, -5, "ccw") },
            ["three"] = new[] { Rotor(0, 2, 5.5, "ccw", 5.5), Rotor(-5, 2, -3, "cw", 5.5), Rotor(5, 2, -3, "ccw", 5.5) },
            ["three in a line"] = new[] { Rotor(0, 2, 7, "ccw"), Rotor(0, 2.5, 0, "cw"), Rotor(0, 3, -7, "ccw") },
            ["three across"] = new[] { Rotor(-7, 2, 0, "ccw"), Rotor(0, 2.5, 0, "cw"), Rotor(7, 2, 0, "ccw") },
            ["two masts of two"] = new[] { Rotor(0, 1, 5, "ccw", 8), Rotor(0, 2, 5, "cw", 8), Rotor(0, 2, -5, "ccw", 8), Rotor(0, 3, -5, "cw", 8) },
            ["six"] = new[] { Rotor(-6, 2, 6, "ccw", 4.5), Rotor(6, 2, 6, "cw", 4.5), Rotor(-7, 2, 0, "cw", 4.5), Rotor(7, 2, 0, "ccw", 4.5), Rotor(-6, 2, -6, "ccw", 4.5), Rotor(6, 2, -6, "cw", 4.5) },
        };

        public static IEnumerable<object[]> All() => Layouts.Keys.SelectMany(k => new[] { new object[] { k, 0.0, 0.0 }, new object[] { k, 0.0, 0.6 }, new object[] { k, 0.0, -0.6 } });

        private static RotorSet Set(RotorDef[] r, double x = 0, double z = 0) => RotorSet.Of(r, new[] { x, 0, z })!;

        /// <summary>As in RotorPairTests: the moments of every rotor's lift and tilt at its own hub.</summary>
        private static (double noseDown, double right, double noseRight, double lift) Body(RotorSet s, RotorDef[] r, double bx, double bz, double pitch, double roll, double yaw, double torque = 0)
        {
            var sticks = s.Mix(pitch, roll, yaw, 0.4, torque);
            double down = 0, right = 0, turn = 0, up = 0;
            for (int i = 0; i < s.Count; i++)
            {
                var at = r[s.Index[i]].Position; double size = r[s.Index[i]].RadiusM / 7.99;
                double x = at[0] - bx, z = at[2] - bz, share = 2 * s.Share[i], lift = 93 * share * sticks[i].Collective, way = s.Turns[i];
                down += -z * lift + share * size * (55.5 * sticks[i].Pitch + 39.6 * way * sticks[i].Roll);
                right += -x * lift + share * size * (55.5 * sticks[i].Roll - 39.6 * way * sticks[i].Pitch);
                turn += z * 6.36 * share * sticks[i].Roll - x * 6.36 * share * sticks[i].Pitch;
                up += s.Share[i] * sticks[i].Collective;
            }
            return (down, right, turn, up);
        }

        [Theory]
        [MemberData(nameof(All))]
        public void AllLiftAndBalance(string name, double x, double z)
        {
            var r = Layouts[name];
            if (name == "three across") z = 0;
            var s = Set(r, x, z);
            Assert.Equal(r.Length, s.Count);
            Assert.Equal(1, s.Share.Sum(), 6);
            Assert.All(s.Share, v => Assert.InRange(v, 0.4 / r.Length, 2.0 / r.Length));
            Assert.Equal(0, s.Share.Select((v, i) => v * (r[i].Position[0] - x)).Sum(), 6);
            Assert.Equal(0, s.Share.Select((v, i) => v * (r[i].Position[2] - z)).Sum(), 6);
            Assert.False(s.OffBalance);
            Assert.Equal(0, s.TurnedBack);
        }

        [Theory]
        [MemberData(nameof(All))]
        public void TheStickGoesTheWayItShould(string name, double x, double z)
        {
            var r = Layouts[name];
            if (name == "three across") z = 0;
            var s = Set(r, x, z);
            double full = 111 * s.Share.Select((v, i) => v * r[i].RadiusM / 7.99).Sum();
            var still = Body(s, r, x, z, 0, 0, 0);
            Assert.InRange(still.noseDown, -0.5, 0.5); Assert.InRange(still.right, -0.5, 0.5); Assert.InRange(still.noseRight, -0.5, 0.5);
            // Each stick does its own thing, about as hard as tilting all of them would, and little else.
            var d = Body(s, r, x, z, 1, 0, 0);
            Assert.InRange(d.noseDown, 0.6 * full, 1.6 * full); Assert.InRange(d.right, -0.3 * full, 0.3 * full); Assert.InRange(d.noseRight, -10, 10);
            var o = Body(s, r, x, z, 0, 1, 0);
            Assert.InRange(o.right, 0.6 * full, 1.6 * full); Assert.InRange(o.noseDown, -0.3 * full, 0.3 * full); Assert.InRange(o.noseRight, -10, 10);
            var t = Body(s, r, x, z, 0, 0, 1);
            Assert.InRange(t.noseRight, 20, 140); Assert.InRange(t.noseDown, -0.3 * full, 0.3 * full); Assert.InRange(t.right, -0.3 * full, 0.3 * full);
            // The other way round for the other stick, and steering doesn't make it climb.
            Assert.True(Body(s, r, x, z, -1, 0, 0).noseDown < -0.6 * full && Body(s, r, x, z, 0, -1, 0).right < -0.6 * full && Body(s, r, x, z, 0, 0, -1).noseRight < -20);
            foreach (var b in new[] { d, o, t }) Assert.InRange(b.lift, 0.36, 0.44);
        }

        [Fact]
        public void LeftoverTorqueIsHeldByALittleTilt()
        {
            var r = Layouts["three"]; var s = Set(r);
            Assert.Equal(-10, Body(s, r, 0, 0, 0, 0, 0, 10).noseRight, 1);
            Assert.Equal(10, Body(s, r, 0, 0, 0, 0, 0, -10).noseRight, 1);
        }

        [Fact]
        public void WhatWouldSpinIsTurnedBack()
        {
            var r = Layouts["four"].Select(o => Rotor(o.Position[0], o.Position[1], o.Position[2], "ccw")).ToArray();
            var s = Set(r);
            Assert.Equal(2, s.TurnedBack);
            // The two across from each other, as on any machine with four.
            Assert.Equal(s.Turns[0], s.Turns[3]); Assert.Equal(s.Turns[1], s.Turns[2]); Assert.NotEqual(s.Turns[0], s.Turns[1]);
            // One big rotor and two small ones: the gearbox evens their torque out, so they turn as drawn.
            var big = new[] { Rotor(0, 2, 1.5, "ccw", 8), Rotor(-3, 2, -6, "cw", 2.5), Rotor(3, 2, -6, "cw", 2.5) };
            var b = Set(big);
            Assert.Equal(0, b.TurnedBack);
            Assert.Equal(new[] { -1, 1, 1 }, b.Turns);
            Assert.DoesNotContain(Helicopter.SetNotes(big, new double[3]), n => n.text.Contains("spin"));
            Assert.Contains(Helicopter.SetNotes(r, new double[3]), n => n.bad && n.text.Contains("2 of them turn the other way"));
        }

        [Fact]
        public void ABalancePointOutsideThemIsTold()
        {
            var s = Set(Layouts["four"], 0, 6);
            Assert.True(s.OffBalance);
            Assert.Equal(1, s.Share.Sum(), 6);
            Assert.All(s.Share, v => Assert.True(v > 0.05));
            Assert.True(s.Share[0] + s.Share[1] > 0.7);
        }

        [Fact]
        public void OnOneMastTheySteerLikeTheStockPair()
        {
            var s = Set(new[] { Rotor(0, 1, 0, "ccw"), Rotor(0, 2, 0, "cw"), Rotor(0, 3, 0, "ccw") });
            Assert.False(s.Separate);
            Assert.All(s.Share, v => Assert.Equal(1 / 3.0, v, 6));
            foreach (var m in s.Mix(0.3, -0.2, 0.5, 0.6, 9)) { Assert.Equal(0.3, m.Pitch); Assert.Equal(-0.2, m.Roll); Assert.Equal(0.6, m.Collective); }
        }

        [Fact]
        public void TwoRotorsStayAPairAndMoreThanEightAreCutShort()
        {
            Assert.Null(RotorSet.Of(Layouts["four"].Take(2).ToList(), new double[3]));
            var ten = Enumerable.Range(0, 10).Select(i => Rotor(i % 2 == 0 ? -5 : 5, 2, 10 - 2 * i, i % 2 == 0 ? "cw" : "ccw", i < 8 ? 3 : 2)).ToArray();
            var s = Set(ten, 0, 3);
            Assert.Equal(Enumerable.Range(0, 8), s.Index);
            Assert.Contains(Helicopter.SetNotes(ten, new double[] { 0, 0, 3 }), n => n.bad && n.text.StartsWith("The biggest 8 of its 10"));
        }

        [Fact]
        public void TheNumbersKeptOnTheHelicopterFlyTheSame()
        {
            foreach (var r in Layouts.Values)
            {
                var s = Set(r, 0.2, 0.3); var q = RotorSet.From(s.Numbers().Select(v => (double)(float)v).ToArray())!;
                Assert.Equal(s.Count, q.Count); Assert.Equal(s.Separate, q.Separate);
                var a = s.Mix(0.4, -0.3, 0.2, 0.5, 3); var b = q.Mix(0.4, -0.3, 0.2, 0.5, 3);
                for (int i = 0; i < a.Length; i++) { Assert.Equal(a[i].Collective, b[i].Collective, 5); Assert.Equal(a[i].Roll, b[i].Roll, 5); Assert.Equal(a[i].Pitch, b[i].Pitch, 5); }
            }
            Assert.Null(RotorSet.From(new double[6]));
        }

        [Fact]
        public void BladesPassBetweenEachOther()
        {
            // Four whose discs meet; the two that turn the same way never meet on a side.
            var r = Layouts["four"].Select(o => Rotor(o.Position[0], o.Position[1], o.Position[2], o.Direction, 5.5)).ToArray();
            var turns = Set(r).Turns; var blade = new double[] { 0, 17, -40, 60 };
            var mesh = RotorSet.Mesh(r, turns, blade);
            Assert.Equal(-1, mesh[0].to); Assert.All(mesh.Skip(1), m => Assert.True(m.to >= 0));
            double Off(double angle, double at) { double d = (angle - at) % 120; if (d < 0) d += 120; return System.Math.Min(d, 120 - d); }
            for (double turn = 0; turn < 360; turn += 1)
            {
                var hub = new double[4]; hub[0] = turn;
                foreach (int i in new[] { 1, 2, 3 }.OrderBy(i => mesh[i].to == 0 ? 0 : 1)) hub[i] = mesh[i].offset + (turns[i] == turns[mesh[i].to] ? hub[mesh[i].to] : -hub[mesh[i].to]);
                foreach (var (a, b) in new[] { (0, 1), (0, 2), (1, 3), (2, 3) })
                {
                    double line = System.Math.Atan2(r[b].Position[0] - r[a].Position[0], r[b].Position[2] - r[a].Position[2]) * 180 / System.Math.PI;
                    Assert.True(Off(blade[a] + hub[a], line) + Off(blade[b] + hub[b], line + 180) > 59.9, $"{a} and {b} at {turn}");
                }
            }
            // Far apart, or with other blades, nothing holds them together.
            Assert.All(RotorSet.Mesh(Layouts["four"].Select((o, i) => Rotor(o.Position[0], 2, o.Position[2], o.Direction, 3)).ToArray(), turns, blade), m => Assert.Equal(-1, m.to));
            Assert.All(RotorSet.Mesh(r.Select((o, i) => Rotor(o.Position[0], 2, o.Position[2], o.Direction, 5.5, 2 + i)).ToArray(), turns, blade), m => Assert.Equal(-1, m.to));
        }

        [Fact]
        public void TheBuilderSaysWhatEachLifts()
        {
            var s = Templates.UtilityHelicopter();
            s.Rotors.RemoveAll(r => r.Role != RotorDef.Main);
            var g0 = DesignGenerator.Generate(s);
            double z = FlightModel.Analyze(g0.Design, g0.Meshes).CenterOfMass[2];
            var one = s.Rotors[0]; double top = one.Position[1]; string id = one.Id; int blades = one.Blades;
            s.Rotors.Clear();
            for (int i = 0; i < 4; i++)
                s.Rotors.Add(new RotorSpec { Id = id + i, Name = "Rotor " + i, Role = RotorDef.Main, Position = new[] { i % 2 == 0 ? -5.0 : 5, top, z + (i < 2 ? 5 : -5) }, RadiusM = 4.8, Blades = i == 0 ? 11 : blades, ChordM = 0.4, Rpm = 420, Direction = i == 0 || i == 3 ? "cw" : "ccw" });
            var g = DesignGenerator.Generate(s);
            var f = FlightModel.Analyze(g.Design, g.Meshes);
            Assert.Equal("UtilityHelo1", g.Design.Donor);
            Assert.Equal("4 rotors", f.Hover!.Layout);
            Assert.InRange(f.Hover.DiscAreaM2, 289, 290);
            Assert.Contains(f.Checks, c => c.Message.Contains("Its 4 main rotors cancel each other's torque, and each lifts its part"));
            Assert.DoesNotContain(f.Checks, c => c.Message.Contains("moved over it"));
            // (The builder stops at 8; a plane file can ask for more.)
            g.Design.Rotors[0].Blades = 11;
            Assert.Contains(FlightModel.Analyze(g.Design, g.Meshes).Checks, c => c.Message.Contains("the one with 11 gets 8"));
        }

        [Theory]
        [InlineData(1, 2)]
        [InlineData(2, 2)]
        [InlineData(5, 5)]
        [InlineData(8, 8)]
        [InlineData(13, 8)]
        public void BladesInTheGame(int drawn, int flown) => Assert.Equal(flown, Helicopter.Blades(drawn));
    }
}
