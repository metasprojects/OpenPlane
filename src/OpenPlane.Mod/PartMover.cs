using System.Collections.Generic;
using HarmonyLib;
using OpenPlane.Core.Design;
using UnityEngine;

namespace OpenPlane.Mod
{
    /// <summary>A drawn piece that moves in flight (MotionDef): gear doors, opening canopies, airbrake panels, intake ramps, dishes.</summary>
    internal sealed class PartMover : MonoBehaviour
    {
        internal static readonly AccessTools.FieldRef<BayDoor, float> DoorOpen = AccessTools.FieldRefAccess<BayDoor, float>("openAmount");
        private static readonly AccessTools.FieldRef<Airbrake, float> BrakeOpen = AccessTools.FieldRefAccess<Airbrake, float>("openAmount");

        // Plain public fields: Unity carries them over to the planes spawned from the prefab.
        public string Driver = MotionDef.None;
        public bool Slide, Reverse;
        public Vector3 Axis = Vector3.right;
        public float Amount, From, To = 1f, Seconds = 0.5f;

        private Aircraft? _plane;
        private Vector3 _restAt;
        private Quaternion _restTurn;
        private float _share, _spin;
        private bool _started;
        internal float Share => _share;
        private Canopy[]? _canopies;
        private BayDoor[]? _doors;
        private Airbrake[]? _brakes;

        /// <summary>Gives every moving piece of the last drawing its mover, and hangs it on the piece it goes with.</summary>
        internal static void Fit(IReadOnlyDictionary<string, Transform> pivots, List<string> notes)
        {
            var movers = DesignVisuals.LastMovers; var index = DesignVisuals.LastMoverIndex;
            int n = 0;
            for (int i = 0; i < movers.Count; i++)
            {
                if (!pivots.TryGetValue($"part{index[i]}", out var pivot)) continue;
                var m = movers[i].Motion!;
                // (Every pivot rests unturned, so the axis is the same seen from the piece it hangs on.)
                if (m.ParentMesh is int p && pivots.TryGetValue($"part{p}", out var on)) pivot.SetParent(on, true);
                if (m.Driver == MotionDef.None) continue;
                // Tilts up with the propellers.
                if (m.Driver == MotionDef.Tilt) { TiltFollower.Add(pivot, new Vector3((float)m.Pivot[0], (float)m.Pivot[1], (float)m.Pivot[2])); n++; continue; }
                var mover = pivot.gameObject.AddComponent<PartMover>();
                mover.Driver = m.Driver; mover.Slide = m.Slide; mover.Reverse = m.Reverse; mover.Amount = (float)m.Amount; mover.Seconds = (float)m.Seconds;
                mover.From = (float)m.From; mover.To = (float)m.To;
                mover.Axis = new Vector3((float)m.Axis[0], (float)m.Axis[1], (float)m.Axis[2]);
                if (m.Driver == MotionDef.Canopy) pivot.gameObject.AddComponent<CanopyBlower>();
                n++;
            }
            if (movers.Count > 0) notes.Add($"moving parts: {n}");
        }

        private void Start()
        {
            _plane = LivePlane.Of(this);
            _restAt = transform.localPosition; _restTurn = transform.localRotation;
        }

        private void LateUpdate()
        {
            if (_plane == null) return;
            if (Driver == MotionDef.Spin)
            {
                _spin = Mathf.Repeat(_spin + Amount * 6f * Time.deltaTime, 360f);
                transform.localRotation = _restTurn * Quaternion.AngleAxis(_spin, Axis);
                return;
            }
            bool stick = MotionDef.IsStick(Driver);
            float read = Read(_plane);
            float want = stick ? Mathf.Clamp(read, -1f, 1f) : Mathf.Clamp01((read - From) / Mathf.Max(0.01f, To - From));
            if (Reverse && !stick) want = 1f - want;
            float now = _started && Seconds > 0.01f ? Mathf.MoveTowards(_share, want, Time.deltaTime / Seconds) : want;
            if (_started && now == _share) return;
            _started = true; _share = now;
            if (Slide) transform.localPosition = _restAt + Axis * (Amount * now);
            else transform.localRotation = _restTurn * Quaternion.AngleAxis(Amount * now, Axis);
        }

        private float Read(Aircraft a)
        {
            switch (Driver)
            {
                case MotionDef.Gear: return a.gearState == LandingGear.GearState.LockedRetracted || a.gearState == LandingGear.GearState.Retracting ? 0f : 1f;
                case MotionDef.Throttle: return a.controlInputs.throttle;
                case MotionDef.Pitch: return a.controlInputs.pitch;
                case MotionDef.Roll: return a.controlInputs.roll;
                case MotionDef.Yaw: return a.controlInputs.yaw;
                case MotionDef.Speed: return a.speed / Mathf.Max(200f, LevelInfo.GetSpeedOfSound(a.GlobalPosition().y));
                case MotionDef.Airbrake:
                {
                    if (_brakes == null || _brakes.Length == 0) _brakes = LivePlane.All<Airbrake>(a);
                    float open = 0f;
                    foreach (var b in _brakes) if (b != null) open = Mathf.Max(open, BrakeOpen(b));
                    // A stock plane without an airbrake: as the game's own work, open at idle throttle in the air.
                    return _brakes.Length > 0 ? open : a.controlInputs.throttle < 0.01f && a.radarAlt > 2f ? 1f : 0f;
                }
                case MotionDef.Canopy:
                {
                    if (_canopies == null || _canopies.Length == 0) _canopies = LivePlane.All<Canopy>(a);
                    float open = 0f;
                    foreach (var c in _canopies) if (c != null) open = Mathf.Max(open, c.OpenAmount);
                    return open;
                }
                case MotionDef.Bay:
                {
                    if (_doors == null || _doors.Length == 0) _doors = LivePlane.All<BayDoor>(a);
                    float open = 0f;
                    foreach (var d in _doors) if (d != null) open = Mathf.Max(open, DoorOpen(d));
                    return open;
                }
            }
            return 0f;
        }
    }
}
