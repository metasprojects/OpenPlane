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
        /// <summary>The way a rotor turns: 1 clockwise seen from above, -1 the other way.</summary>
        private static int Way(RotorShaft s) => s.turnDirection == RotorShaft.TurnDirection.clockwise ? 1 : -1;

        /// <summary>Main rotors that get a shaft each: which of the design's, which way they turn, and what each lifts.</summary>
        private sealed class RotorGroup
        {
            public string Name = "";
            public int[] Index = new int[0], Turns = new int[0];
            public double[] Share = new double[0], Numbers = new double[0];
            public bool Separate;
            public double Lever;
            public RotorPair? Pair;
            public readonly List<string> Warnings = new List<string>();
        }

        private static RotorGroup Group(RotorPair p)
        {
            var g = new RotorGroup { Name = p.Layout + " pair, both lift", Index = new[] { p.First, p.Second }, Turns = p.Turns, Share = p.Share, Numbers = p.Numbers(), Separate = p.Separate, Lever = p.Lever, Pair = p };
            if (p.TurnedBack) g.Warnings.Add("Both its main rotors turn the same way, so it would spin; in the game one of them turns back.");
            if (p.Separate && System.Math.Abs(p.TrueShare - 0.5) > 0.25) g.Warnings.Add("Its balance point is not well between its two rotors, so one of them lifts nearly everything and it hangs nose or tail down. Move the rotors, or the weight.");
            return g;
        }

        private static RotorGroup Group(RotorSet s, List<RotorDef> mains, double[] balance)
        {
            var g = new RotorGroup { Name = $"{s.Count} main rotors, all lift", Index = s.Index, Turns = s.Turns, Share = s.Share, Numbers = s.Numbers(), Separate = s.Separate, Lever = s.Lever };
            g.Warnings.AddRange(Helicopter.SetNotes(mains, balance).Where(n => n.bad).Select(n => n.text));
            return g;
        }

        /// <summary>The stock shaft that can be copied for a third rotor and more: nothing else hangs on its hub. Null (with the reason in the log) when neither can.</summary>
        private static RotorShaft? ShaftToCopy(List<RotorShaft> shafts, List<string> notes)
        {
            foreach (var s in shafts.Take(2).OrderByDescending(s => shafts.Count(o => o != s && o.unitPart != null && s.unitPart != null && s.unitPart.transform.IsChildOf(o.unitPart.transform))))
            {
                var hub = s.unitPart != null ? s.unitPart.transform : null;
                string? why = hub == null || hub.parent == null ? "it stands on no part" : !s.transform.IsChildOf(hub) || (s.hubRotator != null && !s.hubRotator.IsChildOf(hub)) ? "its shaft is not on its hub"
                    : hub.GetComponentsInChildren<RotorShaft>(true).Length != 1 || hub.GetComponentsInChildren<UnitPart>(true).Length != 1 ? "another part hangs on it" : null;
                if (why == null) return s;
                notes.Add($"{s.name} can't be copied: {why}");
            }
            return null;
        }

        /// <summary>A copy's pictures: seen and hidden with the original's, without the simpler ones the stock piece shows from far away.</summary>
        private static void AsItsOriginal(Aircraft? aircraft, Transform from, Transform to, HashSet<Renderer> near)
        {
            var mine = from.GetComponentsInChildren<Renderer>(true); var its = to.GetComponentsInChildren<Renderer>(true);
            if (mine.Length != its.Length) return;
            var blades = new HashSet<Renderer>(to.GetComponentsInChildren<SwashRotor>(true).SelectMany(r => r.segments ?? new SwashRotor.RotorSegment[0]).Where(g => g?.meshRenderer != null).Select(g => (Renderer)g.meshRenderer));
            var outside = new List<Renderer>();
            for (int i = 0; i < its.Length; i++)
            {
                if (its[i] is MeshRenderer && !near.Contains(mine[i]) && !blades.Contains(its[i])) UnityEngine.Object.DestroyImmediate(its[i]);
                else if (aircraft?.exteriorRenderers != null && Array.IndexOf(aircraft.exteriorRenderers, mine[i]) >= 0) outside.Add(its[i]);
            }
            if (outside.Count > 0) aircraft!.exteriorRenderers = aircraft.exteriorRenderers.Concat(outside).ToArray();
        }

        /// <summary>
        /// As many blades on a shaft as were drawn, evenly round it: real ones, each with its own lift, drag, bending and damage. Together they weigh, lift and
        /// drag what the stock ones do, so the rotor flies the same; a rotor with more blades loses less with one. A rotor drawn with the stock number is left as it is.
        /// </summary>
        private static void SetBlades(GameObject prefab, RotorShaft s, int drawn, List<string> log)
        {
            var stock = (s.rotors ?? new SwashRotor[0]).Where(r => r != null && r.hinge != null).ToList();
            int n = Helicopter.Blades(drawn);
            if (drawn < 1 || stock.Count == 0 || n == stock.Count) return;
            var folds = (s.rotorHinges ?? new RotorShaft.RotorHinge[0]).Where(h => h?.hinge != null).Select(h => h.hinge).ToList();
            // (A blade without a folding hinge, if there is one.)
            var first = stock.OrderBy(r => folds.Any(f => f.IsChildOf(r.hinge)) ? 1 : 0).First();
            var hinge = first.hinge;
            string? why = hinge.parent == null || !first.transform.IsChildOf(hinge) || (first.segments ?? new SwashRotor.RotorSegment[0]).Any(g => g?.transform != null && !g.transform.IsChildOf(hinge)) ? "its blade is not all on its hinge"
                : stock.Any(r => r != first && (r.hinge.IsChildOf(hinge) || hinge.IsChildOf(r.hinge) || r.hinge.parent != hinge.parent)) ? "its blades hang on each other"
                : hinge.GetComponentInChildren<UnitPart>(true) != null || hinge.GetComponentInChildren<RotorShaft>(true) != null ? "its blade holds a part" : null;
            if (why != null) { log.Add($"{s.name} keeps its {stock.Count} blades: {why}"); return; }

            var aircraft = prefab.GetComponent<Aircraft>();
            var near = HelicopterVisuals.Rotor(prefab);
            foreach (var f in folds.Where(f => f.IsChildOf(hinge))) f.localEulerAngles = Vector3.zero;
            var blades = new List<SwashRotor> { first };
            for (int b = 1; b < n; b++)
            {
                var turn = Quaternion.AngleAxis(360f * b / n, Vector3.up);
                var go = UnityEngine.Object.Instantiate(hinge.gameObject, hinge.parent, false);
                go.name = $"{hinge.name} OpenPlane {b + 1}";
                go.transform.localPosition = turn * hinge.localPosition; go.transform.localRotation = turn * hinge.localRotation; go.transform.localScale = hinge.localScale;
                AsItsOriginal(aircraft, hinge, go.transform, near);
                blades.Add(go.GetComponentInChildren<SwashRotor>(true));
            }
            foreach (var r in stock.Where(r => r != first)) UnityEngine.Object.DestroyImmediate(r.hinge.gameObject);
            if (aircraft != null && aircraft.exteriorRenderers != null) aircraft.exteriorRenderers = aircraft.exteriorRenderers.Where(r => r != null).ToArray();
            s.rotors = blades.ToArray();
            // (They don't fold on the ground: the game's hinges were the stock blades'.)
            s.rotorHinges = new RotorShaft.RotorHinge[0];
            float each = stock.Count / (float)n;
            s.liftNumber *= each; s.dragBase *= each; s.dragExponent *= each; s.bladeMass *= each;
            s.flapSpringUp *= each; s.flapSpringDown *= each; s.flapDamp *= each;
            log.Add($"{s.name}: {n} real blades for the stock {stock.Count}, each x{each:0.00}");
        }

        /// <summary>
        /// Two main rotors or more on a stock helicopter with two shafts: each gets a shaft of its own (from the third on a copy of a stock one), at its own hub, with its
        /// own size, speed, blades and share of the weight. All are driven by the engines through the game's gearbox, and break and get hit on their own. Apart from
        /// each other they steer as <see cref="RotorPair"/> or <see cref="RotorSet"/> says (<see cref="RotorPairRig"/>); on one mast as the stock ones do.
        /// </summary>
        private static void FitRotorShafts(GameObject prefab, AircraftDesign design, FlightReport flight, Func<double[], Vector3> toRoot, float m, Vector3 cg,
                                           List<RotorShaft> shafts, List<RotorDef> mains, RotorGroup group, List<string> notes)
        {
            var root = prefab.transform;
            var log = new List<string>();
            int n = group.Index.Length;
            var want = group.Index.Select(i => mains[i]).ToArray();
            // Each rotor takes the shaft that already turns its way.
            var real = new RotorShaft[n];
            real[0] = shafts.Take(2).FirstOrDefault(s => Way(s) == group.Turns[0]) ?? shafts[0];
            real[1] = shafts.Take(2).First(s => s != real[0]);
            var original = n > 2 ? ShaftToCopy(shafts, log) : null;
            // The upper stock hub hangs on the lower one: apart, each stands on the body by itself, so losing one doesn't take the other along.
            if (group.Separate)
                for (int i = 0; i < 2; i++)
                    if (real[i].unitPart.transform.IsChildOf(real[1 - i].unitPart.transform)) StandAlone(real[i].unitPart, real[1 - i].unitPart, log);
            if (original != null)
            {
                var hub = original.unitPart.transform; var near = HelicopterVisuals.Rotor(prefab);
                for (int i = 2; i < n; i++)
                {
                    var go = UnityEngine.Object.Instantiate(hub.gameObject, hub.parent, false);
                    go.name = $"{hub.name} OpenPlane {i + 1}";
                    AsItsOriginal(prefab.GetComponent<Aircraft>(), hub, go.transform, near);
                    real[i] = go.GetComponentInChildren<RotorShaft>(true);
                    real[i].name = $"{original.name} {i + 1}";
                }
                // All the hubs weigh what the two did, and sound as loud.
                float mass = (real[0].unitPart.mass + real[1].unitPart.mass) / n;
                foreach (var s in real) { s.unitPart.mass = mass; s.volume *= Mathf.Sqrt(2f / n); }
                log.Add($"{n - 2} more shafts like {original.name}, each hub {mass:0} kg");
            }
            for (int i = 0; i < n; i++)
                if (Way(real[i]) != group.Turns[i])
                {
                    real[i].turnDirection = group.Turns[i] > 0 ? RotorShaft.TurnDirection.clockwise : RotorShaft.TurnDirection.anticlockwise;
                    real[i].phaseLag = -real[i].phaseLag; real[i].yawCollective = -real[i].yawCollective;
                }

            var hubs = want.Select(r => toRoot(r.Position)).ToArray();
            if (!group.Separate)
            {
                // One mast: over the balance point, as with one rotor.
                float z = hubs.Average(h => h.z), level = Mathf.Clamp(z, cg.z - (float)Helicopter.MastReachM, cg.z + (float)Helicopter.MastReachM);
                if (Mathf.Abs(level - z) > 0.01f) Change($"Its rotors' mast sits {Mathf.Abs(z - cg.z):0.0} m {(z > cg.z ? "in front of" : "behind")} the balance point; in the game it is moved over it so the helicopter hangs level.");
                for (int i = 0; i < n; i++) hubs[i].z += level - z;
            }
            for (int i = 0; i < n; i++)
            {
                // The blades strike whatever body is in their way, so a disc that sits in it goes up over it.
                float top = BodyTop(toRoot, hubs[i], (float)want[i].RadiusM, hubs.Where((_, j) => j != i).ToList()), up = top + 0.3f - hubs[i].y;
                log.Add($"rotor {group.Index[i] + 1} clears the body by {hubs[i].y - top:0.00} m");
                if (up > 0.02f) { up = Mathf.Min(up, 1f); hubs[i].y += up; Change($"One of its rotors sat {up:0.0} m too low for its blades to clear the body; it stands that much higher in the game."); }
            }

            double margin = flight.Hover != null && flight.Hover.PowerMargin > 0 ? flight.Hover.PowerMargin : 1.3;
            float spare = Mathf.Clamp((float)(margin / 1.3), 0.8f, 1.5f), drive = 0;
            // The one others hang on first: a hub that hangs on it is put in its own place afterwards.
            foreach (int i in Enumerable.Range(0, n).OrderBy(a => real.Count(o => o != real[a] && real[a].unitPart.transform.IsChildOf(o.unitPart.transform))))
            {
                var s = real[i]; var r = want[i];
                float stock = s.hubRadius + s.bladeLength, share = m * 2f * (float)group.Share[i];
                float k = stock > 0.1f ? Mathf.Clamp((float)r.RadiusM / stock, 0.3f, 3f) : 1f;
                float v = r.Rpm > 0 ? Mathf.Clamp((float)(r.Rpm / s.nominalRPM) * k, 0.8f, 1.25f) : 1f;
                float w = v / k, lift = share / (v * v), torque = share * k, power = share * v * spare;
                drive += power / 2;
                SetBlades(prefab, s, r.Blades, log);
                var was = root.InverseTransformPoint(s.transform.position);
                s.unitPart.transform.position += root.TransformPoint(hubs[i]) - s.transform.position;
                (s.hubRotator != null ? s.hubRotator : s.transform).localScale *= k;
                s.bladeLength *= k; s.hubRadius *= k;
                s.liftNumber *= lift; s.dragBase *= lift; s.dragExponent *= lift;
                s.bladeMass *= share / (w * w * k);
                s.flapSpringUp *= torque; s.flapSpringDown *= torque; s.flapDamp *= torque / w;
                s.nominalRPM *= w; s.nominalPower *= power;
                s.torqueLimit *= torque * Mathf.Max(1f, spare); s.shaftFriction *= torque;
                log.Add($"{s.name} ({was.x:0.0},{was.y:0.0},{was.z:0.0})->({hubs[i].x:0.0},{hubs[i].y:0.0},{hubs[i].z:0.0}) turns {(group.Turns[i] > 0 ? "cw" : "ccw")}, lifts {group.Share[i] * 100:0} %, radius x{k:0.00}, rpm x{w:0.00}, weight x{share:0.00}, power x{power:0.00}");
            }
            // One gearbox: as much torque goes into the shafts that turn one way as into the others, or the body turned by what was left over (a tandem that carried 64 % in front: 25 degrees a second).
            var even = RotorGear.Even(group.Turns, real.Select(s => (double)s.nominalPower / s.nominalRPM).ToArray());
            var held = RotorGear.Even(group.Turns, real.Select(s => (double)s.torqueLimit).ToArray());
            for (int i = 0; i < n; i++) { real[i].nominalPower *= (float)even[i]; real[i].torqueLimit *= (float)held[i]; }
            if (even.Any(e => System.Math.Abs(e - 1) > 0.005)) log.Add("gearbox torque x" + string.Join("/", even.Select(e => $"{e:0.00}")));
            foreach (var e in prefab.GetComponentsInChildren<TurbineEngine>(true)) { e.maxPower *= drive; e.maxFuelConsumption *= drive; }
            foreach (var f in prefab.GetComponentsInChildren<DuctedFan>(true).Where(f => f != null && f.rotorShaft == null))
            {
                if (group.Separate) { f.nominalPower = 1f; f.maxPower = 1f; f.yawCoef = 0f; log.Add($"pusher fan {f.name} off"); }
                else { f.area *= Mathf.Sqrt(m); f.nominalPower *= drive; f.maxPower *= drive; log.Add($"pusher fan {f.name} x{drive:0.00}"); }
            }
            // (The stock helicopter's switch between pushing ahead and back, for the fans that are off.)
            if (group.Separate) foreach (var c in prefab.GetComponentsInChildren<CompoundHeloController>(true)) UnityEngine.Object.DestroyImmediate(c);

            int Own(int rotor) => Array.IndexOf(group.Index, rotor);
            var places = mains.Select((r, a) => Own(a) >= 0 ? hubs[Own(a)] : toRoot(r.Position)).ToList();
            var ours = mains.Select((r, a) => real[Own(a) >= 0 ? Own(a) : Enumerable.Range(0, n).OrderBy(i => (hubs[i] - places[a]).sqrMagnitude).First()]).ToList();
            for (int i = 0; i < mains.Count; i++)
            {
                var mast = prefab.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == HelicopterVisuals.Mast + " " + (i + 1));
                if (mast == null) continue;
                float foot = root.InverseTransformPoint(mast.position).y;
                mast.position = root.TransformPoint(new Vector3(places[i].x, foot, places[i].z));
                mast.localScale = new Vector3(1, Mathf.Max(0.1f, places[i].y - foot), 1);
            }

            var rig = prefab.AddComponent<RotorPairRig>();
            rig.Shafts = real; rig.Numbers = group.Numbers.Select(x => (float)x).ToArray(); rig.Weight = m;
            float Blade(RotorShaft s)
            {
                var hub = s.hubRotator != null ? s.hubRotator : s.transform;
                var hinge = s.rotors.FirstOrDefault(b => b != null && b.hinge != null)?.hinge;
                if (hinge == null) return 0;
                var d = hub.InverseTransformDirection(hinge.forward);
                return Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
            }
            if (group.Pair != null)
            {
                rig.GearedTo = new[] { -1, want[0].Blades == want[1].Blades ? 0 : -1 };
                rig.BladeOffsets = new[] { 0f, (float)group.Pair.BladeOffset(want[0].Blades, Blade(real[0]), Blade(real[1])) };
            }
            else
            {
                var mesh = RotorSet.Mesh(want, group.Turns, real.Select(s => (double)Blade(s)).ToArray());
                rig.GearedTo = mesh.Select(g => g.to).ToArray(); rig.BladeOffsets = mesh.Select(g => (float)g.offset).ToArray();
            }

            log.Insert(0, $"{group.Name}, balance point z {cg.z:0.00} x {cg.x:0.00}" + (group.Separate ? $", lever {group.Lever:0.000}" : ""));
            try { log.Add(RotorLooks.Draw(prefab, prefab.GetComponent<Aircraft>(), ours, mains, places, DesignMaterials.PaintOf(design))); }
            catch (Exception e) { log.Add("your rotors could not be drawn, the stock ones show: " + e.Message); }
            foreach (var w in group.Warnings) Warn(w);
            if (group.Pair != null && mains.Count > 2) Warn($"Two of its {mains.Count} main rotors lift (the biggest); the others turn with them.");
            notes.Add("rotors: " + string.Join("; ", log));
        }

        /// <summary>A hub that hung on another hub, hung on what that one hangs on, as strongly as the stronger of the two.</summary>
        private static void StandAlone(UnitPart part, UnitPart from, List<string> log)
        {
            var holder = from.transform.parent;
            var body = holder != null ? holder.GetComponentInParent<UnitPart>(true) : null;
            if (holder == null || body == null) { log.Add($"{part.name} stays on {from.name} (no body part found)"); return; }
            part.transform.SetParent(holder, true);
            part.parentUnit = from.parentUnit;
            if (part is AeroPart mine && from is AeroPart other)
            {
                var theirs = (other.joints ?? new PartJoint[0]).Where(j => j != null).ToList();
                var held = theirs.Select(j => j.connectedPart).FirstOrDefault(p => p != null && p != part) ?? body;
                var own = (mine.joints ?? new PartJoint[0]).Where(j => j != null).ToList();
                if (own.Count == 0) own.Add(new PartJoint { breakSound = theirs.Select(j => j.breakSound).FirstOrDefault(s => s != null) });
                // (One joint: a second one went to the hub it no longer stands on.)
                var joint = own[0];
                joint.connectedPart = held; joint.anchor = null;
                joint.breakForce = Mathf.Max(joint.breakForce, theirs.Select(j => j.breakForce).DefaultIfEmpty(0).Max());
                joint.breakTorque = Mathf.Max(joint.breakTorque, theirs.Select(j => j.breakTorque).DefaultIfEmpty(0).Max());
                mine.joints = new[] { joint };
                log.Add($"{part.name} on {held.name} by itself (holds {joint.breakForce / 100:0} kN, {joint.breakTorque / 100:0} kN·m)");
            }
        }

        /// <summary>How high the drawn body reaches under a rotor's disc (root space), apart from the masts.</summary>
        private static float BodyTop(Func<double[], Vector3> toRoot, Vector3 hub, float radius, List<Vector3> otherHubs)
        {
            if (_drawn?.Body == null || !_drawn.Body.isReadable) return hub.y - 1f;
            var offset = toRoot(new double[3]);
            float top = float.NegativeInfinity;
            foreach (var p in _drawn.Body.vertices)
            {
                var v = p + offset;
                float d = new Vector2(v.x - hub.x, v.z - hub.z).magnitude;
                if (d < Mathf.Min(1.2f, radius * 0.25f) || d > radius || otherHubs.Any(o => new Vector2(v.x - o.x, v.z - o.z).magnitude < 1.5f)) continue;
                top = Mathf.Max(top, v.y);
            }
            return float.IsInfinity(top) ? hub.y - 1f : top;
        }

        /// <summary>
        /// The gun built into the stock helicopter's nose. The game loads it on every helicopter made from it, 300 kg with its rounds: on one of
        /// 0.8 t that moved the balance point in front of the front wheels, so it fell on its nose as it appeared, took damage, and its pilot got out.
        /// A design without a gun has none; a light one carries fewer rounds. Before the weapons step, which trims the loadouts to match.
        /// </summary>
        private static void HelicopterGun(GameObject prefab, AircraftDesign design, float ratio, List<string> notes)
        {
            var sets = prefab.GetComponentInChildren<WeaponManager>(true)?.hardpointSets;
            if (sets == null) return;
            bool wanted = (design.Guns ?? new List<GunDef>()).Any(g => !Turrets.Is(g));
            foreach (var set in sets.Where(s => s != null && IsGunSet(s) && !IsOwnTurret(s)))
            {
                float mount = (set.weaponOptions ?? new List<WeaponMount>()).Select(MountMass).DefaultIfEmpty(0).Max();
                if (!wanted)
                {
                    set.weaponOptions = new List<WeaponMount> { null! };
                    notes.Add($"built-in gun off ({mount:0} kg): the design has none");
                    continue;
                }
                if (ratio >= 0.9f) continue;
                foreach (var gun in set.hardpoints.Where(h => h != null).SelectMany(h => (h.BuiltInWeapons ?? new Weapon[0]).Concat((h.BuiltInTurrets ?? new Turret[0]).Where(t => t != null).SelectMany(t => t.GetComponentsInChildren<Gun>(true)))).OfType<Gun>().Distinct())
                {
                    int all = gun.magazineCapacity * (gun.magazines + 1), some = Helicopter.Rounds(all, ratio);
                    if (some >= all) continue;
                    gun.magazines = Mathf.Max(0, some / Mathf.Max(1, gun.magazineCapacity) - 1);
                    gun.magazineCapacity = Mathf.Min(gun.magazineCapacity, some);
                    notes.Add($"built-in gun: {all} -> {gun.magazineCapacity * (gun.magazines + 1)} rounds");
                }
            }
        }

        /// <summary>Whether it stands: with its built-in gun's weight on, its balance point has to stay between its feet.</summary>
        private static void StandsOnItsFeet(GameObject prefab, FlightReport flight, Vector3 cg, List<string> notes)
        {
            var root = prefab.transform;
            var feet = prefab.GetComponentsInChildren<LandingGear>(true).Where(g => g != null && g.enabled && g.gameObject.activeSelf && g.castPoint != null).Select(g => root.InverseTransformPoint(g.castPoint.position).z).ToList();
            if (feet.Count < 2) return;
            float mass = Mathf.Max(1f, (float)flight.GrossMassKg), at = mass * cg.z, guns = 0;
            foreach (var set in (prefab.GetComponentInChildren<WeaponManager>(true)?.hardpointSets ?? new HardpointSet[0]).Where(s => s != null && IsGunSet(s) && s.weaponOptions != null && s.weaponOptions.Any(o => o != null)))
                foreach (var h in set.hardpoints.Where(h => h?.part != null))
                {
                    float kg = set.weaponOptions.Where(o => o != null).Max(o => o.emptyMass) +
                               (h.BuiltInWeapons ?? new Weapon[0]).OfType<Gun>().Where(g => g.info != null).Sum(g => g.info.massPerRound * g.magazineCapacity * (g.magazines + 1));
                    guns += kg; at += kg * PartCentre(root, h.part).z;
                }
            float z = at / (mass + guns);
            notes.Add($"stands: balance z {z:0.00} with {guns:0} kg of gun, feet from z {feet.Min():0.00} to {feet.Max():0.00}");
            if (z > feet.Max() - 0.1f) Warn($"Its gun weighs {guns:0} kg and pulls its balance point {(z > feet.Max() ? "in front of its front feet, so it falls" : "close to its front feet, so it may fall")} on its nose when it stands. Put the feet further forward, or take the gun off.");
            else if (z < feet.Min() + 0.1f) Warn("Its balance point is behind its rear feet, so it falls on its tail when it stands. Put the feet further back.");
        }
    }

    /// <summary>
    /// Flies rotors that stand apart. The game gives every rotor the pilot's stick; here each gets its own (<see cref="RotorPair.Mix"/>, <see cref="RotorSet.Mix"/>).
    /// A shaft between them keeps them at one speed, blades between blades. Only on helicopters with two main rotors or more.
    /// </summary>
    [DefaultExecutionOrder(50)]
    internal sealed class RotorPairRig : MonoBehaviour
    {
        public RotorShaft[] Shafts = new RotorShaft[0];
        public float[] Numbers = new float[0];
        /// <summary>The design's weight over the stock helicopter's.</summary>
        public float Weight = 1f;
        /// <summary>For each rotor the one its blades pass between (-1: none), and how far round it is set against it (degrees).</summary>
        public int[] GearedTo = new int[0];
        public float[] BladeOffsets = new float[0];

        private Aircraft? _aircraft;
        private RotorPair? _pair;
        private RotorSet? _set;
        private ControlInputs[] _own = new ControlInputs[0];
        private float _torque, _next;

        private void Start()
        {
            _aircraft = GetComponent<Aircraft>();
            var numbers = Numbers.Select(n => (double)n).ToArray();
            _pair = Shafts.Length == 2 ? RotorPair.From(numbers) : null;
            _set = Shafts.Length > 2 ? RotorSet.From(numbers) : null;
            if (_aircraft == null || (_pair == null && _set?.Count != Shafts.Length)) { enabled = false; return; }
            if (!(_pair?.Separate ?? _set!.Separate)) return;
            _own = Shafts.Select(_ => new ControlInputs()).ToArray();
            for (int i = 0; i < Shafts.Length; i++) if (Shafts[i] != null) Shafts[i].inputs = _own[i];
        }

        private static bool Turning(RotorShaft s) => s != null && !s.detached;

        private void FixedUpdate()
        {
            if (_aircraft == null || (_pair == null && _set == null)) return;
            Gear();
            if (_own.Length > 0)
            {
                float left = 0;
                foreach (var s in Shafts) if (Turning(s)) left -= s.torqueFromEngine * s.directionMult;
                _torque = Mathf.Lerp(_torque, left * 0.001f / Mathf.Max(0.05f, Weight), 0.1f);
                var stick = _aircraft.GetInputs();
                if (_pair != null)
                {
                    var (a, b) = _pair.Mix(stick.pitch, stick.roll, stick.yaw, stick.throttle, _torque);
                    Tell(stick, a, b);
                }
                else
                {
                    var all = _set!.Mix(stick.pitch, stick.roll, stick.yaw, stick.throttle, _torque);
                    Tell(stick, all.ToArray());
                }
                if (!_aircraft.remoteSim && _aircraft.rb != null) foreach (var s in Shafts) if (Turning(s)) Lever(s);
            }
            if (Plugin.SelfTest.Value && Time.time >= _next) { _next = Time.time + 1f; Say(); }
        }

        /// <summary>
        /// Gives each rotor its stick. Steering tilts the rotors against each other, and the game's rotors also twist their hub across the tilt, by the way they turn
        /// (measured in flight: a full tilt to the side gives 193 and 166 kN·m of pitch to 93 and 108 of roll). On the stock helicopter, both told the same, that cancels;
        /// tilted against each other it adds up: at full steering 450 kN·m nose down against the 330 that full back stick has. So at speed, where the air on the body
        /// steers as well, they tilt against each other by a third at most, and the nose stays the stick's. In the hover they have all of it.
        /// </summary>
        private void Tell(ControlInputs stick, params RotorStick[] to)
        {
            float against = Mathf.Lerp(1f, 0.33f, Mathf.InverseLerp(10f, 30f, _aircraft!.speed));
            float pitch = to.Average(s => (float)s.Pitch), roll = to.Average(s => (float)s.Roll);
            for (int i = 0; i < _own.Length && i < to.Length; i++)
            {
                var own = _own[i];
                own.pitch = pitch + ((float)to[i].Pitch - pitch) * against; own.roll = roll + ((float)to[i].Roll - roll) * against;
                own.yaw = 0; own.throttle = (float)to[i].Collective; own.brake = stick.brake; own.customAxis1 = stick.customAxis1;
            }
        }

        /// <summary>
        /// Far from the player the game moves a plane as one piece and lets each rotor pull at its balance point, wherever it stands: the pull gets
        /// its lever back. (Close by every hub is a body of its own, and pulls where it is.)
        /// </summary>
        private void Lever(RotorShaft s)
        {
            var rb = _aircraft!.rb;
            if (s.unitPart == null || s.unitPart.rb != rb || s.frameSamples < 1) return;
            rb.AddTorque(Vector3.Cross(s.transform.position - rb.worldCenterOfMass, s.forceAndTorque.force / s.frameSamples));
        }

        /// <summary>The shafts between the rotors that are still on: one speed (each its own share of its full speed), and blades that pass between each other's.</summary>
        private void Gear()
        {
            float push = 0, inertia = 0; int on = 0;
            foreach (var s in Shafts)
            {
                if (!Turning(s)) continue;
                float full = s.angularSpeedNominal, j = s.momentOfInertia * full * full;
                if (!(full > 0.1f)) return;
                push += j * s.angularSpeed / full; inertia += j; on++;
            }
            if (on < 2 || !(inertia > 0)) return;
            float speed = push / inertia;
            foreach (var s in Shafts) if (Turning(s)) s.angularSpeed = speed * s.angularSpeedNominal;
            // (A rotor stands after the one it is geared to in no fixed order, so each is set from the first of its row outwards.)
            for (int round = 0, left = Shafts.Length; round < Shafts.Length && left > 0; round++)
            {
                left = 0;
                for (int i = 0; i < Shafts.Length && i < GearedTo.Length; i++)
                {
                    int to = GearedTo[i];
                    if (to < 0 || Depth(i) != round + 1) { if (to >= 0 && Depth(i) > round + 1) left++; continue; }
                    RotorShaft a = Shafts[to], b = Shafts[i];
                    if (!Turning(a) || !Turning(b) || Mathf.Abs(a.angularSpeedNominal / b.angularSpeedNominal - 1f) >= 0.01f) continue;
                    b.angularPosition = Mathf.Repeat(BladeOffsets[i] * Mathf.Deg2Rad + (a.directionMult == b.directionMult ? a.angularPosition : -a.angularPosition), 2f * Mathf.PI);
                }
            }
        }

        private int Depth(int i) { int d = 0; while (i >= 0 && i < GearedTo.Length && GearedTo[i] >= 0 && d <= GearedTo.Length) { i = GearedTo[i]; d++; } return d; }

        private void Say()
        {
            string One(RotorShaft s) => s == null ? "gone" : $"{(s.detached ? "LOST " : "")}{s.currentThrust / 1000f:0.0} kN, collective {s.swashPlateCollective:0.00}, tilt {s.swashPlatePitch:0.00}/{s.swashPlateRoll:0.00}, {s.GetRPMRatio() * 100:0} % rpm";
            string[] names = { "first", "second", "third", "fourth", "fifth", "sixth", "seventh", "eighth" };
            var i = _aircraft!.GetInputs();
            Plugin.Log.LogInfo($"[Rotors] {_aircraft.definition?.unitName} t={Time.time:0.0} {_pair?.Layout ?? Shafts.Length + " rotors"}: {string.Join("; ", Shafts.Select((s, n) => names[n % 8] + " " + One(s)))}; stick p{i.pitch:0.00} r{i.roll:0.00} y{i.yaw:0.00} t{i.throttle:0.00}; " +
                               $"leftover torque {_torque:0.0}; {Body()}");
        }

        /// <summary>For the test flight: where it balances, how fast it turns, and the turning force each rotor's pull gives it there (kN·m; nose down, nose right, left roll).</summary>
        private string Body()
        {
            var rb = _aircraft!.rb;
            if (rb == null) return "no body";
            var t = rb.transform; var spin = t.InverseTransformDirection(rb.angularVelocity) * Mathf.Rad2Deg; var at = t.InverseTransformPoint(rb.worldCenterOfMass);
            string F(Vector3 v, string f) => $"({v.x.ToString(f)},{v.y.ToString(f)},{v.z.ToString(f)})";
            var pulls = Shafts.Where(Turning).Select(s => s.unitPart == null || s.unitPart.rb != rb || s.frameSamples < 1 ? "own body"
                : F(t.InverseTransformDirection(Vector3.Cross(s.transform.position - rb.worldCenterOfMass, s.forceAndTorque.force / s.frameSamples)) / 1000f, "0.0") + " from z " + t.InverseTransformPoint(s.transform.position).z.ToString("0.00")
                  + " + hub " + F(t.InverseTransformDirection(s.forceAndTorque.torque / s.frameSamples) / 1000f, "0.0"));
            return $"{rb.mass:0} kg, balance {F(at, "0.00")}, turns {F(spin, "0.0")} deg/s, pulls {string.Join(" ", pulls)}";
        }
    }
}
