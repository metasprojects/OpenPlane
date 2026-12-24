using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using UnityEngine;

namespace OpenPlane.Mod
{
    /// <summary>
    /// Folding wings on the own airframe: the outer part's first piece hangs on a hinge along the chord instead of a fixed joint.
    /// In flight the hinge is locked; parked with the engines off it turns the outer part up, and everything on it goes along.
    /// </summary>
    internal static partial class PlaneBuilder
    {
        /// <summary>Marks the first piece of each folding part, when it hangs on another piece of its wing.</summary>
        private static void FindFoldRoots(OwnPlan plan, AircraftDesign design)
        {
            foreach (var p in plan.Parts)
                p.FoldRoot = design.Wings[p.Wing].FoldDeg.HasValue && p.Surface < 0 && !p.Moving && !p.Vertical && !p.SwingRoot && p.Parent != null && p.Parent.Wing != p.Wing;
        }

        /// <summary>The hinge: a mount fixed on the piece that holds the outer part, with the game's turning anchor in it (its z axis is the hinge).</summary>
        private static Transform FoldMount(AeroPart holder, Transform root, WingPanel outer, Func<Vector3, Vector3> toWorld)
        {
            var (at, axis) = WingFold.Hinge(outer);
            var mount = new GameObject("OpenPlane wing fold").transform;
            mount.SetParent(holder.transform, false);
            mount.SetPositionAndRotation(toWorld(V3(at.ToArray())), Quaternion.LookRotation(root.TransformDirection(V3(axis.ToArray())), root.TransformDirection(V3(outer.Up))));
            var anchor = new GameObject("anchor").transform;
            anchor.SetParent(mount, false);
            return anchor;
        }

        private static void FitFoldingWings(GameObject prefab, AircraftDesign design, List<OwnPart> built, Func<Vector3, Vector3> toWorld, AudioClip? jointSound, List<string> notes)
        {
            var roots = built.Where(b => b.FoldRoot && b.Part != null && b.SwingAnchor != null && b.SwingHolder != null).ToList();
            if (roots.Count == 0) return;
            try
            {
                // The game's own swing wing shows how stiff its hinges are for the weight they turn.
                var from = Encyclopedia.i.aircraft.Where(a => a != null && a.unitPrefab != null && !PlaneSystems.Signatures.ContainsKey(a))
                                    .Select(a => a.unitPrefab.GetComponent<SwingWingController>()).Where(c => c != null && c.rotators != null)
                                    .SelectMany(c => c.rotators).FirstOrDefault(r => r != null && r.part != null && r.anchor != null);
                if (from == null) throw new InvalidOperationException("the game has no hinge to copy");
                double Pull(IEnumerable<(Vector3 at, double kg)> pieces, Vector3 hinge) => Math.Max(1, pieces.Sum(p => p.kg * Math.Max(0.3, (p.at - hinge).magnitude)));
                double theirs = Pull(from.part.GetComponentsInChildren<AeroPart>(true).Select(p => (PartCentreWorld(p), (double)p.mass)), from.anchor.position);

                var f = prefab.GetComponent<WingFolder>() ?? prefab.AddComponent<WingFolder>();
                f.Tips = roots.Select(r => r.Part!).ToArray();
                f.Holders = roots.Select(r => r.SwingHolder!).ToArray();
                f.Anchors = roots.Select(r => r.SwingAnchor!).ToArray();
                f.Angles = roots.Select(r => (float)design.Wings[r.Wing].FoldDeg!.Value).ToArray();
                f.Strength = roots.Select(r => (float)Math.Max(r.JointForce, r.JointTorque)).ToArray();
                var k = roots.Select(r => Math.Max(0.02, Math.Min(20, 3 * Pull(built.Where(b => b.Part != null && Hangs(b, r)).Select(b => (toWorld(b.LiftPoint), b.Mass + b.FuelKg + b.StoresKg)), r.SwingAnchor!.position) / theirs))).ToArray();
                f.Springs = k.Select(x => (float)(from.spring * x)).ToArray();
                f.Damps = k.Select(x => (float)(from.damp * x)).ToArray();
                f.Sound = jointSound;
                foreach (var (r, i) in roots.Select((r, i) => (r, i)))
                    notes.Add($"folding wing {r.Name}: {f.Angles[i]:0} deg, spring {f.Springs[i]:0} ({k[i]:0.000} x the game's swing wing), break {f.Strength[i] / 1000:0} kN(m)");
                Change("Its wings fold up when it's parked with its engines off, and spread and lock when they start.");
            }
            catch (Exception e)
            {
                foreach (var r in roots)
                    r.Part!.joints = new[] { new PartJoint { connectedPart = r.SwingHolder, solverIterations = FixedJointSteps, breakSound = jointSound, breakForce = (float)(r.JointForce / 10), breakTorque = (float)(r.JointTorque / 10) } };
                foreach (var c in prefab.GetComponents<WingFolder>()) UnityEngine.Object.DestroyImmediate(c);
                notes.Add("folding wings FAILED, fixed: " + e.Message);
                Plugin.Log.LogWarning($"PlaneBuilder folding wings: {e}");
                Warn("Its wings don't fold in the game: the hinge could not be set up.");
            }
        }
    }

    /// <summary>Folds and spreads the wings, on every player's machine alike (the engine switch is shared). In flight the hinges are locked solid.</summary>
    internal sealed class WingFolder : MonoBehaviour
    {
        public AeroPart[] Tips = new AeroPart[0], Holders = new AeroPart[0];
        public Transform[] Anchors = new Transform[0];
        public float[] Angles = new float[0], Springs = new float[0], Damps = new float[0], Strength = new float[0];
        public float FoldSeconds = 6f, SpreadSeconds = 3.5f;
        public AudioClip? Sound;

        /// <summary>0 spread, 1 folded.</summary>
        internal float Share;
        private Aircraft? _plane;
        private float _parked;
        private bool? _locked;

        private void Start()
        {
            _plane = GetComponent<Aircraft>();
        }

        private void FixedUpdate()
        {
            if (_plane == null) return;
            // The strength the game reads from a fixed joint, which these don't have (it works it out again after every hit).
            for (int i = 0; i < Tips.Length; i++)
                if (Tips[i] != null && Tips[i].attachInfo.Strength <= 0) Tips[i].attachInfo.Strength = Strength[i] / 5;
            // The plane shown in the hangar never runs its engines: its wings stay spread.
            bool still = _plane.networked && !_plane.Ignition && _plane.speed < 1.5f && _plane.radarAlt < 15f && !_plane.disabled;
            _parked = still ? _parked + Time.fixedDeltaTime : 0;
            float was = Share;
            Share = Mathf.MoveTowards(Share, _parked > 3f ? 1 : 0, Time.fixedDeltaTime / (_parked > 3f ? FoldSeconds : SpreadSeconds));
            bool locked = Share <= 0;
            for (int i = 0; i < Tips.Length; i++)
            {
                var tip = Tips[i]; var holder = Holders[i];
                if (tip == null || holder == null || tip.IsDetached()) continue;
                // Eased at both ends, so the wing doesn't jerk on its hinge.
                tip.SetHingeJoint(0, holder, Springs[i], Damps[i], Angles[i] * Mathf.SmoothStep(0, 1, Share), Strength[i], Anchors[i], 20);
                if (tip.simplePhysics || tip.movingJoints.Count == 0 || !(tip.movingJoints[0].joint is HingeJoint hinge) || hinge == null) { _locked = null; continue; }
                if (_locked == locked) continue;
                hinge.limits = new JointLimits { min = 0, max = 0 };
                hinge.useLimits = locked;
            }
            if (Tips.Any(t => t != null && !t.simplePhysics && t.movingJoints.Count > 0 && t.movingJoints[0].joint != null)) _locked = locked;
            if (was != Share && (was == 0 || (locked && was > 0)) && Sound != null) AudioSource.PlayClipAtPoint(Sound, transform.position, 0.4f);
        }
    }
}
