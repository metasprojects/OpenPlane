using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Physics;
using Xunit;
using Xunit.Abstractions;

namespace OpenPlane.Core.Tests
{
    /// <summary>The builder's performance estimate: sane numbers for every template, and the physics behind it.</summary>
    public class PerformanceTests
    {
        private readonly ITestOutputHelper _out;
        public PerformanceTests(ITestOutputHelper output) { _out = output; }

        private static PerformanceEstimate Of(string template)
        {
            var g = DesignGenerator.Generate(Templates.Find(template)!.Create());
            return FlightModel.Analyze(g.Design, g.Meshes).Performance!;
        }

        [Fact]
        public void AtmosphereMatchesTheStandard()
        {
            var (rho0, a0) = Performance.Atmosphere(0);
            Assert.Equal(1.225, rho0, 3);
            Assert.Equal(340.3, a0, 0);
            var (rho11, a11) = Performance.Atmosphere(11000);
            Assert.Equal(0.364, rho11, 2);
            Assert.Equal(295.1, a11, 0);
        }

        [Fact]
        public void EveryTemplateGetsSaneNumbers()
        {
            var all = Templates.All.Where(t => t.Id != "blank").Select(t => (t.Id, p: Of(t.Id))).ToList();
            foreach (var (id, p) in all)
                _out.WriteLine($"{id}: {p.MassKg} kg, top {p.TopSpeedSeaLevelMs:0} m/s at sea level, {p.TopSpeedMs:0} m/s (Mach {p.TopSpeedMach}) at {p.TopSpeedAltitudeM} m, " +
                               $"dry {p.TopSpeedDryMs:0}, climb {p.ClimbRateMs:0} m/s, ceiling {p.CeilingM} m, sustained {p.SustainedTurnDegS}°/s at {p.SustainedTurnSpeedMs:0} m/s " +
                               $"({p.SustainedTurnG} g), instant {p.InstantTurnDegS}°/s at {p.CornerSpeedMs:0} m/s, cd0 {p.ZeroLiftDrag}, k {p.InducedDragFactor}");
            foreach (var (id, p) in all)
            {
                Assert.InRange(p.TopSpeedSeaLevelMs, 60, 700);
                Assert.True(p.TopSpeedMs >= p.TopSpeedSeaLevelMs);
                Assert.InRange(p.ClimbRateMs, 2, 900);
                Assert.InRange(p.CeilingM, 2000, 20000);
                Assert.InRange(p.SustainedTurnDegS, 3, 60);
                Assert.True(p.InstantTurnDegS >= p.SustainedTurnDegS);
                Assert.InRange(p.ZeroLiftDrag, 0.008, 0.06);
            }
        }

        [Fact]
        public void TheTrainerIsSlowerThanTheJets()
        {
            var trainer = Of("trainer");
            var fighter = Of("fighter");
            Assert.True(trainer.TopSpeedSeaLevelMs < 160, $"trainer {trainer.TopSpeedSeaLevelMs}");
            Assert.True(fighter.TopSpeedSeaLevelMs > 1.8 * trainer.TopSpeedSeaLevelMs);
            Assert.True(fighter.TopSpeedDryMs > 0 && fighter.TopSpeedDryMs < fighter.TopSpeedSeaLevelMs); // its afterburner helps
            Assert.Equal(0, trainer.TopSpeedDryMs);
        }

        [Fact]
        public void MoreThrustMeansFasterAndBetterClimb()
        {
            var g = DesignGenerator.Generate(Templates.Fighter());   // its weight is worked out; the finished fighter's was weighed by hand
            var before = FlightModel.Analyze(g.Design, g.Meshes).Performance!;
            foreach (var e in g.Design.Engines) { e.MaxThrustN *= 1.5; e.AfterburnerThrustN *= 1.5; }
            var after = FlightModel.Analyze(g.Design, g.Meshes).Performance!;
            _out.WriteLine($"before: {before.MassKg} kg, top {before.TopSpeedSeaLevelMs}, climb {before.ClimbRateMs}, turn {before.SustainedTurnDegS}; " +
                           $"after: {after.MassKg} kg, top {after.TopSpeedSeaLevelMs}, climb {after.ClimbRateMs}, turn {after.SustainedTurnDegS}");
            Assert.True(after.TopSpeedSeaLevelMs > before.TopSpeedSeaLevelMs);
            Assert.True(after.ClimbRateMs > before.ClimbRateMs);
            Assert.True(after.MassKg > before.MassKg); // bigger engines weigh more, so a lift-limited turn can get slower
        }

        [Fact]
        public void TheDragRisesPastMachPointEightFive()
        {
            Assert.Equal(0, Performance.ShockShare(0.8));
            Assert.True(Performance.ShockShare(1.0) > Performance.ShockShare(0.9));
            Assert.Equal(1, Performance.ShockShare(1.05), 6);
            Assert.True(Performance.ShockShare(1.6) < 1);
            // Without a body to slice it is a share of the skin's drag; a wildly lumpy plane stops at six times that.
            Assert.Equal(0.026, Performance.ShockPeak(null, 30, 0.02), 6);
        }

        [Fact]
        public void ASmootherPlaneIsFaster()
        {
            var g = DesignGenerator.Generate(Templates.Find("fighter")!.Create());
            var before = FlightModel.Analyze(g.Design, g.Meshes);
            // A fat drum round the middle of the body, where the wing already is.
            var spec = Templates.Find("fighter")!.Create();
            double mid = before.Area!.BumpZ != 0 ? before.Area.BumpZ : 0;
            spec.Fuselages.Add(new FuselageSpec
            {
                Id = "drum", Name = "Drum", Sides = 24,
                Rings = { new FuselageRing { Z = mid + 0.8, Width = 0.3, Height = 0.3 }, new FuselageRing { Z = mid + 0.4, Width = 2.6, Height = 2.6 }, new FuselageRing { Z = mid - 0.4, Width = 2.6, Height = 2.6 }, new FuselageRing { Z = mid - 0.8, Width = 0.3, Height = 0.3 } },
            });
            var h = DesignGenerator.Generate(spec);
            var after = FlightModel.Analyze(h.Design, h.Meshes);
            _out.WriteLine($"smooth: shock {before.Performance!.ShockDragPeak}, top {before.Performance.TopSpeedMs}; with a drum: {after.Performance!.ShockDragPeak}, top {after.Performance.TopSpeedMs}");
            Assert.True(after.Performance.ShockDragPeak > 1.5 * before.Performance.ShockDragPeak);
            Assert.True(after.Performance.TopSpeedMs < before.Performance.TopSpeedMs);
        }
    }
}
