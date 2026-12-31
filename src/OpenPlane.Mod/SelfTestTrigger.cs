using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NuclearOption.SavedMission;
using UnityEngine;

namespace OpenPlane.Mod
{
    /// <summary>
    /// The self-test's trigger phase: the test itself picks the weapon and pulls the trigger (WeaponManager.Fire, what a player's
    /// trigger calls), so a weapon is proven even where the AI never uses it: the gun at a plane held 350 m ahead of its muzzle,
    /// and every ground weapon at vehicles inside its range.
    /// </summary>
    internal sealed partial class SelfTest
    {
        private IEnumerator TriggerPhase(FactionHQ? hq, List<Airbase> ours)
        {
            var enemy = FactionRegistry.HQLookup.Values.FirstOrDefault(h => h != null && h != hq);
            var targetPlane = Encyclopedia.i?.aircraft?.FirstOrDefault(a => a != null && a.jsonKey == "COIN");
            var armor = PickVehicle(false);
            if (enemy == null || targetPlane == null || armor == null || ours.Count == 0) { Line("trigger: no enemy side, target or base, skipped"); yield break; }
            // The stock fighter's gun is fired the same way first, to compare with.
            var stock = Encyclopedia.i?.aircraft?.FirstOrDefault(a => a != null && a.jsonKey == "Multirole1" && !Registry.IsOurs(a));
            var defs = new List<AircraftDefinition>(); if (stock != null) defs.Add(stock);
            defs.AddRange(Selected("trigger").Select(p => p.Definition));
            // So are the stock ground weapons the planes' own ones are built on: the same target takes both.
            var basis = PlaneBuilder.OwnRacks().Where(r => r.From?.info != null).Select(r => r.From.info).ToList();
            foreach (var def in defs)
                foreach (var sortie in Sorties(def).Where(s => !s.Turrets && (s.Mount == null || (s.Targets != "air" && (def != stock || basis.Contains(s.Mount.info))))))
                {
                    bool gun = sortie.Mount == null;
                    var at = ours[0].transform.position;
                    var right = Vector3.Cross(Vector3.up, Vector3.ProjectOnPlane(ours[0].transform.forward, Vector3.up).normalized);
                    var land = LandAhead(at, right, 7000f) ?? LandAhead(at, -right, 7000f);
                    if (land == null) { Line($"  trigger {sortie.Name}: no dry land, skipped"); continue; }
                    var ground = land.Value; var forward = Vector3.ProjectOnPlane(ground - at, Vector3.up).normalized;
                    var start = ground - forward * 4500f; start.y = Mathf.Max(ground.y, at.y) + 2500f;
                    var targets = new List<Unit>(); Aircraft? plane = null;
                    try
                    {
                        if (gun)
                            targets.Add(NetworkSceneSingleton<Spawner>.i.SpawnAircraft(null, targetPlane.unitPrefab, new Loadout(), 0.5f, default, (start + forward * 350f).ToGlobalPosition(),
                                Quaternion.LookRotation(forward, Vector3.up), forward * 220f, null, enemy, "OP target plane", 0.6f, 0f));
                        else
                            for (int k = -1; k <= 1; k++)
                            {
                                var gp = ground + Vector3.Cross(Vector3.up, forward) * (k * 20f); gp.y = GroundY(gp) + 1.5f;
                                targets.Add(NetworkSceneSingleton<Spawner>.i.SpawnVehicle(armor.unitPrefab, gp.ToGlobalPosition(), Quaternion.LookRotation(-forward, Vector3.up), Vector3.zero, enemy, $"OP target {k}", 0.2f, true, null));
                            }
                        plane = NetworkSceneSingleton<Spawner>.i.SpawnAircraft(null, def.unitPrefab, sortie.Loadout, 0.7f, default, start.ToGlobalPosition(),
                            Quaternion.LookRotation(forward, Vector3.up), forward * 220f, null, hq, "OP trigger " + def.unitName, 1f, 1f);
                    }
                    catch (Exception e) { Line($"  trigger {sortie.Name}: spawn failed: {e.Message}"); }
                    if (plane == null) { foreach (var u in targets) RemoveUnit(u); continue; }
                    SelfTestHooks.Shielded.Add(plane);
                    var muzzle = LivePlane.All<Gun>(plane).SelectMany(g => g.muzzles ?? new Transform[0]).FirstOrDefault(m => m != null);
                    var victim = gun ? targets[0] : targets[1];
                    // Gear up and everything settled; the gun's target flies on ahead of the muzzle meanwhile.
                    float t0 = Time.time;
                    void Hold()
                    {
                        if (!gun || muzzle == null || victim == null || victim.disabled || victim.rb == null || plane == null) return;
                        // Straight ahead, wings level: the AI's turning would throw every round wide.
                        plane.rb.rotation = Quaternion.LookRotation(forward, Vector3.up); plane.rb.velocity = forward * 220f; plane.rb.angularVelocity = Vector3.zero;
                        victim.rb.position = muzzle.position + muzzle.forward * 350f; victim.rb.velocity = plane.rb.velocity; victim.rb.angularVelocity = Vector3.zero;
                    }
                    while (Time.time - t0 < 1.5f) { Hold(); Reveal(hq, victim); yield return new WaitForFixedUpdate(); }
                    var station = plane.weaponStations?.FirstOrDefault(s => s?.WeaponInfo != null && (gun ? s.WeaponInfo.gun : s.WeaponInfo == sortie.Mount!.info));
                    if (station == null) { Line($"  trigger {sortie.Name}: NOT LOADED"); }
                    else
                    {
                        if (gun) Line($"  trigger {def.unitName}: {station.WeaponInfo.weaponName}, {station.Weapons.Count} weapons, station waits {station.WeaponInfo.fireInterval:0.###} s; " +
                                      string.Join(", ", station.Weapons.OfType<Gun>().Select(g => $"{g.fireRate:0} rounds/min, magazine {g.magazineCapacity} x{g.magazines}, reload {g.reloadTime:0.#} s")));
                        int before = station.Ammo, pulls = 0, blocked = 0; bool shot = false; string trouble = ""; float lastRound = 0f, firstRound = 0f; int was = before;
                        void Pull()
                        {
                            try
                            {
                                var wm = plane!.weaponManager;
                                if (gun) wm.ClearTargetList(); else if (!wm.CheckIsTarget(victim!)) { wm.ClearTargetList(); wm.AddTargetList(victim!); }
                                wm.currentWeaponStation = station; pulls++; if (station.SafetyIsOn(plane)) blocked++; wm.Fire();
                            }
                            catch (Exception e) { trouble = "; " + e.GetType().Name + ": " + e.Message; }
                        }
                        Missile[] Mine() => UnitRegistry.allUnits.OfType<Missile>().Where(x => x != null && x.owner == plane).ToArray();
                        var path = new List<string>(); float nearest = float.MaxValue, next = 0f, fire = Time.time;
                        var burst = new Dictionary<Missile, Vector3>();   // where each bomb was last seen: where it went off
                        // The gun: four seconds of trigger. A bomb: one press, then its fall for up to 70 s.
                        while (Time.time - fire < (gun ? 5f : 70f))
                        {
                            Hold();
                            if (plane == null || plane.disabled) break;
                            if (gun ? Time.time - fire < 4f : station.Ammo == before && Time.time - fire < 3f) Pull();
                            if (station.Ammo < was) { was = station.Ammo; lastRound = Time.time - fire; if (firstRound <= 0f) firstRound = lastRound; }
                            if (gun && !shot && Time.time - fire > 1.5f && station.Ammo < before) { shot = true; yield return StartCoroutine(Shot(plane, def.unitName, "d gun firing", View.Chase)); }
                            if (!gun)
                            {
                                var mine = Mine().Where(m => !m.disabled).ToArray();
                                foreach (var m in mine)
                                {
                                    float d = Vector3.Distance(m.transform.position, victim != null ? victim.transform.position : ground); nearest = Mathf.Min(nearest, d); burst[m] = m.transform.position + (m.rb != null ? m.rb.velocity * Time.deltaTime * 0.5f : Vector3.zero);
                                    if (Time.time >= next) { next = Time.time + 3f; path.Add($"{Time.time - fire:0}s {d:0} m off, {m.transform.position.y - ground.y:0} m up, {(m.rb != null ? m.rb.velocity.magnitude : 0):0} m/s"); }
                                }
                                if (station.Ammo < before && mine.Length == 0 && Time.time - fire > 5f) break;
                            }
                            // Once per drawn frame, as a player's trigger: right after a physics step the game still counts the gun as just fired.
                            yield return null;
                        }
                        int down = targets.Count(u => u == null || u.disabled);
                        foreach (var at0 in burst.Values)
                            path.Add($"went off {at0.y - GroundY(at0):0.0} m up, from the targets " + string.Join("/", targets.Select(u => u == null ? "gone" : $"{Vector3.Distance(at0, u.transform.position):0.0} m{(u.disabled ? " (destroyed)" : "")}")));
                        if (!gun) path.Add($"target {armor.unitName}, blast {(station.WeaponInfo.weaponPrefab != null ? station.WeaponInfo.weaponPrefab.GetComponent<Missile>()?.GetYield() ?? 0f : 0f):0} kg");
                        Line($"  trigger {def.unitName} {sortie.Name}: {(station.Ammo < before ? $"FIRED {before - station.Ammo} of {before}" : "DID NOT FIRE")}, {down}/{targets.Count} targets destroyed" +
                             (nearest < float.MaxValue ? $", came within {nearest:0} m" : "") + trouble + (gun ? $"; rounds from {firstRound:0.00} to {lastRound:0.00} s, trigger pulled {pulls} times, safety on {blocked} times, {(plane == null ? "plane gone" : plane.disabled ? "plane disabled" : "plane fine")}, watched {Time.time - fire:0.0} s" : "") + (path.Count > 0 ? "; " + string.Join("; ", path) : ""));
                    }
                    RemovePlane(plane);
                    foreach (var u in targets) if (u is Aircraft a) RemovePlane(a); else RemoveUnit(u);
                    yield return new WaitForSeconds(2f);
                }
        }
    }
}
