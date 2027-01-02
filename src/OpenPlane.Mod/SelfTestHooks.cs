using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace OpenPlane.Mod
{
    /// <summary>
    /// Developer diagnostics for the self-test: logs when and why an OpenPlane plane ejects, loses a part, breaks a wheel,
    /// hurts its pilot with g or takes damage, with its radar altitude, the angle between its nose and its flight path and
    /// how much of it has come off. Installed only while the SelfTest setting is on (no attributes, so PatchAll skips it);
    /// each hook is applied on its own.
    /// </summary>
    internal static class SelfTestHooks
    {
        private static readonly Dictionary<string, float> LastLogged = new Dictionary<string, float>();
        /// <summary>Wheels broken on OpenPlane planes since the self-test started (plane, leg, speed).</summary>
        internal static readonly List<string> WheelsBroken = new List<string>();

        public static void Install(Harmony harmony)
        {
            Hook(harmony, typeof(Aircraft), "StartEjectionSequence", Type.EmptyTypes, nameof(OnEject));
            Hook(harmony, typeof(Unit), "BreakPart", new[] { typeof(DamageableIndex), typeof(Vector3), typeof(Vector3) }, nameof(OnDetach));
            Hook(harmony, typeof(LandingGear), "BreakWheel", Type.EmptyTypes, nameof(OnBreakWheel));
            Hook(harmony, typeof(Pilot), "TakeGForceDamage", new[] { typeof(float) }, nameof(OnGForce));
            Hook(harmony, typeof(UnitPart), "TakeDamage", null, nameof(OnPartDamage));
            Hook(harmony, typeof(AeroPart), "OnCollisionEnter", new[] { typeof(Collision) }, nameof(OnStrike));
            // Why a taxiing AI pilot stops and ejects: the 5-second tilt check, or any damage to the plane's main part.
            Hook(harmony, typeof(AIPilotTaxiState), "EjectCheck", Type.EmptyTypes, nameof(OnTaxiTiltCheck));
            Hook(harmony, typeof(AIPilotTaxiState), "Taxi_OnTakeDamage", null, nameof(OnTaxiDamage));
            Hook(harmony, typeof(UnitPart), "ApplyDamage", new[] { typeof(float), typeof(float), typeof(float), typeof(float) }, nameof(OnApplyDamage));
            Hook(harmony, typeof(UnitPart), "ApplyDamage", new[] { typeof(float), typeof(float), typeof(float), typeof(float) }, nameof(Shield));
            // Once a second while an OpenPlane plane taxis: speed, the 0.34 speed it would keep, inputs, lean, slide, each leg.
            try { harmony.Patch(AccessTools.Method(typeof(AIPilotTaxiState), nameof(AIPilotTaxiState.FixedUpdateState)), postfix: new HarmonyMethod(typeof(SelfTestHooks), nameof(OnTaxiStep))); }
            catch (Exception e) { Plugin.Log.LogWarning("[SelfTest] couldn't hook the taxi trace: " + e.Message); }
        }

        /// <summary>What a plane struck, and with which of its hit boxes: a plane that is damaged standing still has touched something.</summary>
        private static void OnStrike(AeroPart __instance, Collision collision)
        {
            try
            {
                if (!(__instance.parentUnit is Aircraft a) || !Due(a.GetInstanceID() + ":strike", 0.5f) || collision.contactCount == 0) return;
                var at = collision.GetContact(0); var p = a.transform.InverseTransformPoint(at.point);
                Log(a, $"strikes {(collision.transform != null ? collision.transform.root.name + "/" : "")}{at.otherCollider?.name} with {at.thisCollider?.name} at ({p.x:0.0},{p.y:0.0},{p.z:0.0}), {collision.relativeVelocity.magnitude:0.0} m/s");
            }
            catch { }
        }

        private static readonly Dictionary<Aircraft, List<LandingGear>> LegsOf = new Dictionary<Aircraft, List<LandingGear>>();

        private static void OnTaxiStep(AIPilotTaxiState __instance)
        {
            try
            {
                if (!(TaxiAircraft(__instance) is Aircraft a) || a.rb == null) return;
                if (!Due(a.GetInstanceID() + ":taxitrace", 1f)) return;
                var inputs = Traverse.Create(__instance).Field("controlInputs").GetValue<ControlInputs>();
                if (!LegsOf.TryGetValue(a, out var legs))
                {
                    legs = UnityEngine.Object.FindObjectsByType<LandingGear>(FindObjectsSortMode.None).Where(g => g != null && g.aircraft == a).ToList();
                    LegsOf[a] = legs;
                    var com = a.rb.worldCenterOfMass;
                    var feet = legs.Where(g => g.castPoint != null).Select(g => (g, p: a.transform.InverseTransformPoint(g.castPoint.position))).ToList();
                    string fl = string.Join(" ", feet.Select(f => $"{f.g.name}@({f.p.x:0.00},{f.p.y:0.00},{f.p.z:0.00}) travel {f.g.suspensionTravel:0.00} spring {f.g.springRate / 1000:0} damp {f.g.dampingRate / 1000:0.0} steer {(f.g.steering ? "y" : "n")} lock {f.g.steeringLock:0}"));
                    var lc = a.transform.InverseTransformPoint(com);
                    Log(a, $"taxi setup: mass {a.rb.mass:0} kg, centre of mass ({lc.x:0.00},{lc.y:0.00},{lc.z:0.00}), inertia {a.rb.inertiaTensor.x:0},{a.rb.inertiaTensor.y:0},{a.rb.inertiaTensor.z:0}, legs {fl}");
                }
                var v = a.rb.linearVelocity;
                var fwd = Vector3.ProjectOnPlane(a.transform.forward, Vector3.up);
                var vel = Vector3.ProjectOnPlane(v, Vector3.up);
                float slip = vel.magnitude > 1f ? Vector3.SignedAngle(fwd, vel, Vector3.up) : 0f;
                float roll = Mathf.Asin(Mathf.Clamp(Vector3.Dot(a.transform.right, Vector3.up), -1f, 1f)) * Mathf.Rad2Deg;
                float pitch = Mathf.Asin(Mathf.Clamp(Vector3.Dot(a.transform.forward, Vector3.up), -1f, 1f)) * Mathf.Rad2Deg;
                string t34 = "n/a";
                var path = Traverse.Create(__instance).Field("pathfinder").GetValue<PathfindingAgent>();
                if (path != null && SteerpointCapturePatch.LastAgent == path && SteerpointCapturePatch.LastTime == Time.fixedTime && SteerpointCapturePatch.Last is SteeringInfo s)
                    t34 = $"{TaxiSpeedPatch.Speed034(Vector3.Angle(a.transform.forward, s.steerVector), s.nextWaypointAngle, s.steerVector.magnitude, false):0.0} (off {Vector3.Angle(a.transform.forward, s.steerVector):0}, corner {s.nextWaypointAngle:0})";
                string ls = string.Join(" ", legs.Where(g => g != null).Select(g =>
                    $"{g.name}:{(g.suspensionTravel > 0 ? g.compressionDistance / g.suspensionTravel : 0f):0.00}{(g.onTarmac ? "" : "/grass")}"));
                Log(a, $"taxi trace: 0.34 speed {t34}, throttle {inputs?.throttle:0.00} brake {inputs?.brake:0.00} yaw {inputs?.yaw:0.00}, roll {roll:0.0} pitch {pitch:0.0}, slide {slip:0.0} deg, yaw rate {a.rb.angularVelocity.y * Mathf.Rad2Deg:0} deg/s, legs compressed {ls}");
            }
            catch (Exception e) { if (Due("taxitrace-error", 30f)) Plugin.Log.LogWarning("[SelfTest] taxi trace: " + e.Message); }
        }

        /// <summary>
        /// Planes in a weapons-test sortie: weapon hits (fragments, blast, fire) on them are ignored and counted, so a sortie
        /// tests the weapons rather than whether enemy air defences catch the plane. Hitting the ground still counts.
        /// </summary>
        internal static readonly HashSet<Aircraft> Shielded = new HashSet<Aircraft>();
        internal static int ShieldedHits;

        private static bool Shield(UnitPart __instance, float netPierceDamage, float netBlastDamage, float netFireDamage)
        {
            try
            {
                if (Shielded.Count == 0 || !(__instance.parentUnit is Aircraft a) || !Shielded.Contains(a)) return true;
                if (netPierceDamage + netBlastDamage + netFireDamage <= 0f) return true;
                if (Due(a.GetInstanceID() + ":shield", 2f)) { ShieldedHits++; Log(a, $"hit on {__instance.name} ignored (weapons test; pierce {netPierceDamage:0}, blast {netBlastDamage:0}, fire {netFireDamage:0})"); }
                return false;
            }
            catch { return true; }
        }

        /// <summary>One line with every piece of the aircraft the air gets hold of: where it is, how big, which way it faces. To compare ours with a stock one.</summary>
        internal static void LogAero(Aircraft a)
        {
            try
            {
                var com = a.rb != null ? a.transform.InverseTransformPoint(a.rb.worldCenterOfMass) : Vector3.zero;
                var parts = a.GetComponentsInChildren<AeroPart>(true).Where(p => p != null && (p.wingArea > 0.01f || p.dragArea > 0.05f)).Select(p =>
                {
                    var at = a.transform.InverseTransformPoint(p.transform.position) - com; var up = a.transform.InverseTransformDirection(p.transform.up);
                    return $"{p.name}@({at.x:0.0},{at.y:0.0},{at.z:0.0}) wing {p.wingArea:0.00} drag {p.dragArea:0.00} up ({up.x:0.0},{up.y:0.0},{up.z:0.0})";
                });
                Plugin.Log.LogInfo($"[OwnDiag] {a.definition.unitName} air: {a.rb?.mass ?? 0:0} kg, from the balance point: {string.Join("; ", parts)}");
            }
            catch (System.Exception e) { Plugin.Log.LogInfo("[OwnDiag] air: " + e.Message); }
        }

        /// <summary>Planes whose pilot gave up on the ground (tipped over or damaged): landed, but not well.</summary>
        internal static readonly System.Collections.Generic.HashSet<int> GaveUp = new System.Collections.Generic.HashSet<int>();

        private static Aircraft? TaxiAircraft(AIPilotTaxiState state)
        {
            try { return Ours(Traverse.Create(state).Field("aircraft").GetValue<Aircraft>()); } catch { return null; }
        }

        private static void OnTaxiTiltCheck(AIPilotTaxiState __instance)
        {
            try
            {
                if (!(TaxiAircraft(__instance) is Aircraft a) || a.cockpit == null) return;
                var c = a.cockpit.xform != null ? a.cockpit.xform : a.cockpit.transform;
                float cockpitRoll = Mathf.Asin(Mathf.Clamp(Vector3.Dot(c.right, Vector3.up), -1f, 1f)) * Mathf.Rad2Deg;
                float bodyRoll = Mathf.Asin(Mathf.Clamp(Vector3.Dot(a.transform.right, Vector3.up), -1f, 1f)) * Mathf.Rad2Deg;
                float pitch = Mathf.Asin(Mathf.Clamp(Vector3.Dot(a.transform.forward, Vector3.up), -1f, 1f)) * Mathf.Rad2Deg;
                float lean = Mathf.Abs(Vector3.Dot(c.right, Vector3.up));
                bool gameWould = lean > 0.05f, givesUp = TaxiTiltPatch.GivesUp(lean, a.speed);
                if (givesUp) GaveUp.Add(a.GetInstanceID());
                if (gameWould || Due(a.GetInstanceID() + ":tilt", 10f))
                    Log(a, $"taxi tilt check {(givesUp ? "GIVES UP (the pilot will stop and eject)" : gameWould ? "leaning, allowed for OpenPlane planes" : "ok")}: cockpit rolled {cockpitRoll:0.0} deg, airframe rolled {bodyRoll:0.0} deg, pitched {pitch:0.0} deg");
            }
            catch { }
        }

        private static void OnTaxiDamage(AIPilotTaxiState __instance)
        {
            try { if (TaxiAircraft(__instance) is Aircraft a) { GaveUp.Add(a.GetInstanceID()); Log(a, "damaged while taxiing (the pilot will stop and eject)"); } } catch { }
        }

        private static void OnApplyDamage(UnitPart __instance, float netPierceDamage, float netBlastDamage, float netFireDamage, float netImpactDamage)
        {
            try
            {
                if (netPierceDamage + netBlastDamage + netFireDamage + netImpactDamage <= 0f) return;
                if (!(Ours(__instance.parentUnit) is Aircraft a) || !Due(__instance.GetInstanceID() + ":apply", 0.5f)) return;
                Log(a, $"part {__instance.name} takes damage (pierce {netPierceDamage:0.##}, blast {netBlastDamage:0.##}, fire {netFireDamage:0.##}, impact {netImpactDamage:0.##}, hit points {__instance.hitPoints:0.#})");
            }
            catch { }
        }

        private static void Hook(Harmony harmony, Type type, string method, Type[]? args, string prefix)
        {
            try
            {
                var target = args == null ? AccessTools.Method(type, method) : AccessTools.Method(type, method, args);
                if (target == null) { Plugin.Log.LogWarning($"[SelfTest] {type.Name}.{method} wasn't found; that event isn't logged."); return; }
                harmony.Patch(target, prefix: new HarmonyMethod(typeof(SelfTestHooks), prefix));
            }
            catch (Exception e) { Plugin.Log.LogWarning($"[SelfTest] couldn't hook {type.Name}.{method}: {e.Message}"); }
        }

        private static Aircraft? Ours(Unit? unit)
            => unit is Aircraft a && a.definition != null && Registry.Planes.Any(p => p.Definition == a.definition) ? a : null;

        /// <summary>At most one line per key every <paramref name="every"/> seconds (g and damage fire every frame).</summary>
        private static bool Due(string key, float every)
        {
            float now = Time.time;
            if (LastLogged.TryGetValue(key, out var last) && now - last < every) return false;
            LastLogged[key] = now;
            return true;
        }

        private static void Log(Aircraft a, string what)
        {
            try
            {
                var rb = a.rb;
                var v = rb != null ? rb.velocity : Vector3.zero;
                var nose = a.cockpit != null ? a.cockpit.transform.forward : a.transform.forward;
                string angle = v.sqrMagnitude > 1f ? $"{Vector3.Angle(nose, v):0} deg" : "n/a (slow)";
                int parts = a.partLookup?.Count ?? 0;
                int detached = a.partLookup?.Count(p => p != null && p.IsDetached()) ?? 0;
                Plugin.Log.LogInfo($"[SelfTest] t={Time.time:0.00} {a.definition.unitName}: {what}. radar alt {a.radarAlt:0.0} m, speed {v.magnitude:0} m/s, " +
                                   $"nose vs flight path {angle}, parts detached {detached}/{parts}");
            }
            catch (Exception e) { Plugin.Log.LogInfo($"[SelfTest] {what} (details failed: {e.Message})"); }
        }

        private static void OnEject(Aircraft __instance)
        {
            try { if (Ours(__instance) is Aircraft a && !a.ejected) Log(a, "pilot ejects"); } catch { }
        }

        private static void OnDetach(Unit __instance, DamageableIndex partID)
        {
            try
            {
                if (!(Ours(__instance) is Aircraft a)) return;
                var part = a.partLookup?.FirstOrDefault(p => p != null && p.id == partID);
                Log(a, $"part {(part != null ? part.name : "#" + partID.Index)} breaks off");
            }
            catch { }
        }

        private static void OnBreakWheel(LandingGear __instance)
        {
            try { if (Ours(__instance.aircraft) is Aircraft a) { Log(a, $"wheel {__instance.name} breaks"); WheelsBroken.Add($"{a.unitName}: {__instance.name} at {a.speed:0} m/s"); } } catch { }
        }

        private static void OnGForce(Pilot __instance, float sqrGForces)
        {
            try
            {
                if (Ours(__instance.aircraft) is Aircraft a && Due(a.GetInstanceID() + ":g", 1f))
                    Log(a, $"pilot hurt by {Mathf.Sqrt(Mathf.Max(0, sqrGForces)):0.0} g");
            }
            catch { }
        }

        private static void OnPartDamage(UnitPart __instance, float pierceDamage, float blastDamage, float fireDamage, float impactDamage)
        {
            try
            {
                if (!(Ours(__instance.parentUnit) is Aircraft a) || !Due(__instance.GetInstanceID() + ":dmg", 0.5f)) return;
                Log(a, $"part {__instance.name} damaged (pierce {pierceDamage:0.#}, blast {blastDamage:0.#}, fire {fireDamage:0.#}, impact {impactDamage:0.#}, hit points {__instance.hitPoints:0})");
            }
            catch { }
        }
    }
}
