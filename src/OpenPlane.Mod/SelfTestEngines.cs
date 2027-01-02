using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NuclearOption.SavedMission;
using OpenPlane.Core.Physics;
using UnityEngine;

namespace OpenPlane.Mod
{
    /// <summary>
    /// The self-test's engines phase: each plane held at three speeds and three heights on full throttle, and the push the game gives beside what the
    /// engine builder's test stand says for the same engines there.
    /// </summary>
    internal sealed partial class SelfTest
    {
        private int _enginesGood, _enginesAll, _enginesGoing;

        private IEnumerator EnginesPhase(FactionHQ? hq, List<Airbase> ours)
        {
            if (ours.Count == 0) yield break;
            _enginesGood = _enginesAll = 0; int beside = 0;
            // All side by side, a kilometre apart: one after the other takes a minute and a half each.
            foreach (var p in Selected("engines")) { _enginesGoing++; StartCoroutine(EngineRun(p, hq, ours[0], 1000f * beside++)); }
            while (_enginesGoing > 0) yield return new WaitForSeconds(1f);
            Line($"SCORE engines {_enginesGood}/{_enginesAll} within a tenth of the test stand");
        }

        /// <summary>What an engine really pushes with. The number a jet reports leaves out that the game weakens afterburners in thin air.</summary>
        private static double Push(IThrustSource t)
            => (t is Turbojet || t is Turbofan) && PlaneSystems.Get(t, "nozzles") is JetNozzle[] n && n.Length > 0 ? n.Sum(x => (double)PlaneEngines.F(x, "totalThrust")) : t.GetThrust();

        private IEnumerator EngineRun(RegisteredPlane p, FactionHQ? hq, Airbase from, float beside)
        {
            var def = p.Definition; var design = p.Design; Aircraft? a = null;
            var forward = Vector3.ProjectOnPlane(from.transform.forward, Vector3.up).normalized; if (forward.sqrMagnitude < 0.5f) forward = Vector3.forward;
            if (design == null) Line($"  engines {def.unitName}: no design, skipped");
            else
                try
                {
                    a = NetworkSceneSingleton<Spawner>.i.SpawnAircraft(null, def.unitPrefab, new Loadout(), 1f, default,
                        (from.transform.position + Vector3.up * 3000f + Vector3.Cross(Vector3.up, forward) * beside).ToGlobalPosition(),
                        Quaternion.LookRotation(forward, Vector3.up), forward * StartSpeed(def, 100f), null, hq, "OP engines " + def.unitName, 1f, 1f);
                }
                catch (Exception e) { Line($"  engines {def.unitName}: spawn failed: {e.Message}"); }
            if (a == null || design == null) { _enginesGoing--; yield break; }
            SelfTestHooks.Shielded.Add(a);
            // A plane with nothing but ramjets has a booster until Mach 1.6.
            double booster = a.GetComponent<DesignedThrust>()?.BoosterN ?? 0;
            var rows = new List<string>(); float ran = 0f, v = 100f;
            // (Clear of the hills, and a propeller plane only as fast as propellers go: at Mach 0.9 it breaks up.)
            foreach (var height in new[] { 3000f, 6000f, 11000f })
                foreach (var mach in design.Engines.Any(EngineExits.IsJet) ? new[] { 0.3f, 0.9f, 1.4f } : new[] { 0.2f, 0.3f, 0.45f })
                {
                    // The first point waits for the engines to run up; the next ones for the speed to get there (at 6 g, or the pilot is hurt) and
                    // the numbers to settle.
                    float wait = ran <= 0f ? 14f : 4f, want = mach * LevelInfo.GetSpeedOfSound(height);
                    for (float t = 0f; t < wait && a != null && !a.disabled; t += Mathf.Abs(v - want) < 1f ? Time.fixedDeltaTime : 0f)
                    {
                        v = Mathf.MoveTowards(v, want, 60f * Time.fixedDeltaTime);
                        var at = a.rb.position; at.y += height - a.GlobalPosition().y;
                        a.rb.position = at; a.rb.rotation = Quaternion.LookRotation(forward, Vector3.up); a.rb.velocity = forward * v; a.rb.angularVelocity = Vector3.zero;
                        // (The game's pilot takes the throttle back above its own cruising speed.)
                        foreach (var pilot in a.pilots) if (pilot != null && pilot.currentState != null) pilot.SwitchState(null!);
                        a.controlInputs.throttle = 1f;
                        yield return new WaitForFixedUpdate();
                    }
                    ran += wait; if (a == null || a.disabled) break;
                    double push = LivePlane.All<Component>(a).OfType<IThrustSource>().Sum(Push) + (a.GetComponent<PropPull>()?.MoreN ?? 0);
                    double stand = design.Engines.Where(e => EngineExits.IsJet(e) || (e.PowerKw ?? 0) > 0).Sum(e => Performance.ThrustOf(e, v, height, true)) + booster * EngineCurves.Share(EngineCurves.Booster, mach), off = stand > 0 ? push / stand - 1 : 0;
                    _enginesAll++; if (Math.Abs(off) <= 0.1 || Math.Abs(push - stand) < 500) _enginesGood++;
                    rows.Add($"{height / 1000:0.#} km Mach {mach:0.0}: {push / 1000:0.0} kN, stand {stand / 1000:0.0} ({100 * off:+0;-0} %)");
                }
            Line($"  engines {def.unitName}: " + (a == null || a.disabled ? "LOST; " : "") + string.Join("; ", rows) + (a != null ? "; " + string.Join(" + ", LivePlane.All<Component>(a).OfType<IThrustSource>().Select(t => $"{t.GetType().Name} {t.GetThrust() / 1000:0.0}")) : ""));
            if (a != null) RemovePlane(a);
            _enginesGoing--;
        }
    }
}
