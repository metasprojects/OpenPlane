using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using OpenPlane.Core.Skin;
using Xunit;

namespace OpenPlane.Core.Tests
{
    /// <summary>Turrets, masts and wheel legs meet the body; weapons don't make a plane tumble.</summary>
    public class SeatsTests
    {
        private static GeneratedPlane Build(PlaneSpec s) => DesignGenerator.Generate(s, new List<MeshData>());

        [Fact]
        public void ATurretStandsOnTheSkinItIsNearest()
        {
            var s = Templates.Bomber();
            s.Guns.Clear();
            s.Guns.Add(new GunSpec { Id = "top", Name = "Top", Position = new[] { 0, 2.0, -3.0 }, Turret = Turrets.All[0].Key });
            s.Guns.Add(new GunSpec { Id = "belly", Name = "Belly", Position = new[] { 0, -0.5, -3.0 }, Turret = Turrets.All[1].Key });
            s.Guns.Add(new GunSpec { Id = "fixed", Name = "Nose gun", Position = new[] { 0, 0, 5.0 } });
            var g = Build(s);
            var seats = Seats.Turrets(g.Design, g.Meshes);
            Assert.Equal(3, seats.Count);
            Assert.True(seats[0] > seats[1] + 1.0, $"top {seats[0]}, belly {seats[1]}");
            Assert.True(seats[0] < 2.0, "the top turret comes down to the skin");
            Assert.Null(seats[2]);
            // Far from any skin it stays where it was put.
            s.Guns[0].Position = new[] { 0, 9.0, -3.0 };
            Assert.Null(Seats.Turrets(Build(s).Design, g.Meshes)[0]);
        }

        [Fact]
        public void MastsReachTheBody()
        {
            foreach (var t in Templates.Helicopters)
            {
                var g = Build(t.Create());
                // One mast for each main rotor, in the rotors' order.
                var masts = Seats.Masts(g.Design, g.Meshes); var mains = g.Design.Rotors.Where(r => r.Role == RotorDef.Main).ToList();
                Assert.Equal(mains.Count, masts.Count);
                for (int i = 0; i < mains.Count; i++) Assert.InRange(masts[i]!.FootY, mains[i].Position[1] - 2.0, mains[i].Position[1] - 0.2);
            }
            // A rotor high over the tail boom gets a fairing.
            var tandem = Templates.UtilityHelicopter();
            tandem.Rotors.Clear();
            tandem.Rotors.Add(new RotorSpec { Id = "rear", Role = RotorDef.Main, Position = new[] { 0, 3.1, -4.6 }, RadiusM = 6.2, Blades = 3 });
            var b = Build(tandem);
            var rear = Seats.Masts(b.Design, b.Meshes)[0]!;
            Assert.InRange(rear.FootY, 0.5, 1.3);
            Assert.InRange(rear.FairingM, 0.5, 0.95);
            Assert.Null(Seats.Masts(b.Design, new List<MeshData>())[0]);
        }

        [Fact]
        public void TheTemplatesWheelsHangFromTheBody()
        {
            foreach (var t in Templates.Helicopters)
            {
                var g = Build(t.Create());
                foreach (var w in g.Design.Gear.Where(w => !w.Skid))
                {
                    var top = Seats.LegTop(w, g.Meshes);
                    Assert.NotNull(top);
                    Assert.True(System.Math.Abs(top![0] - w.Position[0]) < 0.6 && System.Math.Abs(top[1] - w.Position[1]) < 0.45,
                        $"{t.Id}: a wheel leg starts at ({w.Position[0]:0.00}, {w.Position[1]:0.00}, {w.Position[2]:0.00}), the body is at ({top[0]:0.00}, {top[1]:0.00})");
                }
            }
        }

        /// <summary>A leg that leans out of the body starts on the belly over its top end, not over its wheel, and the file keeps how far it leans.</summary>
        [Fact]
        public void ALeaningLegStartsInTheBody()
        {
            var s = Templates.Fighter(); var main = s.Gear.First(g => g.Mirror); main.Position[0] = 1.3; main.LegInM = 0.9;
            var g = Build(s); var leaning = g.Design.Gear.Where(w => System.Math.Abs(w.Position[0]) > 0.5).ToList();
            Assert.Equal(2, leaning.Count); Assert.All(leaning, w => { Assert.Equal(0.9, w.LegInM); var top = Seats.LegTop(w, g.Meshes); Assert.NotNull(top); Assert.True(System.Math.Abs(top![0]) < 0.41, $"starts at {top[0]:0.00}"); Assert.Equal(System.Math.Sign(w.Position[0]), System.Math.Sign(top[0])); });
            main.LegInM = 9; Assert.All(Build(s).Design.Gear.Where(w => System.Math.Abs(w.Position[0]) > 0.5), w => Assert.Equal(1.3, w.LegInM, 6));      // never across the middle
        }

        /// <summary>The test jump jet as the game measured it: steady empty, on a knife's edge with 584 kg of missiles behind its balance point.</summary>
        [Fact]
        public void AJumpJetWithMissilesStaysSteady()
        {
            var empty = new GameEstimates.PitchLoad(6.6, 7.0, 7.0, 2);
            var armed = new GameEstimates.PitchLoad(1.1, 7.6, 7.6, GameEstimates.MaxPitchReach);
            Assert.True(armed.Control / armed.Stiffness > 6);
            var (back, larger) = GameEstimates.Steady(empty, new[] { armed }, 22, 2);
            Assert.InRange(back, 0, 0.3);
            Assert.InRange(larger, 1.2, 1.8);
            double Reach(GameEstimates.PitchLoad l) => larger * l.Control / (l.Stiffness + (larger - 1) * l.ControlStiffness + back * 22);
            Assert.InRange(Reach(armed), 1, GameEstimates.MaxPitchReach + 0.01);
            Assert.True(Reach(empty) >= 0.99, $"empty {Reach(empty):0.00}");
        }

        [Fact]
        public void ASteadyPlaneIsLeftAlone()
        {
            var empty = new GameEstimates.PitchLoad(47, 89, 89, 2);
            Assert.Equal((0.0, 1.0), GameEstimates.Steady(empty, new[] { new GameEstimates.PitchLoad(46, 90, 90, 2) }, 60, 2));
            Assert.Equal((0.0, 1.0), GameEstimates.Steady(empty, new GameEstimates.PitchLoad[0], 60, 2));
        }

        [Fact]
        public void TheAppSaysWhenWeaponsMakeAPlaneTouchy()
        {
            var s = Templates.Find("fighter")!.Create();
            bool Says() { var g = Build(s); return FlightModel.Analyze(g.Design, g.Meshes).Checks.Any(c => c.Message.Contains("weapons hang behind")); }
            var near = FlightModel.Analyze(Build(s).Design, Build(s).Meshes).CenterOfMass[2];
            foreach (var h in s.Hardpoints) h.Position[2] = near;
            Assert.False(Says());
            foreach (var h in s.Hardpoints) h.Position[2] = near - 6;
            Assert.True(Says());
        }
    }
}
