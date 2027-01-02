using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using UnityEngine;

namespace OpenPlane.Mod
{
    internal static partial class PlaneBuilder
    {
        /// <summary>The pilot figures sitting in the design's own cockpit: they show from outside, so the stock pieces' pass leaves them.</summary>
        private static readonly HashSet<Renderer> _seated = new HashSet<Renderer>();

        /// <summary>The pilot figures that move on their own (one hanging on another goes with it).</summary>
        private static List<Transform> PilotRoots(Aircraft aircraft)
        {
            var pilots = (aircraft.pilots ?? new Pilot[0]).Where(p => p != null).ToList();
            return pilots.Where(p => !pilots.Any(o => o != p && p.transform.IsChildOf(o.transform))).Select(p => p.transform).ToList();
        }

        /// <summary>
        /// Sits the stock plane's pilots in the design's cockpit, the first one's eyes where the design's eye is. They are hit, leave
        /// by ejection seat and climb out from there, and in an open cockpit they show from outside. The second one of a stock two-seater
        /// shows only where the design's canopy has room for a second head.
        /// </summary>
        private static void SeatPilots(Aircraft aircraft, AircraftDesign design, Vector3 eye, System.Func<Vector3, bool> underGlass, List<string> notes)
        {
            _seated.Clear();
            var pilots = (aircraft.pilots ?? new Pilot[0]).Where(p => p != null).ToList();
            var head = aircraft.cockpitViewPoint;   // still the stock one here: a bone of the first pilot's head, or a point by it
            if (pilots.Count == 0 || head == null) return;
            var by = eye - head.position;
            // A second pilot stays as far behind the first as in the stock plane.
            foreach (var t in PilotRoots(aircraft)) t.position += by;
            // ... unless the design has a seat of its own for them.
            if (design.Cockpit?.RearEye() is { } rear && pilots.Count > 1 && !pilots[1].transform.IsChildOf(pilots[0].transform))
            {
                var front = design.Cockpit.EyeOrDefault(); var plane = aircraft.transform;
                var seat = eye + plane.right * (float)(rear[0] - front[0]) + plane.up * (float)(rear[1] - front[1]) + plane.forward * (float)(rear[2] - front[2]);
                var head2 = pilots[1].GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "head");
                if (head2 != null) pilots[1].transform.position += seat - head2.position;
            }
            foreach (var p in pilots)
            {
                if (p.escapePoint != null && !p.escapePoint.IsChildOf(p.transform)) p.escapePoint.position += by;
            }
            bool shown = design.Cockpit?.Open == true && pilots[0].category == Pilot.Category.Living;
            if (shown)
            {
                foreach (var r in pilots[0].GetComponentsInChildren<Renderer>(true))
                    if (r is SkinnedMeshRenderer) _seated.Add(r);
                aircraft.exteriorRenderers = (aircraft.exteriorRenderers ?? new Renderer[0]).Concat(_seated).Distinct().ToArray();
            }
            int unseen = 0;
            foreach (var p in pilots.Skip(1))
            {
                // (The head's top: a hand above the bone it turns on.)
                var bone = p.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "head");
                if (underGlass((bone != null ? bone.position : p.transform.position + aircraft.transform.up) + aircraft.transform.up * 0.2f)) continue;
                unseen++;
                foreach (var r in p.GetComponentsInChildren<Renderer>(true))
                {
                    if (r.GetComponentInParent<Pilot>(true) != p) continue;
                    if (r is SkinnedMeshRenderer s) s.sharedMesh = Empty; else if (r.GetComponent<MeshFilter>() is MeshFilter f && f != null) f.sharedMesh = Empty;
                }
            }
            notes.Add($"pilot moved {by.magnitude:0.00} m to the design's seat{(shown ? $", drawn from outside ({_seated.Count} pieces)" : "")}{(pilots.Count > 1 ? $", {pilots.Count} pilots{(unseen > 0 ? $", {unseen} not drawn (no room under the canopy)" : "")}" : "")}");
        }
    }

    /// <summary>
    /// The pilot figure sits as the plane file has it until the game animates it; then its head ends up somewhere else, and the camera looked at
    /// the pilot's own air hose. Once it moves, the figure is set right so its head is where the eye is. Sits on the eye.
    /// </summary>
    internal sealed class PilotSeater : MonoBehaviour
    {
        [SerializeField] internal Transform? Head;
        [SerializeField] internal List<Transform> Pilots = new List<Transform>();
        private float _since;

        private void LateUpdate()
        {
            _since += Time.deltaTime;
            if (_since < 0.6f) return;
            enabled = false;
            if (Head == null) return;
            var by = transform.position - Head.position;
            StockPieces.Once(LivePlane.Of(this), "seat", $"the pilot's head was {by.magnitude:0.00} m from the eye ({Vector3.Dot(by, transform.right):0.00} right, {Vector3.Dot(by, transform.up):0.00} up, {Vector3.Dot(by, transform.forward):0.00} ahead of it){Bones()}");
            if (by.magnitude < 0.02f || by.magnitude > 1f) return;
            foreach (var p in Pilots) if (p != null) p.position += by;
        }

        /// <summary>Where each pilot figure's own head bone is from the eye: the stock planes' view points aren't all on it.</summary>
        private string Bones()
        {
            var said = $"; view point {Head!.parent?.name}/{Head.name}";
            foreach (var p in Pilots)
            {
                var bone = p == null ? null : p.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "head");
                if (bone == null) continue;
                var at = bone.position - transform.position;
                said += $"; {p!.name}'s head bone {Vector3.Dot(at, transform.right):+0.00;-0.00} right, {Vector3.Dot(at, transform.up):+0.00;-0.00} up, {Vector3.Dot(at, transform.forward):+0.00;-0.00} ahead";
            }
            return said;
        }
    }

    /// <summary>A canopy of the design's own that flies off when the pilot ejects, as the stock one does.</summary>
    internal sealed class CanopyBlower : MonoBehaviour
    {
        private Aircraft? _plane;

        private void Start()
        {
            _plane = LivePlane.Of(this);
            if (_plane != null) _plane.onEject += Blow;
        }

        private void OnDestroy() { if (_plane != null) _plane.onEject -= Blow; }

        private void Blow()
        {
            if (_plane == null) return;
            var plane = _plane; _plane.onEject -= Blow; _plane = null;
            var mover = GetComponent<PartMover>();
            if (mover != null) Destroy(mover);
            var part = GetComponentInParent<UnitPart>(true);
            var from = part != null && part.rb != null ? part.rb : plane.rb;
            var drawn = GetComponentsInChildren<Renderer>(true);
            var middle = transform.position;
            if (drawn.Length > 0) { var box = drawn[0].bounds; foreach (var r in drawn) box.Encapsulate(r.bounds); middle = box.center; }
            var speed = from != null ? from.GetPointVelocity(middle) : Vector3.zero;
            transform.SetParent(null, true);
            var rb = gameObject.AddComponent<Rigidbody>();
            rb.mass = 40f; rb.centerOfMass = transform.InverseTransformPoint(middle);
            rb.linearDamping = 0.35f; rb.angularDamping = 0.2f; rb.interpolation = RigidbodyInterpolation.Interpolate;
            // Up and back over the tail, its front rising first.
            var t = plane.transform;
            rb.linearVelocity = speed + t.up * 16f - t.forward * 4f;
            rb.angularVelocity = -t.right * 5f;
            Destroy(gameObject, 10f);
        }
    }
}
