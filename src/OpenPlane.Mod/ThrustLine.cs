using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using UnityEngine;

namespace OpenPlane.Mod
{
    /// <summary>
    /// Jets that push well above or below the plane's balance point pitch it all the time. A real plane's trim holds that; in the game
    /// a small tail near its take-off speed can't (a gunship with its jets half a metre low pitched up out of its climb, a jump jet with
    /// its nozzles half a metre high dived as soon as they swung back). Where the push would take more than
    /// <see cref="GameEstimates.ThrustShare"/> of what the pitch controls can hold, <see cref="ThrustTrim"/> takes out the rest.
    /// </summary>
    internal static class ThrustLine
    {
        /// <param name="controlM3">The pitch controls' area times their distance from the balance point.</param>
        /// <param name="travelDeg">How far they turn.</param>
        internal static void Fit(GameObject prefab, FlightReport flight, Vector3 cg, double controlM3, double travelDeg, List<string> notes, Action<string> change)
        {
            // A tilt-wing's thrust turns with its wings, and its hover control works with it.
            if (prefab.GetComponentInChildren<TiltWingController>(true) != null) return;
            var root = prefab.transform;
            var pushes = new List<(JetNozzle nozzle, float thrust)>();
            void Add(IEnumerable<JetNozzle>? nozzles, float thrust)
            {
                var own = (nozzles ?? Enumerable.Empty<JetNozzle>()).Where(n => n != null && n.thrustTransform != null && n.thrustProportion > 0 && pushes.All(p => p.nozzle != n)).ToList();
                float sum = own.Sum(n => n.thrustProportion);
                if (sum > 0 && thrust > 0) foreach (var n in own) pushes.Add((n, thrust * n.thrustProportion / sum));
            }
            foreach (var d in prefab.GetComponentsInChildren<DuctedThrustSystem>(true)) Add(d.nozzles, d.thrustAtAirspeed != null ? d.thrustAtAirspeed.Evaluate(0) : 0);
            foreach (var j in prefab.GetComponentsInChildren<Turbojet>(true)) Add(j.nozzles, j.maxThrust);
            foreach (var f in prefab.GetComponentsInChildren<Turbofan>(true)) Add(f.nozzles, f.staticThrust);
            float total = pushes.Sum(p => p.thrust);
            if (pushes.Count == 0 || !(total > 0)) return;

            // How far above the balance point the thrust passes (each nozzle may point a little up or down).
            float above = 0;
            foreach (var (n, thrust) in pushes)
            {
                var at = root.InverseTransformPoint(n.thrustTransform.position) - cg;
                var way = root.InverseTransformDirection(n.thrustTransform.forward);
                above += (at.y * way.z - at.z * way.y) * thrust / total;
            }
            float most = (float)GameEstimates.ThrustArmM(total, controlM3, travelDeg, flight.StallSpeedMs);
            float shift = Mathf.Clamp(above, -most, most) - above;
            string where = $"thrust {total / 1000:0} kN passes {above:+0.00;-0.00} m from the balance point, its pitch controls hold {most:0.00} m";
            if (float.IsNaN(shift) || Mathf.Abs(shift) < 0.02f) { notes.Add(where); return; }
            var trim = prefab.GetComponent<ThrustTrim>() ?? prefab.AddComponent<ThrustTrim>();
            trim.Nozzles = pushes.Select(p => p.nozzle).ToList();
            trim.Up = shift;
            notes.Add($"{where}: {Mathf.Abs(shift):0.00} m trimmed out");
            if (Mathf.Abs(shift) >= 0.1f)
                change($"Its engines push {Mathf.Abs(above):0.0} m {(above > 0 ? "above" : "below")} its balance point, more than its tail can hold at low speed, so the game trims most of that out. A bigger tail, or engines nearer the middle, makes this unnecessary.");
        }
    }

    /// <summary>Makes the jets push as if they sat <see cref="Up"/> higher on the plane, by the pitching that takes. Hovering, their push points
    /// up and this does nothing.</summary>
    internal sealed class ThrustTrim : MonoBehaviour
    {
        // Serialized, so the plane's copies (spawned from the prefab) keep their own.
        [SerializeField] internal List<JetNozzle> Nozzles = new List<JetNozzle>();
        [SerializeField] internal float Up;
        private Aircraft? _plane;
        private UnitPart? _body;

        private void Start()
        {
            _plane = GetComponent<Aircraft>();
            if (_plane != null && _plane.partLookup != null) _body = _plane.partLookup.Where(p => p != null).OrderByDescending(p => p.mass).FirstOrDefault();
        }

        private void FixedUpdate()
        {
            if (_plane == null || !_plane.LocalSim) return;
            var rb = _body != null && !_body.IsDetached() && _body.rb != null ? _body.rb : _plane.rb;
            if (rb == null || rb.isKinematic) return;
            var push = Vector3.zero;
            foreach (var n in Nozzles)
                if (n != null && n.part != null && n.thrustTransform != null && !n.part.IsDetached()) push += n.thrustTransform.forward * n.totalThrust;
            if (push.sqrMagnitude > 1f) rb.AddTorque(Vector3.Cross(transform.up * Up, push));
        }
    }

    /// <summary>Makes up what the game's propeller loses with speed beside the design's (see <see cref="OpenPlane.Core.Physics.PropBlades.Shares"/>).</summary>
    internal sealed class PropPull : MonoBehaviour
    {
        [SerializeField] internal List<ConstantSpeedProp> Props = new List<ConstantSpeedProp>();
        [SerializeField] internal float[] Shares = new float[0];
        private Aircraft? _plane;

        /// <summary>What it adds just now (N).</summary>
        internal float MoreN { get; private set; }

        private void Start() => _plane = GetComponent<Aircraft>();

        private void FixedUpdate()
        {
            MoreN = 0f;
            if (_plane == null || Shares.Length < 2) return;
            foreach (var p in Props)
            {
                if (p == null || p.unitPart == null || p.unitPart.IsDetached() || p.unitPart.rb == null) continue;
                float pulls = p.GetThrust(), at = Mathf.Clamp(Vector3.Dot(p.unitPart.rb.linearVelocity, p.transform.forward) / (float)OpenPlane.Core.Physics.PropBlades.ShareStepMs, 0f, Shares.Length - 1.001f);
                if (!(pulls > 0f)) continue;        // (windmilling, or braking backwards)
                int i = (int)at;
                float more = pulls * (Mathf.Lerp(Shares[i], Shares[i + 1], at - i) - 1f);
                MoreN += more;
                if (!_plane.LocalSim || p.unitPart.rb.isKinematic) continue;
                // At the same place as the game puts the propeller's own pull.
                if (_plane.simplePhysics) p.unitPart.rb.AddForceAtPosition(p.transform.forward * more, p.unitPart.xform.position);
                else p.unitPart.rb.AddForce(p.transform.forward * more);
            }
        }
    }

    /// <summary>Takes a part of the propellers' twist off the plane, as a wing set a little crooked against it does.</summary>
    internal sealed class TwistTrim : MonoBehaviour
    {
        // Serialized, so the plane's copies (spawned from the prefab) keep their own.
        [SerializeField] internal List<ConstantSpeedProp> Props = new List<ConstantSpeedProp>();
        [SerializeField] internal float Out;
        private Aircraft? _plane;

        private void Start() => _plane = GetComponent<Aircraft>();

        private void FixedUpdate()
        {
            if (_plane == null || !_plane.LocalSim) return;
            foreach (var p in Props)
            {
                if (p == null || p.unitPart == null || p.unitPart.IsDetached() || p.unitPart.rb == null || p.unitPart.rb.isKinematic) continue;
                var way = p.transform.forward;
                p.unitPart.rb.AddTorque(-Out * Vector3.Dot(p.forceAndTorque.torque, way) * way);
            }
        }
    }
}
