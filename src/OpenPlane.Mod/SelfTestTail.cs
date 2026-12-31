using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NuclearOption.SavedMission;
using UnityEngine;

namespace OpenPlane.Mod
{
    /// <summary>
    /// The self-test's tail phase: the plane from behind on full afterburner, then broken in two and burnt, each with pictures and with
    /// checks: every flame and glow at one of the design's nozzles, and every bit of skin drawn once after the break.
    /// </summary>
    internal sealed partial class SelfTest
    {
        /// <summary>A picture from close behind the first nozzle, a little to the side, and what the game draws there.</summary>
        private IEnumerator NozzleShot(Aircraft a, string label)
        {
            yield return new WaitForEndOfFrame();
            if (a == null) yield break;
            if (_cam == null) SetUpCamera();
            foreach (var n in LivePlane.All<JetNozzle>(a))
            {
                if (!(PlaneSystems.Get(n, "thrustTransform") is Transform at) || at == null) continue;
                foreach (var b in PlaneEngines.BurnersOf(n))
                    if (PlaneSystems.Get(b, "flameRenderer") is Renderer fr && fr != null)
                        Line($"    {label}: flame {(fr.enabled && fr.gameObject.activeInHierarchy ? "on" : "OFF")}, drawn {fr.bounds.size.ToString("0.00")} m, {a.transform.InverseTransformVector(fr.bounds.center - at.position).ToString("0.00")} from the nozzle, material {fr.sharedMaterial?.shader?.name}, throttle {a.controlInputs.throttle:0.00}");
            }
            foreach (var g in LivePlane.All<NozzleGlow>(a).Take(1))
                Line($"    {label}: glow {(g.GetComponent<Renderer>().enabled ? "on" : "OFF")}, stock shader {g.Source?.sharedMaterial?.shader?.name}, stock light {g.Source?.sharedMaterial?.GetColor("_EmissionColor").ToString("0.00")}, ours {g.GetComponent<Renderer>().sharedMaterial?.shader?.name}");
            var first = LivePlane.All<JetNozzle>(a).Select(n => PlaneSystems.Get(n, "thrustTransform") as Transform).FirstOrDefault(t => t != null);
            if (first == null) yield break;
            var f = a.transform.forward; var r = a.transform.right; var u = a.transform.up;
            _cam!.transform.position = first.position - f * 9f + r * 5f + u * 2.2f;
            _cam.transform.LookAt(first.position - f * 2.5f, u);
            _cam.Render();
            var previous = RenderTexture.active;
            RenderTexture.active = _rt;
            _tex!.ReadPixels(new Rect(0, 0, ShotWidth, ShotHeight), 0, 0); _tex.Apply();
            RenderTexture.active = previous;
            File.WriteAllBytes(Path.Combine(ShotDir, $"{Safe(label)} - t nozzle.jpg"), _tex.EncodeToJPG(88));
        }

        private IEnumerator TailPhase(FactionHQ? hq, List<Airbase> ours)
        {
            if (ours.Count == 0) yield break;
            // Two stock jets first, for how the game's own afterburner looks from the same place.
            var defs = (Encyclopedia.i?.aircraft ?? new List<AircraftDefinition>()).Where(a => a != null && (a.jsonKey == "Multirole1" || a.jsonKey == "Fighter1") && !Registry.IsOurs(a)).ToList();
            int stock = defs.Count;
            defs.AddRange(Selected("tail").Select(p => p.Definition));
            for (int di = 0; di < defs.Count; di++)
            {
                var def = defs[di];
                var at = ours[0].transform;
                var forward = Vector3.ProjectOnPlane(at.forward, Vector3.up).normalized;
                if (forward.sqrMagnitude < 0.5f) forward = Vector3.forward;
                var pos = at.position + Vector3.up * 2500f - forward * 6000f;
                Aircraft? a = null;
                try
                {
                    a = NetworkSceneSingleton<Spawner>.i.SpawnAircraft(null, def.unitPrefab, Sorties(def).Select(s => s.Loadout).FirstOrDefault() ?? new Loadout(), 0.5f, default, pos.ToGlobalPosition(),
                        Quaternion.LookRotation(forward, Vector3.up), forward * 200f, null, hq, "OP tail " + def.unitName, 1f, 0.5f);
                }
                catch (Exception e) { Line($"  tail {def.unitName}: spawn failed: {e.Message}"); continue; }
                for (float t = 0; t < 6f && a != null; t += Time.deltaTime) { a.controlInputs.throttle = 1f; yield return null; }
                if (a == null || a.disabled) { Line($"  tail {def.unitName}: lost before the test"); continue; }
                yield return StartCoroutine(Shot(a, def.unitName, "t afterburner", View.ChaseLow));
                yield return StartCoroutine(NozzleShot(a, def.unitName));
                if (di < stock) { RemovePlane(a); yield return new WaitForSeconds(0.5f); continue; }
                var glows = LivePlane.All<NozzleGlow>(a);
                var flames = LivePlane.All<Transform>(a).Where(t => t.name == "OpenPlane flame").ToList();
                var hook = LivePlane.All<TailHook>(a).FirstOrDefault();
                string At(Transform t) => a.transform.InverseTransformPoint(t.position).ToString("0.00");
                int astray = glows.Count(g => !flames.Any(f => Vector3.Distance(f.position, g.transform.position) < 0.3f));
                Line($"  tail {def.unitName,-12} {flames.Count} flames [{string.Join(" ", flames.Select(f => $"{At(f)} x{f.localScale.ToString("0.00")}"))}], {glows.Length} glows ({glows.Count(g => g.GetComponent<Renderer>().enabled)} lit)" +
                     $"{(astray > 0 ? $", FAIL {astray} glows away from the flames" : ", ok")}; hook {(hook != null ? $"{At(hook.transform)}, {hook.transform.lossyScale.x:0.00} times stock" : "none")}, drawn hook {(LivePlane.All<DrawnHook>(a).Any() ? "makes way" : "none")}");

                var front = a.cockpit as AeroPart;
                if (front == null) { RemovePlane(a); continue; }
                try { front.BreakAllJoints(); front.Break(a.rb.linearVelocity + a.transform.right * 4f, front.transform.position - a.transform.position); }
                catch (Exception e) { Line($"  tail {def.unitName}: break failed: {e.Message}"); }
                yield return new WaitForSeconds(0.7f);
                yield return StartCoroutine(Shot(a, def.unitName, "u broken", View.Side));
                if (a != null) foreach (var part in a.partLookup.ToList()) if (part != null && part.hitPoints > 0f) part.ApplyDamage(0f, 0f, 105f, 0f);
                yield return new WaitForSeconds(0.3f);
                yield return StartCoroutine(Shot(a, def.unitName, "v burnt", View.Side));
                var broken = a != null ? a.GetComponent<BreakUp>() : null;
                var counts = broken?.Report.Split(' ');
                bool once = counts != null && counts.Length > 7 && counts[5] == counts[7];
                Line($"  tail {def.unitName,-12} broken: {(broken == null ? "nothing of ours to break" : broken.Report + (once ? ", ok" : ", FAIL skin lost or drawn twice"))}");
                RemovePlane(a);
                yield return new WaitForSeconds(1f);
            }
        }
    }
}
