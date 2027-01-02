using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using UnityEngine;

namespace OpenPlane.Mod
{
    /// <summary>
    /// The design's engines on the stock plane's: thrust, afterburner, fuel burn and heat, the exhaust (thrust, flame, haze and
    /// heat source) where the design has its nozzles, thrust vectoring and airbrakes. Works on the inactive prefab copy.
    /// </summary>
    internal static class PlaneEngines
    {
        /// <summary>Flames moved onto the design's nozzles: the stock-pieces step leaves them alone.</summary>
        internal static readonly HashSet<Renderer> Effects = new HashSet<Renderer>();

        private static bool Positive(double v) => v > 0 && !double.IsInfinity(v);

        /// <summary>The afterburners of every nozzle (a private class of the game's).</summary>
        internal static List<object> Burners(GameObject prefab)
            => prefab.GetComponentsInChildren<JetNozzle>(true).SelectMany(BurnersOf).ToList();
        internal static IEnumerable<object> BurnersOf(JetNozzle n)
            => PlaneSystems.Get(n, "afterburners") is Array a ? a.Cast<object>().Where(b => b != null) : Enumerable.Empty<object>();
        internal static float F(object o, string name) => (float)PlaneSystems.Get(o, name)!;

        internal static void Scale(GameObject prefab, AircraftDesign design, FlightReport flight, float massRatio, List<string> notes, Action<string> change, Action<string> warn)
        {
            float heatDry = 1f, heatReheat = 1f, heatPower = 1f;
            // The game has two jets: Turbojet on the fighters, Turbofan on the bombers, the airlifter and the drone.
            var jets = prefab.GetComponentsInChildren<Turbojet>(true);
            var fans = prefab.GetComponentsInChildren<Turbofan>(true);
            var ours = design.Engines.Where(EngineExits.IsJet).ToList();
            double ram = ours.Where(e => e.Type == EngineCurves.Ramjet).Sum(e => e.MaxThrustN), booster = flight.BoosterN;
            double designJet = ours.Sum(e => e.MaxThrustN) + booster;
            double stockJet = jets.Sum(j => (double)j.maxThrust) + fans.Sum(j => (double)j.staticThrust);
            if (jets.Length + fans.Length > 0 && Positive(designJet) && Positive(stockJet))
            {
                float f = (float)(designJet / stockJet);
                foreach (var j in jets) { j.maxThrust *= f; Burn(j, f); }
                foreach (var j in fans) { j.staticThrust *= f; Burn(j, f); }
                heatDry = heatReheat = f;
                notes.Add($"jet thrust {stockJet / 1000:0} -> {designJet / 1000:0} kN, fuel burn with it");
                heatReheat = Afterburners(prefab, ours, designJet - ram, flight, notes, change, warn, f);
                var designed = DesignedJets.Of(ours, booster);
                if (booster > 0 && designed != null) change($"It has only ramjets, which give nothing standing still, so a {booster / 1000:0} kN booster takes it to Mach 1.");
                if (ram > 0 && designed == null)
                {
                    var speed = prefab.AddComponent<RamjetThrust>();
                    speed.RamShare = (float)(ram / designJet); speed.BoosterShare = (float)(booster / designJet);
                    notes.Add($"ramjets: {ram / 1000:0} kN by speed{(booster > 0 ? $", a {booster / 1000:0} kN booster until Mach 1.6" : "")}");
                    if (booster > 0) change($"It has only ramjets, which give nothing standing still, so a {booster / 1000:0} kN booster takes it to Mach 1.");
                }
                if (designed is { } made)
                {
                    prefab.AddComponent<DesignedThrust>().BoosterN = (float)booster;
                    // The game's engine speed goes from its least to its most; the time for that is the design's.
                    foreach (var j in jets) SpoolIn(j, made.SpoolS);
                    foreach (var j in fans) SpoolIn(j, made.SpoolS);
                    notes.Add($"engines from the engine builder: thrust and fuel by speed and height from their own table (Mach 0.9 at sea level {100 * made.Dry(0.9, 0):0} %, Mach 1.6 at 11 km {100 * made.Dry(1.6, 11000):0} %), {made.SpoolS:0.0} s to full power");
                }
                EngineVoice.Fit(prefab, ours, stockJet, notes);
                // The stock jets fade out past a speed of their own, whatever the plane; a faster design keeps its thrust up to its own top speed.
                double top = flight.Performance?.TopSpeedMs ?? 0;
                foreach (var j in jets)
                    if (top > F(j, "maxSpeed")) { notes.Add($"engine limit {F(j, "maxSpeed"):0} -> {top:0} m/s"); PlaneSystems.Set(j, "maxSpeed", (float)top); }
                foreach (var j in fans) KeepThrustTo(j, (float)top, notes);
            }
            else if (Positive(designJet)) warn("The stock plane it's built on has no jet engines, so its jets don't push in the game. Set the stock plane to automatic in the builder.");

            var turbines = prefab.GetComponentsInChildren<TurbineEngine>(true);
            double designPower = design.Engines.Where(e => e.PowerKw.HasValue).Sum(e => e.PowerKw!.Value * 1000);
            double stockPower = turbines.Sum(t => (double)t.maxPower);
            if (turbines.Length > 0 && Positive(designPower) && Positive(stockPower))
            {
                float f = heatPower = (float)(designPower / stockPower);
                foreach (var t in turbines) { t.maxPower *= f; PlaneSystems.Scale(t, "maxFuelConsumption", f); }
                notes.Add($"engine power {stockPower / 1000:0} -> {designPower / 1000:0} kW, fuel burn with it");
                Propellers(prefab, design, flight, stockPower, designPower, massRatio, notes, change);
                if (EngineCurves.PowerByHeight(design, Munitions.Density) is { } high)
                {
                    var c = new AnimationCurve(high.Select(p => new Keyframe((float)p.Km, (float)p.Factor)).ToArray());
                    for (int i = 0; i < c.length; i++) c.SmoothTangents(i, 0f);
                    double fuel = EngineCurves.DesignedFuel(design), theirs = design.Engines.Where(e => e.PropDesign != null).Sum(e => (e.PowerKw ?? 0) * 1000);
                    foreach (var t in turbines)
                    {
                        PlaneSystems.Set(t, "powerAltitudeCurve", c);
                        if (theirs > 0.99 * designPower && fuel > 0) PlaneSystems.Set(t, "maxFuelConsumption", (float)(fuel * t.maxPower / designPower));
                    }
                    notes.Add($"engines from the engine builder: power by height from their own design (at 6 km {100 * high[6].Factor * Munitions.Density(6000) / Munitions.Density(0):0} % of take-off), {fuel * 60:0.0} kg of fuel a minute at full power");
                }
                // Electric motors: thin air doesn't weaken them, they are nearly cold, and the fuel is their battery, which empties faster.
                double electric = design.Engines.Where(EngineCurves.IsElectric).Sum(e => (e.PowerKw ?? 0) * 1000) / designPower;
                if (electric > 0.5)
                {
                    foreach (var t in turbines)
                    {
                        PlaneSystems.Set(t, "powerAltitudeCurve", NoLossWithHeight());
                        PlaneSystems.Set(t, "maxFuelConsumption", (float)(t.maxPower * EngineCurves.BatteryKgPerJoule));
                    }
                    heatPower *= 0.05f;
                    notes.Add($"electric motors: a full battery lasts {flight.FuelMassKg / Math.Max(1e-6, designPower * EngineCurves.BatteryKgPerJoule) / 60:0} min at full power");
                }
            }
            else if (Positive(designPower) && !design.IsHelicopter()) warn("The stock plane it's built on has no propeller engines, so its propellers don't pull in the game. Set the stock plane to automatic in the builder.");
            PlaneSystems.ApplyHeat(prefab, design, heatDry, heatReheat, heatPower, notes);
        }

        /// <summary>A fan's thrust fades past a speed of its own (the bomber's from 700 m/s, to nothing at 900): for a faster design that speed moves up to its own top speed.</summary>
        private static void KeepThrustTo(Turbofan fan, float top, List<string> notes)
        {
            if (!(PlaneSystems.Get(fan, "speedThrust") is AnimationCurve curve) || curve.length < 2) return;
            var keys = curve.keys;
            int knee = Array.FindLastIndex(keys, k => k.value >= 0.85f);
            if (knee < 1 || !(keys[knee].time > 0f) || top * 1.05f <= keys[knee].time) return;
            float from = keys[knee].time, by = top * 1.05f / from;
            for (int i = knee; i < keys.Length; i++)
            {
                keys[i].time *= by;
                if (i > knee) keys[i].inTangent /= by;
                keys[i].outTangent /= by;
            }
            PlaneSystems.Set(fan, "speedThrust", new AnimationCurve(keys) { preWrapMode = curve.preWrapMode, postWrapMode = curve.postWrapMode });
            notes.Add($"fan keeps its thrust to {top * 1.05f:0} m/s (the stock one to {from:0})");
        }

        /// <summary>One over the air's density by height in km: what the game takes off a turbine's power for thin air, given back.</summary>
        private static AnimationCurve NoLossWithHeight()
        {
            var c = new AnimationCurve(Enumerable.Range(0, 21).Select(km => new Keyframe(km, (float)(1.225 / Math.Max(0.05, Munitions.Density(km * 1000))))).ToArray());
            for (int i = 0; i < c.length; i++) c.SmoothTangents(i, 0f);
            return c;
        }

        /// <summary>
        /// The stock propellers give the design's propellers' thrust for its power (<see cref="PropBlades"/>). A design too weak to leave any
        /// runway in the game keeps more of the stock propeller's pull.
        /// </summary>
        private static void Propellers(GameObject prefab, AircraftDesign design, FlightReport flight, double stockPower, double designPower, float massRatio, List<string> notes, Action<string> change)
        {
            var props = prefab.GetComponentsInChildren<ConstantSpeedProp>(true).Where(p => p.blades != null && p.blades.Count > 0 && p.blades[0]?.liftTransform != null).ToList();
            double want = design.Engines.Where(e => (e.PowerKw ?? 0) > 0 && (e.Type ?? "").EndsWith("prop", StringComparison.Ordinal)).Sum(e => e.MaxThrustN);
            if (props.Count == 0) { Fans(prefab, designPower, want, notes); return; }
            if (!Positive(want)) return;
            double shared = stockPower / props.Count, ours = designPower / props.Count;
            var stock = props.Select(p => new PropBlades
            {
                Blades = p.blades.Count, LengthM = p.blades[0].liftTransform.localPosition.z, Efficiency = p.bladeEfficiency, Drag = p.bladeDrag, LimitRpm = p.rpmLimit, TargetAoaDeg = p.targetAOA,
            }).ToList();
            double gave = stock.Sum(b => b.Full(ours).thrustN), help = 0;
            if (!TiltRotors.Any(design))
            {
                help = Math.Min(Math.Max(0, gave - want), GameEstimates.ThrustShortfallN(flight.StallSpeedMs, flight.GrossMassKg, want));
                if (help > 0.05 * want) change($"Its propellers are too weak to leave the game's runways, so they pull {help / 1000:0.#} kN harder than they would.");
            }
            for (int i = 0; i < props.Count; i++)
            {
                var p = props[i];
                var b = stock[i].For(shared, (want + help) / props.Count, ours);
                float f = (float)(ours / shared), bite = (float)(b.Efficiency / Math.Max(1e-6, stock[i].Efficiency));
                p.bladeEfficiency = (float)b.Efficiency; p.bladeDrag = (float)b.Drag; p.targetAOA = (float)b.TargetAoaDeg;
                // It takes as much power as the engines give, and spins up as fast as the stock one.
                p.nominalPower *= f; p.propTorqueLimit *= f; p.momentOfInertia *= f;
                // Tilted up they steer by the blades' angle: as much for its weight as on the stock plane.
                if (bite > 0) p.differentialControlFactors *= Mathf.Clamp(massRatio / bite, 0.2f, 5f);
            }
            // The game's own propeller sound, as often as the design's blades come round.
            if (design.Engines.FirstOrDefault(e => e.PropDesign != null) is { } made)
                foreach (var p in props)
                    if (EngineVoice.Of(p, "propAudio") is { } hum && EngineTone.Prop(made, p.rpmLimit / 60.0, p.blades.Count) is var by && Math.Abs(by - 1) > 0.02)
                    {
                        (prefab.GetComponent<EngineVoice>() ?? prefab.AddComponent<EngineVoice>()).Add(hum, (float)by, false);
                        notes.Add($"propeller sound {by:0.00} times as high");
                    }
            var full = stock.Select(b => b.For(shared, (want + help) / props.Count, ours).Full(ours)).ToList();
            notes.Add($"propeller thrust standing still {gave / 1000:0.0} -> {full.Sum(x => x.thrustN) / 1000:0.0} kN (the design's {want / 1000:0.0}{(help > 0 ? $" + {help / 1000:0.0} to take off" : "")}), " +
                      $"blades {stock[0].Efficiency:0.###} -> {props[0].bladeEfficiency:0.###} at {stock[0].TargetAoaDeg:0.#} -> {props[0].targetAOA:0.#} degrees");
            if (TiltRotors.Any(design)) return;
            var pull = prefab.GetComponent<PropPull>() ?? prefab.AddComponent<PropPull>();
            pull.Props = props;
            pull.Shares = PropBlades.Shares(stock.Select(b => b.For(shared, (want + help) / props.Count, ours)).ToList(), ours,
                                            design.Engines.Where(e => (e.Type ?? "").EndsWith("prop", StringComparison.Ordinal)), help).Select(x => (float)x).ToArray();
            notes.Add("the design's propeller pulls " + string.Join(", ", new[] { 3, 5, 8 }.Select(i => $"{pull.Shares[i]:0.00} times the game's at {i * PropBlades.ShareStepMs * 3.6:0} km/h")));
            Twist(prefab, props, ours, flight, notes, change);
        }

        /// <summary>A strong propeller twists a light plane over as soon as its wheels leave the ground. Builders set the wing and fin a little crooked
        /// against that; <see cref="TwistTrim"/> does it here, so far that <see cref="GameEstimates.TwistRollDegS"/> is left.</summary>
        private static void Twist(GameObject prefab, List<ConstantSpeedProp> props, double powerEach, FlightReport flight, List<string> notes, Action<string> change)
        {
            double twist = props.Where(p => p.rpmLimit > 1f).Sum(p => (float)p.turnDirection * powerEach / (p.rpmLimit * 2 * Math.PI / 60));
            double rolls = GameEstimates.TwistRoll(twist, flight.WingAreaM2, flight.SpanM, flight.StallSpeedMs);
            if (!(rolls > GameEstimates.TwistRollDegS)) { notes.Add($"propeller twist {twist / 1000:0.0} kNm rolls it {rolls:0} degrees a second"); return; }
            var trim = prefab.GetComponent<TwistTrim>() ?? prefab.AddComponent<TwistTrim>();
            trim.Props = props; trim.Out = (float)(1 - GameEstimates.TwistRollDegS / rolls);
            notes.Add($"propeller twist {twist / 1000:0.0} kNm rolls it {rolls:0} degrees a second: {100 * trim.Out:0} % trimmed out");
            if (rolls > 2 * GameEstimates.TwistRollDegS) change($"Its propeller would twist it over at {rolls:0} degrees a second after take-off, so the game trims most of that out.");
        }

        /// <summary>The A-19's ducted propellers get their thrust from the power and the size of the disc: the disc is set so it is the design's.</summary>
        private static void Fans(GameObject prefab, double designPower, double want, List<string> notes)
        {
            var fans = prefab.GetComponentsInChildren<PropFan>(true);
            if (fans.Length == 0 || !Positive(want)) return;
            double each = designPower / fans.Length, gave = 0;
            double Gives(PropFan f) => Math.Pow(2 * 1.225 * F(f, "area") * each * each, 1 / 3.0) * (PlaneSystems.Get(f, "efficiencyCurve") as AnimationCurve)!.Evaluate(0f);
            foreach (var f in fans) gave += Gives(f);
            if (!Positive(gave)) return;
            float by = (float)Math.Pow(want / gave, 3);
            foreach (var f in fans) PlaneSystems.Scale(f, "area", by);
            notes.Add($"propfan thrust standing still {gave / 1000:0.0} -> {want / 1000:0.0} kN");
        }

        /// <summary>From idle to full power in this many seconds.</summary>
        private static void SpoolIn(Component engine, double seconds)
        {
            float range = F(engine, "maxRPM") - F(engine, "minRPM");
            if (seconds > 0.2 && range > 0f) PlaneSystems.Set(engine, "spoolRate", (float)(range / seconds));
        }

        private static void Burn(Component engine, float f)
        {
            PlaneSystems.Scale(engine, "fuelConsumptionMin", f);
            PlaneSystems.Scale(engine, "fuelConsumptionMax", f);
        }

        /// <summary>
        /// The game adds each nozzle's afterburner thrust on top of the engine's at full throttle. It becomes the design's
        /// afterburner thrust minus its dry thrust. A design without afterburners gets none, unless its engines are too weak to
        /// leave any runway in the game: then it keeps just enough of the stock one.
        /// </summary>
        private static float Afterburners(GameObject prefab, List<EngineDef> ours, double dry, FlightReport flight, List<string> notes,
                                          Action<string> change, Action<string> warn, float dryScale)
        {
            double want = ours.Sum(e => System.Math.Max(0, e.AfterburnerThrustN - e.MaxThrustN));
            var burners = Burners(prefab);
            double stock = burners.Sum(b => (double)F(b, "thrust"));
            if (burners.Count == 0 || !Positive(stock))
            {
                if (Positive(want)) warn("The nozzles of the stock plane it's built on hold it up in a hover, and OpenPlane doesn't put an afterburner on those yet, so its engines give their dry thrust only. Set the stock plane to automatic in the builder.");
                return dryScale;
            }
            string why = "";
            if (!Positive(want))
            {
                want = System.Math.Min(stock, GameEstimates.ThrustShortfallN(flight.StallSpeedMs, flight.GrossMassKg, dry));
                if (Positive(want))
                {
                    why = " (the design has none, but needs it to take off)";
                    change($"Its engines are too weak to leave the game's runways, so it gets {want / 1000:0} kN of help from an afterburner.");
                }
            }
            if (!Positive(want))
            {
                foreach (var b in burners)
                {
                    PlaneSystems.Set(b, "thrust", 0f); PlaneSystems.Set(b, "fuelConsumption", 0f); PlaneSystems.Set(b, "IRIntensity", 0f);
                    // Never lit: the game lights it between these throttle settings, which go from 0 to 1.
                    PlaneSystems.Set(b, "throttleStart", 10f); PlaneSystems.Set(b, "throttleEnd", 11f);
                }
                notes.Add($"afterburner: none (the stock {stock / 1000:0} kN taken out)");
                return 0f;
            }
            float g = (float)(want / stock);
            foreach (var b in burners) { PlaneSystems.Scale(b, "thrust", g); PlaneSystems.Scale(b, "fuelConsumption", g); }
            notes.Add($"afterburner thrust {stock / 1000:0} -> {want / 1000:0} kN on {burners.Count} nozzles{why}");
            return g;
        }

        /// <summary>
        /// Thrust, flame, heat haze and the heat a missile sees go to the design's own nozzles. With more engines than the stock
        /// plane has nozzles, one nozzle feeds several: its thrust acts between them and each gets a flame of its own.
        /// </summary>
        internal static void PlaceExhausts(GameObject prefab, AircraftDesign design, List<MeshData> meshes, Func<double[], Vector3> toRoot, List<string> notes)
        {
            var root = prefab.transform;
            var nozzles = prefab.GetComponentsInChildren<JetNozzle>(true)
                                .Select(n => (nozzle: n, thrust: PlaneSystems.Get(n, "thrustTransform") as Transform)).Where(n => n.thrust != null).ToList();
            var exits = EngineExits.Find(design, meshes);
            if (nozzles.Count == 0 || exits.Count == 0) return;
            // Nozzles that lift a plane (a VTOL's) belong where the game's hover control has them.
            if (nozzles.Any(n => Mathf.Abs(F(n.nozzle, "pitchThrust")) > 0.01f)) { notes.Add("exhausts: stock places kept (they lift this stock plane too)"); return; }
            var share = EngineExits.Share(nozzles.Select(n => (double)root.InverseTransformPoint(n.thrust!.position).x).ToList(), exits.Select(e => e.Position[0]).ToList());
            var said = new List<string>();
            int copies = 0, glows = 0;
            for (int i = 0; i < nozzles.Count; i++)
            {
                var (nozzle, thrust) = nozzles[i];
                if (share[i].Count == 0) continue;
                var places = share[i].Select(k => (at: root.TransformPoint(toRoot(exits[k].Position)), r: (float)exits[k].RadiusM)).ToList();
                var middle = places.Aggregate(Vector3.zero, (a, p) => a + p.at) / places.Count;
                var old = thrust!.position;
                var flames = new List<(Transform t, Vector3 from)>();
                var burners = BurnersOf(nozzle).ToList();
                foreach (var b in burners)
                    if (PlaneSystems.Get(b, "flameRenderer") is Renderer fr && fr != null) flames.Add((fr.transform, fr.transform.position - old));
                var haze = PlaneSystems.Get(nozzle, "heatHaze");
                var hazeSystem = haze != null ? PlaneSystems.Get(haze, "system") as ParticleSystem : null;
                var glow = PlaneSystems.Get(nozzle, "glow") as ParticleSystem;
                var puffs = new[] { hazeSystem, glow }.Where(p => p != null).Select(p => (t: p!.transform, from: p.transform.position - old)).ToList();

                thrust.position = middle;
                foreach (var (t, from) in puffs) t.position = places[0].at + from;
                foreach (var (t, from) in flames)
                {
                    var fr = t.GetComponent<Renderer>();
                    var shape = t.GetComponent<MeshFilter>()?.sharedMesh != null ? t.GetComponent<MeshFilter>().sharedMesh.bounds : new Bounds();
                    var turn = t.localRotation;
                    // Its half sizes along its holder's axes (some stock flames are drawn turned).
                    Vector3 half = Vector3.zero, mid = turn * new Vector3(shape.center.x, shape.center.y, 0);
                    for (int a = 0; a < 3; a++) { var ax = turn * (Vector3.right * (a == 0 ? 1 : 0) + Vector3.up * (a == 1 ? 1 : 0) + Vector3.forward * (a == 2 ? 1 : 0)) * shape.extents[a]; half += new Vector3(Mathf.Abs(ax.x), Mathf.Abs(ax.y), Mathf.Abs(ax.z)); }
                    var frame = t.parent != null ? t.parent.rotation : root.rotation;
                    for (int k = 0; k < places.Count; k++)
                    {
                        // The game sets the flame's own scale every frame, so the size sits on a holder.
                        var fit = EngineExits.FlameSize(half.x, half.y, places[k].r);
                        var size = new Vector3((float)fit[0], (float)fit[1], (float)fit[2]);
                        var holder = new GameObject("OpenPlane flame").transform;
                        holder.SetParent(nozzle.transform, false);
                        holder.SetPositionAndRotation(places[k].at, frame);
                        holder.localScale = size;
                        if (k == 0)
                        {
                            t.SetParent(holder, false);
                            // As far behind the nozzle as on the stock plane, and on its axis (a stock flame can sit beside its thrust).
                            t.localPosition = new Vector3(-mid.x, -mid.y, (Quaternion.Inverse(frame) * from).z);
                            t.localRotation = turn;
                            Effects.Add(fr);
                        }
                        else
                        {
                            var copy = new GameObject("OpenPlane flame copy");
                            copy.transform.SetParent(holder, false);
                            copy.transform.localPosition = t.localPosition; copy.transform.localRotation = t.localRotation;
                            copy.AddComponent<MeshFilter>().sharedMesh = t.GetComponent<MeshFilter>()?.sharedMesh;
                            var r = copy.AddComponent<MeshRenderer>();
                            r.sharedMaterials = fr.sharedMaterials; r.shadowCastingMode = fr.shadowCastingMode; r.receiveShadows = false; r.enabled = false;
                            copy.AddComponent<FlameCopy>().Source = fr;
                            Effects.Add(r);
                            copies++;
                        }
                    }
                }
                foreach (var b in burners)
                {
                    // The hot inside of the stock nozzle: it stayed where the stock plane has it, as glowing balls in the air.
                    if (!(PlaneSystems.Get(b, "nozzleGlowRenderer") is Renderer hot) || hot == null || hot.sharedMaterial == null) continue;
                    if (hot.GetComponent<MeshFilter>() is MeshFilter shown) shown.sharedMesh = _nothing != null ? _nothing : (_nothing = new Mesh { name = "openplane-hidden" });
                    else if (hot is SkinnedMeshRenderer skinned) skinned.sharedMesh = null;
                    _heat = _heat != null ? _heat : NozzleGlow.Heat(); _cup = _cup != null ? _cup : NozzleGlow.Cup();
                    // The stock glow's own shader reads the stock nozzle's picture, not ours: on our shape it stayed dark in the middle.
                    var heat = NozzleGlow.HeatMaterial(hot.sharedMaterial, _heat);
                    foreach (var (at, r) in places)
                    {
                        var go = new GameObject("OpenPlane glow");
                        go.transform.SetParent(nozzle.transform, false);
                        go.transform.SetPositionAndRotation(at, root.rotation);
                        go.transform.localScale = Vector3.one * r;
                        go.AddComponent<MeshFilter>().sharedMesh = _cup;
                        var mr = go.AddComponent<MeshRenderer>();
                        mr.sharedMaterial = heat; mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; mr.receiveShadows = false; mr.enabled = false;
                        go.AddComponent<NozzleGlow>().Source = hot;
                        Effects.Add(mr);
                        glows++;
                    }
                }
                said.Add($"{nozzle.name} {root.InverseTransformPoint(old).ToString("0.0")} -> {root.InverseTransformPoint(middle).ToString("0.0")}");
            }
            notes.Add($"exhausts at the design's nozzles: {string.Join(", ", said)}{(copies > 0 ? $"; {copies} more flames" : "")}{(glows > 0 ? $"; {glows} glowing insides" : "")}");
        }

        private static Mesh? _nothing, _cup;
        private static Texture2D? _heat;

        /// <summary>Nozzles that turn with the stick, as far as the design says (nothing said: as on the stock plane).</summary>
        internal static void Vectoring(GameObject prefab, AircraftDesign design, List<string> notes)
        {
            var ours = design.Engines.Where(e => EngineExits.IsJet(e) && e.VectoringDeg.HasValue).ToList();
            if (ours.Count == 0) return;
            float deg = Mathf.Clamp((float)ours.Max(e => e.VectoringDeg!.Value), 0f, 20f);
            bool yaw = ours.Any(e => e.VectoringYaw == true);
            int n = 0;
            foreach (var engine in prefab.GetComponentsInChildren<Turbojet>(true).Cast<Component>().Concat(prefab.GetComponentsInChildren<Turbofan>(true)))
            {
                var nozzle = (PlaneSystems.Get(engine, "nozzles") as JetNozzle[])?.FirstOrDefault(x => x != null);
                var thrust = nozzle != null ? PlaneSystems.Get(nozzle, "thrustTransform") as Transform : null;
                if (thrust == null) continue;
                if (deg > 0 && !(PlaneSystems.Get(engine, "vectoringTransforms") is Transform[] turning && turning.Any(t => t != null && thrust.IsChildOf(t))))
                {
                    // The game writes the turning frame's own angles, so it gets one that starts straight.
                    var frame = new GameObject("OpenPlane vectoring").transform;
                    frame.SetParent(thrust.parent, false);
                    frame.SetPositionAndRotation(thrust.position, thrust.rotation);
                    var inner = new GameObject("OpenPlane vectoring nozzle").transform;
                    inner.SetParent(frame, false);
                    thrust.SetParent(inner, true);
                    PlaneSystems.Set(engine, "vectoringTransforms", new[] { inner });
                }
                var was = (Vector3)PlaneSystems.Get(engine, "thrustVectoring")!;
                float side = thrust.position.x - prefab.transform.position.x;
                // Pitch together, yaw together, and roll by turning a pair of engines apart (the KR-67's do).
                float roll = Mathf.Abs(side) > 0.3f ? (was.z != 0 ? Mathf.Sign(was.z) : -Mathf.Sign(side)) * deg : 0f;
                PlaneSystems.Set(engine, "thrustVectoring", new Vector3(deg, yaw ? deg : 0f, roll));
                if (deg > 0)
                {
                    var gain = (Vector3)PlaneSystems.Get(engine, "thrustVectoringGain")!;
                    if (gain == Vector3.zero || gain.x < 1f) PlaneSystems.Set(engine, "thrustVectoringGain", new Vector3(2f, 1f, 4f));
                    if (F(engine, "thrustVectoringMaxAirspeed") < 250f) PlaneSystems.Set(engine, "thrustVectoringMaxAirspeed", 250f);
                }
                n++;
            }
            notes.Add($"thrust vectoring: {deg:0} degrees{(yaw ? ", yaw too" : "")} on {n} engines");
        }

        /// <summary>
        /// The design's airbrakes: they open at idle throttle, as on the stock planes that have one, with the drag of their own size.
        /// The stock plane's airbrake goes; a stock plane without one gets the game's part.
        /// </summary>
        internal static void Airbrakes(GameObject prefab, Aircraft aircraft, AircraftDesign design, Dictionary<string, Transform> pieces, List<string> notes)
        {
            double drag = 0, most = 0; var keys = new List<(string key, float deg, SurfaceDef s)>();
            for (int w = 0; w < design.Wings.Count; w++)
                for (int s = 0; s < design.Wings[w].Surfaces.Count; s++)
                {
                    var surface = design.Wings[w].Surfaces[s];
                    if (surface.Role != "airbrake") continue;
                    double deg = System.Math.Max(System.Math.Abs(surface.MinDeg), System.Math.Abs(surface.MaxDeg));
                    drag += GameEstimates.AirbrakeDrag(DesignStats.SurfaceArea(surface), deg);
                    most = System.Math.Max(most, deg);
                    keys.Add(($"w{w}s{s}", (float)deg, surface));
                }
            if (keys.Count == 0 || !Positive(drag)) return;
            var brakes = prefab.GetComponentsInChildren<Airbrake>(true);
            var brake = brakes.FirstOrDefault();
            foreach (var other in brakes.Skip(1)) UnityEngine.Object.DestroyImmediate(other);
            bool added = brake == null;
            var part = prefab.GetComponent<UnitPart>() ?? aircraft.cockpit;
            if (brake == null)
            {
                brake = prefab.AddComponent<Airbrake>();
                PlaneSystems.Set(brake, "openSpeed", 1f);
                PlaneSystems.Set(brake, "aircraft", aircraft);
                PlaneSystems.Set(brake, "constraints", new UnityEngine.Animations.AimConstraint[0]);
            }
            PlaneSystems.Set(brake, "part", part);
            PlaneSystems.Set(brake, "transforms", new Transform[0]);
            PlaneSystems.Set(brake, "dragAmount", (float)drag);
            PlaneSystems.Set(brake, "maxAngle", (float)most);
            int drawn = 0;
            foreach (var (key, deg, surface) in keys)
                if (pieces.TryGetValue(key, out var pivot) && pivot != null)
                {
                    var f = pivot.gameObject.AddComponent<BrakePanel>();
                    // Turned about its front edge, always towards +x: then its trailing edge comes up on either wing.
                    double[] a = surface.RootLeading, b = surface.TipLeading;
                    var hinge = new Vector3((float)(b[0] - a[0]), (float)(b[1] - a[1]), (float)(b[2] - a[2]));
                    if (hinge.x < 0) hinge = -hinge;
                    f.Brake = brake; f.Degrees = deg;
                    f.Axis = Quaternion.Inverse(pivot.parent.rotation) * (prefab.transform.rotation * hinge.normalized);
                    drawn++;
                }
            notes.Add($"airbrakes: {keys.Count}, drag {drag:0.00}{(added ? " (this stock plane has none; added)" : "")}, {drawn} open in view");
        }
    }

    /// <summary>
    /// Ramjets: the stock engines' full thrust follows the plane's Mach number, for the share of it that is ramjets (and the
    /// booster of a plane with nothing else). The fuel burn follows the thrust.
    /// </summary>
    internal sealed class RamjetThrust : MonoBehaviour
    {
        private static readonly AccessTools.FieldRef<Turbojet, float> JetBurn = AccessTools.FieldRefAccess<Turbojet, float>("fuelConsumptionMax");
        private static readonly AccessTools.FieldRef<Turbofan, float> FanBurn = AccessTools.FieldRefAccess<Turbofan, float>("fuelConsumptionMax");
        public float RamShare, BoosterShare;
        private Turbojet[] _jets = new Turbojet[0];
        private Turbofan[] _fans = new Turbofan[0];
        private Aircraft? _plane;
        private float[] _full = new float[0], _burn = new float[0];

        private void Awake()
        {
            _plane = GetComponent<Aircraft>();
            _jets = GetComponentsInChildren<Turbojet>(true); _fans = GetComponentsInChildren<Turbofan>(true);
            _full = _jets.Select(j => j.maxThrust).Concat(_fans.Select(j => j.staticThrust)).ToArray();
            _burn = _jets.Select(j => JetBurn(j)).Concat(_fans.Select(j => FanBurn(j))).ToArray();
        }

        private void FixedUpdate()
        {
            if (_plane == null) return;
            float mach = _plane.speed / Mathf.Max(200f, LevelInfo.GetSpeedOfSound(_plane.GlobalPosition().y));
            // Never quite nothing: the game divides by it.
            float share = Mathf.Max(0.02f, 1f - RamShare - BoosterShare + RamShare * (float)EngineCurves.Share(EngineCurves.Ramjet, mach)
                                                 + BoosterShare * (float)EngineCurves.Share(EngineCurves.Booster, mach));
            for (int i = 0; i < _full.Length; i++)
            {
                if (i < _jets.Length) { if (_jets[i] != null) { _jets[i].maxThrust = _full[i] * share; JetBurn(_jets[i]) = _burn[i] * share; } }
                else if (_fans[i - _jets.Length] is Turbofan f && f != null) { f.staticThrust = _full[i] * share; FanBurn(f) = _burn[i] * share; }
            }
        }
    }

    /// <summary>
    /// Engines from the engine builder: thrust and fuel at every speed and height come from the design's own table. The game has one curve for height and one
    /// for speed on each engine; what they would take off is given back first.
    /// </summary>
    internal sealed class DesignedThrust : MonoBehaviour
    {
        private static readonly AccessTools.FieldRef<Turbojet, float> JetBurn = AccessTools.FieldRefAccess<Turbojet, float>("fuelConsumptionMax"), JetTop = AccessTools.FieldRefAccess<Turbojet, float>("maxSpeed");
        private static readonly AccessTools.FieldRef<Turbojet, AnimationCurve> JetHeight = AccessTools.FieldRefAccess<Turbojet, AnimationCurve>("altitudeThrust");
        private static readonly AccessTools.FieldRef<Turbofan, float> FanBurn = AccessTools.FieldRefAccess<Turbofan, float>("fuelConsumptionMax"), FanNow = AccessTools.FieldRefAccess<Turbofan, float>("dynamicThrustFactorSmoothed");
        private Turbojet[] _jets = new Turbojet[0];
        private Turbofan[] _fans = new Turbofan[0];
        private object[] _burners = new object[0];
        private float[] _full = new float[0], _burn = new float[0], _extra = new float[0], _extraBurn = new float[0];
        private Aircraft? _plane;
        /// <summary>The booster of a plane with nothing but ramjets (N).</summary>
        public float BoosterN;
        private DesignedJets? _made;
        private float _next;

        private void Awake()
        {
            _plane = GetComponent<Aircraft>();
            _jets = GetComponentsInChildren<Turbojet>(true); _fans = GetComponentsInChildren<Turbofan>(true);
            _full = _jets.Select(j => j.maxThrust).Concat(_fans.Select(j => j.staticThrust)).ToArray();
            _burn = _jets.Select(j => JetBurn(j)).Concat(_fans.Select(j => FanBurn(j))).ToArray();
            _burners = PlaneEngines.Burners(gameObject).ToArray();
            _extra = _burners.Select(b => PlaneEngines.F(b, "thrust")).ToArray(); _extraBurn = _burners.Select(b => PlaneEngines.F(b, "fuelConsumption")).ToArray();
        }

        private void Start()
        {
            var design = _plane != null && _plane.definition != null ? Registry.Find(_plane.definition)?.Design : null;
            if (design != null) _made = DesignedJets.Of(design.Engines.Where(EngineExits.IsJet), BoosterN);
        }

        private void FixedUpdate()
        {
            // Speed and height change slowly beside the physics step: ten times a second is plenty.
            if (_plane == null || _made == null || Time.time < _next) return;
            _next = Time.time + 0.1f;
            float height = Mathf.Max(0f, _plane.GlobalPosition().y), mach = _plane.speed / Mathf.Max(200f, LevelInfo.GetSpeedOfSound(height));
            float dry = (float)_made.Dry(mach, height), fuel = (float)_made.Fuel(mach, height), extra = (float)_made.Extra(mach, height), extraFuel = (float)_made.ExtraFuel(mach, height);
            for (int i = 0; i < _jets.Length; i++)
            {
                var j = _jets[i]; if (j == null) continue;
                float top = JetTop(j), theirs = JetHeight(j)?.Evaluate(height) ?? 1f;
                if (_plane.speed > top) theirs *= Mathf.Max(0f, 1f - 5f * (_plane.speed - top) / top);
                j.maxThrust = Mathf.Max(1f, _full[i] * dry / Mathf.Max(0.05f, theirs)); JetBurn(j) = _burn[i] * fuel;
            }
            for (int i = 0; i < _fans.Length; i++)
            {
                var f = _fans[i]; if (f == null) continue; int k = _jets.Length + i;
                f.staticThrust = Mathf.Max(1f, _full[k] * dry / Mathf.Max(0.05f, FanNow(f))); FanBurn(f) = _burn[k] * fuel;
            }
            float air = Mathf.Clamp(_plane.airDensity, 0.4f, 1f);
            for (int i = 0; i < _burners.Length; i++) { PlaneSystems.Set(_burners[i], "thrust", _extra[i] * extra / air); PlaneSystems.Set(_burners[i], "fuelConsumption", _extraBurn[i] * extraFuel); }
        }
    }

    /// <summary>One more flame for a nozzle that feeds two engines: it does what the first one does.</summary>
    internal sealed class FlameCopy : MonoBehaviour
    {
        public Renderer? Source;
        private Renderer? _own;
        private void Awake() { _own = GetComponent<Renderer>(); }
        private void LateUpdate()
        {
            if (_own == null || Source == null) return;
            _own.enabled = Source.enabled;
            if (!Source.enabled) return;
            _own.sharedMaterial = Source.sharedMaterial;
            transform.localScale = Source.transform.localScale;
        }
    }

    /// <summary>A drawn airbrake panel: its trailing edge rises as the game's airbrake opens.</summary>
    internal sealed class BrakePanel : MonoBehaviour
    {
        private static readonly AccessTools.FieldRef<Airbrake, float> Open = AccessTools.FieldRefAccess<Airbrake, float>("openAmount");
        public Airbrake? Brake;
        public float Degrees;
        public Vector3 Axis = Vector3.right;
        private Quaternion _rest;

        private void Start() { _rest = transform.localRotation; }
        private void LateUpdate()
        {
            if (Brake != null) transform.localRotation = Quaternion.AngleAxis(Open(Brake) * Degrees, Axis) * _rest;
        }
    }
}
