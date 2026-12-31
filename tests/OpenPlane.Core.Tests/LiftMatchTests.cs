using OpenPlane.Core.Physics;
using Xunit;

namespace OpenPlane.Core.Tests
{
    public class LiftMatchTests
    {
        /// <summary>A jet's all-moving tail steers its nose even when it rolls the plane too; its flaperons, ailerons and slats don't, however big they are.</summary>
        [Fact]
        public void TheTailSteersTheNose()
        {
            // The short jet that dropped its nose on approach: tail 20 degrees of 4.6 m2 at 3.9 m behind; flaperon, aileron and wing without pitch.
            Assert.Equal(new[] { false, false, false, true, true }, LiftMatch.SteersPitch(new[] { (0.0, 7.9, 2.7), (0.0, 2.1, -0.9), (0.0, 0.9, -1.3), (20.0, 4.6, -3.9), (20.0, 4.6, -3.9) }));
            // A canard in front counts as well; a flaperon that takes a little pitch near the balance point doesn't.
            Assert.Equal(new[] { true, true, false }, LiftMatch.SteersPitch(new[] { (15.0, 2.0, 5.0), (-20.0, 3.0, -4.0), (5.0, 2.0, -0.8) }));
            // A flying wing's elevons are all it has, so they do.
            Assert.Equal(new[] { true, true, false }, LiftMatch.SteersPitch(new[] { (20.0, 2.0, -1.2), (20.0, 2.0, -1.2), (0.0, 30.0, 0.0) }));
            Assert.Equal(new[] { false, false }, LiftMatch.SteersPitch(new[] { (0.0, 3.0, -4.0), (double.NaN, 3.0, -4.0) }));
            Assert.Empty(LiftMatch.SteersPitch(new (double, double, double)[0]));
        }
    }
}
