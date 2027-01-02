using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NuclearOption.SavedMission;
using UnityEngine;

namespace OpenPlane.Mod
{
    /// <summary>
    /// The self-test's systems phase: each plane on its own, once in the air (signature, sensors, defences, engines, swing wings, bay
    /// doors, turrets, moving parts, vectoring) and once parked on a runway with its engines off (folding wings, canopy, gear), with
    /// pictures. It writes down what each system did, next to what the design asks for.
    /// </summary>
    internal sealed partial class SelfTest
    {
        private IEnumerator SystemsPhase(FactionHQ? hq, List<Airbase> ours)
        {
            var planes = Selected("systems");
            Line($"systems: {planes.Count} planes");
            int i = 0;
            // Parked and hovering planes need ground under them: a ship's deck counts as a unit, so the first run stood one on the sea bed.
            bool Land(Airbase b) => b != null && !b.AttachedAirbase && (b.runways ?? new Airbase.Runway[0]).Any(r => r != null && r.Start != null && r.End != null);
            var land = ours.Where(Land).ToList();
            if (land.Count == 0) land = UnityEngine.Object.FindObjectsByType<Airbase>(FindObjectsSortMode.None).Where(Land).ToList();
            if (land.Count == 0) { Line("systems: no airbase on land"); yield break; }
            foreach (var p in planes)
            {
                var at = land[i++ % land.Count];
                yield return StartCoroutine(SystemsInTheAir(p, hq, at));
                yield return new WaitForSeconds(1f);
                yield return StartCoroutine(SystemsParked(p, hq, at));
                yield return new WaitForSeconds(1f);
                if (p.Definition.unitPrefab.GetComponentInChildren<TiltWingController>(true) != null || p.Definition.unitPrefab.GetComponentInChildren<DuctedThrustSystem>(true) != null
                    || p.Definition.unitPrefab.GetComponentInChildren<RotorShaft>(true) != null)
                {
                    yield return StartCoroutine(SystemsHover(p.Definition, p.Definition.unitName, hq, at));
                    yield return new WaitForSeconds(1f);
                    // A helicopter leans against its tail rotor's push: the stock one, held the same way, says how far is normal.
                    if (p.Donor?.unitPrefab != null && p.Donor.unitPrefab.GetComponentInChildren<RotorShaft>(true) != null)
                    {
                        Line($"  the stock {p.Donor.unitName} held the same way:");
                        yield return StartCoroutine(SystemsHover(p.Donor, "stock " + p.Donor.unitName, hq, at));
                        yield return new WaitForSeconds(1f);
                    }
                }
            }
        }

        private static string Try(Func<string> read) { try { return read(); } catch (Exception e) { return "error " + e.Message; } }

        private IEnumerator SystemsInTheAir(RegisteredPlane p, FactionHQ? hq, Airbase at)
        {
            var def = p.Definition; var name = def.unitName;
            var ps = def.aircraftParameters;
            var forward = Vector3.ProjectOnPlane(at.transform.forward, Vector3.up).normalized;
            if (forward.sqrMagnitude < 0.5f) forward = Vector3.forward;
            var pos = at.transform.position + Vector3.up * 2500f - forward * 6000f;
            // Fast enough to sweep the wings and light a ramjet, never past what the plane is good for.
            float speed = StartSpeed(def, Mathf.Clamp(ps != null ? ps.maxSpeed * 0.8f : 200f, 60f, 420f));
            if (PlaneBuilder.IsHelicopterDonor(def)) pos = at.transform.position + Vector3.up * 600f - forward * 1500f;
            var load = Sorties(def).Select(s => s.Loadout).FirstOrDefault() ?? new Loadout();
            Aircraft? a = null;
            try
            {
                a = NetworkSceneSingleton<Spawner>.i.SpawnAircraft(null, def.unitPrefab, load, 0.8f, default, pos.ToGlobalPosition(), Quaternion.LookRotation(forward, Vector3.up),
                    forward * speed, null, hq, "OP systems " + name, 1f, 0.5f);
            }
            catch (Exception e) { Line($"  systems {name}: spawn failed: {e.Message}"); yield break; }
            yield return new WaitForSeconds(4f);
            if (a == null || a.disabled) { Line($"  systems {name}: LOST in the first 4 s"); yield break; }

            var broke = new List<string>();
            foreach (var part in a.partLookup.ToList()) if (part != null) part.OnDetach += x => broke.Add($"{x.name}@{Time.time:0.0}");
            Line($"  systems {name}: {a.speed:0} m/s, {a.partLookup.Count(x => x != null)} parts, {(a.simplePhysics ? "SIMPLE" : "full")} physics, radar size {a.RCS:0.0000}, " +
                 Try(() => "thrust " + string.Join(" + ", LivePlane.All<Component>(a).OfType<IThrustSource>().Select(t => $"{t.GetThrust() / 1000:0.0}")) + " kN"));
            Line("    sensors: " + Try(() => string.Join(", ", LivePlane.All<TargetDetector>(a).Select(d => d.GetType().Name + (d is Radar r ? $" (range {r.RadarParameters.maxRange / 1000:0} km, on {r.activated})" : "")))) +
                 "; " + Try(() => $"laser {LivePlane.All<LaserDesignator>(a).Length}, target camera {LivePlane.All<TargetCam>(a).Length}"));
            Line("    defences: " + Try(() => string.Join(", ", LivePlane.All<FlareEjector>(a).Select(f => $"flares {f.GetAmmo()}/{f.GetMaxAmmo()}").Concat(LivePlane.All<RadarJammer>(a).Select(j => $"jammer {j.GetMaxJammingIntensity():0.00}")))) +
                 "; power " + Try(() => string.Join(", ", LivePlane.All<PowerSupply>(a).Select(s => $"{s.GetChargeKJ():0} kJ, {s.GetPowerSupplied():0} supplied"))));
            Line("    stations: " + Try(() => string.Join(", ", a.weaponStations.Where(w => w != null).Select(w => $"{w.WeaponInfo?.weaponName ?? "?"} x{w.Ammo}{(w.HasTurret() ? $" ({w.TurretCount()} turrets)" : "")}"))));
            yield return StartCoroutine(Shot(a, name, "10 systems in flight", View.Side));
            yield return StartCoroutine(CockpitShot(a, name + " systems"));

            // Everything that can open or fire without a target: doors, flares.
            int flares = Try0(() => LivePlane.All<FlareEjector>(a).Sum(f => f.GetAmmo()));
            try { a.countermeasureManager?.PopFlares(); } catch (Exception e) { Line("    flares: " + e.Message); }
            var doors = LivePlane.All<BayDoor>(a);
            foreach (var d in doors) try { d.OpenDoor(6f); } catch { }
            var swing = LivePlane.All<SwingWingController>(a).FirstOrDefault();
            var trace = new List<string>();
            for (int k = 0; k < 8 && a != null && !a.disabled; k++)
            {
                yield return new WaitForSeconds(1f);
                if (a == null) break;
                float mach = a.speed / LevelInfo.GetSpeedOfSound(a.GlobalPosition().y);
                trace.Add($"M{mach:0.00}" + (swing?.rotators != null && swing.rotators.Length > 0 ? " sweep " + string.Join("/", swing.rotators.Select(r => $"{r.currentAngle:0}")) : ""));
                if (k == 2)
                {
                    if (doors.Length > 0) { Line($"    bay doors: {doors.Count(d => d != null && d.IsOpen())} of {doors.Length} open after 3 s{SlowDoors(doors)}"); yield return StartCoroutine(Shot(a, name, "11 bay doors", View.ChaseLow)); }
                    int left = Try0(() => LivePlane.All<FlareEjector>(a).Sum(f => f.GetAmmo()));
                    if (flares > 0) Line($"    flares: {flares} -> {left}");
                }
            }
            if (a == null || a.disabled) { Line($"    LOST in the air: {string.Join(", ", trace)}; broke: {string.Join(", ", broke)}"); yield break; }
            if (swing != null) yield return StartCoroutine(Shot(a, name, "12 wings swept", View.Chase));

            // Slow again: swept wings come forward, a ramjet goes out, the wing holds together.
            // (At 5 g: all at once is a crash to the game, and killed the pilot.)
            float slow = Mathf.Max(70f, (ps?.takeoffSpeed ?? 60f) * 1.4f);
            var bodies = a.partLookup.Where(x => x != null && x.rb != null).Select(x => x.rb).Append(a.rb).Distinct().ToList();
            for (float t = 0; t < 8f && a != null && !a.disabled && a.speed > slow; t += Time.fixedDeltaTime)
            {
                float keep = Mathf.Max(slow / a.speed, 1f - 50f * Time.fixedDeltaTime / a.speed);
                foreach (var rb in bodies) if (rb != null) rb.linearVelocity *= keep;
                yield return new WaitForFixedUpdate();
            }
            for (int k = 0; k < 6 && a != null && !a.disabled; k++)
            {
                yield return new WaitForSeconds(1.5f);
                if (a == null) break;
                trace.Add($"{a.speed:0} m/s" + (swing?.rotators != null && swing.rotators.Length > 0 ? " sweep " + string.Join("/", swing.rotators.Select(r => $"{r.currentAngle:0}")) : ""));
            }
            Line($"    flown: {string.Join(", ", trace)}; {(a == null || a.disabled ? "LOST" : "still flying")}; broke: {(broke.Count == 0 ? "nothing" : string.Join(", ", broke))}");
            if (a != null && swing != null) yield return StartCoroutine(Shot(a, name, "13 wings forward", View.Chase));
            RemovePlane(a);
        }

        /// <summary>
        /// Jump jets and tilting propellers: 80 m over the runway, standing still, with the game's own auto-hover holding it for 16 s; then
        /// the AI pilot takes over and flies away. Its height, attitude, tilt and thrust go down every two seconds.
        /// A helicopter's stick is tried in between: a quarter each way, pitch, roll and yaw, and how fast it turns for each.
        /// </summary>
        private IEnumerator SystemsHover(AircraftDefinition def, string name, FactionHQ? hq, Airbase at)
        {
            var strip = (at.runways ?? new Airbase.Runway[0]).FirstOrDefault(r => r != null && r.Start != null && r.End != null);
            var spot = strip != null ? Vector3.Lerp(strip.Start.position, strip.End.position, 0.4f) : at.transform.position;
            var along = strip != null ? Vector3.ProjectOnPlane(strip.End.position - strip.Start.position, Vector3.up).normalized : Vector3.forward;
            // (A jet falls until its engine has run up, which takes some seconds.)
            spot.y = GroundY(spot) + (def.unitPrefab.GetComponentInChildren<DuctedThrustSystem>(true) != null ? 300f : 80f);
            Aircraft? a = null;
            try
            {
                a = NetworkSceneSingleton<Spawner>.i.SpawnAircraft(null, def.unitPrefab, new Loadout(), 0.3f, default, spot.ToGlobalPosition(), Quaternion.LookRotation(along, Vector3.up),
                    Vector3.zero, null, hq, "OP hover " + name, 1f, 0.5f);
            }
            catch (Exception e) { Line($"    hover: spawn failed: {e.Message}"); yield break; }
            yield return new WaitForFixedUpdate();
            if (a == null) yield break;
            var broke = new List<string>();
            foreach (var part in a.partLookup.ToList()) if (part != null) part.OnDetach += x => broke.Add($"{x.name}@{Time.time:0.0}");
            var pilots = a.pilots.Where(x => x != null).ToList();
            // Without its pilot: the game's flight step runs an AI pilot even when it is switched off, and it fought the auto-hover.
            var minds = pilots.Select(x => x.currentState).ToList();
            foreach (var x in pilots) x.currentState = null;
            var tilt = LivePlane.All<TiltWingController>(a).FirstOrDefault();
            var trim = LivePlane.All<HoverTrim>(a).FirstOrDefault();
            float t0 = Time.time, worst = 0f, turning = 0f; var trace = new List<string>(); bool on = false, shot = false, flown = false;
            string Now() => $"{Time.time - t0:0}s {a!.radarAlt:0} m, {a.rb.linearVelocity.y:+0.0;-0.0} m/s up, {a.speed:0} m/s, leans {Vector3.Angle(a.transform.up, Vector3.up):0} deg (nose {Mathf.Asin(Mathf.Clamp(a.transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg:+0;-0} up, {Mathf.Asin(Mathf.Clamp(-a.transform.right.y, -1f, 1f)) * Mathf.Rad2Deg:+0;-0} to the right), stick {a.GetInputs().pitch:0.0}/{a.GetInputs().roll:0.0}/{a.GetInputs().yaw:0.0}, throttle {a.GetInputs().throttle:0.00}" +
                            (tilt != null ? ", wings " + string.Join("/", tilt.rotatingJoints.Select(r => $"{r.GetAngle():0}")) : "") +
                            (trim != null ? $", front nozzles {trim.FrontShare:P0}" : "") + ", thrust " + Try(() => $"{LivePlane.All<Component>(a!).OfType<IThrustSource>().Sum(t => t.GetThrust()) / 1000:0} kN for {a!.rb.mass * 9.81f / 1000:0} kN on the root");
            // (Stick, for a helicopter: 3 s an axis, a quarter one way, as long the other way, then nothing.)
            float tries = def.unitPrefab.GetComponentInChildren<RotorShaft>(true) != null ? 9f : 0f, hold = 0.5f;
            var turned = new Vector3[3];
            while (Time.time - t0 < 46f + tries && a != null && !a.disabled)
            {
                float t = Time.time - t0;
                var c = a.GetInputs();
                if (t < 16f)
                {
                    if (!on) { c.throttle = 0.7f; try { a.GetControlsFilter().ToggleAutoHover(); } catch (Exception e) { Line("    hover: " + e.Message); } on = true; }
                    c.pitch = c.roll = c.yaw = 0f; c.throttle = 0.5f; c.customAxis1 = 0.18f;
                    try { a.FilterInputs(); } catch (Exception e) { Line("    hover: " + e.Message); break; }
                    if (t > 4f) worst = Mathf.Max(worst, Vector3.Angle(a.transform.up, Vector3.up));
                    if (t > 4f) { float way = a.rb.transform.InverseTransformDirection(a.rb.angularVelocity).y * Mathf.Rad2Deg; if (Mathf.Abs(way) > Mathf.Abs(turning)) turning = way; }
                    if (t > 4f) hold = Mathf.Lerp(hold, c.throttle, 0.05f);
                }
                else if (t < 16f + tries)
                {
                    int axis = Mathf.Min(2, (int)((t - 16f) / 3f)); float into = t - 16f - 3f * axis, way = into < 1.2f ? 0.25f : into < 2.4f ? -0.25f : 0f;
                    try { a.GetControlsFilter().SetAutoHover(false); } catch { }
                    c.pitch = axis == 0 ? way : 0f; c.roll = axis == 1 ? way : 0f; c.yaw = axis == 2 ? way : 0f; c.throttle = hold; c.customAxis1 = 0.18f;
                    try { a.FilterInputs(); } catch (Exception e) { Line("    stick: " + e.Message); break; }
                    // (As the stick counts: nose down, right roll, nose right.)
                    var spin = a.rb.transform.InverseTransformDirection(a.rb.angularVelocity) * Mathf.Rad2Deg; spin = new Vector3(spin.x, -spin.z, spin.y);
                    if (into > 0.3f && into < 1.2f && Mathf.Abs(spin[axis]) > Mathf.Abs(turned[axis][axis])) turned[axis] = spin;
                }
                else if (!flown)
                {
                    flown = true;
                    Line($"    hover: held for 16 s, leaned {worst:0} degrees at most, turned by itself at {turning:0.0} degrees a second at most, {trace.Count} looks: {string.Join("; ", trace)}");
                    if (tries > 0) Line("    stick, a quarter, degrees a second (nose down / right / nose right): " + string.Join(", ", new[] { "pitch", "roll", "yaw" }.Select((n, k) => $"{n} {turned[k].x:0}/{turned[k].y:0}/{turned[k].z:0}")) + $"; collective {hold:0.00}");
                    trace.Clear();
                    try { a.GetControlsFilter().SetAutoHover(false); } catch { }
                    for (int k = 0; k < pilots.Count; k++) if (pilots[k] != null) pilots[k].currentState = minds[k];
                }
                yield return new WaitForFixedUpdate();
                if (a == null) break;
                if (Time.time - t0 > (trace.Count + (flown ? 8f + tries / 2f : 0f)) * 2f + 1f) trace.Add(Now());
                if (!shot && t > 9f) { shot = true; yield return StartCoroutine(Shot(a, name, "16 hovering", View.Side)); }
            }
            if (!flown) Line($"    hover: LOST after {Time.time - t0:0} s: {string.Join("; ", trace)}");
            else Line($"    away: {string.Join("; ", trace)}; {(a == null || a.disabled ? "LOST" : "still flying")}");
            Line($"    hover broke: {(broke.Count == 0 ? "nothing" : string.Join(", ", broke))}");
            if (a != null && !a.disabled) yield return StartCoroutine(Shot(a, name, "17 flying away", View.Chase));
            RemovePlane(a);
        }

        private static readonly HarmonyLib.AccessTools.FieldRef<BayDoor, float> DoorAmount = HarmonyLib.AccessTools.FieldRefAccess<BayDoor, float>("openAmount");
        private static readonly HarmonyLib.AccessTools.FieldRef<BayDoor, float> DoorSpeed = HarmonyLib.AccessTools.FieldRefAccess<BayDoor, float>("openSpeed");

        /// <summary>The doors not open yet, how far they are, and how long the game gives them.</summary>
        private static string SlowDoors(BayDoor[] doors)
        {
            var slow = doors.Where(d => d != null && !d.IsOpen()).ToList();
            return slow.Count == 0 ? "" : ": " + Try(() => string.Join(", ", slow.Select(d => $"{d.name} ({d.GetType().Name}) {DoorAmount(d):0%}, needs {1f / Mathf.Max(DoorSpeed(d), 0.001f):0.0} s")));
        }

        private static int Try0(Func<int> read) { try { return read(); } catch { return 0; } }

        private IEnumerator SystemsParked(RegisteredPlane p, FactionHQ? hq, Airbase at)
        {
            var def = p.Definition; var name = def.unitName;
            var strip = (at.runways ?? new Airbase.Runway[0]).FirstOrDefault(r => r != null && r.Start != null && r.End != null);
            if (strip == null) { Line($"    parked: {at.name} has no runway"); yield break; }
            var along = Vector3.ProjectOnPlane(strip.End.position - strip.Start.position, Vector3.up).normalized;
            var spot = Vector3.Lerp(strip.Start.position, strip.End.position, 0.5f);
            spot.y = GroundY(spot);
            Aircraft? a = null;
            try
            {
                var stand = spot + Vector3.up * (def.spawnOffset.y + 0.15f);
                a = NetworkSceneSingleton<Spawner>.i.SpawnAircraft(null, def.unitPrefab, new Loadout(), 0.5f, default, stand.ToGlobalPosition(), Quaternion.LookRotation(along, Vector3.up),
                    Vector3.zero, null, hq, "OP parked " + name, 1f, 0.5f);
            }
            catch (Exception e) { Line($"    parked: spawn failed: {e.Message}"); yield break; }
            yield return new WaitForSeconds(1f);
            if (a == null || a.disabled) { Line("    parked: LOST in the first second"); yield break; }
            var broke = new List<string>();
            foreach (var part in a.partLookup.ToList()) if (part != null) part.OnDetach += x => broke.Add($"{x.name}@{Time.time:0.0}");
            var folder = a.GetComponent<WingFolder>();
            // How far up each folding tip stands, in the plane's own frame.
            var rest = folder == null ? new Vector3[0] : folder.Tips.Select((t, k) => t == null || folder.Anchors[k] == null ? Vector3.up : Quaternion.Inverse(t.transform.rotation) * folder.Anchors[k].parent.up).ToArray();
            string Tips() => folder == null ? "" : string.Join("/", folder.Tips.Select((t, k) => t == null || folder.Anchors[k] == null ? "gone"
                : $"{Vector3.SignedAngle(folder.Anchors[k].parent.up, t.transform.rotation * rest[k], folder.Anchors[k].parent.forward):0}"));
            float t0 = Time.time; var trace = new List<string>();
            bool shot = false;
            while (Time.time - t0 < (folder != null ? 24f : 10f) && a != null && !a.disabled)
            {
                bool off = folder == null || Time.time - t0 < 14f;
                a.NetworkIgnition = !off;
                var c = a.GetInputs(); if (c != null) { c.throttle = 0; c.brake = 1; }
                yield return new WaitForFixedUpdate();
                if (a == null) break;
                if (Time.time - t0 > trace.Count * 2f + 1f)
                    trace.Add($"{Time.time - t0:0}s {a.speed:0.0} m/s, {a.radarAlt:0.0} m" + (folder != null ? $", fold {folder.Share:0.00} at {Tips()} deg" : ""));
                if (!shot && Time.time - t0 > (folder != null ? 12.5f : 6f))
                {
                    shot = true;
                    yield return StartCoroutine(Shot(a, name, folder != null ? "14 parked, wings folded" : "14 parked", View.Front));
                    yield return StartCoroutine(CockpitShot(a, name + " parked"));
                }
            }
            if (a != null && !a.disabled && folder != null) yield return StartCoroutine(Shot(a, name, "15 wings spread again", View.Front));
            Line($"    parked: {string.Join("; ", trace)}; {(a == null || a.disabled ? "LOST" : "whole")}; broke: {(broke.Count == 0 ? "nothing" : string.Join(", ", broke))}" +
                 (a == null ? "" : "; moving parts: " + Try(() => string.Join(", ", LivePlane.All<PartMover>(a).GroupBy(m => m.Driver).Select(g => $"{g.Key} {string.Join("/", g.Select(m => $"{m.Share:0.0}"))}")))));
            RemovePlane(a);
        }
    }
}
