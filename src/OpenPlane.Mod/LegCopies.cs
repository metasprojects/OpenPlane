using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using UnityEngine;

namespace OpenPlane.Mod
{
    internal static partial class PlaneBuilder
    {
        /// <summary>A landing-gear leg made for a wheel the stock plane has no leg for, and the points its braces aim at.</summary>
        private sealed class LegCopy
        {
            public LandingGear Leg = null!;
            public readonly List<Transform> Aims = new List<Transform>();
        }

        /// <summary>
        /// One more leg like this one, at the same place. A leg in the game is a part by itself: it feels for the ground from its own point, pushes
        /// on the body part it hangs on, and folds when the plane says so; any number can stand under a plane. Null (with the reason in the log) for a
        /// stock leg whose pieces aren't all its own.
        /// </summary>
        private static LegCopy? CopyLeg(GameObject prefab, LandingGear from, List<string> log)
        {
            var root = prefab.transform;
            var leg = LegRoot(root, from.transform);
            bool Mine(Transform? t) => t == null || t.IsChildOf(leg);
            Transform? Of(GameObject? o) => o != null ? o.transform : null;
            var pieces = new List<Transform?> { from.gearHinge, Of(from.unsprung), Of(from.bumpStop), from.axle, from.castPoint, from.strutRotationTransform, from.gearCollider != null ? from.gearCollider.transform : null };
            pieces.AddRange(from.wheels ?? new Transform[0]);
            string? why = leg.parent == null || from.attachedPart == null ? "it hangs on no part" : leg.GetComponentsInChildren<LandingGear>(true).Length != 1 ? "two legs in one"
                : leg.GetComponentInChildren<UnitPart>(true) != null ? "it holds a body part" : pieces.FirstOrDefault(t => !Mine(t)) is Transform far ? $"its {far.name} is not on it" : null;
            if (why != null) { log.Add($"{from.name} can't be copied: {why}"); return null; }

            var go = UnityEngine.Object.Instantiate(leg.gameObject, leg.parent, true);
            go.name = leg.name + " OpenPlane";
            go.transform.localPosition = leg.localPosition; go.transform.localRotation = leg.localRotation; go.transform.localScale = leg.localScale;
            var made = new LegCopy { Leg = go.GetComponentInChildren<LandingGear>(true) };
            var g = made.Leg;
            bool Its(Transform? t) => t == null || t.IsChildOf(go.transform);
            // Braces aim at points on the body: it gets its own, or they would all aim at the first leg's.
            foreach (var part in (g.movingParts ?? new GearPart[0]).Where(p => p != null && !Its(p.target)))
            {
                var aim = new GameObject(part.target.name + " OpenPlane").transform;
                aim.SetParent(part.target.parent, false);
                aim.localPosition = part.target.localPosition; aim.localRotation = part.target.localRotation;
                part.target = aim; made.Aims.Add(aim);
            }
            g.movingParts = (g.movingParts ?? new GearPart[0]).Where(p => p != null && Its(p.transform)).ToArray();
            g.gearDoors = (g.gearDoors ?? new List<LandingGear.GearDoor>()).Where(d => d != null && Its(d.transform)).ToList();
            g.joints = (g.joints ?? new LandingGear.IKJoint[0]).Where(j => j != null && Its(j.hinge1) && Its(j.hinge2) && Its(j.elbow)).ToArray();
            // Its weight is counted in the body part's: the two share it, so the plane weighs the same.
            from.mass *= 0.5f; g.mass = from.mass;
            return made;
        }

        /// <summary>A leg that is down sets its part's drag to a figure of its own: with more legs on a part, every leg there sets the figure for all of them.</summary>
        private static void LegDrag(GameObject prefab, List<(LandingGear from, LandingGear copy)> copies)
        {
            if (copies.Count == 0) return;
            var all = prefab.GetComponentsInChildren<LandingGear>(true);
            foreach (var on in copies.Where(c => c.copy.attachedPart != null).GroupBy(c => c.copy.attachedPart))
            {
                float more = on.Sum(c => Mathf.Max(0, c.from.extendedDrag - on.Key.dragArea));
                foreach (var g in all.Where(g => g.attachedPart == on.Key)) g.extendedDrag += more;
            }
        }

        /// <summary>Legs for the wheels that got none, on the game's own body parts (without the own airframe): as far from their neighbour as in the design.</summary>
        private static int MoreLegs(GameObject prefab, List<LandingGear> legs, List<GearDef> wheels, List<Vector3> at, double balanceZ, List<GearMatch.Pick> picks, bool steers, bool brakes, List<string> notes)
        {
            var extra = GearMatch.Copies(picks, at.Select(w => ((double)w.x, (double)w.z)).ToList(), balanceZ);
            if (extra.Count == 0) return 0;
            var root = prefab.transform; var log = new List<string>(); var made = new List<(LandingGear, LandingGear)>();
            float Foot(int k) => at[k].y - (float)Math.Max(0, wheels[k].StrutLength) - (float)Math.Max(0.05, wheels[k].WheelRadius);
            foreach (var (leg, wheel) in extra)
            {
                var copy = CopyLeg(prefab, legs[leg], log);
                if (copy == null) continue;
                var near = picks.First(p => p.Leg == leg);
                // (A wheel drawn higher than its neighbour, such as one under the tail, stays that much higher.)
                float higher = Mathf.Max(0, Foot(wheel) - Foot(near.Wheel));
                var by = root.TransformVector(new Vector3(at[wheel].x - (float)near.X, higher, at[wheel].z - at[near.Wheel].z));
                // Two legs side by side or one behind the other share the weight the one carried: each half as stiff, so the plane stands as it did.
                if (higher < 0.1f) { legs[leg].springRate *= 0.5f; legs[leg].dampingRate *= 0.5f; copy.Leg.springRate = legs[leg].springRate; copy.Leg.dampingRate = legs[leg].dampingRate; }
                LegRoot(root, copy.Leg.transform).position += by;
                foreach (var aim in copy.Aims) aim.position += by;
                float size = (float)GearMatch.CopySize(wheels[wheel].WheelRadius, copy.Leg.wheelRadius, higher);
                if (size < 0.95f)
                {
                    // Smaller about its wheel, which stays where the design has it: the game measures the rest from the leg's own points.
                    var own = LegRoot(root, copy.Leg.transform);
                    Vector3 Hub() => (copy.Leg.wheels != null && copy.Leg.wheels.Length > 0 && copy.Leg.wheels[0] != null ? copy.Leg.wheels[0] : copy.Leg.castPoint != null ? copy.Leg.castPoint : own).position;
                    var hub = Hub();
                    own.localScale *= size; own.position += hub - Hub();
                    foreach (var aim in copy.Aims) aim.position = hub + (aim.position - hub) * size;
                    copy.Leg.suspensionTravel *= size; copy.Leg.wheelRadius *= size;
                    log.Add($"{copy.Leg.name} at {size:0.00} of its size, for a wheel of {wheels[wheel].WheelRadius:0.00} m");
                }
                if (steers) copy.Leg.steering = wheels[wheel].Steerable;
                if (brakes) copy.Leg.braked = wheels[wheel].Brakes;
                made.Add((legs[leg], copy.Leg));
                log.Add($"{copy.Leg.name} at {at[wheel].x:0.0},{at[wheel].z:0.0} like {legs[leg].name}");
            }
            LegDrag(prefab, made);
            notes.Add($"more legs: {made.Count} of {extra.Count} made [{string.Join("; ", log)}]");
            return made.Count;
        }
    }
}
