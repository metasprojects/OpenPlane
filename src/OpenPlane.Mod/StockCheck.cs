using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace OpenPlane.Mod
{
    /// <summary>
    /// Developer check: are the game's own planes still exactly as the game made them? Every value of every stock plane and of every shared
    /// data object is written down before our planes are built, and compared after that and at the end of a self-test.
    /// </summary>
    internal static class StockCheck
    {
        private static Dictionary<string, string>? _before;
        private static List<UnityEngine.Object> _things = new List<UnityEngine.Object>();
        private static readonly Dictionary<UnityEngine.Object, string> Names = new Dictionary<UnityEngine.Object, string>();

        internal static void Take()
        {
            _before = null;
            try
            {
                _things = new List<UnityEngine.Object>(); Names.Clear(); Used.Clear();
                foreach (var so in Resources.FindObjectsOfTypeAll<ScriptableObject>())
                    if (so != null && so.GetType().Assembly.GetName().Name == "Assembly-CSharp" && !(so is Encyclopedia)) Add(so, so.GetType().Name + " " + so.name);
                foreach (var def in Resources.FindObjectsOfTypeAll<AircraftDefinition>())
                {
                    if (def == null || def.unitPrefab == null) continue;
                    foreach (var c in def.unitPrefab.GetComponentsInChildren<Component>(true))
                        if (c is MonoBehaviour || c is Transform || c is Rigidbody) Add(c, def.jsonKey + " " + PathOf(c.transform, def.unitPrefab.transform) + " " + c.GetType().Name + " " + c.GetInstanceID());
                }
                var all = new Dictionary<string, string>();
                foreach (var t in _things) all[Names[t]] = Text(t);
                _before = all;
                Plugin.Log.LogInfo($"[StockCheck] {all.Count} things of the game written down.");
            }
            catch (Exception e) { Plugin.Log.LogWarning("[StockCheck] couldn't be taken: " + e); }
        }

        internal static void Compare(string when)
        {
            if (_before == null) return;
            try
            {
                int changed = 0, gone = 0;
                foreach (var t in _things)
                {
                    if (t == null) { gone++; continue; }
                    string was = _before[Names[t]], now = Text(t);
                    if (was == now) continue;
                    if (++changed <= 60) Plugin.Log.LogInfo($"[StockCheck] {when}: CHANGED {Names[t]}: {Difference(was, now)}");
                }
                Plugin.Log.LogInfo($"[StockCheck] {when}: {(changed == 0 ? "the game's own planes are untouched" : changed + " things of the game CHANGED")} ({_things.Count} looked at, {gone} gone).");
            }
            catch (Exception e) { Plugin.Log.LogWarning("[StockCheck] couldn't compare: " + e); }
        }

        private static void Add(UnityEngine.Object o, string name)
        {
            if (Names.ContainsKey(o)) return;
            string unique = name; if (!Used.Add(unique)) { unique = name + " " + o.GetInstanceID(); Used.Add(unique); }
            Names[o] = unique; _things.Add(o);
        }
        private static readonly HashSet<string> Used = new HashSet<string>();

        private static string Text(UnityEngine.Object o)
        {
            if (o is Transform t) return $"at {t.localPosition:F4} turned {t.localRotation:F4} size {t.localScale:F4} on {t.gameObject.activeSelf} children {t.childCount}";
            if (o is Rigidbody r) return $"mass {r.mass} drag {r.linearDamping} {r.angularDamping} centre {r.centerOfMass:F4}";
            return ((o is Behaviour b && !b.enabled) ? "off " : "") + JsonUtility.ToJson(o);
        }

        private static string PathOf(Transform t, Transform root)
        {
            var parts = new List<string>();
            for (var x = t; x != null && x != root; x = x.parent) parts.Add(x.name);
            parts.Reverse(); return parts.Count == 0 ? "(root)" : string.Join("/", parts);
        }

        /// <summary>The first place where two texts differ, with the field's name before it.</summary>
        private static string Difference(string a, string b)
        {
            int i = 0, most = Math.Min(a.Length, b.Length); while (i < most && a[i] == b[i]) i++;
            int from = Math.Max(0, a.LastIndexOf(",\"", Math.Max(0, Math.Min(i, a.Length - 1)), StringComparison.Ordinal)); if (i - from > 160) from = Math.Max(0, i - 80);
            string Cut(string s) => from >= s.Length ? "(shorter)" : s.Substring(from, Math.Min(110, s.Length - from));
            return $"was {Cut(a)} | now {Cut(b)}";
        }
    }
}
