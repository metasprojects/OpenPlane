using System.Collections.Generic;
using System.Linq;

namespace OpenPlane.Core.Design
{
    /// <summary>One of the game's aircraft turrets, as a design's gun can be (<see cref="GunDef.Turret"/>).</summary>
    public sealed class TurretKind
    {
        /// <summary>The game's own name for the mount (WeaponMount.jsonKey).</summary>
        public string Key { get; }
        public string Label { get; }
        public double CaliberMm { get; }
        /// <summary>Fires out of the side of the plane (door guns, gunship cannons) and not from under the nose or belly.</summary>
        public bool Side { get; }
        public bool Heavy { get; }
        /// <summary>What the game adds for it when the plane is loaded, rounds included.</summary>
        public double MassKg { get; }

        public TurretKind(string key, string label, double mm, double kg, bool side = false, bool heavy = false) { Key = key; Label = label; CaliberMm = mm; MassKg = kg; Side = side; Heavy = heavy; }
    }

    public static class Turrets
    {
        /// <summary>The turrets of game 0.35 (the builder's list has the same ones).</summary>
        public static readonly IReadOnlyList<TurretKind> All = new[]
        {
            new TurretKind("12.7mmRotaryTurret", "12.7 mm rotary turret", 12.7, 300),
            new TurretKind("turret_20mm_rotary", "20 mm rotary turret", 20, 250),
            new TurretKind("Gunpod_25mm_flex", "25 mm flexible gun pod", 25, 400),
            new TurretKind("turret_30mm_chaingun", "30 mm chaingun turret", 30, 275),
            new TurretKind("turret_30mm_rotary", "30 mm rotary turret", 30, 350),
            new TurretKind("Turret_12.7mm_door", "12.7 mm door gun", 12.7, 400, side: true),
            new TurretKind("Turret_40mm_grenade", "40 mm door grenade launcher", 40, 400, side: true),
            new TurretKind("57mmSideMount", "57 mm gunship cannon", 57, 5000, side: true, heavy: true),
            new TurretKind("76mmSideMount", "76 mm gunship cannon", 76, 5000, side: true, heavy: true),
            new TurretKind("laser_CargoJet1", "1.1 MW laser turret", 0, 1000, heavy: true),
        };

        public static TurretKind? Find(string? key) => key == null ? null : All.FirstOrDefault(t => t.Key == key);

        /// <summary>A turret name as the game's files have them; anything else means a fixed gun.</summary>
        public static string? Clean(string? key)
            => !string.IsNullOrEmpty(key) && key!.Length <= 48 && key.All(c => (c < 128 && char.IsLetterOrDigit(c)) || c == '_' || c == '.' || c == '-') ? key : null;

        public static bool Is(GunDef g) => !string.IsNullOrEmpty(g.Turret);
    }
}
