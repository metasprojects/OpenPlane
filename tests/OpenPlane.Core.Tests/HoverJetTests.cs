using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using Xunit;

namespace OpenPlane.Core.Tests
{
    public class HoverJetTests
    {
        private static PlaneSpec Jet(double dryKn = 200)
        {
            var spec = Templates.Find("strike")!.Create();
            spec.Donor = DonorPicker.Auto;
            foreach (var e in spec.Engines) { e.Hover = true; e.ThrustKn = dryKn / spec.Engines.Sum(x => x.Mirror ? 2 : 1); e.AfterburnerKn = 0; e.Sizing = EngineSpec.SizingThrust; }
            return spec;
        }

        [Fact]
        public void NozzlesBalanceAroundTheWeight()
        {
            var g = DesignGenerator.Generate(Jet(), new List<MeshData>());
            var n = g.Design.HoverNozzles!;
            Assert.True(n.Count >= 3);
            Assert.Equal(1, n.Sum(x => x.Share), 6);
            Assert.Equal(DonorPicker.HoverKey, g.Design.Donor);
            var r = FlightModel.Analyze(g.Design, g.Meshes);
            // Pointing down, the nozzles together push up through the balance point: the plane neither tips nor rolls.
            Assert.Equal(r.CenterOfMass[2], n.Sum(x => x.Share * x.Position[2]), 1);
            Assert.Equal(0, n.Sum(x => x.Share * x.Position[0]), 2);
            var front = n.Where(x => x.Front).ToList();
            Assert.Equal(2, front.Count);
            Assert.All(front, x => Assert.InRange(System.Math.Abs(x.Position[0]), 0.3, 2.6));
            Assert.Contains(r.Checks, c => c.Message.StartsWith("It hovers"));
        }

        [Fact]
        public void NozzleShapesFaceOutwards()
        {
            var g = DesignGenerator.Generate(Jet(), new List<MeshData>());
            foreach (var n in g.Design.HoverNozzles!)
            {
                var m = g.Meshes[n.MeshIndex];
                Assert.Equal(MeshData.Hover, m.Role);
                double volume = 0; var v = m.Vertices; var t = m.Triangles;
                for (int i = 0; i < t.Length; i += 3)
                {
                    double[] P(int k) => new[] { v[t[i + k] * 3] - n.Position[0], v[t[i + k] * 3 + 1] - n.Position[1], v[t[i + k] * 3 + 2] - n.Position[2] };
                    var a = P(0); var b = P(1); var c = P(2);
                    volume += (a[0] * (b[1] * c[2] - b[2] * c[1]) + a[1] * (b[2] * c[0] - b[0] * c[2]) + a[2] * (b[0] * c[1] - b[1] * c[0])) / 6;
                }
                Assert.True(volume > 0);
            }
        }

        [Fact]
        public void TooHeavyAndTooWeakAreSaid()
        {
            var g = DesignGenerator.Generate(Jet(30), new List<MeshData>());
            Assert.Contains(FlightModel.Analyze(g.Design, g.Meshes).Checks, c => c.Level == CheckLevel.Problem && c.Message.StartsWith("Too weak to hover"));
            var spec = Jet(); spec.Donor = "Fighter1";
            var other = DesignGenerator.Generate(spec, new List<MeshData>());
            Assert.Contains(FlightModel.Analyze(other.Design, other.Meshes).Checks, c => c.Message.Contains("set the stock plane it's built on to automatic"));
        }

        [Fact]
        public void ItSurvivesTheFileAndPlainJetsStayTheSame()
        {
            var g = DesignGenerator.Generate(Jet(), new List<MeshData>());
            var back = OplanePackage.FromJson<AircraftDesign>(OplanePackage.ToJson(g.Design));
            Assert.Equal(g.Design.HoverNozzles!.Count, back.HoverNozzles!.Count);
            var spec = SpecFromDesign.Create(back, g.Meshes);
            Assert.All(spec.Engines, e => Assert.True(e.Hover));
            // Made again from the file: the same nozzles, not twice as many.
            var again = DesignGenerator.Generate(spec, g.Meshes);
            Assert.Equal(g.Design.HoverNozzles.Count, again.Design.HoverNozzles!.Count);
            Assert.Equal(g.Meshes.Count(m => m.Role == MeshData.Hover), again.Meshes.Count(m => m.Role == MeshData.Hover));

            var plain = DesignGenerator.Generate(Templates.Find("strike")!.Create(), new List<MeshData>());
            Assert.Null(plain.Design.HoverNozzles);
            Assert.DoesNotContain("hover", OplanePackage.ToJson(plain.Design));
        }
    }
}
