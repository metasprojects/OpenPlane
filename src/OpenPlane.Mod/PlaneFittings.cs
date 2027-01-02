using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using UnityEngine;

namespace OpenPlane.Mod
{
    /// <summary>
    /// The stock plane's fittings on the design's own shape: flares leave its sides, the targeting camera looks out from under its
    /// nose, the navigation lights sit on its wingtips and the vapour and contrails trail from its own tips and engines. And the
    /// design's own defences: how many flares, a jammer, a laser. Works on the inactive prefab copy.
    /// </summary>
    internal static class PlaneFittings
    {
        /// <summary>The design's shape as the fittings need it, in the prefab's root frame.</summary>
        private sealed class Shape
        {
            public Func<double[], Vector3> ToRoot = null!;
            public List<MeshData> Meshes = null!;
            public double Front, Back;
            public Vector3 TipL, TipR, RootL, RootR;
            public bool Body, Wings;

            public static Shape Of(AircraftDesign d, List<MeshData> meshes, Func<double[], Vector3> toRoot)
            {
                var s = new Shape { ToRoot = toRoot, Meshes = meshes };
                (s.Front, s.Back) = BodySection.Ends(meshes);
                s.Body = s.Front > s.Back;
                var flat = d.Wings.Where(w => w.Up != null && System.Math.Abs(w.Up[1]) > 0.6).ToList();
                if (flat.Count > 0)
                {
                    var r = flat.OrderByDescending(w => System.Math.Max(w.TipLeading[0], w.RootLeading[0])).First();
                    var l = flat.OrderBy(w => System.Math.Min(w.TipLeading[0], w.RootLeading[0])).First();
                    Vector3 Mid(double[] a, double[] b, double k) => toRoot(new[] { a[0] + (b[0] - a[0]) * k, a[1] + (b[1] - a[1]) * k, a[2] + (b[2] - a[2]) * k });
                    s.TipR = Mid(r.TipLeading, r.TipTrailing, 0.6); s.TipL = Mid(l.TipLeading, l.TipTrailing, 0.6);
                    // The leading edge a third of the way out: where a strake or slat sheds its vapour.
                    s.RootR = Mid(r.RootLeading, r.TipLeading, 0.15); s.RootL = Mid(l.RootLeading, l.TipLeading, 0.15);
                    s.Wings = s.TipR.x > 0.3f && s.TipL.x < -0.3f;
                }
                return s;
            }

            /// <summary>A place on the skin at <paramref name="z"/>: side -1 to 1 across it, height 0 (belly) to 1 (back).</summary>
            public Vector3? Skin(double z, double side, double height, double gap = 0.03)
            {
                var c = BodySection.At(Meshes, z);
                if (!c.Any) return null;
                double x = side == 0 ? 0 : (side > 0 ? c.MaxX + gap : c.MinX - gap) * System.Math.Abs(side);
                return ToRoot(new[] { x, c.MinY + (c.MaxY - c.MinY) * height - (height <= 0 ? gap : 0), z });
            }
        }

        internal static void Apply(GameObject prefab, Aircraft aircraft, AircraftDefinition donor, AircraftDesign design, List<MeshData> meshes,
                                   Func<double[], Vector3> toRoot, List<string> notes, Action<string, List<string>, Action> step)
        {
            var shape = Shape.Of(design, meshes, toRoot);
            step("defences", notes, () => Defences(prefab, aircraft, design, notes));
            if (shape.Body) step("flare positions", notes, () => Flares(prefab, shape, notes));
            if (shape.Body) step("targeting camera", notes, () => Camera(prefab, shape, design, notes));
            step("navigation lights", notes, () => Lights(prefab, shape, notes));
            step("vapour", notes, () => Vapour(prefab, design, shape, notes));
            step("HUD extras", notes, () => HudExtras(aircraft, donor, notes));
            if (design.Protection != null) step("armour", notes, () => Protect(prefab, design.Protection, notes));
        }

        // ------------------------------------------------------------------ armour

        /// <summary>
        /// The plate the design has: the body, cockpit and engines get all of it, the wings half; the control surfaces stay as
        /// they are. The blast it takes goes with it, as on the game's own planes.
        /// </summary>
        private static void Protect(GameObject prefab, ProtectionDef p, List<string> notes)
        {
            int body = 0, wings = 0, tanks = 0;
            if (p.AnyPlate())
            {
                // Which part holds the pilot, and which ones an engine.
                var seats = new HashSet<UnitPart?>(prefab.GetComponentsInChildren<Pilot>(true).Select(x => x.GetComponentInParent<UnitPart>(true)));
                var engines = new HashSet<UnitPart?>(prefab.GetComponentsInChildren<Component>(true).Where(x => x is Turbojet || x is TurbineEngine || x is IEngine).Select(x => x.GetComponentInParent<UnitPart>(true)));
                foreach (var part in prefab.GetComponentsInChildren<UnitPart>(true))
                {
                    if (!(PlaneSystems.Get(part, "armorProperties") is ArmorProperties a)) continue;
                    bool wing = part is AeroPart ap && ap.wingArea > 0;
                    if (wing && part.GetComponentsInChildren<ControlSurface>(true).Any(c => c.transform == part.transform)) continue;
                    if (!(p.At(wing ? nameof(p.Wings) : seats.Contains(part) ? nameof(p.Cockpit) : engines.Contains(part) ? nameof(p.Engines) : "") is double plate)) continue;
                    float v = (float)plate;
                    a.pierceArmor = v;
                    a.blastArmor = Mathf.Max(a.blastArmor, 50 + 0.55f * v);
                    if (wing) wings++; else body++;
                }
            }
            if (p.SelfSealing == true)
                foreach (var t in prefab.GetComponentsInChildren<FuelTank>(true))
                {
                    PlaneSystems.Scale(t, "leakPerHP", 0.2f); PlaneSystems.Scale(t, "maxLeakRate", 0.2f);
                    PlaneSystems.Scale(t, "ignitionPierceMin", 2f); PlaneSystems.Scale(t, "ignitionPierceMax", 2f);
                    tanks++;
                }
            notes.Add($"protection: armour {p.Armor ?? "stock"} (cockpit {p.Cockpit ?? "same"}, engines {p.Engines ?? "same"}, wings {p.Wings ?? "same"}) on {body} body parts and {wings} wing parts, {tanks} self-sealing tanks");
        }

        // ------------------------------------------------------------------ defences

        private static void Defences(GameObject prefab, Aircraft aircraft, AircraftDesign design, List<string> notes)
        {
            var s = design.Sensors;
            if (s == null || s.Own != true) return;
            var said = new List<string>();
            var ejectors = prefab.GetComponentsInChildren<FlareEjector>(true);
            if (ejectors.Length > 0 && (!s.Countermeasures || s.Flares.HasValue))
            {
                int before = ejectors.Sum(e => e.ammo), want = s.Countermeasures ? Mathf.Clamp(s.Flares ?? before, 0, 600) : 0;
                for (int i = 0; i < ejectors.Length; i++) ejectors[i].ammo = want / ejectors.Length + (i < want % ejectors.Length ? 1 : 0);
                said.Add($"flares {before} -> {want}");
            }
            var jammers = prefab.GetComponentsInChildren<RadarJammer>(true);
            if (!s.Jammer) { foreach (var j in jammers) UnityEngine.Object.DestroyImmediate(j); if (jammers.Length > 0) said.Add("jammer taken out"); }
            else if (jammers.Length == 0 && prefab.GetComponentInChildren<PowerSupply>(true) != null)
                said.Add(Borrow<RadarJammer>(prefab, aircraft, aircraft.gameObject) ? "jammer added" : "no stock jammer to copy");
            var lasers = prefab.GetComponentsInChildren<LaserDesignator>(true);
            if (!s.TargetingPod) { foreach (var l in lasers) UnityEngine.Object.DestroyImmediate(l); if (lasers.Length > 0) said.Add("laser taken out"); }
            else if (lasers.Length == 0)
            {
                var cam = prefab.GetComponentInChildren<TargetCam>(true);
                said.Add(cam != null && Borrow<LaserDesignator>(prefab, aircraft, cam.gameObject) ? "laser added" : "no place for a laser");
            }
            if (said.Count > 0) notes.Add("defences: " + string.Join(", ", said));
        }

        /// <summary>
        /// Gives the plane a component it doesn't have, set up as on the first stock plane that has one: its numbers, sounds and
        /// pictures are the game's; what pointed at that plane points at this one.
        /// </summary>
        private static bool Borrow<T>(GameObject prefab, Aircraft aircraft, GameObject host) where T : Component
        {
            var from = Encyclopedia.i.aircraft.Where(a => a != null && a.unitPrefab != null && !PlaneSystems.Signatures.ContainsKey(a))
                                   .Select(a => a.unitPrefab.GetComponentInChildren<T>(true)).FirstOrDefault(c => c != null);
            if (from == null) return false;
            var to = host.AddComponent<T>();
            for (Type? type = typeof(T); type != null && type != typeof(MonoBehaviour); type = type.BaseType)
                foreach (var f in type.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly))
                {
                    if (f.IsInitOnly || f.IsLiteral || (!f.IsPublic && !Attribute.IsDefined(f, typeof(SerializeField)))) continue;
                    if (typeof(Aircraft).IsAssignableFrom(f.FieldType)) f.SetValue(to, aircraft);
                    else if (typeof(UnitPart).IsAssignableFrom(f.FieldType)) f.SetValue(to, host.GetComponentInParent<UnitPart>(true));
                    else if (typeof(Component).IsAssignableFrom(f.FieldType) || f.FieldType == typeof(GameObject)) continue;   // that plane's own pieces
                    else f.SetValue(to, f.GetValue(from));
                }
            return true;
        }

        // ------------------------------------------------------------------ places

        private static void Flares(GameObject prefab, Shape shape, List<string> notes)
        {
            int n = 0;
            double z = shape.Back + 0.3 * (shape.Front - shape.Back);
            var moved = new HashSet<Transform>();
            foreach (var e in prefab.GetComponentsInChildren<FlareEjector>(true))
            {
                if (!(PlaneSystems.Get(e, "ejectionPoints") is FlareEjector.EjectionPoint[] points)) continue;
                for (int i = 0; i < points.Length; i++)
                {
                    var t = points[i]?.transform;
                    if (t == null || !moved.Add(t)) continue;
                    float x = prefab.transform.InverseTransformPoint(t.position).x;
                    int side = Mathf.Abs(x) > 0.05f ? (int)Mathf.Sign(x) : i % 2 == 0 ? 1 : -1;
                    var p = shape.Skin(z - 0.35 * (i / 2), side, 0.3);
                    if (p == null) continue;
                    // Out and down from the skin, so they clear the wing and the tail.
                    t.position = prefab.transform.TransformPoint(p.Value);
                    t.rotation = prefab.transform.rotation * Quaternion.LookRotation(new Vector3(side * 0.8f, -0.55f, -0.25f).normalized, Vector3.forward);
                    n++;
                }
            }
            if (n > 0) notes.Add($"{n} flare dispensers on the design's sides");
        }

        private static void Camera(GameObject prefab, Shape shape, AircraftDesign design, List<string> notes)
        {
            double length = shape.Front - shape.Back;
            foreach (var cam in prefab.GetComponentsInChildren<TargetCam>(true))
            {
                var fwd = PlaneSystems.Get(cam, "camMountForward") as Transform;
                var rear = PlaneSystems.Get(cam, "camMountRear") as Transform;
                var land = PlaneSystems.Get(cam, "camMountLanding") as Transform;
                var under = shape.Skin(shape.Front - 0.12 * length, 0, 0, 0.15);
                var middle = shape.Skin(shape.Front - 0.5 * length, 0, 0, 0.15);
                if (under == null || middle == null) return;
                void Put(Transform? t, Vector3 p)
                {
                    if (t == null || t == cam.transform) return;
                    t.position = prefab.transform.TransformPoint(p);
                }
                Put(fwd, under.Value); Put(rear, middle.Value); Put(land, middle.Value);
                // With the wheels down the game shows its landing camera; by its setting on every plane, or only on those that land upright.
                bool upright = design.Engines != null && design.Engines.Any(e => e.Hover == true);
                PlaneSystems.Set(cam, "vtolLandingCam", upright);
                foreach (var laser in cam.GetComponentsInParent<Aircraft>(true).SelectMany(a => a.GetComponentsInChildren<LaserDesignator>(true)))
                    // The laser needs the same clear view. Where it shares its object with other parts, it stays put.
                    if (laser.GetComponents<Component>().Length <= 2 && laser.transform.childCount == 0) laser.transform.position = prefab.transform.TransformPoint(under.Value);
                notes.Add($"targeting camera under the design's nose at {under.Value.ToString("0.0")}");
            }
        }

        private static void Lights(GameObject prefab, Shape shape, List<string> notes)
        {
            if (!shape.Wings && !shape.Body) return;
            int tips = 0, body = 0;
            foreach (var nav in prefab.GetComponentsInChildren<NavLights>(true))
            {
                if (!(PlaneSystems.Get(nav, "navLights") is Array lights)) continue;
                var all = lights.Cast<object>().Where(l => l != null).SelectMany(l => PlaneSystems.Get(l, "objects") as GameObject[] ?? new GameObject[0])
                                .Where(o => o != null && o.GetComponentInParent<LandingGear>(true) == null).Distinct()
                                .Select(o => (o, p: prefab.transform.InverseTransformPoint(o.transform.position))).ToList();
                float widest = all.Count > 0 ? all.Max(x => Mathf.Abs(x.p.x)) : 0;
                foreach (var (o, p) in all)
                {
                    Vector3 to;
                    if (shape.Wings && widest > 1f && Mathf.Abs(p.x) > 0.6f * widest) { to = p.x > 0 ? shape.TipR : shape.TipL; tips++; }
                    else if (shape.Body && Mathf.Abs(p.x) < 0.3f)
                    {
                        // On the back or the belly, as far along the plane as on the stock one.
                        double k = Mathf.Clamp01(Mathf.InverseLerp(-6f, 6f, p.z));
                        var s = shape.Skin(shape.Back + (0.1 + 0.8 * k) * (shape.Front - shape.Back), 0, p.y >= 0 ? 1 : 0, 0.05);
                        if (s == null) continue;
                        to = s.Value; body++;
                    }
                    else continue;
                    o.transform.position = prefab.transform.TransformPoint(to);
                    foreach (var r in o.GetComponentsInChildren<Renderer>(true)) PlaneEngines.Effects.Add(r);
                }
            }
            if (tips + body > 0) notes.Add($"navigation lights: {tips} on the design's wingtips, {body} on its body");
        }

        private static void Vapour(GameObject prefab, AircraftDesign design, Shape shape, List<string> notes)
        {
            var exits = EngineExits.Find(design, shape.Meshes);
            var said = new List<string>();
            Transform Place(string name, Vector3 p)
            {
                var t = new GameObject("OpenPlane " + name).transform;
                t.SetParent(prefab.transform, false);
                t.localPosition = p;
                return t;
            }
            foreach (var effect in prefab.GetComponentsInChildren<VaporEffect>(true))
            {
                if (!(PlaneSystems.Get(effect, "emitters") is VaporEmitter[] emitters)) continue;
                float widest = emitters.Where(e => e?.emitTransforms != null).SelectMany(e => e.emitTransforms).Where(t => t != null)
                                       .Select(t => Mathf.Abs(prefab.transform.InverseTransformPoint(t.position).x)).DefaultIfEmpty(0).Max();
                foreach (var e in emitters)
                {
                    if (e?.emitTransforms == null) continue;
                    var at = e.emitTransforms.Where(t => t != null).ToList();
                    if (at.Count == 0) continue;
                    bool contrail = (bool)PlaneSystems.Get(e, "contrail")!, transonic = (bool)PlaneSystems.Get(e, "transonic")!, local = (bool)PlaneSystems.Get(e, "localSpace")!;
                    float out1 = at.Max(t => Mathf.Abs(prefab.transform.InverseTransformPoint(t.position).x));
                    if (contrail)
                    {
                        if (exits.Count == 0) continue;
                        e.emitTransforms = exits.Select(x => Place("contrail", shape.ToRoot(x.Position))).ToArray();
                        said.Add($"contrails from {exits.Count} engines");
                    }
                    else if (transonic) continue;   // the cone sits round the middle of the plane, where it is
                    else if (shape.Wings && !local)
                    {
                        bool tip = out1 > 0.6f * widest;
                        e.emitTransforms = tip ? new[] { Place("tip vapour", shape.TipL), Place("tip vapour", shape.TipR) }
                                               : new[] { Place("wing vapour", shape.RootL), Place("wing vapour", shape.RootR) };
                        said.Add(tip ? "wingtips" : "wing roots");
                    }
                    else if (shape.Wings && local && at.Count == 1 && out1 > 0.3f)
                    {
                        bool right = prefab.transform.InverseTransformPoint(at[0].position).x > 0;
                        var p = prefab.transform.TransformPoint(out1 > 0.6f * widest ? (right ? shape.TipR : shape.TipL) : (right ? shape.RootR : shape.RootL));
                        at[0].position = p;
                        if (e.particles != null && !e.particles.transform.IsChildOf(at[0])) e.particles.transform.position = p;
                        said.Add("wing vapour");
                    }
                }
            }
            if (said.Count > 0) notes.Add("vapour on the design's shape: " + string.Join(", ", said.Distinct()));
        }

        /// <summary>
        /// The game finds some planes' extra HUD pieces by the plane's name, so a design (which has its own name) lost them. It gets
        /// the stock plane's.
        /// </summary>
        private static void HudExtras(Aircraft aircraft, AircraftDefinition donor, List<string> notes)
        {
            var ours = (aircraft.definition as AircraftDefinition)?.aircraftParameters;
            var stock = donor.aircraftParameters;
            if (ours == null || stock == null || ours.physicalHUDExtras != null || string.IsNullOrEmpty(stock.aircraftName)) return;
            var found = PhysicalDials(stock);
            if (found == null) return;
            ours.physicalHUDExtras = found;
            notes.Add($"the {donor.unitName}'s extra HUD pieces kept");
        }

        /// <summary>A stock plane's own HUD pieces, found as the game finds them: set on it, or by its name. Null when it has none.</summary>
        internal static GameObject? PhysicalDials(AircraftParameters stock)
        {
            if (stock.physicalHUDExtras != null || string.IsNullOrEmpty(stock.aircraftName)) return stock.physicalHUDExtras != null ? stock.physicalHUDExtras : null;
            var found = Resources.Load<GameObject>(stock.aircraftName + "_PhysicalHUDExtras");
            if (found == null) found = Resources.Load<GameObject>("PhysicalHUDExtras/" + stock.aircraftName + "_PhysicalHUDExtras");
            return found != null ? found : null;
        }
    }
}
