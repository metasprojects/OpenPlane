using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using OpenPlane.Core.Design;
using OpenPlane.Core.Preview;
using UnityEngine;
using UnityEngine.UI;

namespace OpenPlane.Mod
{
    /// <summary>
    /// The plane's own pictures where the game draws a plane: its map marker and hangar button, and the damage picture over the HUD, where
    /// each area of the drawing turns yellow and red with the part under it.
    /// </summary>
    internal static class PlanePictures
    {
        private sealed class Picture { public TopView View = null!; public Vector3 Offset; public Sprite? Lines; }
        private static readonly Dictionary<UnitDefinition, Picture> Made = new Dictionary<UnitDefinition, Picture>();
        private const int IconSize = 256, AreaSize = 128;

        /// <param name="offset">Where the design's own origin sits on the stock plane.</param>
        internal static void Make(AircraftDefinition def, AircraftDesign design, List<MeshData> meshes, Vector3 offset, List<string> notes)
        {
            var view = PlanePicture.Top(design, meshes);
            if (view.Empty) { notes.Add("no picture from above: the plane has no shape"); return; }
            def.mapIcon = Draw(def.name + " map", view.Icon(IconSize), IconSize, 255);
            Made[def] = new Picture { View = view, Offset = offset };
            notes.Add("map and hangar pictures drawn");
        }

        /// <summary>A white picture that is as solid as <paramref name="solid"/> says; its rows run from the top, Unity's from the bottom.</summary>
        private static Sprite Draw(string name, byte[] solid, int size, byte white)
        {
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    byte a = solid[(size - 1 - y) * size + x];
                    px[y * size + x] = new Color32(white, white, white, a);
                }
            var t = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
            t.SetPixels32(px); t.Apply(true, true);
            var s = Sprite.Create(t, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
            s.name = name;
            return s;
        }

        /// <summary>Puts the plane's own drawing on a damage picture before the game wires it up.</summary>
        internal static void Dress(StatusDisplay display, Aircraft aircraft)
        {
            if (aircraft == null || aircraft.definition == null || !Made.TryGetValue(aircraft.definition, out var pic) || display.aircraftBackground == null) return;
            var parts = new List<(UnitPart part, (double, double, double, double) box)>();
            foreach (var part in aircraft.partLookup)
                if (part != null && Box(aircraft.transform, part, pic.Offset, out var box)) parts.Add((part, box));
            if (parts.Count == 0) return;

            var back = display.aircraftBackground; var old = display.statusDisplays ?? new List<PartStatusDisplay>();
            var limits = old.Where(o => o?.partImage != null).GroupBy(o => o.partImage.gameObject.name).ToDictionary(g => g.Key, g => g.First().redStatusThreshold);
            var sorted = limits.Values.OrderBy(v => v).ToList(); float usual = sorted.Count > 0 ? sorted[sorted.Count / 2] : 20f;
            var look = old.FirstOrDefault(o => o?.partImage != null)?.partImage.material;
            var share = pic.View.Share(parts.Select(p => p.box).ToList(), AreaSize);
            var mine = new List<PartStatusDisplay>();
            for (int i = 0; i < parts.Count; i++)
            {
                var solid = new byte[AreaSize * AreaSize]; bool any = false;
                for (int k = 0; k < share.Length; k++) if (share[k] == i) { solid[k] = 255; any = true; }
                if (!any) continue;   // nothing of the plane is nearest to it
                var go = new GameObject(parts[i].part.gameObject.name, typeof(RectTransform));
                var at = (RectTransform)go.transform; var on = back.rectTransform;
                at.SetParent(on.parent, false); at.SetSiblingIndex(on.GetSiblingIndex());
                at.anchorMin = on.anchorMin; at.anchorMax = on.anchorMax; at.pivot = on.pivot; at.anchoredPosition = on.anchoredPosition; at.sizeDelta = on.sizeDelta;
                at.localRotation = on.localRotation; at.localScale = on.localScale;
                var image = go.AddComponent<Image>();
                image.sprite = Draw(go.name + " area", solid, AreaSize, 206); image.preserveAspect = true; image.raycastTarget = false;
                if (look != null) image.material = look;
                image.color = new Color(1f, 1f, 0f, 0f);
                go.AddComponent<OwnedSprite>().Sprite = image.sprite;
                mine.Add(new PartStatusDisplay { partImage = image, redStatusThreshold = limits.TryGetValue(go.name, out var l) ? l : usual });
            }
            foreach (var o in old) if (o?.partImage != null) o.partImage.gameObject.SetActive(false);
            display.statusDisplays = mine;
            back.sprite = pic.Lines != null ? pic.Lines : pic.Lines = Draw(aircraft.definition.name + " lines", pic.View.Lines, TopView.Size, 255);
            back.preserveAspect = true;
        }

        /// <summary>The box a part's own collision shapes fill, seen from above, in the design's coordinates.</summary>
        private static bool Box(Transform root, UnitPart part, Vector3 offset, out (double x0, double x1, double z0, double z1) box)
        {
            double x0 = double.MaxValue, x1 = double.MinValue, z0 = double.MaxValue, z1 = double.MinValue;
            foreach (var c in part.GetComponentsInChildren<Collider>(false))
            {
                if (!c.enabled || c.isTrigger || c.GetComponentInParent<UnitPart>() != part) continue;
                Bounds b;
                if (c is BoxCollider bx) b = new Bounds(bx.center, bx.size);
                else if (c is SphereCollider sp) b = new Bounds(sp.center, Vector3.one * sp.radius * 2);
                else if (c is CapsuleCollider cp) { var size = Vector3.one * cp.radius * 2; size[cp.direction] = Mathf.Max(cp.height, cp.radius * 2); b = new Bounds(cp.center, size); }
                else if (c is MeshCollider mc && mc.sharedMesh != null) b = mc.sharedMesh.bounds;
                else continue;
                for (int i = 0; i < 8; i++)
                {
                    var p = root.InverseTransformPoint(c.transform.TransformPoint(b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)))) - offset;
                    x0 = System.Math.Min(x0, p.x); x1 = System.Math.Max(x1, p.x); z0 = System.Math.Min(z0, p.z); z1 = System.Math.Max(z1, p.z);
                }
            }
            box = (x0, x1, z0, z1);
            return x1 >= x0;
        }

        /// <summary>Frees a picture made for one flight with the display it was on.</summary>
        private sealed class OwnedSprite : MonoBehaviour
        {
            public Sprite? Sprite;
            private void OnDestroy() { if (Sprite == null) return; Destroy(Sprite.texture); Destroy(Sprite); }
        }
    }

    [HarmonyPatch(typeof(StatusDisplay), nameof(StatusDisplay.Initialize))]
    internal static class DamagePicturePatch
    {
        private static void Prefix(StatusDisplay __instance, Aircraft aircraft)
        {
            // Without it the game shows the stock plane's drawing, as before.
            try { PlanePictures.Dress(__instance, aircraft); }
            catch (System.Exception e) { Plugin.Log.LogWarning("Damage picture: " + e.Message); }
        }
    }
}
