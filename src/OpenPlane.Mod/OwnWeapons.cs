using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Mirage;
using NuclearOption.SavedMission;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using UnityEngine;
using Object = UnityEngine.Object;

namespace OpenPlane.Mod
{
    /// <summary>One of a plane's own missiles or bombs, made from a stock one: never the stock weapon itself, which stays as it is.</summary>
    internal sealed class OwnWeapon
    {
        public MunitionDef Def = new MunitionDef();
        public MunitionReport Numbers = new MunitionReport();
        public MissileDefinition Missile = null!;
        public WeaponInfo Info = null!;
        public readonly List<OwnRack> Racks = new List<OwnRack>();
    }

    /// <summary>A rack with one or two of them: the stock rack it copies, and whether it is one for a weapons bay.</summary>
    internal sealed class OwnRack { public WeaponMount Mount = null!, From = null!; public bool Bay; public int Count; }

    internal static partial class DesignVisuals
    {
        /// <summary>A weapon's body and its materials.</summary>
        internal static (Mesh mesh, Material[] materials) Weapon(MunitionDef m, string id, GameObject from, bool carried)
        {
            return Solid(MunitionMesh.Build(m, carried), MunitionMesh.Materials(m), m.Name, id, new MaterialFactory(from, null));
        }

        /// <summary>A solid with materials of its own (a weapon, an engine) as the game draws it. The id keeps its materials apart from others'.</summary>
        internal static (Mesh mesh, Material[] materials) Solid(MeshData data, List<MaterialDef> materials, string name, string id, MaterialFactory made)
        {
            var d = new AircraftDesign { Id = id, Materials = materials };
            data.Materials = Enumerable.Range(0, materials.Count).ToArray();
            var b = new Builder();
            AddMesh(b, data, true);
            var g = b.Build(name + " (OpenPlane)", default, false);
            return (g.Mesh!, g.Keys.Select(k => made.For(d, k, false, false)).ToArray());
        }
    }

    internal static partial class PlaneBuilder
    {
        /// <summary>Each plane's own weapons, for the game's lists (<see cref="RegisterOwnWeapons"/>).</summary>
        internal static readonly Dictionary<AircraftDefinition, List<OwnWeapon>> OwnWeapons = new Dictionary<AircraftDefinition, List<OwnWeapon>>();

        /// <summary>
        /// Makes the design's own weapons: a copy of the nearest stock weapon (seeker, fuse, smoke, sound) with the design's body,
        /// weight, motor, fins and warhead, and copies of its racks to hang it from.
        /// </summary>
        private static List<OwnWeapon> MakeOwnWeapons(AircraftDefinition def, AircraftDesign design, List<string> notes)
        {
            var made = new List<OwnWeapon>();
            if (design.Munitions == null || design.Munitions.Count == 0) return made;
            OwnWeapons[def] = made;
            var log = new List<string>();
            int n = 0;
            foreach (var m in design.Munitions)
            {
                n++;
                var r = Munitions.Of(m);
                WeaponMount? Rack(string? key) => key != null && Encyclopedia.WeaponLookup != null && Encyclopedia.WeaponLookup.TryGetValue(key, out var w) && w != null && w.prefab != null && w.info != null ? w : null;
                // The stock weapon it is built on, or the nearest of its kind this version of the game still has.
                var s = r.Stock; var single = Rack(s.Single);
                if (single == null)
                    foreach (var other in Munitions.Stock.Where(o => o.Kind == s.Kind).OrderBy(o => Math.Abs(Math.Log(o.MassKg / s.MassKg))))
                        if ((single = Rack(other.Single)) != null) { s = other; break; }
                var stock = single?.info.weaponPrefab != null ? single.info.weaponPrefab.GetComponent<Missile>() : null;
                if (single == null || stock == null || !(stock.definition is MissileDefinition stockDef))
                {
                    log.Add($"{m.Name}: no stock weapon to build it on");
                    Warn($"Its own weapon \"{m.Name}\" was left out: this version of the game has no weapon of that kind to build it on.");
                    continue;
                }

                string key = $"{def.jsonKey}.w{n}";
                var o2 = new OwnWeapon { Def = m, Numbers = r };
                try { Make(o2, key, m, r, s, single, stock, stockDef, def.unitPrefab, Rack); }
                catch (Exception e) { log.Add($"{m.Name}: {e.Message}"); DiscardWeapon(o2); Warn($"Its own weapon \"{m.Name}\" couldn't be made in the game."); continue; }
                made.Add(o2);
                log.Add($"{key} \"{m.Name}\" on {s.Label}: {r.MassKg:0} kg, {r.RangeKm:0.0} km, racks {string.Join(" ", o2.Racks.Select(q => q.From.jsonKey))}");
            }
            notes.Add("own weapons: " + string.Join("; ", log));
            return made;
        }

        private static void Make(OwnWeapon own, string key, MunitionDef m, MunitionReport r, StockMunition s, WeaponMount single, Missile stock, MissileDefinition stockDef,
                                 GameObject plane, Func<string?, WeaponMount?> rack)
        {
            float R = (float)m.DiameterM / 2, L = (float)m.LengthM, wide = (float)Math.Max(m.DiameterM, Math.Max(m.FinSpanM, m.CanardSpanM));
            var flying = DesignVisuals.Weapon(m, key, plane, false);
            var carried = m.WingSpanM > 0 ? DesignVisuals.Weapon(m, key, plane, true) : flying;

            // The missile itself.
            var prefab = Object.Instantiate(stock.gameObject, Registry.Holder);
            prefab.name = key;
            var missile = prefab.GetComponent<Missile>();
            var info = own.Info = Object.Instantiate(single.info);
            var d = own.Missile = Object.Instantiate(stockDef);
            d.name = d.jsonKey = key; d.unitPrefab = prefab; d.unitName = m.Name; d.dontAutomaticallyAddToEncyclopedia = false;
            d.description = $"A weapon of a plane made in OpenPlane, built on the {s.Label}.";
            d.mass = (float)r.MassKg; d.value = (float)r.PriceM; d.length = L; d.width = d.height = wide;
            float front = (float)((m.DiameterM * m.DiameterM) / (s.DiameterM * s.DiameterM));
            d.radarSize = stockDef.radarSize * Mathf.Clamp(front, 0.2f, 6f);
            missile.definition = d; missile.info = info;
            missile.mass = (float)r.MassKg; missile.finArea = (float)r.FinAreaM2;
            // The stock curve lifted or lowered, so its smallest drag is this body's.
            var curve = missile.dragCurve; float shift = (float)(r.DragAreaM2 / r.FinAreaM2) - curve.Evaluate(Mathf.PI / 360f);
            var keys = curve.keys;
            for (int i = 0; i < keys.Length; i++) keys[i].value = Mathf.Max(0.002f, keys[i].value + shift);
            missile.dragCurve = new AnimationCurve(keys) { preWrapMode = curve.preWrapMode, postWrapMode = curve.postWrapMode };
            if (missile.gLimit > 0 || m.Kind == MunitionDef.Heat || m.Kind == MunitionDef.Radar) missile.gLimit = (float)r.GLimit;
            // How briskly it swings round: with more fin for its weight, and slower for a longer body.
            float brisk = Mathf.Clamp((float)(r.FinAreaM2 / r.MassKg / (s.FinAreaM2 / s.MassKg)) * (float)(s.LengthM / m.LengthM), 0.4f, 2f);
            missile.torque *= brisk;
            missile.blastYield = (float)r.Blast; missile.pierceDamage = (float)r.Pierce;
            missile.motors = Motors(missile.motors, r);

            // The new body is drawn in metres on the missile's root: a stock one drawn at another scale hands that to its other pieces.
            var scale = prefab.transform.localScale;
            if ((scale - Vector3.one).sqrMagnitude > 1e-6f)
            {
                foreach (Transform c in prefab.transform) { c.localPosition = Vector3.Scale(c.localPosition, scale); c.localScale = Vector3.Scale(c.localScale, scale); }
                prefab.transform.localScale = Vector3.one;
            }
            float tail = -L / 2;
            var own0 = stock.GetComponent<MeshFilter>();
            if (own0 != null && own0.sharedMesh != null) tail -= own0.sharedMesh.bounds.min.z * scale.z;
            else tail += (float)s.LengthM / 2;
            Dress(prefab.transform, flying);
            // Its flame, smoke and tail camera go to the new tail.
            foreach (Transform c in prefab.transform) if (c.GetComponent<MeshFilter>() == null || c.GetComponent<VLSBooster>() != null) c.localPosition += new Vector3(0, 0, tail);
            foreach (var hull in prefab.GetComponents<CapsuleCollider>()) { hull.direction = 2; hull.center = Vector3.zero; hull.radius = R * 1.1f; hull.height = L; }

            info.name = key; info.weaponPrefab = prefab; info.weaponName = m.Name; info.shortName = Registry.ShortCode(m.Name); info.description = d.description;
            info.maxSpeed = -1f; info.pierceDamage = (float)r.Pierce; info.blastDamage = single.info.blastDamage * (float)(s.BlastKg > 0 ? r.Blast / s.BlastKg : 1);
            info.targetRequirements.maxRange = (float)(r.RangeKm * 1000);
            info.SetMassPerRound(d.mass); info.SetCostPerRound(d.value);

            // Its racks: the ones it fits on.
            bool two = wide <= s.SpanM * 1.2 + 0.05 && m.LengthM <= s.LengthM * 1.25;
            foreach (var (name, count, bay, ok) in new[] { (s.Single, 1, false, true), (s.Double, 2, false, two), (s.Bay, 1, true, true), (s.BayDouble, 2, true, two) })
            {
                var from = ok ? rack(name) : null;
                if (from == null) continue;
                var w = Object.Instantiate(from);
                w.name = w.jsonKey = $"{key}.{(bay ? "bay" : "rack")}{count}";
                w.info = info; w.description = d.description; w.dontAutomaticallyAddToEncyclopedia = false;
                w.prefab = Object.Instantiate(from.prefab, Registry.Holder); w.prefab.name = w.jsonKey;
                var on = w.prefab.GetComponentsInChildren<MountedMissile>(true);
                if (on.Length == 0) { Object.Destroy(w.prefab); Object.Destroy(w); continue; }
                foreach (var one in on)
                {
                    one.info = info;
                    // A thicker body hangs lower, and further out on a rack for two.
                    var at = w.prefab.transform.InverseTransformPoint(one.transform.position);
                    float more = R - (float)s.DiameterM / 2;
                    at += new Vector3(Mathf.Abs(at.x) > 0.05f ? Mathf.Sign(at.x) * more : 0, -more, 0);
                    one.transform.position = w.prefab.transform.TransformPoint(at);
                    Dress(one.transform, carried);
                    foreach (var hull in one.GetComponents<CapsuleCollider>()) { hull.direction = 2; hull.center = Vector3.zero; hull.radius = R; hull.height = L; }
                    // The rail's own size doesn't stretch it.
                    var big = one.transform.lossyScale; var root = w.prefab.transform.lossyScale; var now = one.transform.localScale;
                    one.transform.localScale = new Vector3(now.x * root.x / big.x, now.y * root.y / big.y, now.z * root.z / big.z);
                }
                float drag = (float)Math.Max(0.2, Math.Min(8, r.DragAreaM2 / s.DragAreaM2));
                w.drag = from.emptyDrag + (from.drag - from.emptyDrag) * drag;
                w.RCS = from.emptyRCS + (from.RCS - from.emptyRCS) * Mathf.Clamp(front, 0.2f, 6f);
                w.ammo = on.Length; w.mass = from.emptyMass + d.mass * on.Length;
                w.mountName = on.Length > 1 ? $"{m.Name} x{on.Length}" : m.Name;
                own.Racks.Add(new OwnRack { Mount = w, From = from, Bay = bay, Count = on.Length });
            }
            if (own.Racks.Count == 0) throw new InvalidOperationException("no rack to hang it on");
        }

        /// <summary>The motor's stages, each keeping a stock stage's flame, smoke and sound.</summary>
        private static Missile.Motor[] Motors(Missile.Motor[] stock, MunitionReport r)
        {
            if (stock == null || stock.Length == 0 || r.Motors.Length == 0) return new Missile.Motor[0];
            var copy = typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic)!;
            return r.Motors.Select((stage, i) =>
            {
                var from = stock[Math.Min(i, stock.Length - 1)];
                var one = (Missile.Motor)copy.Invoke(from, null);
                one.IR_intensity = from.IR_intensity * Mathf.Clamp(Mathf.Sqrt((float)stage.thrust / Mathf.Max(1f, from.thrust)), 0.3f, 3f);
                one.thrust = (float)stage.thrust; one.burnTime = (float)stage.burn; one.fuelMass = (float)stage.fuel;
                if (i > 0) one.delayTimer = 0;
                return one;
            }).ToArray();
        }

        /// <summary>Puts a weapon's body on an object in place of the stock one and its separate fins.</summary>
        private static void Dress(Transform on, (Mesh mesh, Material[] materials) body)
        {
            foreach (var f in on.GetComponentsInChildren<MeshFilter>(true))
                if (f.transform != on && f.GetComponent<VLSBooster>() == null)
                {
                    f.sharedMesh = Empty;
                    if (f.GetComponent<MeshRenderer>() is MeshRenderer gone) gone.enabled = false;
                }
            var mine = on.GetComponent<MeshFilter>(); if (mine == null) mine = on.gameObject.AddComponent<MeshFilter>();
            var draw = on.GetComponent<MeshRenderer>(); if (draw == null) draw = on.gameObject.AddComponent<MeshRenderer>();
            mine.sharedMesh = body.mesh; draw.sharedMaterials = body.materials; draw.enabled = true;
        }

        /// <summary>
        /// Offers the plane's own weapons on its stations: where the builder hung one, and on every station that takes its kind and
        /// can bear it. Returns, for each station it was hung on in the builder, the rack that is loaded from the start.
        /// </summary>
        private static Dictionary<int, WeaponMount> OfferOwnWeapons(List<OwnWeapon> own, HardpointSet[] sets, Dictionary<int, List<string>?> allowsBySet, Dictionary<int, HashSet<string>> carries,
                                                                    HashSet<int> noRules, IList<string>? never, float emptyKg, List<string> notes)
        {
            var loaded = new Dictionary<int, WeaponMount>();
            if (own.Count == 0) return loaded;
            var log = new List<string>();
            for (int i = 0; i < sets.Length; i++)
            {
                var set = sets[i];
                if (set?.weaponOptions == null || set.hardpoints == null || IsGunSet(set) || noRules.Contains(i) || !allowsBySet.ContainsKey(i)) continue;
                bool bay = set.hardpoints.Any(h => h?.bayDoors != null && h.bayDoors.Length > 0) || set.weaponOptions.Any(w => w != null && w.missileBay);
                allowsBySet.TryGetValue(i, out var allows);
                carries.TryGetValue(i, out var hung);
                var options = set.weaponOptions.ToList();
                foreach (var w in own)
                {
                    bool here = hung != null && hung.Contains(w.Def.Id);
                    if (!here && (set.weaponOptions.All(q => q == null) || (never != null && never.Contains(w.Def.StationKind)) || (allows != null && allows.Count > 0 && !allows.Contains(w.Def.StationKind)))) continue;
                    foreach (var rack in w.Racks.Where(q => q.Bay == bay).DefaultIfEmpty(here ? w.Racks[0] : null!))
                    {
                        if (rack == null || (!here && rack.Mount.mass > emptyKg * 0.3f)) continue;
                        options.Add(rack.Mount);
                        // The stock plane's own pylon for the stock rack shows for this one too.
                        foreach (var hp in set.hardpoints)
                            if (hp?.pylonOptions != null)
                                hp.pylonOptions = hp.pylonOptions.Concat(hp.pylonOptions.Where(p => p != null && p.mount == rack.From)
                                    .Select(p => new Hardpoint.HardpointPylon { cargo = p.cargo, mount = rack.Mount, renderer = OwnPylon(p.renderer) }).ToList()).ToArray();
                        if (here && !loaded.ContainsKey(i)) loaded[i] = rack.Mount;
                        log.Add($"#{i} {rack.Mount.mountName}{(here ? " (loaded)" : "")}");
                    }
                }
                set.weaponOptions = options;
            }
            notes.Add("own weapons offered: " + (log.Count > 0 ? string.Join("; ", log) : "nowhere"));
            if (log.Count > 0) Change($"It carries weapons of its own ({string.Join(", ", own.Select(w => w.Def.Name))}), with the seekers of the game's {string.Join(", ", own.Select(w => w.Numbers.BasedOn).Distinct())}.");
            return loaded;
        }

        /// <summary>Every rack of every plane's own weapons.</summary>
        internal static IEnumerable<OwnRack> OwnRacks() => OwnWeapons.Values.SelectMany(w => w).SelectMany(w => w.Racks);

        /// <summary>A second pylon like that one. The game shows the first entry that fits and hides the rest, so no two may share one.</summary>
        private static Renderer? OwnPylon(Renderer? of)
        {
            if (of == null) return null;
            var copy = Object.Instantiate(of.gameObject, of.transform.parent);
            copy.name = of.name + " (own weapon)";
            return copy.GetComponent<Renderer>();
        }

        /// <summary>Loads the racks hung in the builder into a preset.</summary>
        private static void LoadOwnWeapons(Loadout loadout, Dictionary<int, WeaponMount> loaded)
        {
            foreach (var kv in loaded)
            {
                while (loadout.mounts.Count <= kv.Key) loadout.mounts.Add(Loadout.Mount.Empty);
                loadout.mounts[kv.Key] = Loadout.Mount.FromWeaponMountSafe(kv.Value);
            }
        }

        /// <summary>Adds a plane's own weapons to the game's lists, right after the plane, in the same order on every machine.</summary>
        internal static void RegisterOwnWeapons(Encyclopedia enc, AircraftDefinition def, Func<string, int> hash)
        {
            if (!OwnWeapons.TryGetValue(def, out var own)) return;
            foreach (var w in own)
            {
                w.Missile.unitPrefab.GetComponent<NetworkIdentity>().PrefabHash = hash(w.Missile.jsonKey);
                enc.missiles.Add(w.Missile);
                Encyclopedia.Lookup.Add(w.Missile.jsonKey, w.Missile);
                ((INetworkDefinition)w.Missile).LookupIndex = enc.IndexLookup.Count;
                enc.IndexLookup.Add(w.Missile);
                foreach (var rack in w.Racks)
                {
                    enc.weaponMounts.Add(rack.Mount);
                    Encyclopedia.WeaponLookup.Add(rack.Mount.jsonKey, rack.Mount);
                    ((INetworkDefinition)rack.Mount).LookupIndex = enc.IndexLookup.Count;
                    enc.IndexLookup.Add(rack.Mount);
                }
            }
        }

        /// <summary>Frees the weapons of a plane that couldn't be added.</summary>
        internal static void DiscardOwnWeapons(AircraftDefinition def)
        {
            if (!OwnWeapons.TryGetValue(def, out var own)) return;
            foreach (var w in own) DiscardWeapon(w);
            OwnWeapons.Remove(def);
        }

        private static void DiscardWeapon(OwnWeapon w)
        {
            foreach (var rack in w.Racks) { Object.Destroy(rack.Mount.prefab); Object.Destroy(rack.Mount); }
            w.Racks.Clear();
            if (w.Missile != null) { if (w.Missile.unitPrefab != null) Object.Destroy(w.Missile.unitPrefab); Object.Destroy(w.Missile); }
            if (w.Info != null) Object.Destroy(w.Info);
        }
    }
}
