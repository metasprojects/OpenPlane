using System;
using System.Collections.Generic;
using System.Linq;
using NuclearOption.SavedMission;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace OpenPlane.Mod
{
    /// <summary>
    /// Makes a copy of a stock airframe fly and look like an OpenPlane design.
    /// The stock plane keeps its proven internals (joints, damage model, cockpit, gear, weapons, systems); OpenPlane
    /// hides its outer skin, draws the design's own shape, and retunes every lifting part so the plane's lift, control
    /// authority, thrust, weight and balance follow the design.
    /// </summary>
    internal static partial class PlaneBuilder
    {
        /// <summary>Largest centerOfLift offset (m) on a stock control surface; design control surfaces are held to it.</summary>
        private const float MaxControlLiftOffset = 1.5f;

        private static Mesh? _empty;
        private static Mesh Empty => _empty != null ? _empty : (_empty = new Mesh { name = "openplane-hidden" });

        /// <summary>The report of the plane being built (player-facing notes for the app), while <see cref="Apply"/> runs.</summary>
        private static PlaneReport? _report;
        private static void Change(string text) => _report?.Changes.Add(text);
        private static void Warn(string text) => _report?.Warnings.Add(text);
        private static string _donorName = "stock plane";
        /// <summary>The stock plane's own parameters (never changed), while <see cref="Apply"/> runs.</summary>
        private static AircraftParameters? _donorParams;
        private static AircraftDefinition? _donorDef;
        /// <summary>The skin step's test of the stock pieces against the design's shape, run once the weapons and gear are fitted.</summary>
        private static Action? _stockPiecesPass;

        /// <summary>What the skin step drew, while <see cref="Apply"/> runs: the visual's root, materials, the combined wing renderers and the body mesh.</summary>
        private sealed class Drawn
        {
            public Transform Visual = null!;
            public DesignVisuals.MaterialFactory Materials = null!;
            public bool StockLivery;
            public Material? Skin;
            public List<MeshRenderer> Wings = new List<MeshRenderer>();
            public Mesh? Body;
            /// <summary>The plane's paint sheet, for wing pieces drawn on parts of their own; null when nothing is painted.</summary>
            public Material? Paint;
            /// <summary>The panel lines and rivets over it; null for a smooth skin.</summary>
            public Material? PaintLines;
        }
        private static Drawn? _drawn;
        /// <summary>The object that holds a design's cockpit, on the stock cockpit part.</summary>
        internal const string CabinName = "OpenPlane Cockpit";

        /// <summary>The decals' pictures of the plane being built (by name).</summary>
        private static IReadOnlyDictionary<string, byte[]>? _decalImages;

        public static void Apply(AircraftDefinition def, AircraftDefinition donor, AircraftDesign design, List<MeshData> meshes, PlaneReport? report = null,
                                 IReadOnlyDictionary<string, byte[]>? decalImages = null)
        {
            _report = report;
            _decalImages = decalImages;
            _drawn = null;
            _donorName = string.IsNullOrEmpty(donor.unitName) ? donor.jsonKey : donor.unitName;
            _donorParams = donor.aircraftParameters;
            _donorDef = donor;
            if (report != null) report.BuiltOn = _donorName;
            var notes = new List<string>();
            try { _tiltPose = PlaneTilt.Forward(def.unitPrefab, notes); }
            catch (Exception e) { notes.Add("tilting wings not turned: " + e.Message); }
            try { ApplyInner(def, donor, design, meshes, notes); }
            finally { _tiltPose?.Restore(); _tiltPose = null; _report = null; _decalImages = null; }
        }

        /// <summary>A tilt-wing's wings turned forward while the plane is fitted; null on any other stock plane.</summary>
        private static PlaneTilt.Pose? _tiltPose;

        private static void ApplyInner(AircraftDefinition def, AircraftDefinition donor, AircraftDesign design, List<MeshData> meshes, List<string> notes)
        {
            var credit = design.Origin?.Source == "flyout"
                ? $"Converted from Flyout with OpenPlane. Original craft \"{design.Origin.CraftName}\"" +
                  (string.IsNullOrEmpty(design.Origin.Builder) ? "." : $" by {design.Origin.Builder}.")
                : "Built with OpenPlane" + (string.IsNullOrEmpty(design.Author) ? "." : $" by {design.Author}.");
            def.description = (string.IsNullOrEmpty(design.Description) ? "" : design.Description + "\n\n") + credit;

            // Never trust stats stored in the file ("stats": {} would say length 0): work them out from the shape.
            var stats = DesignStats.Compute(design, meshes);
            double wide = Signature.WidthM(stats);
            if (Positive(wide) && Positive(stats.LengthM))
            {
                def.length = (float)stats.LengthM;
                def.width = (float)wide;
                if (Positive(stats.HeightM)) def.height = (float)stats.HeightM;
            }

            var flight = FlightModel.Analyze(design, meshes);
            Facts[def] = new PlaneFacts { ThrustToWeight = Positive(flight.ThrustToWeight) ? (float)flight.ThrustToWeight : 0f };
            var prefab = def.unitPrefab;
            var root = prefab.transform;
            var aircraft = prefab.GetComponent<Aircraft>();

            // The stock centre of gravity, measured before any step changes the copy.
            var donorCg = DonorCg(prefab);
            // The centre of gravity each plane really flies with: its structure plus fuel (half tanks), the copy's fuel scaled
            // to the design's. Fuel scales differently from the structure, so it moves the balance point (the AB-4 flew 7 times
            // stiffer in pitch than balanced for without it).
            float massRatio = donor.mass > 0 && Positive(flight.EmptyMassKg) ? Mathf.Clamp((float)(flight.EmptyMassKg / donor.mass), 0.1f, 10f) : 1f;
            var stockLoadedCg = LoadedCg(prefab, donorCg, 1f, 1f);
            var loadedCg = LoadedCg(prefab, donorCg, massRatio, FuelScale(prefab, flight));
            notes.Add($"loaded centre of gravity z {loadedCg.z:0.00} (stock {stockLoadedCg.z:0.00})");
            // The stock lifting parts as they are, for the pitch balance check after the lift is retuned.
            StockAeroSet? stockAero = null;
            try { stockAero = SnapshotAero(prefab, stockLoadedCg); }
            catch (Exception e) { notes.Add("pitch balance skipped: " + e.Message); }
            var offset = Offset(root, aircraft, design, flight, donorCg, notes);
            // OpenPlane 0.2 preview: the design's own wings, tail and control surfaces (built last, below). Their weight sits
            // where the design has it, so the design moves a little against the stock plane to keep its centre of gravity.
            OwnPlan? own = null;
            // (The stock tilt-wing's joints, engines and hover control are one piece of work: its parts stay.)
            if (aircraft != null && _tiltPose != null && WantsOwnAirframe(design)) notes.Add("own airframe skipped: a tilt-wing keeps the stock plane's parts");
            else if (aircraft != null && !design.IsHelicopter() && WantsOwnAirframe(design))
            {
                try
                {
                    own = MakeOwnPlan(design, flight);
                    own.Dead = DeadStockParts(prefab);
                    offset += OwnOffsetCorrection(own, flight, BodyShift(prefab, own.Dead, donorCg), notes);
                }
                catch (Exception e) { own = null; notes.Add("own airframe plan FAILED: " + e.Message); Plugin.Log.LogWarning($"PlaneBuilder own airframe plan: {e}"); }
            }
            Vector3 ToRoot(double[] p) => new Vector3((float)p[0], (float)p[1], (float)p[2]) + offset;

            // The game hangs each turret's weight where it sits, once the plane is loaded: a pair at the back moves the balance point back.
            loadedCg = WithTurrets(loadedCg, design, flight, ToRoot, notes);
            Vector3 Balance() => OwnAirframe.Contains(def) ? WithTurrets(ToRoot(flight.CenterOfMass), design, flight, ToRoot, null) : loadedCg;

            _stockPiecesPass = null;
            _seated.Clear();
            Step("signature", notes, () => PlaneSystems.ApplySignature(def, donor, design, meshes, notes));
            if (aircraft != null) Step("sensors", notes, () => PlaneSystems.ApplySensors(prefab, aircraft, design, notes));
            if (aircraft != null) PlaneFittings.Apply(prefab, aircraft, donor, design, meshes, ToRoot, notes, Step);
            Step("pictures", notes, () => PlanePictures.Make(def, design, meshes, offset, notes));
            Step("price", notes, () => PlaneSystems.ApplyPrice(def, donor, design, flight, notes));
            Step("role", notes, () => PlaneSystems.ApplyRole(def, design, flight, notes));
            if (design.IsHelicopter())
            {
                ApplyHelicopter(def, donor, prefab, aircraft, design, meshes, flight, offset, ToRoot, massRatio, stockLoadedCg, loadedCg, notes);
                Plugin.Log.LogInfo($"  {design.Name} (helicopter): length {stats.LengthM:0.0} m, empty {flight.EmptyMassKg:0} kg. " + string.Join("; ", notes));
                return;
            }
            // A hook that is only drawn becomes a piece of its own, so it can make way for the game's working one.
            var hooks = prefab.GetComponentsInChildren<WeaponManager>(true).Any(w => w.hardpointSets != null && w.hardpointSets.Any(s => s?.weaponOptions != null && s.weaponOptions.Any(m => m != null && m.tailHook)))
                ? meshes.Where(m => m.Motion == null && m.Role == null && HookPlace.IsHook(m)).ToList() : new List<MeshData>();
            foreach (var m in hooks) m.Motion = new MotionDef { Driver = MotionDef.None };
            Step("skin", notes, () => HideSkinAndDraw(def, prefab, aircraft, design, meshes, offset, notes));
            foreach (var m in hooks) m.Motion = null;
            // The moving surfaces' drawn pieces, before the lift step links them to stock control surfaces.
            var movingPieces = new Dictionary<string, Transform>(_movingVisuals.ToDictionary(k => k.Key, v => v.Value.pivot));
            Step("aerodynamics", notes, () => RetuneAero(prefab, design, stats, donor, ToRoot, donorCg, notes));
            if (stockAero != null)
            {
                Step("pitch balance", notes, () => BalancePitch(prefab, flight, stats, loadedCg, stockAero, notes));
                Step("flaps", notes, () => ScaleHighLift(prefab, stockAero, notes));
            }
            Step("drag", notes, () => ScaleDrag(prefab, donor, stats, flight, notes));
            Step("shock drag", notes, () => ShockDrag.Fit(prefab, flight, notes));
            Step("borrowed jets", notes, () => BorrowedJets.Fit(prefab, aircraft, design, meshes, ToRoot, notes, Change));
            Step("engines", notes, () => PlaneEngines.Scale(prefab, design, flight, massRatio, notes, Change, Warn));
            Step("exhausts", notes, () => PlaneEngines.PlaceExhausts(prefab, design, meshes, ToRoot, notes));
            Step("thrust vectoring", notes, () => PlaneEngines.Vectoring(prefab, design, notes));
            Step("mass", notes, () => SetMass(def, donor, prefab, flight, notes));
            Step("fuel", notes, () => ScaleFuel(prefab, flight, notes));
            if (SwingWing.Any(design) && own == null) Change("Its swing wings stay forward: they sweep in the game on the plane's own airframe (Settings, Experimental).");
            if (own == null && design.Wings.Any(w => w.FoldDeg.HasValue)) Change("Its wings stay spread: they fold in the game on the plane's own airframe (Settings, Experimental).");
            Step("weapons", notes, () => FitWeapons(def, donor, prefab, design, flight, meshes, ToRoot, own?.Dead, notes));
            if (stockAero != null) Step("joints", notes, () => StrengthenJoints(prefab, donor, stockAero, flight, notes));
            if (own != null)
                Step("own airframe", notes, () => BuildOwnAirframe(def, prefab, aircraft!, design, flight, own, ToRoot, loadedCg, stockAero, movingPieces, notes));
            if (aircraft != null) Step("break-up", notes, () => BreakUp.Fit(prefab, aircraft, _drawn?.Skin, notes));
            // Balanced so far without weapons; a hovering plane is held up between empty and its usual load.
            var held = Balance();
            if (stockAero != null && _tiltPose == null) Step("balance with weapons", notes, () => held = BalanceWithWeapons(def, prefab, flight, stats, Balance(), stockAero, notes));
            Step("hover", notes, () => PlaneHover.Fit(prefab, def, donor, design, flight, ToRoot, held, notes, Change, Warn));
            Step("tilting", notes, () => PlaneTilt.Fit(prefab, def, donor, design, flight, notes, Change, Warn));
            // With every nozzle in its place: a push far off the balance point that the tail can't hold.
            if (stockAero != null)
                Step("thrust line", notes, () => ThrustLine.Fit(prefab, flight, Balance(), MeasurePitch(prefab, Balance(), stockAero).Control,
                    prefab.GetComponentsInChildren<ControlSurface>(true).Where(c => c != null).Select(c => Mathf.Abs(c.pitchRange)).DefaultIfEmpty(0).Max(), notes, Change));
            // A plane on its own airframe balances where the design does: its own gear goes where the design has it. The game's
            // tilt-wing is far bigger than most designs on it, so its long legs are fitted the same way.
            if (OwnAirframe.Contains(def) || _tiltPose != null)
                Step("landing gear", notes, () => FitOwnGear(def, prefab, design, meshes, flight, ToRoot, Balance(), OwnAirframe.Contains(def) ? loadedCg : stockLoadedCg, notes));
            else
                Step("landing gear", notes, () => FitGear(prefab, design, ToRoot, loadedCg, notes));
            if (aircraft != null) Step("airbrakes", notes, () => PlaneEngines.Airbrakes(prefab, aircraft, design, movingPieces, notes));
            // After the weapons and gear steps: it needs to know which weapon stations stay open and where they went.
            Step("stock pieces", notes, () => { var pass = _stockPiecesPass; _stockPiecesPass = null; pass?.Invoke(); });
            Step("handling", notes, () => TuneParameters(def, donor, design, flight, notes));
            // Last: every step above works with the lift points as full physics places them.
            Step("lift markers", notes, () => AlignLiftMarkers(prefab, notes));
            // After everything that measures the stock parts by their hit boxes.
            if (aircraft != null && _tiltPose == null && !OwnAirframe.Contains(def)) Step("hit boxes", notes, () => FitHitBoxes(prefab, design, meshes, offset, loadedCg, notes));

            Plugin.Log.LogInfo($"  {design.Name}: span {stats.SpanM:0.0} m, length {stats.LengthM:0.0} m, empty {flight.EmptyMassKg:0} kg, " +
                               $"stability {flight.Stability} ({flight.StaticMarginPercent:0}%), T/W {flight.ThrustToWeight:0.00}. " + string.Join("; ", notes));
        }

        private static bool Positive(double v) => v > 0 && !double.IsInfinity(v);   // false for NaN too
        private static bool Finite(Vector3 v) => !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z) && !float.IsInfinity(v.x) && !float.IsInfinity(v.y) && !float.IsInfinity(v.z);

        private static void Step(string name, List<string> notes, Action action)
        {
            try { action(); }
            catch (Exception e) { notes.Add($"{name} FAILED: {e.Message}"); Plugin.Log.LogWarning($"PlaneBuilder {name}: {e}"); }
        }

        /// <summary>
        /// Where design coordinates sit in the stock prefab: the design's centre of gravity is placed on the stock plane's.
        /// Scaling every part's mass by the same ratio leaves the real centre of gravity where the stock plane has it, so the
        /// design's lift, drawn shape and balance must be lined up with that point (lining up the cockpits instead put the
        /// lift metres ahead of the real centre of gravity on planes with a short nose-to-CG distance). The cockpit then
        /// ends up wherever the design has it relative to its centre of gravity; that distance is logged.
        /// </summary>
        private static Vector3 Offset(Transform root, Aircraft? aircraft, AircraftDesign design, FlightReport flight, Vector3 donorCg, List<string> notes)
        {
            var designCg = new Vector3((float)flight.CenterOfMass[0], (float)flight.CenterOfMass[1], (float)flight.CenterOfMass[2]);
            if (!Finite(designCg) || !Finite(donorCg)) { notes.Add("centre of gravity unknown; design placed at the stock origin"); return Vector3.zero; }
            var o = donorCg - designCg;
            o.x = 0;
            var text = $"centre of gravity z: design {designCg.z:0.00}, stock {donorCg.z:0.00}";
            if (design.Cockpit != null && aircraft != null && aircraft.cockpit != null)
            {
                var stockCockpit = root.InverseTransformPoint(aircraft.cockpit.transform.position);
                var designCockpit = new Vector3((float)design.Cockpit.Position[0], (float)design.Cockpit.Position[1], (float)design.Cockpit.Position[2]) + o;
                var moved = new Vector2(designCockpit.y - stockCockpit.y, designCockpit.z - stockCockpit.z).magnitude;
                text += $"; the design's cockpit is {moved:0.00} m from the stock cockpit";
                // Planes fly from their own cockpit (HideSkinAndDraw); only one that turns that off sits in the stock cockpit.
                if (moved > 1.5f && design.Cockpit.OwnView == false)
                    Change($"In the cockpit you sit in the {_donorName}'s cockpit, {moved:0.0} m from where your design's cockpit is (\"Fly from this cockpit\" is off in the builder).");
            }
            notes.Add(text);
            return o;
        }

        /// <summary>
        /// The stock plane's centre of gravity in root space: every part's mass (inactive ones too) at its
        /// <see cref="PartCentre"/>.
        /// </summary>
        /// <summary>How ScaleFuel will scale the stock tanks: the design's fuel over the stock plane's.</summary>
        private static float FuelScale(GameObject prefab, FlightReport flight)
        {
            double stock = prefab.GetComponentsInChildren<FuelTank>(true).Sum(t => (double)Mathf.Max(0, t.fuelCapacity));
            return stock > 0 && Positive(flight.FuelMassKg) ? (float)(flight.FuelMassKg / stock) : 1f;
        }

        /// <summary>
        /// Structure (every part's mass times <paramref name="massRatio"/>, centred on <paramref name="structureCg"/>) plus fuel at
        /// half tanks, each tank's fuel (times <paramref name="fuelScale"/>) at its part's centre, where the game adds it.
        /// </summary>
        private static Vector3 LoadedCg(GameObject prefab, Vector3 structureCg, float massRatio, float fuelScale)
        {
            var root = prefab.transform;
            double structure = prefab.GetComponentsInChildren<UnitPart>(true).Sum(p => (double)Mathf.Max(0, p.mass)) * massRatio;
            var sum = structureCg * (float)structure;
            double total = structure;
            foreach (var t in prefab.GetComponentsInChildren<FuelTank>(true))
            {
                var part = t.GetComponent<UnitPart>() ?? t.GetComponentInParent<UnitPart>();
                if (part == null) continue;
                double m = Mathf.Max(0, t.fuelCapacity) * fuelScale * 0.5;
                if (!(m > 0)) continue;
                sum += PartCentre(root, part) * (float)m;
                total += m;
            }
            var cg = total > 0 ? sum / (float)total : structureCg;
            return Finite(cg) ? cg : structureCg;
        }

        /// <summary>The balance point with the design's turrets on board (each weighs a few hundred kilos with its rounds).</summary>
        private static Vector3 WithTurrets(Vector3 cg, AircraftDesign design, FlightReport flight, Func<double[], Vector3> toRoot, List<string>? notes)
        {
            double total = flight.EmptyMassKg + 0.5 * flight.FuelMassKg, turrets = 0;
            var sum = cg * (float)total;
            foreach (var g in (design.Guns ?? new List<GunDef>()).Where(Turrets.Is))
            {
                var at = toRoot(g.Position);
                double kg = TurretMount(g) is WeaponMount m ? MountMass(m) : 0;
                if (!(kg > 0) || !Finite(at)) continue;
                sum += at * (float)kg; turrets += kg;
            }
            if (!(turrets > 0) || !(total > 0)) return cg;
            var with = sum / (float)(total + turrets);
            if (!Finite(with)) return cg;
            notes?.Add($"turrets {turrets:0} kg: loaded centre of gravity z {cg.z:0.00} -> {with.z:0.00}");
            return with;
        }

        private static Vector3 DonorCg(GameObject prefab)
        {
            var root = prefab.transform;
            double total = 0; var sum = Vector3.zero;
            foreach (var part in prefab.GetComponentsInChildren<UnitPart>(true))
            {
                if (!(part.mass > 0)) continue;
                sum += PartCentre(root, part) * part.mass;
                total += part.mass;
            }
            return total > 0 ? sum / (float)total : Vector3.zero;
        }

        // ------------------------------------------------------------------ visuals

        internal static bool IsSkin(Renderer r)
            => r.sharedMaterial != null && r.sharedMaterial.shader != null && r.sharedMaterial.shader.name.IndexOf("AircraftSkin", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>Whether a drawn piece ("w3") is a wing panel that tilts up with the propellers.</summary>
        private static bool TiltPanel(AircraftDesign design, string key)
            => key.Length > 1 && key[0] == 'w' && int.TryParse(key.Substring(1), out int i) && i < design.Wings.Count && design.Wings[i].TiltPivot != null && !(design.Wings[i].Inputs?.Count > 0);

        private static void HideSkinAndDraw(AircraftDefinition def, GameObject prefab, Aircraft? aircraft, AircraftDesign design, List<MeshData> meshes, Vector3 offset, List<string> notes)
        {
            // Build the design's meshes first: the stock skin is only hidden once there is something to show instead.
            var (bodyG, interiorG, wingsG) = DesignVisuals.Build(design, meshes);
            Mesh? body = bodyG.Mesh, wings = wingsG.Mesh, inside = interiorG.Mesh;
            int tris = new[] { body, wings, inside }.Where(m => m != null).Sum(m => m!.triangles.Length / 3);
            Material? skin = null;
            foreach (var r in prefab.GetComponentsInChildren<Renderer>(true))
                if ((r is MeshRenderer || r is SkinnedMeshRenderer) && IsSkin(r)) { skin = r.sharedMaterial; break; }
            if (tris == 0 || skin == null)
            {
                notes.Add(tris == 0 ? "the design has no shape to draw, so the stock skin was kept" : "no stock skin material found, so the stock skin was kept");
                foreach (var m in new[] { body, wings, inside }) if (m != null) Object.Destroy(m);
                return;
            }

            // The design's own colours, glass and lights, unless it asks for the stock livery (or has no colours of its own).
            var mats = new DesignVisuals.MaterialFactory(prefab, skin) { Images = _decalImages };
            bool stockLivery = DesignMaterials.WearsStockLivery(design) || !mats.CanPaint;
            // Fly from the design's own cockpit when it has one (and doesn't turn that off).
            bool ownView = design.Cockpit != null && design.Cockpit.OwnView != false && aircraft != null;
            var visual = new GameObject("OpenPlane Visual");
            visual.transform.SetParent(prefab.transform, false);
            visual.transform.localPosition = offset;
            // The cockpit (interior pieces, the hull's inside, instruments) rides on the stock cockpit part, as the pilot's eye does.
            // In full physics that part flies on its own joints, so a panel on the plane's root moved against the eye: the dials
            // shook and flickered in motion (0.2.0 to 0.2.2).
            var cabin = new GameObject(CabinName).transform;
            cabin.SetParent(prefab.transform, false);
            cabin.localPosition = offset;
            if (aircraft != null && aircraft.cockpit != null) cabin.SetParent(aircraft.cockpit.transform, true);
            MeshRenderer Renderer(string name, Mesh mesh, Material[] materials, bool shadows = true)
            {
                var go = new GameObject(name);
                go.transform.SetParent(visual.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterials = materials;
                mr.shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
                return mr;
            }
            List<MeshRenderer> Add(DesignVisuals.Group g, string name, bool twoSided)
            {
                var made = new List<MeshRenderer>();
                if (g.Mesh == null) return made;
                var paint = Enumerable.Range(0, g.Keys.Count).Where(i => DesignVisuals.IsPaint(design, g.Keys[i])).ToList();
                var other = Enumerable.Range(0, g.Keys.Count).Where(i => !paint.Contains(i)).ToList();
                if (!stockLivery || paint.Count == 0)
                    made.Add(Renderer(name, g.Mesh, g.Keys.Select(k => mats.For(design, k, stockLivery, twoSided)).ToArray()));
                else if (other.Count == 0)
                    made.Add(Renderer(name, DesignVisuals.OnePiece(g.Mesh), new[] { skin }));
                else
                {
                    // The stock livery: the painted skin on a renderer of its own (the game's livery and damage shading go
                    // through it), glass and lights on another so they stay see-through and lit.
                    made.Add(Renderer(name, DesignVisuals.OnePiece(DesignVisuals.Subset(g.Mesh, paint, g.Mesh.name + " paint")), new[] { skin }));
                    made.Add(Renderer(name + " glass", DesignVisuals.Subset(g.Mesh, other, g.Mesh.name + " glass"), other.Select(i => mats.For(design, g.Keys[i], true, false)).ToArray(), false));
                }
                return made;
            }
            var bodyRenderers = Add(bodyG, "OpenPlane Body", false);
            var wingRenderers = Add(wingsG, "OpenPlane Wings", false);
            // For a plane on its own airframe, which draws each wing piece on its own part (BuildOwnAirframe).
            _drawn = new Drawn { Visual = visual.transform, Materials = mats, StockLivery = stockLivery, Skin = skin, Wings = wingRenderers.ToList(), Body = body };
            if (design.Decals != null && design.Decals.Count > 0)
            {
                try { DrawDecals(design, meshes, visual.transform, skin, notes); }
                catch (Exception e) { notes.Add("decals failed: " + e.Message); }
            }
            // Control surfaces and all-moving panels on hinges of their own, so they can turn (linked after the lift step).
            _movingVisuals.Clear();
            _bayPivots.Clear();
            var movingInside = new List<MeshRenderer>();
            var pivots = new Dictionary<string, Transform>(StringComparer.Ordinal);
            PlaneHover.Drawn.Clear();
            foreach (var piece in DesignVisuals.LastMoving)
            {
                if (piece.Group.Mesh == null) continue;
                var mid = (piece.HingeA + piece.HingeB) / 2;
                var pivot = new GameObject("OpenPlane Surface " + piece.Key).transform;
                bool ofCabin = piece.Key.StartsWith("part", StringComparison.Ordinal) && DesignVisuals.IsCabinPiece(piece.Key);
                pivot.SetParent(ofCabin ? cabin : visual.transform, false);
                pivot.localPosition = mid;
                pivots[piece.Key] = pivot;
                var shifted = DesignVisuals.Shifted(piece.Group.Mesh, -mid);
                var g = new DesignVisuals.Group { Mesh = shifted };
                g.Keys.AddRange(piece.Group.Keys);
                foreach (var r in Add(g, "surface " + piece.Key, false))
                {
                    r.transform.SetParent(pivot, false);
                    if (ofCabin) { r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false; movingInside.Add(r); }
                    else wingRenderers.Add(r);
                }
                if (piece.Key.StartsWith("bay", StringComparison.Ordinal))
                {
                    int bay = int.Parse(piece.Key.Substring(3, piece.Key.Length - 4));
                    _bayPivots.TryGetValue(bay, out var pair);
                    _bayPivots[bay] = piece.Key.EndsWith("L", StringComparison.Ordinal) ? (pivot, pair.right) : (pair.left, pivot);
                    continue;
                }
                if (piece.Key.StartsWith("part", StringComparison.Ordinal)) continue;
                if (piece.Key.StartsWith("hover", StringComparison.Ordinal)) { PlaneHover.Drawn[int.Parse(piece.Key.Substring(5))] = pivot; continue; }
                if (TiltPanel(design, piece.Key)) { TiltFollower.Add(pivot, mid); continue; }
                _movingVisuals[piece.Key] = (pivot, piece.HingeB - piece.HingeA);
            }
            // The strips of a wing that tilts go with it.
            foreach (var k in pivots.Keys.ToList())
                if (k[0] == 'w' && k.IndexOf('s') is int cut && cut > 0 && TiltPanel(design, k.Substring(0, cut)) && pivots.TryGetValue(k.Substring(0, cut), out var wingPivot))
                    pivots[k].SetParent(wingPivot, true);
            for (int i = 0; i < DesignVisuals.LastMovers.Count; i++)
                if (HookPlace.IsHook(DesignVisuals.LastMovers[i]) && DesignVisuals.LastMovers[i].Motion?.Driver == MotionDef.None && pivots.TryGetValue($"part{DesignVisuals.LastMoverIndex[i]}", out var drawnHook))
                    drawnHook.gameObject.AddComponent<DrawnHook>();
            try { PartMover.Fit(pivots, notes); }
            catch (Exception e) { notes.Add("moving parts FAILED: " + e.Message); }
            try { DrawPaint(design, visual.transform, cabin, pivots, skin, notes); }
            catch (Exception e) { notes.Add("paint FAILED: " + e.Message); }
            var interiorRenderers = Add(interiorG, "OpenPlane Interior", !stockLivery);
            // From the design's own cockpit the inside of the hull shows (as in Flyout), in a dark cockpit grey.
            if (ownView && bodyG.Mesh != null && mats.CanPaint)
            {
                var painted = Enumerable.Range(0, bodyG.Keys.Count).Where(i => DesignVisuals.IsPaint(design, bodyG.Keys[i])).ToList();
                if (painted.Count > 0)
                    interiorRenderers.Add(Renderer("OpenPlane Hull Inside", DesignVisuals.Inside(DesignVisuals.Subset(bodyG.Mesh, painted, "hull"), bodyG.Mesh.name + " inside"),
                                                   new[] { mats.Solid(new Color(0.22f, 0.23f, 0.24f), 0.1f, 0.3f) }, false));
            }
            // 0.2.1: the cockpit (interior pieces, the hull's inside) neither casts nor receives shadows: self-shadowing between
            // layers millimetres apart made the panel and dials flicker in motion.
            foreach (var r in interiorRenderers)
                if (r != null) { r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false; r.transform.SetParent(cabin, false); }
            interiorRenderers.AddRange(movingInside);
            int instruments = 0, lamps = 0;
            if (mats.CanPaint)
            {
                try { instruments = DesignVisuals.AddInstruments(cabin, design, mats); }
                catch (Exception e) { notes.Add("instruments FAILED: " + e.Message); }
                try { lamps = DesignVisuals.AddLights(visual.transform, design, mats); }
                catch (Exception e) { notes.Add("lights FAILED: " + e.Message); }
            }
            if (!stockLivery) Change("It is drawn in its own colours, glass and finishes (the stock livery isn't used; tick \"Use the stock livery\" in the builder to use it).");
            if (instruments > 0) Change($"{instruments} cockpit instruments work: gauges, horizon and compass read the plane's real speed, height, engine and attitude.");
            if (lamps > 0) Change($"{lamps} lights are lit; strobes and beacons blink.");
            notes.Add($"drawn with {(stockLivery ? "the stock livery" : $"{(design.Materials?.Count ?? 0)} materials")}, {instruments} instruments, {lamps} lights");

            int hidden = 0;
            var ours = bodyRenderers.Concat(wingRenderers).Concat(interiorRenderers).Cast<Renderer>().ToList();
            // A helicopter's rotor is the real thing and stays, its hub too (in the stock paint, so it went with the skin and the
            // blades floated): in bare metal instead.
            var rotor = design.IsHelicopter() ? HelicopterVisuals.Rotor(prefab) : new HashSet<Renderer>();
            var hubs = rotor.Where(r => IsSkin(r)).ToList();
            foreach (var r in prefab.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (ours.Contains(r) || rotor.Contains(r) || !IsSkin(r)) continue;
                var mf = r.GetComponent<MeshFilter>();
                if (mf != null) { mf.sharedMesh = Empty; hidden++; }
            }
            foreach (var r in prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (IsSkin(r)) { r.sharedMesh = Empty; hidden++; }

            // Liveries and damage shading go through the root part's damage-material renderers (UnitPart.SetLivery);
            // the cockpit view hides Aircraft.exteriorRenderers. Register the design's renderers with both.
            var rootPart = prefab.GetComponent<UnitPart>() ?? (aircraft != null ? aircraft.cockpit : null) ?? prefab.GetComponentInChildren<UnitPart>(true);
            if (rootPart != null)
            {
                if (rootPart.damageMaterial == null) rootPart.damageMaterial = new DamageMaterial { indices = new byte[0] };
                if (rootPart.damageMaterial.renderers == null) rootPart.damageMaterial.renderers = new List<Renderer>();
                foreach (var r in ours)
                    if (r.sharedMaterials.All(m => m == skin) && !rootPart.damageMaterial.renderers.Contains(r)) rootPart.damageMaterial.renderers.Add(r);
            }
            // Level-of-detail groups: the stock plane's low-detail meshes (levels 1 and up, a different shader) would show the
            // stock silhouette from a distance, and the design's renderers in no group would never be culled. The low-detail
            // stock meshes are emptied and the design's renderers join every level.
            int lodHidden = 0;
            foreach (var lg in prefab.GetComponentsInChildren<LODGroup>(true))
            {
                var lods = lg.GetLODs();
                if (lods == null || lods.Length == 0) continue;
                var level0 = new HashSet<Renderer>((lods[0].renderers ?? new Renderer[0]).Where(r => r != null));
                for (int i = 0; i < lods.Length; i++)
                {
                    var keep = new List<Renderer>();
                    foreach (var r in lods[i].renderers ?? new Renderer[0])
                    {
                        if (r == null) continue;
                        if (i > 0 && !level0.Contains(r) && !ours.Contains(r))
                        {
                            if (r is SkinnedMeshRenderer smr) smr.sharedMesh = Empty;
                            else if (r.GetComponent<MeshFilter>() is MeshFilter mf) mf.sharedMesh = Empty;
                            lodHidden++;
                            continue;
                        }
                        keep.Add(r);
                    }
                    foreach (var r in ours) if (!keep.Contains(r)) keep.Add(r);
                    // The rotor shows from afar too.
                    foreach (var r in level0) if (rotor.Contains(r) && !keep.Contains(r)) keep.Add(r);
                    lods[i].renderers = keep.ToArray();
                }
                lg.SetLODs(lods);
            }
            if (lodHidden > 0) notes.Add($"{lodHidden} stock low-detail meshes hidden");
            if (_tiltPose != null) PlaneTilt.HidePieces(_tiltPose, new HashSet<Renderer>(ours), Empty, notes);

            // Stock pieces that aren't skin (canopy glass, cockpit frames, gun barrels, exhausts) sit where the stock plane has
            // them, so on a design of another shape they show outside it. Each is tested against the design's shape seen from
            // above (DesignShape): a piece inside it can't be seen and stays; one that shows outside is hidden, except the
            // cockpit's own pieces when the design has no cockpit view of its own (those are shown only from the cockpit,
            // where the pilot needs them). Landing gear, weapon stations and the guns the design places keep working and stay
            // visible; the stock propeller (the design draws its own) and the gear once stowed are hidden in flight by
            // StockPieces, since the game switches those renderers itself.
            var shape = DesignShape.From(new[] { body, wings, inside }.Concat(DesignVisuals.LastMoving.Select(p => p.Group.Mesh)), offset);
            if (shape != null) _stockPiecesPass = () =>
            {
                var root = prefab.transform;
                var keep = new List<Transform>();
                var keepRenderers = new HashSet<Renderer>();
                foreach (var g in prefab.GetComponentsInChildren<LandingGear>(true)) keep.Add(LegRoot(root, g.transform));
                foreach (var p in prefab.GetComponentsInChildren<ConstantSpeedProp>(true)) keep.Add(p.transform);
                foreach (var p in prefab.GetComponentsInChildren<PropFan>(true)) keep.Add(p.transform);
                // A helicopter's rotors and tail fan are the real thing: they stay.
                foreach (var p in prefab.GetComponentsInChildren<RotorShaft>(true)) keep.Add(p.transform);
                foreach (var p in prefab.GetComponentsInChildren<DuctedFan>(true)) keep.Add(p.transform);
                bool designGuns = design.Guns != null && design.Guns.Any(g => !Turrets.Is(g));
                var wm = prefab.GetComponentInChildren<WeaponManager>(true);
                if (wm?.hardpointSets != null)
                    foreach (var set in wm.hardpointSets)
                    {
                        if (set?.hardpoints == null) continue;
                        bool gun = IsGunSet(set);
                        // Kept: stations still offered (moved onto the design's hardpoints) and built-in guns moved to the
                        // design's guns. A closed station (its gun mount or pylon, like the CI-22's wing-root guns) and the
                        // built-in guns of a design without guns are tested like any other piece (built-in guns still fire).
                        bool open = set.weaponOptions != null && set.weaponOptions.Any(m => m != null);
                        if (gun ? !designGuns : !open) continue;
                        foreach (var hp in set.hardpoints)
                        {
                            if (hp?.transform == null) continue;
                            keep.Add(hp.transform);
                            foreach (var r in PylonRenderers(hp)) keepRenderers.Add(r);
                            foreach (var w in hp.BuiltInWeapons ?? new Weapon[0]) if (w != null) keep.Add(w.transform);
                            foreach (var t in hp.BuiltInTurrets ?? new Turret[0]) if (t != null) keep.Add(t.transform);
                        }
                    }
                var cockpitPart = aircraft != null ? aircraft.cockpit : null;
                var cockpitList = (aircraft?.cockpitRenderers ?? new Renderer[0]).Where(r => r != null).ToList();
                int cockpitOnly = 0, hiddenOutside = 0;
                foreach (var r in prefab.GetComponentsInChildren<Renderer>(true))
                {
                    if (!(r is MeshRenderer || r is SkinnedMeshRenderer)) continue;
                    // (The design's own wing pieces hang on the stock parts by now, some under the cockpit's.)
                    if (r.name.StartsWith("OpenPlane ", StringComparison.Ordinal)) continue;
                    if (ours.Contains(r) || _seated.Contains(r) || IsSkin(r) || cockpitList.Contains(r) || keepRenderers.Contains(r) || PlaneEngines.Effects.Contains(r)) continue;
                    if (r.transform.IsChildOf(visual.transform) || r.transform.IsChildOf(cabin)) continue;
                    if (keep.Any(k => r.transform == k || r.transform.IsChildOf(k))) continue;
                    var mf = r.GetComponent<MeshFilter>();
                    var mesh = r is SkinnedMeshRenderer smr ? smr.sharedMesh : mf != null ? mf.sharedMesh : null;
                    if (mesh == null || mesh == Empty) continue;
                    bool underCockpit = cockpitPart != null && r.transform.IsChildOf(cockpitPart.transform);
                    if (ownView && underCockpit)
                    {
                        // Flying from the design's cockpit: the stock canopy, frames and pilot would sit in the way.
                        if (r is SkinnedMeshRenderer s0) s0.sharedMesh = Empty; else if (mf != null) mf.sharedMesh = Empty;
                        hiddenOutside++;
                        continue;
                    }
                    if (shape.OutsideShare(mesh, root.worldToLocalMatrix * r.transform.localToWorldMatrix) <= 0.04f) continue;
                    if (underCockpit)
                    {
                        // The game turns cockpit renderers on only in the cockpit view.
                        cockpitList.Add(r);
                        r.enabled = false;
                        cockpitOnly++;
                    }
                    else
                    {
                        if (r is SkinnedMeshRenderer s2) s2.sharedMesh = Empty; else if (mf != null) mf.sharedMesh = Empty;
                        hiddenOutside++;
                    }
                }
                if (aircraft != null && cockpitOnly > 0 && !ownView) aircraft.cockpitRenderers = cockpitList.ToArray();
                if (cockpitOnly + hiddenOutside > 0)
                {
                    notes.Add($"stock pieces outside the design: {cockpitOnly} shown only from the cockpit, {hiddenOutside} hidden");
                    Change($"Pieces of the {_donorName} that would stick out of your plane's shape (canopy, cockpit frame, gun barrels, exhausts) are hidden; the canopy still shows from inside the cockpit.");
                }
            };

            // The design's propellers, turning with the engine; the stock propeller and the stowed gear hide in flight.
            int props = mats.CanPaint ? DesignVisuals.AddPropellers(visual.transform, design, mats) : 0;
            if (props > 0) Change($"{props} propellers are drawn where you placed them and turn with the engine (the {_donorName}'s own propeller is hidden).");
            int jets = mats.CanPaint ? DesignVisuals.AddJets(visual.transform, design, mats) : 0;
            if (jets > 0) notes.Add($"{jets} jet engines drawn");
            if (design.IsHelicopter() && mats.CanPaint)
            {
                try { HelicopterVisuals.Add(prefab, visual.transform, design, OpenPlane.Core.Skin.Skids.Tops(design, meshes), OpenPlane.Core.Skin.Seats.Masts(design, meshes), hubs, mats, notes); }
                catch (Exception e) { notes.Add("skids and tail rotor FAILED: " + e.Message); }
            }
            var pieces = visual.AddComponent<StockPieces>();
            pieces.HideProps = props > 0 || !design.Engines.Any(DesignVisuals.IsProp);
            notes.Add($"{props} propellers drawn" + (pieces.HideProps ? ", the stock propeller hidden" : "") + ", stowed gear hidden in flight");

            if (aircraft != null && ownView && design.Cockpit != null)
            {
                // The view moves to the design's eye; the stock cockpit interior never shows (the design's own does, always).
                var eye = design.Cockpit.EyeOrDefault();
                var eyeWorld = prefab.transform.TransformPoint(new Vector3((float)eye[0], (float)eye[1], (float)eye[2]) + offset);
                SeatPilots(aircraft, design, eyeWorld, p => { var at = prefab.transform.InverseTransformPoint(p) - offset; return OpenPlane.Core.Skin.CockpitOpening.UnderGlass(design, meshes, at.x, at.y, at.z); }, notes);
                // A view point of our own, fixed to the cockpit part. The stock one is a bone on the animated pilot's head
                // ("helmetCamPoint"), which the animation puts back every frame, so moving it doesn't stick.
                var vp = new GameObject("OpenPlane eye").transform;
                vp.SetParent(aircraft.cockpit != null ? aircraft.cockpit.transform : prefab.transform, false);
                vp.position = eyeWorld;
                vp.rotation = prefab.transform.rotation;
                var seat = vp.gameObject.AddComponent<PilotSeater>();
                seat.Head = aircraft.cockpitViewPoint;
                seat.Pilots = PilotRoots(aircraft);
                aircraft.cockpitViewPoint = vp;
                aircraft.cockpitRenderers = new Renderer[0];
                Change("In the cockpit you sit in this plane's own cockpit, at the eye position set in the builder.");
                if (design.Cockpit.Stock?.Any() == true) StockCockpit.Fit(def, _donorParams, prefab, aircraft, design.Cockpit.Stock, cabin, eyeWorld, notes, Change, Warn);
            }
            else if (aircraft != null && bodyRenderers.Count > 0)
            {
                // Only the body, with its paint, panel lines and markings: from the stock cockpit the pilot still sees the wings.
                var list = (aircraft.exteriorRenderers ?? new Renderer[0]).ToList();
                var over = visual.transform.Cast<Transform>().Where(t => t.name.StartsWith("OpenPlane Paint body", StringComparison.Ordinal) || t.name.StartsWith("OpenPlane decal", StringComparison.OrdinalIgnoreCase))
                                 .Select(t => t.GetComponent<MeshRenderer>()).Where(r => r != null);
                foreach (var r in bodyRenderers.Concat(over)) if (!list.Contains(r)) list.Add(r);
                aircraft.exteriorRenderers = list.ToArray();
            }
            notes.Add($"stock skin hidden on {hidden} parts, design shape drawn ({tris:N0} triangles)");
        }

        // ------------------------------------------------------------------ aerodynamics

        private sealed class DesignLift
        {
            public double Area;
            public Vector3 Point;   // aerodynamic centre in prefab root space
            public Vector3 Up;
            public HashSet<string> Axes = new HashSet<string>();
            // A control's inputs (axis -> degrees at full input), its travel limit and servo speed (0 = not set).
            public Dictionary<string, double> Gains = new Dictionary<string, double>();
            public double Travel;
            public double Servo;
            /// <summary>Which wing panel ("w3") or strip ("w3s1") it is, to find its moving visual.</summary>
            public string Key = "";
            /// <summary>On a wing that tilts up with the propellers.</summary>
            public bool Tilts;
        }

        private sealed class DonorLift
        {
            public AeroPart Part = null!;
            public Vector3 Point;   // root space
            public Vector3 Up;      // root space
            public HashSet<string> Axes = new HashSet<string>();
            public bool IsControl;
            public double Area;
            public Vector3 WeightedPoint;
            public Vector3 WeightedUp;
            /// <summary>The design's control pieces that ride on this stock part.</summary>
            public List<DesignLift> Matched = new List<DesignLift>();
        }

        /// <summary>
        /// Where a part's own rigidbody has its centre of mass, in root space: the volume-weighted centre of the part's
        /// enabled, solid colliders (not triggers, not the disabled gear collider, not those of child parts), as Unity works
        /// it out. Centres come from the colliders' own data through TransformPoint (Collider.bounds is empty on inactive
        /// objects), weighted by their volume at the colliders' scale; the part's pivot if it has none. A part with a centre of
        /// mass marker of its own balances there instead (AeroPart.CreateRB, game 0.35), except the plane's root, which the game
        /// puts back to its colliders' centre (Aircraft.SetComplexPhysics).
        /// </summary>
        internal static Vector3 PartCentre(Transform root, UnitPart part) => root.InverseTransformPoint(PartCentreWorld(part));

        private static Vector3 PartCentreWorld(UnitPart part)
        {
            if (part.CenterOfMass != null && part.GetComponent<Aircraft>() == null) return part.CenterOfMass.position;
            var sum = Vector3.zero; float weight = 0;
            foreach (var c in part.GetComponentsInChildren<Collider>(true))
            {
                if (c == null || !c.enabled || c.isTrigger) continue;
                if (c.GetComponentInParent<UnitPart>(true) != part) continue;
                var s = c.transform.lossyScale;
                var abs = new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z));
                Vector3 centre; float volume;
                switch (c)
                {
                    case BoxCollider box:
                        centre = box.transform.TransformPoint(box.center);
                        volume = Mathf.Abs(box.size.x * abs.x * box.size.y * abs.y * box.size.z * abs.z);
                        break;
                    case SphereCollider sphere:
                        centre = sphere.transform.TransformPoint(sphere.center);
                        float r = sphere.radius * Mathf.Max(abs.x, Mathf.Max(abs.y, abs.z));
                        volume = 4.18879f * r * r * r;
                        break;
                    case CapsuleCollider cap:
                        centre = cap.transform.TransformPoint(cap.center);
                        float along = cap.direction == 0 ? abs.x : cap.direction == 1 ? abs.y : abs.z;
                        float across = cap.direction == 0 ? Mathf.Max(abs.y, abs.z) : cap.direction == 1 ? Mathf.Max(abs.x, abs.z) : Mathf.Max(abs.x, abs.y);
                        float cr = cap.radius * across, ch = Mathf.Max(cap.height * along, 2 * cr);
                        volume = Mathf.PI * cr * cr * (ch - 2 * cr) + 4.18879f * cr * cr * cr;
                        break;
                    case MeshCollider mc when mc.sharedMesh != null:
                        var bounds = mc.sharedMesh.bounds;
                        centre = mc.transform.TransformPoint(bounds.center);
                        volume = Mathf.Abs(bounds.size.x * abs.x * bounds.size.y * abs.y * bounds.size.z * abs.z);
                        break;
                    default:
                        continue;
                }
                if (!(volume > 0) || float.IsInfinity(volume) || !Finite(centre)) continue;
                sum += centre * volume; weight += volume;
            }
            return weight > 0 ? sum / weight : part.transform.position;
        }

        private static void RetuneAero(GameObject prefab, AircraftDesign design, DesignStatsResult stats, AircraftDefinition donor,
                                       Func<double[], Vector3> toRoot, Vector3 cg, List<string> notes)
        {
            var root = prefab.transform;

            // Stock lifting parts and the controls that move them. The game applies a part's lift at its rigidbody's centre of
            // mass plus liftNormal.rotation * centerOfLift, so that is where the stock lift acts.
            var controls = prefab.GetComponentsInChildren<ControlSurface>(true);
            var flapParts = FlapParts(prefab);
            var donors = new List<DonorLift>();
            foreach (var p in prefab.GetComponentsInChildren<AeroPart>(true))
            {
                if (p.wingArea <= 0) continue;
                var ln = p.liftNormal != null ? p.liftNormal : p.transform;
                var stockPoint = PartCentreWorld(p) + ln.rotation * p.centerOfLift;
                var d = new DonorLift
                {
                    Part = p,
                    Point = root.InverseTransformPoint(stockPoint),
                    Up = root.InverseTransformDirection(ln.up).normalized,
                };
                foreach (var cs in controls.Where(c => c.attachedSurface == p))
                {
                    d.IsControl = true;
                    if (Mathf.Abs(cs.pitchRange) > 0.01f) d.Axes.Add("pitch");
                    if (Mathf.Abs(cs.rollRange) > 0.01f) d.Axes.Add("roll");
                    if (Mathf.Abs(cs.yawRange) > 0.01f) d.Axes.Add("yaw");
                    if (cs.flap) d.Axes.Add("flaps");
                }
                // Stock flaps are lowered by a high-lift device, not a control surface: design area on them would turn down
                // with the flap and grow its deployed area with it (the AF-02's flaps went from 1.4 to 14 m2 and tore off).
                if (flapParts.Contains(p)) { d.IsControl = true; d.Axes.Add("flaps"); }
                donors.Add(d);
            }
            if (donors.Count == 0) { notes.Add("no stock lifting parts found; lift unchanged"); return; }

            // Design lifting elements: each panel and each control surface, at its quarter-chord point.
            var elements = new List<DesignLift>();
            for (int wi = 0; wi < design.Wings.Count; wi++)
            {
                var w = design.Wings[wi];
                var up = WingSection.LiftUp(w);   // a cambered wing lifts as if it were turned nose-up a little
                var panelElement = Element(w.RootLeading, w.RootTrailing, w.TipTrailing, w.TipLeading, up, null, toRoot);
                panelElement.Key = $"w{wi}";
                panelElement.Tilts = w.TiltPivot != null;
                // An all-moving panel (stabilator, turning fin) is a control surface as a whole.
                if (w.Inputs != null && w.Inputs.Count > 0)
                {
                    foreach (var i in w.Inputs) { panelElement.Axes.Add(i.Axis); AddGain(panelElement, i.Axis, i.Gain); }
                    panelElement.Travel = System.Math.Max(System.Math.Abs(w.MinDeg), System.Math.Abs(w.MaxDeg));
                    panelElement.Servo = w.ServoDegPerSec;
                }
                elements.Add(panelElement);
                for (int si = 0; si < w.Surfaces.Count; si++)
                {
                    var s = w.Surfaces[si];
                    var e = Element(s.RootLeading, s.RootTrailing, s.TipTrailing, s.TipLeading, up, s, toRoot);
                    e.Key = $"w{wi}s{si}"; e.Tilts = w.TiltPivot != null;
                    elements.Add(e);
                }
            }
            // The two lengths of a folding wing lift together where the wing does in one piece.
            foreach (var (inner, outer, whole) in WingFold.Cuts(design.Wings))
            {
                if (design.Wings[inner].WholeChordM != null) continue;
                var (a, b) = (elements.Find(e => e.Key == $"w{inner}"), elements.Find(e => e.Key == $"w{outer}"));
                var all = Element(whole.RootLeading, whole.RootTrailing, whole.TipTrailing, whole.TipLeading, whole.Up, null, toRoot);
                if (a == null || b == null || !(a.Area + b.Area > 1e-4)) continue;
                var shift = all.Point - (a.Point * (float)a.Area + b.Point * (float)b.Area) / (float)(a.Area + b.Area);
                a.Point += shift; b.Point += shift;
            }
            // So do the stretches between a wing's points: each lifts a quarter of the whole wing's mean chord ahead of its middle.
            foreach (var g in design.Wings.Select((w, i) => (w, e: elements.Find(e => e.Key == $"w{i}"))).Where(x => x.w.WholeChordM != null && x.e != null).GroupBy(x => (x.w.Name, x.w.WholeChordM)))
            {
                Vector3 Chord(WingPanel w) => (toRoot(w.RootLeading) + toRoot(w.TipLeading) - toRoot(w.RootTrailing) - toRoot(w.TipTrailing)) / 2;
                float Wide(WingPanel w) => Vector3.Distance(toRoot(w.RootLeading) + toRoot(w.RootTrailing), toRoot(w.TipLeading) + toRoot(w.TipTrailing)) / 2;
                float wide = g.Sum(x => Wide(x.w)); if (!(wide > 0.05f)) continue;
                var mean = Vector3.zero; foreach (var x in g) mean += Chord(x.w) * (Wide(x.w) / wide);
                foreach (var x in g) x.e.Point += 0.25f * (mean - Chord(x.w));
            }
            elements.RemoveAll(e => !(e.Area >= 1e-4) || !Finite(e.Point) || !Finite(e.Up));
            if (elements.Count == 0) { notes.Add("the design has no lifting area; lift unchanged"); return; }

            // Normalise both planes to compare positions: x by half-span, z by length around their lift-weighted centres.
            float donorSemi = Mathf.Max(0.5f, donors.Max(d => Mathf.Abs(d.Point.x)));
            float designSemi = Mathf.Max(0.5f, elements.Max(e => Mathf.Abs(e.Point.x)));
            float donorLen = Mathf.Max(1f, donor.length), designLen = Mathf.Max(1f, (float)stats.LengthM);
            float donorZc = (float)(donors.Sum(d => d.Part.wingArea * d.Point.z) / donors.Sum(d => d.Part.wingArea));
            float designZc = (float)(elements.Sum(e => e.Area * e.Point.z) / elements.Sum(e => e.Area));

            int unmatched = 0;
            var steers = LiftMatch.SteersPitch(elements.Select(e => (e.Gains.TryGetValue("pitch", out var deg) ? (double)deg : 0, (double)e.Area, (double)(e.Point.z - cg.z))));
            int at = 0;
            foreach (var e in elements)
            {
                bool steer = steers[at++];
                bool vertical = Mathf.Abs(e.Up.x) > Mathf.Abs(e.Up.y);
                float ex = e.Point.x / designSemi, ez = (e.Point.z - designZc) / designLen;
                DonorLift? best = null; double bestScore = double.MaxValue;
                // First only parts that move the way this piece moves: area the design keeps fixed never rides on a stock
                // control surface, and a control only on a stock control of the same axis. (Main-wing area on the Revoker's
                // canards stalled them at full deflection and pitched the nose down when the AI pulled up.) Only if no such
                // part is left does a piece go to the nearest part of any kind. What steers the nose goes first of all to a part that does.
                for (int pass = steer ? -1 : 0; pass < 2 && best == null; pass++)
                foreach (var d in donors)
                {
                    bool dVertical = Mathf.Abs(d.Up.x) > Mathf.Abs(d.Up.y);
                    if (dVertical != vertical) continue;
                    if (pass < 0 && !d.Axes.Contains("pitch")) continue;
                    if (pass == 0 && d.IsControl && !e.Axes.Intersect(d.Axes).Any()) continue;
                    float dx = d.Point.x / donorSemi, dz = (d.Point.z - donorZc) / donorLen;
                    if (Mathf.Abs(ex) > 0.08f && Mathf.Abs(dx) > 0.08f && Mathf.Sign(ex) != Mathf.Sign(dx)) continue; // keep left on left
                    // A tail elevator never drives a stock canard, nor a canard a stock tail: on the other side of the centre of
                    // gravity the same deflection pitches the other way, and the lift point can't be moved that far.
                    if (e.Axes.Contains("pitch") && d.Axes.Contains("pitch"))
                    {
                        float es = e.Point.z - cg.z, ds = d.Point.z - cg.z;
                        if (Mathf.Abs(es) > 0.3f && Mathf.Abs(ds) > 0.3f && Mathf.Sign(es) != Mathf.Sign(ds)) continue;
                    }
                    double score = (ex - dx) * (ex - dx) + 4 * (ez - dz) * (ez - dz);
                    // A wing that stays put rides on parts that do, one that tilts on parts that tilt.
                    if (_tiltPose != null && _tiltPose.Holds(d.Part.transform) != e.Tilts) score += 0.6;
                    // Prefer a stock control that moves the same way; uncontrolled area prefers uncontrolled parts.
                    int shared = e.Axes.Intersect(d.Axes).Count();
                    if (e.Axes.Count > 0) score += shared > 0 ? -0.5 * shared : 1.0;
                    else if (d.IsControl) score += 0.6;
                    if (score < bestScore) { bestScore = score; best = d; }
                }
                if (best == null) { unmatched++; continue; }
                if (best.IsControl && e.Gains.Count > 0) best.Matched.Add(e);
                best.Area += e.Area;
                best.WeightedPoint += e.Point * (float)e.Area;
                best.WeightedUp += e.Up * (float)e.Area;
            }

            double before = donors.Sum(d => d.Part.wingArea), after = 0;
            int moved = 0, capped = 0;
            foreach (var d in donors)
            {
                var p = d.Part;
                if (d.Area <= 0) { p.wingArea = 0; continue; }
                p.wingArea = (float)d.Area;
                after += d.Area;
                var worldPoint = root.TransformPoint(d.WeightedPoint / (float)d.Area);
                var up = (d.WeightedUp / (float)d.Area).normalized;

                // 1. The lift direction first. Non-control parts get their own lift transform pointing where the design's panels
                //    point (dihedral, fins, canted tails); a stock liftNormal is never turned, since other things may hang under it.
                //    Control surfaces keep their stock hinge-mounted lift direction so deflections still work.
                if (!d.IsControl && up.sqrMagnitude > 0.5f)
                {
                    var worldUp = root.TransformDirection(up);
                    var ln = new GameObject("op_liftNormal").transform;
                    // Under the stock lift transform when there is one: flaps animate it, and the new direction follows.
                    ln.SetParent(p.liftNormal != null ? p.liftNormal : p.transform, false);
                    ln.position = worldPoint;
                    var fwd = Vector3.ProjectOnPlane(root.forward, worldUp);
                    if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.ProjectOnPlane(root.up, worldUp);
                    ln.rotation = Quaternion.LookRotation(fwd.normalized, worldUp);
                    p.liftNormal = ln;
                }

                // 2. Then the lift point, as the game reads it: an offset from the part's centre of mass (PartCentre, the same
                //    estimate the balance uses), in the lift transform's frame.
                var liftT = p.liftNormal != null ? p.liftNormal : p.transform;
                var offset = Quaternion.Inverse(liftT.rotation) * (worldPoint - PartCentreWorld(p));
                if (d.IsControl && offset.magnitude > MaxControlLiftOffset)
                {
                    // Stock control surfaces sit within 1.5 m of their lift point; further out, the surface's own lift would
                    // twist it off its hinge.
                    Plugin.Log.LogInfo($"  {design.Name}: lift offset on control surface {p.name} capped from {offset.magnitude:0.00} m to {MaxControlLiftOffset} m.");
                    offset = offset.normalized * MaxControlLiftOffset;
                    capped++;
                }
                if (Finite(offset)) p.centerOfLift = offset;
                moved++;
            }
            if (unmatched > 0)
                Warn($"{unmatched} pieces of the wings had no matching lifting part on the {_donorName}, so they give no lift in the game. Joining small pieces into bigger panels in the builder helps.");
            ApplyControlTravel(donors, controls, notes);
            LinkMovingSurfaces(root, donors, controls, notes);
            notes.Add($"lift retuned on {moved} of {donors.Count} stock parts ({before:0.#} -> {after:0.#} m2" + (unmatched > 0 ? $", {unmatched} design pieces unmatched" : "")
                      + (capped > 0 ? $", {capped} control-surface lift offsets capped at {MaxControlLiftOffset} m" : "") + ")");
        }

        private static DesignLift Element(double[] rl, double[] rt, double[] tt, double[] tl, double[] up, SurfaceDef? s, Func<double[], Vector3> toRoot)
        {
            double area = DesignStats.QuadArea(rl, rt, tt, tl);
            var c = (toRoot(rl) + toRoot(rt) + toRoot(tt) + toRoot(tl)) / 4;
            var lead = (toRoot(rl) + toRoot(tl)) / 2; var trail = (toRoot(rt) + toRoot(tt)) / 2;
            var point = s == null ? Vector3.Lerp(trail, lead, 0.75f) : c;   // quarter chord for panels
            var e = new DesignLift { Area = area, Point = point, Up = new Vector3((float)up[0], (float)up[1], (float)up[2]).normalized };
            if (s != null)
            {
                foreach (var i in s.Inputs) { e.Axes.Add(i.Axis); AddGain(e, i.Axis, i.Gain); }
                e.Travel = System.Math.Max(System.Math.Abs(s.MinDeg), System.Math.Abs(s.MaxDeg));
                e.Servo = s.ServoDegPerSec;
            }
            return e;
        }

        /// <summary>The design's moving surfaces drawn in the skin step (by key): their hinge pivot and hinge axis (root space).</summary>
        private static readonly Dictionary<string, (Transform pivot, Vector3 axis)> _movingVisuals = new Dictionary<string, (Transform, Vector3)>();

        /// <summary>
        /// Each moving surface the design draws turns with the stock control surface its lift rides on: it copies that
        /// surface's deflection (which the game sets from the controls, with the design's travel), so what you see is what
        /// the flight model does. A surface whose lift rides on a fixed stock part stays still.
        /// </summary>
        private static void LinkMovingSurfaces(Transform root, List<DonorLift> donors, ControlSurface[] controls, List<string> notes)
        {
            if (_movingVisuals.Count == 0) return;
            int linked = 0;
            foreach (var d in donors)
            {
                if (!d.IsControl) continue;
                var cs = controls.FirstOrDefault(c => c != null && c.attachedSurface == d.Part && c.visibleMesh != null);
                if (cs == null) continue;
                var stock = cs.visibleMesh.transform;
                var stockAxis = root.InverseTransformDirection(stock.parent != null ? stock.parent.TransformDirection(stock.localRotation * Vector3.right) : stock.right);
                foreach (var e in d.Matched)
                {
                    if (!_movingVisuals.TryGetValue(e.Key, out var mv) || mv.pivot == null) continue;
                    var f = mv.pivot.gameObject.AddComponent<SurfaceFollower>();
                    f.Stock = stock;
                    f.StockRest = stock.localRotation;
                    f.Axis = mv.axis.normalized;
                    f.Sign = Vector3.Dot(stockAxis, mv.axis) >= 0 ? 1f : -1f;
                    _movingVisuals.Remove(e.Key);
                    linked++;
                }
            }
            notes.Add($"moving surfaces: {linked} follow their stock control surfaces, {_movingVisuals.Count} stay still");
            _movingVisuals.Clear();
        }

        private static void AddGain(DesignLift e, string axis, double gain)
        {
            if (string.IsNullOrEmpty(axis) || double.IsNaN(gain) || double.IsInfinity(gain)) return;
            e.Gains[axis] = e.Gains.TryGetValue(axis, out var g) ? g + gain : gain;
        }

        // ------------------------------------------------------------------ control travel

        /// <summary>How far a design's travel may take a stock control surface from its own (the game's autopilot is tuned to it).</summary>
        private const float MinTravelScale = 0.4f, MaxTravelScale = 2f;

        /// <summary>
        /// The design's control travel and speed on the stock control surfaces its controls ride on. The game moves a surface
        /// by input x range on each axis it has (pitch, roll, yaw), clamped to that range, at its servo speed; each stock range
        /// takes the area-weighted travel of the design's controls on that axis (its gain, no more than its travel limit),
        /// keeping the stock sign (which way the surface turns), within 0.4 to 2 times the stock range. An axis the design
        /// doesn't drive there keeps the stock range; an axis the stock surface doesn't have can't be added. The game's flap
        /// surfaces take the design's flap travel.
        /// </summary>
        private static void ApplyControlTravel(List<DonorLift> donors, ControlSurface[] controls, List<string> notes)
        {
            int changed = 0, clamped = 0;
            var log = new List<string>();
            foreach (var d in donors)
            {
                if (!d.IsControl || d.Matched.Count == 0) continue;
                foreach (var cs in controls.Where(c => c != null && c.attachedSurface == d.Part))
                {
                    string Axis(string axis, ref float range)
                    {
                        var els = d.Matched.Where(e => e.Gains.ContainsKey(axis)).ToList();
                        if (els.Count == 0 || Mathf.Abs(range) < 0.01f) return "";
                        double area = els.Sum(e => e.Area);
                        if (!(area > 0)) return "";
                        double deg = els.Sum(e => e.Area * System.Math.Min(System.Math.Abs(e.Gains[axis]), e.Travel > 0 ? e.Travel : double.MaxValue)) / area;
                        float stock = Mathf.Abs(range);
                        float want = (float)deg;
                        float set = Mathf.Clamp(want, stock * MinTravelScale, stock * MaxTravelScale);
                        if (System.Math.Abs(set - want) > 0.05f) clamped++;
                        if (!(set > 0) || float.IsNaN(set)) return "";
                        string text = $"{axis} {stock:0.#}->{set:0.#}";
                        range = Mathf.Sign(range) * set;
                        return text;
                    }
                    var parts = new List<string>();
                    if (cs.flap)
                    {
                        float r = cs.pitchRange;
                        var t = Axis("flaps", ref r);
                        if (t.Length > 0) { cs.pitchRange = r; parts.Add(t); }
                    }
                    else
                    {
                        float pr = cs.pitchRange, rr = cs.rollRange, yr = cs.yawRange;
                        foreach (var t in new[] { Axis("pitch", ref pr), Axis("roll", ref rr), Axis("yaw", ref yr) }) if (t.Length > 0) parts.Add(t);
                        cs.pitchRange = pr; cs.rollRange = rr; cs.yawRange = yr;
                    }
                    var servos = d.Matched.Where(e => e.Servo > 0).ToList();
                    if (servos.Count > 0)
                    {
                        float stockServo = cs.servoSpeed;
                        float want = (float)(servos.Sum(e => e.Area * e.Servo) / servos.Sum(e => e.Area));
                        float set = stockServo > 0 ? Mathf.Clamp(want, stockServo * 0.5f, stockServo * 4f) : want;
                        if (set > 0 && !float.IsNaN(set)) { parts.Add($"speed {stockServo:0}->{set:0} deg/s"); cs.servoSpeed = set; }
                    }
                    if (parts.Count > 0) { changed++; log.Add($"{cs.attachedSurface.name} " + string.Join(", ", parts)); }
                }
            }
            notes.Add($"control travel: {changed} stock surfaces set from the design" + (clamped > 0 ? $" ({clamped} axes held within {MinTravelScale}-{MaxTravelScale}x stock)" : "") +
                      (log.Count > 0 ? " [" + string.Join("; ", log) + "]" : ""));
            if (changed > 0) Change($"Its control surfaces move as far and as fast as set in the builder ({changed} of the {_donorName}'s surfaces).");
        }

        // ------------------------------------------------------------------ pitch balance

        /// <summary>A stock lifting part as it was before OpenPlane changed it.</summary>
        private sealed class StockAero
        {
            public float Area;
            public Vector3 CenterOfLift;
            public Transform? LiftNormal;
            public float Behind;   // its lift point's distance behind the centre of gravity (m)
        }

        private sealed class StockAeroSet
        {
            public readonly Dictionary<AeroPart, StockAero> Parts = new Dictionary<AeroPart, StockAero>();
            public Pitch Pitch = new Pitch();
        }

        /// <summary>
        /// Pitch numbers as the game's flight model sees them. Every lifting part makes lift in proportion to its area at its
        /// own lift point, and the game has no downwash, so for each part facing up: its area times how far its lift point is
        /// behind the centre of gravity.
        /// </summary>
        private sealed class Pitch
        {
            public double Stiffness;          // sum over all parts; positive = the nose comes back down by itself (stable)
            public double Control;            // pitch controls: area x arm; negative when a control ended up on the wrong side
            public double ControlStiffness;   // the pitch controls' own share of Stiffness
            public double Area, ControlArea;
            /// <summary>How hard the controls can pitch the plane compared with how hard it resists: the AoA reach of the elevator.</summary>
            public double Ratio => Stiffness > 1e-6 ? Control / Stiffness : double.PositiveInfinity;
        }

        /// <summary>
        /// Makes both of the game's flight models put each part's lift at the same point. Up close (full physics) the lift acts
        /// at the part's centre of mass plus centerOfLift. Far away, and for every AI plane when it spawns, game 0.35 uses one
        /// body for the whole plane (simple physics) and puts the lift at liftNormal's own position plus centerOfLift. OpenPlane's
        /// markers sat at the lift point already, so there the offset counted twice: wings lifted up to metres from where the
        /// design has them. Each lifting part gets a marker placed so that marker plus offset is the full-physics point; it hangs
        /// under the old one, so hinges and flaps still turn it.
        /// </summary>
        private static void AlignLiftMarkers(GameObject prefab, List<string> notes)
        {
            int n = 0; float most = 0;
            foreach (var p in prefab.GetComponentsInChildren<AeroPart>(true))
            {
                if (!(p.wingArea > 0)) continue;
                var frame = LiftFrame(p);
                var point = PartCentreWorld(p) + frame.rotation * p.centerOfLift;
                float off = (frame.TransformPoint(p.centerOfLift) - point).magnitude;
                if (!Finite(point) || !(off > 0.01f)) continue;
                var marker = new GameObject("op_liftPoint").transform;
                marker.SetParent(frame, false);
                marker.rotation = frame.rotation;
                marker.position = point - marker.TransformVector(p.centerOfLift);
                p.liftNormal = marker;
                n++; most = Mathf.Max(most, off);
            }
            if (n > 0) notes.Add($"lift markers lined up on {n} parts (up to {most:0.00} m off in simple physics)");
        }

        private static Transform LiftFrame(AeroPart p) => p.liftNormal != null ? p.liftNormal : p.transform;

        private static Vector3 LiftPoint(Transform root, AeroPart p) => root.InverseTransformPoint(PartCentreWorld(p) + LiftFrame(p).rotation * p.centerOfLift);

        private static bool FacesUp(Transform root, AeroPart p)
        {
            var up = root.InverseTransformDirection(LiftFrame(p).up);
            return Mathf.Abs(up.y) >= Mathf.Abs(up.x);
        }

        private static HashSet<AeroPart> PitchControls(GameObject prefab)
            => new HashSet<AeroPart>(prefab.GetComponentsInChildren<ControlSurface>(true)
                .Where(c => c != null && Mathf.Abs(c.pitchRange) > 0.01f).Select(c => c.attachedSurface as AeroPart).Where(p => p != null).Cast<AeroPart>());

        private static StockAeroSet SnapshotAero(GameObject prefab, Vector3 cg)
        {
            var root = prefab.transform;
            var set = new StockAeroSet();
            foreach (var p in prefab.GetComponentsInChildren<AeroPart>(true))
                set.Parts[p] = new StockAero { Area = p.wingArea, CenterOfLift = p.centerOfLift, LiftNormal = p.liftNormal, Behind = cg.z - LiftPoint(root, p).z };
            set.Pitch = MeasurePitch(prefab, cg, set);
            return set;
        }

        private static Pitch MeasurePitch(GameObject prefab, Vector3 cg, StockAeroSet stock)
        {
            var root = prefab.transform;
            var controls = PitchControls(prefab);
            var r = new Pitch();
            foreach (var p in prefab.GetComponentsInChildren<AeroPart>(true))
            {
                if (!(p.wingArea > 0) || !FacesUp(root, p)) continue;
                double behind = cg.z - LiftPoint(root, p).z;
                if (double.IsNaN(behind) || double.IsInfinity(behind)) continue;
                r.Area += p.wingArea;
                r.Stiffness += p.wingArea * behind;
                if (!controls.Contains(p)) continue;
                // A control pitches the plane the way its stock deflection expects only on the stock side of the centre of gravity.
                float stockBehind = stock.Parts.TryGetValue(p, out var s) ? s.Behind : (float)behind;
                bool sameSide = Math.Abs(behind) < 0.05 || Math.Sign(behind) == Math.Sign(stockBehind);
                r.Control += p.wingArea * Math.Abs(behind) * (sameSide ? 1 : -1);
                r.ControlStiffness += p.wingArea * behind;
                r.ControlArea += p.wingArea;
            }
            return r;
        }

        /// <summary>Reach to aim for when the stock plane itself measures neutral or unstable in pitch (canard deltas).</summary>
        private const double DefaultReachTarget = 1.5;

        private static string Reach(double r) => double.IsInfinity(r) || double.IsNaN(r) ? "n/a" : r.ToString("0.00");

        /// <summary>Every lifting part a control surface moves (any axis), whose lift point must stay near its hinge.</summary>
        private static HashSet<AeroPart> MovedParts(GameObject prefab)
        {
            var moved = new HashSet<AeroPart>(prefab.GetComponentsInChildren<ControlSurface>(true)
                .Select(c => c != null ? c.attachedSurface as AeroPart : null).Where(p => p != null).Cast<AeroPart>());
            moved.UnionWith(FlapParts(prefab));
            return moved;
        }

        /// <summary>Lifting parts a high-lift device (flap or slat) moves.</summary>
        private static HashSet<AeroPart> FlapParts(GameObject prefab)
            => new HashSet<AeroPart>(prefab.GetComponentsInChildren<HighLiftDevice>(true)
                .Select(h => h == null ? null : HarmonyLib.Traverse.Create(h).Field("aeroPart").GetValue<AeroPart>()).Where(p => p != null).Cast<AeroPart>());

        /// <summary>
        /// Joints sized for the design's loads. Each part's joint is tuned for the stock plane's lift and weight; a part that now
        /// carries several times its stock area (or holds parts that do, or sits on a heavier plane) would tear off in the first
        /// hard pull (the AF-02's wingtip and flap broke 12 s into flight). Joints only get stronger, never weaker.
        /// </summary>
        private static void StrengthenJoints(GameObject prefab, AircraftDefinition donor, StockAeroSet stock, FlightReport flight, List<string> notes)
        {
            float stockTotal = stock.Parts.Values.Sum(s => Mathf.Max(0, s.Area));
            float total = prefab.GetComponentsInChildren<AeroPart>(true).Sum(p => Mathf.Max(0, p.wingArea));
            float massRatio = donor.mass > 0 && Positive(flight.EmptyMassKg) ? (float)(flight.EmptyMassKg / donor.mass) : 1f;
            float global = Mathf.Max(1f, stockTotal > 0 ? total / stockTotal : 1f, massRatio);
            float Own(AeroPart p)
            {
                float stockArea = stock.Parts.TryGetValue(p, out var s) ? s.Area : 0f;
                return Mathf.Max(0, p.wingArea) / Mathf.Max(0.5f, stockArea);
            }
            // A joint carries its own part's load and everything outboard of it (its child parts).
            float Load(AeroPart p)
            {
                float f = Own(p);
                foreach (var child in p.GetComponentsInChildren<AeroPart>(true))
                    if (child != p) f = Mathf.Max(f, Own(child));
                return f;
            }
            int strengthened = 0; float most = 1;
            foreach (var p in prefab.GetComponentsInChildren<AeroPart>(true))
            {
                if (p.joints == null || p.joints.Length == 0) continue;
                float k = Mathf.Clamp(Mathf.Max(global, Load(p)), 1f, 20f);
                if (float.IsNaN(k) || k <= 1.01f) continue;
                foreach (var j in p.joints)
                {
                    if (j == null) continue;
                    j.breakForce *= k;
                    j.breakTorque *= k;
                }
                strengthened++;
                most = Mathf.Max(most, k);
            }
            if (strengthened > 0) notes.Add($"joints strengthened on {strengthened} parts (up to x{most:0.0})");
        }

        /// <summary>
        /// Makes sure the copy can still raise its nose. A design balanced for a flight model with downwash (Flyout, real
        /// planes) has a tail that works much harder in Nuclear Option, so a very stable design ends up far stiffer in pitch than
        /// any stock plane, with an elevator that can't lift the nose off the runway. Steps:
        /// 0. if no pitch control works the right way any more, the stock pitch controls get their area back;
        /// 1. if the copy is still too stiff for its controls (under 70 % of the stock plane's reach), the fixed lift moves
        ///    forward (as if the centre of gravity sat a little further back), never below a 4 % stability margin;
        /// 2. if that isn't enough, the pitch controls grow (at most 2.5 times), only where growing them helps.
        /// Designs that are unstable in pitch are left to the game's autopilot.
        /// </summary>
        private static void BalancePitch(GameObject prefab, FlightReport flight, DesignStatsResult stats, Vector3 cg, StockAeroSet stock, List<string> notes)
        {
            var sp = stock.Pitch;
            if (!(sp.Control > 0) || !(sp.Area > 0)) return;   // the stock plane has no pitch control to compare with
            var root = prefab.transform;
            var controls = PitchControls(prefab);
            var copy = MeasurePitch(prefab, cg, stock);
            string start = $"pitch reach {Reach(copy.Ratio)} (stock {Reach(sp.Ratio)})";
            var did = new List<string>();
            string Done(string end) => start + (did.Count > 0 ? "; " + string.Join(", ", did) : "") + end;

            // 0. No pitch control left that works the right way (the design's elevator went to a part on the other side of the
            //    centre of gravity, or nowhere): the stock pitch controls get their stock area back, scaled with the plane, at
            //    their stock lift points.
            double areaScale = Math.Max(0.1, copy.Area / sp.Area);
            if (copy.Control <= 0.15 * sp.Control * areaScale)
            {
                foreach (var p in controls)
                {
                    if (!stock.Parts.TryGetValue(p, out var s) || !(s.Area > 0)) continue;
                    double behind = cg.z - LiftPoint(root, p).z;
                    bool wrongSide = p.wingArea > 0 && Math.Abs(behind) >= 0.05 && Math.Sign(behind) != Math.Sign(s.Behind);
                    if (p.wingArea > 0 && !wrongSide) continue;
                    p.wingArea = (float)(s.Area * areaScale);
                    p.liftNormal = s.LiftNormal;
                    p.centerOfLift = s.CenterOfLift;
                }
                copy = MeasurePitch(prefab, cg, stock);
                did.Add($"stock pitch controls given back ({copy.ControlArea:0.0} m2)");
                Change($"Your elevators sit on the other side of the centre of gravity from the {_donorName}'s pitch controls, so the {_donorName}'s own pitch controls steer it (sized to your plane).");
            }

            // Parts a control surface moves keep their lift points (a lift point far from its hinge twists the surface off);
            // the fixed lifting parts are the ones that move.
            double mac = Positive(flight.MeanChordM) ? flight.MeanChordM : Positive(stats.SpanM) ? stats.WingAreaM2 / stats.SpanM : 1;
            double maxShift = 0.15 * Math.Max(1, stats.LengthM);
            var moved = MovedParts(prefab);
            double fixedArea = 0;
            var fixedParts = new List<AeroPart>();
            foreach (var p in prefab.GetComponentsInChildren<AeroPart>(true))
                if (p.wingArea > 0 && !moved.Contains(p) && FacesUp(root, p)) { fixedParts.Add(p); fixedArea += p.wingArea; }
            void ShiftFixed(double metresForward)
            {
                var worldShift = root.TransformDirection(Vector3.forward) * (float)metresForward;
                foreach (var p in fixedParts) p.centerOfLift += Quaternion.Inverse(LiftFrame(p).rotation) * worldShift;
            }

            // 1a. Strongly unstable as the game flies it (more than 5 % of a chord; usually a weight estimate that put the
            //     centre of gravity too far back): the fixed lift moves back until the plane is just stable.
            if (copy.Stiffness < -0.05 * mac * copy.Area && fixedArea > 0)
            {
                double back = Math.Min((0.02 * mac * copy.Area - copy.Stiffness) / fixedArea, maxShift);
                ShiftFixed(-back);
                copy = MeasurePitch(prefab, cg, stock);
                did.Add($"fixed lift moved {back:0.00} m back (it was unstable in the game)");
                Change($"It was unstable in the game's flight model, so OpenPlane moved its lift {back:0.00} m back. To fly as you designed it, move weight forward or the wings back in the builder.");
            }

            // At least 70 % of the stock plane's reach, and never under the minimum every plane that flew in testing had.
            double target = System.Math.Max(sp.Stiffness > 0 ? 0.7 * sp.Ratio : DefaultReachTarget, GameEstimates.MinPitchReach);
            if (copy.Stiffness <= 0) { notes.Add(Done(", slightly unstable in pitch: left to the autopilot")); return; }
            if (copy.Ratio >= target) { notes.Add(Done($" -> {Reach(copy.Ratio)}, fine")); return; }

            // 1. Too stiff for its controls: move the fixed lift forward, never below a 4 % stability margin.
            double floor = 0.04 * mac * copy.Area;
            double want = Math.Max(floor, copy.Control > 0 ? copy.Control / target : floor);
            if (want < copy.Stiffness && fixedArea > 0)
            {
                double shift = Math.Min((copy.Stiffness - want) / fixedArea, maxShift);
                ShiftFixed(shift);
                copy = MeasurePitch(prefab, cg, stock);
                did.Add($"fixed lift moved {shift:0.00} m forward");
                Change($"It was too stiff in pitch for its elevator in the game, so OpenPlane moved its lift {shift:0.00} m forward. A bigger elevator, or the wing further forward, makes this unnecessary.");
            }

            // 2. Bigger pitch controls. Reach = k*C / (Sf + k*Sc) only grows with k while the fixed parts are stable (Sf > 0);
            //    on planes whose fixed parts are unstable (all-moving tails carrying the stability) bigger controls make it worse.
            double sf = copy.Stiffness - copy.ControlStiffness;
            if (copy.Ratio < target && copy.Control > 0 && sf > 1e-6)
            {
                double den = copy.Control - target * copy.ControlStiffness;
                double k = den > 1e-6 ? target * sf / den : 2.5;
                k = Math.Min(2.5, Math.Max(1, double.IsNaN(k) ? 2.5 : k));
                if (k > 1.01)
                {
                    foreach (var p in controls) if (p.wingArea > 0) p.wingArea *= (float)k;
                    copy = MeasurePitch(prefab, cg, stock);
                    did.Add($"pitch controls x{k:0.0}");
                    Change($"OpenPlane made its pitch controls {k:0.0} times larger in the game so it can lift its nose. Enlarging the elevator in the builder makes this unnecessary.");
                }
            }
            if (copy.Ratio < 0.9 * target)
                Warn($"Its pitch control is still weak in the game (reach {Reach(copy.Ratio)}; {target:0.0} is needed), so it may not lift its nose on takeoff or pull out of a dive. Enlarge the elevator or move the wing forward in the builder.");
            notes.Add(Done($" -> {Reach(copy.Ratio)}" + (copy.Ratio < target ? " (still short)" : "")));
        }

        /// <summary>
        /// Flaps and slats (HighLiftDevice) add their stock extra area when they deploy at low speed. Scaled with the part's new
        /// area, so a part the design doesn't use (area 0) adds nothing at a stock lift point on takeoff and landing.
        /// </summary>
        private static void ScaleHighLift(GameObject prefab, StockAeroSet stock, List<string> notes)
        {
            int n = 0;
            foreach (var h in prefab.GetComponentsInChildren<HighLiftDevice>(true))
            {
                var t = HarmonyLib.Traverse.Create(h);
                var part = t.Field("aeroPart").GetValue<AeroPart>();
                if (part == null || !stock.Parts.TryGetValue(part, out var s) || !(s.Area > 0)) continue;
                var extra = t.Field("deployedArea");
                float stockExtra = extra.GetValue<float>();
                float scaled = stockExtra * Mathf.Max(0, part.wingArea) / s.Area;
                if (float.IsNaN(scaled) || float.IsInfinity(scaled)) continue;
                extra.SetValue(scaled);
                n++;
            }
            if (n > 0) notes.Add($"flaps and slats scaled on {n} parts");
        }

        private static void ScaleDrag(GameObject prefab, AircraftDefinition donor, DesignStatsResult stats, FlightReport flight, List<string> notes)
        {
            // Body drag follows the plane's side profile (length x height) compared with the stock plane.
            if (!(donor.length > 0) || !(donor.height > 0) || !Positive(stats.LengthM) || !Positive(stats.HeightM)) return;
            float ratio = Mathf.Clamp((float)(stats.LengthM * stats.HeightM / (donor.length * donor.height)), 0.25f, 4f);
            if (float.IsNaN(ratio)) return;
            foreach (var p in prefab.GetComponentsInChildren<AeroPart>(true)) p.dragArea *= ratio;
            // With a leg down its part's drag becomes this figure.
            foreach (var g in prefab.GetComponentsInChildren<LandingGear>(true)) PlaneSystems.Scale(g, "extendedDrag", ratio);
            float Of(LandingGear g) => HarmonyLib.Traverse.Create(g).Field("extendedDrag").GetValue<float>();
            float Body(LandingGear g) { var part = HarmonyLib.Traverse.Create(g).Field("attachedPart").GetValue() as AeroPart ?? g.GetComponentInParent<AeroPart>(true); return part != null ? part.dragArea : 0f; }
            var legs = prefab.GetComponentsInChildren<LandingGear>(true);
            float adds = legs.Sum(g => Mathf.Max(0f, Of(g) - Body(g))), stock = adds;
            float stockWheels = adds / ratio;
            // The stock propeller plane has almost twice a trainer's power and wheels to match: they ate half its push just after take-off.
            // (The game's drag area counts half.)
            float want = 2f * (float)GameEstimates.WheelDragM2(flight.GrossMassKg);
            // A jet slows down with its wheels, so they stay close to the stock plane's for its weight; a long body made them far more (the Heron's were 1.8 times that).
            if (!flight.OnPropellers) want = (float)GameEstimates.MostJetWheelDrag(stockWheels, donor.mass, flight.EmptyMassKg);
            if (want > 0f && adds > want)
            {
                foreach (var g in legs) { float body = Body(g), leg = Of(g) - body; if (leg > 0f) HarmonyLib.Traverse.Create(g).Field("extendedDrag").SetValue(body + leg * want / adds); }
                adds = want;
            }
            notes.Add($"body drag x{ratio:0.00}, all of it {prefab.GetComponentsInChildren<AeroPart>(true).Sum(p => p.dragArea):0.00} m2, lowered wheels add " + (adds < stock ? $"{adds:0.00} m2, not {stock:0.00}" : $"{adds:0.00} m2"));
        }

        // ------------------------------------------------------------------ engines, mass, handling

        private static void SetMass(AircraftDefinition def, AircraftDefinition donor, GameObject prefab, FlightReport flight, List<string> notes)
        {
            if (!Positive(flight.EmptyMassKg) || !(donor.mass > 0)) return;
            float ratio = Mathf.Clamp((float)(flight.EmptyMassKg / donor.mass), 0.1f, 10f);
            if (float.IsNaN(ratio)) return;
            var parts = prefab.GetComponentsInChildren<UnitPart>(true);
            foreach (var part in parts) part.mass *= ratio;
            foreach (var rb in prefab.GetComponentsInChildren<Rigidbody>(true)) rb.mass *= ratio;
            // The definition's mass is what Aircraft.SetSimplePhysics gives the whole plane (remote and distant planes). Set it
            // explicitly: the stock value (the sum of the stock prefab's parts) times the same ratio as every part. Never
            // CacheMass(): it counts only active parts, and this copy sits under an inactive holder, so it would give 0.
            def.mass = donor.mass * ratio;

            // Landing gear carries its own mass (it is taken off the part when a wheel breaks) and springs tuned for the stock
            // weight: scale them too, so a lighter plane doesn't sit on springs several times too stiff, and a broken wheel
            // can't leave a part with negative mass.
            int legs = 0;
            foreach (var g in prefab.GetComponentsInChildren<LandingGear>(true))
            {
                g.mass *= ratio; g.springRate *= ratio; g.dampingRate *= ratio;
                legs++;
            }
            notes.Add($"mass {donor.mass:0} -> {def.mass:0} kg (x{ratio:0.00}" + (legs > 0 ? $", {legs} gear legs' mass and springs too" : "") + ")");
        }

        private static void ScaleFuel(GameObject prefab, FlightReport flight, List<string> notes)
        {
            var tanks = prefab.GetComponentsInChildren<FuelTank>(true);
            double total = tanks.Sum(t => (double)t.fuelCapacity);
            if (tanks.Length == 0 || !Positive(total) || !Positive(flight.FuelMassKg)) return;
            float f = (float)(flight.FuelMassKg / total);
            foreach (var t in tanks) t.fuelCapacity *= f;
            notes.Add($"fuel {total:0} -> {flight.FuelMassKg:0} kg");
        }

        // ------------------------------------------------------------------ landing gear

        /// <summary>A landing-gear leg's whole object: from the gear up to the one hanging straight off its part.</summary>
        private static Transform LegRoot(Transform root, Transform gear)
        {
            var leg = gear;
            while (leg.parent != null && leg.parent != root && leg.parent.GetComponent<UnitPart>() == null) leg = leg.parent;
            return leg;
        }

        /// <summary>
        /// Stands the stock landing-gear legs under the design's wheels: each leg (with its retraction arm's target) moves to
        /// the nearest design wheel on its side, at its stock height: a nose leg across and along, main legs across only (see
        /// below). Moving legs up or down put
        /// wheels where the stock spawn height and suspension don't expect them (wheels broke on the runway), so the height
        /// stays. A nose leg only moves to a wheel ahead of the centre of gravity and a main leg to one behind it, so a
        /// tricycle stock leg never becomes a tail wheel. (On the stock spots a shorter design's nose wheel hung in the air
        /// ahead of its nose.)
        /// </summary>
        private static void FitGear(GameObject prefab, AircraftDesign design, Func<double[], Vector3> toRoot, Vector3 cg, List<string> notes)
        {
            var root = prefab.transform;
            var legs = prefab.GetComponentsInChildren<LandingGear>(true).Where(g => g != null).ToList();
            if (legs.Count == 0 || design.Gear == null || design.Gear.Count == 0) return;
            var gearDefs = design.Gear.Where(g => g?.Position != null && Finite(toRoot(g.Position))).ToList();
            var wheels = gearDefs.Select(g => toRoot(g.Position)).ToList();
            // Steering and brakes as designed, on the legs matched below. A design with no steering (or no brakes) at all keeps
            // the stock plane's, so a converted plane whose file says nothing doesn't lose them.
            // Planes converted from Flyout keep the stock ones: Flyout's gear flags don't mean the same (the converted Su-57 steers
            // on its main wheels and not its nose, and lost its stock nose steering, so it couldn't taxi).
            bool converted = string.Equals(design.Origin?.Source, "flyout", StringComparison.OrdinalIgnoreCase);
            bool anySteers = !converted && gearDefs.Any(g => g.Steerable), anyBrakes = !converted && gearDefs.Any(g => g.Brakes);
            int steerSet = 0, brakeSet = 0;
            var armTargets = prefab.GetComponentsInChildren<Transform>(true)
                .Where(t => t.name.IndexOf("armtarget", StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            int moved = 0;
            // A leg stands where it feels for the ground. Most stock planes have the leg's own point right above that; the game's light attack plane has it 2 m ahead and
            // on the other leg's side, and a design's main wheels found no leg there and got two more, made like the nose's (the starter trainer stood on five).
            var spots = legs.Select(g =>
            {
                var own = root.InverseTransformPoint(g.transform.position);
                var foot = root.InverseTransformPoint((g.castPoint != null ? g.castPoint : g.bumpStop != null ? g.bumpStop.transform : g.transform).position);
                return new Vector2(foot.x - own.x, foot.z - own.z).magnitude > 0.75f ? foot : own;
            }).ToList();
            var picks = GearMatch.Match(spots.Select(s => ((double)s.x, (double)s.z)).ToList(), wheels.Select(w => ((double)w.x, (double)w.z)).ToList(), cg.z, keepEnds: true);
            float? mainZ = spots.Any(s => s.z <= cg.z) ? spots.Where(s => s.z <= cg.z).Average(s => s.z) : (float?)null;
            foreach (var pick in picks)
            {
                var g = legs[pick.Leg]; var cur = spots[pick.Leg]; int best = pick.Wheel;
                bool centre = Mathf.Abs(cur.x) < (float)GearMatch.Centre;
                var gt = HarmonyLib.Traverse.Create(g);
                if (anySteers && gt.Field("steering").GetValue<bool>() != gearDefs[best].Steerable) { gt.Field("steering").SetValue(gearDefs[best].Steerable); steerSet++; }
                if (anyBrakes && gt.Field("braked").GetValue<bool>() != gearDefs[best].Brakes) { gt.Field("braked").SetValue(gearDefs[best].Brakes); brakeSet++; }
                // A nose leg moves to the design's nose wheel, but stays at least 1 m ahead of the loaded centre of gravity.
                // Main legs only move across, to the design's track: along the plane they keep their stock spot, so the
                // plane can't sit back on its tail and rotates on takeoff as the stock plane does (main legs moved forward
                // to the design's wheels tipped the Ta-183 onto its tail and left the Fighter and Trainer stuck).
                float z = wheels[best].z;
                if (cur.z > cg.z) z = Mathf.Max(z, cg.z + 1f);
                else z = cur.z;
                var delta = new Vector3((float)pick.X - cur.x, 0, z - cur.z);
                if (delta.magnitude < 0.05f || delta.magnitude > 12f) continue;
                var worldDelta = root.TransformVector(delta);
                // The whole leg: from the gear up to the object hanging straight off its part (its mount or hinge).
                var leg = LegRoot(root, g.transform);
                // Its retraction arm points at a target beside the leg: the nearest one on its side moves with it.
                var arm = armTargets.Where(a => !a.IsChildOf(leg))
                    .Select(a => (a, p: root.InverseTransformPoint(a.position)))
                    .Where(x => (centre ? Mathf.Abs(x.p.x) < 0.35f : Mathf.Sign(x.p.x) == Mathf.Sign(cur.x)) && (x.p - cur).magnitude < 3f)
                    .OrderBy(x => (x.p - cur).sqrMagnitude).Select(x => x.a).FirstOrDefault();
                leg.position += worldDelta;
                if (arm != null) { arm.position += worldDelta; armTargets.Remove(arm); }
                moved++;
                // Closer to the main legs it carries more of the weight.
                float heavier = cur.z > cg.z && mainZ is float mz ? (float)GearMatch.NoseLoad(cur.z, z, mz) : 1f;
                if (heavier > 1.05f) { g.springRate *= heavier; g.dampingRate *= heavier; notes.Add($"{g.name} stands {cur.z - z:0.0} m closer to the main legs: spring and damper x{heavier:0.00}"); }
            }
            notes.Add($"landing gear: {moved} of {legs.Count} legs moved under the design's wheels; steering changed on {steerSet}, brakes on {brakeSet}" +
                      $" (steering: {string.Join(",", legs.Select(l => HarmonyLib.Traverse.Create(l).Field("steering").GetValue<bool>() ? "y" : "n"))}, brakes: {string.Join(",", legs.Select(l => HarmonyLib.Traverse.Create(l).Field("braked").GetValue<bool>() ? "y" : "n"))})");
            int more = MoreLegs(prefab, legs, gearDefs, wheels, cg.z, picks, anySteers, anyBrakes, notes);
            // A plane with a tail wheel keeps the stock nose leg, which carries it on the ground, but doesn't show it: it stood by itself ahead of the propeller.
            foreach (int i in Enumerable.Range(0, legs.Count).Where(i => picks.Count > 0 && picks.All(p => p.Leg != i) && Mathf.Abs(spots[i].x) < (float)GearMatch.Centre
                                                                         && wheels.All(w => Mathf.Abs(w.z - spots[i].z) > (float)GearMatch.Near || Mathf.Abs(w.x) >= (float)GearMatch.Centre)))
            {
                foreach (var r in LegRoot(root, legs[i].transform).GetComponentsInChildren<Renderer>(true)) r.enabled = false;
                notes.Add($"{legs[i].name} has no wheel of the design: it still carries the plane, unseen");
                Change($"On the ground it stands level, held by the {_donorName}'s nose leg, which isn't shown (OpenPlane doesn't stand planes on a tail wheel yet).");
            }
            if (moved > 0) Change($"Its landing gear stands where you placed the wheels ({moved} of the {_donorName}'s legs moved there, at their stock length{(more > 0 ? $", {more} more made like them" : "")}).");
        }

        // ------------------------------------------------------------------ decals

        /// <summary>
        /// The design's decals: each picture projected onto the skin (body and wings, as drawn), a mesh of its own just off the
        /// skin, with a see-through material (the first of the game's shaders that can cut out or blend a picture; the notes say
        /// which, for the self-test).
        /// </summary>
        private static void DrawDecals(AircraftDesign design, List<MeshData> meshes, Transform visual, Material skin, List<string> notes)
        {
            var skinTris = Decals.Skin(meshes, design.Wings).ToList();
            var textures = new Dictionary<string, Texture2D?>(StringComparer.Ordinal);
            int drawn = 0, missing = 0, empty = 0, tris = 0;
            string shader = "";
            foreach (var d in design.Decals)
            {
                if (d == null) continue;
                if (_decalImages == null || !_decalImages.TryGetValue(d.Image, out var bytes)) { missing++; continue; }
                if (!textures.TryGetValue(d.Image, out var tex))
                {
                    tex = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = "OpenPlane decal " + d.Image };
                    if (ImageConversion.LoadImage(tex, bytes, false)) { tex.wrapMode = TextureWrapMode.Clamp; tex.anisoLevel = 4; }
                    else { Object.Destroy(tex); tex = null; }
                    textures[d.Image] = tex;
                }
                if (tex == null) { missing++; continue; }
                var dm = Decals.Project(d, skinTris);
                if (dm.TriangleCount == 0) { empty++; continue; }
                int n = dm.Vertices.Length / 3;
                var v = new Vector3[n]; var uv = new Vector2[n];
                for (int i = 0; i < n; i++) { v[i] = new Vector3(dm.Vertices[i * 3], dm.Vertices[i * 3 + 1], dm.Vertices[i * 3 + 2]); uv[i] = new Vector2(dm.Uvs[i * 2], dm.Uvs[i * 2 + 1]); }
                var mesh = new Mesh { name = $"{design.Name} decal {d.Name} (OpenPlane)" };
                if (n > 65000) mesh.indexFormat = IndexFormat.UInt32;
                mesh.vertices = v; mesh.uv = uv; mesh.triangles = dm.Triangles;
                mesh.RecalculateNormals(); mesh.RecalculateBounds();
                var go = new GameObject("OpenPlane Decal " + d.Name);
                go.transform.SetParent(visual, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = DecalMaterial(tex, (float)d.Opacity, skin, out shader);
                mr.shadowCastingMode = ShadowCastingMode.Off;
                drawn++; tris += dm.TriangleCount;
            }
            notes.Add($"decals: {drawn} drawn ({tris} triangles, shader {shader})" + (missing > 0 ? $", {missing} without a readable picture" : "") + (empty > 0 ? $", {empty} off the skin" : ""));
            if (drawn > 0) Change($"Its {drawn} decal{(drawn == 1 ? "" : "s")} {(drawn == 1 ? "is" : "are")} drawn on its skin.");
        }

        /// <summary>A material showing a decal picture: Standard in cutout mode (fade below full opacity), else the first legacy
        /// see-through shader the game has, else the skin's own shader with the picture as its texture.</summary>
        private static Material DecalMaterial(Texture2D tex, float opacity, Material skin, out string shaderName)
        {
            Material m;
            // The game renders with URP (its own solid parts are URP Lit with alpha clipping, as the self-test's shader probe shows).
            var urp = Shader.Find("Universal Render Pipeline/Lit");
            if (urp != null)
            {
                m = new Material(urp) { name = "OpenPlane decal", mainTexture = tex };
                bool fade = opacity < 0.99f;
                m.SetTexture("_BaseMap", tex);
                m.SetColor("_BaseColor", new Color(1, 1, 1, Mathf.Clamp01(opacity)));
                m.SetFloat("_Surface", fade ? 1 : 0);
                m.SetFloat("_Blend", 0);
                m.SetFloat("_AlphaClip", fade ? 0 : 1);
                m.SetFloat("_Smoothness", 0.35f);
                m.SetInt("_SrcBlend", (int)(fade ? BlendMode.SrcAlpha : BlendMode.One));
                m.SetInt("_DstBlend", (int)(fade ? BlendMode.OneMinusSrcAlpha : BlendMode.Zero));
                m.SetInt("_ZWrite", fade ? 0 : 1);
                m.SetFloat("_Cutoff", 0.5f);
                if (fade) { m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); m.DisableKeyword("_ALPHATEST_ON"); m.renderQueue = 3000; }
                else { m.EnableKeyword("_ALPHATEST_ON"); m.DisableKeyword("_SURFACE_TYPE_TRANSPARENT"); m.renderQueue = 2450; }
                shaderName = "URP Lit" + (fade ? " fade" : " cutout");
                return m;
            }
            var standard = Shader.Find("Standard");
            if (standard != null)
            {
                m = new Material(standard) { name = "OpenPlane decal", mainTexture = tex };
                bool fade = opacity < 0.99f;
                m.SetFloat("_Mode", fade ? 2 : 1);
                m.SetInt("_SrcBlend", (int)(fade ? BlendMode.SrcAlpha : BlendMode.One));
                m.SetInt("_DstBlend", (int)(fade ? BlendMode.OneMinusSrcAlpha : BlendMode.Zero));
                m.SetInt("_ZWrite", fade ? 0 : 1);
                if (fade) { m.EnableKeyword("_ALPHABLEND_ON"); m.DisableKeyword("_ALPHATEST_ON"); m.renderQueue = 3000; }
                else { m.EnableKeyword("_ALPHATEST_ON"); m.DisableKeyword("_ALPHABLEND_ON"); m.renderQueue = 2450; }
                m.SetFloat("_Cutoff", 0.5f);
                m.SetFloat("_Glossiness", 0.35f);
                m.color = new Color(1, 1, 1, Mathf.Clamp01(opacity));
                shaderName = "Standard" + (fade ? " fade" : " cutout");
                return m;
            }
            foreach (var name in new[] { "Legacy Shaders/Transparent/Cutout/Diffuse", "Unlit/Transparent Cutout", "Legacy Shaders/Transparent/Diffuse", "Sprites/Default" })
            {
                var sh = Shader.Find(name);
                if (sh == null) continue;
                m = new Material(sh) { name = "OpenPlane decal", mainTexture = tex, color = new Color(1, 1, 1, Mathf.Clamp01(opacity)) };
                shaderName = name;
                return m;
            }
            m = new Material(skin) { name = "OpenPlane decal", mainTexture = tex };
            m.EnableKeyword("_ALPHATEST_ON");
            m.renderQueue = 2450;
            shaderName = "skin " + (skin.shader != null ? skin.shader.name : "?");
            return m;
        }

        // ------------------------------------------------------------------ weapons

        /// <summary>Weapon mass each OpenPlane plane may carry (kg); loadouts are trimmed to it when the plane spawns.</summary>
        internal static readonly Dictionary<AircraftDefinition, float> WeaponCapacity = new Dictionary<AircraftDefinition, float>();

        private static float MountMass(WeaponMount? m) => m == null ? 0f : Mathf.Max(m.mass, m.emptyMass);

        /// <summary>A station set of built-in guns (its options are ammunition, not stores).</summary>
        /// <summary>
        /// Where the carrier tail hook goes on the design (<see cref="HookPlace"/>), and how much bigger than the stock hook it has to be
        /// to reach the deck with the plane pitched up 10 degrees about its main wheels. Null when the tail is too high for it.
        /// </summary>
        private static (Vector3 at, float size, bool own)? TailHookSpot(GameObject prefab, AircraftDesign design, FlightReport flight, List<MeshData> meshes,
                                             Func<double[], Vector3> toRoot, HardpointSet set)
        {
            var root = prefab.transform;
            float tan = Mathf.Tan(10f * Mathf.Deg2Rad);
            // The stock plane: its ground under the legs at rest, its main legs (behind the balance point), its hook.
            var legs = prefab.GetComponentsInChildren<LandingGear>(true).Where(g => g != null).ToList();
            var hook = set.hardpoints.FirstOrDefault(h => h?.transform != null);
            if (legs.Count < 2 || hook == null || design.Gear.Count < 2) return null;
            Vector3 Foot(LandingGear g) => root.InverseTransformPoint((g.castPoint != null ? g.castPoint : g.bumpStop != null ? g.bumpStop.transform : g.transform).position);
            var feet = legs.Select(g => (foot: Foot(g), travel: Mathf.Max(0.05f, g.suspensionTravel))).ToList();
            float stockGround = feet.Min(f => f.foot.y - 0.8f * f.travel);
            float stockFront = feet.Max(f => f.foot.z);
            var stockMains = feet.Where(f => f.foot.z < stockFront - 1f).ToList();
            if (stockMains.Count == 0) return null;
            float stockMainZ = stockMains.Average(f => f.foot.z);
            var h0 = root.InverseTransformPoint(hook.transform.position);
            float stockClear = (h0.y - stockGround) - (stockMainZ - h0.z) * tan;

            var contacts = design.Gear.Where(g => g?.Position != null).Select(g =>
            {
                var p = toRoot(g.Position);
                return new Vector3(p.x, p.y - (float)Math.Max(0, g.StrutLength) - (float)Math.Max(0.05, g.WheelRadius), p.z);
            }).ToList();
            float cgZ = toRoot(flight.CenterOfMass).z;
            var mains = contacts.Where(c => c.z < cgZ).ToList();
            if (mains.Count == 0) return null;
            float ground = contacts.Min(c => c.y), mainZ = mains.Average(c => c.z);

            // (Heights and places in the design's own axes: the drawing sits on the plane without a turn.)
            var off = toRoot(new double[3]);
            double length = 1.8;
            var working = set.weaponOptions?.Where(m => m != null && m.prefab != null).Select(m => m.prefab.GetComponentInChildren<TailHook>(true)).FirstOrDefault(t => t != null);
            if (working != null && working.hookEnd != null && PlaneSystems.Get(working, "hinge") is Transform hinge && hinge != null) length = Mathf.Clamp(Vector3.Distance(hinge.position, working.hookEnd.position), 0.5f, 4f);
            var spot = HookPlace.Find(design, meshes, ground - off.y, mainZ - off.z, stockClear, length);
            if (spot == null) return null;
            return (new Vector3(0, (float)spot.Position[1] + off.y, (float)spot.Position[2] + off.z), (float)spot.Size, spot.Own);
        }

        private static bool IsGunSet(HardpointSet s)
            => IsOwnTurret(s) || s.hardpoints != null && s.hardpoints.Any(h => h != null && ((h.BuiltInWeapons?.Length ?? 0) > 0 || (h.BuiltInTurrets?.Length ?? 0) > 0));

        private static float SetMass(HardpointSet s, WeaponMount? m) => MountMass(m) * Mathf.Max(1, s.hardpoints?.Count ?? 1);

        /// <summary>The weapon on a loadout mount, or null for an empty or cargo mount (game 0.35 loadouts).</summary>
        internal static WeaponMount? WeaponOf(Loadout.Mount mount) => mount.MountType == MountType.Weapon ? mount.WeaponMount : null;

        /// <summary>
        /// Takes off weapons a station no longer offers, then the heaviest stores until the load fits what the plane can carry.
        /// Used on the AI's preset loadouts when the plane is built, and on every loadout (player, mission, AI) when it spawns;
        /// with <paramref name="weightOnly"/> (the host's weapon check) only the weight is trimmed. The sets in <paramref name="keep"/>
        /// (the plane's own weapons) go last. Returns how many were left off.
        /// </summary>
        internal static int TrimLoadout(Loadout? loadout, HardpointSet[] sets, float capacityKg, bool weightOnly = false, ICollection<int>? keep = null)
        {
            // Since game 0.35 a loadout is a list of mounts (weapon, cargo or empty). Cargo is the game's own cargo system
            // (vehicles in a bay or pod): never swapped or counted here, but it goes when the plane has no hold for it any more, or it
            // weighs more than the hold takes (a light helicopter flew with the stock one's armoured truck on board).
            var mounts = loadout?.mounts;
            if (mounts == null || sets == null) return 0;
            int removed = 0;
            for (int i = 0; !weightOnly && i < mounts.Count && i < sets.Length; i++)
            {
                if (mounts[i].MountType == MountType.Cargo && sets[i] != null && (!TakesCargo(sets[i]) || (sets[i].massLimit > 0 && CargoKg(mounts[i]) > sets[i].massLimit + 0.5f)))
                {
                    mounts[i] = Loadout.Mount.Empty; removed++;
                    continue;
                }
                if (mounts[i].MountType != MountType.Weapon || sets[i] == null) continue;
                var m = mounts[i].WeaponMount;
                // A station gun swapped for the design's calibre: the loadout gets the new gun.
                if (m != null && StationGunSwaps.TryGetValue(sets[i], out var sw) && sw.TryGetValue(m, out var nm)) { mounts[i] = Loadout.Mount.FromWeaponMountSafe(nm); m = nm; }
                if (m != null && sets[i].weaponOptions != null && !sets[i].weaponOptions.Contains(m)) { mounts[i] = Loadout.Mount.Empty; removed++; }
            }
            while (true)
            {
                float total = 0, heaviestMass = 0; int heaviest = -1; bool heaviestKept = false;
                for (int i = 0; i < mounts.Count && i < sets.Length; i++)
                {
                    var m = WeaponOf(mounts[i]);
                    if (m == null || sets[i] == null || IsGunSet(sets[i])) continue;
                    float mass = SetMass(sets[i], m);
                    total += mass;
                    bool kept = keep != null && keep.Contains(i);
                    if (heaviest < 0 ? mass > 0 : kept != heaviestKept ? !kept && mass > 0 : mass > heaviestMass) { heaviestMass = mass; heaviest = i; heaviestKept = kept; }
                }
                if (total <= capacityKg + 0.5f || heaviest < 0) break;
                mounts[heaviest] = Loadout.Mount.Empty;
                removed++;
            }
            return removed;
        }

        private static bool TakesCargo(HardpointSet s) => s.weaponOptions != null && s.weaponOptions.Any(m => m != null && m.Cargo);

        private static float CargoKg(Loadout.Mount m)
            => m.CargoLoad?.CarriedUnits == null || Encyclopedia.Lookup == null ? 0f : m.CargoLoad.CarriedUnits.Sum(k => k != null && Encyclopedia.Lookup.TryGetValue(k, out var u) && u != null ? u.mass : 0f);

        /// <summary>What the game says about a weapon choice, for the design's weapon rules.</summary>
        internal static MountFacts MountFactsOf(WeaponMount m)
        {
            var info = m.info;
            var seeker = info?.weaponPrefab != null ? info.weaponPrefab.GetComponentInChildren<MissileSeeker>(true) : null;
            return new MountFacts
            {
                Name = $"{m.mountName} {info?.weaponName} {info?.shortName}",
                Missile = info != null && info.missile, Bomb = info != null && (info.bomb || info.glideBomb), Gun = info != null && info.gun,
                Nuclear = info != null && info.nuclear, Seeker = seeker != null ? seeker.GetType().Name : null,
                AntiAir = info != null ? info.effectiveness.antiAir : 0, AntiSurface = info != null ? info.effectiveness.antiSurface : 0,
                Special = m.tailHook || m.radar || m.countermeasure || m.slingloadHook || m.Cargo || m.Troops
                          || (info != null && (info.cargo || info.troops || info.jammer || info.sling)),
            };
        }

        /// <summary>Station guns swapped for a design's calibre: per station set, old mount -> new mount.</summary>
        internal static readonly Dictionary<HardpointSet, Dictionary<WeaponMount, WeaponMount>> StationGunSwaps = new Dictionary<HardpointSet, Dictionary<WeaponMount, WeaponMount>>();

        private static double MountCalibre(WeaponMount m)
        {
            var i = m.info;
            double mm = GunCalibre.Parse(i?.weaponName);
            if (mm <= 0) mm = GunCalibre.Parse(i?.shortName);
            if (mm <= 0) mm = GunCalibre.Parse(m.mountName);
            return mm > 0 ? mm : GunCalibre.FromRoundMass(i?.massPerRound ?? 0);
        }

        /// <summary>The game's aircraft gun mount nearest the calibre (null: keep the one it has).</summary>
        private static WeaponMount? NearestGunMount(WeaponMount cur, double wantedMm)
        {
            if (cur?.info == null || !cur.info.gun) return null;
            var all = (Encyclopedia.i?.weaponMounts ?? new List<WeaponMount>())
                .Where(m => m != null && m.info != null && m.info.gun && !m.info.missile && !m.turret && !m.disabled && MountCalibre(m) > 0).ToList();
            int pick = GunCalibre.Pick(wantedMm, all.Select(MountCalibre).ToList(), MountCalibre(cur));
            return pick >= 0 ? all[pick] : null;
        }

        private static List<(Gun gun, double mm)>? _stockGuns;

        /// <summary>Every gun on the game's aircraft, once each, with its calibre (from its name, else from the weight of a round).</summary>
        private static List<(Gun gun, double mm)> StockGuns()
        {
            if (_stockGuns != null) return _stockGuns;
            var list = new List<(Gun, double)>();
            var seen = new HashSet<WeaponInfo>();
            foreach (var a in Encyclopedia.i?.aircraft ?? new List<AircraftDefinition>())
            {
                if (a?.unitPrefab == null || Registry.IsOurs(a)) continue;
                foreach (var g in a.unitPrefab.GetComponentsInChildren<Gun>(true))
                    if (g?.info != null && seen.Add(g.info) && CalibreOf(g) > 0) list.Add((g, CalibreOf(g)));
            }
            return _stockGuns = list;
        }

        private static double CalibreOf(Gun g)
        {
            var i = g.info;
            if (i == null) return 0;
            double mm = GunCalibre.Parse(i.weaponName);
            if (mm <= 0) mm = GunCalibre.Parse(i.shortName);
            return mm > 0 ? mm : GunCalibre.FromRoundMass(i.massPerRound);
        }

        /// <summary>Turns a gun into the game's gun nearest the wanted calibre (its rounds, tracers, sounds, impacts and the same weight
        /// of ammunition). Returns "stock -> new" for the notes, or null when the gun stays as it is.</summary>
        private static string? SwapCalibre(Gun to, double wantedMm)
        {
            var stock = StockGuns();
            int pick = GunCalibre.Pick(wantedMm, stock.Select(s => s.mm).ToList(), CalibreOf(to));
            if (pick < 0) return null;
            var from = stock[pick].gun;
            if (from == null || from.info == to.info) return null;
            string before = to.info?.weaponName ?? "?";
            float oldKg = to.info?.massPerRound ?? 0, newKg = from.info.massPerRound;
            to.info = from.info;
            to.muzzleVelocity = from.muzzleVelocity;
            to.fireRate = from.fireRate;
            to.tracerColor = from.tracerColor; to.tracerSize = from.tracerSize; to.tracerRatio = from.tracerRatio;
            to.bulletSpread = from.bulletSpread; to.bulletSelfDestruct = from.bulletSelfDestruct; to.proximityTimer = from.proximityTimer;
            to.guidedProjectile = from.guidedProjectile;
            to.fireSounds = from.fireSounds; to.fireStart = from.fireStart; to.fireSustained = from.fireSustained; to.fireEnd = from.fireEnd;
            to.impactEffectGround = from.impactEffectGround; to.impactEffectArmor = from.impactEffectArmor; to.impactEffectWater = from.impactEffectWater;
            to.selfDestructEffect = from.selfDestructEffect; to.recoilImpulse = from.recoilImpulse;
            if (to.ammo > 0) to.ammo = GunCalibre.Ammo(to.ammo, oldKg, newKg);
            if (to.magazineCapacity > 0) to.magazineCapacity = GunCalibre.Ammo(to.magazineCapacity, oldKg, newKg);
            return $"{before} -> {from.info.weaponName}";
        }

        /// <summary>Hides a gun's barrel from the cockpit (it still shows from outside and still fires): every renderer of a gun that
        /// isn't part of the body, else its recoiling and spinning pieces, goes on the game's list of outside-only pieces, which the
        /// cockpit view hides.</summary>
        private static bool HideBarrel(Weapon w)
        {
            var aircraft = w.GetComponentInParent<Aircraft>(true);
            var roots = new List<Transform>();
            if (w.GetComponent<UnitPart>() == null && w.GetComponentInChildren<UnitPart>(true) == null) roots.Add(w.transform);
            else if (w is Gun g) { if (g.recoilTransform != null) roots.Add(g.recoilTransform); if (g.spinTransform != null) roots.Add(g.spinTransform); }
            int n = 0;
            foreach (var t in roots)
                foreach (var r in t.GetComponentsInChildren<Renderer>(true))
                {
                    if (r == null || r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
                    if (aircraft != null)
                    {
                        var list = (aircraft.exteriorRenderers ?? new Renderer[0]).ToList();
                        if (!list.Contains(r)) { list.Add(r); aircraft.exteriorRenderers = list.ToArray(); }
                    }
                    else { r.enabled = false; r.forceRenderingOff = true; }   // no cockpit view to hide it from: hidden
                    n++;
                }
            return n > 0;
        }

        /// <summary>The drawn doors of the bay a design's inside station is in open with this stock station's own bay doors.</summary>
        private static void LinkBay(int station, Hardpoint hp)
        {
            int b = DesignVisuals.LastBays.FindIndex(x => x.Stations.Contains(station));
            if (b < 0 || !_bayPivots.TryGetValue(b, out var p)) return;
            var follow = p.left.GetComponentInParent<BayDoorFollower>(true);
            if (follow == null) { follow = p.left.parent.gameObject.AddComponent<BayDoorFollower>(); }
            follow.Add(p.left, p.right, hp.bayDoors);
        }
        private static readonly Dictionary<int, (Transform left, Transform right)> _bayPivots = new Dictionary<int, (Transform, Transform)>();

        private static IEnumerable<Renderer> PylonRenderers(Hardpoint hp)
        {
            if (hp.Pylon != null) yield return hp.Pylon;
            if (hp.Plug != null) yield return hp.Plug;
            var options = HarmonyLib.Traverse.Create(hp).Field("pylonOptions").GetValue() as Array;
            if (options == null) yield break;
            foreach (var o in options)
            {
                var r = o == null ? null : HarmonyLib.Traverse.Create(o).Field("renderer").GetValue<Renderer>();
                if (r != null) yield return r;
            }
        }

        /// <summary>
        /// Puts the stock plane's weapons where the design carries them, and only as much as it can carry:
        /// - each external station set moves onto free design hardpoints on the same side (centreline stations onto centreline
        ///   hardpoints); a set that doesn't find one for every station is closed (offers nothing, its pylons hidden), so
        ///   no store hangs in the air beside a smaller plane, and a design without hardpoints carries no external stores;
        /// - internal bays stay open only if the design has an internal hardpoint;
        /// - built-in guns move to the design's guns;
        /// - stores heavier than the plane's size allows are no longer offered, and the total load is limited to the stock
        ///   plane's heaviest preset scaled with the weight (stock stores on a much lighter plane made it nose-heavy, sag on
        ///   its gear and scrape the ground).
        /// </summary>
        private static void FitWeapons(AircraftDefinition def, AircraftDefinition donor, GameObject prefab, AircraftDesign design, FlightReport flight,
                                       List<MeshData> meshes, Func<double[], Vector3> toRoot, HashSet<AeroPart>? dead, List<string> notes)
        {
            var root = prefab.transform;
            var wm = prefab.GetComponentInChildren<WeaponManager>(true);
            if (wm?.hardpointSets == null || wm.hardpointSets.Length == 0) return;
            var sets = wm.hardpointSets;
            float ratio = donor.mass > 0 && Positive(flight.EmptyMassKg) ? Mathf.Clamp((float)(flight.EmptyMassKg / donor.mass), 0.1f, 10f) : 1f;

            // What the stock plane carries at most, before anything changes.
            var stockParams = donor.aircraftParameters;
            float stockMax = 0;
            if (stockParams?.StandardLoadouts != null)
                foreach (var sl in stockParams.StandardLoadouts)
                {
                    var slMounts = sl?.loadout?.mounts;
                    if (slMounts == null) continue;
                    float t = 0;
                    for (int i = 0; i < slMounts.Count && i < sets.Length; i++)
                        if (sets[i] != null && !IsGunSet(sets[i])) t += SetMass(sets[i], WeaponOf(slMounts[i]));
                    stockMax = Mathf.Max(stockMax, t);
                }
            if (!(stockMax > 0))
                foreach (var set in sets)
                    if (set?.weaponOptions != null && !IsGunSet(set))
                        stockMax += set.weaponOptions.Select(m => SetMass(set, m)).DefaultIfEmpty(0).Max();

            var externalDefs = design.Hardpoints.Where(h => !h.Internal).ToList();
            var external = externalDefs.Select(h => toRoot(h.Position)).ToList();
            // What each station set may carry, from the design's hardpoints it lands on (set index -> kinds; no entry = no rule).
            var allowsBySet = new Dictionary<int, List<string>?>();
            // A pylon made to fit for each of them, in place of the stock plane's (made for its own wing).
            var fitted = new List<MeshData?>();
            try { fitted = OpenPlane.Core.Skin.Pylon.For(design, meshes); }
            catch (Exception e) { Plugin.Log.LogWarning("pylons not fitted: " + e.Message); }
            Material? pylonPaint = null;
            int pylons = 0;
            void GivePylon(Hardpoint hp, HardpointDef station)
            {
                int at = design.Hardpoints.IndexOf(station);
                if (at < 0 || at >= fitted.Count) return;
                foreach (var r in PylonRenderers(hp))
                {
                    if (r is SkinnedMeshRenderer smr) smr.sharedMesh = Empty;
                    else if (r.GetComponent<MeshFilter>() is MeshFilter mf) mf.sharedMesh = Empty;
                    r.enabled = false;
                }
                hp.Pylon = null; hp.Plug = null;
                hp.pylonOptions = new Hardpoint.HardpointPylon[0];
                var shape = fitted[at];
                if (shape == null) return;
                if (pylonPaint == null)
                {
                    var c = design.Paint?.BaseColor ?? new[] { 0.6, 0.6, 0.6 };
                    pylonPaint = new DesignVisuals.MaterialFactory(prefab, null).Solid(new Color((float)c[0] * 0.9f, (float)c[1] * 0.9f, (float)c[2] * 0.9f), 0.1f, 0.4f);
                }
                var from = toRoot(station.Position);
                var mesh = new Mesh { name = "OpenPlane pylon" };
                mesh.vertices = Enumerable.Range(0, shape.Vertices.Length / 3)
                    .Select(v => toRoot(new double[] { shape.Vertices[v * 3], shape.Vertices[v * 3 + 1], shape.Vertices[v * 3 + 2] }) - from).ToArray();
                mesh.triangles = shape.Triangles;
                mesh.RecalculateNormals(); mesh.RecalculateBounds();
                var go = new GameObject("OpenPlane pylon") { layer = hp.transform.gameObject.layer };
                go.transform.SetPositionAndRotation(root.TransformPoint(from), root.rotation);
                go.transform.SetParent(hp.transform, true);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var shown = go.AddComponent<MeshRenderer>();
                shown.sharedMaterial = pylonPaint;
                shown.enabled = false;
                // Shown with any store and hidden without one, like the stock plane's.
                hp.pylonOptions = new[] { new Hardpoint.HardpointPylon { cargo = false, mount = null, renderer = shown } };
                pylons++;
            }
            // The plane's own weapons hung on each station set in the builder.
            var carries = new Dictionary<int, HashSet<string>>();
            void Hang(int set, IEnumerable<HardpointDef> from) { var ids = from.Select(h => h.Carries).Where(c => c != null).Select(c => c!).ToList(); if (ids.Count > 0) carries[set] = new HashSet<string>(ids); }
            var noRules = new HashSet<int>();
            var insideIndex = Enumerable.Range(0, design.Hardpoints.Count).Where(i => design.Hardpoints[i].Internal).ToList();
            var inside = insideIndex.Select(i => toRoot(design.Hardpoints[i].Position)).ToList();
            var insideTaken = new bool[inside.Count];
            bool anyInternal = inside.Count > 0;
            var taken = new bool[external.Count];
            var parts = prefab.GetComponentsInChildren<UnitPart>(true).Where(p => p != null && p.mass > 0).ToList();
            int movedStations = 0, offered = 0, closed = 0, heavyDropped = 0;
            var setLog = new List<string>();

            void Close(HardpointSet set)
            {
                set.weaponOptions = new List<WeaponMount> { null! };
                foreach (var hp in set.hardpoints)
                {
                    if (hp == null) continue;
                    foreach (var r in PylonRenderers(hp))
                    {
                        if (r is SkinnedMeshRenderer smr) smr.sharedMesh = Empty;
                        else if (r.GetComponent<MeshFilter>() is MeshFilter mf) mf.sharedMesh = Empty;
                        r.enabled = false;
                    }
                }
                closed++;
            }

            // Inner station sets first, so they take the inner hardpoints.
            var order = Enumerable.Range(0, sets.Length).Where(i => sets[i]?.hardpoints != null && sets[i].hardpoints.Count > 0)
                .OrderBy(i => sets[i].hardpoints.Where(h => h?.transform != null).Select(h => Mathf.Abs(root.InverseTransformPoint(h.transform.position).x)).DefaultIfEmpty(0).Average())
                .ToList();
            var fixedGuns = design.Guns.Where(g => !Turrets.Is(g)).ToList();
            var gunTargets = fixedGuns.Select(g => toRoot(g.Position)).ToList();
            int gunStationsMoved = 0;
            var gunCalibresStation = new List<string>();
            foreach (int i in order)
            {
                var set = sets[i];
                if (IsGunSet(set)) continue;
                // A station in the body that only takes guns is the plane's cannon (the KR-67's is a loadout choice, "27mm
                // Autocannon"): it goes to the design's gun, not to a wing pylon (it took the Lanner's right inner pylon and
                // left its pylons paired wrongly), and is closed on a design without guns.
                var opts = set.weaponOptions?.Where(m => m != null).ToList() ?? new List<WeaponMount>();
                // The carrier tail hook (the KR-67's is a station of its own): under the design's own tail, or closed when the
                // design's tail sits too high for the stock hook to reach the deck (then the plane no longer lands on carriers).
                if (opts.Count > 0 && opts.All(m => m.tailHook))
                {
                    var spot = TailHookSpot(prefab, design, flight, meshes, toRoot, set);
                    if (spot == null) { setLog.Add($"#{i} tail hook closed (the design's tail is too high or too short for it)"); Close(set); continue; }
                    foreach (var hp in set.hardpoints)
                    {
                        if (hp?.transform == null) continue;
                        var target = root.TransformPoint(spot.Value.at);
                        var delta = target - hp.transform.position;
                        foreach (var r in PylonRenderers(hp))
                            if (!r.transform.IsChildOf(hp.transform)) r.transform.position += delta;
                        hp.transform.position = target;
                        hp.transform.localScale *= spot.Value.size;
                        // Held by a body part that stays heavy: arresting the plane pulls hard on it.
                        var near = parts.Where(p => !(p is AeroPart a && dead != null && dead.Contains(a)))
                                        .OrderBy(p => (PartCentre(root, p) - spot.Value.at).sqrMagnitude).FirstOrDefault();
                        if (near != null && near != hp.part) { hp.part = near; hp.transform.SetParent(near.transform, true); }
                    }
                    offered++;
                    noRules.Add(i);
                    setLog.Add($"#{i} tail hook -> ({spot.Value.at.y:0.00},{spot.Value.at.z:0.0}){(spot.Value.own ? " where the design draws it" : "")}{(spot.Value.size > 1.01f ? $", {spot.Value.size:0.00} times as big" : "")}");
                    continue;
                }
                bool bodyGun = opts.Count > 0 && opts.All(m => m.info != null && m.info.gun)
                               && set.hardpoints.Where(h => h?.transform != null).All(h => Mathf.Abs(root.InverseTransformPoint(h.transform.position).x) < 1.5f);
                if (bodyGun)
                {
                    if (gunTargets.Count == 0) { setLog.Add($"#{i} gun station closed (the design has no gun)"); Close(set); continue; }
                    foreach (var hp in set.hardpoints)
                    {
                        if (hp?.transform == null) continue;
                        var cur = root.InverseTransformPoint(hp.transform.position);
                        var best = gunTargets.OrderBy(g => (Mathf.Abs(g.x) < 0.35f || Mathf.Abs(cur.x) < 0.35f || Mathf.Sign(g.x) == Mathf.Sign(cur.x) ? 0 : 1000) + (g - cur).sqrMagnitude).First();
                        var target = root.TransformPoint(best);
                        var delta = target - hp.transform.position;
                        foreach (var r in PylonRenderers(hp))
                            if (!r.transform.IsChildOf(hp.transform)) r.transform.position += delta;
                        hp.transform.position = target;
                        gunStationsMoved++;
                    }
                    offered++;
                    noRules.Add(i);
                    setLog.Add($"#{i} gun station -> the design's gun");
                    // The design's calibre: the station offers the game's gun nearest it instead (loadouts follow, TrimLoadout).
                    var cal = fixedGuns.Select(g => g.CaliberMm).FirstOrDefault(c => c > 0);
                    if (cal > 0)
                    {
                        var swaps = new Dictionary<WeaponMount, WeaponMount>();
                        foreach (var cur in opts) { var pick = NearestGunMount(cur, cal); if (pick != null && pick != cur) swaps[cur] = pick; }
                        if (swaps.Count > 0)
                        {
                            set.weaponOptions = set.weaponOptions.Select(m => m != null && swaps.TryGetValue(m, out var n) ? n : m).ToList();
                            StationGunSwaps[set] = swaps;
                            gunCalibresStation.AddRange(swaps.Select(kv => $"{kv.Key.mountName} -> {kv.Value.mountName}"));
                        }
                    }
                    continue;
                }
                if (set.hardpoints.Any(h => h?.bayDoors != null && h.bayDoors.Length > 0))
                {
                    // An inside station set goes to the design's inside stations nearest it. When there are fewer than it has, its
                    // stores share them side by side; when none is free the set is closed.
                    var slots = Enumerable.Range(0, inside.Count).Where(k => !insideTaken[k]).ToList();
                    if (slots.Count == 0) { setLog.Add($"#{i} bay x{set.hardpoints.Count} closed ({(anyInternal ? "no free inside station" : "the design has no inside station")})"); Close(set); continue; }
                    var goes = new List<(Hardpoint hp, int slot)>();
                    foreach (var hp in set.hardpoints.Where(h => h?.transform != null))
                    {
                        var cur = root.InverseTransformPoint(hp.transform.position);
                        var free = slots.Where(k => goes.All(g => g.slot != k)).ToList();
                        int best = (free.Count > 0 ? free : slots)
                            .OrderBy(k => (Mathf.Abs(inside[k].x) < 0.35f || Mathf.Abs(cur.x) < 0.35f || Mathf.Sign(inside[k].x) == Mathf.Sign(cur.x) ? 0 : 100) + (inside[k] - cur).sqrMagnitude).First();
                        goes.Add((hp, best));
                    }
                    foreach (var group in goes.GroupBy(g => g.slot))
                    {
                        insideTaken[group.Key] = true;
                        var row = group.OrderBy(g => root.InverseTransformPoint(g.hp.transform.position).x).ToList();
                        for (int n = 0; n < row.Count; n++)
                        {
                            var hp = row[n].hp;
                            var spot = inside[group.Key] + new Vector3((n - (row.Count - 1) / 2f) * 0.45f, 0, 0);
                            var delta = root.TransformPoint(spot) - hp.transform.position;
                            foreach (var r in PylonRenderers(hp))
                                if (!r.transform.IsChildOf(hp.transform)) r.transform.position += delta;
                            hp.transform.position += delta;
                            var near = parts.Where(q => !(q is AeroPart a && dead != null && dead.Contains(a))).OrderBy(q => (PartCentre(root, q) - spot).sqrMagnitude).FirstOrDefault();
                            if (near != null && near != hp.part) { hp.part = near; hp.transform.SetParent(near.transform, true); }
                            movedStations++;
                            LinkBay(insideIndex[group.Key], hp);
                        }
                    }
                    offered++;
                    allowsBySet[i] = WeaponKinds.Any(goes.Select(g => g.slot).Distinct().Select(k => (IList<string>?)design.Hardpoints[insideIndex[k]].Allows));
                    Hang(i, goes.Select(g => design.Hardpoints[insideIndex[g.slot]]));
                    setLog.Add($"#{i} bay x{set.hardpoints.Count} -> " + string.Join(" ", goes.Select(g => $"({inside[g.slot].x:0.0},{inside[g.slot].z:0.0})")));
                    continue;
                }
                var picks = new List<int>();
                foreach (var hp in set.hardpoints)
                {
                    int best = -1;
                    if (hp?.transform != null)
                    {
                        var cur = root.InverseTransformPoint(hp.transform.position);
                        bool centre = Mathf.Abs(cur.x) < 0.35f;
                        float bestD = float.MaxValue;
                        for (int k = 0; k < external.Count; k++)
                        {
                            if (taken[k] || picks.Contains(k)) continue;
                            var t = external[k];
                            bool tCentre = Mathf.Abs(t.x) < 0.35f;
                            if (centre != tCentre || (!centre && Mathf.Sign(t.x) != Mathf.Sign(cur.x))) continue;
                            // A hardpoint with a weapon of its own hung on it comes first: with more hardpoints than the stock plane has
                            // stations, the ones left over carry nothing.
                            float d = (t - cur).sqrMagnitude - (externalDefs[k].Carries != null ? 1e6f : 0f);
                            if (d < bestD) { bestD = d; best = k; }
                        }
                    }
                    picks.Add(best);
                }
                string Where(HardpointSet s2) => string.Join(" ", s2.hardpoints.Where(h => h?.transform != null).Select(h => { var q = root.InverseTransformPoint(h.transform.position); return $"({q.x:0.0},{q.z:0.0})"; }));
                if (picks.Count == 0 || picks.Any(p => p < 0)) { setLog.Add($"#{i} x{set.hardpoints.Count} at {Where(set)} closed (no free design hardpoint on that side)"); Close(set); continue; }
                setLog.Add($"#{i} x{set.hardpoints.Count} at {Where(set)} -> " + string.Join(" ", picks.Select(k => $"({external[k].x:0.0},{external[k].z:0.0})")));
                allowsBySet[i] = WeaponKinds.Common(picks.Select(k => (IList<string>?)externalDefs[k].Allows));
                Hang(i, picks.Select(k => externalDefs[k]));
                for (int s = 0; s < set.hardpoints.Count; s++)
                {
                    var hp = set.hardpoints[s];
                    int k = picks[s];
                    taken[k] = true;
                    var target = root.TransformPoint(external[k]);
                    var delta = target - hp.transform.position;
                    foreach (var r in PylonRenderers(hp))
                        if (!r.transform.IsChildOf(hp.transform)) r.transform.position += delta;
                    hp.transform.position = target;
                    GivePylon(hp, externalDefs[k]);
                    // The store's weight hangs on the part nearest its new station, and moves with it.
                    var near = parts.OrderBy(p => (PartCentre(root, p) - external[k]).sqrMagnitude).FirstOrDefault();
                    if (near != null && near != hp.part)
                    {
                        hp.part = near;
                        hp.transform.SetParent(near.transform, true);
                    }
                    movedStations++;
                }
                offered++;
            }

            for (int k = 0; k < external.Count; k++)
                if (!taken[k] && externalDefs[k].Carries is string left)
                    Warn($"\"{design.Munitions.Find(m => m.Id == left)?.Name ?? left}\" has no station to hang from: the {_donorName} has fewer weapon stations than this plane has hardpoints. Hang it on another hardpoint, or remove one.");

            // The design's weapon rules: each station carries only the kinds its hardpoints allow, and none of the kinds the plane
            // never carries (a station left with nothing is closed). Tail hooks, gun stations, radars and cargo aren't touched.
            var never = design.Loadout?.Never;
            int ruleDropped = 0, ruleClosed = 0;
            var kindLog = new SortedSet<string>();
            for (int i = 0; i < sets.Length; i++)
            {
                var set = sets[i];
                if (set?.weaponOptions == null || IsGunSet(set) || noRules.Contains(i) || set.weaponOptions.All(m => m == null)) continue;
                allowsBySet.TryGetValue(i, out var allows);
                foreach (var m in set.weaponOptions) if (m != null) { var f = MountFactsOf(m); kindLog.Add($"{m.mountName}={(f.Special ? "special" : WeaponKinds.Classify(f))}"); }
                if ((allows == null || allows.Count == 0) && (never == null || never.Count == 0)) continue;
                var kept = set.weaponOptions.Where(m => m == null || WeaponKinds.Allowed(MountFactsOf(m), allows, never)).ToList();
                if (kept.Count == set.weaponOptions.Count) continue;
                ruleDropped += set.weaponOptions.Count - kept.Count;
                if (kept.All(m => m == null)) { Close(set); ruleClosed++; setLog.Add($"#{i} closed by the design's weapon rules"); }
                else set.weaponOptions = kept;
            }
            if (kindLog.Count > 0) notes.Add("weapon kinds: " + string.Join(", ", kindLog));
            if (ruleDropped > 0)
            {
                notes.Add($"weapon rules: {ruleDropped} choices taken off, {ruleClosed} station sets closed" + (never != null && never.Count > 0 ? $" (never: {string.Join(", ", never)})" : ""));
                Change(never != null && never.Count > 0
                    ? $"It never carries {string.Join(", ", never.Select(WeaponKinds.Label))}, and each station carries only the weapons you ticked for it."
                    : "Each station carries only the weapons you ticked for it in the builder.");
            }

            // The stock plane lets some stations be loaded only while others are empty, where their stores would touch. That holds
            // for the design only where they still sit that close.
            foreach (int i in order)
            {
                var rules = sets[i].precludingHardpointSets;
                if (rules == null || rules.Count == 0) continue;
                List<Vector3> At(int k) => k < sets.Length && sets[k]?.hardpoints != null && sets[k].weaponOptions != null && sets[k].weaponOptions.Any(m => m != null)
                    ? sets[k].hardpoints.Where(h => h?.transform != null).Select(h => root.InverseTransformPoint(h.transform.position)).ToList() : new List<Vector3>();
                var mine = At(i);
                int gone = rules.RemoveAll(k => !At(k).Any(b => mine.Any(a => Mathf.Abs(a.x - b.x) < 0.7f && Mathf.Abs(a.y - b.y) < 0.7f && Mathf.Abs(a.z - b.z) < 3.5f)));
                if (gone > 0) setLog.Add($"#{i} no longer ruled out by {gone} other set{(gone == 1 ? "" : "s")}");
            }

            // Built-in guns to the design's guns (only gun objects that aren't parts themselves).
            notes.Add("weapon stations: " + string.Join("; ", setLog) + $"; design hardpoints {string.Join(" ", external.Select(e => $"({e.x:0.0},{e.z:0.0})"))}");
            var gunPoints = gunTargets;
            int gunsMoved = 0, barrelsHidden = 0;
            var gunRates = new List<string>();
            var gunCalibres = new List<string>(gunCalibresStation);
            if (gunPoints.Count > 0)
                foreach (var set in sets)
                    if (set != null && IsGunSet(set))
                        foreach (var hp in set.hardpoints)
                            foreach (var w in hp?.BuiltInWeapons ?? new Weapon[0])
                            {
                                if (w == null) continue;
                                var cur = root.InverseTransformPoint(w.transform.position);
                                int bestIndex = Enumerable.Range(0, gunPoints.Count)
                                    .OrderBy(k => (Mathf.Abs(gunPoints[k].x) < 0.35f || Mathf.Abs(cur.x) < 0.35f || Mathf.Sign(gunPoints[k].x) == Mathf.Sign(cur.x) ? 0 : 1000) + (gunPoints[k] - cur).sqrMagnitude).First();
                                var best = gunPoints[bestIndex];
                                if (w.GetComponent<UnitPart>() == null && w.GetComponentInChildren<UnitPart>(true) == null)
                                {
                                    w.transform.position = root.TransformPoint(best);
                                    gunsMoved++;
                                }
                                else if (w is Gun gun && gun.muzzles != null && gun.muzzles.Length > 0)
                                {
                                    // A gun built into a part (the KR-67's sits in its cockpit section) can't move without the part:
                                    // its muzzles move instead, keeping their spacing, so the rounds leave from the design's gun.
                                    var centre = gun.muzzles.Where(m => m != null).Aggregate(Vector3.zero, (s, m) => s + m.position) / Mathf.Max(1, gun.muzzles.Count(m => m != null));
                                    var delta = root.TransformPoint(best) - centre;
                                    foreach (var m in gun.muzzles) if (m != null) m.position += delta;
                                    gunsMoved++;
                                }
                                var gd = fixedGuns[bestIndex];
                                // The design's calibre: the gun becomes the game's gun nearest it (its rounds, sound and ammunition weight).
                                if (w is Gun gc && gd.CaliberMm > 0) { var swap = SwapCalibre(gc, gd.CaliberMm); if (swap != null) gunCalibres.Add(swap); }
                                // Its barrel hidden (it still fires), so a nose gun doesn't show from the cockpit.
                                if (gd.HideBarrel && HideBarrel(w)) barrelsHidden++;
                                // The design's rate of fire (rounds a minute), within a quarter and four times the stock gun's.
                                if (w is Gun g2 && gd.RoundsPerMinute > 0)
                                {
                                    var fr = HarmonyLib.Traverse.Create(g2).Field("fireRate");
                                    float stockRate = fr.GetValue<float>();
                                    if (stockRate > 0)
                                    {
                                        float rate = Mathf.Clamp((float)gd.RoundsPerMinute, stockRate * 0.25f, stockRate * 4f);
                                        fr.SetValue(rate);
                                        gunRates.Add($"{stockRate:0}->{rate:0} rounds/min");
                                    }
                                }
                            }

            // Stores too heavy for the plane's size are no longer offered (a plane a third of the weight carries lighter ones).
            // Within 10 % of the stock plane's weight it carries everything the stock plane does.
            if (ratio < 0.9f)
            {
                float keep = Mathf.Sqrt(ratio);
                foreach (var set in sets)
                {
                    if (set?.weaponOptions == null || IsGunSet(set) || set.weaponOptions.Count <= 1) continue;
                    // The plane's cannon and its tail hook are stations with one choice, always their own heaviest: they stay
                    // (a plane under 90 % of its stock plane's weight lost both until 0.2.5).
                    bool Fixed(WeaponMount m) => m == null || m.tailHook || (m.info != null && m.info.gun);
                    if (set.weaponOptions.All(Fixed)) continue;
                    float heaviest = set.weaponOptions.Select(MountMass).DefaultIfEmpty(0).Max();
                    var kept = set.weaponOptions.Where(m => m == null || MountMass(m) <= heaviest * keep + 0.5f).ToList();
                    heavyDropped += set.weaponOptions.Count - kept.Count;
                    set.weaponOptions = kept;
                }
                // Its hold takes less too.
                foreach (var set in sets) if (set != null && set.massLimit > 0 && TakesCargo(set)) set.massLimit *= ratio;
            }

            // Without a targeting laser, weapons that ride one can't find their target, and the AI's attack with them fails.
            if (design.Sensors is { Own: true, TargetingPod: false })
                foreach (var set in sets)
                    if (set?.weaponOptions != null && set.weaponOptions.Any(m => m?.info != null && m.info.laserGuided))
                        set.weaponOptions = set.weaponOptions.Where(m => m?.info == null || !m.info.laserGuided).ToList();

            // The plane's own missiles and bombs, on the stations that take them.
            var loadedOwn = OfferOwnWeapons(MakeOwnWeapons(def, design, notes), sets, allowsBySet, carries, noRules, never, (float)flight.EmptyMassKg, notes);

            float capacity = stockMax * ratio;
            WeaponCapacity[def] = capacity;
            // Hardpoints a player can hang weapons on (open station sets, guns not counted), for the host's limit.
            if (Facts.TryGetValue(def, out var facts))
                facts.Hardpoints = sets.Where(s => s?.hardpoints != null && !IsGunSet(s) && s.weaponOptions != null && s.weaponOptions.Any(m => m != null))
                                       .Sum(s => s.hardpoints.Count(h => h != null));

            // The design's turrets, after the stock plane's stations (which keep their places in saved loadouts).
            int stockSets = sets.Length;
            var turrets = AddTurrets(prefab, wm, design, meshes, parts, dead, toRoot, notes);
            sets = wm.hardpointSets;

            // The AI's preset loadouts, trimmed the same way (new objects: the stock plane's presets are never touched).
            var ps = def.aircraftParameters;
            int presetsTrimmed = 0;
            if (ps != null && ps != stockParams && ps.StandardLoadouts != null)
                ps.StandardLoadouts = ps.StandardLoadouts.Where(sl => sl != null).Select(sl =>
                {
                    var copy = sl.loadout != null ? sl.loadout.Clone() : new Loadout(new List<Loadout.Mount>());
                    LoadTurrets(copy, stockSets, turrets);
                    LoadOwnWeapons(copy, loadedOwn);
                    if (TrimLoadout(copy, sets, capacity, keep: loadedOwn.Keys) > 0) presetsTrimmed++;
                    return new StandardLoadout { disabled = sl.disabled, Name = sl.Name, FuelRatio = sl.FuelRatio, loadout = copy };
                }).ToArray();
            // The default loadout too (game 0.35: DefaultPlayerLoadout, was loadouts[1]): what a plane spawned with an empty
            // loadout gets, and what the loadout screen starts from.
            if (ps != null && ps != stockParams && ps.DefaultPlayerLoadout != null)
            {
                var copy = ps.DefaultPlayerLoadout.Clone();
                LoadTurrets(copy, stockSets, turrets);
                LoadOwnWeapons(copy, loadedOwn);
                if (TrimLoadout(copy, sets, capacity, keep: loadedOwn.Keys) > 0) presetsTrimmed++;
                ps.DefaultPlayerLoadout = copy;
            }

            if (gunCalibres.Count > 0) Change($"Its guns fire the game's rounds nearest the calibre you set ({string.Join(", ", gunCalibres.Distinct())}).");
            if (barrelsHidden > 0) Change($"{(barrelsHidden == 1 ? "Its gun's barrel is" : "Its guns' barrels are")} hidden from the cockpit as set in the builder (seen from outside and firing as before).");
            notes.Add($"weapons: {movedStations} stations moved onto {external.Count} design hardpoints, {pylons} pylons made to fit, {offered} station sets offered, {closed} closed, " +
                      $"{gunsMoved + gunStationsMoved} guns moved" + (gunRates.Count > 0 ? $" (rate of fire {string.Join(", ", gunRates)})" : "") +
                      (gunCalibres.Count > 0 ? $" (calibre {string.Join(", ", gunCalibres)})" : "") + (barrelsHidden > 0 ? $", {barrelsHidden} barrels hidden" : "") + $", {heavyDropped} heavy options dropped, carries {capacity:0} kg (stock {stockMax:0} kg), {presetsTrimmed} AI presets trimmed");
            if (external.Count == 0 && !anyInternal)
                Change("It has no hardpoints, so it carries no bombs or missiles (only its guns). Add hardpoints in the builder to arm it.");
            else
                Change($"Its weapons hang on the hardpoints you placed: {offered} of the {_donorName}'s station sets moved there" +
                       (closed > 0 ? $"; {closed} that had no hardpoint for them aren't offered" : "") + ".");
            if (ratio < 0.95f)
                Change($"It carries up to {capacity:0} kg of weapons (the {_donorName} carries {stockMax:0} kg; scaled with its weight), and stores too heavy for it aren't offered.");
        }

        private static void TuneParameters(AircraftDefinition def, AircraftDefinition donor, AircraftDesign design, FlightReport flight, List<string> notes)
        {
            // Encyclopedia and loadout numbers (weights, stall speed) from the design. The AI's landing speed already scales with
            // sqrt(mass / aircraftInfo.maxWeight), so maxWeight scales with the empty weight to keep that ratio the stock one.
            var info = def.aircraftInfo;
            if (info != null && donor.aircraftInfo != null && Positive(flight.EmptyMassKg))
            {
                float scale = donor.aircraftInfo.emptyWeight > 0 ? (float)(flight.EmptyMassKg / donor.aircraftInfo.emptyWeight)
                            : donor.mass > 0 ? (float)(flight.EmptyMassKg / donor.mass) : 1f;
                if (scale > 0 && !float.IsInfinity(scale))
                {
                    info.emptyWeight = (float)flight.EmptyMassKg;
                    info.maxWeight = donor.aircraftInfo.maxWeight > 0 ? donor.aircraftInfo.maxWeight * scale : (float)flight.GrossMassKg * 1.5f;
                }
                if (Positive(flight.StallSpeedMs)) info.stallSpeed = (float)(flight.StallSpeedMs * 3.6);   // km/h, as the game stores it
            }

            var p = def.aircraftParameters;
            if (p == null) return;
            // AI speeds scale with the square root of wing loading compared with the stock plane. (With maxWeight scaled above,
            // the game's own sqrt(mass / maxWeight) factor only follows how loaded the plane is, as for the stock plane, so
            // the design's weight is counted once, here.)
            double stockArea = donor.unitPrefab.GetComponentsInChildren<AeroPart>(true).Sum(a => (double)Mathf.Max(0, a.wingArea));
            if (stockArea > 0 && Positive(flight.WingAreaM2) && donor.mass > 0 && Positive(flight.GrossMassKg))
            {
                double ratio = (flight.GrossMassKg / flight.WingAreaM2) / (donor.mass * 1.3 / stockArea);
                float k = Mathf.Clamp((float)System.Math.Sqrt(ratio), 0.6f, 1.6f);
                if (!float.IsNaN(k))
                {
                    p.takeoffSpeed *= k; p.approachSpeed *= k; p.landingSpeed *= k; p.shortLandingSpeed *= k; p.cornerSpeed *= k;
                    // The AI lays out its landing pattern and pull-outs from turningRadius; a plane with higher wing loading turns
                    // wider (radius grows with speed squared), so it gets more room. Never less than the stock plane's.
                    if (p.turningRadius > 0) p.turningRadius *= Mathf.Max(1f, k * k);
                    PlaneSystems.TuneControlSpeeds(def.unitPrefab, k, notes);
                    notes.Add($"AI speeds x{k:0.00}");
                    // The game's pilot lifts the nose at 0.7 x takeoffSpeed (AIPilotTakeoffState). A propeller plane has little push left by then:
                    // with the nose up too soon it gets no faster, hangs a metre above the runway and tips over (OP-1 Wren, 2027-01-01).
                    // Only the take-off waits for it (TakeoffSpeedPatch); landings keep the setting above.
                    if (flight.OnPropellers && p.takeoffSpeed > 0)
                    {
                        float at = 0.7f * p.takeoffSpeed, lift = (float)GameEstimates.PropRotateMs(flight.GrossMassKg, flight.WingAreaM2);
                        if (lift > at)
                        {
                            LiftsNoseAt[def] = lift;
                            notes.Add($"the game's pilot lifts its nose at {lift * 3.6f:0} km/h, not {at * 3.6f:0}");
                        }
                    }
                }

                // Runway this plane needs, for choosing which hangars offer it: the design's own takeoff run (the same estimate
                // the app shows), never less than the stock plane's setting. Only the hangar patch uses it. The AI's own
                // takeoffDistance stays the stock value: the AI ejects when no runway on the map is that long.
                double run = GameEstimates.OwnRunM(flight);
                float need = Mathf.Max(p.takeoffDistance, (float)run);
                if (need > 0 && !float.IsNaN(need) && !float.IsInfinity(need))
                {
                    RunwayNeeded[def] = need;
                    if (_report != null) _report.RunwayNeededM = System.Math.Round(need);
                    notes.Add($"needs about {need:0} m of runway (own run {run:0} m, stock setting {p.takeoffDistance:0} m)");
                    if (need > GameEstimates.LongestRunwayM)
                        Warn($"It needs about {need:0} m of runway, longer than any runway in the game, so no airbase offers it. More thrust, less weight or more wing area shortens its takeoff run.");
                }
            }
            if (design.Handling.GLimit > 3) p.aircraftGLimit = Mathf.Clamp((float)design.Handling.GLimit, 4f, 12f);
            TuneFlyByWire(def, def.unitPrefab, design, notes);
            MatchCruiseThrust(def, donor, flight, notes);
        }

        /// <summary>The AI's cruise throttle, high enough to give the plane the stock plane's thrust for its weight.</summary>
        private static void MatchCruiseThrust(AircraftDefinition def, AircraftDefinition donor, FlightReport flight, List<string> notes)
        {
            var p = def.aircraftParameters;
            var stock = Plant(donor.unitPrefab, out float litFrom);
            var ours = Plant(def.unitPrefab, out _);
            if (!stock.HasEngines || !ours.HasEngines) return;
            float was = p.cruiseThrottle;
            // The same loaded weight for the stock plane as for its AI speeds above.
            float now = (float)GameEstimates.CruiseThrottle(was, stock, donor.mass * 1.3, ours, flight.GrossMassKg);
            if (float.IsNaN(now)) return;
            p.cruiseThrottle = Mathf.Clamp(now, was, 1f);
            notes.Add($"AI cruise throttle {was:0.00} -> {p.cruiseThrottle:0.00} (afterburner from {litFrom:0.00}; thrust there {ours.ThrustAt(was) / 1000:0} -> {ours.ThrustAt(p.cruiseThrottle) / 1000:0} kN, stock {stock.ThrustAt(was) / 1000:0} kN)");
        }

        private static JetPlant Plant(GameObject prefab, out float litFrom)
        {
            var plant = new JetPlant();
            litFrom = float.NaN;
            foreach (var j in prefab.GetComponentsInChildren<Turbojet>(true))
                plant.AddEngine(j.maxThrust, j.throttleRemap.x, j.throttleRemap.y, j.minRPM, j.maxRPM);
            foreach (var j in prefab.GetComponentsInChildren<Turbofan>(true))
                plant.AddEngine(j.staticThrust, j.throttleRemap.x, j.throttleRemap.y, j.minRPM, j.maxRPM);
            foreach (var nz in prefab.GetComponentsInChildren<JetNozzle>(true))
                if (HarmonyLib.Traverse.Create(nz).Field("afterburners").GetValue() is Array arr)
                    foreach (var b in arr)
                    {
                        if (b == null) continue;
                        var t = HarmonyLib.Traverse.Create(b);
                        float from = t.Field("throttleStart").GetValue<float>();
                        if (from > 1f) continue;   // taken out (PlaneEngines): never lit
                        if (float.IsNaN(litFrom) || from < litFrom) litFrom = from;
                        plant.AddAfterburner(t.Field("thrust").GetValue<float>(), from, t.Field("throttleEnd").GetValue<float>());
                    }
            return plant;
        }

        /// <summary>
        /// The design's g limit and angle-of-attack limit on the copy's fly-by-wire (ControlsFilter.FlyByWire: gLimitPositive,
        /// what full stick asks for; alphaLimiter, where it starts easing the pull), and how it answers the stick
        /// (<see cref="StickFeel"/>). What isn't set keeps the stock plane's.
        /// </summary>
        private static void TuneFlyByWire(AircraftDefinition def, GameObject prefab, AircraftDesign design, List<string> notes)
        {
            double g = design.Handling.GLimit, aoa = design.Handling.AoaLimitDeg;
            var feel = StickFeel.Answer(design.Handling); double smooth = StickFeel.Smoothing(design.Handling), share = StickFeel.Computer(design.Handling);
            bool felt = feel.Any(f => f != 1) || smooth > 0 || share < 1 || design.Handling.RollRateDps > 0;
            if (!(g > 3) && !(aoa > 0) && !felt) return;
            var cf = prefab.GetComponentInChildren<ControlsFilter>(true);
            var fbw = cf == null ? null : HarmonyLib.Traverse.Create(cf).Field("flyByWire").GetValue();
            if (fbw == null) { notes.Add("fly-by-wire: none on the stock plane, limits not set"); return; }
            var t = HarmonyLib.Traverse.Create(fbw);
            var parts = new List<string>();
            var said = new List<string>();
            if (g > 3)
            {
                float before = t.Field("gLimitPositive").GetValue<float>(), set = Mathf.Clamp((float)g, 4f, 12f);
                t.Field("gLimitPositive").SetValue(set);
                parts.Add($"g limit {before:0.#}->{set:0.#}");
                said.Add($"{set:0.#} g");
            }
            if (aoa > 0)
            {
                float before = t.Field("alphaLimiter").GetValue<float>(), set = Mathf.Clamp((float)aoa, 10f, 60f);
                t.Field("alphaLimiter").SetValue(set);
                parts.Add($"angle-of-attack limit {before:0.#}->{set:0.#} deg");
                said.Add($"{set:0.#}° angle of attack");
            }
            if (felt)
            {
                void Times(string field, double by) { if (by != 1) t.Field(field).SetValue(t.Field(field).GetValue<float>() * (float)by); }
                // Twice as quick takes four times the push for the same error, and twice the damping.
                Times("pFactorFast", feel[0] * feel[0]); Times("iFactor", feel[0] * feel[0]); Times("dFactorFast", feel[0]);
                Times("rollTightness", feel[1]); Times("yawTightness", feel[2]); Times("yawWeathervaning", feel[2]);
                if (smooth > 0) t.Field("inputSmoothing").SetValue(new Vector3((float)smooth, (float)smooth, (float)smooth));
                if (share < 1) t.Field("opacity").SetValue((float)share);
                if (design.Handling.RollRateDps > 0)
                {
                    // At its corner speed the game asks for this much of the figure it is given (all of it only far above).
                    float rate = (float)StickFeel.RollRate(design.Handling, g), of = Mathf.Clamp(1f / Mathf.Max(0.01f, t.Field("maxRollSpeed").GetValue<float>()), 0.5f, 1f);
                    t.Field("maxRollAngularVel").SetValue(rate / of);
                    RollLimits[def] = rate;
                    said.Add($"{rate * Mathf.Rad2Deg:0}° of roll a second");
                }
                parts.Add($"answers x{feel[0]:0.##} / x{feel[1]:0.##} / x{feel[2]:0.##}, stick smoothed {smooth:0.##} s, computer {share:0.##}");
            }
            // The game's older propeller planes have a trimmer in place of the computer: the same limits and feel on its own settings.
            var trimmer = HarmonyLib.Traverse.Create(cf).Field("autoTrimmer").GetValue();
            if (trimmer != null)
            {
                var tt = HarmonyLib.Traverse.Create(trimmer);
                if (g > 3) tt.Field("gLimit").SetValue(Mathf.Clamp((float)g, 4f, 12f));
                if (aoa > 0) tt.Field("aoaLimit").SetValue(Mathf.Clamp((float)aoa, 10f, 60f));
                if (design.Handling.RollRateDps > 0) tt.Field("maxRollRate").SetValue((float)StickFeel.RollRate(design.Handling, g));
                if (feel.Any(f => f != 1))
                    foreach (var name in new[] { "correctionStrength", "trimP" })
                        tt.Field(name).SetValue(Vector3.Scale(tt.Field(name).GetValue<Vector3>(), new Vector3((float)feel[0], (float)feel[2], (float)feel[1])));
            }
            notes.Add("fly-by-wire: " + string.Join(", ", parts));
            if (said.Count > 0) Change($"Its fly-by-wire keeps to the limits set in the builder: {string.Join(" and ", said)}.");
            if (felt) Change("It answers the stick the way you set it in the builder.");
        }

        /// <summary>The fastest roll of the planes that set one (radians a second), for <see cref="RollLimitPatch"/>.</summary>
        internal static readonly Dictionary<AircraftDefinition, float> RollLimits = new Dictionary<AircraftDefinition, float>();

        /// <summary>Numbers the host's multiplayer rules check (see <see cref="HostRules"/>).</summary>
        internal sealed class PlaneFacts
        {
            /// <summary>Design thrust over weight with full fuel and no weapons, as the app shows it.</summary>
            public float ThrustToWeight;
            /// <summary>Weapon hardpoints the plane offers in the game (open station sets; guns not counted).</summary>
            public int Hardpoints;
        }

        internal static readonly Dictionary<AircraftDefinition, PlaneFacts> Facts = new Dictionary<AircraftDefinition, PlaneFacts>();

        /// <summary>Estimated runway each OpenPlane plane needs (m), used only to choose the hangars that offer it.</summary>
        internal static readonly Dictionary<AircraftDefinition, float> RunwayNeeded = new Dictionary<AircraftDefinition, float>();

        /// <summary>The speed (m/s) at which the game's own pilot lifts a propeller plane's nose (<see cref="TakeoffSpeedPatch"/>).</summary>
        internal static readonly Dictionary<AircraftDefinition, float> LiftsNoseAt = new Dictionary<AircraftDefinition, float>();

        /// <summary>The copy's engine output compared with the stock plane's: jet thrust if the donor has jets, else turbine power.</summary>
        private static float ThrustScale(AircraftDefinition def, AircraftDefinition donor)
        {
            float jets(GameObject g) => g.GetComponentsInChildren<Turbojet>(true).Sum(j => Mathf.Max(0, j.maxThrust));
            float turbines(GameObject g) => g.GetComponentsInChildren<TurbineEngine>(true).Sum(t => Mathf.Max(0, t.maxPower));
            float dj = jets(donor.unitPrefab), dt = turbines(donor.unitPrefab);
            if (dj > 0) return jets(def.unitPrefab) / dj;
            if (dt > 0) return turbines(def.unitPrefab) / dt;
            return 1f;
        }
    }
}
