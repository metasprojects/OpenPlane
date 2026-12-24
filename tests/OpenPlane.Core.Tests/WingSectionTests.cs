using System;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;
using OpenPlane.Core.Physics;
using OpenPlane.Core.Skin;
using Xunit;

namespace OpenPlane.Core.Tests
{
    public class WingSectionTests
    {
        private static double Deg(double rad) => rad * 180 / System.Math.PI;

        [Fact]
        public void TheNumbersAreTheBooks()
        {
            // Thin-aerofoil theory: NACA 2412 stops lifting near -2.1 degrees, 4412 near -4.2 (Abbott and von Doenhoff).
            Assert.InRange(Deg(new WingSection { Camber = 0.02, CamberAt = 0.4 }.ZeroLiftAngle()), -2.2, -1.95);
            Assert.InRange(Deg(new WingSection { Camber = 0.04, CamberAt = 0.4 }.ZeroLiftAngle()), -4.3, -4.0);
            Assert.Equal(0, new WingSection { Sharp = true }.ZeroLiftAngle(), 9);
            // Reflex takes some of that lift back.
            Assert.True(new WingSection { Camber = 0.02, Reflex = 0.01 }.ZeroLiftAngle() > new WingSection { Camber = 0.02 }.ZeroLiftAngle() + 0.005);
            var s = new WingSection { Camber = 0.03, CamberAt = 0.35, Reflex = 0.01 };
            Assert.Equal(0, s.Line(0), 9); Assert.Equal(0, s.Line(1), 9);
            for (double x = 0.02; x < 1; x += 0.05) Assert.Equal((s.Line(x + 1e-6) - s.Line(x - 1e-6)) / 2e-6, s.Slope(x), 4);
        }

        [Fact]
        public void APlainSectionIsNotSaved()
        {
            Assert.Null(WingSection.Of(new WingSection()));
            var odd = WingSection.Of(new WingSection { Camber = double.NaN, CamberAt = 7, TipThickness = 9, Reflex = -1 })!;
            Assert.Equal((0, 0.8, 0.3, 0), (odd.Camber, odd.CamberAt, odd.TipThickness!.Value, odd.Reflex));
        }

        [Fact]
        public void ACamberedWingIsCurvedLiftsMoreAndSurvivesSaving()
        {
            var plain = Templates.Trainer();
            var spec = Templates.Trainer();
            var wing = spec.Wings.First(w => !w.Vertical);
            wing.Section = new WingSection { Camber = 0.04, CamberAt = 0.4, TipThickness = 0.08 };
            var a = DesignGenerator.Generate(plain); var b = DesignGenerator.Generate(spec);
            var panel = b.Design.Wings[0];
            Assert.Equal(0.04, panel.Section!.Camber);
            Assert.All(b.Design.Wings.Where(w => w.Name.StartsWith(wing.Name)), w => Assert.NotNull(w.Section));   // the left twin too

            // Its middle stands up where the camber is; its nose and end stay on the chord line.
            SkinMesh M(AircraftDesign d) => WingShape.Of(d)[0].Panel();
            SkinMesh flat = M(a.Design), curved = M(b.Design);
            var up = Vec3.FromArray(panel.Up).Normalized;
            double Mean(SkinMesh m) => Enumerable.Range(0, m.Positions.Count / 3).Average(i => Vec3.Dot(new Vec3(m.Positions[i * 3], m.Positions[i * 3 + 1], m.Positions[i * 3 + 2]), up));
            Assert.InRange(Mean(curved) - Mean(flat), 0.01 * wing.RootChord, 0.04 * wing.RootChord);
            for (int i = 0; i < curved.Triangles.Count; i += 3)
            {
                Vec3 P(int k) { int q = curved.Triangles[i + k] * 3; return new Vec3(curved.Positions[q], curved.Positions[q + 1], curved.Positions[q + 2]); }
                Vec3 N(int k) { int q = curved.Triangles[i + k] * 3; return new Vec3(curved.Normals[q], curved.Normals[q + 1], curved.Normals[q + 2]); }
                Assert.True(Vec3.Dot(Vec3.Cross(P(1) - P(0), P(2) - P(0)), N(0) + N(1) + N(2)) >= -1e-9);
            }

            // The app's numbers follow: more lift before the stall, so it flies slower.
            var fa = FlightModel.Analyze(a.Design, a.Meshes); var fb = FlightModel.Analyze(b.Design, b.Meshes);
            Assert.Equal(1.3, fa.MostLift);
            Assert.InRange(fb.MostLift, 1.4, 1.5);
            Assert.True(fb.StallSpeedMs < fa.StallSpeedMs * 0.97);

            // In the game it lifts as if it were turned nose-up by the angle the camber is worth.
            double[] lift = WingSection.LiftUp(panel);
            Assert.InRange(Deg(System.Math.Acos(Vec3.Dot(Vec3.FromArray(lift), up))), 4.0, 4.3);
            Assert.True(lift[2] < up.Z);
            Assert.Same(a.Design.Wings[0].Up, WingSection.LiftUp(a.Design.Wings[0]));

            var again = SpecFromDesign.Create(b.Design, b.Meshes);
            Assert.True(WingSection.Same(panel.Section, DesignGenerator.Generate(again).Design.Wings[0].Section));
        }
    }
}
