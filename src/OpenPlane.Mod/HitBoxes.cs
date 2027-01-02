using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using OpenPlane.Core.Design;
using UnityEngine;

namespace OpenPlane.Mod
{
    internal static partial class PlaneBuilder
    {
        /// <summary>How far (m) the stock plane's hit boxes may reach past the design before they are pulled in: ahead, behind and to the sides; up; down.</summary>
        private const float BoxesPast = 1f, BoxesAbove = 0.5f, BoxesBelow = 0.3f;

        /// <summary>
        /// The stock plane's hit boxes inside the design's own outline. They stayed at their size and place, unseen: a 9 m plane on a 19 m one
        /// struck the hangar's wall with a nose and tail it doesn't have, and its AI pilot, who bails out at any damage before take-off, left it
        /// there; shots that passed a wing tip by two metres hit it. Each box is pulled towards the balance point, so every part can still be hit
        /// where the design has it. What it weighs, balances and turns like stays as the stock boxes gave it (<see cref="PulledInBoxes"/>).
        /// </summary>
        private static void FitHitBoxes(GameObject prefab, AircraftDesign design, IList<MeshData> meshes, Vector3 offset, Vector3 cg, List<string> notes)
        {
            var root = prefab.transform;
            var shape = new List<Vector3>();
            foreach (var m in meshes)
                for (int i = 0; i + 2 < m.Vertices.Length; i += 3) shape.Add(new Vector3((float)m.Vertices[i], (float)m.Vertices[i + 1], (float)m.Vertices[i + 2]) + offset);
            foreach (var w in design.Wings)
                foreach (var p in new[] { w.RootLeading, w.RootTrailing, w.TipLeading, w.TipTrailing }.Concat(w.Surfaces.SelectMany(s => new[] { s.RootTrailing, s.TipTrailing }))) shape.Add(V3(p) + offset);
            if (shape.Count < 8) return;
            var mine = new Bounds(shape[0], Vector3.zero);
            foreach (var p in shape) mine.Encapsulate(p);

            var parts = prefab.GetComponentsInChildren<AeroPart>(true).ToList();
            var boxes = new List<(AeroPart part, Collider box)>();
            foreach (var p in parts)
                foreach (var c in p.GetComponentsInChildren<Collider>(true))
                    if (c != null && c.enabled && !c.isTrigger && c.GetComponentInParent<UnitPart>(true) == p && c.GetComponentInParent<LandingGear>(true) == null && c.GetComponentInParent<Pilot>(true) == null && LocalBounds(c) != null)
                        boxes.Add((p, c));
            if (boxes.Count == 0) return;
            var all = boxes.SelectMany(b => Corners(LocalBounds(b.box)!.Value).Select(v => root.InverseTransformPoint(b.box.transform.TransformPoint(v)))).ToList();
            var stock = new Bounds(all[0], Vector3.zero);
            foreach (var p in all) stock.Encapsulate(p);

            // For each way (right and left alike): how far past the design, and how much closer its boxes come.
            float Pull(float stockReach, float ownReach, float past) => stockReach - ownReach > past && stockReach > 0.1f ? Mathf.Clamp(ownReach / stockReach, 0.1f, 1f) : 1f;
            float side = Mathf.Max(mine.max.x, -mine.min.x), stockSide = Mathf.Max(stock.max.x, -stock.min.x);
            float fx = Pull(stockSide, side, BoxesPast), ahead = Pull(stock.max.z - cg.z, mine.max.z - cg.z, BoxesPast), behind = Pull(cg.z - stock.min.z, cg.z - mine.min.z, BoxesPast),
                  up = Pull(stock.max.y - cg.y, mine.max.y - cg.y, BoxesAbove), down = Pull(cg.y - stock.min.y, cg.y - mine.min.y, BoxesBelow);
            if (fx >= 1f && ahead >= 1f && behind >= 1f && up >= 1f && down >= 1f) return;
            Vector3 In(Vector3 p) => new Vector3(p.x * fx, cg.y + (p.y - cg.y) * (p.y > cg.y ? up : down), cg.z + (p.z - cg.z) * (p.z > cg.z ? ahead : behind));

            var keep = prefab.AddComponent<PulledInBoxes>();
            keep.Parts = parts.ToArray();
            keep.First = parts.Select(p => p.GetComponent<Collider>() is Collider c && LocalBounds(c) is Bounds b ? b : new Bounds()).ToArray();
            keep.Centre = new Vector3[parts.Count]; keep.Inertia = new Vector3[parts.Count]; keep.Turn = new Quaternion[parts.Count];
            int guessed = 0;
            for (int i = 0; i < parts.Count; i++)
            {
                var its = boxes.Where(b => b.part == parts[i]).Select(b => b.box).ToList();
                (keep.Centre[i], keep.Inertia[i], keep.Turn[i]) = Weighed(parts[i], its);
                if (its.Count == 0) continue;
                // A box the physics couldn't build here leaves its plain defaults: then by the size of the part, as for a helicopter's.
                var size = Vector3.Max(LocalBox(parts[i]), Vector3.one * 0.05f); var middle = parts[i].transform.InverseTransformPoint(PartCentreWorld(parts[i]));
                var plain = new Vector3(size.y * size.y + size.z * size.z, size.x * size.x + size.z * size.z, size.x * size.x + size.y * size.y) / 12f;
                float turns = (keep.Inertia[i].x + keep.Inertia[i].y + keep.Inertia[i].z) / (plain.x + plain.y + plain.z);
                if (Finite(keep.Centre[i]) && turns > 0.15f && turns < 3f && (keep.Centre[i] - middle).magnitude < 0.5f * size.magnitude) continue;
                keep.Centre[i] = middle; keep.Inertia[i] = plain; keep.Turn[i] = Quaternion.identity; guessed++;
            }

            foreach (var (_, c) in boxes)
            {
                Vector3 Here(Vector3 v) => c.transform.InverseTransformPoint(root.TransformPoint(In(root.InverseTransformPoint(c.transform.TransformPoint(v)))));
                switch (c)
                {
                    case MeshCollider mc:
                        var from = mc.sharedMesh;
                        var mesh = new Mesh { name = from.name + " in the design's outline" };
                        if (from.isReadable) { mesh.vertices = from.vertices.Select(Here).ToArray(); mesh.triangles = from.triangles; }
                        else { mesh.vertices = Corners(from.bounds).Select(Here).ToArray(); mesh.triangles = new[] { 0, 1, 2, 1, 2, 3, 4, 5, 6, 5, 6, 7, 0, 1, 4, 1, 4, 5, 2, 3, 6, 3, 6, 7 }; }
                        mesh.RecalculateBounds();
                        try { Physics.BakeMesh(mesh.GetInstanceID(), mc.convex); } catch { }
                        mc.sharedMesh = mesh;
                        break;
                    case BoxCollider box:
                        var b = new Bounds(Here(box.center), Vector3.zero);
                        foreach (var v in Corners(new Bounds(box.center, box.size))) b.Encapsulate(Here(v));
                        box.center = b.center; box.size = b.size;
                        break;
                    case CapsuleCollider cap: cap.center = Here(cap.center); break;
                    case SphereCollider ball: ball.center = Here(ball.center); break;
                }
            }
            notes.Add($"hit boxes: the stock plane's reached past the design (ahead {Mathf.Max(0, stock.max.z - mine.max.z):0.0} m, behind {Mathf.Max(0, mine.min.z - stock.min.z):0.0}, each side {Mathf.Max(0, stockSide - side):0.0}, " +
                      $"up {Mathf.Max(0, stock.max.y - mine.max.y):0.0}, down {Mathf.Max(0, mine.min.y - stock.min.y):0.0}): {boxes.Count} pulled in (x{ahead:0.00} ahead, x{behind:0.00} behind, x{fx:0.00} to the sides, x{up:0.00} up, x{down:0.00} down)" + (guessed > 0 ? $", {guessed} of {parts.Count} parts' balance by their size" : ""));
        }

        private static Bounds? LocalBounds(Collider c)
        {
            switch (c)
            {
                case MeshCollider mc when mc.sharedMesh != null: return mc.sharedMesh.bounds;
                case BoxCollider box: return new Bounds(box.center, box.size);
                case SphereCollider ball: return new Bounds(ball.center, Vector3.one * ball.radius * 2);
                case CapsuleCollider cap:
                    var size = Vector3.one * cap.radius * 2; size[cap.direction] = Mathf.Max(cap.height, size[cap.direction]);
                    return new Bounds(cap.center, size);
                default: return null;
            }
        }

        private static Vector3[] Corners(Bounds b)
            => Enumerable.Range(0, 8).Select(i => b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1))).ToArray();

        /// <summary>Where a part's weight sits and how hard it is to turn, per kg, as the physics itself gets it from these hit boxes (the part's own axes).</summary>
        private static (Vector3 centre, Vector3 inertia, Quaternion turn) Weighed(AeroPart part, List<Collider> boxes)
        {
            if (boxes.Count == 0) return (Vector3.zero, Vector3.zero, Quaternion.identity);
            var scale = new GameObject("op_scale");
            try
            {
                scale.transform.SetPositionAndRotation(new Vector3(0, -20000, 0), Quaternion.identity);
                var rb = scale.AddComponent<Rigidbody>();
                rb.useGravity = false; rb.mass = 1f;
                foreach (var c in boxes)
                {
                    var at = new GameObject("box").transform;
                    at.SetParent(scale.transform, false);
                    at.localPosition = part.transform.InverseTransformPoint(c.transform.position);
                    at.localRotation = Quaternion.Inverse(part.transform.rotation) * c.transform.rotation;
                    at.localScale = c.transform.lossyScale;
                    switch (c)
                    {
                        case MeshCollider mc: var m = at.gameObject.AddComponent<MeshCollider>(); m.convex = true; m.cookingOptions = mc.cookingOptions; m.sharedMesh = mc.sharedMesh; break;
                        case BoxCollider b: var nb = at.gameObject.AddComponent<BoxCollider>(); nb.center = b.center; nb.size = b.size; break;
                        case CapsuleCollider b: var nc = at.gameObject.AddComponent<CapsuleCollider>(); nc.center = b.center; nc.radius = b.radius; nc.height = b.height; nc.direction = b.direction; break;
                        case SphereCollider b: var ns = at.gameObject.AddComponent<SphereCollider>(); ns.center = b.center; ns.radius = b.radius; break;
                    }
                }
                rb.ResetCenterOfMass(); rb.ResetInertiaTensor();
                return (rb.centerOfMass, rb.inertiaTensor, rb.inertiaTensorRotation);
            }
            finally { UnityEngine.Object.DestroyImmediate(scale); }
        }
    }

    /// <summary>
    /// On a plane whose stock hit boxes were pulled into the design's outline: each part keeps the centre, inertia and size those boxes gave it, so
    /// it flies as it did. (The game lets the physics work them out from the boxes, and measures a part by its first one.)
    /// </summary>
    internal sealed class PulledInBoxes : MonoBehaviour
    {
        public AeroPart[] Parts = new AeroPart[0];
        /// <summary>The part's first hit box as it was (in the part's axes).</summary>
        public Bounds[] First = new Bounds[0];
        /// <summary>Centre of mass, inertia per kg and its axes, as the stock boxes gave them.</summary>
        public Vector3[] Centre = new Vector3[0], Inertia = new Vector3[0];
        public Quaternion[] Turn = new Quaternion[0];
        private Rigidbody?[] _set = new Rigidbody?[0];
        private float[] _mass = new float[0];

        internal bool Size(UnitPart part, out Vector3 half)
        {
            int i = Array.IndexOf(Parts, part as AeroPart);
            half = Vector3.zero;
            if (i < 0 || i >= First.Length || First[i].extents == Vector3.zero) return false;
            // As the physics measures a box that is turned: each world axis gets its share of every side.
            var t = part.transform; var e = Vector3.Scale(First[i].extents, t.lossyScale);
            Vector3 x = t.right * e.x, y = t.up * e.y, z = t.forward * e.z;
            half = new Vector3(Mathf.Abs(x.x) + Mathf.Abs(y.x) + Mathf.Abs(z.x), Mathf.Abs(x.y) + Mathf.Abs(y.y) + Mathf.Abs(z.y), Mathf.Abs(x.z) + Mathf.Abs(y.z) + Mathf.Abs(z.z));
            return true;
        }

        private void FixedUpdate()
        {
            if (_set.Length != Parts.Length) { _set = new Rigidbody?[Parts.Length]; _mass = new float[Parts.Length]; }
            for (int i = 0; i < Parts.Length; i++)
            {
                var p = Parts[i];
                if (p == null || Inertia[i] == Vector3.zero) continue;
                var rb = p.rb;
                // Only in full physics: in the simple physics of distant and remote planes the game sets the whole plane's numbers on its one body.
                if (rb == null || rb.gameObject != p.gameObject || !(p.parentUnit is Aircraft ac) || ac.simplePhysics) { _set[i] = null; continue; }
                if (_set[i] == rb && Mathf.Abs(rb.mass - _mass[i]) <= 0.01f * _mass[i]) continue;
                if (_set[i] != rb && p.CenterOfMass == null) rb.centerOfMass = Centre[i];
                rb.inertiaTensor = Inertia[i] * rb.mass;
                rb.inertiaTensorRotation = Turn[i];
                _set[i] = rb; _mass[i] = rb.mass;
            }
        }
    }

    [HarmonyPatch(typeof(UnitPart), "Awake")]
    internal static class PulledInSizePatch
    {
        private static void Postfix(UnitPart __instance)
        {
            try
            {
                var kept = __instance.GetComponentInParent<PulledInBoxes>(true);
                if (kept != null && kept.Size(__instance, out var half)) __instance.collisionExtents = half;
            }
            catch (Exception e) { Plugin.Log.LogWarning("part size skipped: " + e.Message); }
        }
    }
}
