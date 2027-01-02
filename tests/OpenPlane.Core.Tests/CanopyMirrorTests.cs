using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using Xunit;

namespace OpenPlane.Core.Tests
{
    /// <summary>The mirrors on a canopy's front bow: as big as the builder says, or none, so that the pilot sees past them.</summary>
    public class CanopyMirrorTests
    {
        [Fact]
        public void TheMirrorsAreAsWideAsAskedOrGone()
        {
            var s = Templates.StrikeFighter();
            (double wide, double high)? Of(double? mirror)
            {
                s.Cockpit!.Canopy = new CanopyDef { FrameM = 0.05, MirrorM = mirror }; Assert.True(CanopyFit.Apply(s));
                var m = s.Shapes.SingleOrDefault(x => x.Id == CanopyFit.MirrorsId); if (m == null) return null;
                // The middle one: the glass around the plane's own middle line.
                var mid = m.Vertices.Where(v => System.Math.Abs(v[0] + m.Position[0]) < 0.125).ToList();
                return (mid.Max(v => v[0]) - mid.Min(v => v[0]), mid.Max(v => v[1]) - mid.Min(v => v[1]));
            }
            var usual = Of(null)!.Value; var same = Of(0.16)!.Value; var small = Of(0.09)!.Value; var least = Of(0.055)!.Value;
            Assert.Equal(usual, same); Assert.InRange(usual.wide, 0.14, 0.16);
            Assert.InRange(small.wide, 0.07, 0.09); Assert.True(small.high < usual.high);
            Assert.InRange(least.wide, 0.04, 0.06); Assert.True(least.high > 0.002);
            Assert.Null(Of(0)); Assert.NotNull(Of(0.16));
            Assert.Equal(0.24, new CanopyDef { MirrorM = 5 }.Within().MirrorM); Assert.Null(new CanopyDef().Within().MirrorM);
        }
    }
}
