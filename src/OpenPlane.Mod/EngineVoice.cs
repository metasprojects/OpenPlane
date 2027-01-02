using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using UnityEngine;

namespace OpenPlane.Mod
{
    /// <summary>
    /// The game's own engine recordings, higher or lower to fit the size of the design's engines. The game sets the pitch of each sound itself while the
    /// plane flies; what it sets is moved by our share once, right after.
    /// </summary>
    internal sealed class EngineVoice : MonoBehaviour
    {
        [SerializeField] private List<AudioSource> _sources = new List<AudioSource>();
        [SerializeField] private List<float> _by = new List<float>();
        [SerializeField] private List<bool> _silent = new List<bool>();
        private float[] _set = new float[0];

        internal static AudioSource? Of(object engine, string field) => AccessTools.Field(engine.GetType(), field)?.GetValue(engine) as AudioSource;

        internal static void Fit(GameObject prefab, List<EngineDef> jets, double stockThrustN, List<string> notes)
        {
            var engines = prefab.GetComponentsInChildren<Turbojet>(true).Cast<Component>().Concat(prefab.GetComponentsInChildren<Turbofan>(true)).ToList(); if (engines.Count == 0 || jets.Count == 0) return;
            float whine = (float)EngineTone.Jet(jets, stockThrustN, engines.Count), roar = (float)EngineTone.Roar(jets, stockThrustN, engines.Count); bool whines = EngineTone.Whines(jets);
            if (whines && Mathf.Abs(whine - 1f) < 0.02f && Mathf.Abs(roar - 1f) < 0.02f) return;
            var voice = prefab.GetComponent<EngineVoice>() ?? prefab.AddComponent<EngineVoice>();
            foreach (var e in engines) voice.Add(Of(e, "turbineAudio"), whine, !whines);
            foreach (var n in prefab.GetComponentsInChildren<JetNozzle>(true)) voice.Add(Of(n, "thrustAudio"), roar, false);
            notes.Add(whines ? $"engine sound {whine:0.00} times as high, its roar {roar:0.00}" : $"no turbine to hear, roar {roar:0.00} times as high");
        }

        internal void Add(AudioSource? s, float by, bool silent) { if (s == null || _sources.Contains(s)) return; _sources.Add(s); _by.Add(by); _silent.Add(silent); }

        private void LateUpdate()
        {
            if (_set.Length != _sources.Count) _set = new float[_sources.Count];
            for (int i = 0; i < _sources.Count; i++)
            {
                var s = _sources[i]; if (s == null) continue;
                if (_silent[i]) { s.mute = true; continue; }
                if (s.pitch == _set[i]) continue;       // the game hasn't touched it since
                s.pitch *= _by[i]; _set[i] = s.pitch;
            }
        }
    }
}
