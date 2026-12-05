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
        private Aircraft? _aircraft;
        private Material? _camera, _tac;
        private bool _logged;
        private float _next;

        private void Start() { _aircraft = GetComponentInParent<Aircraft>(); }

        private void Update()
        {
            if (Target == null || _aircraft == null || Time.time < _next) return;
            _next = Time.time + 0.5f;
            try
            {
                var cockpit = _aircraft.GetComponentInChildren<Cockpit>(true);
                var stock = cockpit != null ? cockpit.tacScreenRender : null;
                // 0.2.1: the tactical screen's live picture is its TacScreen's render texture (the stock screen's shared
                // material doesn't hold it, so 0.2.0 showed a blank screen).
                var tacRt = Mode == "tactical" && cockpit != null && cockpit.tacScreen != null ? cockpit.tacScreen.renderTexture : null;
                if (tacRt != null)
                {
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
    }

    /// <summary>Cycles a screen's pages with the screen-page key (one page shows at a time).</summary>
    internal sealed class PageCycler : MonoBehaviour
    {
        public GameObject[] Pages = new GameObject[0];
        private int _i;

        private void Start() { for (int k = 0; k < Pages.Length; k++) if (Pages[k] != null) Pages[k].SetActive(k == 0); }

        private void Update()
        {
            if (Pages.Length < 2 || Plugin.ScreenPageKey == null || !Plugin.ScreenPageKey.Value.IsDown()) return;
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
        private CockpitWarningLights? _missiles;
        private float _next;
        private bool _on;

        private void Start()
        {
            _aircraft = GetComponentInParent<Aircraft>();
            _missiles = _aircraft != null ? _aircraft.GetComponentInChildren<CockpitWarningLights>(true) : null;
            if (Lit != null) Lit.enabled = false;
        }

        private bool Missile() => _missiles?.knownMissiles != null && _missiles.knownMissiles.Count > 0;
        private bool FuelLow(Aircraft a) => InstrumentDriver.Value(a, "fuel", out _, out _) < 0.15f;
        private bool Stall(Aircraft a) => a.radarAlt > 5f && InstrumentDriver.Value(a, "aoa", out _, out _) > 18f && a.speed < 90f;
        private bool Damage(Aircraft a) => a.partLookup != null && a.partLookup.Any(p => p != null && p.IsDetached());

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

    /// <summary>A plane whose design has no HUD ("none") hides the game's HUD while the player flies it.</summary>
    [HarmonyPatch(typeof(FlightHud), nameof(FlightHud.SetAircraft))]
    internal static class HudChoicePatch
    {
        private static bool _hidden;

        private static void Postfix(FlightHud __instance, Aircraft __0)
        {
            try
            {
                bool hide = CockpitChoices.For(__0)?.Hud == OpenPlane.Core.Design.CockpitDef.HudNone;
                if (hide) { FlightHud.EnableCanvas(false); _hidden = true; }
                else if (_hidden) { FlightHud.EnableCanvas(true); _hidden = false; }
            }
            catch (Exception e) { Plugin.Log.LogWarning("HUD choice skipped: " + e.Message); }
        }
    }

    /// <summary>A plane whose design turns the helmet display off hides it while the player flies it.</summary>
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
