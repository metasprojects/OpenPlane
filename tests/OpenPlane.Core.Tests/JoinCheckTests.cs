using OpenPlane.Core.Multiplayer;
using Xunit;

namespace OpenPlane.Core.Tests
{
    /// <summary>The join check: plane fingerprints mixed into the game's build hash.</summary>
    public class JoinCheckTests
    {
        [Fact]
        public void SamePlanesMatchDifferentPlanesDont()
        {
            const uint game = 0x1A2B3C4D;
            Assert.Equal(JoinCheck.Mix(game, "abcd1234"), JoinCheck.Mix(game, "abcd1234"));
            Assert.NotEqual(JoinCheck.Mix(game, "abcd1234"), JoinCheck.Mix(game, "abcd1235"));
            Assert.NotEqual(game, JoinCheck.Mix(game, "abcd1234"));
            // No planes, or the game's "unknown" hash: unchanged.
            Assert.Equal(game, JoinCheck.Mix(game, "none"));
            Assert.Equal(game, JoinCheck.Mix(game, ""));
            Assert.Equal(0u, JoinCheck.Mix(0, "abcd1234"));
        }

        [Fact]
        public void ExplainsWhyAJoinWasRefused()
        {
            const uint game = 0x1A2B3C4D;
            uint a = JoinCheck.Mix(game, "aaaa"), b = JoinCheck.Mix(game, "bbbb");
            Assert.Equal(JoinCheck.Why.None, JoinCheck.Explain(a, a, game));
            Assert.Equal(JoinCheck.Why.HostHasNone, JoinCheck.Explain(a, game, game));
            Assert.Equal(JoinCheck.Why.YouHaveNone, JoinCheck.Explain(game, b, game));
            Assert.Equal(JoinCheck.Why.Different, JoinCheck.Explain(a, b, game));
            Assert.Equal(JoinCheck.Why.None, JoinCheck.Explain(a, 0, game));
            Assert.Contains("plane pack", JoinCheck.Message(JoinCheck.Why.YouHaveNone));
        }
    }
}
