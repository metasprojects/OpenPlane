using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace OpenPlane.Mod
{
    /// <summary>
    /// Finding things on a plane that is flying. In full physics (always, for the plane a player flies) the game takes every part
    /// off the plane's root and moves it on its own joints, so a search below the root misses whatever sits on a part: the stock
    /// cockpit with its tactical screen, the jets. Until 0.2.2 that left design radar screens blank, the threat page on CLEAR and
    /// a jet's RPM dial at 0 for the player.
    /// </summary>
    internal static class LivePlane
    {
        /// <summary>The plane this object belongs to, also when it sits on a part that is flying on its own joints.</summary>
        internal static Aircraft? Of(Component c)
        {
            var a = c.GetComponentInParent<Aircraft>(true);
            if (a != null) return a;
            var part = c.GetComponentInParent<UnitPart>(true);
            return part != null ? part.parentUnit as Aircraft : null;
        }

        /// <summary>Every component of a kind on the plane's root and all of its parts.</summary>
        internal static T[] All<T>(Aircraft a) where T : Component
        {
            var places = new List<Transform> { a.transform };
            if (a.partLookup != null) foreach (var part in a.partLookup) if (part != null) places.Add(part.transform);
            return places.Distinct().SelectMany(t => t.GetComponentsInChildren<T>(true)).Distinct().ToArray();
        }

        /// <summary>The stock cockpit (it owns the tactical screen), looked for on the cockpit part first.</summary>
        internal static Cockpit? CockpitOf(Aircraft a)
        {
            var c = a.cockpit != null ? a.cockpit.GetComponentInChildren<Cockpit>(true) : null;
            return c != null ? c : All<Cockpit>(a).FirstOrDefault();
        }

        /// <summary>The missiles the plane's own warning system knows about (empty when there are none).</summary>
        internal static IReadOnlyList<Missile> KnownMissiles(Aircraft a)
        {
            var w = a.GetMissileWarningSystem();
            return w != null && w.knownMissiles != null ? w.knownMissiles : (IReadOnlyList<Missile>)Array.Empty<Missile>();
        }
    }

    /// <summary>
    /// Developer check: how far the design's panel moves against the pilot's eye while the plane flies in full physics, and how
    /// far it would move if it still hung on the plane's root (0.2.2 and before), in millimetres and degrees.
    /// </summary>
    internal sealed class CockpitSteadiness : MonoBehaviour
    {
        private Aircraft? _aircraft;
        private Transform? _panel;
        private Vector3 _panel0, _root0, _panelLast, _rootLast;
        private Quaternion _panelTurn0, _rootTurn0;
        private bool _ready;
        private int _frames;
        private float _panelFar, _rootFar, _panelStep, _rootStep, _panelTurn, _rootTurn;

        internal static CockpitSteadiness? On(Aircraft a)
        {
            if (a == null || a.cockpitViewPoint == null) return null;
            var s = a.gameObject.GetComponent<CockpitSteadiness>() ?? a.gameObject.AddComponent<CockpitSteadiness>();
            s._aircraft = a;
            return s;
        }

        private void LateUpdate()
        {
            var a = _aircraft;
            if (a == null || a.cockpitViewPoint == null || a.cockpit == null || a.simplePhysics || a.cockpit.IsDetached()) { _ready = false; return; }
            if (_panel == null) _panel = LivePlane.All<Transform>(a).FirstOrDefault(t => t.name == PlaneBuilder.CabinName);
            if (_panel == null) { enabled = false; return; }
            // A point on the panel, 0.7 m ahead of the eye, as each of the two carries it along.
            var eye = a.cockpitViewPoint;
            if (!_ready)
            {
                var at = eye.position + a.cockpit.transform.forward * 0.7f;
                _panel0 = _panel.InverseTransformPoint(at); _root0 = a.transform.InverseTransformPoint(at);
                _panelTurn0 = Quaternion.Inverse(a.cockpit.transform.rotation) * _panel.rotation;
                _rootTurn0 = Quaternion.Inverse(a.cockpit.transform.rotation) * a.transform.rotation;
                _panelLast = _rootLast = a.cockpit.transform.InverseTransformPoint(at);
                _ready = true;
                return;
            }
            var part = a.cockpit.transform;
            var start = part.InverseTransformPoint(_panel.TransformPoint(_panel0));
            var root = part.InverseTransformPoint(a.transform.TransformPoint(_root0));
            var rest = part.InverseTransformPoint(eye.position + part.forward * 0.7f);
            _panelFar = Mathf.Max(_panelFar, (start - rest).magnitude); _rootFar = Mathf.Max(_rootFar, (root - rest).magnitude);
            _panelStep = Mathf.Max(_panelStep, (start - _panelLast).magnitude); _rootStep = Mathf.Max(_rootStep, (root - _rootLast).magnitude);
            _panelTurn = Mathf.Max(_panelTurn, Quaternion.Angle(_panelTurn0, Quaternion.Inverse(part.rotation) * _panel.rotation));
            _rootTurn = Mathf.Max(_rootTurn, Quaternion.Angle(_rootTurn0, Quaternion.Inverse(part.rotation) * a.transform.rotation));
            _panelLast = start; _rootLast = root;
            _frames++;
        }

        internal int Frames => _frames;

        internal string Report()
            => _frames == 0 ? "cockpit steadiness: never in full physics"
             : $"cockpit steadiness over {_frames} frames: the panel moves {_panelFar * 1000:0.00} mm / {_panelTurn:0.000} deg against the eye (up to {_panelStep * 1000:0.00} mm in one frame); "
             + $"on the plane's root it would be {_rootFar * 1000:0.00} mm / {_rootTurn:0.000} deg ({_rootStep * 1000:0.00} mm in one frame)";
    }
}
