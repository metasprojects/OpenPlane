using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BepInEx.Configuration;

namespace OpenPlane.Mod
{
    /// <summary>
    /// What a host allows in the games it runs (single-player, a hosted lobby or a dedicated server): OpenPlane planes on or
    /// off, and limits on thrust to weight and on weapon hardpoints. Planes outside the rules are added to each faction's
    /// restricted aircraft when the mission loads, so the game itself hides them in the hangars and refuses to spawn them,
    /// for the host and for every player who joins (the list is synced). Every machine still loads the same planes, so lobby
    /// matching and network numbering don't change. A plane's price follows its design and is paid from the player's budget
    /// like any other.
    /// </summary>
    internal static class HostRules
    {
        internal static ConfigEntry<bool> Allow = null!;
        internal static ConfigEntry<float> MaxThrustToWeight = null!;
        internal static ConfigEntry<int> MaxHardpoints = null!;
        internal static ConfigEntry<bool> AiFlies = null!;

        public const string Section = "Multiplayer";

        public static void Bind(ConfigFile config)
        {
            Allow = config.Bind(Section, "AllowOpenPlanePlanes", true,
                "When you host (single-player, a lobby or a dedicated server): let players fly OpenPlane planes. Off hides them in every hangar.");
            MaxThrustToWeight = config.Bind(Section, "MaxThrustToWeight", 0f,
                "When you host: OpenPlane planes with more thrust for their weight than this (full fuel, no weapons) can't be flown. 0 = no limit.");
            MaxHardpoints = config.Bind(Section, "MaxHardpoints", 0,
                "When you host: OpenPlane planes with more weapon hardpoints than this can't be flown. 0 = no limit.");
            AiFlies = config.Bind(Section, "AiFliesOpenPlanePlanes", false,
                "When you host: computer pilots on both sides fly OpenPlane planes too. A side gets them when the mission gives it the stock plane they are built on.");
        }

        /// <summary>Why the host's rules keep this plane out, or null when it may be flown.</summary>
        public static string? Blocked(RegisteredPlane plane)
        {
            if (Allow == null) return null;
            if (!Allow.Value) return "OpenPlane planes are switched off in this host's settings";
            if (!PlaneBuilder.Facts.TryGetValue(plane.Definition, out var facts)) return null;
            float maxTw = MaxThrustToWeight.Value;
            if (maxTw > 0 && facts.ThrustToWeight > maxTw + 0.005f)
                return $"its thrust to weight {facts.ThrustToWeight.ToString("0.00", CultureInfo.InvariantCulture)} is over this host's limit of {maxTw.ToString("0.00", CultureInfo.InvariantCulture)}";
            int maxHp = MaxHardpoints.Value;
            if (maxHp > 0 && facts.Hardpoints > maxHp)
                return $"its {facts.Hardpoints} weapon hardpoints are over this host's limit of {maxHp}";
            return null;
        }

        /// <summary>
        /// Puts OpenPlane planes in a side's supplies, for its computer pilots: they only fly what is in there. The planes built on one stock
        /// plane share as many airframes as the mission gives of that one, and each gets enough to be used beyond the side's reserve.
        /// </summary>
        public static void SupplyAi(FactionHQ side, ICollection<string> banned)
        {
            if (AiFlies == null || !AiFlies.Value) return;
            foreach (var group in Registry.Planes.Where(p => p.Donor != null && !banned.Contains(p.Key)).GroupBy(p => p.Donor))
            {
                int have = side.GetUnitSupply(group.Key), planes = group.Count();
                if (have <= 0) continue;
                // The game keeps a reserve per player on the side back from the computer pilots: room for eight players.
                int each = Math.Max(side.reserveAirframes + 8 * side.extraReservesPerPlayer + 2, (have + planes - 1) / planes);
                foreach (var p in group) side.ModifyUnitSupply(p.Definition, each);
                Plugin.Log.LogInfo($"{side.faction?.factionName}: {each} each of {string.Join(", ", group.Select(p => p.Definition.unitName))} for its computer pilots, next to {have} {group.Key.unitName}.");
            }
        }

        /// <summary>Keys of the planes the host's rules keep out (with the reason), for one mission load.</summary>
        public static List<(RegisteredPlane plane, string reason)> BlockedPlanes()
        {
            var list = new List<(RegisteredPlane, string)>();
            foreach (var p in Registry.Planes)
            {
                string? why;
                try { why = Blocked(p); }
                catch (Exception e) { Plugin.Log.LogWarning("Host rules: " + e.Message); why = null; }
                if (why != null) list.Add((p, why));
            }
            return list;
        }
    }
}
