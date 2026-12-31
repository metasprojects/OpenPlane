using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.SavedMission;
using OpenPlane.Core.Physics;
using UnityEngine;

namespace OpenPlane.Mod
{
    /// <summary>
    /// The self-test's radar phase: an enemy ground radar that only looks with its radar, and the plane put before it again and again,
    /// nearer or further, until the distance is known at which the radar really finds it. Next to it stands what the builder promises.
    /// </summary>
    internal sealed partial class SelfTest
    {
        private sealed class RadarCase { public string Name = ""; public float Turn; public bool Bays, Gear, Armed; }

        private IEnumerator RadarPhase(FactionHQ? hq, List<Airbase> ours)
        {
            var enemy = FactionRegistry.HQLookup.Values.FirstOrDefault(h => h != null && h != hq);
            var vehicle = PickVehicle(true);
            if (enemy == null || vehicle == null || ours.Count == 0) { Line("radar: no enemy side or radar vehicle, skipped"); yield break; }
            // On land, as far from every base as can be: nothing else may see the plane or shoot at it.
            var bases = FactionRegistry.airbaseLookup.Values.Where(b => b != null).Select(b => b.transform.position).ToList();
            var from = ours[0].transform.position; Vector3 site = from; float best = -1f;
            for (int k = 0; k < 24; k++)
                foreach (float r in new[] { 15000f, 25000f, 35000f, 45000f })
                {
                    var p = from + Quaternion.AngleAxis(15f * k, Vector3.up) * Vector3.forward * r; float y = GroundY(p);
                    if (y < 5f) continue;
                    float near = bases.Min(b => Vector2.Distance(new Vector2(b.x, b.z), new Vector2(p.x, p.z)));
                    if (near > best) { best = near; site = new Vector3(p.x, y + 1.5f, p.z); }
                }
            Unit? stand = null; Radar? radar = null;
            try { stand = NetworkSceneSingleton<Spawner>.i.SpawnVehicle(vehicle.unitPrefab, site.ToGlobalPosition(), Quaternion.identity, Vector3.zero, enemy, "OP radar", 0.2f, true, null); }
            catch (Exception e) { Line($"radar: spawn failed: {e.Message}"); }
            yield return new WaitForSeconds(3f);
            if (stand != null) radar = stand.GetComponentInChildren<Radar>(true);
            if (stand == null || radar == null) { Line("radar: the vehicle has no radar, skipped"); yield break; }
            const float Reach = 20000f;
            var par = radar.RadarParameters; float was = par.maxRange; par.maxRange = Reach; radar.RadarParameters = par;
            PlaneSystems.Set(radar, "visualRange", 0f);   // only its radar may find the plane
            Line($"radar: {vehicle.unitName}, {best / 1000f:0} km from the next base, reach set from {was / 1000f:0} to {Reach / 1000f:0} km, least signal {par.minSignal:0.##}, clutter factor {par.clutterFactor:0.##}");

            var cases = new[]
            {
                new RadarCase { Name = "nose" }, new RadarCase { Name = "side", Turn = 90f }, new RadarCase { Name = "tail", Turn = 180f },
                new RadarCase { Name = "nose, bays open", Bays = true }, new RadarCase { Name = "nose, gear down", Gear = true }, new RadarCase { Name = "nose, weapons on", Armed = true },
            };
            foreach (var p in Selected("radar"))
                foreach (var c in cases)
                {
                    float seen = 0f, unseen = Reach * 2f, promise = 0f; string note = "";
                    var loadout = Bare(p.Definition);
                    if (c.Armed)
                    {
                        var s = Sorties(p.Definition).FirstOrDefault(x => x.Mount != null && x.Targets == "air") ?? Sorties(p.Definition).FirstOrDefault(x => x.Mount != null);
                        if (s == null) { Line($"  radar {p.Definition.unitName}, {c.Name}: no weapon to carry"); continue; }
                        loadout = s.Loadout; note = s.Name;
                    }
                    for (int step = 0; step < 7 && unseen - seen > 500f; step++)
                    {
                        // First somewhere, then just inside and just outside of where it should show: halving only when that is wrong.
                        float d = step == 0 ? Reach * 0.7f : (seen + unseen) / 2f, near = promise * 0.992f, far = promise * 1.012f;
                        if (step > 0 && near > seen * 1.01f && near < unseen) d = near; else if (step > 0 && far > seen && far < unseen) d = far;
                        var dir = Vector3.ProjectOnPlane(from - site, Vector3.up).normalized;
                        if (dir.sqrMagnitude < 0.5f) dir = Vector3.forward;
                        var at = radar.transform.position + dir * Mathf.Sqrt(Mathf.Max(0f, d * d - 2500f * 2500f)) + Vector3.up * Mathf.Min(2500f, d * 0.9f);
                        var facing = Quaternion.AngleAxis(c.Turn, Vector3.up) * -dir;
                        Aircraft? a = null;
                        try { a = NetworkSceneSingleton<Spawner>.i.SpawnAircraft(null, p.Definition.unitPrefab, loadout, 0.5f, default, at.ToGlobalPosition(), Quaternion.LookRotation(facing, Vector3.up), facing * 220f, null, hq, "OP seen " + p.Definition.unitName, 1f, 0.5f); }
                        catch (Exception e) { Line($"  radar {p.Definition.unitName}: spawn failed: {e.Message}"); break; }
                        float until = Time.time + 6f, found = 0f, carried = 0f; bool jammed = false; double sum = 0; int n = 0; var doors = LivePlane.All<BayDoor>(a);
                        while (Time.time < until && a != null && !a.disabled && found <= 0f)
                        {
                            // Held where it is, flying straight: an armed plane's pilot turns to fight, and the radar would see another side of it.
                            if (a.rb != null) { a.rb.position = at; a.rb.rotation = Quaternion.LookRotation(facing, Vector3.up); a.rb.velocity = facing * 220f; a.rb.angularVelocity = Vector3.zero; }
                            carried = a.RCS - a.definition.radarSize; jammed |= radar.IsJammed();
                            if (c.Bays) foreach (var door in doors) if (door != null) PartMover.DoorOpen(door) = 1f;
                            if (c.Gear && a.gearState == LandingGear.GearState.LockedRetracted) a.SetGear(true);
                            if (!c.Gear && a.gearState == LandingGear.GearState.LockedExtended) a.SetGear(false);
                            var to = radar.transform.position - a.transform.position;
                            if (PlaneSystems.Signatures.TryGetValue(p.Definition, out var s))
                            {
                                var l = a.transform.InverseTransformDirection(to);
                                double size = Signature.At(s.ByDirection, l.x, l.y, l.z) + System.Math.Max(0, a.RCS - a.definition.radarSize) + PlaneSystems.Opened(a, radar.transform.position);
                                sum += Reach / par.minSignal * System.Math.Pow(System.Math.Max(1e-6, size), 0.25); n++;
                            }
                            // Settled first: the doors, legs and weapons are where they belong after a second.
                            if (Time.time > until - 5f && radar.detectedTargets.Contains(a)) found = to.magnitude;
                            else if (Time.time <= until - 5f) radar.detectedTargets.Remove(a);
                            yield return new WaitForFixedUpdate();
                        }
                        float last = a != null ? Vector3.Distance(a.transform.position, radar.transform.position) : d;
                        if (n > 0) promise = Mathf.Min(2f * Reach, (float)(sum / n));
                        if (step == 0 && (c.Armed || carried > 0.00005f)) note += $"{(c.Armed ? ", they add" : "NOT CLEAN, carries")} {carried:0.0000} m2";
                        if (jammed && !note.Contains("JAMMED")) note += " JAMMED";
                        if (a == null || a.disabled) note += " LOST";
                        if (found > 0f) seen = Mathf.Max(seen, found); else unseen = Mathf.Min(unseen, last);
                        RemovePlane(a);
                        yield return new WaitForSeconds(0.5f);
                        radar.detectedTargets.Clear();
                        if (unseen <= seen) break;
                    }
                    float km = (seen + Mathf.Max(seen, unseen)) / 2000f, off = promise > 0f ? 100f * (km * 1000f / promise - 1f) : 0f;
                    Line($"  radar {p.Definition.unitName}, {c.Name}{(note == "" ? "" : " (" + note + ")")}: seen at {seen / 1000f:0.0} km, not at {unseen / 1000f:0.0} km; promised {promise / 1000f:0.0} km ({off:+0;-0} %)");
                }
            try { UnityEngine.Object.Destroy(stand.gameObject); } catch { /* it goes with the mission */ }
        }

        /// <summary>Nothing on any station. An empty list won't do: the game then hangs the plane's standard weapons on it.</summary>
        private static Loadout Bare(AircraftDefinition def)
        {
            var sets = def.unitPrefab.GetComponentInChildren<WeaponManager>(true)?.hardpointSets ?? new HardpointSet[0];
            return new Loadout(sets.Select(_ => Loadout.Mount.FromWeaponMountSafe(null)).ToList());
        }
    }
}
