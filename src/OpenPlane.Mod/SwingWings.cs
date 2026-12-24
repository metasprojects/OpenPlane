using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using UnityEngine;

namespace OpenPlane.Mod
{
    /// <summary>
    /// Swing wings on the own airframe, the way the game's own swing wing bomber has them: the wing's inner piece hangs on a sprung
    /// hinge at the design's pivot instead of a fixed joint, and the game's controller sweeps it by speed, or by the pilot's lever
    /// (the same one that works reverse thrust and nozzles on other planes). Everything on the wing sweeps with it.
    /// </summary>
    internal static partial class PlaneBuilder
    {
        /// <summary>Marks the pieces that turn: the first piece of a panel with a pivot, unless it hangs on another one that turns.</summary>
        private static void FindSwingRoots(OwnPlan plan, AircraftDesign design)
        {
            bool Swings(OwnPart? p) => p != null && !p.Vertical && design.Wings[p.Wing].Swing is SwingDef s && s.SweptDeg > 0.5;
            foreach (var p in plan.Parts) p.SwingRoot = p.Surface < 0 && !p.Moving && Swings(p) && !Swings(p.Parent);
        }

        private static bool Hangs(OwnPart x, OwnPart top) { for (var q = x; q != null; q = q.Parent) if (q == top) return true; return false; }

        private static void FitSwingWings(AircraftDefinition def, GameObject prefab, Aircraft aircraft, AircraftDesign design, FlightReport flight,
                                          List<OwnPart> built, Func<Vector3, Vector3> toWorld, AudioClip? jointSound, List<string> notes)
        {
            var roots = built.Where(b => b.SwingRoot).ToList();
            if (roots.Count == 0) return;
            var root = prefab.transform;
            try
            {
                var stock = Encyclopedia.i.aircraft.Where(a => a != null && a.unitPrefab != null && !PlaneSystems.Signatures.ContainsKey(a))
                                      .Select(a => a.unitPrefab.GetComponent<SwingWingController>()).FirstOrDefault(c => c != null && c.rotators != null && c.rotators.Length > 0);
                var from = stock?.rotators.FirstOrDefault(r => r != null && r.part != null && r.anchor != null);
                if (stock == null || from == null) throw new InvalidOperationException("the game has no swing wing to copy the hinge from");

                // The stock hinge's spring is for its own wing: ours is as much stiffer or softer as the wing is harder to turn (its
                // weight, or the air's pull on it, whichever asks for more).
                (double inertia, double air) Turning(IEnumerable<(Vector3 at, double kg, double m2)> pieces, Vector3 pivot)
                {
                    double i = 0, a = 0;
                    foreach (var (at, kg, m2) in pieces) { double d = Math.Max(0.3, (at - pivot).magnitude); i += kg * d * d; a += m2 * d; }
                    return (Math.Max(1, i), Math.Max(0.01, a));
                }
                var theirs = Turning(from.part.GetComponentsInChildren<AeroPart>(true).Select(p => (PartCentreWorld(p), (double)p.mass, (double)p.wingArea)), from.anchor.position);
                double stockDrag = stock.rotators.Where(r => r?.sweepAeroProperties != null).SelectMany(r => r.sweepAeroProperties).Sum(s => (double)s.swingDragChange)
                                   / Math.Max(0.01, stock.GetComponentsInChildren<AeroPart>(true).Sum(p => (double)Mathf.Max(0, p.dragArea)));

                // Swept back, a wing makes less lift: a shorter span and the air meeting it at an angle. The game measures the angle of
                // attack in the wing's own frame but takes the full speed, so the area gives way as the wing sweeps to make up for it.
                var swept = OplanePackageCopy(design);
                for (int i = 0; i < swept.Wings.Count; i++) { swept.Wings[i] = SwingWing.Swept(swept.Wings[i], 1); swept.Wings[i].Swing = null; }
                var back = FlightModel.Analyze(swept, new List<MeshData>());

                var rotators = new List<SwingWingController.RotatorInput>();
                foreach (var r in roots)
                {
                    var s = design.Wings[r.Wing].Swing!;
                    var anchor = r.SwingAnchor!;
                    var mine = built.Where(b => b.Part != null && Hangs(b, r)).ToList();
                    var ours = Turning(mine.Select(b => (toWorld(b.LiftPoint), b.Mass + b.FuelKg + b.StoresKg, b.LiftArea)), anchor.position);
                    double k = Math.Max(0.02, Math.Min(20, Math.Max(ours.inertia / theirs.inertia, ours.air / theirs.air))) * Math.Max(1, from.connectedParts?.Length ?? 1);
                    double slope0 = flight.WingAero.FirstOrDefault(w => w.Wing == r.Wing)?.LiftSlope ?? 0, slope1 = back.WingAero.FirstOrDefault(w => w.Wing == r.Wing)?.LiftSlope ?? 0;
                    double keep = Math.Cos(s.SweptDeg * Math.PI / 180) * (slope0 > 0 && slope1 > 0 ? Math.Min(1, slope1 / slope0) : 1);
                    var aero = mine.Select(b => new SwingWingController.RotatorInput.SweepAeroProperties { part = b.Part!, swingAreaChange = (float)(b.LiftArea * (keep - 1)) }).ToList();
                    // The bomber slips through the air easier with its wings back; ours by the same share of its drag.
                    var holder = r.SwingHolder!;
                    if (stockDrag < 0)
                        aero.Add(new SwingWingController.RotatorInput.SweepAeroProperties { part = holder, swingDragChange = (float)Math.Max(-0.6 * holder.dragArea / roots.Count(x => x.SwingHolder == holder),
                            stockDrag / roots.Count * prefab.GetComponentsInChildren<AeroPart>(true).Sum(p => (double)Mathf.Max(0, p.dragArea))) });

                    // Stores under the wing keep pointing ahead as it sweeps.
                    var swivels = new List<Transform>();
                    foreach (var hp in (prefab.GetComponentInChildren<WeaponManager>(true)?.hardpointSets ?? new HardpointSet[0]).Where(x => x?.hardpoints != null).SelectMany(x => x.hardpoints))
                    {
                        if (hp?.transform == null || !mine.Any(b => b.Part == hp.part)) continue;
                        var swivel = new GameObject("OpenPlane swivel").transform;
                        swivel.SetParent(hp.part.transform, false);
                        swivel.SetPositionAndRotation(hp.transform.position, anchor.rotation);
                        foreach (var pylon in PylonRenderers(hp)) if (!pylon.transform.IsChildOf(hp.transform) && pylon.GetComponent<UnitPart>() == null) pylon.transform.SetParent(swivel, true);
                        hp.transform.SetParent(swivel, true);
                        swivels.Add(swivel);
                    }
                    rotators.Add(new SwingWingController.RotatorInput
                    {
                        part = r.Part!, criticalParts = new[] { r.Part! }, anchor = anchor, counterRotators = swivels.ToArray(), connectedParts = new[] { holder },
                        solverIterations = Mathf.Max(12, from.solverIterations), minAngle = 0, maxAngle = (float)s.SweptDeg,
                        rotationSpeed = from.rotationSpeed > 0.1f ? from.rotationSpeed : 8f, customAxis1Factor = from.customAxis1Factor,
                        spring = (float)(from.spring * k), damp = (float)(from.damp * k), breakStrength = (float)Math.Max(r.JointForce, r.JointTorque), currentAngle = 0,
                        damageTolerance = from.damageTolerance, sweepAeroProperties = aero.ToArray(),
                    });
                    notes.Add($"swing wing {r.Name}: {s.SweptDeg:0} deg about ({s.Pivot[0]:0.0},{s.Pivot[2]:0.0}), {mine.Count} pieces, {swivels.Count} stations, " +
                              $"spring {from.spring * k:0} ({k:0.00} x stock), {from.rotationSpeed:0.0} deg/s, lift x{keep:0.00} swept, break {Math.Max(r.JointForce, r.JointTorque) / 1000:0} kN(m)");
                }

                // On the game's swing wing bomber the stock wings hang on that controller's hinges alone: it is ours now, so they get
                // fixed joints (they are switched off, but loose they would fall away as broken-off parts).
                foreach (var old in prefab.GetComponentsInChildren<SwingWingController>(true).SelectMany(x => x.rotators ?? new SwingWingController.RotatorInput[0]))
                {
                    var held = old?.connectedParts?.FirstOrDefault(p => p != null);
                    if (old?.part == null || held == null || (old.part.joints?.Length ?? 0) > 0) continue;
                    old.part.joints = new[] { new PartJoint { connectedPart = held, solverIterations = FixedJointSteps, breakSound = jointSound, breakForce = 500000f, breakTorque = 500000f } };
                }
                var c = prefab.GetComponent<SwingWingController>() ?? prefab.AddComponent<SwingWingController>();
                foreach (var other in prefab.GetComponentsInChildren<SwingWingController>(true)) if (other != c) UnityEngine.Object.DestroyImmediate(other);
                var first = design.Wings[roots[0].Wing].Swing!;
                bool manual = first.Mode == SwingDef.Manual;
                c.aircraft = aircraft;
                c.rotators = rotators.ToArray();
                // The stick no longer moves the flaps while the wings are back (they still come down with the gear, as on the game's own).
                c.lockingControlSurfaces = built.Where(b => b.Part != null && roots.Any(r => Hangs(b, r))).SelectMany(b => b.Part!.GetComponents<ControlSurface>()).Where(x => x.flap).ToArray();
                // "The pilot sweeps them": the automatic speeds are out of reach, so the wings stay forward until the lever moves.
                c.forwardMach = manual ? 8f : (float)Math.Max(0.05, first.ForwardMach);
                c.sweptMach = manual ? 9f : (float)Math.Max(first.ForwardMach + 0.05, first.SweptMach);
                c.axisRemapLower = 0f; c.axisRemapUpper = 1f;
                c.displayAngleMin = (float)SwingWing.LeadingEdgeSweepDeg(design.Wings[roots[0].Wing]);
                c.displayAngleMax = c.displayAngleMin + (float)first.SweptDeg;
                c.showHUDStatus = true;
                c.swingSound = stock.swingSound; c.volumeMultiplier = stock.volumeMultiplier; c.volumePitchMinMax = stock.volumePitchMinMax;

                // A stock plane that works its nozzles or reversers with the same lever keeps the lever; the wings go by speed alone.
                bool leverTaken = prefab.GetComponentsInChildren<Turbofan>(true).Any(f => f.reverseThrustEfficiency > 0) || prefab.GetComponentInChildren<DuctedThrustSystem>(true) != null
                                  || prefab.GetComponentInChildren<TiltWingController>(true) != null || prefab.GetComponentInChildren<SwivelDuctSystem>(true) != null;
                var helper = prefab.GetComponent<SwingBySpeed>() ?? prefab.AddComponent<SwingBySpeed>();
                helper.Controller = c;
                helper.Roots = roots.Select(r => r.Part!).ToArray();
                helper.Strength = roots.Select(r => (float)((r.JointForce + r.JointTorque) / 10)).ToArray();
                helper.Drive = leverTaken;
                c.enabled = !leverTaken;
                if (leverTaken && manual) { c.forwardMach = 0.6f; c.sweptMach = 0.9f; }

                Change($"Its wings swing: {c.displayAngleMin:0}° to {c.displayAngleMax:0}° of sweep, " +
                       (leverTaken ? $"by speed (Mach {c.forwardMach:0.0#} to {c.sweptMach:0.0#}); the lever that sweeps wings already works this stock plane's nozzles or reversers."
                        : manual ? "with the lever that works reverse thrust and nozzles on other planes (Custom Axis 1)."
                                 : $"by themselves between Mach {c.forwardMach:0.0#} and {c.sweptMach:0.0#}, or with the Custom Axis 1 lever."));
            }
            catch (Exception e)
            {
                // Never a wing without a joint: it stays forward, fixed, as a normal one.
                foreach (var r in roots)
                    r.Part!.joints = new[] { new PartJoint { connectedPart = r.SwingHolder, solverIterations = FixedJointSteps, breakSound = jointSound, breakForce = (float)(r.JointForce / 10), breakTorque = (float)(r.JointTorque / 10) } };
                foreach (var c in prefab.GetComponents<SwingBySpeed>()) UnityEngine.Object.DestroyImmediate(c);
                notes.Add("swing wings FAILED, fixed forward: " + e.Message);
                Plugin.Log.LogWarning($"PlaneBuilder swing wings: {e}");
                Warn("Its swing wings stay forward in the game: the hinge could not be set up.");
            }
        }

        private static AircraftDesign OplanePackageCopy(AircraftDesign d) => OplanePackage.FromJson<AircraftDesign>(OplanePackage.ToJson(d));

        /// <summary>The hinge a swing wing turns on: a fixed mount on the part that holds the wing, with the game's turning anchor in it.
        /// Its z axis is the hinge: up on the right side and down on the left, so both wingtips go back for a positive angle.</summary>
        private static Transform SwingMount(AeroPart holder, Transform root, Vector3 at, bool right)
        {
            var mount = new GameObject("OpenPlane swing pivot").transform;
            mount.SetParent(holder.transform, false);
            mount.SetPositionAndRotation(at, root.rotation * Quaternion.LookRotation(right ? Vector3.up : Vector3.down, Vector3.forward));
            var anchor = new GameObject("anchor").transform;
            anchor.SetParent(mount, false);
            return anchor;
        }
    }

    /// <summary>
    /// Sweeps the wings by speed on planes whose lever does something else, and gives swinging wings the strength the game reads from
    /// a fixed joint (they have none, so in the simple physics of distant planes any blast nearby would take the wing off).
    /// </summary>
    internal sealed class SwingBySpeed : MonoBehaviour
    {
        public SwingWingController? Controller;
        public AeroPart[] Roots = new AeroPart[0];
        public float[] Strength = new float[0];
        public bool Drive;
        private Aircraft? _plane;

        private void Start()
        {
            _plane = GetComponent<Aircraft>();
            Hold();
        }

        /// <summary>The game works the strength out again from the fixed joints after every hit, and finds none here.</summary>
        private void Hold()
        {
            for (int i = 0; i < Roots.Length && i < Strength.Length; i++)
                if (Roots[i] != null && Roots[i].attachInfo.Strength <= 0) Roots[i].attachInfo.Strength = Strength[i];
        }

        private void FixedUpdate()
        {
            Hold();
            if (!Drive || Controller == null || _plane == null || Controller.rotators == null) return;
            float mach = _plane.speed / LevelInfo.GetSpeedOfSound(_plane.GlobalPosition().y);
            float swept = Mathf.InverseLerp(Controller.forwardMach, Controller.sweptMach, mach);
            foreach (var r in Controller.rotators) r.Animate(swept, out _);
        }
    }
}
