using System;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace OpenPlane.Mod
{
    /// <summary>
    /// A design screen showing one of the game's own working pictures: "tactical" is the stock cockpit's tactical screen (its
    /// radar and map picture, and the targeting camera when the game switches to it); "camera" is the targeting camera's picture
    /// itself. The game renders both into textures for its one cockpit screen; any number of design screens can show them.
    /// </summary>
    internal sealed class StockScreen : MonoBehaviour
    {
        public string Mode = "tactical";
        public Renderer? Target;
        /// <summary>A stock cockpit's own screen: left alone as long as the live picture is already in its material.</summary>
        public bool KeepIfLive;
        private Aircraft? _aircraft;
        private Material? _camera, _tac;
        private bool _logged;
        private float _next;

        private Cockpit? _cockpit;

        private void Start() { _aircraft = LivePlane.Of(this); }

        private void Update()
        {
            if (Target == null || _aircraft == null || Time.time < _next) return;
            _next = Time.time + 0.5f;
            try
            {
                if (_cockpit == null) _cockpit = LivePlane.CockpitOf(_aircraft);
                var cockpit = _cockpit;
                var stock = cockpit != null ? cockpit.tacScreenRender : null;
                // 0.2.1: the tactical screen's live picture is its TacScreen's render texture (the stock screen's shared
                // material doesn't hold it, so 0.2.0 showed a blank screen).
                var tacRt = Mode == "tactical" && cockpit != null && cockpit.tacScreen != null ? cockpit.tacScreen.renderTexture : null;
                if (tacRt != null)
                {
                    if (KeepIfLive && Target.sharedMaterial != _tac && Target.sharedMaterial is Material own
                        && (own.mainTexture == tacRt || (own.HasProperty("_EmissionMap") && own.GetTexture("_EmissionMap") == tacRt)))
                    {
                        if (!_logged) { _logged = true; Plugin.Log.LogInfo($"Stock screen: {name} shows its own live picture {tacRt.width}x{tacRt.height}"); }
                        return;
                    }
                    if (_tac == null)
                    {
                        _tac = new Material(Target.sharedMaterial) { name = "OpenPlane tactical screen" };
                        _tac.EnableKeyword("_EMISSION");
                    }
                    if (_tac.mainTexture != tacRt)
                    {
                        _tac.mainTexture = tacRt;
                        if (_tac.HasProperty("_BaseMap")) _tac.SetTexture("_BaseMap", tacRt);
                        if (_tac.HasProperty("_BaseColor")) _tac.SetColor("_BaseColor", Color.white);
                        _tac.SetTexture("_EmissionMap", tacRt);
                        _tac.SetColor("_EmissionColor", Color.white);
                    }
                    if (Target.sharedMaterial != _tac) Target.sharedMaterial = _tac;
                    if (cockpit.tacScreen.cam != null && !cockpit.tacScreen.cam.enabled) cockpit.tacScreen.cam.enabled = true;
                    if (!_logged) { _logged = true; Plugin.Log.LogInfo($"Stock screen: tactical picture {tacRt.width}x{tacRt.height} on {name}"); }
                    return;
                }
                if (Mode == "camera")
                {
                    var rt = _aircraft.targetCam != null && _aircraft.targetCam.cam != null ? _aircraft.targetCam.cam.targetTexture : null;
                    if (rt != null)
                    {
                        if (_camera == null)
                        {
                            _camera = new Material(stock != null ? stock.sharedMaterial : Target.sharedMaterial) { name = "OpenPlane camera screen" };
                            _camera.EnableKeyword("_EMISSION");
                        }
                        if (_camera.mainTexture != rt)
                        {
                            _camera.mainTexture = rt;
                            if (_camera.HasProperty("_BaseMap")) _camera.SetTexture("_BaseMap", rt);
                            _camera.SetTexture("_EmissionMap", rt); _camera.SetColor("_EmissionColor", Color.white);
                        }
                        if (Target.sharedMaterial != _camera) Target.sharedMaterial = _camera;
                        return;
                    }
                }
                // The tactical picture (the camera page falls back to it until the camera has a picture).
                if (stock != null && stock.sharedMaterial != null && Target.sharedMaterial != stock.sharedMaterial) Target.sharedMaterial = stock.sharedMaterial;
            }
            catch (Exception e) { Plugin.Log.LogInfo("Stock screen picture stopped: " + e.Message); enabled = false; }
        }

        /// <summary>Developer check: what this screen shows right now.</summary>
        internal string Describe()
        {
            try
            {
                var m = Target != null ? Target.sharedMaterial : null;
                // A stock cockpit's own screen glows with its picture (the emission map); ours carry it as the main picture too.
                var rt = m == null ? null : m.mainTexture as RenderTexture ?? (m.HasProperty("_EmissionMap") ? m.GetTexture("_EmissionMap") as RenderTexture : null);
                string what = rt != null ? $"live picture {rt.width}x{rt.height} ({ScreenCheck.Levels(rt)})" : $"no live picture (material {(m != null ? m.name : "none")})";
                return $"screen \"{Mode}\" {(isActiveAndEnabled ? "on" : "off")}, stock cockpit {(_cockpit != null ? "found" : "NOT found")}, "
                     + $"tactical screen {(_cockpit != null && _cockpit.tacScreen != null ? "found" : "NOT found")}: {what}";
            }
            catch (Exception e) { return $"screen \"{Mode}\" check failed: {e.Message}"; }
        }
    }

    internal static class ScreenCheck
    {
        /// <summary>The brightest and the average level (0 to 1) of a live picture: a blank one has next to no difference.</summary>
        internal static string Levels(RenderTexture rt)
        {
            var before = RenderTexture.active;
            var small = RenderTexture.GetTemporary(64, 64, 0);
            Texture2D? t = null;
            try
            {
                Graphics.Blit(rt, small);
                RenderTexture.active = small;
                t = new Texture2D(64, 64, TextureFormat.RGB24, false);
                t.ReadPixels(new Rect(0, 0, 64, 64), 0, 0);
                var levels = t.GetPixels().Select(p => p.maxColorComponent).ToArray();
                return $"brightest {levels.Max():0.00}, darkest {levels.Min():0.00}, average {levels.Average():0.000}";
            }
            finally
            {
                RenderTexture.active = before;
                RenderTexture.ReleaseTemporary(small);
                if (t != null) UnityEngine.Object.Destroy(t);
            }
        }
    }

    /// <summary>Cycles a screen's pages with the screen-page key (one page shows at a time).</summary>
    internal sealed class PageCycler : MonoBehaviour
    {
        public GameObject[] Pages = new GameObject[0];
        private int _i;

        private void Start() { for (int k = 0; k < Pages.Length; k++) if (Pages[k] != null) Pages[k].SetActive(k == 0); }

        private void Update()
        {
            if (Plugin.ScreenPageKey != null && Plugin.ScreenPageKey.Value.IsDown()) Next();
        }

        /// <summary>Shows the next page.</summary>
        internal void Next()
        {
            if (Pages.Length < 2) return;
            if (Pages[_i] != null) Pages[_i].SetActive(false);
            _i = (_i + 1) % Pages.Length;
            if (Pages[_i] != null) Pages[_i].SetActive(true);
        }
    }

    /// <summary>
    /// A warning light: lit while its condition holds. missile: a missile is coming (the game's own missile warning; it
    /// blinks); fuel-low: under 15 % fuel; stall: slow and at a high angle of attack in the air; gear: the landing gear is down
    /// (steady green); damage: a part has broken off; master: any of missile, fuel-low, stall or damage.
    /// </summary>
    internal sealed class WarningDriver : MonoBehaviour
    {
        public string Reads = "master";
        public Renderer? Lit;
        private Aircraft? _aircraft;
        private float _next;
        private bool _on;

        private void Start()
        {
            _aircraft = LivePlane.Of(this);
            if (Lit != null) Lit.enabled = false;
        }

        /// <summary>The most urgent warning in a word, or nothing: for a page of the player's own.</summary>
        internal static string Worst(Aircraft a)
            => LivePlane.KnownMissiles(a).Count > 0 ? "MISSILE" : Stall(a) ? "STALL" : FuelLow(a) ? "LOW FUEL" : Damage(a) ? "DAMAGE" : "";

        private bool Missile() => _aircraft != null && LivePlane.KnownMissiles(_aircraft).Count > 0;
        private static bool FuelLow(Aircraft a) => InstrumentDriver.Value(a, "fuel", out _, out _) < 0.15f;
        private static bool Stall(Aircraft a) => a.radarAlt > 5f && InstrumentDriver.Value(a, "aoa", out _, out _) > 18f && a.speed < 90f;
        private static bool Damage(Aircraft a) => a.partLookup != null && a.partLookup.Any(p => p != null && p.IsDetached());

        private void LateUpdate()
        {
            var a = _aircraft;
            if (a == null || Lit == null) return;
            try
            {
                if (Time.time >= _next)
                {
                    _next = Time.time + 0.2f;
                    switch (Reads)
                    {
                        case "missile": _on = Missile(); break;
                        case "fuel-low": _on = FuelLow(a); break;
                        case "stall": _on = Stall(a); break;
                        case "gear": _on = a.gearDeployed; break;
                        case "damage": _on = Damage(a); break;
                        default: _on = Missile() || FuelLow(a) || Stall(a) || Damage(a); break;
                    }
                }
                bool blink = Reads == "missile" || Reads == "stall" || (Reads == "master" && Missile());
                Lit.enabled = _on && (!blink || Mathf.Sin(Time.time * 12f) > 0f);
            }
            catch { enabled = false; }
        }
    }

    /// <summary>The design's choice of the game's HUD and helmet display, for the plane the player flies.</summary>
    internal static class CockpitChoices
    {
        internal static OpenPlane.Core.Design.CockpitDef? For(Aircraft? a)
            => a != null && a.definition is AircraftDefinition def ? Registry.Find(def)?.Design?.Cockpit : null;
    }

    /// <summary>
    /// A design without a HUD ("none"), or with its helmet display off, hides the game's while its cockpit is looked out of. The
    /// game draws them as things out in front of the glass; this hides those.
    /// </summary>
    [HarmonyPatch(typeof(NuclearOption.PhysicalHUD.PhysicalHUDRoot), "LateUpdate")]
    internal static class HudChoicePatch
    {
        private static bool _hud, _hmd;

        private static void Postfix(NuclearOption.PhysicalHUD.PhysicalHUDRoot __instance)
        {
            try
            {
                var choice = CockpitChoices.For(__instance.CurrentAircraft);
                Hide(__instance.HUDCenterController, choice?.Hud == OpenPlane.Core.Design.CockpitDef.HudNone, ref _hud);
                Hide(__instance.HMDCenterController, choice?.Hmd == false, ref _hmd);
            }
            catch (Exception e) { Plugin.Log.LogWarning("HUD choice skipped: " + e.Message); }
        }

        private static void Hide(Component? what, bool hide, ref bool hidden)
        {
            if (what == null || (!hide && !hidden)) return;
            if (what.gameObject.activeSelf == hide) what.gameObject.SetActive(!hide);
            hidden = hide;
        }
    }

    /// <summary>
    /// The game shows the flat speed, height, fuel and so on for each piece of its HUD that isn't there, so a design without a HUD
    /// got those instead: seen in the game on 2026-12-23. The weapon and flare counts in the corner stay.
    /// </summary>
    [HarmonyPatch(typeof(HUDAppManager), nameof(HUDAppManager.EvaluateGranularFallback))]
    internal static class FlatPiecesChoicePatch
    {
        private static void Postfix(HUDAppManager __instance)
        {
            try
            {
                if (__instance.apps == null || CockpitChoices.For(__instance.aircraft)?.Hud != OpenPlane.Core.Design.CockpitDef.HudNone) return;
                foreach (var app in __instance.apps)
                    if (app != null && !(app is WeaponIndicator) && !(app is CountermeasureIndicator)) app.gameObject.SetActive(false);
            }
            catch (Exception e) { Plugin.Log.LogWarning("HUD choice skipped: " + e.Message); }
        }
    }

    /// <summary>The same for the game's flat HUD, which it still has as a setting (the cockpit view turns it on last).</summary>
    [HarmonyPatch(typeof(CameraCockpitState), nameof(CameraCockpitState.EnterState))]
    internal static class FlatHudChoicePatch
    {
        private static void Postfix(CameraStateManager __0)
        {
            try
            {
                var mode = SceneSingleton<NuclearOption.PhysicalHUD.HUDModeManager>.i;
                if (mode == null || mode.IsPhysical3D || !GameManager.GetLocalAircraft(out var mine) || __0.followingUnit != mine) return;
                if (CockpitChoices.For(mine)?.Hud == OpenPlane.Core.Design.CockpitDef.HudNone) FlightHud.EnableCanvas(false);
            }
            catch (Exception e) { Plugin.Log.LogWarning("HUD choice skipped: " + e.Message); }
        }
    }

    /// <summary>And its flat helmet display.</summary>
    [HarmonyPatch(typeof(HeadMountedDisplay), "Update")]
    internal static class HmdChoicePatch
    {
        private static bool _hidden;

        private static void Postfix(HeadMountedDisplay __instance)
        {
            try
            {
                var a = __instance.aircraftPrev;
                bool hide = CockpitChoices.For(a)?.Hmd == false;
                if (hide == _hidden) return;
                foreach (var c in __instance.GetComponentsInChildren<Canvas>(true)) c.enabled = !hide;
                _hidden = hide;
            }
            catch { }
        }
    }
}
