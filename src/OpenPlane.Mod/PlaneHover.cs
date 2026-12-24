using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using UnityEngine;

namespace OpenPlane.Mod
{
    /// <summary>
    /// Jump jets: a design whose engines hover is built on the game's own jump jet and keeps its hover control (automatic nozzle modes,
    /// the nozzle lever, auto-hover). Its nozzles move to the design's, and share the thrust so the plane hangs level at its own balance point.
    /// </summary>
    internal static class PlaneHover
    {
        /// <summary>The drawn nozzles of the last skin (by index in <see cref="AircraftDesign.HoverNozzles"/>).</summary>
        internal static readonly Dictionary<int, Transform> Drawn = new Dictionary<int, Transform>();

        internal static void Fit(GameObject prefab, AircraftDefinition def, AircraftDefinition donor, AircraftDesign design, FlightReport flight, Func<double[], Vector3> toRoot, Vector3 cg,
                                 List<string> notes, Action<string> change, Action<string> warn)
        {
            var ours = design.HoverNozzles;
            bool want = ours != null && ours.Count > 2;
            var sys = prefab.GetComponentInChildren<DuctedThrustSystem>(true);
            if (sys == null)
            {
                if (want) warn("Its nozzles stay pointed back: hovering needs the game's jump jet underneath. Set the stock plane it's built on to automatic in the builder.");
                return;
            }
            var root = prefab.transform;

            // This system pushes with a thrust of its own (by airspeed), not the engine's: it becomes the design's.
            double dry = design.Engines.Where(EngineExits.IsJet).Sum(e => e.MaxThrustN);
            float was = sys.thrustAtAirspeed != null ? sys.thrustAtAirspeed.Evaluate(0) : 0;
            if (dry > 0 && was > 0)
            {
                float f = (float)(dry / was);
                var keys = sys.thrustAtAirspeed!.keys;
                for (int i = 0; i < keys.Length; i++) { keys[i].value *= f; keys[i].inTangent *= f; keys[i].outTangent *= f; }
                sys.thrustAtAirspeed = new AnimationCurve(keys) { preWrapMode = sys.thrustAtAirspeed.preWrapMode, postWrapMode = sys.thrustAtAirspeed.postWrapMode };
                notes.Add($"hover system thrust {was / 1000:0} -> {dry / 1000:0} kN");
            }
            // Slow in the air it steers with small puffer jets at its tips, nose and tail: as strong for its weight as the stock plane's.
            float heavier = donor.mass > 0 && def.mass > 0 ? Mathf.Clamp(def.mass / donor.mass, 0.1f, 10f) : 1f;
            foreach (var rcs in prefab.GetComponentsInChildren<ReactionControlSystem>(true))
            {
                if (rcs == null || rcs.thrusters == null) continue;
                foreach (var t in rcs.thrusters) if (t != null) { t.thrustMin *= heavier; t.thrustMax *= heavier; }
                notes.Add($"puffer jets x{heavier:0.00} ({rcs.thrusters.Length})");
            }
            // AI pilots land it straight down only when it can hover with some fuel left.
            var ps = def.aircraftParameters;
            if (ps != null && ps != donor.aircraftParameters && ps.verticalLanding && dry / 9.81 < 1.1 * (flight.EmptyMassKg + 0.3 * flight.FuelMassKg))
            {
                ps.verticalLanding = false;
                notes.Add("AI lands it on a runway (too heavy to hover)");
            }
            if (!want) return;

            var nozzles = (sys.nozzles ?? new JetNozzle[0]).Where(n => n != null && n.thrustTransform != null)
                .Select(n => (nozzle: n, at: root.InverseTransformPoint(n.thrustTransform.position))).ToList();
            var front = nozzles.Where(n => n.nozzle.pitchThrust < 0).ToList();
            var rear = nozzles.Except(front).ToList();
            var frontAt = ours!.Where(n => n.Front).Select(n => toRoot(n.Position)).ToList();
            var rearDefs = ours!.Where(n => !n.Front).ToList();
            var rearAt = Vector3.zero; float sum = 0;
            foreach (var r in rearDefs) { rearAt += toRoot(r.Position) * (float)r.Share; sum += (float)r.Share; }
            if (front.Count < 2 || rear.Count == 0 || frontAt.Count < 2 || !(sum > 0)) { notes.Add($"hover: nozzles not matched ({front.Count} front, {rear.Count} rear)"); return; }
            rearAt /= sum;
            float ahead = frontAt.Average(p => p.z) - cg.z, behind = cg.z - rearAt.z;
            if (ahead < 0.3f || behind < 0.3f)
            {
                warn("Its nozzles aren't on both sides of its balance point, so it may not hover level. Move the engine back or the weight forward.");
                return;
            }

            float frontShare = behind / (ahead + behind);
            var said = new List<string>();
            foreach (var (nozzle, at) in front)
            {
                var to = frontAt.OrderBy(p => Mathf.Sign(p.x) == Mathf.Sign(at.x) ? 0 : 1).First();
                Move(sys, nozzle, root, to);
                Share(nozzle, frontShare / front.Count);
                said.Add($"{nozzle.name} {at:0.0} -> {to:0.0}");
            }
            foreach (var (nozzle, at) in rear)
            {
                Move(sys, nozzle, root, rearAt);
                Share(nozzle, (1 - frontShare) / rear.Count);
                said.Add($"{nozzle.name} {at:0.0} -> {rearAt:0.0}");
            }

            // The balance point moves with fuel and weapons: the shares follow it in the air.
            var trim = prefab.AddComponent<HoverTrim>();
            trim.Front = front.Select(n => n.nozzle).ToArray(); trim.Rear = rear.Select(n => n.nozzle).ToArray();

            // Slower than this the game never points the nozzles all the way back: a faster or slower wing moves it.
            float stall = donor.aircraftInfo != null ? donor.aircraftInfo.stallSpeed : 0;
            if (stall > 0 && flight.StallSpeedMs > 0) sys.minSpeedForForward *= Mathf.Clamp((float)flight.StallSpeedMs * 3.6f / stall, 0.6f, 2f);

            if (Drawn.Count > 0)
            {
                var follow = prefab.AddComponent<HoverNozzleFollower>();
                follow.System = sys; follow.Nozzles = Drawn.OrderBy(k => k.Key).Select(k => k.Value).Where(t => t != null).ToList();
            }
            double lift = dry / 9.81, spare = lift / HoverJets.LiftMargin - flight.EmptyMassKg;
            change(spare > 0
                ? $"It hovers: its nozzles lift {lift:#,0} kg, enough for the plane with up to {spare:#,0} kg of fuel and weapons."
                : $"Its nozzles swing down for short take-offs, but lift only {lift:#,0} kg: it is too heavy to hover.");
            notes.Add($"hover: {string.Join(", ", said)}; {frontShare:P0} of the thrust in front, balance point z {cg.z:0.00}, forward from {sys.minSpeedForForward:0} m/s");
        }

        /// <summary>The nozzle's thrust, frame and haze go to a point (in the plane's frame), turning about it.</summary>
        private static void Move(DuctedThrustSystem sys, JetNozzle nozzle, Transform root, Vector3 to)
        {
            var thrust = nozzle.thrustTransform;
            var target = root.TransformPoint(to);
            var old = thrust.position;
            var haze = nozzle.heatHaze.system;
            var effects = new[] { haze, nozzle.glow }.Where(p => p != null).Select(p => p!.transform).ToList();
            var frame = (sys.swivelTransforms ?? new DuctedThrustSystem.SwivelTransform[0]).Select(s => s?.transform).Where(t => t != null && thrust.IsChildOf(t)).OrderBy(Depth).FirstOrDefault();
            if (frame != null && frame != thrust) frame.position = target;
            thrust.position = target;
            foreach (var t in effects)
                if (!t.IsChildOf(thrust)) t.position = frame != null && t.IsChildOf(frame) ? target : t.position + (target - old);
        }

        private static int Depth(Transform? t) { int n = 0; for (; t != null; t = t.parent) n++; return n; }

        /// <summary>The nozzle's part of the thrust; what the stick moves of it stays the same part as on the stock plane.</summary>
        private static void Share(JetNozzle n, float share)
        {
            float k = n.thrustProportion > 0 ? share / n.thrustProportion : 1f;
            n.thrustProportion = share;
            n.pitchThrust *= k;
            n.rollThrust *= k;
        }
    }

    /// <summary>
    /// Shares a jump jet's thrust between its front and rear nozzles so it pushes through the balance point the plane has right now. The
    /// stock jump jet's stores hang at its balance point; a design's may not, and 580 kg of missiles behind it pulled the nose up 55 degrees
    /// with the stick fully forward.
    /// </summary>
    internal sealed class HoverTrim : MonoBehaviour
    {
        // Serialized, so the plane's copies (spawned from the prefab) keep their own.
        [SerializeField] internal JetNozzle[] Front = new JetNozzle[0], Rear = new JetNozzle[0];
        private const float Every = 0.25f, FastestStep = 0.03f;
        /// <summary>The front nozzles' part of the thrust now.</summary>
        internal float FrontShare => Front.Sum(n => n != null ? n.thrustProportion : 0) / Mathf.Max(0.001f, Front.Concat(Rear).Sum(n => n != null ? n.thrustProportion : 0));
        private Aircraft? _plane;
        private float _next;

        private void FixedUpdate()
        {
            if (Time.time < _next) return;
            _next = Time.time + Every;
            if (_plane == null) _plane = LivePlane.Of(this);
            if (_plane == null || _plane.disabled || !_plane.LocalSim) return;
            // (A nozzle that was shot off has no share any more; then the plane flies as the game leaves it.)
            float ahead = 0, behind = 0, front = 0, rear = 0;
            var cg = Balance(_plane); var forward = _plane.transform.forward;
            foreach (var n in Front) { if (!Works(n)) return; ahead += Vector3.Dot(n.thrustTransform.position - cg, forward) / Front.Length; front += n.thrustProportion; }
            foreach (var n in Rear) { if (!Works(n)) return; behind += Vector3.Dot(cg - n.thrustTransform.position, forward) / Rear.Length; rear += n.thrustProportion; }
            if (!(ahead > 0.2f) || !(behind > 0.2f) || !(front + rear > 0)) return;
            float now = front / (front + rear), to = Mathf.MoveTowards(now, Mathf.Clamp(behind / (ahead + behind), 0.1f, 0.9f), FastestStep);
            if (Mathf.Abs(to - now) < 0.001f) return;
            foreach (var n in Front) n.thrustProportion *= to * (front + rear) / front;
            foreach (var n in Rear) n.thrustProportion *= (1 - to) * (front + rear) / rear;
        }

        /// <summary>Where the plane balances now, by its bodies in the physics: one for the whole plane far away, one for each part up close.</summary>
        private static Vector3 Balance(Aircraft plane)
        {
            float mass = 0; var sum = Vector3.zero;
            var seen = new HashSet<Rigidbody>();
            foreach (var p in plane.partLookup)
                if (p != null && p.rb != null && !p.IsDetached() && seen.Add(p.rb)) { mass += p.rb.mass; sum += p.rb.worldCenterOfMass * p.rb.mass; }
            return mass > 0 ? sum / mass : plane.transform.position;
        }

        private static bool Works(JetNozzle n) => n != null && n.thrustTransform != null && n.thrustProportion > 0;
    }

    /// <summary>Turns the drawn nozzles with the game's.</summary>
    internal sealed class HoverNozzleFollower : MonoBehaviour
    {
        // Serialized, so the plane's copies (spawned from the prefab) keep their own.
        [SerializeField] internal DuctedThrustSystem? System;
        [SerializeField] internal List<Transform> Nozzles = new List<Transform>();
        private float _shown;

        private void LateUpdate()
        {
            if (System == null || System.angle == _shown) return;
            _shown = System.angle;
            var turn = Quaternion.AngleAxis(-_shown, Vector3.right);
            foreach (var n in Nozzles) if (n != null) n.localRotation = turn;
        }
    }
}
