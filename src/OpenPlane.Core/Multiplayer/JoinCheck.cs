using System.Text;

namespace OpenPlane.Core.Multiplayer
{
    /// <summary>
    /// The check when a player joins a game directly (by address, which skips the lobby list). Nuclear Option sends a build
    /// hash when joining and refuses a player whose hash differs from the host's; OpenPlane mixes its plane fingerprint into
    /// that hash, so players with different OpenPlane planes are refused with a clear message instead of joining and
    /// falling out of step. A player without OpenPlane planes keeps the game's own hash.
    /// </summary>
    public static class JoinCheck
    {
        public enum Why { None, HostHasNone, YouHaveNone, Different }

        /// <summary>The build hash to send and compare: the game's, mixed with the plane fingerprint. 0 (the game's "unknown")
        /// stays 0, and so does a player without planes (an empty or "none" signature).</summary>
        public static uint Mix(uint gameHash, string? signature)
        {
            if (gameHash == 0 || string.IsNullOrEmpty(signature) || signature == "none") return gameHash;
            uint h = 2166136261;
            foreach (byte b in Encoding.UTF8.GetBytes("openplane|" + signature)) { h ^= b; h *= 16777619; }
            uint mixed = gameHash ^ h;
            return mixed == 0 ? 1u : mixed;
        }

        /// <summary>Why a join was refused, from the player's hash, the host's and the game's own (unmixed) hash.</summary>
        public static Why Explain(uint mine, uint host, uint game)
        {
            if (mine == 0 || host == 0 || mine == host) return Why.None;
            if (host == game && mine != game) return Why.HostHasNone;
            if (mine == game && host != game) return Why.YouHaveNone;
            return Why.Different;
        }

        public static string Message(Why why) => why switch
        {
            Why.HostHasNone => "Can't join: you have OpenPlane planes and the host doesn't. Players need the same OpenPlane planes to play together (or the host runs a different game version).",
            Why.YouHaveNone => "Can't join: the host has OpenPlane planes and you don't. Get their plane pack (OpenPlane, Playing together), or the host runs a different game version.",
            Why.Different => "Can't join: the host has different OpenPlane planes from yours, or a different game version. Swap plane packs in OpenPlane (Playing together) so you both have the same planes.",
            _ => "",
        };
    }
}
