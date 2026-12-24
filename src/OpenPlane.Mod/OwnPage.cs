using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using TMPro;
using UnityEngine;

namespace OpenPlane.Mod
{
    // A screen page or head-up display the player laid out in the builder (InstrumentDef.Readouts): numbers, words and bars where they
    // want them, and on a head-up display symbols that lie over the world outside (where the nose points, where the plane goes, the horizon).
    internal static partial class DesignVisuals
    {
        /// <summary>Plans the page on an instrument's face: w by h metres. The text is made when the plane spawns, as on the other pages.</summary>
        internal static void AddOwnPage(Transform root, InstrumentDef ins, float w, float h, MaterialFactory mats)
        {
            var shown = Readouts.For(ins);
            if (shown.Count == 0) return;
            var page = root.gameObject.AddComponent<OwnPage>();
            page.W = w; page.H = h; page.OnGlass = ins.Kind == "hud";
            page.Reads = shown.Select(r => r.Reads).ToArray();
            page.X = shown.Select(r => -(float)r.X * w / 2).ToArray();      // the pilot's right is local -x
            page.Y = shown.Select(r => (float)r.Y * h / 2).ToArray();
            page.High = shown.Select(r => (float)r.Size * h).ToArray();
            page.Bare = shown.Select(r => r.Bare).ToArray();
            page.Bars = new Transform[shown.Count];
            page.Signs = new Transform[shown.Count];
            var glow = mats.Glow(OwnPage.Green, 2.2f);
            var dim = mats.Glow(new Color(0.15f, 0.45f, 0.2f), 1.2f);
            for (int i = 0; i < shown.Count; i++)
            {
                float th = page.High[i];
                if (Readouts.IsSymbol(shown[i].Reads))
                {
                    var sign = new GameObject("sign " + shown[i].Reads).transform;
                    sign.SetParent(root, false);
                    sign.localPosition = new Vector3(0, 0, Print);
                    float line = th * 0.12f;
                    void Stroke(float x, float y, float sx, float sy) => Part(sign, "stroke", Box(new Vector3(sx, sy, 0.0004f)), glow, new Vector3(x, y, 0), Quaternion.identity);
                    if (shown[i].Reads == "horizon")
                    {
                        Stroke(-w * 0.155f, 0, w * 0.17f, line); Stroke(w * 0.155f, 0, w * 0.17f, line);
                    }
                    else
                    {
                        bool path = shown[i].Reads == "path";
                        float r = th * (path ? 0.32f : 0.7f);
                        Part(sign, "ring", Loop(r, line), glow, Vector3.zero, Quaternion.identity);
                        if (path) { Stroke(-r * 2, 0, r * 2, line); Stroke(r * 2, 0, r * 2, line); Stroke(0, r * 1.6f, line, r * 1.2f); }
                        else Stroke(0, 0, line * 1.4f, line * 1.4f);
                    }
                    page.Signs[i] = sign;
                }
                else if (shown[i].Bar)
                {
                    // Its name, then the bar, together centred on the place.
                    float name = shown[i].Bare ? 0 : Readouts.NameOf(shown[i].Reads).Length * th * 0.62f + th * 0.4f, length = th * 5f;
                    float left = page.X[i] + (name + length) / 2;             // the left end as the pilot sees it
                    var track = Part(root, shown[i].Reads + " track", Box(new Vector3(length, th * 0.8f, 0.0005f), new Vector3(-length / 2, 0, 0)), dim, new Vector3(left - name, page.Y[i], Under), Quaternion.identity);
                    var pivot = new GameObject(shown[i].Reads + " bar").transform;
                    pivot.SetParent(root, false);
                    pivot.localPosition = new Vector3(left - name, page.Y[i], Over);
                    Part(pivot, "fill", Box(new Vector3(length, th * 0.6f, 0.0005f), new Vector3(-length / 2, 0, 0)), glow, Vector3.zero, Quaternion.identity);
                    page.Bars[i] = pivot;
                    page.X[i] = left - (name - th * 0.4f) / 2;                // where the name goes
                }
            }
        }

        /// <summary>A flat ring, facing along local +z.</summary>
        private static Mesh Loop(float radius, float line, int sides = 28)
        {
            var v = new List<Vector3>(); var t = new List<int>();
            for (int i = 0; i < sides; i++)
            {
                float a = i * 2 * Mathf.PI / sides;
                var d = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0);
                v.Add(d * (radius - line / 2)); v.Add(d * (radius + line / 2));
                int k = i * 2, m = (i + 1) % sides * 2;
                t.AddRange(new[] { k, k + 1, m + 1, k, m + 1, m, k, m + 1, k + 1, k, m, m + 1 });      // both sides
            }
            var mesh = new Mesh { name = "openplane-loop" };
            mesh.SetVertices(v); mesh.SetTriangles(t, 0); mesh.SetNormals(v.Select(_ => Vector3.forward).ToList()); mesh.RecalculateBounds();
            return mesh;
        }
    }

    /// <summary>Keeps a player's own page up to date: numbers and words ten times a second, bars and symbols every frame.</summary>
    [DefaultExecutionOrder(9000)]      // after the camera has moved, so the symbols lie where the pilot looks through the glass
    internal sealed class OwnPage : MonoBehaviour
    {
        internal static readonly Color Green = new Color(0.45f, 1f, 0.55f);
        public float W, H;
        /// <summary>On a head-up display: read against the daylight outside, not a dark screen.</summary>
        public bool OnGlass;
        public string[] Reads = new string[0];
        public float[] X = new float[0], Y = new float[0], High = new float[0];
        public bool[] Bare = new bool[0];
        public Transform[] Bars = new Transform[0], Signs = new Transform[0];
        private TextMeshPro?[] _texts = new TextMeshPro?[0];
        private Aircraft? _aircraft;
        private float _next;

        private void Start()
        {
            _aircraft = LivePlane.Of(this);
            _texts = new TextMeshPro?[Reads.Length];
            try
            {
                for (int i = 0; i < Reads.Length; i++)
                    if (Signs[i] == null && !(Bars[i] != null && Bare[i]))
                    {
                        var t = _texts[i] = DesignVisuals.MakeText(transform, Reads[i], X[i], Y[i], High[i], W, Green, Bars[i] != null ? Readouts.NameOf(Reads[i]) : "");
                        // As bright as the game's own symbols: plain green was hardly there against the landscape (seen on 2026-12-23).
                        if (OnGlass && t != null && t.fontMaterial.HasProperty("_FaceColor")) t.fontMaterial.SetColor("_FaceColor", new Color(4f, 4f, 4f, 1f));
                    }
            }
            catch (Exception e) { Plugin.Log.LogInfo("Own cockpit page: text skipped: " + e.Message); }
        }

        private void LateUpdate()
        {
            var a = _aircraft;
            if (a == null) return;
            try
            {
                Camera? eye = null;
                for (int i = 0; i < Reads.Length; i++)
                {
                    if (Bars[i] != null) Bars[i].localScale = new Vector3(Mathf.Clamp(InstrumentDriver.Value(a, Reads[i], out _, out _) / (float)Readouts.Full[Reads[i]], 0.001f, 1f), 1, 1);
                    else if (Signs[i] != null) Place(Signs[i], Reads[i], a, eye ??= Camera.main);
                }
                if (Time.time < _next) return;
                _next = Time.time + 0.1f;
                for (int i = 0; i < Reads.Length; i++)
                {
                    var t = _texts[i];
                    if (t == null || Bars[i] != null) continue;
                    var s = Say(a, Reads[i], Bare[i]);
                    if (t.text != s) t.text = s;
                }
            }
            catch (Exception e) { Plugin.Log.LogInfo("Own cockpit page stopped: " + e.Message); enabled = false; }
        }

        internal static string Say(Aircraft a, string reads, bool bare)
        {
            switch (reads)
            {
                case "weapon":
                {
                    var w = a.weaponManager != null ? a.weaponManager.currentWeaponStation?.WeaponInfo : null;
                    return w != null ? (string.IsNullOrEmpty(w.shortName) ? w.weaponName : w.shortName).ToUpperInvariant() : "NO WEAPON";
                }
                case "ammo": return (a.weaponManager != null ? a.weaponManager.currentWeaponStation?.GetAmmoReadout() : null) ?? "";
                case "gear": return a.gearDeployed ? "GEAR DOWN" : bare ? "" : "GEAR UP";
                case "warning": return WarningDriver.Worst(a);
                case "clock": return DateTime.Now.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
            }
            return Readouts.Text(reads, Number(a, reads), bare);
        }

        private static float Number(Aircraft a, string reads)
        {
            switch (reads)
            {
                case "airspeed-kt": return InstrumentDriver.Value(a, "airspeed", out _, out _);
                case "altitude-ft": return InstrumentDriver.Value(a, "altitude", out _, out _);
                case "radar-altitude-ft": return a.radarAlt;
                case "mach": return a.speed / Mathf.Max(200f, LevelInfo.GetSpeedOfSound(a.GlobalPosition().y));
                case "missiles": return LivePlane.KnownMissiles(a).Count(m => m != null);
                default: return InstrumentDriver.Value(a, reads, out _, out _);
            }
        }

        /// <summary>Puts a symbol where the pilot, looking through the glass, sees that direction outside; off the glass it is hidden.</summary>
        private void Place(Transform sign, string reads, Aircraft a, Camera? eye)
        {
            var nose = a.transform.forward;
            var flat = Vector3.ProjectOnPlane(nose, Vector3.up);
            var way = reads == "path" ? (a.rb != null && a.rb.velocity.sqrMagnitude > 25f ? a.rb.velocity.normalized : nose)
                    : reads == "horizon" ? (flat.sqrMagnitude > 1e-4f ? flat.normalized : Vector3.zero) : nose;
            Vector2 at = default;
            bool seen = eye != null && way != Vector3.zero && Through(eye.transform.position, way, out at) && Mathf.Abs(at.x) < W * 0.49f && Mathf.Abs(at.y) < H * 0.49f;
            if (seen)
            {
                sign.localPosition = new Vector3(at.x, at.y, sign.localPosition.z);
                if (reads == "horizon")
                {
                    // Along the horizon: towards a point a little further round.
                    if (Through(eye!.transform.position, Quaternion.AngleAxis(3f, Vector3.up) * way, out var beside) && (beside - at).sqrMagnitude > 1e-10f)
                        sign.localRotation = Quaternion.Euler(0, 0, Mathf.Atan2(beside.y - at.y, beside.x - at.x) * Mathf.Rad2Deg);
                    sign.localScale = new Vector3(Mathf.Clamp01((W / 2 - Mathf.Abs(at.x)) / (W * 0.24f)), 1, 1);
                }
            }
            if (sign.gameObject.activeSelf != seen) sign.gameObject.SetActive(seen);
        }

        /// <summary>Where the line from the eye along a direction goes through the glass, in the glass's own frame.</summary>
        private bool Through(Vector3 eye, Vector3 way, out Vector2 at)
        {
            var from = transform.InverseTransformPoint(eye);
            var to = transform.InverseTransformDirection(way);
            at = default;
            if (from.z < 0.02f || to.z > -0.05f) return false;      // behind the glass, or looking along it
            var p = from - to * (from.z / to.z);
            at = new Vector2(p.x, p.y);
            return true;
        }
    }
}
