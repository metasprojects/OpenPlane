using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using OpenPlane.Core.Physics;
using UnityEngine;

namespace OpenPlane.Mod
{
    /// <summary>
    /// The steer point the AI's path gave this physics step, so the taxi patch below can use it without asking the path
    /// again (asking moves it along: it drops waypoints and counts time on them).
    /// </summary>
    [HarmonyPatch(typeof(PathfindingAgent), nameof(PathfindingAgent.GetSteerpoint))]
    internal static class SteerpointCapturePatch
    {
        internal static PathfindingAgent? LastAgent;
        internal static SteeringInfo? Last;
        internal static float LastTime = -1f;

        private static void Postfix(PathfindingAgent __instance, SteeringInfo? __result)
        {
            LastAgent = __instance;
            Last = __result;
            LastTime = Time.fixedTime;
        }
    }

    /// <summary>
    /// Taxi speeds an OpenPlane plane can take. An OpenPlane plane keeps the stock plane's body, so its balance point sits as
    /// high as the stock plane's (about 2 m up on the Fighter), but its wheels stand where the design has them: on a small
    /// design the main wheels can be under 1 m from the centre line. It then tips over the line from its nose wheel to the
    /// outer main wheel at a third of the sideways pull the stock plane takes (2.5 to 3.5 m/s2). Game 0.35's AI taxis up to
    /// 18 m/s and turns its corners at about 18 degrees a second, which pulls 3 to 5 m/s2: 4 of 18 planes tipped over
    /// or broke a leg in the first 0.35 test.
    ///
    /// On OpenPlane planes the taxiing AI: keeps a corner's sideways pull under half of what tips this plane (worked out
    /// from its own wheels and balance point, and never over 3 m/s2); slows for the corner ahead and while it points off its
    /// path, as the game did up to 0.34; holds a lower top speed on narrow wheels; and brakes at once when the pull gets too
    /// high or an inside wheel lifts. It never goes faster than the game asks: waiting, giving way and stopping stay the
    /// game's.
    /// </summary>
    [HarmonyPatch(typeof(AIPilotTaxiState), nameof(AIPilotTaxiState.FixedUpdateState))]
    internal static class TaxiSpeedPatch
    {
        private static readonly AccessTools.FieldRef<PilotBaseState, Aircraft> AircraftOf = AccessTools.FieldRefAccess<PilotBaseState, Aircraft>("aircraft");
        private static readonly AccessTools.FieldRef<PilotBaseState, ControlInputs> InputsOf = AccessTools.FieldRefAccess<PilotBaseState, ControlInputs>("controlInputs");
        private static readonly AccessTools.FieldRef<AIPilotTaxiState, PathfindingAgent> PathOf = AccessTools.FieldRefAccess<AIPilotTaxiState, PathfindingAgent>("pathfinder");
        private static readonly AccessTools.FieldRef<AIPilotTaxiState, bool> TakeoffQueued = AccessTools.FieldRefAccess<AIPilotTaxiState, bool>("takeoffQueued");
        private static readonly AccessTools.FieldRef<AIPilotTaxiState, bool> Disembarking = AccessTools.FieldRefAccess<AIPilotTaxiState, bool>("disembarking");

        /// <summary>How fast the game's AI turns in a taxi corner (rad/s), seen in the 0.35 test whatever the speed.</summary>
        internal const float CornerYawRate = 0.33f;
        /// <summary>The most sideways pull an OpenPlane plane is asked to take while taxiing (m/s2), however wide its wheels.</summary>
        internal const float MaxPull = 3f;

        internal sealed class Stance
        {
            public List<LandingGear> Legs = new List<LandingGear>();
            public List<LandingGear> Mains = new List<LandingGear>();
            /// <summary>The sideways pull (m/s2) that tips it over; 0 until it has stood on all its wheels.</summary>
            public float TipPull;
            public float SafePull, CornerSpeed, TopSpeed;
            /// <summary>From the steered wheel furthest from the balance point to the main wheels (m), and how far it turns.</summary>
            public float WheelBase = 4f, LockDeg = 45f;
            public string Note = "";
        }

        private static readonly ConditionalWeakTable<Aircraft, Stance> Stances = new ConditionalWeakTable<Aircraft, Stance>();

        /// <summary>The 0.34 taxi speed (m/s) for a steer point: slower the further the nose points off it, and before a corner.</summary>
        internal static float Speed034(float headingOffDeg, float nextCornerDeg, float distance, bool takeoffQueued)
        {
            float off = 1f + headingOffDeg * 0.02f;
            float corner = 1f + nextCornerDeg * 0.02f;
            float speed = (15f / corner + Mathf.Min(Mathf.Sqrt(Mathf.Max(0f, distance)), 15f)) / off;
            if (takeoffQueued) speed *= 0.5f;
            return Mathf.Max(speed, 4f);
        }

        /// <summary>
        /// Distance (m) on the ground from point c to the line through a and b: how far the balance point sits inside the
        /// edge the plane would tip over.
        /// </summary>
        internal static float InsideEdge(Vector2 a, Vector2 b, Vector2 c)
        {
            var ab = b - a;
            float len = ab.magnitude;
            if (len < 0.01f) return (c - a).magnitude;
            return Mathf.Abs(ab.x * (c.y - a.y) - ab.y * (c.x - a.x)) / len;
        }

        /// <summary>The plane's stance from its legs' ground contacts, once every leg that should touch the ground does.</summary>
        internal static Stance StanceOf(Aircraft a)
        {
            if (!Stances.TryGetValue(a, out var st))
            {
                st = new Stance();
                st.Legs = UnityEngine.Object.FindObjectsByType<LandingGear>(FindObjectsSortMode.None)
                    .Where(g => g != null && g.aircraft == a && g.suspensionTravel > 0.01f).ToList();
                Stances.Add(a, st);
            }
            if (st.TipPull > 0f || st.Legs.Count < 3) return st;
            if (st.Legs.Any(g => g == null || g.compressionDistance <= 0.005f || g.hit.collider == null)) return st;
            var t = a.transform;
            var com = t.InverseTransformPoint(a.rb.worldCenterOfMass);
            var feet = st.Legs.Select(g => (g, p: t.InverseTransformPoint(g.hit.point))).ToList();
            float ground = feet.Average(f => f.p.y);
            float height = Mathf.Max(0.3f, com.y - ground);
            var c = new Vector2(com.x, com.z);
            var left = feet.Where(f => f.p.x < -0.35f).ToList();
            var right = feet.Where(f => f.p.x > 0.35f).ToList();
            var centre = feet.Where(f => Mathf.Abs(f.p.x) <= 0.35f).ToList();
            st.Mains = left.Concat(right).Select(f => f.g).ToList();
            if (left.Count == 0 || right.Count == 0) { st.TipPull = MaxPull * 2f; st.Note = "no wheels on one side"; }
            else
            {
                // It tips over the edge between the centre wheel (nose or tail) and the outer main wheel; with no centre
                // wheel, over the main wheels on that side.
                float Edge(List<(LandingGear g, Vector3 p)> side)
                {
                    var outer = side.OrderByDescending(f => Mathf.Abs(f.p.x)).First();
                    var o = new Vector2(outer.p.x, outer.p.z);
                    if (centre.Count > 0)
                    {
                        var n = centre.OrderByDescending(f => Mathf.Abs(f.p.z - com.z)).First();
                        return InsideEdge(new Vector2(n.p.x, n.p.z), o, c);
                    }
                    var inner = side.OrderBy(f => Mathf.Abs(f.p.x)).First();
                    return side.Count > 1 ? InsideEdge(new Vector2(inner.p.x, inner.p.z), o, c) : Mathf.Abs(o.x - c.x);
                }
                float inside = Mathf.Min(Edge(left), Edge(right));
                st.TipPull = 9.81f * inside / height;
                st.Note = $"balance point {height:0.00} m up, {inside:0.00} m inside the tipping edge";
            }
            if (centre.Count > 0 && left.Count + right.Count > 0)
                st.WheelBase = Mathf.Max(1f, Mathf.Abs(centre.OrderByDescending(f => Mathf.Abs(f.p.z - com.z)).First().p.z - left.Concat(right).Average(f => f.p.z)));
            st.LockDeg = st.Legs.Where(g => g.steering && g.steeringLock > 1f).Select(g => g.steeringLock).DefaultIfEmpty(45f).Max();
            st.SafePull = Mathf.Min(0.5f * st.TipPull, MaxPull);
            st.CornerSpeed = Mathf.Max(4f, st.SafePull / CornerYawRate);
            st.TopSpeed = Mathf.Clamp(2.5f * st.CornerSpeed, 8f, 18f);
            Plugin.Log.LogInfo($"{a.definition.unitName}: taxi stance: {st.Note}, tips at {st.TipPull:0.0} m/s2 sideways; " +
                               $"the AI taxis it at up to {st.TopSpeed:0} m/s and {st.CornerSpeed:0.0} m/s in corners.");
            return st;
        }

        /// <summary>The speed (m/s) the plane should keep, from the game's steer point and the plane's stance.</summary>
        internal static float Target(Stance st, float headingOffDeg, float cornerDeg, float distance, bool takeoffQueued)
        {
            float target = Mathf.Min(Speed034(headingOffDeg, cornerDeg, distance, takeoffQueued), st.TopSpeed);
            if (cornerDeg > 30f || headingOffDeg > 15f) target = Mathf.Min(target, st.CornerSpeed);
            return target;
        }

        private static void Postfix(AIPilotTaxiState __instance)
        {
            try
            {
                if (Disembarking(__instance)) return;
                var aircraft = AircraftOf(__instance);
                if (aircraft == null || aircraft.rb == null || !Registry.IsOurs(aircraft.definition)) return;
                var inputs = InputsOf(__instance);
                if (inputs == null) return;
                var st = StanceOf(aircraft);
                if (!(st.TipPull > 0f)) return;   // not yet standing on all its wheels: the game's own inputs
                float speed = aircraft.speed;

                var path = PathOf(__instance);
                if (path != null && SteerpointCapturePatch.LastAgent == path && SteerpointCapturePatch.LastTime == Time.fixedTime
                    && SteerpointCapturePatch.Last is SteeringInfo steer)
                {
                    float target = Target(st, Vector3.Angle(aircraft.transform.forward, steer.steerVector), steer.nextWaypointAngle,
                                          steer.steerVector.magnitude, TakeoffQueued(__instance));
                    inputs.throttle = Mathf.Min(inputs.throttle, Mathf.Clamp((target - speed) * 0.15f, 0f, 0.5f));
                    inputs.brake = Mathf.Max(inputs.brake, Mathf.Clamp01((speed - target) * 0.5f));
                }

                // It steers only as hard as its stance takes at this speed: hardly at all rolling out from a landing, as far as the wheel turns at walking pace.
                float most = (float)GameEstimates.GroundSteer(speed, st.SafePull, st.WheelBase, st.LockDeg);
                inputs.yaw = Mathf.Clamp(inputs.yaw, -most, most);

                // Too much sideways pull now, or an inside wheel lifting: off the power and on the brakes.
                float pull = speed * Mathf.Abs(aircraft.rb.angularVelocity.y);
                bool lifting = speed > 2f && st.Mains.Count >= 2 && st.Mains.Any(g => g != null && g.compressionDistance <= 0.005f)
                               && st.Mains.Any(g => g != null && g.compressionDistance > 0.02f);
                if (pull > st.SafePull || lifting)
                {
                    inputs.throttle = 0f;
                    inputs.brake = 1f;
                }
            }
            catch (Exception e)
            {
                if (!_warned) { _warned = true; Plugin.Log.LogWarning("Taxi speed patch: " + e.Message); }
            }
        }

        private static bool _warned;
    }
}
