using System;
using System.Text;
using UnityEngine;

namespace OpenPlane.Mod
{
    /// <summary>
    /// Self-test only: the last 20 seconds of a plane's flight, five times a second, so a plane that is lost shows how. It stops
    /// when the plane is disabled; the rows outlive the plane.
    /// </summary>
    internal sealed class FlightRecorder
    {
        private const int Rows = 100;
        private const float Every = 0.2f;

        private struct Row
        {
            public float T, Alt, Ground, Speed, Aoa, Slip, Bank, Nose, Climb, G, Pitch, Roll, Yaw, Throttle;
            public bool Simple;
        }

        private readonly Row[] _rows = new Row[Rows];
        private int _next, _count;

        private sealed class Probe : MonoBehaviour
        {
            public FlightRecorder Into = null!;
            public Aircraft Plane = null!;
            private float _born, _due;

            private void Start() => _born = Time.time;

            private void FixedUpdate()
            {
                if (Plane == null || Plane.disabled || Time.time < _due) return;
                _due = Time.time + Every;
                try { Into.Add(Plane, Time.time - _born); } catch { }
            }
        }

        public static FlightRecorder Attach(Aircraft plane)
        {
            var r = new FlightRecorder();
            var probe = plane.gameObject.AddComponent<Probe>();
            probe.Into = r; probe.Plane = plane;
            return r;
        }

        private void Add(Aircraft a, float t)
        {
            var tr = a.transform;
            var v = a.rb != null ? a.rb.velocity : Vector3.zero;
            var local = tr.InverseTransformDirection(v);
            var c = a.controlInputs;
            _rows[_next] = new Row
            {
                T = t, Alt = tr.position.GlobalY(), Ground = a.radarAlt, Speed = v.magnitude,
                Aoa = v.sqrMagnitude > 25f ? Mathf.Atan2(-local.y, local.z) * Mathf.Rad2Deg : 0f,
                Slip = v.sqrMagnitude > 25f ? Mathf.Asin(Mathf.Clamp(local.x / v.magnitude, -1f, 1f)) * Mathf.Rad2Deg : 0f,
                Bank = Mathf.Atan2(-tr.right.y, tr.up.y) * Mathf.Rad2Deg,
                Nose = Mathf.Asin(Mathf.Clamp(tr.forward.y, -1f, 1f)) * Mathf.Rad2Deg,
                Climb = v.y, G = a.gForce,
                Pitch = c.pitch, Roll = c.roll, Yaw = c.yaw, Throttle = c.throttle, Simple = a.simplePhysics,
            };
            _next = (_next + 1) % Rows;
            _count = Math.Min(Rows, _count + 1);
        }

        public const string Header = "t:alt/height above ground/speed/angle of attack/sideslip/bank/nose/climb/g/stick pitch,roll,yaw/throttle/S simple or F full physics";

        public override string ToString()
        {
            var sb = new StringBuilder();
            for (int i = 0; i < _count; i++)
            {
                var r = _rows[(_next - _count + i + Rows) % Rows];
                sb.Append($" {r.T:0.0}:{r.Alt:0}/{r.Ground:0}/{r.Speed:0}/a{r.Aoa:0}/s{r.Slip:0}/b{r.Bank:0}/n{r.Nose:0}/c{r.Climb:0}/g{r.G:0.0}/{r.Pitch:0.0},{r.Roll:0.0},{r.Yaw:0.0}/t{r.Throttle:0.00}/{(r.Simple ? 'S' : 'F')}");
            }
            return sb.ToString();
        }
    }
}
