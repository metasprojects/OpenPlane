using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NuclearOption.SavedMission;
using UnityEngine;

namespace OpenPlane.Mod
{
    internal sealed partial class SelfTest
    {
        /// <summary>
        /// Damage phase ("damage"): each plane on its own airframe flies unarmed, and simulated rounds are fired straight down at
        /// it, aimed at the design's shape: first its outer right wing until something breaks, then its left tailplane, then
        /// its body just behind the cockpit. Each round is a ray as the game's bullets cast it (everything but exclusion zones),
        /// and does pierce damage to whatever it hits first, as a round does. The report says what the rounds hit (the design's
        /// own parts, stock body parts, or a stock part outside the design) and what broke off.
        /// </summary>
        private IEnumerator DamagePhase(FactionHQ? hq, List<Airbase> ours)
        {
            var planes = Selected("damage").Where(p => PlaneBuilder.OwnAirframe.Contains(p.Definition)).ToList();
            Line($"damage: {planes.Count} planes on their own airframe take simulated rounds (pierce 40 each, from above)");
            int mask = ~PhysicsLayers.ExclusionZonesMask.value;
            int i = 0;
            foreach (var p in planes)
            {
                var def = p.Definition;
                var at = ours[i++ % ours.Count];
                var forward = Vector3.ProjectOnPlane(at.transform.forward, Vector3.up).normalized;
                if (forward.sqrMagnitude < 0.5f) forward = Vector3.forward;
                var pos = at.transform.position + Vector3.up * 2500f - forward * 6000f;
                var wm = def.unitPrefab.GetComponentInChildren<WeaponManager>(true);
                var unarmed = new Loadout { weapons = Enumerable.Repeat<WeaponMount>(null!, Math.Max(1, wm?.hardpointSets?.Length ?? 0)).ToList() };
                Aircraft? a = null;
                try
                {
                    a = NetworkSceneSingleton<Spawner>.i.SpawnAircraft(null, def.unitPrefab, unarmed, 0.5f, default, pos.ToGlobalPosition(),
                        Quaternion.LookRotation(forward, Vector3.up), forward * Mathf.Max(120f, def.aircraftParameters != null ? def.aircraftParameters.takeoffSpeed * 1.8f : 150f),
                        null, hq, "OP damage " + def.unitName, 1f, 0.5f);
                }
                catch (Exception e) { Line($"  damage {def.unitName}: spawn failed: {e.Message}"); continue; }
                yield return new WaitForSeconds(6f);
                if (a == null || a.disabled) { Line($"  damage {def.unitName}: lost before the test"); continue; }
                var rt = a.GetComponent<OwnAirframeRuntime>();
                var own = new HashSet<AeroPart>(rt?.Parts ?? new AeroPart[0]);
                var broke = new List<string>();
                foreach (var part in a.partLookup.ToList())
                    if (part != null) part.onPartDetached += x => broke.Add($"{x.name}@{Time.time:0.0}");

                // Targets: the outermost right wing piece, the left tailplane, and the body behind the cockpit (design positions,
                // read from the plane as it flies).
                AeroPart? Pick(Func<AeroPart, float> score) => own.Where(x => x != null && !x.IsDetached() && x.GetComponent<ControlSurface>() == null)
                                                                  .OrderByDescending(score).FirstOrDefault();
                var tr = a.transform;
                var wing = Pick(x => tr.InverseTransformPoint(x.transform.position).x - Mathf.Abs(tr.InverseTransformPoint(x.transform.position).z) * 0.2f);
                var tail = Pick(x => -tr.InverseTransformPoint(x.transform.position).z - Mathf.Abs(tr.InverseTransformPoint(x.transform.position).x + 1f) * 0.1f
                                     - (Mathf.Abs(x.liftNormal != null ? Vector3.Dot(x.liftNormal.up, tr.up) : 1f) < 0.5f ? 100f : 0f));
                var cockpit = a.cockpit;
                foreach (var (name, target) in new (string, Func<Vector3?>)[]
                {
                    ("outer right wing", () => wing != null && !wing.IsDetached() ? SurfacePoint(wing) : (Vector3?)null),
                    ("left tailplane", () => tail != null && !tail.IsDetached() ? SurfacePoint(tail) : (Vector3?)null),
                    ("body behind the cockpit", () => cockpit != null ? cockpit.transform.position - tr.forward * 1.5f + UnityEngine.Random.insideUnitSphere * 0.3f : (Vector3?)null),
                })
                {
                    int hits = 0, ownHits = 0, bodyHits = 0, otherHits = 0, misses = 0;
                    var hitParts = new Dictionary<string, int>();
                    int before = broke.Count;
                    for (int shot = 0; shot < 40 && broke.Count == before && a != null && !a.disabled; shot++)
                    {
                        var aim = target();
                        if (aim == null) break;
                        var from = aim.Value + tr.up * 25f;
                        if (Physics.Linecast(from, aim.Value - tr.up * 2f, out var hit, mask))
                        {
                            var dmg = hit.collider.GetComponent<IDamageable>();
                            var up = hit.collider.GetComponentInParent<UnitPart>();
                            if (up != null && up.parentUnit == a) { if (own.Contains(up as AeroPart)) ownHits++; else bodyHits++; }
                            else otherHits++;
                            var label = hit.collider.name.Replace("OpenPlane ", "");
                            hitParts[label] = hitParts.TryGetValue(label, out var n) ? n + 1 : 1;
                            if (dmg != null) dmg.TakeDamage(40f, 0f, 1f, 0f, 0f, PersistentID.None);
                            hits++;
                        }
                        else misses++;
                        yield return new WaitForSeconds(0.2f);
                    }
                    Line($"  damage {def.unitName,-12} {name}: {hits} hits ({ownHits} on its own parts, {bodyHits} on stock body parts, {otherHits} elsewhere, {misses} misses) " +
                         $"on [{string.Join(", ", hitParts.Select(kv => $"{kv.Key} x{kv.Value}"))}]; broke off: {(broke.Count > before ? string.Join(", ", broke.Skip(before)) : "nothing")}" +
                         (a == null || a.disabled ? "; the plane is down" : ""));
                    yield return new WaitForSeconds(3f);
                }
                Line($"  damage {def.unitName,-12} after the test: {(a == null || a.disabled ? "down" : "still flying")}, {broke.Count} parts off in all");
                RemovePlane(a);
                yield return new WaitForSeconds(2f);
            }
        }

        /// <summary>A random point on a wing piece's upper side (inside one of its hit boxes, seen from above).</summary>
        private static Vector3? SurfacePoint(AeroPart part)
        {
            var cols = part.GetComponents<Collider>().Where(c => c != null && c.enabled).ToArray();
            if (cols.Length == 0) return part.transform.position;
            var c = cols[UnityEngine.Random.Range(0, cols.Length)];
            var b = c.bounds;
            for (int k = 0; k < 10; k++)
            {
                var p = new Vector3(UnityEngine.Random.Range(b.min.x, b.max.x), b.center.y, UnityEngine.Random.Range(b.min.z, b.max.z));
                var closest = c.ClosestPoint(p);
                if ((closest - p).sqrMagnitude < 0.04f || c.bounds.Contains(closest)) return closest;
            }
            return b.center;
        }
    }
}
