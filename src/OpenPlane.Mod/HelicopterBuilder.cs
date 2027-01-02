using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using UnityEngine;

namespace OpenPlane.Mod
{
    /// <summary>
    /// Helicopters, stage A (can be switched off: [Planes] Helicopters): a helicopter design built on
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
            Step("surfaces", notes, () => FitSurfaces(prefab, massRatio, notes));
            Step("mass", notes, () => SetMass(def, donor, prefab, flight, notes));
            Step("fuel", notes, () => ScaleFuel(prefab, flight, notes));
            Step("built-in gun", notes, () => HelicopterGun(prefab, design, massRatio, notes));
            Step("weapons", notes, () => FitWeapons(def, donor, prefab, design, flight, meshes, toRoot, null, notes));
            Step("landing gear", notes, () => FitOwnGear(def, prefab, design, meshes, flight, toRoot, loadedCg, stockCg, notes));
            Step("standing", notes, () => StandsOnItsFeet(prefab, flight, loadedCg, notes));
            Step("stock pieces", notes, () => { var pass = _stockPiecesPass; _stockPiecesPass = null; pass?.Invoke(); });
            // Last: the steps above know each part's centre by its stock hit boxes.
            Step("hit boxes", notes, () => HelicopterHitBoxes(prefab, offset, notes));
            int mains = RotorLooks.Mains(design).Count;
            bool each = prefab.GetComponent<RotorPairRig>() != null;
            Change("It's a helicopter on the " + _donorName + "'s rotor system: " + (mains > 1
                ? each ? $"its {(mains == 2 ? "two" : mains.ToString())} main rotors each lift where you placed them, at your size and with your blades, turning {(mains == 2 ? "opposite ways" : "so that their torques cancel")}."
                       : $"its {mains} main rotors are drawn where you placed them, but the {_donorName} has one rotor shaft, which lifts for both. Build it on the UH-90 Ibis and each lifts for itself."
                : "its rotor is moved to your hub, resized to your rotor and drawn with your number of blades."));
        }

        /// <summary>
        /// The stock helicopter's lifting surfaces (tailplane, fin, stub wings) by the weight, as its rotors are. At their full size under a lighter helicopter the
        /// tailplane, which pushes the nose down at speed, was stronger than its weaker rotor could hold: it hovered well and tumbled in forward flight.
        /// </summary>
        private static void FitSurfaces(GameObject prefab, float m, List<string> notes)
        {
            if (!(m > 0.05f && m < 20f) || Mathf.Abs(m - 1f) < 0.01f) return;
            float before = 0;
            foreach (var p in prefab.GetComponentsInChildren<AeroPart>(true)) { float a = p.GetWingArea(); if (a > 0) { before += a; p.SetWingArea(a * m); } }
            notes.Add($"surfaces: {before:0.0} -> {before * m:0.0} m2, by the weight");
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
            // Two rotors or more: a shaft each. One rotor: everything below, as it always was.
            var balance = Enumerable.Range(0, 3).Select(i => (double)(cg - toRoot(new double[3]))[i]).ToArray();
            if (shafts.Count > 1 && RotorSet.Of(mains, balance, shafts[0].hubRadius + shafts[0].bladeLength) is RotorSet set && ShaftToCopy(shafts, notes) != null)
            {
                FitRotorShafts(prefab, design, flight, toRoot, m, cg, shafts, mains, Group(set, mains, balance), notes);
                return;
            }
            if (shafts.Count > 1 && RotorPair.Of(mains, balance, shafts[0].hubRadius + shafts[0].bladeLength) is RotorPair pair)
            {
                FitRotorShafts(prefab, design, flight, toRoot, m, cg, shafts, mains, Group(pair), notes);
                return;
            }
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
                SetBlades(prefab, s, want.Blades, log);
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
            try { log.Add(RotorLooks.Draw(prefab, prefab.GetComponent<Aircraft>(), ours, mains, places, DesignMaterials.PaintOf(design))); }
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
                        // The stock fin and tailplane hang on the fan's part. They go back or forth with the tail, but not sideways or up with a tail rotor
                        // on the side of a fin: 0.4 m off the middle they rolled the helicopter at speed until the stick was at its stop, and the game's
                        // pilot takes the collective away while it is.
                        var surfaces = f.transform.GetComponentsInChildren<AeroPart>(true).Where(p => p != null && p.transform != f.transform && p.GetComponent<DuctedFan>() == null
                                                                                                   && (f.rotator == null || !p.transform.IsChildOf(f.rotator))).ToList();
                        var stood = surfaces.Select(p => p.transform.position + root.TransformVector(new Vector3(0, 0, at.z - was.z))).ToList();
                        // The fan's pieces move together: its thrust point, its spinning visual and the fan itself.
                        foreach (var tr in new[] { f.transform, f.thrustVector, f.rotator }.Where(x => x != null).Distinct())
                            if (tr != f.transform && tr!.IsChildOf(f.transform)) continue; else tr!.position += delta;
                        // (A parent comes before its children in this list.)
                        for (int i = 0; i < surfaces.Count; i++) surfaces[i].transform.position = stood[i];
                        if (surfaces.Count > 0) log.Add($"{surfaces.Count} tail surfaces kept in the middle ({string.Join(", ", surfaces.Select(p => p.name))})");
                        // It pushes as high over the balance point as the stock one, whatever height it is drawn at: 1.6 m higher, as on a fin, every push to the side
                        // also rolled the helicopter, against the stick, and the game's stabiliser and pilot, tuned on the stock one, lost it within two seconds.
                        if (f.thrustVector != null)
                        {
                            var push = new GameObject("OpenPlane tail push").transform;
                            push.SetParent(f.transform, false);
                            push.rotation = f.thrustVector.rotation;
                            push.position = root.TransformPoint(new Vector3(was.x, cg.y + (was.y - stockCg.y), at.z));
                            f.thrustVector = push;
                            log.Add($"tail push {at.y - cg.y:0.0} -> {was.y - stockCg.y:0.0} m over the balance point");
                        }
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

    /// <summary>
    /// A blade that touches its own helicopter. In the game any touch takes half the rotor's drive for good, so two end the flight; the stock helicopters' blades
    /// never reach their own hit boxes, however far they bend in a hard turn. A design's may (a low mast, a tall cowling), and lost its rotor in the air with nothing
    /// near it. So its own body doesn't count; the ground, water, other things and its own broken-off parts do.
    /// </summary>
    [HarmonyLib.HarmonyPatch(typeof(SwashRotor), nameof(SwashRotor.CheckCollisions))]
    internal static class OwnBodyStrikePatch
    {
        private static readonly RaycastHit[] _hits = new RaycastHit[16];
        private static readonly HashSet<string> _said = new HashSet<string>();

        private static bool Prefix(SwashRotor __instance, ref bool __result)
        {
            try
            {
                var aircraft = __instance.aircraft; var span = __instance.span;
                if (aircraft == null || span == null || !(aircraft.definition is AircraftDefinition def)) return true;
                bool ours = Registry.Find(def) != null;
                if (!ours && aircraft.GetComponent<OwnAirframeDiagnostics>() == null) return true;
                int mask = ~((int)PhysicsLayers.ExclusionZonesMask | (int)PhysicsLayers.IgnoreCollisionsMask | (int)PhysicsLayers.MusicAreaMask);
                int n = Physics.RaycastNonAlloc(span.position, span.forward, _hits, __instance.length, mask);
                string? own = null;
                for (int i = 0; i < n; i++)
                {
                    var part = _hits[i].collider.GetComponentInParent<UnitPart>();
                    if (part == null || part.parentUnit != aircraft || part.IsDetached()) return true;
                    own = part.name + "/" + _hits[i].collider.name;
                }
                if (own == null) return true;
                if (_said.Count < 200 && _said.Add(def.unitName + own))
                    Plugin.Log.LogInfo($"  {def.unitName}: a blade bent {__instance.flapAngle * Mathf.Rad2Deg:0.0} degrees touched its own {own}" + (ours ? "; that doesn't count" : ""));
                if (!ours || Datum.WaterPlane().Raycast(new Ray(span.position, span.forward), out float enter) && enter > 0 && enter < __instance.length) return true;
                __result = false;
                return false;
            }
            catch (Exception e) { if (_said.Add("failed")) Plugin.Log.LogWarning("blade check skipped: " + e.Message); return true; }
        }
    }
}
