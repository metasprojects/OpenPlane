using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace OpenPlane.Mod
{
    /// <summary>
    /// Something in the cockpit the pilot can work: the gear lever, a switch, a screen with several pages. Held down, the control key
    /// names what the pilot looks at (or has the pointer on); let go, it works it. Each does what the game's own key for it does, by the
    /// same call, so other players see it as they always do.
    /// </summary>
    internal sealed class CockpitControl : MonoBehaviour
    {
        /// <summary>gear, engine, radar, lights, assist, guns or page.</summary>
        public string Works = "";
        /// <summary>How far its middle stands from its base along its own +z, and how big it is (m).</summary>
        public float Reach, Size = 0.02f;
        private static readonly List<CockpitControl> All = new List<CockpitControl>();
        private static int _frame = -1;
        private Aircraft? _aircraft;

        private void Start() { _aircraft = LivePlane.Of(this); }
        private void OnEnable() { All.Add(this); }
        private void OnDisable() { All.Remove(this); }

        private void Update()
        {
            // One of them looks after the key for all.
            if (_frame == Time.frameCount) return;
            _frame = Time.frameCount;
            var key = Plugin.ControlKey;
            if (key == null) return;
            try
            {
                // Read straight: the shortcut's own test gives up while other keys, such as the throttle's, are held.
                var main = key.Value.MainKey;
                bool with = key.Value.Modifiers.All(Input.GetKey), held = main != KeyCode.None && with && Input.GetKey(main), done = !held && main != KeyCode.None && with && Input.GetKeyUp(main);
                if (!held && !done) { CockpitLabel.Say(null); return; }
                if (CameraStateManager.cameraMode != CameraMode.cockpit || !GameManager.GetLocalAircraft(out var mine) || mine == null) return;
                var eye = Camera.main;
                if (eye == null) return;
                var to = Cursor.visible && Cursor.lockState != CursorLockMode.Locked ? eye.ScreenPointToRay(Input.mousePosition) : new Ray(eye.transform.position, eye.transform.forward);
                CockpitControl? best = null;
                float near = 6f;
                foreach (var c in All)
                {
                    if (c == null || c._aircraft != mine) continue;
                    var way = c.transform.position + c.transform.forward * c.Reach - to.origin;
                    // How far off the line of sight it stands, less how big it looks.
                    float off = Vector3.Angle(to.direction, way) - Mathf.Atan2(c.Size / 2, Mathf.Max(0.05f, way.magnitude)) * Mathf.Rad2Deg;
                    if (off < near) { near = off; best = c; }
                }
                if (best == null) { CockpitLabel.Say("Look at a switch"); return; }
                if (done) best.Work(mine);
                CockpitLabel.Say(best.Name(mine), done ? 1.5f : 0.2f);
            }
            catch (Exception e) { Plugin.Log.LogWarning("Cockpit control skipped: " + e.Message); }
        }

        /// <summary>Whether what it works is on (down for the gear).</summary>
        internal static bool On(Aircraft a, string works) => works switch
        {
            "gear" => a.gearDeployed,
            "engine" => a.Ignition,
            "radar" => a.radar != null && a.radar.activated,
            "lights" => Lights(a) is { } l && l.isOn,
            "assist" => a.flightAssist,
            "guns" => a.weaponManager != null && a.weaponManager.gunsLinked,
            _ => false,
        };

        private static NavLights? Lights(Aircraft a) => a.navLights != null ? a.navLights : (a.navLights = a.GetComponentInChildren<NavLights>());

        private string Name(Aircraft a)
        {
            bool on = On(a, Works);
            return Works switch
            {
                "gear" => "Gear lever: " + (on ? "down" : "up"),
                "engine" => "Engines: " + (on ? "on" : "off"),
                "radar" => a.radar == null ? "No radar on board" : "Radar: " + (on ? "on" : "off"),
                "lights" => "Navigation lights: " + (on ? "on" : "off"),
                "assist" => "Flight assist: " + (on ? "on" : "off"),
                "guns" => "Guns: " + (on ? "linked" : "split"),
                "page" => "Screen: next page",
                _ => "",
            };
        }

        private void Work(Aircraft a)
        {
            switch (Works)
            {
                case "gear":
                    // The game's own rule: not on the ground, and not while the legs still move.
                    if (a.radarAlt <= 0.2f) return;
                    if (a.gearState == LandingGear.GearState.LockedExtended) a.SetGear(deployed: false);
                    else if (a.gearState == LandingGear.GearState.LockedRetracted) a.SetGear(deployed: true);
                    break;
                case "engine": a.CmdToggleIgnition(); break;
                case "radar": if (a.radar != null) a.CmdToggleRadar(); break;
                case "lights": if (Lights(a) != null) a.ToggleNavLights(); break;
                case "assist": a.TogglePitchLimiter(); break;
                case "guns": if (a.weaponManager != null) a.weaponManager.ToggleGunsLinked(); break;
                case "page": GetComponent<PageCycler>()?.Next(); break;
            }
        }
    }

    /// <summary>The name of the control the pilot looks at, a little under the middle of the picture.</summary>
    internal sealed class CockpitLabel : MonoBehaviour
    {
        private static CockpitLabel? _it;
        private string _text = "";
        private float _until;
        private GUIStyle? _style;

        internal static void Say(string? text, float seconds = 0.2f)
        {
            if (text == null) { if (_it != null && _it.enabled && Time.unscaledTime > _it._until) _it.enabled = false; return; }
            if (_it == null)
            {
                var o = new GameObject("OpenPlane cockpit label");
                DontDestroyOnLoad(o);
                _it = o.AddComponent<CockpitLabel>();
                _it.useGUILayout = false;
            }
            _it._text = text; _it._until = Time.unscaledTime + seconds; _it.enabled = true;
        }

        private void OnGUI()
        {
            if (Time.unscaledTime > _until) return;
            _style ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            _style.fontSize = Mathf.Max(14, Screen.height / 54);
            var at = new Rect(0, Screen.height * 0.56f, Screen.width, Screen.height / 20f);
            _style.normal.textColor = Color.black;
            GUI.Label(new Rect(at.x + 1.5f, at.y + 1.5f, at.width, at.height), _text, _style);
            _style.normal.textColor = new Color(0.93f, 0.92f, 0.9f);
            GUI.Label(at, _text, _style);
        }
    }
}
