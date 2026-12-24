using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx.Configuration;
using OpenPlane.Core.Design;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace OpenPlane.Mod
{
    /// <summary>
    /// Mod managers install the mod without a single plane, so nothing in the game showed that it was there. When no planes are
    /// found, the main menu says so: it can add the four starter planes that lie next to the mod's DLL and says where the app is. (They
    /// are files, not made here: a plane made by the game's own runtime could differ in a last digit, and then lobbies don't match.)
    /// </summary>
    internal sealed class Welcome : MonoBehaviour
    {
        internal const string AppPage = "https://github.com/metasprojects/OpenPlane/releases/latest";
        private static ConfigEntry<bool>? _show;
        private GameObject? _canvas;
        private float _next;

        internal static void Bind(ConfigFile config, GameObject host)
        {
            _show = config.Bind("Menu", "NoPlanesMessage", true, "When OpenPlane finds no planes, say so on the main menu and offer the starter planes.");
            if (_show.Value && !Application.isBatchMode && !Plugin.SelfTest.Value) host.AddComponent<Welcome>();
        }

        private void Update()
        {
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 1f;
            if (_canvas != null || !Plugin.Ready || MainMenu.State != MainMenu.LoadingState.Loaded) return;
            if (Registry.FilesFound != 0) { Destroy(this); return; }
            var menu = Object.FindFirstObjectByType<MainMenu>();
            if (menu == null) return;
            try { Ask(menu); }
            catch (Exception e) { Plugin.Log.LogWarning("The no-planes message couldn't be shown: " + e.Message); Destroy(this); }
        }

        /// <summary>The starter planes that came with the mod (tools/package.ps1 puts them next to the DLL).</summary>
        private static string[] Starters()
        {
            var folder = Path.GetDirectoryName(typeof(Plugin).Assembly.Location);
            return string.IsNullOrEmpty(folder) ? new string[0] : Directory.GetFiles(folder, "*" + OplanePackage.Extension).OrderBy(f => f, StringComparer.Ordinal).ToArray();
        }

        private void Ask(MainMenu menu)
        {
            var starters = Starters();
            var buttons = new List<(string, Action)>();
            if (starters.Length > 0) buttons.Add(("Add the starter planes", () => Add(menu, starters)));
            buttons.Add(("Get the app", () => Application.OpenURL(AppPage)));
            buttons.Add(("Don't show this again", Never));
            buttons.Add(("Not now", Close));
            Panel(menu, "OpenPlane is installed, but it has no planes yet",
                "OpenPlane flies planes made with the free OpenPlane app: ones you build, ones converted from Flyout, and ones friends send you.\n\n"
                + (starters.Length > 0 ? "Start with the starter planes, or get the app and build your own." : "Get the app to build or convert your first one."), buttons.ToArray());
        }

        private void Add(MainMenu menu, string[] starters)
        {
            Close();
            var names = new List<string>();
            string? wrong = null;
            try
            {
                Directory.CreateDirectory(Plugin.AircraftFolder);
                foreach (var from in starters)
                {
                    var to = Path.Combine(Plugin.AircraftFolder, Path.GetFileName(from));
                    if (!File.Exists(to)) File.Copy(from, to);
                    names.Add(Path.GetFileNameWithoutExtension(from));
                }
            }
            catch (Exception e) { wrong = e.Message; Plugin.Log.LogError("Adding the starter planes: " + e); }
            Plugin.Log.LogInfo($"Starter planes added from the menu: {string.Join(", ", names)}");
            if (wrong != null && names.Count == 0)
                Panel(menu, "The starter planes couldn't be added", wrong + "\n\nThe OpenPlane app can add them instead.", ("Get the app", () => Application.OpenURL(AppPage)), ("Close", Close));
            else
                Panel(menu, "Added. Restart the game to fly them", $"{string.Join(", ", names)}.\n\nThe game loads planes when it starts. After the restart, pick one in a hangar.\n"
                    + "In multiplayer everyone in the lobby needs the same planes.", ("Quit the game", Application.Quit), ("Later", Close));
        }

        private void Never() { if (_show != null) _show.Value = false; Close(); }

        private void Close()
        {
            if (_canvas != null) Destroy(_canvas);
            Destroy(this, 0.1f);
        }

        /// <summary>A panel over the menu, in plain Unity parts; what lies under it can't be clicked while it is there.</summary>
        private void Panel(MainMenu menu, string title, string text, params (string label, Action run)[] buttons)
        {
            var font = menu.GetComponentsInChildren<Text>(true).Concat(Object.FindObjectsByType<Text>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                           .Select(t => t.font).FirstOrDefault(f => f != null) ?? Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var canvas = new GameObject("OpenPlane message", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            _canvas = canvas;
            var c = canvas.GetComponent<Canvas>(); c.renderMode = RenderMode.ScreenSpaceOverlay; c.sortingOrder = 30000;
            var fit = canvas.GetComponent<CanvasScaler>(); fit.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; fit.referenceResolution = new Vector2(1920, 1080); fit.matchWidthOrHeight = 0.5f;

            RectTransform Box(string name, Transform parent, Color colour, Vector2 size, Vector2 at)
            {
                var go = new GameObject(name, typeof(RectTransform), typeof(Image));
                go.transform.SetParent(parent, false);
                go.GetComponent<Image>().color = colour;
                var r = (RectTransform)go.transform; r.sizeDelta = size; r.anchoredPosition = at;
                return r;
            }
            void Write(Transform parent, string what, int size, FontStyle style, TextAnchor anchor, Vector2 area, Vector2 at, Color colour)
            {
                var go = new GameObject("text", typeof(RectTransform), typeof(Text));
                go.transform.SetParent(parent, false);
                var t = go.GetComponent<Text>();
                t.font = font; t.text = what; t.fontSize = size; t.fontStyle = style; t.alignment = anchor; t.color = colour; t.raycastTarget = false;
                t.horizontalOverflow = HorizontalWrapMode.Wrap; t.verticalOverflow = VerticalWrapMode.Overflow;
                var r = (RectTransform)go.transform; r.sizeDelta = area; r.anchoredPosition = at;
            }

            var shade = Box("shade", canvas.transform, new Color(0, 0, 0, 0.6f), Vector2.zero, Vector2.zero);
            shade.anchorMin = Vector2.zero; shade.anchorMax = Vector2.one;
            const float wide = 940, high = 400;
            var panel = Box("panel", canvas.transform, new Color(0.075f, 0.08f, 0.085f, 0.98f), new Vector2(wide, high), Vector2.zero);
            Box("line", panel, new Color(1f, 0.27f, 0.2f), new Vector2(wide, 4), new Vector2(0, high / 2 - 2));
            Write(panel, title, 32, FontStyle.Bold, TextAnchor.MiddleLeft, new Vector2(wide - 80, 50), new Vector2(0, high / 2 - 58), Color.white);
            Write(panel, text, 23, FontStyle.Normal, TextAnchor.UpperLeft, new Vector2(wide - 80, 190), new Vector2(0, 15), new Color(0.82f, 0.84f, 0.85f));
            float width = (wide - 80 - 14 * (buttons.Length - 1)) / buttons.Length, x = -(wide - 80) / 2 + width / 2;
            for (int i = 0; i < buttons.Length; i++)
            {
                var (label, run) = buttons[i];
                var b = Box(label, panel, i == 0 ? new Color(0.85f, 0.2f, 0.15f) : new Color(0.2f, 0.215f, 0.225f), new Vector2(width, 60), new Vector2(x, -high / 2 + 62));
                Write(b, label, 20, i == 0 ? FontStyle.Bold : FontStyle.Normal, TextAnchor.MiddleCenter, new Vector2(width - 12, 58), Vector2.zero, Color.white);
                b.gameObject.AddComponent<Button>().onClick.AddListener(() => run());
                x += width + 14;
            }
        }
    }
}
