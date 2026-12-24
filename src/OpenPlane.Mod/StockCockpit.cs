using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.PhysicalHUD;
using OpenPlane.Core.Design;
using UnityEngine;
using Object = UnityEngine.Object;

namespace OpenPlane.Mod
{
    /// <summary>
    /// A stock plane's cockpit in this one: its panel and tub, its tactical screen with that plane's own page, stick, throttle and
    /// warning lights, put where the design's pilot sees them as that plane's pilot does, and its head-up display's dials. All of
    /// it is taken from the player's own game while it runs; nothing of the game's is in a plane file or in OpenPlane.
    /// </summary>
    internal static class StockCockpit
    {
        internal const string FrameName = "OpenPlane Stock Cockpit";

        /// <summary>The stock plane with this key; null when this game has none.</summary>
        internal static AircraftDefinition? Find(string? key)
            => string.IsNullOrWhiteSpace(key) || Encyclopedia.i == null || Encyclopedia.i.aircraft == null ? null
             : Encyclopedia.i.aircraft.FirstOrDefault(a => a != null && a.unitPrefab != null && !PlaneSystems.Signatures.ContainsKey(a)
                                                           && string.Equals(a.jsonKey, key!.Trim(), StringComparison.OrdinalIgnoreCase));

        internal static void Fit(AircraftDefinition def, AircraftParameters? basis, GameObject prefab, Aircraft aircraft, StockCockpitDef want, Transform cabin, Vector3 eye, List<string> notes, Action<string> change, Action<string> warn)
        {
            var from = Find(want.Plane);
            var there = from != null ? from.unitPrefab.GetComponent<Aircraft>() : null;
            if (from == null || there == null)
            {
                warn($"This game has no stock plane \"{want.Plane}\", so its cockpit wasn't brought over.");
                return;
            }
            string name = string.IsNullOrEmpty(from.unitName) ? from.jsonKey : from.unitName;
            bool dials = false, inside = false;
            if (want.Dials != false)
            {
                try { dials = Dials(def, basis, from, notes); }
                catch (Exception e) { notes.Add("stock dials FAILED: " + e.Message); }
            }
            try { inside = Interior(prefab, aircraft, there, want, cabin, eye, notes); }
            catch (Exception e) { notes.Add("stock cockpit FAILED: " + e.Message); Plugin.Log.LogWarning($"StockCockpit: {e}"); }
            if (inside) change($"The cockpit of the {name} is in it: its panel, working screen, stick, throttle and warning lights, taken from your own game.");
            if (dials) change($"Its head-up display has the dials of the {name}.");
        }

        // ------------------------------------------------------------------ panel, screen, stick, lights

        private static bool Interior(GameObject prefab, Aircraft aircraft, Aircraft there, StockCockpitDef want, Transform cabin, Vector3 eye, List<string> notes)
        {
            var mine = prefab.GetComponentInChildren<Cockpit>(true);
            var theirs = there.GetComponentsInChildren<Cockpit>(true).Where(c => c.tacScreenRender != null)
                              .OrderBy(c => there.cockpitViewPoint != null ? (c.tacScreenRender.bounds.center - there.cockpitViewPoint.position).sqrMagnitude : 0f).FirstOrDefault();
            if (theirs == null || there.cockpitViewPoint == null) { notes.Add("stock cockpit: that plane has none"); return false; }
            // That plane's page on the screen, also on the design's own radar screens.
            if (mine != null && theirs.tacScreenUIPrefab != null) mine.tacScreenUIPrefab = theirs.tacScreenUIPrefab;
            if (want.Interior == false) { notes.Add("stock cockpit: only its screen's page"); return false; }

            var root = there.transform;
            float scale = (float)want.ScaleOrDefault();
            var by = want.ShiftOrDefault();
            // The stock pilot's eye lands on the design's, whatever the size.
            var frame = new GameObject(FrameName).transform;
            frame.SetParent(cabin, false);
            frame.rotation = prefab.transform.rotation;
            frame.localScale = Vector3.one * scale;
            var seen = root.InverseTransformPoint(there.cockpitViewPoint.position);
            frame.position = eye + prefab.transform.rotation * (new Vector3((float)by[0], (float)by[1], (float)by[2]) - seen * scale);

            // Every piece keeps the row of parents it had, so the stick and throttle turn about their own feet.
            var made = new Dictionary<Transform, Transform> { [root] = frame };
            Transform Mirror(Transform t)
            {
                if (made.TryGetValue(t, out var known)) return known;
                var parent = t.parent != null ? Mirror(t.parent) : frame;
                var go = new GameObject("OpenPlane " + t.name);
                go.transform.SetParent(parent, false);
                go.transform.localPosition = t.localPosition; go.transform.localRotation = t.localRotation; go.transform.localScale = t.localScale;
                return made[t] = go.transform;
            }
            var drawn = new Dictionary<Renderer, MeshRenderer>();
            MeshRenderer? Draw(Renderer? r)
            {
                if (r == null) return null;
                if (drawn.TryGetValue(r, out var known)) return known;
                var mesh = r.GetComponent<MeshFilter>() is MeshFilter f ? f.sharedMesh : null;
                if (!(r is MeshRenderer) || mesh == null) return null;
                var go = Mirror(r.transform).gameObject;
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterials = r.sharedMaterials;
                mr.shadowCastingMode = r.shadowCastingMode; mr.receiveShadows = r.receiveShadows;
                return drawn[r] = mr;
            }

            bool Canopy(Renderer r) => r.name.IndexOf("canopy", StringComparison.OrdinalIgnoreCase) >= 0 || r.name.IndexOf("glass", StringComparison.OrdinalIgnoreCase) >= 0;
            var close = new List<MeshRenderer>();   // seen from the seat only
            var far = new List<MeshRenderer>();     // the plain one the game shows from outside
            foreach (var r in there.cockpitRenderers ?? new Renderer[0])
                if (r != null && !Canopy(r) && Draw(r) is MeshRenderer m) close.Add(m);
            var screen = Draw(theirs.tacScreenRender);
            if (screen != null && !close.Contains(screen)) close.Add(screen);
            foreach (var r in there.exteriorRenderers ?? new Renderer[0])
                if (r != null && !Canopy(r) && !PlaneBuilder.IsSkin(r) && r.transform.parent == theirs.transform.parent && r.name.IndexOf("interior", StringComparison.OrdinalIgnoreCase) >= 0 && Draw(r) is MeshRenderer m) far.Add(m);
            // The ejection seat hangs on the pilot. (One who sits further back or beside isn't in this plane.)
            foreach (var p in there.pilots ?? new Pilot[0])
            {
                if (p == null) continue;
                var seat = p.GetComponentsInChildren<MeshRenderer>(true).FirstOrDefault(r => r.name.IndexOf("seat", StringComparison.OrdinalIgnoreCase) >= 0);
                if (seat == null) continue;
                var at = root.InverseTransformPoint(seat.transform.position) - seen;
                if (Mathf.Abs(at.z) < 0.7f) Draw(seat);     // always drawn, as the game does
            }
            if (close.Count == 0) { Object.DestroyImmediate(frame.gameObject); notes.Add("stock cockpit: nothing to draw"); return false; }

            foreach (var r in close) r.enabled = far.Count == 0;
            if (far.Count > 0)
            {
                aircraft.cockpitRenderers = (aircraft.cockpitRenderers ?? new Renderer[0]).Concat(close).ToArray();
                aircraft.exteriorRenderers = (aircraft.exteriorRenderers ?? new Renderer[0]).Concat(far).ToArray();
            }

            // The game's own cockpit script goes on working, on these pieces.
            if (mine != null)
            {
                if (screen != null) mine.tacScreenRender = screen;
                mine.joysticks = (theirs.joysticks ?? new Cockpit.Joystick[0]).Where(j => j?.transform != null).Select(j => new Cockpit.Joystick { transform = Mirror(j.transform), range = j.range }).ToArray();
                mine.throttles = (theirs.throttles ?? new Cockpit.Throttle[0]).Where(t => t?.transform != null)
                                 .Select(t => new Cockpit.Throttle { transform = Mirror(t.transform), range = t.range, rotation = t.rotation, motion = t.motion }).ToArray();
            }
            if (screen != null && aircraft.targetCam != null) aircraft.targetCam.targetScreenRenderer = screen;
            int lamps = Lamps(aircraft, there, mine, Draw);
            if (screen != null)
            {
                // The page is drawn into the stock screen's own material; this checks that it arrives and shows it itself if it doesn't.
                var guard = screen.gameObject.AddComponent<StockScreen>();
                guard.Target = screen; guard.KeepIfLive = true;
            }
            notes.Add($"stock cockpit of {there.name}: {drawn.Count} pieces ({close.Count} from the seat, {far.Count} from outside), {lamps} warning lights, screen {(screen != null ? "yes" : "NO")}, "
                    + $"sticks {mine?.joysticks.Length ?? 0}, throttles {mine?.throttles.Length ?? 0}, size {scale:0.00}");
            return true;
        }

        /// <summary>The missile and terrain warning lights.</summary>
        private static int Lamps(Aircraft aircraft, Aircraft there, Cockpit? mine, Func<Renderer?, MeshRenderer?> draw)
        {
            var theirs = there.GetComponentInChildren<CockpitWarningLights>(true);
            if (theirs == null) return 0;
            var lit = (theirs.lightRenderers ?? new Renderer[0]).Select(draw).Where(r => r != null).Cast<Renderer>().ToArray();
            var ground = draw(theirs.terrainWarningRenderer);
            var ours = aircraft.GetComponentInChildren<CockpitWarningLights>(true);
            if (ours == null)
            {
                if (mine == null || (ground == null && lit.Length == 0)) return 0;
                ours = mine.gameObject.AddComponent<CockpitWarningLights>();
                ours.aircraft = aircraft;
                ours.terrainWarningClip = theirs.terrainWarningClip;
            }
            ours.lightRenderers = lit;
            foreach (var r in lit) r.enabled = false;
            // (The game's script reads this one each frame: it never goes without.)
            if (ground != null) ours.terrainWarningRenderer = ground;
            else if (ours.terrainWarningRenderer == null && lit.Length > 0) ours.terrainWarningRenderer = lit[0];
            if (ours.terrainWarningRenderer != null) ours.terrainWarningRenderer.enabled = false;
            return lit.Length + (ground != null ? 1 : 0);
        }

        // ------------------------------------------------------------------ the head-up display's dials

        /// <summary>Kinds of dial that need something of the plane's own: they come over only when the plane underneath has that kind too.</summary>
        private static readonly HashSet<string> Particular = new HashSet<string>
        {
            "RPMGauge", "PhysicalRPMGauge", "VRSWarning", "PropGauge", "NozzleGauge", "PhysicalNozzleGauge", "WingAngleGauge", "PhysicalWingAngleGauge",
            "CustomAxis1Gauge", "PhysicalCustomAxis1Gauge", "ReverseThrustGauge", "PhysicalReverseThrustGauge", "SystemStatusDisplay",
        };

        /// <summary>A dial's numbers that belong to the plane it is in, not to how it looks: which engine it reads, where it warns.</summary>
        private static readonly string[] OfThePlane =
        {
            "sourceNames", "sourceName", "warningThreshold", "rpmWarningThreshold", "vrsWarningThreshold", "maxRPM", "maxRpm", "hornThreshold", "gradientMax", "velocityThreshold",
            "targetAoA", "AoARange", "aoaRange", "speedLimit", "overspeedThreshold", "axisSplitPosition", "idleZone", "airbrake", "afterburner", "throttleRegions",
        };

        private static bool Dials(AircraftDefinition def, AircraftParameters? basis, AircraftDefinition from, List<string> notes)
        {
            var ours = def.aircraftParameters; var theirs = from.aircraftParameters;
            if (ours == null || theirs == null) return false;
            var solid = PlaneFittings.PhysicalDials(theirs);
            var left = new List<string>();
            var flat = Remade(theirs.HUDExtras, ours.HUDExtras, left);
            // (Some planes' own are found by name only.)
            var real = Remade(solid, ours.physicalHUDExtras != null ? ours.physicalHUDExtras : basis != null ? PlaneFittings.PhysicalDials(basis) : null, left);
            if (flat == null && real == null) { notes.Add("stock dials: that plane adds none"); return false; }
            if (flat != null) ours.HUDExtras = flat;
            if (real != null) ours.physicalHUDExtras = real;
            notes.Add($"stock dials of {from.jsonKey}: {Kinds(real ?? flat!)}" + (left.Count > 0 ? "; left out " + string.Join(", ", left.Distinct()) : ""));
            return true;
        }

        private static string Kinds(GameObject dials)
            => string.Join(", ", dials.GetComponentsInChildren<MonoBehaviour>(true).Where(IsDial).Select(b => b.GetType().Name.Replace("Physical", "")).Distinct());

        private static bool IsDial(MonoBehaviour? b) => b is HUDApp || b is PhysicalHUDApp;

        /// <summary>A copy of a stock plane's dials set up for the plane underneath, whose own (<paramref name="own"/>) have the numbers.</summary>
        private static GameObject? Remade(GameObject? original, GameObject? own, List<string> left)
        {
            if (original == null) return null;
            var copy = Object.Instantiate(original, Registry.Holder);
            copy.name = original.name;
            var mine = own != null ? own.GetComponentsInChildren<MonoBehaviour>(true).Where(IsDial).ToList() : new List<MonoBehaviour>();
            foreach (var dial in copy.GetComponentsInChildren<MonoBehaviour>(true).Where(IsDial).ToList())
            {
                if (dial == null) continue;
                var kind = dial.GetType();
                var same = mine.FirstOrDefault(m => m.GetType() == kind);
                if (same == null)
                {
                    if (!Particular.Contains(kind.Name)) continue;
                    left.Add(kind.Name.Replace("Physical", ""));
                    if (dial.gameObject == copy) Object.DestroyImmediate(dial); else Object.DestroyImmediate(dial.gameObject);
                    continue;
                }
                foreach (var field in OfThePlane)
                {
                    var f = FieldOf(kind, field);
                    if (f != null) f.SetValue(dial, f.GetValue(same));
                }
            }
            return copy;
        }

        /// <summary>A field by name, private and inherited ones too; null when there is none (Harmony's own search writes a warning each time).</summary>
        private static System.Reflection.FieldInfo? FieldOf(Type? kind, string name)
        {
            for (; kind != null && kind != typeof(MonoBehaviour); kind = kind.BaseType)
                if (kind.GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic
                                        | System.Reflection.BindingFlags.DeclaredOnly) is System.Reflection.FieldInfo f) return f;
            return null;
        }

        /// <summary>
        /// Once the dials run, each is tried on its own: one that can't read this plane is taken off, so it never stops the others
        /// (the game refreshes them in one go).
        /// </summary>
        internal sealed class DialCheck : MonoBehaviour
        {
            private float _since;

            internal static void On(Component manager, Aircraft? a)
            {
                if (manager == null || a == null || CockpitChoices.For(a)?.Stock == null || manager.GetComponent<DialCheck>() != null) return;
                manager.gameObject.AddComponent<DialCheck>();
            }

            private void Update()
            {
                _since += Time.deltaTime;
                if (_since < 1f) return;
                enabled = false;
                int fine = 0; var off = new List<string>();
                void Try(MonoBehaviour? app, Action refresh, Action drop)
                {
                    if (app == null || !app.isActiveAndEnabled) return;
                    try { refresh(); fine++; }
                    catch (Exception e) { off.Add($"{app.GetType().Name} ({e.GetType().Name})"); drop(); app.gameObject.SetActive(false); }
                }
                if (GetComponent<HUDAppManager>() is HUDAppManager flat && flat.apps != null)
                    for (int i = 0; i < flat.apps.Length; i++) { int k = i; var app = flat.apps[k]; Try(app, () => app.Refresh(), () => flat.apps[k] = null!); }
                if (GetComponent<PhysicalHUDAppManager>() is PhysicalHUDAppManager real && real.apps != null)
                    for (int i = 0; i < real.apps.Length; i++) { int k = i; var app = real.apps[k]; Try(app, () => app.Refresh(), () => real.apps[k] = null!); }
                Plugin.Log.LogInfo($"Stock dials on {name}: {fine} working{(off.Count > 0 ? ", taken off " + string.Join(", ", off) : "")}");
            }
        }
    }

    [HarmonyPatch(typeof(HUDAppManager), "Start")]
    internal static class FlatDialsPatch
    {
        private static void Postfix(HUDAppManager __instance) { try { StockCockpit.DialCheck.On(__instance, __instance.aircraft); } catch { } }
    }

    [HarmonyPatch(typeof(PhysicalHUDAppManager), nameof(PhysicalHUDAppManager.Initialize))]
    internal static class SolidDialsPatch
    {
        private static void Postfix(PhysicalHUDAppManager __instance, Aircraft aircraft) { try { StockCockpit.DialCheck.On(__instance, aircraft); } catch { } }
    }
}
