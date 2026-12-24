using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using UnityEngine;

namespace OpenPlane.Mod
{
    /// <summary>
    /// Planes whose propellers tilt up to hover. They are built on the game's own tilt-wing and keep its tilting parts, hover control and
    /// four (unseen) propellers, which get the thrust of the design's. What the design draws tilting turns with the nearest of them.
    /// </summary>
    internal static class PlaneTilt
    {
        /// <summary>The stock plane's angle with its propellers straight up and pointing forward.</summary>
        internal const float ForwardDeg = 90f;

        /// <summary>
        /// The stock tilt-wing's prefab stands with its wings up. Every step of the build measures a plane in flight, so they are turned forward
        /// first; <see cref="Pose.Restore"/> puts them back as they were. Null for any other stock plane.
        /// </summary>
        internal static Pose? Forward(GameObject prefab, List<string> notes)
        {
            var tilt = prefab.GetComponentInChildren<TiltWingController>(true);
            if (tilt == null || tilt.rotatingJoints == null) return null;
            var pose = new Pose();
            var root = prefab.transform;
            foreach (var r in tilt.rotatingJoints)
            {
                if (r == null || r.part == null || r.anchor == null) continue;
                var t = r.part.transform;
                var prop = t.GetComponentInChildren<ConstantSpeedProp>(true);
                var axis = r.anchor.forward; var at = r.anchor.position;
                var now = Vector3.ProjectOnPlane(prop != null ? prop.transform.forward : root.up, axis);
                float deg = Vector3.SignedAngle(now, Vector3.ProjectOnPlane(root.forward, axis), axis);
                pose.Was.Add((t, t.localPosition, t.localRotation));
                t.RotateAround(at, axis, deg);
                notes.Add($"{t.name} turned {deg:0} degrees forward to measure");
            }
            return pose;
        }

        internal sealed class Pose
        {
            internal readonly List<(Transform t, Vector3 at, Quaternion turn)> Was = new List<(Transform, Vector3, Quaternion)>();
            internal void Restore()
            {
                foreach (var (t, at, turn) in Was) if (t != null) { t.localPosition = at; t.localRotation = turn; }
            }
            /// <summary>Whether a part turns with the tilting wings.</summary>
            internal bool Holds(Transform part) => Was.Any(w => part.IsChildOf(w.t));
        }

        /// <summary>The stock pieces on the tilting parts (nacelles, exhausts, links) go: they would swing out of the design when it hovers.</summary>
        internal static void HidePieces(Pose pose, HashSet<Renderer> ours, Mesh empty, List<string> notes)
        {
            int n = 0;
            foreach (var (t, _, _) in pose.Was)
                foreach (var r in t.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (ours.Contains(r) || r.GetComponentInParent<ConstantSpeedProp>(true) != null) continue;
                    var mf = r.GetComponent<MeshFilter>();
                    if (mf != null && mf.sharedMesh != null && mf.sharedMesh != empty) { mf.sharedMesh = empty; n++; }
                }
            notes.Add($"{n} stock pieces on the tilting wings hidden");
        }

        internal static void Fit(GameObject prefab, AircraftDefinition def, AircraftDefinition donor, AircraftDesign design, FlightReport flight, List<string> notes, Action<string> change, Action<string> warn)
        {
            bool want = TiltRotors.Any(design);
            var tilt = prefab.GetComponentInChildren<TiltWingController>(true);
            if (tilt == null)
            {
                if (want) warn("Its propellers stay pointed forward: tilting them needs the game's tilt-wing underneath. Set the stock plane it's built on to automatic in the builder.");
                return;
            }
            // Its own propellers are drawn where the design has them; the unseen stock ones never hit anything.
            var props = prefab.GetComponentsInChildren<ConstantSpeedProp>(true);
            foreach (var p in props) p.propStrikeDetector = null;

            double lift = flight.HoverLiftKg, spare = lift - flight.EmptyMassKg;
            var ps = def.aircraftParameters;
            if (ps != null && ps != donor.aircraftParameters && ps.verticalLanding && lift < flight.EmptyMassKg + 0.3 * flight.FuelMassKg)
            {
                ps.verticalLanding = false;
                notes.Add("AI lands it on a runway (too heavy to hover)");
            }
            if (!want) return;
            // The stock plane's wings come forward between 30 and 130 m/s, made for its own speed: a slower design's do so sooner.
            float top = (float)(flight.Performance?.TopSpeedMs ?? 0), stockTop = donor.aircraftParameters != null ? donor.aircraftParameters.maxSpeed : 0f;
            if (top > 0 && stockTop > 0 && tilt.tiltAtSpeed != null && tilt.tiltAtSpeed.length > 1)
            {
                float k = Mathf.Clamp(top / stockTop, 0.5f, 1.2f);
                tilt.tiltAtSpeed = new AnimationCurve(tilt.tiltAtSpeed.keys.Select(q => new Keyframe(q.time * k, q.value, q.inTangent / k, q.outTangent / k, q.inWeight, q.outWeight) { weightedMode = q.weightedMode }).ToArray());
                notes.Add($"wings forward by {tilt.tiltAtSpeed.keys.Last().time:0} m/s (top speed {top:0}, stock {stockTop:0})");
            }
            change(spare > 0
                ? $"Its propellers tilt up to hover and forward to fly, as on the {(string.IsNullOrEmpty(donor.unitName) ? donor.jsonKey : donor.unitName)}. It hovers with up to {spare:#,0} kg of fuel and weapons."
                : $"Its propellers tilt up for short take-offs, but lift only {lift:#,0} kg: it is too heavy to hover.");
            notes.Add($"tilting: {tilt.rotatingJoints?.Length ?? 0} stock wings, {props.Length} stock propellers, hover lift {lift:0} kg");
        }
    }

    /// <summary>
    /// A tilt-wing placed in the air at speed (a mission's air start, an AI flight) starts with its wings straight up, as it stands on the
    /// ground, and tumbled before they came forward at 20 degrees a second. Far away planes' wings are simply set forward.
    /// </summary>
    [HarmonyLib.HarmonyPatch(typeof(TiltWingController), "FixedUpdate")]
    internal static class TiltStartPatch
    {
        private sealed class Count { public int Calls; }
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TiltWingController, Count> Seen = new System.Runtime.CompilerServices.ConditionalWeakTable<TiltWingController, Count>();

        private static void Postfix(TiltWingController __instance)
        {
            // Its first few steps only (the first hangs each wing on its hinge; a turn before that would leave the wing behind).
            var seen = Seen.GetOrCreateValue(__instance);
            if (seen.Calls >= 25) return;
            try
            {
                var a = __instance.aircraft;
                if (a == null || !a.networked) return;
                seen.Calls++;
                if (!(a.definition is AircraftDefinition def) || Registry.Find(def) == null) { seen.Calls = 25; return; }
                var wings = __instance.rotatingJoints;
                float speed = Vector3.Dot(a.rb.linearVelocity, a.transform.forward);
                if (wings == null || __instance.tiltAtSpeed == null || __instance.tiltAtSpeed.Evaluate(speed) < 0.4f || wings.Any(w => w?.part == null || !w.part.simplePhysics)) return;
                seen.Calls = 25;
                __instance.tiltCorrectionPosition = 1f;
                a.GetInputs().customAxis1 = 1f;
                foreach (var w in wings) w.currentAngle = w.maxAngle;
                StockPieces.Once(a, "tilt", $"starts at {speed:0} m/s with its wings forward");
            }
            catch (Exception e) { seen.Calls = 25; Plugin.Log.LogWarning("tilt start skipped: " + e.Message); }
        }
    }

    /// <summary>A drawn piece (propeller, nacelle, wing) that tilts up with the nearest tilting wing of the stock plane.</summary>
    internal sealed class TiltFollower : MonoBehaviour
    {
        /// <summary>Where it is on the plane (x right, z forward), to find its wing.</summary>
        public Vector3 Place;
        private Aircraft? _plane;
        private TiltWingController? _tilt;
        private int _wing = -1;
        private Quaternion _rest;

        internal static void Add(Transform pivot, Vector3 place) { pivot.gameObject.AddComponent<TiltFollower>().Place = place; }

        private void Start() { _plane = LivePlane.Of(this); _rest = transform.localRotation; }

        private void LateUpdate()
        {
            if (_plane == null) return;
            if (_tilt == null)
            {
                _tilt = LivePlane.All<TiltWingController>(_plane).FirstOrDefault();
                if (_tilt == null || _tilt.rotatingJoints == null) { enabled = false; return; }
                // The hinges stay put on the plane while its wings turn.
                float best = float.MaxValue;
                for (int i = 0; i < _tilt.rotatingJoints.Length; i++)
                {
                    var hinge = _tilt.rotatingJoints[i]?.anchor;
                    if (hinge == null) continue;
                    var p = _plane.transform.InverseTransformPoint(hinge.position);
                    float far = Mathf.Abs(p.z - Place.z) + (Mathf.Abs(Place.x) > 0.3f && Mathf.Sign(p.x) != Mathf.Sign(Place.x) ? 1000f : 0f);
                    if (far < best) { best = far; _wing = i; }
                }
            }
            if (_wing < 0) return;
            // Nose up: a turn towards minus x.
            float up = PlaneTilt.ForwardDeg - _tilt.rotatingJoints[_wing].GetAngle();
            transform.localRotation = Quaternion.AngleAxis(-up, Vector3.right) * _rest;
        }
    }
}
