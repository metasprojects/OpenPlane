using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using UnityEngine;

namespace OpenPlane.Mod
{
    /// <summary>
    /// The systems a design sets for itself: how it looks on radar, to heat seekers and to the eye, and its own radar and
    /// infrared search. Runs on the inactive prefab copy, so nothing here wakes up before the plane spawns.
    /// </summary>
    internal static class PlaneSystems
    {
        /// <summary>Radar size by direction of each design plane (square metres, see <see cref="Signature.At"/>), over its mean.</summary>
        internal static readonly Dictionary<AircraftDefinition, SignatureEstimate> Signatures = new Dictionary<AircraftDefinition, SignatureEstimate>();

        internal static void ApplySignature(AircraftDefinition def, AircraftDefinition donor, AircraftDesign design, List<MeshData> meshes, List<string> notes)
        {
            var s = Signature.Estimate(design, meshes);
            Signatures[def] = s;
            def.radarSize = (float)s.MeanM2;
            if (s.VisibleRangeM > 0) def.visibleRange = (float)s.VisibleRangeM;
            notes.Add($"radar size {donor.radarSize:0.####} -> front {s.FrontM2:0.####}, side {s.SideM2:0.####}, rear {s.RearM2:0.####} m2 (a 50 km radar sees it at {s.FrontRangeKm:0}/{s.SideRangeKm:0}/{s.RearRangeKm:0} km); seen by eye from {def.visibleRange:0} m");
        }

        /// <summary>What the plane costs and the rank it asks for, its encyclopedia speed and g, from the design.</summary>
        internal static void ApplyPrice(AircraftDefinition def, AircraftDefinition donor, AircraftDesign design, FlightReport flight, List<string> notes)
        {
            if (!Signatures.TryGetValue(def, out var seen)) return;
            var (price, rank) = GameEstimates.PriceAndRank(design, flight, seen);
            if (price > 0) def.value = (float)price;
            int before = def.aircraftParameters != null ? def.aircraftParameters.rankRequired : 0;
            if (def.aircraftParameters != null) def.aircraftParameters.rankRequired = rank;
            double top = flight.Performance?.TopSpeedMs ?? flight.Hover?.TopSpeedMs ?? 0;
            if (def.aircraftInfo != null)
            {
                if (top > 0) def.aircraftInfo.maxSpeed = (float)(top * 3.6);   // km/h, as the game stores it
                double g = design.Handling.GLimit > 3 ? System.Math.Max(4, System.Math.Min(12, design.Handling.GLimit)) : 0;
                if (g > 0) def.aircraftInfo.maneuverability = (float)g;
            }
            notes.Add($"price {donor.value:0.#} -> {def.value:0.#} million, rank {before} -> {rank}, encyclopedia top speed {top * 3.6:0} km/h");
        }

        /// <summary>
        /// What the plane is good at (the game weighs targets and warns of threats by it): from the weapons its stations take and
        /// its guns, not from what the stock plane carried.
        /// </summary>
        internal static void ApplyRole(AircraftDefinition def, AircraftDesign design, FlightReport flight, List<string> notes)
        {
            var (air, ground, radar) = GameEstimates.Role(design, flight);
            var before = def.roleIdentity;
            def.roleIdentity = new RoleIdentity { antiAir = (float)air, antiSurface = (float)ground, antiRadar = (float)radar, antiMissile = before.antiMissile };
            notes.Add($"role: air {before.antiAir:0.##} -> {air:0.##}, ground {before.antiSurface:0.##} -> {ground:0.##}, radar {before.antiRadar:0.##} -> {radar:0.##}");
        }

        /// <summary>
        /// The fly-by-wire's own speeds move with the design's wing loading, as the AI's do (<paramref name="k"/>, held within
        /// 0.75 to 1.3): below the corner speed it eases the pull, below the takeoff speed it holds the nose.
        /// </summary>
        internal static void TuneControlSpeeds(GameObject prefab, float k, List<string> notes)
        {
            var cf = prefab.GetComponentInChildren<ControlsFilter>(true);
            if (cf == null) return;
            k = Mathf.Clamp(k, 0.75f, 1.3f);
            foreach (var name in new[] { "flyByWire", "autoTrimmer" })
            {
                var o = Get(cf, name);
                if (o == null) continue;
                Scale(o, "cornerSpeed", k);
                if (Field(o.GetType(), "takeoffSpeed") != null) Scale(o, "takeoffSpeed", k);
            }
            notes.Add($"fly-by-wire speeds x{k:0.00}");
        }

        /// <summary>
        /// Engine heat follows the design's own thrust and power (the stock engines' heat times how much stronger or weaker they
        /// are), and shielded nozzles hide more than half of it.
        /// </summary>
        internal static void ApplyHeat(GameObject prefab, AircraftDesign design, float dry, float reheat, float power, List<string> notes)
        {
            float shield = design.Stealth?.ShieldedExhaust == true ? 0.45f : 1f;
            float d = Mathf.Clamp(dry, 0.15f, 4f) * shield, a = Mathf.Clamp(reheat, 0f, 4f) * shield, p = Mathf.Clamp(power, 0.15f, 4f) * shield;
            int n = 0;
            foreach (var nozzle in prefab.GetComponentsInChildren<JetNozzle>(true))
            {
                Scale(nozzle, "IRMin", d); Scale(nozzle, "IRMax", d); n++;
                if (Traverse.Create(nozzle).Field("afterburners").GetValue() is Array burners)
                    foreach (var b in burners) if (b != null) Scale(b, "IRIntensity", a);
            }
            foreach (var t in prefab.GetComponentsInChildren<TurbineEngine>(true)) { Scale(t, "IRMin", p); Scale(t, "IRMax", p); n++; }
            if (n > 0) notes.Add($"engine heat x{(prefab.GetComponentInChildren<JetNozzle>(true) != null ? d : p):0.##}{(shield < 1 ? " (shielded nozzles)" : "")}");
        }

        /// <summary>The design's own radar and infrared search instead of the stock plane's (only when the design says so).</summary>
        internal static void ApplySensors(GameObject prefab, Aircraft aircraft, AircraftDesign design, List<string> notes)
        {
            var s = design.Sensors;
            if (s == null || s.Own != true) return;
            var radar = prefab.GetComponentsInChildren<Radar>(true).FirstOrDefault(r => Get(r, "attachedUnit") as Unit == aircraft);
            if (!s.Radar)
            {
                if (radar != null)
                {
                    if (aircraft.radar == radar) aircraft.radar = null;
                    UnityEngine.Object.DestroyImmediate(radar);
                    notes.Add("radar: none (the stock one taken out)");
                }
                else notes.Add("radar: none");
            }
            else
            {
                double range = Limit(s.RadarRangeKm ?? 50, 10, 150), angle = Limit(s.RadarAngleDeg ?? 60, 15, 180);
                bool added = radar == null;
                if (radar == null) radar = AddRadar(prefab, aircraft);
                if (radar == null) notes.Add("radar: this stock plane has no nose part to carry one");
                else
                {
                    var p = radar.RadarParameters;
                    if (added) p = new RadarParams(0f, 4f, 0.5f, 0.2f, 0.1f);
                    p.maxRange = (float)(range * 1000);
                    radar.RadarParameters = p;
                    Set(radar, "radarCone", (float)angle);
                    // As the stock radars: 2.5 for a 40 km fighter radar, 3 for a bomber's 50 km, more for reach and width.
                    Set(radar, "powerDraw", (float)(3 * System.Math.Pow(range / 50, 1.5) * (0.7 + 0.3 * angle / 60)));
                    notes.Add($"radar: {range:0} km, {angle:0} degrees to each side{(added ? " (this stock plane has none; added in the nose)" : "")}");
                }
            }
            // The game has no infrared search as such; its planes spot by eye and camera, with a zoom. That is what this changes.
            foreach (var eye in prefab.GetComponentsInChildren<TargetDetector>(true))
            {
                if (eye is Radar || Get(eye, "attachedUnit") as Unit != aircraft) continue;
                float zoom = s.Irst ? 2.5f : 1f;
                Set(eye, "magnification", zoom);
                if (s.Irst) Set(eye, "visualRange", Mathf.Max(15000f, (float)Get(eye, "visualRange")!));
                notes.Add($"spotting by sight x{zoom:0.#}{(s.Irst ? " (infrared search)" : "")}");
            }
        }

        private static Radar? AddRadar(GameObject prefab, Aircraft aircraft)
        {
            // Every stock plane's targeting camera sits on its nose part, where the stock radars are too.
            var cam = prefab.GetComponentInChildren<TargetCam>(true);
            var part = cam != null ? cam.GetComponentInParent<UnitPart>(true) : null;
            if (part == null) part = aircraft.cockpit;
            if (part == null) return null;
            var scanner = new GameObject("OpenPlane Radar Scanner").transform;
            scanner.SetParent(part.transform, false);
            scanner.rotation = prefab.transform.rotation;
            var radar = part.gameObject.AddComponent<Radar>();
            Set(radar, "attachedUnit", aircraft);
            Set(radar, "scanner", scanner);
            Set(radar, "part", part);
            Set(radar, "checkInterval", 4f);
            Set(radar, "alertCheckInterval", 4f);
            Set(radar, "jamTolerance", 0.5f);
            var rotators = Field(radar.GetType(), "rotators");
            rotators?.SetValue(radar, Array.CreateInstance(rotators.FieldType.GetElementType()!, 0));
            Set(radar, "guidedMissiles", new List<Missile>(8));
            return radar;
        }

        private static double Limit(double v, double lo, double hi) => double.IsNaN(v) ? lo : System.Math.Max(lo, System.Math.Min(hi, v));

        internal static FieldInfo? Field(Type? type, string name)
        {
            for (; type != null; type = type.BaseType)
            {
                var f = type.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (f != null) return f;
            }
            return null;
        }
        internal static object? Get(object o, string name) => Field(o.GetType(), name)?.GetValue(o);
        internal static void Set(object o, string name, object? value)
        {
            var f = Field(o.GetType(), name) ?? throw new MissingFieldException(o.GetType().Name, name);
            f.SetValue(o, value);
        }
        internal static void Scale(object o, string name, float by)
        {
            var f = Field(o.GetType(), name) ?? throw new MissingFieldException(o.GetType().Name, name);
            f.SetValue(o, (float)f.GetValue(o) * by);
        }

        /// <summary>The plane's radar size seen from a place, over its mean size (1 for planes that aren't ours).</summary>
        internal static float Share(Aircraft a, Vector3 from)
        {
            if (!(a.definition is AircraftDefinition def) || !Signatures.TryGetValue(def, out var s) || !(s.MeanM2 > 0)) return 1f;
            var to = a.transform.InverseTransformDirection(from - a.transform.position);
            return (float)(Signature.At(s.ByDirection, to.x, to.y, to.z) / s.MeanM2);
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Aircraft, BayDoor[]> Doors = new System.Runtime.CompilerServices.ConditionalWeakTable<Aircraft, BayDoor[]>();

        /// <summary>What the plane's open bays and lowered gear add to its size seen from a place (0 for planes that aren't ours).</summary>
        internal static float Opened(Aircraft a, Vector3 from)
        {
            if (!(a.definition is AircraftDefinition def) || !Signatures.TryGetValue(def, out var s)) return 0f;
            float open = 0f;
            if (s.BaysOpenM2 > 0)
                foreach (var d in Doors.GetValue(a, x => LivePlane.All<BayDoor>(x))) if (d != null) open = Mathf.Max(open, PartMover.DoorOpen(d));
            bool gear = s.GearDownM2 > 0 && a.gearState != LandingGear.GearState.LockedRetracted;
            if (open <= 0f && !gear) return 0f;
            var to = a.transform.InverseTransformDirection(from - a.transform.position);
            return (float)Signature.OpenedM2(s, to.x, to.y, to.z, open, gear);
        }

        /// <summary>
        /// Developer check for the self-test: what the game's own radar sum makes of this plane from its nose, side, tail, above and
        /// below at 20 km, and the radar it carries.
        /// </summary>
        internal static string Report(Aircraft a)
        {
            var par = new RadarParams(50000f, 4f, 99f, 0f, 0f); // a high bar gives the plain signal, before the doppler and lock bonuses
            float At(Vector3 local) => a.GetRadarReturn(a.transform.TransformPoint(local.normalized * 20000f), null, a, 20000f, 0f, par, false);
            var radar = a.radar as Radar;
            float kept = a.RCS;
            string text = $"radar return at 20 km (seen above 0.5): nose {At(Vector3.forward):0.00}, 45 deg {At(new Vector3(1, 0, 1)):0.00}, side {At(Vector3.right):0.00}, tail {At(Vector3.back):0.00}, " +
                          $"above {At(new Vector3(0, 0.45f, 1)):0.00}, below {At(new Vector3(0, -0.45f, 1)):0.00}; radar size now {a.RCS:0.####} m2 (stores included){(a.RCS != kept ? " CHANGED BY THE CHECK" : "")}; ";
            return text + (radar == null ? "carries no radar" : $"own radar {radar.GetRadarRange() / 1000f:0} km, cone {Get(radar, "radarCone"):0}, on {radar.activated}, contacts {radar.detectedTargets.Count}");
        }
    }

    /// <summary>
    /// A plane with a fastest roll of its own keeps to it at every speed: the game's fly-by-wire lets the ailerons do what they like
    /// above the corner speed.
    /// </summary>
    [HarmonyPatch(typeof(ControlsFilter.FlyByWire), nameof(ControlsFilter.FlyByWire.Filter))]
    internal static class RollLimitPatch
    {
        private static void Postfix(Aircraft aircraft, ControlInputs inputs, Vector3 localAngularVelocity)
        {
            if (PlaneBuilder.RollLimits.Count == 0 || !(aircraft != null && aircraft.definition is AircraftDefinition def) || !PlaneBuilder.RollLimits.TryGetValue(def, out var most)) return;
            // Stick right turns the plane the negative way about its nose.
            float roll = -localAngularVelocity.z, over = (Mathf.Abs(roll) - most) / (0.2f * most);
            if (over > 0f && inputs.roll * roll > 0f) inputs.roll = Mathf.Lerp(inputs.roll, -0.3f * Mathf.Sign(roll), over);
        }
    }

    /// <summary>
    /// The game gives a plane one radar size for every direction. A design plane has its own from each side: for the length of one
    /// radar sum its size becomes the one seen from the radar's place. Weapons on the pylons keep adding theirs in full.
    /// </summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.GetRadarReturn))]
    internal static class RadarReturnPatch
    {
        private static void Prefix(Aircraft __instance, Vector3 source, out float? __state) => __state = Aspect.Turn(__instance, source);
        private static Exception? Finalizer(Aircraft __instance, float? __state, Exception? __exception) { Aspect.TurnBack(__instance, __state); return __exception; }
    }

    /// <summary>The pilot's own "am I seen?" sum uses the same size.</summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.EstimateDetection))]
    internal static class EstimateDetectionPatch
    {
        private static void Prefix(Aircraft __instance, Unit emitter, out float? __state) => __state = emitter != null ? Aspect.Turn(__instance, emitter.transform.position) : null;
        private static Exception? Finalizer(Aircraft __instance, float? __state, Exception? __exception) { Aspect.TurnBack(__instance, __state); return __exception; }
    }

    internal static class Aspect
    {
        private static Aircraft? _turned;

        /// <summary>
        /// Gives the plane its size as seen from there; returns the size to put back, or null when nothing changed. On a host the game
        /// warns the pilot in the middle of a radar's own sum, which asks for the size again: it is turned once, not twice.
        /// </summary>
        internal static float? Turn(Aircraft a, Vector3 from)
        {
            if (ReferenceEquals(_turned, a)) return null;
            try
            {
                float shape = a.definition != null ? a.definition.radarSize : 0f, share = shape > 0f ? PlaneSystems.Share(a, from) : 1f, opened = PlaneSystems.Opened(a, from);
                if (share == 1f && opened == 0f) return null;
                float mean = a.RCS;
                a.RCS = Mathf.Max(0.0001f, mean + shape * (share - 1f) + opened);
                _turned = a;
                return mean;
            }
            catch { return null; /* the plane keeps its mean size */ }
        }

        internal static void TurnBack(Aircraft a, float? mean)
        {
            if (mean == null) return;
            a.RCS = mean.Value; _turned = null;
        }
    }
}
