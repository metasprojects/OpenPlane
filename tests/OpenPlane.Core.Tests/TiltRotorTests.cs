using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;
using OpenPlane.Core.Physics;
using Xunit;
using Xunit.Abstractions;

namespace OpenPlane.Core.Tests
{
    public class TiltRotorTests
    {
        private readonly ITestOutputHelper _out;
        public TiltRotorTests(ITestOutputHelper output) { _out = output; }

        private static (AircraftDesign d, List<MeshData> m, FlightReport f) Build(PlaneSpec s)
        {
            var g = DesignGenerator.Generate(s, new List<MeshData>());
            return (g.Design, g.Meshes, FlightModel.Analyze(g.Design, g.Meshes));
        }

        [Fact]
        public void TheStarterPlaneHovers()
        {
            var (d, m, f) = Build(Templates.TiltRotor());
            _out.WriteLine($"empty {f.EmptyMassKg:0} fuel {f.FuelMassKg:0} gross {f.GrossMassKg:0} lifts {f.HoverLiftKg:0} margin {f.StaticMarginPercent:0.0}% (game {f.GameMarginPercent:0.0}%) stall {f.StallSpeedMs:0} T/W {f.ThrustToWeight:0.00} CG {string.Join(", ", f.CenterOfMass.Select(x => x.ToString("0.00")))} runway {f.RunwayNeededM:0} top {f.Performance?.TopSpeedMs:0}");
            foreach (var c in f.Checks) _out.WriteLine(c.ToString());
            Assert.Equal(DonorPicker.TiltKey, d.Donor);
            Assert.True(f.HoverLiftKg > f.GrossMassKg, "it should hover with full fuel");
            Assert.Equal(0, f.RunwayNeededM);
            Assert.Contains(f.Checks, c => c.Message.StartsWith("It hovers with full fuel"));
            // Everything that tilts turns about one line, on the wing, behind the propellers and close to the balance point.
            var pivots = f.TiltPivots!;
            Assert.Equal(2, pivots.Count);
            Assert.All(pivots, p => { Assert.Equal(pivots[0][2], p[2], 6); Assert.Equal(5.95, System.Math.Abs(p[0]), 6); });
            Assert.InRange(pivots[0][2] - f.CenterOfMass[2], -0.6, 0.6);   // it hovers level
            var nacelles = m.Where(x => x.Motion?.Driver == MotionDef.Tilt).ToList();
            Assert.Equal(2, nacelles.Count);
            Assert.All(nacelles, n => { Assert.Equal(pivots[0][2], n.Motion!.Pivot[2], 6); Assert.Equal(-90, n.Motion.Amount); });
            Assert.Contains(nacelles, n => n.Motion!.Pivot[0] > 0); Assert.Contains(nacelles, n => n.Motion!.Pivot[0] < 0);
        }

        [Fact]
        public void TiltingTurnsThePropellersStraightUp()
        {
            var (d, m, _) = Build(Templates.TiltRotor());
            var n = m.First(x => x.Motion?.Driver == MotionDef.Tilt).Motion!;
            var e = d.Engines.First(x => x.TiltPivot![0] == n.Pivot[0]);
            // Design space is left-handed like the game's: a turn of -90 about +x takes forward to up.
            var from = Vec3.FromArray(e.Position) - Vec3.FromArray(n.Pivot);
            double a = n.Amount * System.Math.PI / 180;
            var up = new Vec3(from.X, from.Y * System.Math.Cos(a) - from.Z * System.Math.Sin(a), from.Y * System.Math.Sin(a) + from.Z * System.Math.Cos(a));
            Assert.True(from.Z > 1 && System.Math.Abs(up.Y - from.Z) < 0.1 && System.Math.Abs(up.Z) < 0.2, $"{from} -> {up}");
        }

        [Fact]
        public void AWingTiltsWholeOrFromAShareOfItsSpan()
        {
            var s = Templates.TiltRotor();
            Assert.All(Build(s).d.Wings, w => Assert.Null(w.TiltPivot));
            s.Wings[0].TiltFrom = 0;
            var whole = Build(s);
            Assert.Equal(2, whole.d.Wings.Count(w => w.TiltPivot != null));
            Assert.Equal(whole.f.TiltPivots![0][2], whole.d.Wings.First(w => w.TiltPivot != null).TiltPivot![2], 6);
            s.Wings[0].TiltFrom = 0.4;
            var part = Build(s);
            Assert.Equal(whole.d.Wings.Count + 2, part.d.Wings.Count);
            var outer = part.d.Wings.Where(w => w.TiltPivot != null).ToList();
            Assert.Equal(2, outer.Count);
            Assert.All(outer, w => { Assert.True(System.Math.Abs(w.RootLeading[0]) > 2); Assert.Null(w.FoldDeg); });
            Assert.Equal(whole.f.WingAreaM2, part.f.WingAreaM2, 2);
            // It comes back the same from the saved plane.
            var back = OplanePackage.FromJson<AircraftDesign>(OplanePackage.ToJson(part.d));
            Assert.Equal(2, back.Wings.Count(w => w.TiltPivot != null));
            Assert.Equal(2, back.Engines.Count(TiltRotors.Tilts));
            // A finished plane opened without its builder settings keeps tilting too: its wings, propellers and nacelles.
            var again = SpecFromDesign.Create(part.d, part.m);
            var g = DesignGenerator.Generate(again, part.m);
            Assert.Equal(2, g.Design.Wings.Count(w => w.TiltPivot != null));
            Assert.Equal(2, g.Design.Engines.Count(TiltRotors.Tilts));
            Assert.Equal(2, g.Meshes.Count(x => x.Motion?.Driver == MotionDef.Tilt));
        }

        [Fact]
        public void WithoutTiltingEnginesNothingTilts()
        {
            var s = Templates.TiltRotor();
            s.Engines[0].Hover = null; s.Wings[0].TiltFrom = 0;
            var (d, m, f) = Build(s);
            Assert.Equal("COIN", d.Donor);
            Assert.Null(f.TiltPivots);
            Assert.All(d.Wings, w => Assert.Null(w.TiltPivot));
            Assert.DoesNotContain(m, x => x.Motion?.Driver == MotionDef.Tilt);
            Assert.True(f.RunwayNeededM > 0);
        }

        [Fact]
        public void TooWeakToHoverIsSaid()
        {
            var s = Templates.TiltRotor();
            s.Engines[0].PowerKw = 300;
            var (_, _, f) = Build(s);
            Assert.Contains(f.Checks, c => c.Level == CheckLevel.Problem && c.Message.StartsWith("Too weak to hover"));
        }

        // The game's two propellers (its ConstantSpeedProp numbers), with the power each gets.
        private static readonly PropBlades Tilt = new PropBlades { Blades = 7, LengthM = 4.83, Efficiency = 0.2, Drag = 0.007, LimitRpm = 600, TargetAoaDeg = 6 };
        private static readonly PropBlades Coin = new PropBlades { Blades = 6, LengthM = 1.269, Efficiency = 0.38, Drag = 0.0006, LimitRpm = 2400, TargetAoaDeg = 7 };

        [Theory]
        [InlineData(3400, 95)] [InlineData(1500, 55)] [InlineData(4725, 150)]
        public void TheTiltWingsPropellersGiveTheDesignsThrust(double kw, double kn) => Matches(Tilt, 4725, kw, kn);

        [Theory]
        [InlineData(820, 15.4)] [InlineData(1500, 24)] [InlineData(120, 3)]
        public void TheTrainersPropellerGivesTheDesignsThrust(double kw, double kn) => Matches(Coin, 1500, kw, kn);

        /// <summary>In flight the game's propeller fades faster than the design's: at 102 m/s it gave 5.9 kN in the game where the test stand says 7.1.</summary>
        [Fact]
        public void InFlightTheGamesPropellerIsHelpedToTheDesignsPull()
        {
            var b = Coin.For(1500e3, 15045, 819.8e3);
            _out.WriteLine(string.Join(", ", Enumerable.Range(0, 13).Select(i => $"{20 * i}: {b.Full(819.8e3, 20 * i).thrustN / 1000:0.0}")));
            Assert.InRange(b.Full(819.8e3, 102).thrustN, 5600, 6400);
            foreach (var t in Templates.All.Where(t => t.Id != "blank"))
            {
                var d = DesignGenerator.Generate(t.Create()).Design;
                var props = d.Engines.Where(e => (e.PowerKw ?? 0) > 0 && (e.Type ?? "").EndsWith("prop")).ToList();
                if (props.Count == 0 || TiltRotors.Any(d)) continue;
                double kw = props.Sum(e => e.PowerKw!.Value) * 1000, n = props.Sum(e => e.MaxThrustN);
                var fit = Coin.For(1500e3, n, kw); var shares = PropBlades.Shares(new[] { fit }, kw, props, 0);
                _out.WriteLine($"{t.Id}: {kw / 1000:0} kW, {n / 1000:0.0} kN; " + string.Join(", ", shares.Select((x, i) => $"{20 * i}: {x:0.00}")));
                Assert.Equal(1, shares[0]);
                Assert.All(shares, x => Assert.InRange(x, 0.6, 1.8));
                for (int i = 1; i < shares.Length; i++) Assert.True(System.Math.Abs(shares[i] - shares[i - 1]) < 0.35, $"{t.Id}: jumps at {20 * i} m/s");
            }
        }

        private void Matches(PropBlades stock, double stockKw, double kw, double kn)
        {
            var was = stock.Full(stockKw * 1000);
            var b = stock.For(stockKw * 1000, kn * 1000, kw * 1000);
            var now = b.Full(kw * 1000);
            _out.WriteLine($"stock {was.thrustN / 1000:0.0} kN for {was.powerW / 1000:0} kW at {was.rpmShare:0.000}; now {now.thrustN / 1000:0.0} kN for {now.powerW / 1000:0} kW at {now.rpmShare:0.000}, " +
                           $"efficiency {stock.Efficiency} -> {b.Efficiency:0.000}, blades at {stock.TargetAoaDeg} -> {b.TargetAoaDeg:0.0} degrees");
            Assert.InRange(now.thrustN / 1000, kn * 0.93, kn * 1.07);
            Assert.InRange(now.powerW / 1000, kw * 0.85, kw * 1.02);
            Assert.InRange(b.TargetAoaDeg, 2, 20);
        }
    }
}
