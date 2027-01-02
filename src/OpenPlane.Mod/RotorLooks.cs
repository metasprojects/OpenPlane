using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using UnityEngine;

namespace OpenPlane.Mod
{
    /// <summary>
    /// A helicopter design's main rotors as they were drawn: as many blades as it has, each rotor where it stands and turning its own way.
    /// Every piece here follows one of the game's rotors' pieces, which do the lifting unseen, so blades turn, flap, blur and break off with
    /// the real ones.
    /// </summary>
    internal sealed class RotorLooks : MonoBehaviour
    {
        /// <summary>For each piece: what the stock rotor's hub hangs on, that hub, the stock piece, ours, and how far round it is set.</summary>
        public Transform[] Frames = new Transform[0], Hubs = new Transform[0];
        public MeshRenderer[] From = new MeshRenderer[0], To = new MeshRenderer[0], Hidden = new MeshRenderer[0];
        public float[] Turns = new float[0];

        private MeshFilter[] _from = new MeshFilter[0], _to = new MeshFilter[0];
        private bool[] _gone = new bool[0];

        private void Start()
        {
            _from = From.Select(r => r != null ? r.GetComponent<MeshFilter>() : null!).ToArray();
            _to = To.Select(r => r != null ? r.GetComponent<MeshFilter>() : null!).ToArray();
            _gone = new bool[To.Length];
            // (Not by switching them off: the game switches a plane's renderers on and off itself.)
            foreach (var r in Hidden) if (r != null) r.forceRenderingOff = true;
        }

        private void LateUpdate()
        {
            for (int i = 0; i < _gone.Length; i++)
            {
                if (_gone[i] || To[i] == null) continue;
                if (From[i] == null || Hubs[i] == null || !From[i].transform.IsChildOf(Hubs[i]))
                {
                    // Broken off: the real piece is the one that flies away.
                    _gone[i] = true; To[i].enabled = false;
                    if (From[i] != null) { From[i].forceRenderingOff = false; From[i].enabled = true; }
                    continue;
                }
                if (_from[i] != null && _to[i].sharedMesh != _from[i].sharedMesh) _to[i].sharedMesh = _from[i].sharedMesh;
                if (To[i].sharedMaterial != From[i].sharedMaterial) To[i].sharedMaterials = From[i].sharedMaterials;
                Place(Frames[i], Hubs[i], From[i].transform, To[i].transform, Turns[i]);
            }
        }

        /// <summary>Puts a piece where the stock piece is, seen from its hub (without the hub's own turning), and turns it further round the mast.</summary>
        private static void Place(Transform frame, Transform hub, Transform from, Transform to, float turn)
        {
            var at = frame.worldToLocalMatrix * from.localToWorldMatrix;
            var round = Quaternion.AngleAxis(turn, frame.InverseTransformDirection(hub.up));
            to.localPosition = round * ((Vector3)at.GetColumn(3) - frame.InverseTransformPoint(hub.position));
            to.localRotation = round * at.rotation;
            to.localScale = at.lossyScale;
        }

        /// <summary>The design's main rotors, the biggest first: the first is the one the stock rotor is sized for.</summary>
        internal static List<RotorDef> Mains(AircraftDesign design)
            => (design.Rotors ?? new List<RotorDef>()).Where(r => r?.Role == RotorDef.Main && r.Position?.Length == 3).OrderByDescending(r => r.RadiusM).ToList();

        /// <summary>How far a point lies over a hub, along its mast (m).</summary>
        private static float Above(Transform hub, Vector3 at) => Vector3.Dot(at - hub.position, hub.up);

        /// <summary>A piece's lowest and highest point over the hub along the mast, and how wide it is (m).</summary>
        private static (float Low, float High, float Wide) Reach(Transform hub, MeshRenderer piece)
        {
            var mesh = piece.GetComponent<MeshFilter>()?.sharedMesh;
            if (mesh == null) return (0, 0, 0);
            var b = mesh.bounds; float low = float.MaxValue, high = float.MinValue, wide = 0;
            var middle = piece.transform.TransformPoint(b.center);
            for (int i = 0; i < 8; i++)
            {
                var c = piece.transform.TransformPoint(b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)));
                float h = Above(hub, c); low = Mathf.Min(low, h); high = Mathf.Max(high, h);
                wide = Mathf.Max(wide, 2f * Vector3.ProjectOnPlane(c - middle, hub.up).magnitude);
            }
            return (low, high, wide);
        }

        /// <summary>Draws the rotors with their hubs at the given places (in the prefab's space). Call it once the stock rotor has its place and size.</summary>
        internal static string Draw(GameObject prefab, Aircraft? aircraft, List<RotorShaft> shafts, List<RotorDef> mains, List<Vector3> places, MaterialDef? paint = null)
        {
            var ownHeads = new HashSet<MeshRenderer>();
            var near = HelicopterVisuals.Rotor(prefab);
            var frames = new List<Transform>(); var hubs = new List<Transform>(); var from = new List<MeshRenderer>(); var to = new List<MeshRenderer>(); var turns = new List<float>();
            var log = new List<string>();
            for (int j = 0; j < mains.Count; j++)
            {
                var s = shafts[Mathf.Min(j, shafts.Count - 1)];
                var hub = s.hubRotator != null ? s.hubRotator : s.transform;
                var frame = hub.parent;
                var stock = (s.rotors ?? new SwashRotor[0]).Where(r => r != null && r.hinge != null).ToList();
                if (frame == null || stock.Count == 0) { log.Add($"rotor {j + 1}: no stock blades"); continue; }

                var mine = new GameObject("OpenPlane rotor " + (j + 1)).transform;
                mine.SetParent(frame, false);
                mine.localPosition = frame.InverseTransformPoint(prefab.transform.TransformPoint(places[j]));
                // Turning the other way is the same rotor in a mirror.
                bool turnsBack = mains[j].Direction != mains[0].Direction, stockTurnsBack = s.turnDirection != shafts[0].turnDirection;
                mine.localScale = new Vector3(turnsBack != stockTurnsBack ? -1 : 1, 1, 1) * Size(mains[j], s);

                var pieces = hub.GetComponentsInChildren<MeshRenderer>(true).Where(near.Contains).ToList();
                var ofBlade = stock.Select(r => pieces.Where(p => p.transform.IsChildOf(r.hinge) || p.transform.IsChildOf(r.transform) || (r.segments ?? new SwashRotor.RotorSegment[0]).Any(g => g?.transform != null && p.transform.IsChildOf(g.transform))).ToList()).ToList();
                void Copy(MeshRenderer piece, float turn)
                {
                    var filter = piece.GetComponent<MeshFilter>();
                    if (filter == null) return;
                    var go = new GameObject("OpenPlane " + piece.name) { layer = piece.gameObject.layer };
                    go.transform.SetParent(mine, false);
                    go.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
                    var r = go.AddComponent<MeshRenderer>();
                    r.sharedMaterials = piece.sharedMaterials; r.shadowCastingMode = piece.shadowCastingMode;
                    Place(frame, hub, piece.transform, go.transform, turn);
                    frames.Add(frame); hubs.Add(hub); from.Add(piece); to.Add(r); turns.Add(turn);
                }
                // The head itself, without what the stock helicopter carries on top of it (the attack helicopter's radar dome): that is no part of the rotor.
                float hinges = stock.Average(r => Above(hub, r.hinge.position)); int heads = 0;
                foreach (var p in pieces.Where(p => !ofBlade.Any(b => b.Contains(p))))
                {
                    var (low, high, wide) = Reach(hub, p);
                    bool onTop = (low + high) / 2 > hinges + 0.15f && wide > 0.5f;
                    log.Add($"head piece {p.name}: {low - hinges:0.00} to {high - hinges:0.00} m over the hinges, {wide:0.00} m across{(onTop ? ", left out" : "")}");
                    if (!onTop) { Copy(p, 0); heads++; }
                }
                // None left (the lower of two rotors on one mast carries the upper one's mast): the head the builder draws, turning with this shaft.
                if (heads == 0 && OwnHead(hub, mains[j], hinges, Size(mains[j], s), stock[0].hinge, paint, prefab) is MeshRenderer own)
                {
                    ownHeads.Add(own); Copy(own, 0); log.Add($"rotor {j + 1}: its head as the builder draws it");
                }
                // Each of the design's blades follows the stock blade nearest to it, so the disc still tilts the way the stick is held.
                var angles = stock.Select(r => { var v = frame.InverseTransformDirection(r.hinge.forward); return Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg; }).ToList();
                int n = mains[j].Blades < 1 ? stock.Count : Helicopter.Blades(mains[j].Blades);
                for (int b = 0; b < n; b++)
                {
                    float want = angles[0] + 360f * b / n;
                    int k = Enumerable.Range(0, stock.Count).OrderBy(i => Mathf.Abs(Mathf.DeltaAngle(angles[i], want))).First();
                    foreach (var p in ofBlade[k]) Copy(p, Mathf.DeltaAngle(angles[k], want));
                }
                log.Add($"rotor {j + 1}: {n} blades for the stock {stock.Count}, at ({places[j].x:0.0},{places[j].y:0.0},{places[j].z:0.0}){(turnsBack ? ", turning the other way" : "")}");
            }
            if (to.Count == 0) return string.Join("; ", log);

            var hidden = shafts.SelectMany(s => (s.hubRotator != null ? s.hubRotator : s.transform).GetComponentsInChildren<MeshRenderer>(true)).Where(r => !to.Contains(r)).Distinct().ToList();
            foreach (var r in hidden) r.enabled = false;
            // From the cockpit the game hides the plane's outside; our pieces go with the ones they follow.
            if (aircraft?.exteriorRenderers != null)
                aircraft.exteriorRenderers = aircraft.exteriorRenderers.Concat(to.Where((_, i) => ownHeads.Contains(from[i]) || aircraft.exteriorRenderers.Contains(from[i]))).ToArray();
            var looks = prefab.AddComponent<RotorLooks>();
            looks.Frames = frames.ToArray(); looks.Hubs = hubs.ToArray(); looks.From = from.ToArray(); looks.To = to.ToArray(); looks.Turns = turns.ToArray(); looks.Hidden = hidden.ToArray();
            return string.Join("; ", log);
        }

        /// <summary>The design's rotor head on a stock hub, one of its arms towards the given blade, in true size once the rotor's drawing is scaled.</summary>
        private static MeshRenderer? OwnHead(Transform hub, RotorDef rotor, float up, float scale, Transform blade, MaterialDef? paint, GameObject prefab)
        {
            var shape = RotorMesh.Turning(rotor, 0);
            if (shape == null) return null;
            var (mesh, looks) = DesignVisuals.Solid(shape, RotorMesh.Materials(rotor, paint), "rotor head", "openplane-rotor", new DesignVisuals.MaterialFactory(prefab, null));
            var t = new GameObject("OpenPlane rotor head") { layer = hub.gameObject.layer }.transform;
            t.SetParent(hub, false);
            t.position = hub.position + hub.up * up;
            // (RotorMesh turns about z, which is the mast.)
            t.rotation = Quaternion.LookRotation(hub.up, hub.forward);
            var to = Vector3.ProjectOnPlane(blade.position - hub.position, hub.up);
            if (to.magnitude < 0.05f) to = Vector3.ProjectOnPlane(blade.forward, hub.up);
            float a = (float)RotorMesh.Angle(rotor, 0);
            var arm = t.right * Mathf.Cos(a) + t.up * Mathf.Sin(a);
            if (to.magnitude > 0.01f) t.rotation = Quaternion.AngleAxis(Vector3.SignedAngle(arm, to, hub.up), hub.up) * t.rotation;
            var big = hub.lossyScale;
            t.localScale = new Vector3(1 / Mathf.Max(0.01f, Mathf.Abs(big.x)), 1 / Mathf.Max(0.01f, Mathf.Abs(big.y)), 1 / Mathf.Max(0.01f, Mathf.Abs(big.z))) / Mathf.Max(0.01f, scale);
            t.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = t.gameObject.AddComponent<MeshRenderer>(); r.sharedMaterials = looks;
            return r;
        }

        private static float Size(RotorDef want, RotorShaft s)
        {
            float stock = s.hubRadius + s.bladeLength;
            return stock > 0.1f && want.RadiusM > 0.1 ? Mathf.Clamp((float)want.RadiusM / stock, 0.3f, 3f) : 1f;
        }
    }
}
