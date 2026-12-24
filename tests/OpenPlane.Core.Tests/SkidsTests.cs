using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Skin;
using Xunit;

namespace OpenPlane.Core.Tests
{
    public class SkidsTests
    {
        [Fact]
        public void TheLegsReachTheBelly()
        {
            var g = DesignGenerator.Generate(Templates.LightHelicopter(), new List<MeshData>());
            var tops = Skids.Tops(g.Design, g.Meshes);
            Assert.Equal(g.Design.Gear.Count, tops.Count);
            var skids = g.Design.Gear.Zip(tops, (gear, top) => (gear, top)).Where(p => p.gear.Skid).ToList();
            Assert.Equal(2, skids.Count);
            foreach (var (gear, top) in skids)
            {
                Assert.Equal(2, top!.Length);
                Assert.True(top[0][2] > top[1][2]);
                foreach (var t in top)
                {
                    // On the skid's own side, further in than the skid, and higher than the place it is set at: the belly curves up there.
                    Assert.Equal(System.Math.Sign(gear.Position[0]), System.Math.Sign(t[0]));
                    Assert.InRange(System.Math.Abs(t[0]), 0.1, System.Math.Abs(gear.Position[0]) - 0.1);
                    Assert.InRange(t[1], gear.Position[1] + 0.1, gear.Position[1] + 0.8);
                }
            }
            // Both sides alike.
            Assert.Equal(skids[0].top![0][1], skids[1].top![0][1], 2);
        }

        [Fact]
        public void WheelsHaveNone()
            => Assert.All(Skids.Tops(DesignGenerator.Generate(Templates.Trainer(), new List<MeshData>()).Design, new List<MeshData>()), Assert.Null);

        [Fact]
        public void ASkidWithNoBodyOverItKeepsShortLegs()
        {
            var g = DesignGenerator.Generate(Templates.LightHelicopter(), new List<MeshData>());
            var top = Skids.Tops(g.Design, new List<MeshData>()).First(t => t != null)!;
            Assert.All(top, t => Assert.InRange(System.Math.Abs(t[0]), 0.5, 0.7));
        }
    }
}
