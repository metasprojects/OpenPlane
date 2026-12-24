using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace OpenPlane.Mod
{
    /// <summary>
    /// Turns the design's drawn bay doors with the stock plane's own (hidden) ones, which the game opens and shuts: when a store
    /// leaves the bay, and on the ground while it is loaded.
    /// </summary>
    internal sealed class BayDoorFollower : MonoBehaviour
    {
        private const float OpenDeg = 95f;
        private static readonly AccessTools.FieldRef<BayDoor, float> Open = AccessTools.FieldRefAccess<BayDoor, float>("openAmount");

        // Serialized, so the plane's copies (spawned from the prefab) keep their links to their own doors.
        [SerializeField] private List<Transform> _left = new List<Transform>();
        [SerializeField] private List<Transform> _right = new List<Transform>();
        [SerializeField] private List<BayDoor> _doors = new List<BayDoor>();
        [SerializeField] private List<int> _bay = new List<int>();
        private float[] _shown = new float[0];

        internal void Add(Transform left, Transform right, BayDoor[] doors)
        {
            int b = _left.IndexOf(left);
            if (b < 0) { b = _left.Count; _left.Add(left); _right.Add(right); }
            foreach (var d in doors ?? new BayDoor[0])
            {
                if (d == null) continue;
                _doors.Add(d); _bay.Add(b);
            }
        }

        private void LateUpdate()
        {
            if (_shown.Length != _left.Count) _shown = new float[_left.Count];
            for (int b = 0; b < _left.Count; b++)
            {
                float open = 0;
                for (int i = 0; i < _doors.Count; i++)
                    if (_bay[i] == b && _doors[i] != null) open = Mathf.Max(open, Open(_doors[i]));
                if (open == _shown[b]) continue;
                _shown[b] = open;
                // The free edges meet in the middle and swing down and out.
                if (_left[b] != null) _left[b].localRotation = Quaternion.AngleAxis(-OpenDeg * open, Vector3.forward);
                if (_right[b] != null) _right[b].localRotation = Quaternion.AngleAxis(OpenDeg * open, Vector3.forward);
            }
        }
    }
}
