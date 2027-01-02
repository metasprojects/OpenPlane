using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using Xunit;

namespace OpenPlane.Core.Tests
{
    using Math = System.Math;

    /// <summary>Fuel tanks placed by hand: they say how much fuel there is and where it weighs, full and empty.</summary>
    public class FuelTankTests
    {
        private static (AircraftDesign Design, FlightReport Flight) Of(System.Action<PlaneSpec>? change = null)
        {
            var spec = Templates.StrikeFighter(); spec.Mass.CenterOfMass = null; change?.Invoke(spec);
            var p = DesignGenerator.Generate(PlaneSpec.Upgrade(spec));
            return (p.Design, FlightModel.Analyze(p.Design, p.Meshes));
        }

        private static TankSpec Tank(double x, double y, double z, double kg, bool twin = false) => new TankSpec { Id = "t" + z, Position = new[] { x, y, z }, Kg = kg, Mirror = twin };

        [Fact]
        public void TheTanksSayHowMuchFuelThereIsAndWhereItWeighs()
        {
            var plain = Of(); double z = plain.Flight.CenterOfMass[2];
            var front = Of(s => s.Tanks.Add(Tank(0, 0, z + 2, 1500))); var rear = Of(s => s.Tanks.Add(Tank(0, 0, z - 2, 1500)));
            Assert.Equal(1500, front.Flight.FuelMassKg, 6); Assert.Equal(1500, front.Design.Mass.FuelKg, 6);
            // Full, the balance point goes toward the tank; empty, it no longer matters where the tank is.
            Assert.True(front.Flight.CenterOfMass[2] > rear.Flight.CenterOfMass[2] + 0.1);
            Assert.Equal(front.Flight.EmptyBalanceZ, rear.Flight.EmptyBalanceZ, 6);
            Assert.True(front.Flight.EmptyBalanceZ < front.Flight.CenterOfMass[2] && rear.Flight.EmptyBalanceZ > rear.Flight.CenterOfMass[2]);
            double moved = (front.Flight.CenterOfMass[2] - rear.Flight.CenterOfMass[2]) * front.Flight.GrossMassKg;
            Assert.InRange(moved / (4 * 1500), 0.999, 1.001);
        }

        [Fact]
        public void AMirroredTankCountsTwiceAndNoTankChangesNothing()
        {
            var twin = Of(s => { s.Mass.FuelKg = 9000; s.Tanks.Add(Tank(2, 0, -1, 400, true)); s.Tanks.Add(Tank(0, 0, 1, 300)); });
            Assert.Equal(3, twin.Design.Tanks.Count); Assert.Equal(1100, twin.Flight.FuelMassKg, 6); Assert.Equal(0, twin.Flight.FuelAt[0], 9);
            Assert.Equal((2 * 400 * -1 + 300 * 1) / 1100.0, twin.Flight.FuelAt[2], 9);
            Assert.Empty(Of().Design.Tanks); Assert.False(Of().Design.ShouldSerializeTanks());
            Assert.Null(FuelTanks.Sum(new[] { new FuelTankDef { Kg = 0 } })); Assert.Null(FuelTanks.Sum(null));
        }

        [Fact]
        public void ATankIsInAWingOrInTheBody()
        {
            var d = Of().Design; int i = d.Wings.FindIndex(p => Math.Abs(p.TipLeading[0] - p.RootLeading[0]) > 1); Assert.True(i >= 0);
            var w = d.Wings[i]; double[] middle = new[] { 0, 1, 2 }.Select(k => (w.RootLeading[k] + w.TipLeading[k] + w.RootTrailing[k] + w.TipTrailing[k]) / 4).ToArray();
            Assert.Equal(i, FuelTanks.WingOf(d, new FuelTankDef { Position = middle, Kg = 1 }));
            Assert.Equal(-1, FuelTanks.WingOf(d, new FuelTankDef { Position = new[] { middle[0], middle[1] + 5, middle[2] }, Kg = 1 }));
            Assert.Equal(-1, FuelTanks.WingOf(d, new FuelTankDef { Position = new[] { 0, middle[1], w.RootLeading[2] + 4 }, Kg = 1 }));
        }
    }
}
