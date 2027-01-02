using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using UnityEngine;

namespace OpenPlane.Mod
{
    /// <summary>
    /// Jets on a plane with propellers, and afterburners on a stock plane without them. In the game an engine is a part by itself: it reads the throttle,
    /// burns the plane's fuel, pushes through its nozzles and stops when its body part is shot; the plane only keeps a list of them, of any kind. So the
    /// engine and the burners of a stock fighter go onto the plane, and everything after this step scales and places them as its own.
    /// </summary>
    internal static class BorrowedJets
    {
        internal static void Fit(GameObject prefab, Aircraft? aircraft, AircraftDesign design, List<MeshData> meshes, Func<double[], Vector3> toRoot, List<string> notes, Action<string> change)
        {
            var ours = design.Engines.Where(EngineExits.IsJet).ToList();
            if (ours.Count == 0 || design.IsHelicopter()) return;
            bool burns = ours.Any(e => e.AfterburnerThrustN > e.MaxThrustN);
            bool jets = prefab.GetComponentInChildren<Turbojet>(true) != null || prefab.GetComponentInChildren<Turbofan>(true) != null;
            bool turns = design.Engines.Any(e => (e.PowerKw ?? 0) > 0) && prefab.GetComponentInChildren<TurbineEngine>(true) != null;
            if (jets ? !burns : !turns) return;

            if (!jets)
            {
                var source = Source(); var part = prefab.GetComponent<UnitPart>() ?? aircraft?.cockpit;
                if (source == null || part == null) { notes.Add("jets beside the propellers: no stock jet to take them from"); return; }
                var exits = EngineExits.Find(design, meshes).Select(e => toRoot(e.Position)).ToList();
                foreach (var at in exits) AddJet(prefab, source, part, at);
                notes.Add($"jets beside the propellers: {exits.Count} made like the {source.transform.root.name}'s");
                change($"It has {(exits.Count == 1 ? "a jet" : exits.Count + " jets")} beside its propellers, and both push.");
            }
            if (!burns) return;
            // (Nozzles that hold a hovering plane up are aimed and shared out by the game's hover control.)
            var bare = prefab.GetComponentsInChildren<JetNozzle>(true).Where(n => (n.afterburners == null || n.afterburners.Length == 0) && n.thrustTransform != null).ToList();
            if (bare.Count == 0 || bare.Any(n => Mathf.Abs(n.pitchThrust) > 0.01f) || prefab.GetComponentInChildren<DuctedThrustSystem>(true) != null) return;
            var from = Source()?.nozzles[0];
            if (from == null) { notes.Add("afterburner: no stock one to take"); return; }
            foreach (var n in bare) n.afterburners = from.afterburners.Select(b => Burner(b, from, n)).ToArray();
            notes.Add($"afterburners: {bare.Count} nozzles get the {from.transform.root.name}'s");
        }

        /// <summary>A stock fighter's jet with one nozzle and an afterburner whose pieces are all there.</summary>
        private static Turbojet? Source()
            => (Encyclopedia.i?.aircraft ?? new List<AircraftDefinition>()).Where(a => a != null && a.unitPrefab != null && !PlaneSystems.Signatures.ContainsKey(a)).Select(a => a.unitPrefab)
                .OrderBy(p => p.name.StartsWith("SmallFighter1", StringComparison.Ordinal) ? 0 : p.name.StartsWith("Fighter1", StringComparison.Ordinal) ? 1 : 2)
                .SelectMany(p => p.GetComponentsInChildren<Turbojet>(true))
                .FirstOrDefault(j => j.nozzles != null && j.nozzles.Length == 1 && j.nozzles[0] != null && j.nozzles[0].thrustTransform != null && j.turbineSpoolAudio != null && j.turbineIntakeAudio != null
                    && j.nozzles[0].afterburners is { Length: > 0 } b && b.All(x => x?.flameRenderer != null && Alone(x.flameRenderer) && x.nozzleGlowRenderer != null && x.source != null && x.distantSource != null));

        private static void AddJet(GameObject prefab, Turbojet source, UnitPart part, Vector3 at)
        {
            var root = prefab.transform; var old = source.nozzles[0];
            var place = new GameObject("OpenPlane jet").transform;
            place.SetParent(part.transform, false);
            place.SetPositionAndRotation(root.TransformPoint(at), root.rotation);
            var thrust = new GameObject("OpenPlane jet thrust").transform;
            thrust.SetParent(place, false);

            var nozzle = place.gameObject.AddComponent<JetNozzle>();
            Copy(old, nozzle);
            var engine = place.gameObject.AddComponent<Turbojet>();
            Copy(source, engine);

            nozzle.part = part; nozzle.turbojet = engine; nozzle.engine = null; nozzle.thrustTransform = thrust;
            nozzle.thrustProportion = 1f; nozzle.pitchThrust = nozzle.rollThrust = 0f;
            nozzle.vectorTransforms = new Transform[0]; nozzle.afterburners = new JetNozzle.Afterburner[0];
            var haze = nozzle.heatHaze; haze.system = Puffs(haze.system, old, nozzle); nozzle.heatHaze = haze;
            nozzle.glow = Puffs(nozzle.glow, old, nozzle);

            engine.nozzles = new[] { nozzle }; engine.criticalParts = new[] { part };
            // All its dry thrust at full throttle; what its nozzle turns is the design's (Vectoring).
            engine.vectoringTransforms = new Transform[0]; engine.thrustVectoring = Vector3.zero; engine.splitThrustFactor = 0f; engine.throttleRemap = new Vector2(0f, 1f);
            engine.altitudeThrust = new AnimationCurve(source.altitudeThrust.keys);
            engine.turbineSpoolAudio = Sound(source.turbineSpoolAudio, place); engine.turbineIntakeAudio = Sound(source.turbineIntakeAudio, place);
        }

        /// <summary>The same burner for another nozzle: its own flame as far behind the nozzle, its own sounds.</summary>
        private static JetNozzle.Afterburner Burner(JetNozzle.Afterburner from, JetNozzle old, JetNozzle nozzle)
        {
            var b = new JetNozzle.Afterburner();
            Copy(from, b);
            b.thrustDirection = nozzle.thrustTransform;
            b.flameRenderer = Piece(from.flameRenderer, old, nozzle);
            b.source = Sound(from.source, nozzle.thrustTransform); b.distantSource = Sound(from.distantSource, nozzle.thrustTransform);
            // The glow is the stock nozzle's own metal: the design draws its nozzle itself, so this one isn't seen. (The game sets its colour all the same.)
            var glow = new GameObject("OpenPlane nozzle glow").AddComponent<MeshRenderer>();
            glow.transform.SetParent(nozzle.transform, false);
            glow.sharedMaterial = from.nozzleGlowRenderer.sharedMaterial; glow.enabled = false;
            b.nozzleGlowRenderer = glow;
            return b;
        }

        private static ParticleSystem? Puffs(ParticleSystem? from, JetNozzle old, JetNozzle nozzle) => from == null || !Alone(from) ? null : Piece(from, old, nozzle);

        /// <summary>A piece that holds nothing but itself, so a copy of it brings no second engine or body part along.</summary>
        private static bool Alone(Component c) => c.GetComponentInChildren<JetNozzle>(true) == null && c.GetComponentInChildren<UnitPart>(true) == null && c.GetComponentInChildren<Turbojet>(true) == null;

        /// <summary>A copy of a nozzle's piece, standing to the new nozzle's thrust as the old one stands to its own.</summary>
        private static T Piece<T>(T from, JetNozzle old, JetNozzle nozzle) where T : Component
        {
            var go = UnityEngine.Object.Instantiate(from.gameObject, nozzle.transform, false);
            go.name = from.name + " OpenPlane";
            var turn = nozzle.thrustTransform.rotation * Quaternion.Inverse(old.thrustTransform.rotation);
            go.transform.SetPositionAndRotation(nozzle.thrustTransform.position + turn * (from.transform.position - old.thrustTransform.position), turn * from.transform.rotation);
            Vector3 want = from.transform.lossyScale, have = nozzle.transform.lossyScale;
            go.transform.localScale = new Vector3(want.x / Mathf.Max(1e-4f, have.x), want.y / Mathf.Max(1e-4f, have.y), want.z / Mathf.Max(1e-4f, have.z));
            return go.GetComponent<T>();
        }

        private static AudioSource Sound(AudioSource from, Transform on)
        {
            var go = new GameObject("OpenPlane jet sound"); go.transform.SetParent(on, false);
            var s = go.AddComponent<AudioSource>();
            s.clip = from.clip; s.outputAudioMixerGroup = from.outputAudioMixerGroup; s.loop = from.loop; s.playOnAwake = from.playOnAwake; s.volume = from.volume; s.pitch = from.pitch; s.priority = from.priority;
            s.spatialBlend = from.spatialBlend; s.dopplerLevel = from.dopplerLevel; s.spread = from.spread; s.minDistance = from.minDistance; s.maxDistance = from.maxDistance; s.rolloffMode = from.rolloffMode;
            if (from.rolloffMode == AudioRolloffMode.Custom) s.SetCustomCurve(AudioSourceCurveType.CustomRolloff, from.GetCustomCurve(AudioSourceCurveType.CustomRolloff));
            s.bypassEffects = from.bypassEffects; s.bypassListenerEffects = from.bypassListenerEffects; s.bypassReverbZones = from.bypassReverbZones; s.reverbZoneMix = from.reverbZoneMix;
            s.enabled = from.enabled;
            return s;
        }

        /// <summary>Every value the stock one was set up with; what hangs on other objects is set again by the caller.</summary>
        private static void Copy<T>(T from, T to) where T : class
        {
            foreach (var f in typeof(T).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                if (!f.IsInitOnly && !typeof(Delegate).IsAssignableFrom(f.FieldType)) f.SetValue(to, f.GetValue(from));
        }
    }
}
