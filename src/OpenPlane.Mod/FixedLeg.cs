using HarmonyLib;
using UnityEngine;

namespace OpenPlane.Mod
{
    /// <summary>Marks a landing-gear leg that doesn't fold (a design whose wheels are fixed).</summary>
    internal sealed class FixedLeg : MonoBehaviour { }

    /// <summary>
    /// A fixed leg stays down, sprung and dragging, whatever the gear lever says: the game's gear state itself goes on as usual, so
    /// its landing helpers and AI work as on any plane.
    /// </summary>
    [HarmonyPatch(typeof(LandingGear), "LandingGear_OnSetGear")]
    internal static class FixedLegPatch
    {
        private static bool Prefix(LandingGear __instance, ref Aircraft.OnSetGear e)
        {
            if (e.gearState == LandingGear.GearState.LockedExtended || __instance.GetComponent<FixedLeg>() == null) return true;
            if (e.gearState != LandingGear.GearState.LockedRetracted) return false;   // no folding, no folding sound
            e.gearState = LandingGear.GearState.LockedExtended;
            return true;
        }
    }
}
