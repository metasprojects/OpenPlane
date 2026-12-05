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
    /// a stock helicopter (the SAH-46 Chicane or the UH-80 Ibis). Its body, paint, cockpit, mass, fuel and weapons are its own,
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
                                            List<MeshData> meshes, FlightReport flight, Vector3 offset, Func<double[], Vector3> toRoot, float massRatio, List<string> notes)
        {
            Step("skin", notes, () => HideSkinAndDraw(prefab, aircraft, design, meshes, offset, notes));
            Step("rotors", notes, () => FitRotors(prefab, design, flight, toRoot, massRatio, notes));
            Step("mass", notes, () => SetMass(def, donor, prefab, flight, notes));
            Step("fuel", notes, () => ScaleFuel(prefab, flight, notes));
            Step("weapons", notes, () => FitWeapons(def, donor, prefab, design, flight, meshes, toRoot, null, notes));
            Step("stock pieces", notes, () => { var pass = _stockPiecesPass; _stockPiecesPass = null; pass?.Invoke(); });
            Change("It's a helicopter on the " + _donorName + "'s rotor system: its rotor is moved to your hub and resized to your rotor; blade count, coaxial and tandem rotors come in a later update.");
        }

        /// <summary>
        /// Moves and retunes the stock rotors: the main rotor shafts (largest design main rotors first) to the design's hubs,
        /// their blades resized to its radius (blade length and the hub scaled), its rotor speed, cyclic and collective travel,
        /// turning direction and power (scaled with the weight, keeping the design's power margin); the tail rotor or ducted fan to
        /// the design's tail rotor (its area from the design's radius).
        /// </summary>
        private static void FitRotors(GameObject prefab, AircraftDesign design, FlightReport flight, Func<double[], Vector3> toRoot, float massRatio, List<string> notes)
        {
            var root = prefab.transform;
            // The largest rotor is the main rotor (the Ibis has two shafts; spike run 2026-12-05).
            var shafts = prefab.GetComponentsInChildren<RotorShaft>(true).Where(s => s != null).OrderByDescending(s => s.hubRadius + s.bladeLength).ToList();
            var mains = (design.Rotors ?? new List<RotorDef>()).Where(r => r?.Role == RotorDef.Main).OrderByDescending(r => r.RadiusM).ToList();
            var tails = (design.Rotors ?? new List<RotorDef>()).Where(r => r != null && r.Role != RotorDef.Main).ToList();
            var log = new List<string>();
            // Power: the design's margin over hover (Core's estimate) on the stock power scaled with the weight. A stock
            // helicopter hovers with some margin already; 1.3 is taken as the stock margin until the spike measures it.
            double margin = flight.Hover != null && flight.Hover.PowerMargin > 0 ? flight.Hover.PowerMargin : 1.3;
            float powerScale = Mathf.Clamp(massRatio * (float)(margin / 1.3), 0.3f, 4f);
            for (int i = 0; i < shafts.Count && i < mains.Count; i++)
            {
                var s = shafts[i];
                var r = mains[i];
                var t = s.transform;
                var before = root.InverseTransformPoint(t.position);
                var hub = toRoot(r.Position);
                // Never lower than the stock hub: lower, the blades strike the body (all three spike helicopters were lost).
                if (hub.y < before.y) hub.y = before.y;
                t.position = root.TransformPoint(hub);
                float stockRadius = s.hubRadius + s.bladeLength;
                float k = stockRadius > 0.1f ? Mathf.Clamp((float)r.RadiusM / stockRadius, 0.3f, 3f) : 1f;
                var hubT = s.hubRotator != null ? s.hubRotator : t;
                hubT.localScale = hubT.localScale * k;
                float oldLen = s.bladeLength, oldRpm = s.nominalRPM, oldPower = s.nominalPower;
                s.bladeLength *= k;
                s.hubRadius *= k;
                s.bladeMass *= k * k;   // a longer blade of the same make (chord scales too, roughly)
                if (r.Rpm > 0) s.nominalRPM = Mathf.Clamp((float)r.Rpm, oldRpm * 0.4f, oldRpm * 2.5f);
                if (r.CyclicDeg > 0) s.cyclicTravel = (float)r.CyclicDeg;
                if (r.CollectiveMaxDeg > r.CollectiveMinDeg) { s.collectiveTravel = (float)(r.CollectiveMaxDeg - r.CollectiveMinDeg); s.collectiveMin = (float)r.CollectiveMinDeg; }
                s.turnDirection = r.Direction == "cw" ? RotorShaft.TurnDirection.clockwise : RotorShaft.TurnDirection.anticlockwise;
                s.nominalPower = oldPower * powerScale;
                s.torqueLimit *= powerScale;
                log.Add($"main rotor {i}: hub ({before.x:0.0},{before.y:0.0},{before.z:0.0})->({hub.x:0.0},{hub.y:0.0},{hub.z:0.0}), radius {stockRadius:0.00}->{r.RadiusM:0.00} m (x{k:0.00}), " +
                        $"blade {oldLen:0.00}->{s.bladeLength:0.00} m, rpm {oldRpm:0}->{s.nominalRPM:0}, power {oldPower:0}->{s.nominalPower:0} (x{powerScale:0.00}), " +
                        $"cyclic {s.cyclicTravel:0.0}, collective {s.collectiveMin:0.0}+{s.collectiveTravel:0.0}, {s.turnDirection}, {s.rotors?.Length ?? 0} stock blades (design {r.Blades})");
            }
            if (mains.Count > shafts.Count) Change($"It has {mains.Count} main rotors; the {_donorName} has {shafts.Count}, so only {shafts.Count} turn{(shafts.Count == 1 ? "s" : "")} for now.");
            var fans = prefab.GetComponentsInChildren<DuctedFan>(true).Where(f => f != null).ToList();
            for (int i = 0; i < fans.Count && i < tails.Count; i++)
            {
                var f = fans[i];
                var r = tails[i];
                var t = f.thrustVector != null ? f.thrustVector : f.transform;
                var before = root.InverseTransformPoint(t.position);
                var at = root.TransformPoint(toRoot(r.Position));
                var delta = at - t.position;
                // The fan's pieces move together: its thrust point, its spinning visual and the fan itself.
                foreach (var tr in new[] { f.transform, f.thrustVector, f.rotator }.Where(x => x != null).Distinct())
                    if (tr != f.transform && tr!.IsChildOf(f.transform)) continue; else tr!.position += delta;
                float oldArea = f.area;
                float area = (float)(Math.PI * r.RadiusM * r.RadiusM);
                // Within half and one and a half times the stock area (2.8 times overpowered the yaw in the spike).
                if (area > 0.05f) f.area = Mathf.Clamp(area, oldArea * 0.5f, oldArea * 1.5f);
                f.nominalPower *= powerScale; f.maxPower *= powerScale;
                var atLocal = toRoot(r.Position);
                log.Add($"tail {r.Role} {i}: ({before.x:0.0},{before.y:0.0},{before.z:0.0})->({atLocal.x:0.0},{atLocal.y:0.0},{atLocal.z:0.0}), area {oldArea:0.00}->{f.area:0.00} m2");
            }
            notes.Add($"rotors: {shafts.Count} stock shafts, {fans.Count} stock fans; " + string.Join("; ", log));
        }
    }
}
