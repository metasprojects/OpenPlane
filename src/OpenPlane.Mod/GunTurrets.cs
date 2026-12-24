using System;
using System.Collections.Generic;
using System.Linq;
using NuclearOption.SavedMission;
using OpenPlane.Core.Design;
using UnityEngine;

namespace OpenPlane.Mod
{
    /// <summary>
    /// The design's turrets: each is one of the game's own aircraft turrets (its model, gun, aiming and rounds) on a weapon station
    /// of its own, added after the stock plane's stations. It comes loaded and can be left off in the loadout screen.
    /// </summary>
    internal static partial class PlaneBuilder
    {
        /// <summary>Marks a station as a design's turret. The number is a cargo limit, which a gun has no use for; it is copied with the
        /// plane, which a list on the side would not be.</summary>
        private const float TurretStation = -1f;
        internal static bool IsOwnTurret(HardpointSet s) => s.massLimit == TurretStation;

        /// <summary>The game's turret for a design's; one this version of the game doesn't have gets the nearest it has.</summary>
        private static WeaponMount? TurretMount(GunDef g)
        {
            var all = (Encyclopedia.i?.weaponMounts ?? new List<WeaponMount>()).Where(m => m != null && m.turret && m.prefab != null && !m.disabled).ToList();
            double mm = Turrets.Find(g.Turret)?.CaliberMm ?? g.CaliberMm;
            return all.FirstOrDefault(m => m.jsonKey == g.Turret) ?? all.Where(m => m.info != null && m.info.gun).OrderBy(m => Math.Abs(MountCalibre(m) - mm)).FirstOrDefault();
        }

        /// <summary>Adds the stations; returns the turret on each, for the loadouts.</summary>
        private static List<WeaponMount> AddTurrets(GameObject prefab, WeaponManager wm, AircraftDesign design, List<MeshData> meshes, List<UnitPart> parts, HashSet<AeroPart>? dead,
                                                    Func<double[], Vector3> toRoot, List<string> notes)
        {
            var added = new List<WeaponMount>();
            var root = prefab.transform;
            var sets = wm.hardpointSets.ToList();
            var log = new List<string>();
            var names = new List<string>();
            var seats = OpenPlane.Core.Skin.Seats.Turrets(design, meshes);
            for (int n = 0; n < design.Guns.Count; n++)
            {
                var g = design.Guns[n];
                if (!Turrets.Is(g)) continue;
                if (sets.Count >= 60) { log.Add("too many stations"); break; }
                var kind = Turrets.Find(g.Turret);
                var mount = TurretMount(g);
                if (mount == null) { log.Add($"{g.Turret} not in this game"); continue; }

                // Turned as it is on the stock plane that carries it, then to face where the design's gun faces.
                Quaternion hang = Quaternion.identity;
                var from = Encyclopedia.i!.aircraft.Where(a => a != null && a.unitPrefab != null && !PlaneSystems.Signatures.ContainsKey(a))
                    .Select(a => (plane: a.unitPrefab.transform, wm: a.unitPrefab.GetComponentInChildren<WeaponManager>(true))).Where(x => x.wm?.hardpointSets != null)
                    .SelectMany(x => x.wm.hardpointSets.Where(s => s?.hardpoints != null && s.weaponOptions != null && s.weaponOptions.Contains(mount))
                                                       .SelectMany(s => s.hardpoints).Where(h => h?.transform != null).Select(h => (x.plane, h.transform))).ToList();
                // On the back or belly it stands on the skin, however far from it the design has it.
                var at = toRoot(seats[n] is double y ? new[] { g.Position[0], y, g.Position[2] } : g.Position);
                if (from.Count > 0)
                {
                    var (plane, t) = from.OrderBy(x => Mathf.Sign(x.plane.InverseTransformPoint(x.transform.position).x) == Mathf.Sign(at.x) ? 0 : 1).First();
                    hang = Quaternion.Inverse(plane.rotation) * t.rotation;
                }
                var faces = new Vector3((float)g.Direction[0], (float)g.Direction[1], (float)g.Direction[2]);
                if (faces.sqrMagnitude < 1e-4f) faces = Vector3.forward;
                Quaternion Facing(Vector3 d) { d.y = Mathf.Abs(d.x) + Mathf.Abs(d.z) < 0.05f ? 0 : d.y; return d.sqrMagnitude < 1e-4f ? Quaternion.identity : Quaternion.LookRotation(d, Mathf.Abs(d.normalized.y) > 0.95f ? Vector3.forward : Vector3.up); }
                var turn = Facing(faces) * Quaternion.Inverse(Facing(hang * Vector3.forward)) * hang;

                var part = parts.Where(p => !(p is AeroPart a && dead != null && dead.Contains(a))).OrderBy(p => (PartCentre(root, p) - at).sqrMagnitude).FirstOrDefault();
                if (part == null) continue;
                // On the plane's back it stands upright instead of hanging: rolled over about where it points.
                bool onTop = kind?.Side != true && at.y > PartCentre(root, part).y + 0.35f;
                if (onTop) turn = Quaternion.AngleAxis(180f, turn * Vector3.forward) * turn;

                var place = new GameObject("OpenPlane turret station").transform;
                place.SetParent(part.transform, false);
                place.SetPositionAndRotation(root.TransformPoint(at), root.rotation * turn);
                string name = kind?.Label ?? mount.mountName;
                sets.Add(new HardpointSet
                {
                    name = $"Turret {added.Count + 1}", precludingHardpointSets = new List<byte>(), SymmetryName = "", massLimit = TurretStation,
                    weaponOptions = new List<WeaponMount> { null!, mount },
                    hardpoints = new List<Hardpoint>
                    {
                        new Hardpoint { transform = place, part = part, bayDoors = new BayDoor[0], pylonOptions = new Hardpoint.HardpointPylon[0], BuiltInWeapons = new Weapon[0], BuiltInTurrets = new Turret[0] },
                    },
                });
                added.Add(mount);
                names.Add(name);
                log.Add($"{mount.jsonKey} at ({at.x:0.0},{at.y:0.0},{at.z:0.0}) on {part.name}{(onTop ? ", on top" : "")}{(seats[n] is double skin ? $", set on the skin from {skin - g.Position[1]:+0.00;-0.00} m" : "")}{(from.Count == 0 ? ", no stock plane has it" : "")}");
            }
            if (log.Count > 0) notes.Add("turrets: " + string.Join("; ", log));
            if (added.Count == 0) return added;
            wm.hardpointSets = sets.ToArray();
            Change($"It carries {(added.Count == 1 ? "a turret" : added.Count + " turrets")} of the game's own ({string.Join(", ", names.Distinct())}), where you placed {(added.Count == 1 ? "it" : "them")}; each has its own row in the loadout screen.");
            return added;
        }

        /// <summary>The turrets loaded in a preset (its list first made as long as the stock plane's stations).</summary>
        private static void LoadTurrets(Loadout loadout, int stockSets, List<WeaponMount> turrets)
        {
            if (turrets.Count == 0) return;
            while (loadout.mounts.Count < stockSets) loadout.mounts.Add(Loadout.Mount.Empty);
            foreach (var t in turrets) loadout.mounts.Add(Loadout.Mount.FromWeaponMountSafe(t));
        }
    }
}
