using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

namespace OpenPlane.Mod
{
    /// <summary>
    /// Developer diagnostics for planes on their own airframe (only while the self-test is on): at spawn, which of the plane's
    /// colliders overlap; then for the first seconds, collisions of its own parts, joints that break, parts that come off, the
    /// cockpit's g and the pilots' hit points. Everything goes to the BepInEx log with the prefix "[OwnDiag]".
    /// </summary>
    internal sealed class OwnAirframeDiagnostics : MonoBehaviour
    {
        private Aircraft? _aircraft;
        private float _start;
        private float _next;
        private Vector3 _lastVel;
        private readonly StringBuilder _sb = new StringBuilder();

        internal static void Attach(GameObject plane)
        {
            if (plane.GetComponent<OwnAirframeDiagnostics>() == null) plane.AddComponent<OwnAirframeDiagnostics>();
        }

        private string Name => _aircraft != null && _aircraft.definition != null ? _aircraft.definition.unitName : name;

        private void Start()
        {
            _aircraft = GetComponent<Aircraft>();
            _start = Time.time;
            var rt = GetComponent<OwnAirframeRuntime>();
            var own = new HashSet<Collider>((rt?.Parts ?? new AeroPart[0]).Where(p => p != null).SelectMany(p => p.GetComponents<Collider>()));
            var all = GetComponentsInChildren<Collider>(true).Where(c => c != null && c.enabled && c.gameObject.activeInHierarchy).ToList();
            int overlaps = 0, ignored = 0;
            var lines = new List<string>();
            foreach (var a in own)
                foreach (var b in all)
                {
                    if (a == b || own.Contains(b) && a.GetInstanceID() > b.GetInstanceID()) continue;
                    if (a.isTrigger || b.isTrigger) continue;
                    if (!Physics.ComputePenetration(a, a.transform.position, a.transform.rotation, b, b.transform.position, b.transform.rotation, out var dir, out var dist)) continue;
                    overlaps++;
                    bool ig = Physics.GetIgnoreCollision(a, b);
                    if (ig) ignored++;
                    if (lines.Count < 12) lines.Add($"{a.name}~{b.name} {dist:0.00}m{(ig ? " ignored" : " NOT IGNORED")}");
                }
            Plugin.Log.LogInfo($"[OwnDiag] {Name} spawned: {own.Count} own colliders, {all.Count} in all; {overlaps} overlaps ({ignored} ignored): {string.Join(", ", lines)}");
            foreach (var p in GetComponentsInChildren<UnitPart>(true))
            {
                var part = p;
                part.OnDetach += x => Plugin.Log.LogInfo($"[OwnDiag] {Name} t={Time.time - _start:0.00}: part {x.name} DETACHED");
                part.onJointBroken += x => Plugin.Log.LogInfo($"[OwnDiag] {Name} t={Time.time - _start:0.00}: joint of {x.name} BROKE");
            }
            if (rt != null)
                foreach (var p in rt.Parts)
                    if (p != null && p.GetComponent<OwnPartCollisionLog>() == null)
                        p.gameObject.AddComponent<OwnPartCollisionLog>().Owner = this;
        }

        internal void Collision(string part, Collision c)
        {
            if (Time.time - _start > 30f) return;
            Plugin.Log.LogInfo($"[OwnDiag] {Name} t={Time.time - _start:0.00}: {part} hit {(c.collider != null ? c.collider.name : "?")} " +
                               $"(body {(c.rigidbody != null ? c.rigidbody.name : "static")}), impulse {c.impulse.magnitude:0}");
        }

        private void FixedUpdate()
        {
            if (_aircraft == null) return;
            float t = Time.time - _start;
            if (t > 150f) { enabled = false; return; }
            var cockpit = _aircraft.cockpit;
            var rb = cockpit != null ? cockpit.rb : null;
            if (rb == null) return;
            var v = rb.velocity;
            float g = Time.fixedDeltaTime > 0 ? (v - _lastVel).magnitude / Time.fixedDeltaTime / 9.81f : 0;
            _lastVel = v;
            if (t < _next) return;
            _next = t + (t < 5f ? 0.25f : 0.5f);
            var tr = _aircraft.transform;
            var lv = tr.InverseTransformDirection(v);
            float aoa = lv.sqrMagnitude > 1f ? -Mathf.Atan2(lv.y, lv.z) * Mathf.Rad2Deg : 0f;
            float slip = lv.sqrMagnitude > 1f ? Mathf.Atan2(lv.x, lv.z) * Mathf.Rad2Deg : 0f;
            float pitch = Mathf.Asin(Mathf.Clamp(tr.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
            float roll = Mathf.Atan2(-tr.right.y, tr.up.y) * Mathf.Rad2Deg;
            var inp = _aircraft.GetInputs();
            _sb.Clear();
            _sb.Append($"[OwnDiag] {Name} t={t:0.00}: speed {v.magnitude:0} m/s, radar alt {_aircraft.radarAlt:0}, pitch {pitch:0} roll {roll:0} aoa {aoa:0.0}, " +
                       $"slip {slip:0.0}, input p{inp.pitch:0.00} r{inp.roll:0.00} y{inp.yaw:0.00} t{inp.throttle:0.00}, g {g:0.0}, disabled {_aircraft.disabled}");
            foreach (var p in _aircraft.pilots ?? new Pilot[0]) if (p != null) _sb.Append($", pilot hp {p.hitPoints:0}");
            Rotor();
            var rt = GetComponent<OwnAirframeRuntime>();
            if (rt != null)
            {
                float worst = 0; string worstName = "";
                var surfaces = new List<string>();
                foreach (var p in rt.Parts)
                {
                    if (p == null || !p.attachInfo.Valid || p.attachInfo.ParentPart == null) continue;
                    var drift = (p.attachInfo.ParentPart.xform.InverseTransformPoint(p.xform.position) - p.attachInfo.LocalPosition).magnitude;
                    if (drift > worst) { worst = drift; worstName = p.name.Replace("OpenPlane ", ""); }
                    foreach (var cs in p.GetComponents<ControlSurface>())
                    {
                        if (cs == null || cs.visibleMesh == null) continue;
                        var q = cs.visibleMesh.transform.localRotation;
                        q.ToAngleAxis(out float ang, out Vector3 ax);
                        if (ang > 180f) ang -= 360f;
                        if (Vector3.Dot(ax, Vector3.right) < 0) ang = -ang;
                        if (cs.maxSplit > 0) ang = cs.splitAmount;
                        surfaces.Add($"{p.name.Replace("OpenPlane ", "").Replace("Main wing ", "").Replace("Tailplane ", "tail ")}{(cs.flap ? "(flap)" : "")} {ang:0}");
                    }
                }
                _sb.Append($"; worst joint {worstName} {worst:0.000} m; surfaces: {string.Join(", ", surfaces)}");
            }
            Plugin.Log.LogInfo(_sb.ToString());
        }

        private RotorShaft[]? _shafts; private DuctedFan[]? _fans;

        /// <summary>A helicopter: what turns its body about the balance point (kN·m: nose down, nose right, left roll), against its inertia (t·m²).</summary>
        private void Rotor()
        {
            _shafts ??= GetComponentsInChildren<RotorShaft>(true); _fans ??= GetComponentsInChildren<DuctedFan>(true);
            var rb = _aircraft!.rb; if (_shafts.Length == 0 || rb == null) return;
            var t = rb.transform; var spin = t.InverseTransformDirection(rb.angularVelocity);
            string F(Vector3 v, string f = "0.0") => $"({v.x.ToString(f)},{v.y.ToString(f)},{v.z.ToString(f)})";
            _sb.Append($"; HELO {rb.mass:0} kg, inertia {F(rb.inertiaTensor / 1000f)}, turns {F(spin * Mathf.Rad2Deg)} deg/s");
            foreach (var s in _shafts)
            {
                if (s == null || s.detached || s.unitPart == null || s.unitPart.rb == null || s.frameSamples < 1) { _sb.Append(", rotor off"); continue; }
                float damp = s.angularSpeed * 0.5f * s.momentOfInertia / 1000f;
                _sb.Append($", rotor {(s.unitPart.rb == rb ? "" : "on its own body ")}{s.currentThrust / 1000f:0.0} kN, {s.GetRPMRatio() * 100:0} %, collective {s.swashPlateCollective:0.00}, tilt {s.swashPlatePitch:0.00}/{s.swashPlateRoll:0.00}, " +
                           $"turns it {F(t.InverseTransformDirection(s.forceAndTorque.torque / s.frameSamples) / 1000f)}, damps ({-damp * spin.x:0.0},{-damp * spin.z:0.0}), blades {string.Join("/", (s.rotors ?? new SwashRotor[0]).Where(r => r != null).Select(r => (r.flapAngle * Mathf.Rad2Deg).ToString("0.0")))}");
            }
            foreach (var f in _fans)
            {
                if (f == null || f.unitPart == null || f.thrustVector == null) continue;
                _sb.Append($", fan {f.currentThrust / 1000f:0.0} kN turns it {F(t.InverseTransformDirection(Vector3.Cross(f.thrustVector.position - rb.worldCenterOfMass, f.thrustVector.forward * f.currentThrust)) / 1000f)}{(f.unitPart.rb == rb ? "" : " (own body)")}");
            }
        }
    }

    internal sealed class OwnPartCollisionLog : MonoBehaviour
    {
        public OwnAirframeDiagnostics? Owner;
        private int _n;
        private void OnCollisionEnter(Collision c) { if (Owner != null && _n++ < 20) Owner.Collision(name, c); }
    }
}
