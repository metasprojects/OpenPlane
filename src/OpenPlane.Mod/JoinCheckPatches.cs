using System;
using HarmonyLib;
using NuclearOption.Networking.Authentication;
using NuclearOption.Networking.Lobbies;
using OpenPlane.Core.Multiplayer;

namespace OpenPlane.Mod
{
    /// <summary>
    /// Joining a game by address skips the lobby list (where OpenPlane's fingerprint in the game version keeps different plane
    /// sets apart). The game still compares build hashes when a player joins: OpenPlane mixes its plane fingerprint into that
    /// hash on both sides (<see cref="JoinCheck"/>), so a player with different planes is refused, and says why.
    /// </summary>
    [HarmonyPatch(typeof(NetworkAuthenticatorNuclearOption), nameof(NetworkAuthenticatorNuclearOption.GetBuildHash))]
    internal static class BuildHashPatch
    {
        /// <summary>The game's own hash, before mixing (for the message).</summary>
        internal static uint GameHash;

        private static void Postfix(ref uint __result)
        {
            GameHash = __result;
            if (Registry.Planes.Count == 0) return;
            __result = JoinCheck.Mix(__result, Registry.Signature);
        }
    }

    [HarmonyPatch(typeof(NetworkAuthenticatorNuclearOption), nameof(NetworkAuthenticatorNuclearOption.HandleBuildHashMismatch))]
    internal static class BuildHashMismatchPatch
    {
        // __1: the second argument (the message from the host); its name in the game isn't relied on.
        private static bool Prefix(NetworkAuthenticatorNuclearOption.BuildHashMismatch __1)
        {
            try
            {
                uint mine = NetworkAuthenticatorNuclearOption.GetBuildHash();
                var why = JoinCheck.Explain(mine, __1.BuildHash, BuildHashPatch.GameHash);
                if (why == JoinCheck.Why.None) return true;
                Plugin.Log.LogWarning($"Join refused by the host: {why} (mine {mine:X8}, host {__1.BuildHash:X8}, game {BuildHashPatch.GameHash:X8}, planes {Registry.Signature}).");
                FlashErrorMessageSingleton.ShowError(JoinCheck.Message(why), 20f);
                return false;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Join check message failed, showing the game's: " + e.Message);
                return true;
            }
        }
    }
}
