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
        /// <summary>
        /// The design's own landing gear on a plane with its own airframe (0.2): each stock leg stands exactly under one of the
        /// design's wheels (along the plane as well: the plane balances where the design does now), at the design's height
        /// (wheel on the design's ground line), with the design's wheel size and strut travel, springs that hold the wheel's share
        /// of the weight at half travel, dampers at 45 % of critical, and the design's steering and brakes. Stock legs left over
        /// (a nose leg under a tail-dragger) stop touching the ground and are hidden; the plane spawns on its own wheels.
        /// </summary>
        private static void FitOwnGear(AircraftDefinition def, GameObject prefab, AircraftDesign design, List<MeshData> meshes, FlightReport flight,
                                       Func<double[], Vector3> toRoot, Vector3 cg, Vector3 stockCg, List<string> notes)
        {
            var root = prefab.transform;
            var legs = prefab.GetComponentsInChildren<LandingGear>(true).Where(g => g != null).ToList();
            // Legs are known by where their wheel meets the ground (the cast point): a leg's own transform can sit anywhere in its
            // rig (the CI-22's left main leg sits on the centre line, and was taken for a nose leg).
            Vector3 Foot(LandingGear g) => root.InverseTransformPoint((g.castPoint != null ? g.castPoint : g.bumpStop != null ? g.bumpStop.transform : g.transform).position);
            // Skids stand on three of the stock legs, unseen.
            bool skids = design.Gear.Any(g => g != null && g.Skid);
            var gearDefs = GearMatch.Stands(design.Gear, legs.Any(g => Mathf.Abs(Foot(g).x) < (float)GearMatch.Centre && Foot(g).z < stockCg.z))
                                    .Where(g => g?.Position != null && Finite(toRoot(g.Position))).ToList();
            if (legs.Count == 0 || gearDefs.Count == 0) { notes.Add("own gear: no stock legs or no design wheels; the stock gear kept"); return; }

            var contact = gearDefs.Select(g =>
            {
                var p = toRoot(g.Position);
                return new Vector3(p.x, p.y - (float)Math.Max(0, g.StrutLength) - (float)Math.Max(0.05, g.WheelRadius), p.z);
            }).ToList();
            double weight = Math.Max(1, flight.GrossMassKg) * 9.81;

            // Where the plane really balances in the game: the stock body parts, the design's own parts and the fuel where its tanks
            // are (three quarters full). The design's main wheels must stand behind that by a tip-back angle of 12 degrees, or the
            // plane sits on its tail (the Lanner did: its fuel is in the stock plane's tanks until they move to the design's).
            var real = RealCg(prefab, 0.75f);
            float groundY = contact.Min(c => c.y);
            float tipBack = Mathf.Max(0.4f, Mathf.Tan(12f * Mathf.Deg2Rad) * Mathf.Max(0.5f, real.y - groundY));
            int movedBack = 0;
            // (Of wheels one behind the other the last one holds the tail up: they keep their distance.)
            var ahead = contact.Select(w => w.z > cg.z ? 0 : w.z - contact.Where(c => c.z <= cg.z && GearMatch.SameSide(c.x, w.x)).Min(c => c.z)).ToList();
            for (int k = 0; k < contact.Count; k++)
            {
                if (contact[k].z > cg.z) continue;   // a nose wheel
                float limit = Mathf.Min(cg.z, real.z) - tipBack + ahead[k];
                if (contact[k].z > limit) { contact[k] = new Vector3(contact[k].x, contact[k].y, limit); movedBack++; }
            }

            // Which stock leg goes to which wheel: legs on the centre line take centre wheels, side legs wheels on their side;
            // nearest first, keeping fore and aft of the centre of gravity where it can.
            bool converted = string.Equals(design.Origin?.Source, "flyout", StringComparison.OrdinalIgnoreCase);
            var feet = legs.Select(Foot).ToList();
            var picks = GearMatch.Match(feet.Select(f => ((double)f.x, (double)f.z)).ToList(), contact.Select(c => ((double)c.x, (double)c.z)).ToList(), cg.z, keepEnds: false);
            // A wheel without a leg gets one more of the leg that stands most like it. (None for a plane with as many legs as its stock plane: all below is as it was.)
            int stockLegs = legs.Count;
            var like = Enumerable.Range(0, legs.Count).ToList();
            var copies = new Dictionary<LandingGear, LegCopy>(); var copyLog = new List<string>();
            foreach (var (from, wheel) in GearMatch.Copies(picks, contact.Select(c => ((double)c.x, (double)c.z)).ToList(), cg.z))
            {
                var copy = CopyLeg(prefab, legs[from], copyLog);
                if (copy == null) continue;
                picks.Add(new GearMatch.Pick { Leg = legs.Count, Wheel = wheel, X = contact[wheel].x });
                copies[copy.Leg] = copy; like.Add(from); legs.Add(copy.Leg);
            }
            LegDrag(prefab, copies.Keys.Select(c => (legs[like[legs.IndexOf(c)]], c)).ToList());
            // Where each of them stands, and what it carries there.
            var stands = picks.Select(p => new Vector3((float)p.X, contact[p.Wheel].y, contact[p.Wheel].z)).ToList();
            var loads = StaticLoads(stands, real, weight);
            var armTargets = prefab.GetComponentsInChildren<Transform>(true).Where(t => t.name.IndexOf("armtarget", StringComparison.OrdinalIgnoreCase) >= 0).ToList();

            // Each stock leg's load as the stock plane stands (its feet, its balance point, this weight): the springs as they are now
            // hold that load with the sag the game was tuned for. Each keeps that sag under the design's load (spring and damper
            // scaled by the load), and its stroke and breaking point. (A stock leg's travel is the whole reach from a cast point high
            // in the leg, 0.9 m on the CI-22: setting the sag to a quarter of that made springs so soft the Wren sat on its nose.)
            var stockLoads = StaticLoads(feet, stockCg, weight);
            var log = new List<string>();
            int fixedLegs = 0;
            for (int n = 0; n < picks.Count; n++)
            {
                int li = picks[n].Leg;
                var g = legs[li];
                var gd = gearDefs[picks[n].Wheel];
                var cast = g.castPoint != null ? g.castPoint : g.bumpStop != null ? g.bumpStop.transform : g.transform;
                float travel = Mathf.Max(0.05f, g.suspensionTravel);
                double load = Math.Max(0.02 * weight, loads[n]);
                double stockLoad = Math.Max(0.02 * weight, stockLoads[like[li]]);
                float sag = g.springRate > 0 ? Mathf.Clamp((float)(stockLoad / g.springRate), 0.04f * travel, 0.6f * travel) : 0.2f * travel;
                // At rest the cast point is the stroke less the sag above the ground: so the wheel stands on the design's ground line.
                var target = stands[n] + new Vector3(0, travel - sag, 0);
                var delta = target - root.InverseTransformPoint(cast.position);
                if (delta.magnitude > 15f) continue;
                var leg = LegRoot(root, g.transform);
                var worldDelta = root.TransformVector(delta);
                copies.TryGetValue(g, out var copied);
                if (copied != null) foreach (var aim in copied.Aims) aim.position += worldDelta;
                var arm = copied != null ? null : armTargets.Where(a => !a.IsChildOf(leg))
                    .Select(a => (a, p: root.InverseTransformPoint(a.position)))
                    .Where(x => (x.p - root.InverseTransformPoint(g.transform.position)).magnitude < 3f)
                    .OrderBy(x => (x.p - root.InverseTransformPoint(g.transform.position)).sqrMagnitude).Select(x => x.a).FirstOrDefault();
                leg.position += worldDelta;
                if (arm != null) { arm.position += worldDelta; armTargets.Remove(arm); }

                float stockRadius = Mathf.Max(0.05f, g.wheelRadius);
                float radius = (float)Math.Max(0.05, gd.WheelRadius);
                float scale = (float)(load / stockLoad);
                g.springRate = g.springRate > 0 ? g.springRate * scale : (float)(load / sag);
                g.dampingRate = g.dampingRate > 0 ? g.dampingRate * scale : (float)(2 * 0.5 * Math.Sqrt(g.springRate * load / 9.81));
                g.wheelRadius = radius;
                if (g.wheels != null)
                    foreach (var w in g.wheels) if (w != null) w.localScale *= radius / stockRadius;
                if (!converted && gearDefs.Any(x => x.Steerable)) g.steering = gd.Steerable;
                if (!converted && gearDefs.Any(x => x.Brakes)) g.braked = gd.Brakes;
                if (!converted && !gd.Retractable) { g.gameObject.AddComponent<FixedLeg>(); fixedLegs++; }
                log.Add($"{g.name} -> ({stands[n].x:0.0},{stands[n].y:0.00},{stands[n].z:0.0}) {load / 9.81:0} kg (stock {stockLoad / 9.81:0}), sag {sag:0.00} of {travel:0.00} m, spring {g.springRate / 1000:0} kN/m, wheel {radius:0.00} m");
            }

            // Stock legs no design wheel needs: they no longer reach the ground, and don't show.
            int off = 0;
            foreach (var g in legs.Where((_, i) => picks.All(p => p.Leg != i)))
            {
                g.suspensionTravel = 0.001f;
                if (g.gearCollider != null) g.gearCollider.enabled = false;
                foreach (var r in LegRoot(root, g.transform).GetComponentsInChildren<Renderer>(true)) r.enabled = false;
                off++;
            }
            // A leg with a model of its own (which folds by itself, PartMover) stands on the stock leg, unseen.
            var modelled = meshes.Where(m => m.Role == MeshData.Cover && m.Covers?.Gear is int k && k >= 0 && k < design.Gear.Count).Select(m => design.Gear[m.Covers!.Gear!.Value]).ToList();
            foreach (var p in picks.Where(p => modelled.Any(m => Math.Abs(m.Position[0] - gearDefs[p.Wheel].Position[0]) < 0.02 && Math.Abs(m.Position[2] - gearDefs[p.Wheel].Position[2]) < 0.02)))
                foreach (var r in LegRoot(root, legs[p.Leg].transform).GetComponentsInChildren<Renderer>(true)) r.enabled = false;
            if (skids)
                foreach (var p in picks) foreach (var r in LegRoot(root, legs[p.Leg].transform).GetComponentsInChildren<Renderer>(true)) r.enabled = false;
            else if (design.IsHelicopter())
                ReachBody(prefab, meshes, picks.Select(p => (LegRoot(root, legs[p.Leg].transform), gearDefs[p.Wheel])), toRoot, notes);
            int missing = contact.Count - picks.Select(p => p.Wheel).Distinct().Count();

            // It spawns standing on its lowest wheel (the others settle onto the ground).
            float lowest = stands.Count > 0 ? stands.Min(s => s.y) : contact.Min(c => c.y);
            def.spawnOffset = new Vector3(def.spawnOffset.x, -lowest + 0.03f, def.spawnOffset.z);

            if (movedBack > 0)
                Warn($"In the game it balances {cg.z - real.z:0.00} m further back than in the builder (its fuel sits in the {_donorName}'s tanks), so {movedBack} of its main wheels stand further back to keep it off its tail.");
            notes.Add($"own gear: real centre of gravity z {real.z:0.00} (design {cg.z:0.00}), {movedBack} main wheels moved back; {picks.Count - copies.Count} of {stockLegs} stock legs under the design's {contact.Count} wheels, {off} switched off, {missing} wheels without a leg; " +
                      $"spawn height {def.spawnOffset.y:0.00} m; [{string.Join("; ", log)}]");
            Change(skids ? "It stands on its skids, where you placed them."
                : $"It stands on its own landing gear: wheels where you placed them, their size, strut travel, steering and brakes ({picks.Count - copies.Count} of the {_donorName}'s legs moved there{(copies.Count > 0 ? $", {copies.Count} more made like them" : "")}).");
            if (copies.Count > 0 || copyLog.Count > 0) notes.Add($"more legs: {copies.Count} made like {string.Join(", ", copies.Keys.Select(c => legs[like[legs.IndexOf(c)]].name))} {string.Join("; ", copyLog)}");
            if (fixedLegs > 0 && !skids)
            {
                notes.Add($"{fixedLegs} legs stay down in flight");
                Change($"Its landing gear is fixed: {(fixedLegs == picks.Count ? "the wheels stay down" : fixedLegs + " of its wheels stay down")} in flight, with their drag.");
            }
            if (missing > 0)
                Warn($"{missing} of its wheels got no leg: OpenPlane couldn't make another one of the {_donorName}'s. It stands on the others.");
        }

        /// <summary>A strut from each wheel leg to the body where the stock leg, at its stock length, ends short of it.</summary>
        private static void ReachBody(GameObject prefab, List<MeshData> meshes, IEnumerable<(Transform leg, GearDef wheel)> legs, Func<double[], Vector3> toRoot, List<string> notes)
        {
            var root = prefab.transform;
            Material? metal = null; var log = new List<string>();
            foreach (var (leg, wheel) in legs)
            {
                if (!(OpenPlane.Core.Skin.Seats.LegTop(wheel, meshes) is double[] top)) continue;
                var to = toRoot(top);
                var b = new Bounds(); bool any = false;
                foreach (var r in leg.GetComponentsInChildren<Renderer>(true))
                {
                    var mesh = r is SkinnedMeshRenderer sk ? sk.sharedMesh : r.GetComponent<MeshFilter>()?.sharedMesh;
                    if (!r.enabled || r.forceRenderingOff || mesh == null) continue;
                    for (int i = 0; i < 8; i++)
                    {
                        var corner = mesh.bounds.center + Vector3.Scale(mesh.bounds.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                        var q = root.InverseTransformPoint(r.transform.TransformPoint(corner));
                        if (!any) { b = new Bounds(q, Vector3.zero); any = true; } else b.Encapsulate(q);
                    }
                }
                if (!any || b.SqrDistance(to) < 0.0025f) continue;
                var from = new Vector3(b.center.x, Mathf.Max(b.center.y, b.max.y - 0.12f), b.center.z);
                metal ??= new DesignVisuals.MaterialFactory(prefab, null).Solid(new Color(0.55f, 0.56f, 0.57f), 0.4f, 0.4f);
                var go = new GameObject("OpenPlane leg strut");
                go.transform.SetPositionAndRotation(root.position, root.rotation);
                go.AddComponent<MeshFilter>().sharedMesh = HelicopterVisuals.Rods((from, to, Mathf.Clamp((float)wheel.WheelRadius * 0.2f, 0.035f, 0.08f)));
                go.AddComponent<MeshRenderer>().sharedMaterial = metal;
                go.transform.SetParent(leg, true);
                log.Add($"{Vector3.Distance(from, to):0.00} m at z {to.z:0.0}");
            }
            if (log.Count > 0) notes.Add("struts from the wheels up to the body: " + string.Join(", ", log));
        }

        /// <summary>The plane's centre of gravity as built (root space): every part's weight at its centre, plus fuel at its tanks.</summary>
        private static Vector3 RealCg(GameObject prefab, float fuelFraction)
        {
            var root = prefab.transform;
            var rt = prefab.GetComponent<OwnAirframeRuntime>();
            // Each part's weight where its centre of mass really is: own parts at their lift points, stock parts at their old
            // centres (both pinned at runtime; their hit boxes have changed, so the colliders no longer tell).
            var at = new Dictionary<UnitPart, Vector3>();
            if (rt != null)
            {
                for (int i = 0; i < rt.Parts.Length && i < rt.LocalCom.Length; i++)
                    if (rt.Parts[i] != null) at[rt.Parts[i]] = root.InverseTransformPoint(rt.Parts[i].transform.TransformPoint(rt.LocalCom[i]));
                for (int i = 0; i < rt.BodyParts.Length && i < rt.BodyCom.Length; i++)
                    if (rt.BodyParts[i] != null) at[rt.BodyParts[i]] = root.InverseTransformPoint(rt.BodyParts[i].transform.TransformPoint(rt.BodyCom[i]));
            }
            Vector3 Where(UnitPart p) => at.TryGetValue(p, out var w) ? w : PartCentre(root, p);
            double total = 0; var sum = Vector3.zero;
            foreach (var p in prefab.GetComponentsInChildren<UnitPart>(true))
            {
                if (!(p.mass > 0)) continue;
                sum += Where(p) * p.mass; total += p.mass;
            }
            foreach (var t in prefab.GetComponentsInChildren<FuelTank>(true))
            {
                var part = t.part != null ? t.part : t.GetComponent<UnitPart>() ?? t.GetComponentInParent<UnitPart>();
                if (part == null) continue;
                double m = Mathf.Max(0, t.fuelCapacity) * fuelFraction;
                sum += Where(part) * (float)m; total += m;
            }
            return total > 0 ? sum / (float)total : Vector3.zero;
        }

        /// <summary>
        /// The share of the weight each wheel carries at rest: the smallest loads that hold the weight up and balance it about
        /// the centre of gravity, fore and aft and side to side (a minimum-norm solution; a wheel that would pull is set to a
        /// small share).
        /// </summary>
        private static double[] StaticLoads(List<Vector3> wheels, Vector3 cg, double weight)
        {
            int n = wheels.Count;
            var loads = new double[n];
            if (n == 0) return loads;
            bool sides = wheels.Max(w => w.x) - wheels.Min(w => w.x) > 0.2f;
            var rows = new List<double[]> { Enumerable.Repeat(1.0, n).ToArray(), wheels.Select(w => (double)(w.z - cg.z)).ToArray() };
            var b = new List<double> { weight, 0 };
            if (sides) { rows.Add(wheels.Select(w => (double)(w.x - cg.x)).ToArray()); b.Add(0); }
            int m = rows.Count;
            var aat = new double[m, m];
            for (int i = 0; i < m; i++)
                for (int j = 0; j < m; j++)
                    aat[i, j] = Enumerable.Range(0, n).Sum(k => rows[i][k] * rows[j][k]);
            var y = Solve(aat, b.ToArray());
            if (y == null) { for (int k = 0; k < n; k++) loads[k] = weight / n; return loads; }
            for (int k = 0; k < n; k++) loads[k] = Enumerable.Range(0, m).Sum(i => rows[i][k] * y[i]);
            for (int k = 0; k < n; k++) if (!(loads[k] > 0.03 * weight / n)) loads[k] = 0.03 * weight / n;
            double sum = loads.Sum();
            for (int k = 0; k < n; k++) loads[k] *= weight / sum;
            return loads;
        }

        /// <summary>Gaussian elimination with partial pivoting; null when singular.</summary>
        private static double[]? Solve(double[,] a, double[] b)
        {
            int n = b.Length;
            var m = new double[n, n + 1];
            for (int i = 0; i < n; i++) { for (int j = 0; j < n; j++) m[i, j] = a[i, j]; m[i, n] = b[i]; }
            for (int c = 0; c < n; c++)
            {
                int p = c;
                for (int r = c + 1; r < n; r++) if (Math.Abs(m[r, c]) > Math.Abs(m[p, c])) p = r;
                if (Math.Abs(m[p, c]) < 1e-9) return null;
                for (int j = 0; j <= n; j++) { var t = m[c, j]; m[c, j] = m[p, j]; m[p, j] = t; }
                for (int r = 0; r < n; r++)
                {
                    if (r == c) continue;
                    double f = m[r, c] / m[c, c];
                    for (int j = c; j <= n; j++) m[r, j] -= f * m[c, j];
                }
            }
            var x = new double[n];
            for (int i = 0; i < n; i++) x[i] = m[i, n] / m[i, i];
            return x;
        }
    }
}
