using System;
using HarmonyLib;

namespace OpenPlane.Mod
{
    /// <summary>
    /// The game's plane pilots know no turrets: a turret counts as a gun that shoots where the nose points, so they dive at the target, and a
    /// big plane never pulls out again. With a turret chosen, an OpenPlane plane keeps flying to its target and over it instead, and the
    /// turrets, which find and shoot targets by themselves, do the work.
    /// </summary>
    [HarmonyPatch(typeof(AIPilotCombatModes), "SetCombatMode")]
    internal static class TurretFlyingPatch
    {
        private static readonly AccessTools.FieldRef<PilotBaseState, Aircraft> AircraftOf = AccessTools.FieldRefAccess<PilotBaseState, Aircraft>("aircraft");

        private static bool Prefix(AIPilotCombatModes __instance, AIPilotCombatModes.AttackMode newCombatMode)
        {
            try
            {
                if (newCombatMode != AIPilotCombatModes.AttackMode.UsingFixedGuns) return true;
                var a = AircraftOf(__instance);
                return a == null || !Registry.IsOurs(a.definition) || a.weaponManager?.currentWeaponStation?.HasTurret() != true;
            }
            catch { return true; }
        }
    }
}
