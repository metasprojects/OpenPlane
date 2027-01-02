using System.Linq;
using OpenPlane.Core;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using Xunit;
using Xunit.Abstractions;

namespace OpenPlane.Core.Tests
{
    /// <summary>Ramjets by speed, batteries, fuel burnt and range.</summary>
    public class EngineCurveTests
    {
        private readonly ITestOutputHelper _out;
        public EngineCurveTests(ITestOutputHelper output) { _out = output; }

        private static (AircraftDesign d, FlightReport r, PlaneSpec back) Fly(string template, string? variant)
        {
            var spec = Templates.Find(template)!.Create();
            foreach (var e in spec.Engines) if (variant != null) e.Variant = variant;
            var g = DesignGenerator.Generate(spec);
            var read = OplanePackage.FromJson<AircraftDesign>(OplanePackage.ToJson(g.Design));
            return (read, FlightModel.Analyze(read, g.Meshes), SpecFromDesign.Create(read, g.Meshes));
        }

        /// <summary>
        /// Two real fighters with a published range on their own fuel (F/A-18C: 2,010 km, Su-27: 3,530 km). The two figures are flown to different
        /// rules, so one formula can't hit both; before the fighter engines' own burn it gave the Hornet more than twice as much.
        /// </summary>
        [Theory]
        [InlineData("F/A-18C", 10433, 4926, 37.16, 4.0, 190, 48900, 78700, 2010)]
        [InlineData("Su-27", 16380, 9400, 62, 3.5, 300, 75200, 122600, 3530)]
        public void RangeIsNearRealFighters(string name, double empty, double fuel, double wing, double aspect, double wetted, double dry, double wet, double published)
        {
            var d = new AircraftDesign(); for (int i = 0; i < 2; i++) d.Engines.Add(new EngineDef { Type = "turbofan", MaxThrustN = dry, AfterburnerThrustN = wet });
            var p = Performance.Estimate(d, new FlightReport { EmptyMassKg = empty + 200, FuelMassKg = fuel, WingAreaM2 = wing, MainAspectRatio = aspect, AspectRatio = aspect }, wetted);
            _out.WriteLine($"{name}: {p.RangeKm} km, published {published}");
            Assert.InRange(p.RangeKm / published, 0.8, 1.75);
        }

        [Fact]
        public void ARamjetNeedsSpeed()
        {
            Assert.Equal(0, EngineCurves.Share(EngineCurves.Ramjet, 0.4));
            Assert.InRange(EngineCurves.Share(EngineCurves.Ramjet, 1.5), 0.45, 0.55);
            Assert.Equal(1, EngineCurves.Share(EngineCurves.Ramjet, 2.6), 6);
            Assert.True(EngineCurves.Share(EngineCurves.Ramjet, 4.5) < 1);
            Assert.Equal(1, EngineCurves.Share("turbofan", 0));

            var (d, r, back) = Fly("fighter", "ramjet");
            Assert.All(d.Engines, e => Assert.Equal(EngineCurves.Ramjet, e.Type));
            Assert.All(back.Engines, e => Assert.Equal("ramjet", e.Variant));
            // Nothing but ramjets: a booster gets it off the ground, and falls silent once they pull.
            Assert.InRange(r.BoosterN / (r.GrossMassKg * 9.81), 0.55, 0.65);
            Assert.Equal(1, EngineCurves.Share(EngineCurves.Booster, 1));
            Assert.Equal(0, EngineCurves.Share(EngineCurves.Booster, 1.7));
            Assert.Equal(0, Fly("fighter", null).r.BoosterN);
        }

        [Fact]
        public void AnElectricPlaneFliesOnItsBattery()
        {
            var electric = Fly("trainer", "electric"); var piston = Fly("trainer", "piston");
            Assert.All(electric.d.Engines, e => Assert.True(EngineCurves.IsElectric(e)));
            Assert.All(electric.back.Engines, e => Assert.Equal("electric", e.Variant));
            _out.WriteLine($"trainer electric {electric.r.Performance!.RangeKm} km / {electric.r.Performance.EnduranceMin} min, piston {piston.r.Performance!.RangeKm} km / {piston.r.Performance.EnduranceMin} min");
            Assert.InRange(electric.r.Performance.RangeKm, 10, 0.25 * piston.r.Performance.RangeKm);
        }

        [Fact]
        public void EveryTemplateHasARange()
        {
            foreach (var t in Templates.All.Where(t => t.Id != "blank"))
            {
                var p = Fly(t.Id, null).r.Performance!;
                _out.WriteLine($"{t.Id}: {p.RangeKm} km at {p.RangeSpeedMs} m/s and {p.RangeAltitudeM} m, {p.EnduranceMin} min; shock drag {p.ShockDragPeak}, top {p.TopSpeedSeaLevelMs} / {p.TopSpeedMs} m/s (Mach {p.TopSpeedMach})");
                Assert.InRange(p.RangeKm, 150, 20000);
                Assert.InRange(p.EnduranceMin, 20, 3000);
                Assert.True(p.RangeSpeedMs > 30 && p.RangeSpeedMs <= p.TopSpeedMs + 1);
            }
        }
    }
}
