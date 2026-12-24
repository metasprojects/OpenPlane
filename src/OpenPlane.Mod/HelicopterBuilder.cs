using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using UnityEngine;

namespace OpenPlane.Mod
{
    /// <summary>
    /// Helicopters, stage A (the helicopter update; off unless [Experimental] Helicopters is on): a helicopter design built on
    /// a stock helicopter (the SAH-46 Chicane or the UH-90 Ibis). Its body, paint, cockpit, mass, fuel and weapons are its own,
    /// as for planes; the stock rotor system stays (the game's blade-by-blade rotor physics, hover assist and AI fly it), moved
    /// to the design's rotor hub, resized to its radius and retuned to its speed, travel and power; the tail rotor or ducted fan
    /// moves to the design's tail. Everything here waits for the first PC spike: each change is logged with its before and
    /// after values so the run shows what the game does with it.
    /// </summary>
    internal static partial class PlaneBuilder
    {
        /// <summary>A stock aircraft with a rotor: what a helicopter design can be built on.</summary>
        internal static bool IsHelicopterDonor(AircraftDefinition? d)
            => d?.unitPrefab != null && d.unitPrefab.GetComponentInChildren<RotorShaft>(true) != null;

        /// <summary>The helicopter's steps (instead of the plane's wings, lift, control surfaces and jet engines).</summary>
        private static void ApplyHelicopter(AircraftDefinition def, AircraftDefinition donor, GameObject prefab, Aircraft? aircraft, AircraftDesign design,
                                            List<MeshData> meshes, FlightReport flight, Vector3 offset, Func<double[], Vector3> toRoot, float massRatio, Vector3 stockCg, Vector3 loadedCg, List<string> notes)
        {
            Step("skin", notes, () => HideSkinAndDraw(def, prefab, aircraft, design, meshes, offset, notes));
            Step("rotors", notes, () => FitRotors(prefab, design, flight, toRoot, massRatio, stockCg, loadedCg, notes));
            Step("mass", notes, () => SetMass(def, donor, prefab, flight, notes));
            Step("fuel", notes, () => ScaleFuel(prefab, flight, notes));
            Step("weapons", notes, () => FitWeapons(def, donor, prefab, design, flight, meshes, toRoot, null, notes));
            Step("landing gear", notes, () => FitOwnGear(def, prefab, design, meshes, flight, toRoot, loadedCg, stockCg, notes));
            Step("stock pieces", notes, () => { var pass = _stockPiecesPass; _stockPiecesPass = null; pass?.Invoke(); });
            // Last: the steps above know each part's centre by its stock hit boxes.
            Step("hit boxes", notes, () => HelicopterHitBoxes(prefab, offset, notes));
            int mains = RotorLooks.Mains(design).Count;
            Change("It's a helicopter on the " + _donorName + "'s rotor system: " + (mains > 1
                ? $"its {mains} main rotors are drawn where you placed them, with your blades; one rotor system between them does the lifting."
                : "its rotor is moved to your hub, resized to your rotor and drawn with your number of blades."));
        }

        /// <summary>
        /// Moves and resizes the stock rotor system so it flies the design as well as it flies the stock helicopter. Every force scales
        /// together (weight ratio m, radius ratio k, tip speed ratio v): the blades lift m times as much at the same angle, bend as far as
        /// the stock ones do, and the engines, gearbox and tail rotor get the power and torque that takes. The stick's travel and the
        /// turning direction stay the stock helicopter's: its stability system and tail rotor are tuned for them.
        /// </summary>
        private static void FitRotors(GameObject prefab, AircraftDesign design, FlightReport flight, Func<double[], Vector3> toRoot, float m, Vector3 stockCg, Vector3 cg, List<string> notes)
        {
            var root = prefab.transform;
            var shafts = prefab.GetComponentsInChildren<RotorShaft>(true).Where(s => s != null).OrderByDescending(s => s.hubRadius + s.bladeLength).ToList();
            var mains = RotorLooks.Mains(design);
            var tails = (design.Rotors ?? new List<RotorDef>()).Where(r => r != null && r.Role != RotorDef.Main).ToList();
            if (shafts.Count == 0 || mains.Count == 0) { notes.Add("rotors: nothing to fit"); return; }
            var log = new List<string>();
            Vector3 At(Transform t) => root.InverseTransformPoint(t.position);

            var first = shafts[0]; var want = mains[0];
            float stockRadius = first.hubRadius + first.bladeLength;
            float k = stockRadius > 0.1f ? Mathf.Clamp((float)want.RadiusM / stockRadius, 0.3f, 3f) : 1f;
            // The blades' tip speed stays near the stock one, which their drag and the game's rotor sounds are made for.
            float v = want.Rpm > 0 ? Mathf.Clamp((float)(want.Rpm / first.nominalRPM) * k, 0.8f, 1.25f) : 1f;
            float w = v / k, lift = m / (v * v), torque = m * k;
            double margin = flight.Hover != null && flight.Hover.PowerMargin > 0 ? flight.Hover.PowerMargin : 1.3;
            float power = m * v * Mathf.Clamp((float)(margin / 1.3), 0.8f, 1.5f);

            var before = At(first.transform);
            // Two rotors lift as one, midway between them.
            var middle = Enumerable.Range(0, 3).Select(i => mains.Average(r => r.Position[i])).ToArray();
            var hub = toRoot(middle);
            // Never lower than the stock hub: lower, the blades strike the body. And over the balance point as on the stock helicopter:
            // a rotor pulling well in front of or behind it uses up the stick to stay level.
            hub.y = Mathf.Max(hub.y, before.y);
            float level = cg.z + (before.z - stockCg.z);
            const float reachZ = (float)Helicopter.MastReachM;
            if (Mathf.Abs(hub.z - level) > reachZ)
            {
                Change($"Its main rotor sits {Mathf.Abs(hub.z - level):0.0} m {(hub.z > level ? "in front of" : "behind")} the balance point; in the game it is moved over it so the helicopter hangs level.");
                hub.z = Mathf.Clamp(hub.z, level - reachZ, level + reachZ);
            }
            // A mast reaches from the body up to wherever each rotor's hub ended up.
            var places = mains.Select(r => toRoot(r.Position) + hub - toRoot(middle)).ToList();
            for (int i = 0; i < mains.Count; i++)
            {
                var mast = prefab.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == HelicopterVisuals.Mast + " " + (i + 1));
                if (mast == null) continue;
                // (Its foot already stands where the body is under the hub.)
                float foot = root.InverseTransformPoint(mast.position).y;
                mast.position = root.TransformPoint(new Vector3(places[i].x, foot, places[i].z));
                mast.localScale = new Vector3(1, Mathf.Max(0.1f, places[i].y - foot), 1);
            }
            var move = root.TransformVector(hub - before);
            // A coaxial stock helicopter's rotors share one mast and cancel each other's torque: they move and grow as one.
            var ours = new List<RotorShaft>();
            foreach (var s in shafts)
            {
                var at = At(s.transform);
                bool mate = s == first || new Vector2(at.x - before.x, at.z - before.z).magnitude < 1.5f;
                if (!mate) { log.Add($"shaft {s.name} at ({at.x:0.0},{at.y:0.0},{at.z:0.0}) left alone"); continue; }
                ours.Add(s);
                s.transform.position += move + root.TransformVector(Vector3.up * (at.y - before.y) * (k - 1f));
                var hubT = s.hubRotator != null ? s.hubRotator : s.transform;
                hubT.localScale *= k;
                s.bladeLength *= k; s.hubRadius *= k;
                s.liftNumber *= lift; s.dragBase *= lift; s.dragExponent *= lift;
                s.bladeMass *= m / (w * w * k);
                s.flapSpringUp *= torque; s.flapSpringDown *= torque; s.flapDamp *= torque / w;
                s.nominalRPM *= w; s.nominalPower *= power;
                s.torqueLimit *= torque * Mathf.Max(1f, power / (m * v)); s.shaftFriction *= torque;
            }
            log.Add($"{shafts.Count} shafts, hub ({before.x:0.0},{before.y:0.0},{before.z:0.0})->({hub.x:0.0},{hub.y:0.0},{hub.z:0.0}), radius {stockRadius:0.00} m x{k:0.00}, rpm x{w:0.00}, weight x{m:0.00}, power x{power:0.00}, balance point z {cg.z:0.00}");
            try { log.Add(RotorLooks.Draw(prefab, prefab.GetComponent<Aircraft>(), ours, mains, places)); }
            catch (Exception e) { log.Add("your rotors could not be drawn, the stock ones show: " + e.Message); }

            // The engines feed the rotors through the gearbox: what they give grows with what it takes.
            foreach (var e in prefab.GetComponentsInChildren<TurbineEngine>(true)) { e.maxPower *= power; e.maxFuelConsumption *= power; }

            // The tail rotor (a fan driven by the main shaft; other fans push the helicopter forward and only grow with it).
            var filter = prefab.GetComponentInChildren<HeloControlsFilter>(true);
            foreach (var f in prefab.GetComponentsInChildren<DuctedFan>(true).Where(f => f != null))
            {
                if (f.rotorShaft == null) { f.area *= Mathf.Sqrt(m); f.nominalPower *= power; f.maxPower *= power; log.Add($"pusher fan {f.name} x{power:0.00}"); continue; }
                float reach = 1f, area = 1f;
                if (tails.Count > 0)
                {
                    var r = tails[0];
                    var t = f.thrustVector != null ? f.thrustVector : f.transform;
                    var was = At(t);
                    var at = toRoot(r.Position);
                    float oldArm = stockCg.z - was.z, newArm = cg.z - at.z;
                    if (oldArm > 0.5f && newArm > 0.5f)
                    {
                        reach = newArm / oldArm;
                        var delta = root.TransformVector(at - was);
                        // The fan's pieces move together: its thrust point, its spinning visual and the fan itself.
                        foreach (var tr in new[] { f.transform, f.thrustVector, f.rotator }.Where(x => x != null).Distinct())
                            if (tr != f.transform && tr!.IsChildOf(f.transform)) continue; else tr!.position += delta;
                    }
                    if (r.RadiusM > 0.1 && f.area > 0) area = Mathf.Clamp((float)(Math.PI * r.RadiusM * r.RadiusM) / f.area, 0.5f, 1.5f);
                }
                // It has to hold the main rotor's torque at its new distance; the stability system works out how much from that distance.
                float force = torque * Mathf.Max(1f, power / (m * v)) / reach;
                f.area *= area; f.yawCoef *= force; f.minThrust *= force;
                float fanPower = Mathf.Sqrt(force * force * force / area);
                f.nominalPower *= fanPower; f.maxPower *= fanPower;
                if (f.maxRPM > 0) { f.maxRPM *= w; }
                if (filter != null && filter.tailRotor == f) filter.tailRotorDist *= reach;
                log.Add($"tail {f.name}: arm x{reach:0.00}, push x{force:0.00}, area x{area:0.00}, power x{fanPower:0.00}");
            }
            notes.Add("rotors: " + string.Join("; ", log));
        }
    }

    /// <summary>
    /// A resized rotor: the game puts each blade's tip a blade length out from the hub inside the hub, which is scaled with the
    /// rotor, so the size counted twice (a rotor 1.3 times as big hit things 1.7 times as far out), and measures the hub without it.
    /// </summary>
    [HarmonyLib.HarmonyPatch(typeof(SwashRotor), nameof(SwashRotor.Setup))]
    internal static class RotorTipPatch
    {
        private static void Postfix(SwashRotor __instance, RotorShaft __0)
        {
            try
            {
                if (__0 == null || !(__0.aircraft?.definition is AircraftDefinition def) || Registry.Find(def) == null) return;
                float scale = __instance.span.lossyScale.z;
                if (!(scale > 0.05f) || Mathf.Abs(scale - 1f) < 0.001f) return;
                __instance.tip.localPosition /= scale;
                __instance.hubRadius *= scale;
            }
            catch (Exception e) { Plugin.Log.LogWarning("rotor tip skipped: " + e.Message); }
        }
    }
}
