using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;

namespace OpenPlane.Core.Builder
{
    /// <summary>A design made from a <see cref="PlaneSpec"/>, ready to analyse or save.</summary>
    public sealed class GeneratedPlane
    {
        public GeneratedPlane(AircraftDesign design, List<MeshData> meshes, List<BuilderNote> notes)
        { Design = design; Meshes = meshes; Notes = notes; }

        public AircraftDesign Design { get; }
        /// <summary>Output meshes; <see cref="FuselageBody.MeshIndex"/> points into this list.</summary>
        public List<MeshData> Meshes { get; }
        public List<BuilderNote> Notes { get; }
        /// <summary>The air its intakes let in against what its jets want; null without jets.</summary>
        public IntakeAir.Facts? Intakes { get; internal set; }
        /// <summary>For each fuselage item (by id), the index of its first output mesh.</summary>
        public Dictionary<string, int> MeshIndexByItem { get; } = new Dictionary<string, int>();
        /// <summary>For each wing item (by id), its panels in the design.</summary>
        public Dictionary<string, (int first, int count)> PanelsByItem { get; internal set; } = new Dictionary<string, (int first, int count)>();
    }

    /// <summary>Picks the stock Nuclear Option plane a design is built on.</summary>
    public static class DonorPicker
    {
        public const string Auto = "auto";

        /// <summary>Stock aircraft keys the mod can build on.</summary>
        public static readonly string[] StockKeys = { "COIN", "Fighter1", "Multirole1", "CAS1", "FastBomber1", "QuadVTOL1", "VTOLTrainer1" };

        /// <summary>The game's jump jet: the only stock plane a hovering design can be built on.</summary>
        public const string HoverKey = "VTOLTrainer1";

        /// <summary>The game's tilt-wing (VL-49 Tarantula): the only stock plane a design with tilting propellers can be built on.</summary>
        public const string TiltKey = "QuadVTOL1";

        /// <summary>The stock planes with propellers; the others have jets.</summary>
        public static bool HasPropellers(string key) => key == "COIN" || key == "CAS1" || key == TiltKey;

        /// <summary>The name the game shows for a stock plane (as ui.js DONORS); the key itself for one it doesn't know.</summary>
        public static string NameOf(string key)
        {
            switch (key)
            {
                case "COIN": return "CI-22 Cricket";
                case "Fighter1": return "FS-12 Revoker";
                case "Multirole1": return "KR-67 Ifrit";
                case "CAS1": return "A-19 Brawler";
                case "FastBomber1": return "Alkyon AB-4";
                case "QuadVTOL1": return "VL-49 Tarantula";
                case "VTOLTrainer1": return "VT-7 Vagrant";
                case "AttackHelo1": return "SAH-46 Chicane";
                case "UtilityHelo1": return "UH-90 Ibis";
                default: return key;
            }
        }

        /// <summary>A stock plane "auto" can pick, with its size and empty mass (read from the game's prefabs).</summary>
        public sealed class StockPlane
        {
            public StockPlane(string key, double lengthM, double emptyKg, bool prop) { Key = key; LengthM = lengthM; EmptyKg = emptyKg; Prop = prop; }
            public string Key { get; }
            public double LengthM { get; }
            public double EmptyKg { get; }
            public bool Prop { get; }
        }

        /// <summary>
        /// The donors "auto" chooses from. Numbers from the game's prefabs (AircraftDefinition length and mass):
        /// CI-22 Cricket 10.4 m / 3,100 kg, FS-12 Revoker 15.8 m / 8,680 kg, KR-67 Ifrit 19.0 m / 16,040 kg,
        /// AB-4 Alkyon 24.9 m / 34,100 kg. Other stock planes can still be chosen by hand.
        /// </summary>
        public static readonly StockPlane[] AutoCandidates =
        {
            new StockPlane("COIN", 10.4, 3100, prop: true),
            new StockPlane("Fighter1", 15.8, 8680, prop: false),
            new StockPlane("Multirole1", 19.0, 16040, prop: false),
            new StockPlane("FastBomber1", 24.9, 34100, prop: false),
        };

        /// <summary>
        /// Propellers that tilt up: the game's tilt-wing. Any other propeller engine: COIN. Otherwise the jet donor whose length and empty mass are closest to the design's
        /// (smallest sum of the two size ratios, in log terms), because the mod keeps the donor's internals and balance
        /// points: a donor much bigger or heavier than the design flies it badly.
        /// </summary>
        /// <summary>The stock helicopters: the SAH-46 Chicane (one main rotor and a tail rotor) and the UH-90 Ibis (two main rotors
        /// turning opposite ways on one mast, and two fans that push it forward).</summary>
        public static readonly string[] HelicopterKeys = { "AttackHelo1", "UtilityHelo1" };

        /// <summary>A helicopter's stock helicopter: the Ibis for two main rotors (it has a rotor shaft for each), else the Chicane, whose tail rotor
        /// holds the one main rotor's torque.</summary>
        public static string PickHelicopter(AircraftDesign d)
            => d.Rotors.Count(r => r.Role == RotorDef.Main) > 1 ? "UtilityHelo1" : "AttackHelo1";

        public static string Pick(AircraftDesign d, IList<MeshData> meshes)
        {
            if (d.IsHelicopter()) return PickHelicopter(d);
            if (Physics.TiltRotors.Any(d)) return TiltKey;
            if (d.Engines.Any(e => e.Type.EndsWith("prop", StringComparison.Ordinal))) return "COIN";
            if (Physics.HoverJets.Any(d)) return HoverKey;
            var stats = DesignStats.Compute(d, meshes);
            double mass = d.Mass.EmptyKg > 0 ? d.Mass.EmptyKg : Physics.FlightModel.Analyze(d, meshes).EmptyMassKg;
            return PickJet(stats.LengthM, mass);
        }

        /// <summary>The jet donor closest in length and empty mass (Fighter1 when either is unknown).</summary>
        public static string PickJet(double lengthM, double emptyKg)
        {
            if (!(lengthM > 0) || !(emptyKg > 0) || double.IsInfinity(lengthM) || double.IsInfinity(emptyKg)) return "Fighter1";
            StockPlane? best = null; double bestScore = double.MaxValue;
            foreach (var s in AutoCandidates.Where(c => !c.Prop))
            {
                double score = System.Math.Abs(System.Math.Log(lengthM / s.LengthM)) + System.Math.Abs(System.Math.Log(emptyKg / s.EmptyKg));
                if (score < bestScore) { bestScore = score; best = s; }
            }
            return best?.Key ?? "Fighter1";
        }

        public static bool IsStock(string key) => StockKeys.Contains(key);
    }

    /// <summary>Turns the builder's editable plane into an <see cref="AircraftDesign"/> with explicit panels and meshes.</summary>
    public static class DesignGenerator
    {
        /// <summary>Parts closer to the centre line than this (m) are not mirrored (they would overlap their twin).</summary>
        public const double CentreTolerance = 0.01;

        /// <summary>Fixed shapes (meshes, exact panels) kept from other planes get a twin unless they are exactly centred.</summary>
        public const double FixedShapeTolerance = 1e-4;

        /// <summary>Most triangles one plane may have in all (the same limit the game mod reads up to).</summary>
        public const int MaxTotalTriangles = OplanePackage.Limits.MaxTotalTriangles;

        /// <summary>Palette index by material id for the plane being generated.</summary>
        [System.ThreadStatic] private static Dictionary<string, int>? _palette;
        [System.ThreadStatic] private static List<MaterialDef>? _paletteList;

        /// <summary>The palette index of a material id, or null (the plane's paint).</summary>
        private static int? Mat(string? id) => id != null && _palette != null && _palette.TryGetValue(id, out var i) ? i : (int?)null;

        /// <summary>The palette index of a glass for older "glass" parts (the palette's first, or a default one added).</summary>
        private static int GlassIndex()
        {
            var list = _paletteList!;
            for (int i = 0; i < list.Count; i++) if (list[i].Kind == MaterialDef.Glass) return i;
            list.Add(MaterialDef.DefaultGlass());
            return list.Count - 1;
        }

        /// <summary>The dark inside of intakes and nozzles.</summary>
        private static int DuctIndex()
        {
            var list = _paletteList!;
            int at = list.FindIndex(m => m.Id == "duct" && m.Kind == MaterialDef.Paint);
            if (at >= 0) return at;
            list.Add(new MaterialDef { Id = "duct", Name = "Duct", Color = new[] { 0.07, 0.07, 0.075, 1 }, Metallic = 0.2, Smoothness = 0.25, Skin = OpenPlane.Core.Skin.SkinTexture.Smooth });
            return list.Count - 1;
        }

        public static GeneratedPlane Generate(PlaneSpec spec, IList<MeshData>? sourceMeshes = null)
        {
            var previous = (_palette, _paletteList);
            try { return GenerateInner(spec, sourceMeshes); }
            finally { (_palette, _paletteList) = previous; }
        }

        private static GeneratedPlane GenerateInner(PlaneSpec spec, IList<MeshData>? sourceMeshes)
        {
            sourceMeshes ??= new List<MeshData>();
            var notes = new List<BuilderNote>();
            var meshes = new List<MeshData>();
            var d = new AircraftDesign
            {
                Id = string.IsNullOrWhiteSpace(spec.Id) ? null : spec.Id,
                Name = string.IsNullOrWhiteSpace(spec.Name) ? "Untitled plane" : spec.Name.Trim(),
                Author = spec.Author ?? "",
                Description = spec.Description,
                Origin = spec.Origin ?? new DesignOrigin { Source = "openplane", Builder = string.IsNullOrWhiteSpace(spec.Author) ? null : spec.Author },
                Cockpit = spec.Cockpit?.Clone(),
                Sensors = spec.Sensors ?? new SensorSet(),
                Stealth = spec.Stealth != null && spec.Stealth.Any() ? spec.Stealth : null,
                BayDoors = spec.BayDoors != null && spec.BayDoors.Any() ? spec.BayDoors : null,
                Protection = spec.Protection != null && spec.Protection.Any() ? spec.Protection : null,
                Game = spec.Game != null && spec.Game.Any() ? spec.Game : null,
                Handling = spec.Handling ?? new HandlingDef(),
                Mass = spec.Mass ?? new MassDef(),
                Paint = spec.Paint ?? new PaintDef(),
                Loadout = spec.Loadout != null && spec.Loadout.HasRules() ? new LoadoutDef { Never = spec.Loadout.Never.Where(k => WeaponKinds.NeverKinds.Contains(k)).Distinct().ToList() } : null,
                Munitions = (spec.Munitions ?? new List<MunitionDef>()).Where(m => m != null && !string.IsNullOrWhiteSpace(m.Id)).GroupBy(m => m.Id).Select(m => m.First().Clone().Tidy()).Take(MunitionDef.Max).ToList(),
            };

            // The palette, in the spec's order (converted planes keep their indices).
            _paletteList = (spec.Materials ?? new List<MaterialDef>()).Where(m => m != null).Select(m => m.Clone()).ToList();
            _palette = new Dictionary<string, int>();
            for (int i = 0; i < _paletteList.Count; i++) if (!string.IsNullOrEmpty(_paletteList[i].Id) && !_palette.ContainsKey(_paletteList[i].Id!)) _palette[_paletteList[i].Id!] = i;
            d.Materials = _paletteList;

            var indexByItem = new Dictionary<string, int>();
            int budget = MaxTotalTriangles;
            foreach (var f in spec.Fuselages)
            {
                int first = meshes.Count;
                AddFuselage(f, sourceMeshes, d, meshes, notes, indexByItem, ref budget);
                // A nacelle that turns with its propeller (TiltRotors.Place gives it the pivot).
                if (f.Tilts) for (int i = first; i < meshes.Count; i++) meshes[i].Motion = new MotionDef { Driver = MotionDef.Tilt };
                else if (f.Kind == FuselageSpec.MeshKind && f.Motion != null)
                    for (int i = first; i < meshes.Count; i++) meshes[i].Motion = i == first ? MotionDef.Of(f.Motion) : meshes[first].Motion?.Mirrored();
            }
            var legs = new List<(MeshData mesh, string gear, bool twin)>(); var worn = new List<(ShapeSpec shape, List<MeshData> made)>();
            foreach (var s in spec.Shapes ?? new List<ShapeSpec>()) AddShape(s, spec, d, meshes, notes, indexByItem, legs, worn, ref budget);
            AttachMoving(spec, meshes, indexByItem);
            CutOpenings(spec, meshes, notes);
            var panelsOf = new Dictionary<string, (int first, int count)>();
            foreach (var w in spec.Wings)
            {
                var made = BuildWing(w, notes);
                if (Physics.WingStrength.Clean(w.HoldsG) is double holds) foreach (var p in made) p.HoldsG = holds;
                if (!string.IsNullOrEmpty(w.Id)) panelsOf[w.Id] = (d.Wings.Count, made.Count);
                d.Wings.AddRange(made);
            }
            AddWingCovers(spec, d, meshes, panelsOf, indexByItem, worn);
            var engines = new List<(string id, EngineDef def)>();
            foreach (var e in spec.Engines) foreach (var p in Placements(e.Position, e.Mirror)) { var made = MakeEngine(e, p.pos); d.Engines.Add(made); engines.Add((e.Id, made)); }
            var intakes = IntakeAir.Apply(spec, d, engines, notes);
            foreach (var rs in spec.Rotors ?? new List<RotorSpec>()) d.Rotors.Add(MakeRotor(rs, notes, spec));
            foreach (var g in spec.Gear)
            {
                foreach (var (mesh, _, twin) in legs.Where(l => l.gear == g.Id)) mesh.Covers = new CoverDef { Gear = d.Gear.Count + (twin && Placements(g.Position, g.Mirror).Count() > 1 ? 1 : 0) };
                foreach (var p in Placements(g.Position, g.Mirror))
                    d.Gear.Add(new GearDef
                    {
                        SourcePartId = g.SourcePartId, Position = p.pos, StrutLength = System.Math.Max(0, g.StrutLength),
                        Travel = System.Math.Max(0, g.Travel), WheelRadius = System.Math.Max(0.05, g.WheelRadius),
                        LegInM = g.Kind == "skid" ? 0 : Clamp(g.LegInM, 0, System.Math.Abs(p.pos[0])), Wheels = g.Kind == "skid" || g.Wheels <= 0 ? 0 : g.Wheels >= 6 ? 6 : g.Wheels >= 4 ? 4 : g.Wheels >= 2 ? 2 : 1,
                        Steerable = g.Steerable, Brakes = g.Brakes, Retractable = g.Retractable,
                        Skid = g.Kind == "skid", SkidLengthM = g.Kind == "skid" ? System.Math.Max(0.5, g.SkidLengthM) : 0,
                    });
            }
            foreach (var t in (spec.Tanks ?? new List<TankSpec>()).Where(t => t.Kg > 0).Take(FuelTanks.Max))
                foreach (var p in Placements(t.Position, t.Mirror))
                    d.Tanks.Add(new FuelTankDef { Position = p.pos, Kg = System.Math.Min(FuelTanks.MostKg, t.Kg) });
            // The tanks say how much fuel it carries; the number in the plane's settings waits until they are gone.
            if (FuelTanks.Sum(d.Tanks) is { } fuel) d.Mass = new MassDef { EmptyKg = d.Mass.EmptyKg, FuelKg = fuel.Kg, CenterOfMass = d.Mass.CenterOfMass };
            foreach (var h in spec.Hardpoints)
            {
                var own = d.Munitions.FirstOrDefault(m => m.Id == h.Carries);
                if (h.Allows.Count == 0 && own == null)
                    notes.Add(new BuilderNote { Level = "warning", ItemId = h.Id, Fix = BuilderNote.AllowWeapons, Message = $"\"{h.Name}\" doesn't allow any weapons, so it will stay empty. Tick at least one weapon type." });
                foreach (var p in Placements(h.Position, h.Mirror))
                    d.Hardpoints.Add(new HardpointDef
                    {
                        SourcePartId = h.SourcePartId, Position = p.pos,
                        Rotation = p.mirrored ? MirrorRotation(h.Rotation) : Copy(h.Rotation, 4),
                        OriginalPayload = h.OriginalPayload, Allows = (own != null ? h.Allows.Append(own.StationKind) : h.Allows).Distinct().ToList(), Internal = h.Internal, Carries = own?.Id,
                    });
            }
            foreach (var g in spec.Guns)
                foreach (var p in Placements(g.Position, g.Mirror))
                {
                    var dir = Copy(g.Direction);
                    if (p.mirrored) dir[0] = -dir[0];
                    d.Guns.Add(new GunDef
                    {
                        SourcePartId = g.SourcePartId, Position = p.pos, Direction = dir, CaliberMm = g.CaliberMm,
                        RoundsPerMinute = g.RoundsPerMinute, MuzzleVelocity = g.MuzzleVelocity, Barrels = System.Math.Max(1, g.Barrels),
                        HideBarrel = g.HideBarrel, Turret = Turrets.Clean(g.Turret),
                    });
                }

            foreach (var ds in (spec.Decals ?? new List<DecalSpec>()).Where(x => x != null && Decals.IsImageName(x.Image)).Take(Decals.MaxDecals / 2))
            {
                var dd = MakeDecal(ds);
                d.Decals.Add(dd);
                if (ds.Mirror && System.Math.Abs(dd.Position[0]) > CentreTolerance) d.Decals.Add(Decals.Mirror(dd, ds.ReadSame));
            }
            foreach (var n in spec.Instruments ?? new List<InstrumentDef>())
                foreach (var p in Placements(n.Position, n.Mirror))
                    d.Instruments.Add(new InstrumentDef
                    {
                        Id = n.Id, Name = n.Name, Kind = n.Kind, Reads = n.Reads, Position = p.pos, Rotation = p.mirrored ? MirrorRotation(n.Rotation) : Copy(n.Rotation, 4),
                        Size = n.Size, Min = n.Min, Max = n.Max, MinDeg = n.MinDeg, MaxDeg = n.MaxDeg, SourcePartId = n.SourcePartId,
                        Aspect = n.Kind == "screen" ? n.Aspect : null,
                        Pages = n.Kind == "screen" && n.Pages != null && n.Pages.Count > 1 ? n.AllPages() : null,
                        Readouts = OpenPlane.Core.Design.Readouts.For(n) is { Count: > 0 } shown ? shown : null,
                    });
            foreach (var l in spec.Lights ?? new List<LightDef>())
                foreach (var p in Placements(l.Position, l.Mirror))
                {
                    var color = Copy(l.Color, l.Color?.Length == 3 ? 3 : 4);
                    // The other side's navigation light: red and green swap.
                    if (p.mirrored && l.Kind == "nav" && color.Length >= 3) { var r = color[0]; color[0] = color[1]; color[1] = r; }
                    d.Lights.Add(new LightDef
                    {
                        Id = l.Id, Name = l.Name, Kind = l.Kind, Position = p.pos, Rotation = p.mirrored ? MirrorRotation(l.Rotation) : Copy(l.Rotation, 4),
                        Color = color, Size = l.Size, SourcePartId = l.SourcePartId,
                    });
                }

            Physics.TiltRotors.Place(d, meshes);
            AddHoverNozzles(d, meshes);
            d.PaintSheet = Decals.IsImageName(spec.PaintSheet) && (meshes.Any(m => m.Uvs != null) || d.Wings.Any(w => w.Paint != null || w.Surfaces.Any(s => s.Paint != null))) ? spec.PaintSheet : null;
            d.PaintRelief = d.PaintSheet != null && Decals.IsImageName(spec.PaintRelief) ? spec.PaintRelief : null;
            d.Stats = DesignStats.Compute(d, meshes);
            d.Donor = string.IsNullOrWhiteSpace(spec.Donor) || spec.Donor == DonorPicker.Auto ? DonorPicker.Pick(d, meshes) : spec.Donor;
            // A helicopter goes on a stock helicopter and a plane on a stock plane, whatever was picked before a rotor was added or removed.
            if (d.IsHelicopter() != DonorPicker.HelicopterKeys.Contains(d.Donor)) d.Donor = DonorPicker.Pick(d, meshes);
            var result = new GeneratedPlane(d, meshes, notes) { PanelsByItem = panelsOf, Intakes = intakes };
            foreach (var kv in indexByItem) result.MeshIndexByItem[kv.Key] = kv.Value;
            return result;
        }

        /// <summary>The windows and holes, cut out of the bodies made so far.</summary>
        private static void CutOpenings(PlaneSpec spec, List<MeshData> meshes, List<BuilderNote> notes)
        {
            var openings = (spec.Openings ?? new List<OpeningSpec>()).Where(o => o != null).Take(OpenPlane.Core.Skin.SkinOpenings.MaxOpenings).ToList();
            if (openings.Count == 0) return;
            var jobs = new List<OpenPlane.Core.Skin.SkinOpenings.Job>();
            foreach (var o in openings)
            {
                string kind = OpeningSpec.Kinds.Contains(o.Kind) ? o.Kind : OpeningSpec.Window;
                int pane = Mat(o.MaterialId) ?? (kind == OpeningSpec.Glass ? GlassIndex() : kind == OpeningSpec.Hole ? DuctIndex() : DarkGlassIndex());
                foreach (var p in OpenPlane.Core.Skin.SkinOpenings.Places(o))
                    jobs.Add(new OpenPlane.Core.Skin.SkinOpenings.Job { Id = o.Id, Kind = kind, Where = p, Depth = kind == OpeningSpec.Hole && !(o.DepthM > 0) ? 0.1 : o.DepthM, Frame = o.FrameM, Ribs = o.Ribs, Doors = kind == OpeningSpec.Hole ? System.Math.Max(0, System.Math.Min(2, o.Doors)) : 0, Name = o.Name ?? "", Pane = pane, Ring = Mat(o.FrameMaterialId), Walls = kind == OpeningSpec.Glass && o.DepthM > 0 ? DuctIndex() : pane });
            }
            if (jobs.Count > OpenPlane.Core.Skin.SkinOpenings.MaxInAll)
            {
                notes.Add(new BuilderNote { Level = "warning", Message = $"The plane has {jobs.Count} windows and holes; only the first {OpenPlane.Core.Skin.SkinOpenings.MaxInAll} are used." });
                jobs.RemoveRange(OpenPlane.Core.Skin.SkinOpenings.MaxInAll, jobs.Count - OpenPlane.Core.Skin.SkinOpenings.MaxInAll);
            }
            int doors = 0;
            foreach (var j in jobs) if ((doors += j.Doors) > OpenPlane.Core.Skin.SkinOpenings.MaxDoors) j.Doors = 0;
            if (doors > OpenPlane.Core.Skin.SkinOpenings.MaxDoors) notes.Add(new BuilderNote { Level = "warning", Message = $"The plane's holes have {doors} doors; only the first {OpenPlane.Core.Skin.SkinOpenings.MaxDoors} are made." });
            OpenPlane.Core.Skin.SkinOpenings.Cut(meshes, jobs, GlassIndex);
            foreach (var o in openings)
            {
                var mine = jobs.Where(j => j.Id == o.Id).ToList(); int missed = mine.Count(j => !j.Done);
                if (missed == 0) continue;
                notes.Add(new BuilderNote { Level = "warning", ItemId = o.Id, Message = missed == mine.Count
                    ? $"\"{o.Name}\" isn't on a body, so it was left out. Place it again on the plane's body (wings can't have windows)."
                    : $"\"{o.Name}\": {missed} of {mine.Count} aren't on a body, so they were left out. Use fewer in the row, or put them closer together." });
            }
        }

        /// <summary>A window's pane as it looks from outside: dark and shiny.</summary>
        private static int DarkGlassIndex()
        {
            var list = _paletteList!;
            int at = list.FindIndex(m => m.Id == "window-pane" && m.Kind == MaterialDef.Paint);
            if (at >= 0) return at;
            list.Add(new MaterialDef { Id = "window-pane", Name = "Window pane", Color = new[] { 0.035, 0.045, 0.055, 1 }, Metallic = 0.35, Smoothness = 0.92, Skin = OpenPlane.Core.Skin.SkinTexture.Smooth });
            return list.Count - 1;
        }

        /// <summary>A jump jet's nozzles, balanced around the plane's own balance point.</summary>
        private static void AddHoverNozzles(AircraftDesign d, List<MeshData> meshes)
        {
            if (!Physics.HoverJets.Any(d)) return;
            var nozzles = Physics.HoverJets.Layout(d, meshes, Physics.FlightModel.Analyze(d, meshes).CenterOfMass);
            if (nozzles.Count == 0) return;
            int metal = -1;
            if (_paletteList!.Count > 0)
            {
                metal = _paletteList.FindIndex(m => m.Kind == MaterialDef.Paint && m.Id == "nozzle-metal");
                if (metal < 0) { metal = _paletteList.Count; _paletteList.Add(new MaterialDef { Id = "nozzle-metal", Name = "Nozzle metal", Color = new[] { 0.36, 0.34, 0.32, 1 }, Metallic = 0.85, Smoothness = 0.45 }); }
            }
            foreach (var n in nozzles) { n.MeshIndex = meshes.Count; meshes.Add(Physics.HoverJets.Mesh(n, metal)); }
            d.HoverNozzles = nozzles;
        }

        // ---------------------------------------------------------------- fuselages

        private static void AddFuselage(FuselageSpec f, IList<MeshData> sourceMeshes, AircraftDesign d, List<MeshData> meshes, List<BuilderNote> notes, Dictionary<string, int> indexByItem, ref int budget)
        {
            if (f.Kind == FuselageSpec.MeshKind)
            {
                if (f.MeshIndex < 0 || f.MeshIndex >= sourceMeshes.Count)
                {
                    notes.Add(new BuilderNote { Level = "warning", ItemId = f.Id, Message = $"The shape of \"{f.Name}\" is missing from this file, so it was left out." });
                    return;
                }
                var src = sourceMeshes[f.MeshIndex];
                if (src.Uvs == null && PaintUnwrap.IsArea(f.PaintArea?.Right))
                    src = PaintUnwrap.Split(src, PaintUnwrap.Box(PaintUnwrap.Points(src), src.Triangles, null, f.PaintArea!.Right!, t => !TakesPaint(src, t)));
                if (!Fits(f.Id, f.Name, src.Triangles.Length / 3 * (f.Mirror ? 2 : 1), ref budget, notes)) return;
                double scale = f.Scale > 0 ? f.Scale : 1;
                bool turned = FuselageLoft.IsTurned(f.RotationDeg);
                var offset = Vec3.FromArray(f.Position ?? new double[3]);
                var mesh = turned
                    ? FuselageLoft.Transform(src, FuselageLoft.BoundsCenter(src), scale, FuselageLoft.Rotation(f.RotationDeg), offset, f.Name)
                    : FuselageLoft.Transform(src, FuselageLoft.BoundsCenter(src), scale, offset, f.Name);
                ApplyLook(mesh, f.MaterialId, f.Interior, keepOwn: true);
                // A turned body shows a different face to the air: measure it again.
                double frontal = turned ? FuselageLoft.ProjectedFrontalArea(mesh) : f.SourceFrontalArea * scale * scale;
                if (!string.IsNullOrEmpty(f.Id)) indexByItem[f.Id] = meshes.Count;
                AddBody(f, mesh, frontal, d, meshes);
                if (f.Mirror && !FuselageLoft.IsSelfMirrored(mesh))
                    AddBody(f, Twin(mesh, f.Name, f.PaintArea), frontal, d, meshes);
                return;
            }

            if (f.Rings.Count < 2)
            {
                notes.Add(new BuilderNote { Level = "warning", ItemId = f.Id, Message = $"\"{f.Name}\" needs at least two rings to have a shape." });
                return;
            }
            if (!Fits(f.Id, f.Name, EstimateLoftTriangles(f) * (f.Mirror ? 2 : 1), ref budget, notes)) return;
            var loft = FuselageLoft.Build(f);
            var slots = loft.TriangleMaterials;
            ApplyLook(loft, f.MaterialId, f.Interior, keepOwn: false);
            if (slots.Contains(1) && _paletteList!.Count > 0)
            {
                loft.TriangleMaterials = slots;
                loft.Materials = new[] { loft.Materials != null ? loft.Materials[0] : -1, DuctIndex() };
            }
            if (!string.IsNullOrEmpty(f.Id)) indexByItem[f.Id] = meshes.Count;
            var body = FuselageLoft.Measure(f, loft, meshes.Count);
            body.SourcePartId = f.SourcePartId;
            meshes.Add(loft);
            d.Fuselages.Add(body);
            if (f.Mirror && LoftNeedsTwin(f, loft))
            {
                var twin = Twin(loft, f.Name, f.PaintArea);
                var tb = FuselageLoft.MeasureMesh(twin, meshes.Count);
                tb.Name = twin.Name; tb.FrontalArea = body.FrontalArea; tb.WettedArea = body.WettedArea; tb.SkinThickness = f.SkinThickness;
                meshes.Add(twin);
                d.Fuselages.Add(tb);
            }
        }

        /// <summary>A body's copy on the left, with paint of its own when the builder gave it a place.</summary>
        private static MeshData Twin(MeshData mesh, string name, PaintArea? area)
        {
            var twin = FuselageLoft.MirrorX(mesh, name + " (left)");
            PaintUnwrap.Move(twin, area?.Right, area?.Left);
            return twin;
        }

        /// <summary>
        /// A mirrored loft gets a twin when it sits off the centre line (as in version 1), or when it is near the centre
        /// line but not its own mirror image (turned, or with a lopsided cross-section). Version 1 lofts on the centre
        /// line are symmetric, so their output is unchanged.
        /// </summary>
        private static bool LoftNeedsTwin(FuselageSpec f, MeshData loft)
        {
            double x = (f.Position ?? new double[3])[0];
            if (System.Math.Abs(x) > CentreTolerance) return true;
            if (x == 0) return !FuselageLoft.IsSelfMirrored(loft);
            // Judge the shape itself, without the tiny offset (which v1 also ignored).
            var centred = FuselageLoft.Transform(loft, new Vec3(0, 0, 0), 1, new Vec3(-x, 0, 0), loft.Name);
            return !FuselageLoft.IsSelfMirrored(centred);
        }

        /// <summary>Roughly how many triangles a loft makes (before it is built, so a huge one is never built).</summary>
        public static long EstimateLoftTriangles(FuselageSpec f)
        {
            long n = FuselageLoft.ClampSides(f.Sides);
            long smooth = System.Math.Max(0, System.Math.Min(FuselageLoft.MaxSmooth, f.Smooth));
            long rings = (long)(f.Rings.Count - 1) * (1L << (int)smooth) + 1;
            return rings * 2 * n * (f.OpenNose > 0 || f.OpenTail > 0 ? 3 : 1) + 2 * n;
        }

        /// <summary>Takes <paramref name="triangles"/> from the plane's budget, or leaves the part out with a note.</summary>
        private static bool Fits(string? id, string name, long triangles, ref int budget, List<BuilderNote> notes)
        {
            if (triangles <= budget) { budget -= (int)triangles; return true; }
            notes.Add(new BuilderNote
            {
                Level = "warning", ItemId = id,
                Message = $"\"{name}\" was left out: the plane would have more than {MaxTotalTriangles:N0} triangles, the most the game loads. Use fewer rings or sides, or less smoothing.",
            });
            return false;
        }

        /// <summary>
        /// Gives a body mesh its look: the chosen palette material (for a converted body: on its paint slots only, glass stays
        /// glass), or its own materials, and the interior flag.
        /// </summary>
        private static void ApplyLook(MeshData mesh, string? materialId, bool interior, bool keepOwn)
        {
            if (interior) mesh.Role = MeshData.Interior;
            var chosen = Mat(materialId);
            if (chosen == null) return;
            if (!keepOwn || mesh.TriangleMaterials.Length == 0) { mesh.TriangleMaterials = new int[mesh.TriangleMaterials.Length]; mesh.Materials = new[] { chosen.Value }; return; }
            int slots = mesh.TriangleMaterials.Length == 0 ? 1 : mesh.TriangleMaterials.Max() + 1;
            var table = new int[slots];
            for (int s = 0; s < slots; s++)
            {
                int current = mesh.Materials != null && s < mesh.Materials.Length ? mesh.Materials[s] : (s == 0 ? -1 : GlassIndex());
                bool isPaint = current < 0 || current >= _paletteList!.Count || _paletteList[current].Kind == MaterialDef.Paint;
                table[s] = isPaint ? chosen.Value : current;
            }
            mesh.Materials = table;
        }

        /// <summary>Whether a fixed body's triangle can be painted: not its glass or lights.</summary>
        private static bool TakesPaint(MeshData m, int triangle)
        {
            int slot = triangle < m.TriangleMaterials.Length ? m.TriangleMaterials[triangle] : 0;
            int at = m.Materials != null && slot < m.Materials.Length ? m.Materials[slot] : slot == 0 ? -1 : GlassIndex();
            return at < 0 || at >= _paletteList!.Count || _paletteList[at].Kind == MaterialDef.Paint;
        }

        private static void AddBody(FuselageSpec f, MeshData mesh, double frontal, AircraftDesign d, List<MeshData> meshes)
        {
            var body = FuselageLoft.MeasureMesh(mesh, meshes.Count);
            body.Name = mesh.Name;
            body.SourcePartId = f.SourcePartId;
            body.SkinThickness = f.SkinThickness;
            body.FrontalArea = frontal > 0 ? frontal : EstimateFrontal(body);
            meshes.Add(mesh);
            d.Fuselages.Add(body);
        }

        private static double EstimateFrontal(FuselageBody b)
            => System.Math.PI / 4 * (b.BoundsMax[0] - b.BoundsMin[0]) * (b.BoundsMax[1] - b.BoundsMin[1]);

        // ---------------------------------------------------------------- shape parts

        /// <summary>A shape part becomes a fuselage mesh (and its mirrored twin), so the game draws it and it counts as body.</summary>
        private static void AddShape(ShapeSpec s, PlaneSpec spec, AircraftDesign d, List<MeshData> meshes, List<BuilderNote> notes, Dictionary<string, int> indexByItem,
            List<(MeshData, string, bool)> legs, List<(ShapeSpec, List<MeshData>)> worn, ref int budget)
        {
            MeshData mesh;
            int open;
            try
            {
                var poly = PolyMesh.FromShape(s);
                int wanted = System.Math.Max(0, System.Math.Min(ShapeSpec.MaxSubdivision, s.Subdivision));
                int levels = ShapeMesh.SubdivisionLevelFor(poly, wanted, out long estimate);
                if (!Fits(s.Id, s.Name, estimate * (s.Mirror ? 2 : 1), ref budget, notes)) return;
                if (levels < wanted)
                    notes.Add(new BuilderNote { Level = "note", ItemId = s.Id, Message = $"\"{s.Name}\" is smoothed {levels} time{(levels == 1 ? "" : "s")} instead of {wanted}, to stay under {ShapeMesh.MaxOutputTriangles:N0} triangles." });
                bool own = Mat(s.MaterialId) == null && poly.FaceMaterials != null;
                var table = own ? s.MaterialIds!.Select(id => Mat(id) ?? -1).ToArray() : null;
                bool Pictured(int? at) => at is int k && k >= 0 && k < _paletteList!.Count && _paletteList[k].Pictures().Any();
                if (s.FaceUvs != null && !(table != null ? table.Any(k => Pictured(k)) : Pictured(Mat(s.MaterialId))))
                    { s = s.Copy(); s.FaceUvs = null; }   // (no picture to lay on it: fewer points)
                mesh = ShapeMesh.ToMeshData(s, id => !(Mat(id) is int k && k < _paletteList!.Count) || _paletteList[k].Kind == MaterialDef.Paint);
                if (table != null) mesh.Materials = table;
                else if (Mat(s.MaterialId) is int si) { mesh.TriangleMaterials = new int[mesh.TriangleMaterials.Length]; mesh.Materials = new[] { si }; }
                else if (s.Material == ShapeSpec.Glass) { mesh.TriangleMaterials = new int[mesh.TriangleMaterials.Length]; mesh.Materials = new[] { GlassIndex() }; }
                if (s.Interior) mesh.Role = MeshData.Interior;
                open = ShapeMesh.OpenEdges(poly);
            }
            catch (MeshOpException e)
            {
                notes.Add(new BuilderNote { Level = "warning", ItemId = s.Id, Message = $"\"{s.Name}\" was left out: {e.Message}" });
                return;
            }
            if (mesh.Triangles.Length == 0)
            {
                notes.Add(new BuilderNote { Level = "warning", ItemId = s.Id, Message = $"\"{s.Name}\" has no faces, so it was left out." });
                return;
            }
            bool glass = s.ModelRef != null /* (told when it came in) */ || s.Material == ShapeSpec.Glass || (Mat(s.MaterialId) is int gi && _paletteList != null && gi < _paletteList.Count && _paletteList[gi].Kind == MaterialDef.Glass);
            if (open > 0 && !glass)   // (glass is a thin shell on purpose)
                notes.Add(new BuilderNote { Level = "note", ItemId = s.Id, Message = $"\"{s.Name}\" has a hole in it. It still counts as body, but closing it gives better drag and weight estimates." });
            // The look of a wing waits for the wing; that of a leg takes its place among the meshes (doors can hang on it).
            if (WingUnder(spec, s) != null)
            {
                var made = new List<MeshData> { mesh };
                if (s.Mirror && !FuselageLoft.IsSelfMirrored(mesh)) made.Add(Twin(mesh, s.Name, s.PaintArea));
                worn.Add((s, made));
                return;
            }
            if (!string.IsNullOrEmpty(s.Id)) indexByItem[s.Id] = meshes.Count;
            mesh.Motion = MotionDef.Of(s.Motion);
            var leg = s.Covers == null ? null : spec.Gear.FirstOrDefault(g => g != null && g.Id == s.Covers.Part);
            if (leg != null)
            {
                bool lone = Placements(leg.Position, leg.Mirror).Count() < 2;
                void Leg(MeshData m, bool twin) { m.Role = MeshData.Cover; meshes.Add(m); legs.Add((m, leg.Id, twin)); }
                Leg(mesh, !lone && FuselageLoft.BoundsCenter(mesh).X < 0);
                if (s.Mirror && !FuselageLoft.IsSelfMirrored(mesh))
                {
                    var other = Twin(mesh, s.Name, s.PaintArea); other.Motion = mesh.Motion?.Mirrored();
                    Leg(other, !lone && FuselageLoft.BoundsCenter(other).X < 0);
                }
                return;
            }
            AddShapeBody(s, mesh, d, meshes);
            if (s.Mirror && !FuselageLoft.IsSelfMirrored(mesh))
            {
                var twin = Twin(mesh, s.Name, s.PaintArea);
                twin.Motion = mesh.Motion?.Mirrored();
                AddShapeBody(s, twin, d, meshes);
            }
        }

        /// <summary>The wing a shape is the look of; null for any other shape, and once the wing is gone.</summary>
        internal static WingSpec? WingUnder(PlaneSpec spec, ShapeSpec s)
            => s.Covers == null || string.IsNullOrEmpty(s.Covers.Part) ? null : spec.Wings.FirstOrDefault(w => w != null && w.Id == s.Covers.Part && w.Kind == WingSpec.WingKind);

        /// <summary>The models that wings wear, cut into the pieces that move (<see cref="ModelCut"/>).</summary>
        private static void AddWingCovers(PlaneSpec spec, AircraftDesign d, List<MeshData> meshes, Dictionary<string, (int first, int count)> panelsOf, Dictionary<string, int> indexByItem,
            List<(ShapeSpec shape, List<MeshData> made)> worn)
        {
            foreach (var (s, made) in worn)
            {
                var w = WingUnder(spec, s)!;
                if (!panelsOf.TryGetValue(w.Id, out var at)) continue;
                var panels = Enumerable.Range(at.first, at.count).Select(i => new ModelCut.Panel(i, d.Wings[i])).ToList();
                // The right side's panels come first, then as many of the left's.
                bool twin = w.Mirror && panels.Count > 1 && Corners(panels[panels.Count - 1].Wing).Average(p => p.X) < -CentreTolerance;
                var right = twin ? panels.Take(panels.Count / 2).ToList() : panels; var left = twin ? panels.Skip(panels.Count / 2).ToList() : new List<ModelCut.Panel>();
                var own = new HashSet<string>(worn.Select(x => x.shape.Covers!).Where(c => c.Part == w.Id && c.Surface != null).Select(c => c.Surface!));
                string? surface = s.Covers!.Surface != null && w.Surfaces.Any(x => x.Id == s.Covers.Surface) ? s.Covers.Surface : null;
                if (!string.IsNullOrEmpty(s.Id)) indexByItem[s.Id] = meshes.Count;
                foreach (var m in made) meshes.AddRange(ModelCut.Wing(m, right, left, surface, own));
            }
        }

        /// <summary>Moving pieces that hang on another: the right one on the right one, its left copy on that one's left copy.</summary>
        private static void AttachMoving(PlaneSpec spec, List<MeshData> meshes, Dictionary<string, int> indexByItem)
        {
            var next = indexByItem.Values.Concat(new[] { meshes.Count }).OrderBy(i => i).ToList();
            foreach (var id in spec.Fuselages.Select(f => f?.Id).Concat((spec.Shapes ?? new List<ShapeSpec>()).Select(s => s?.Id)))
            {
                if (id == null || !indexByItem.TryGetValue(id, out int at) || meshes[at].Motion?.AttachedTo is not string on) continue;
                int End(int start) => next.First(i => i > start);
                if (!indexByItem.TryGetValue(on, out int parent) || on == id) parent = -1;
                else if (meshes[parent].Motion == null) parent = -1;
                for (int i = at; i < End(at); i++)
                {
                    meshes[i].Motion!.AttachedTo = null;
                    meshes[i].Motion!.ParentMesh = parent < 0 ? (int?)null : System.Math.Min(parent + (i - at), End(parent) - 1);
                }
            }
            MotionDef.CheckParents(meshes);
        }

        private static void AddShapeBody(ShapeSpec s, MeshData mesh, AircraftDesign d, List<MeshData> meshes)
        {
            var body = FuselageLoft.MeasureMesh(mesh, meshes.Count);
            body.Name = mesh.Name;
            body.SourcePartId = s.SourcePartId;
            body.FrontalArea = FuselageLoft.ProjectedFrontalArea(mesh);
            meshes.Add(mesh);
            d.Fuselages.Add(body);
        }

        // ---------------------------------------------------------------- wings

        /// <summary>The panels (right side first, then the mirrored left twin) a wing item produces.</summary>
        /// <summary>A decal for the design: its up from <see cref="DecalSpec.RotationDeg"/> about its normal (0 = towards the sky, or
        /// the nose on a flat top or bottom).</summary>
        public static DecalDef MakeDecal(DecalSpec s)
        {
            var n = Vec3.FromArray(s.Normal ?? new double[] { 1, 0, 0 }).Normalized;
            if (n.Length < 1e-9) n = Vec3.Right;
            var refUp = System.Math.Abs(n.Y) < 0.9 ? Vec3.Up : Vec3.Forward;
            var up = (refUp - n * Vec3.Dot(refUp, n)).Normalized;
            double a = s.RotationDeg * Deg;
            // Turned about the normal (Rodrigues; up is across the normal).
            up = (up * System.Math.Cos(a) + Vec3.Cross(n, up) * System.Math.Sin(a)).Normalized;
            return new DecalDef
            {
                Name = string.IsNullOrWhiteSpace(s.Name) ? "Decal" : s.Name, Image = s.Image, Position = Copy(s.Position), Normal = n.ToArray(), Up = up.ToArray(),
                WidthM = Clamp(s.WidthM, 0.02, 30), HeightM = Clamp(s.HeightM, 0.02, 30), DepthM = Clamp(s.DepthM, 0.02, 5),
                Opacity = Clamp(s.Opacity, 0, 1), FlipX = s.FlipX,
            };
        }

        public static List<WingPanel> BuildWing(WingSpec w, List<BuilderNote>? notes = null)
        {
            notes ??= new List<BuilderNote>();
            var right = w.Kind == WingSpec.PanelsKind ? TransformPanels(w) : ParametricPanels(w, notes);
            if (Mat(w.MaterialId) is int wm) foreach (var p in right) p.Material = wm;
            // A swing wing: every panel of it turns about the same pivot (by default a third of the root chord back from its
            // leading edge).
            if (w.Swing != null && !w.Vertical && w.Swing.SweptDeg > 0)
            {
                var sw = w.Swing.Clone();
                if (sw.Pivot == null || sw.Pivot.Length != 3 || sw.Pivot.All(v => v == 0))
                {
                    var r = w.Root ?? new double[3];
                    sw.Pivot = new[] { r[0], r[1], r[2] - System.Math.Max(0.05, w.RootChord) / 3 };
                }
                sw.SweptDeg = Clamp(sw.SweptDeg, 0, 80);
                sw.Mode = sw.Mode == SwingDef.Manual ? SwingDef.Manual : SwingDef.Auto;
                foreach (var p in right) p.Swing = sw.Clone();
            }
            else if (w.Fold != null && w.Kind == WingSpec.WingKind && !w.Vertical && right[0].Inputs.Count == 0)
            {
                if (WingStations.Has(w)) right[WingStations.Cuts(w, Planform(w)).FindIndex(c => c.Hinge)].FoldDeg = WingFold.SafeAngle(w.Fold.AngleDeg);
                else
                {
                    var (inner, outer) = WingFold.Split(right[0], w.Fold.At, w.Fold.AngleDeg);
                    right = new List<WingPanel> { inner, outer };
                }
            }
            // A tilting wing, or its outer part (TiltRotors.Place gives it the propellers' pivot).
            else if (w.TiltFrom is double from && w.Kind == WingSpec.WingKind && !w.Vertical && right[0].Inputs.Count == 0)
            {
                if (from >= 0.05)
                {
                    var (inner, outer) = WingFold.Split(right[0], from, 90);
                    outer.FoldDeg = null;
                    right = new List<WingPanel> { inner, outer };
                }
                right[right.Count - 1].TiltPivot = new double[3];
            }
            var result = new List<WingPanel>();
            double tol = w.Kind == WingSpec.PanelsKind ? FixedShapeTolerance : CentreTolerance;
            bool twin = w.Mirror && right.SelectMany(Corners).Any(p => System.Math.Abs(p.X) > tol);
            foreach (var p in right)
            {
                if (twin && w.Kind == WingSpec.WingKind) p.Name = w.Name + " (right)";
                p.ItemId = w.Id; p.Side = twin ? 1 : 0;
                result.Add(p);
            }
            if (twin)
                foreach (var p in right)
                {
                    var left = MirrorPanel(p, w.Kind == WingSpec.WingKind ? w.Name + " (left)" : p.Name + " (left)");
                    if (w.Kind == WingSpec.WingKind)
                    {
                        PaintUnwrap.Move(left.Paint, w.PaintArea?.Right, w.PaintArea?.Left);
                        foreach (var s in left.Surfaces) PaintUnwrap.Move(s.Paint, w.PaintArea?.Right, w.PaintArea?.Left);
                    }
                    left.ItemId = w.Id; left.Side = -1;
                    result.Add(left);
                }
            return result;
        }

        private static IEnumerable<Vec3> Corners(WingPanel p)
        {
            yield return Vec3.FromArray(p.RootLeading); yield return Vec3.FromArray(p.RootTrailing);
            yield return Vec3.FromArray(p.TipLeading); yield return Vec3.FromArray(p.TipTrailing);
        }

        private const double Deg = System.Math.PI / 180;

        /// <summary>Leading-edge and trailing-edge lines of a wing item (aircraft space) and its lift direction.</summary>
        public static (Vec3 rootLE, Vec3 rootTE, Vec3 tipLE, Vec3 tipTE, Vec3 up) Planform(WingSpec w)
        {
            double span = System.Math.Max(0.05, w.Span);
            double rc = System.Math.Max(0.05, w.RootChord), tc = System.Math.Max(0.02, w.TipChord);
            double theta = (w.Vertical ? 90 - w.DihedralDeg : w.DihedralDeg) * Deg;
            var spanDir = new Vec3(System.Math.Cos(theta), System.Math.Sin(theta), 0);
            var u0 = new Vec3(-System.Math.Sin(theta), System.Math.Cos(theta), 0);
            var c0 = new Vec3(0, 0, -1);
            double inc = w.IncidenceDeg * Deg;
            var chordDir = c0 * System.Math.Cos(inc) - u0 * System.Math.Sin(inc);
            var up = (u0 * System.Math.Cos(inc) + c0 * System.Math.Sin(inc)).Normalized;
            var rootLE = Vec3.FromArray(w.Root ?? new double[3]);
            var tipLE = rootLE + spanDir * span + new Vec3(0, 0, -span * System.Math.Tan(Clamp(w.SweepDeg, -80, 80) * Deg));
            var tipChordDir = chordDir;
            if (w.TwistDeg != 0)
            {
                double it = (w.IncidenceDeg + Clamp(w.TwistDeg, -30, 30)) * Deg;
                tipChordDir = c0 * System.Math.Cos(it) - u0 * System.Math.Sin(it);
            }
            return (rootLE, rootLE + chordDir * rc, tipLE, tipLE + tipChordDir * tc, up);
        }

        /// <summary>Slats always sit on the leading edge; other surfaces where their Edge says.</summary>
        public static bool IsLeadingSurface(SurfaceSpec s) => s.Type == "slat" || s.Edge == "leading";

        private static List<(SurfaceSpec spec, double s0, double s1, double c)> Strips(WingSpec w, IEnumerable<SurfaceSpec> surfaces, List<BuilderNote> notes)
        {
            // Sorted along the span, overlaps trimmed, unknown types dropped.
            var segs = new List<(SurfaceSpec spec, double s0, double s1, double c)>();
            foreach (var s in surfaces)
            {
                double a = Clamp(System.Math.Min(s.FromPct, s.ToPct), 0, 100) / 100, b = Clamp(System.Math.Max(s.FromPct, s.ToPct), 0, 100) / 100;
                double c = Clamp(s.ChordPct, 5, 60) / 100;
                if (b - a < 0.005) continue;
                segs.Add((s, a, b, c));
            }
            segs = segs.OrderBy(s => s.s0).ToList();
            // Trim each strip against the furthest end reached so far (not just the previous strip, which may be shorter).
            int furthest = 0;
            for (int i = 1; i < segs.Count; i++)
            {
                double end = segs[furthest].s1;
                if (segs[i].s0 < end - 1e-9)
                {
                    notes.Add(new BuilderNote { Level = "note", ItemId = w.Id, Message = segs[i].s1 <= end + 1e-9
                        ? $"Two control surfaces overlap on \"{w.Name}\"; the {Label(segs[i].spec.Type)} lies inside the {Label(segs[furthest].spec.Type)}, so it was left out."
                        : $"Two control surfaces overlap on \"{w.Name}\"; the {Label(segs[i].spec.Type)} was shortened to start where the {Label(segs[furthest].spec.Type)} ends." });
                    segs[i] = (segs[i].spec, end, System.Math.Max(end, segs[i].s1), segs[i].c);
                }
                if (segs[i].s1 > segs[furthest].s1) furthest = i;
            }
            return segs.Where(s => s.s1 - s.s0 >= 0.005).ToList();
        }

        /// <summary>A wing item's panels, root to tip: one, or one for each stretch between its points (<see cref="WingStations"/>).</summary>
        private static List<WingPanel> ParametricPanels(WingSpec w, List<BuilderNote> notes)
        {
            var plan = Planform(w); var (rl, rt, tl, tt, wingUp) = plan;
            if (w.Kind == WingSpec.WingKind && w.Stations != null && w.Stations.Count > 0 && !WingStations.Has(w))
                notes.Add(new BuilderNote { Level = "note", ItemId = w.Id, Message = $"\"{w.Name}\" moves in one piece, so the points along it don't count: it runs straight from root to tip." });
            var cuts = WingStations.Cuts(w, plan);
            if (w.Span < 0.05 || w.RootChord < 0.05)
                notes.Add(new BuilderNote { Level = "warning", ItemId = w.Id, Message = $"\"{w.Name}\" is very small; give it a span and chord of at least a few centimetres." });

            var used = w.Surfaces.Where(s => s != null && s.Type != "none").ToList();
            var segs = Strips(w, used.Where(s => !IsLeadingSurface(s)), notes);
            var lead = Strips(w, used.Where(IsLeadingSurface), notes);

            double cmax = segs.Count > 0 ? segs.Max(s => s.c) : 0;
            double lmax = lead.Count > 0 ? lead.Max(s => s.c) : 0;
            if (lmax + cmax > 0.9)
            {
                // Leading and trailing strips together may take at most 90 % of the chord.
                double f = (0.9 - cmax) / lmax;
                lead = lead.Select(s => (s.spec, s.s0, s.s1, s.c * f)).ToList();
                lmax = 0.9 - cmax;
                notes.Add(new BuilderNote { Level = "note", ItemId = w.Id, Message = $"The leading-edge strips on \"{w.Name}\" were made narrower so the surfaces leave a tenth of the chord fixed." });
            }
            double fp = 1 - cmax;
            var area = PaintUnwrap.IsArea(w.PaintArea?.Right) ? w.PaintArea!.Right : null;
            double? whole = null;
            if (WingStations.Has(w) && cuts.Count > 2)
            {
                double all = 0, wide = 0;
                for (int i = 0; i + 1 < cuts.Count; i++)
                {
                    all += DesignStats.QuadArea(cuts[i].Lead.ToArray(), cuts[i].Trail.ToArray(), cuts[i + 1].Trail.ToArray(), cuts[i + 1].Lead.ToArray());
                    wide += Vec3.Distance((cuts[i].Lead + cuts[i].Trail) / 2, (cuts[i + 1].Lead + cuts[i + 1].Trail) / 2);
                }
                if (wide > 0.05) whole = all / wide;
            }
            return Enumerable.Range(0, cuts.Count - 1).Select(Stretch).ToList();

            WingPanel Stretch(int at)
            {
                WingStations.Cut near = cuts[at], far = cuts[at + 1]; double from = near.S, to = far.S; bool one = cuts.Count == 2; var up = one ? wingUp : WingStations.Up(w, near, far);
                Vec3 P(double s, double f) { double t = (s - from) / (to - from); return Vec3.Lerp(Vec3.Lerp(near.Lead, far.Lead, t), Vec3.Lerp(near.Trail, far.Trail, t), f); }
                var panel = new WingPanel
                {
                    Name = w.Name, WholeChordM = whole,
                    RootLeading = (lmax > 0 ? P(from, lmax) : near.Lead).ToArray(), RootTrailing = P(from, fp).ToArray(),
                    TipLeading = (lmax > 0 ? P(to, lmax) : far.Lead).ToArray(), TipTrailing = P(to, fp).ToArray(),
                    Up = up.ToArray(),
                    RootTwistDeg = near.Twist, TipTwistDeg = far.Twist,
                    ThicknessRatio = one ? Clamp(w.ThicknessRatio, 0.02, 0.3) : near.Thick, Section = one ? WingSection.Of(w.Section) : WingStations.Between(w.Section, near, far),
                    Paint = area == null ? null : PaintUnwrap.Wing(area, from, to, lmax, fp),
                };
                double midX = (rl.X + tl.X) / 2;

                SurfaceDef Strip(double s0, double s1, double f0, double f1, string edge = "trailing") => new SurfaceDef
                {
                    Role = "fixed", Edge = edge,
                    RootLeading = P(s0, f0).ToArray(), RootTrailing = P(s0, f1).ToArray(),
                    TipLeading = P(s1, f0).ToArray(), TipTrailing = P(s1, f1).ToArray(),
                    Paint = area == null ? null : PaintUnwrap.Wing(area, s0, s1, f0, f1),
                };

                // The part of a control surface that lies on this stretch.
                IEnumerable<(SurfaceSpec spec, double s0, double s1, double c)> Here(IEnumerable<(SurfaceSpec spec, double s0, double s1, double c)> all)
                    => all.Select(s => (s.spec, System.Math.Max(s.s0, from), System.Math.Min(s.s1, to), s.c)).Where(s => s.Item3 - s.Item2 >= WingStations.Least);

                double covered = from;
                foreach (var s in Here(segs))
                {
                    if (cmax > 0 && s.s0 > covered + 1e-6) panel.Surfaces.Add(Strip(covered, s.s0, fp, 1));
                    if (s.c < cmax - 1e-9) panel.Surfaces.Add(Strip(s.s0, s.s1, fp, 1 - s.c));
                    var surf = Strip(s.s0, s.s1, 1 - s.c, 1); surf.ItemId = s.spec.Id;
                    ApplyRole(surf, s.spec, midX, up);
                    panel.Surfaces.Add(surf);
                    covered = s.s1;
                }
                if (cmax > 0 && covered < to - 1e-6) panel.Surfaces.Add(Strip(covered, to, fp, 1));

                covered = from;
                foreach (var s in Here(lead))
                {
                    if (s.s0 > covered + 1e-6) panel.Surfaces.Add(Strip(covered, s.s0, 0, lmax, "leading"));
                    if (s.c < lmax - 1e-9) panel.Surfaces.Add(Strip(s.s0, s.s1, s.c, lmax, "leading"));
                    var surf = Strip(s.s0, s.s1, 0, s.c, "leading"); surf.ItemId = s.spec.Id;
                    ApplyRole(surf, s.spec, midX, up);
                    panel.Surfaces.Add(surf);
                    covered = s.s1;
                }
                if (lmax > 0 && covered < to - 1e-6) panel.Surfaces.Add(Strip(covered, to, 0, lmax, "leading"));

                // An all-moving panel: the whole panel is the control, with the type's travel and inputs (and any overrides).
                if (w.Moving != null && !string.IsNullOrEmpty(w.Moving.Type) && w.Moving.Type != "none")
                {
                    var whole = new SurfaceDef();
                    ApplyRole(whole, w.Moving, midX, up);
                    panel.Inputs = whole.Inputs;
                    panel.MinDeg = whole.MinDeg;
                    panel.MaxDeg = whole.MaxDeg;
                    panel.ServoDegPerSec = whole.ServoDegPerSec;
                    if (panel.Inputs.Count == 0)
                        notes.Add(new BuilderNote { Level = "note", ItemId = w.Id, Message = $"\"{w.Name}\" is set to move as a whole but has no inputs, so it stays still." });
                }
                return panel;
            }
        }

        private static string Label(string type) => type == "elevon" ? "elevon" : type;

        /// <summary>A surface's role from its type, then the player's travel, servo and input overrides.</summary>
        public static void ApplyRole(SurfaceDef d, SurfaceSpec s, double panelMidX, Vec3 up)
        {
            ApplyRole(d, s.Type, panelMidX, up);
            if (s.MinDeg.HasValue) d.MinDeg = s.MinDeg.Value;
            if (s.MaxDeg.HasValue) d.MaxDeg = s.MaxDeg.Value;
            if (s.ServoDegPerSec.HasValue) d.ServoDegPerSec = System.Math.Max(1, s.ServoDegPerSec.Value);
            if (s.Inputs != null)
                d.Inputs = s.Inputs.Where(i => i != null && !string.IsNullOrWhiteSpace(i.Axis))
                    .Select(i => new InputLink { Axis = i.Axis, Gain = panelMidX < 0 && MirrorsGain(i.Axis) ? -i.Gain : i.Gain }).ToList();
        }

        /// <summary>Sets a surface's role, travel and inputs. Gains follow the convention seen in Flyout files:
        /// the right aileron has a negative roll gain, elevators a positive pitch gain, and a rudder's yaw gain has the
        /// opposite sign to its panel's sideways lift direction.</summary>
        public static void ApplyRole(SurfaceDef s, string type, double panelMidX, Vec3 up)
        {
            double rollSign = panelMidX >= 0 ? -1 : 1;
            double yawSign = up.X > 1e-6 ? -1 : 1;
            s.Inputs.Clear();
            switch (type)
            {
                case "aileron":
                    s.Role = "aileron"; s.MinDeg = -20; s.MaxDeg = 20;
                    s.Inputs.Add(new InputLink { Axis = "roll", Gain = 20 * rollSign });
                    break;
                case "elevator":
                    s.Role = "elevator"; s.MinDeg = -20; s.MaxDeg = 20;
                    s.Inputs.Add(new InputLink { Axis = "pitch", Gain = 20 });
                    break;
                case "rudder":
                    s.Role = "rudder"; s.MinDeg = -20; s.MaxDeg = 20;
                    s.Inputs.Add(new InputLink { Axis = "yaw", Gain = 20 * yawSign });
                    break;
                case "flap":
                    s.Role = "flap"; s.MinDeg = 0; s.MaxDeg = 30;
                    s.Inputs.Add(new InputLink { Axis = "flaps", Gain = 30 });
                    break;
                case "elevon":
                    s.Role = "elevon"; s.MinDeg = -25; s.MaxDeg = 25;
                    s.Inputs.Add(new InputLink { Axis = "pitch", Gain = 20 });
                    s.Inputs.Add(new InputLink { Axis = "roll", Gain = 20 * rollSign });
                    break;
                case "flaperon":
                    s.Role = "flaperon"; s.MinDeg = -20; s.MaxDeg = 30;
                    s.Inputs.Add(new InputLink { Axis = "roll", Gain = 20 * rollSign });
                    s.Inputs.Add(new InputLink { Axis = "flaps", Gain = 30 });
                    break;
                case "ruddervator":
                    s.Role = "ruddervator"; s.MinDeg = -20; s.MaxDeg = 20;
                    s.Inputs.Add(new InputLink { Axis = "pitch", Gain = 20 });
                    s.Inputs.Add(new InputLink { Axis = "yaw", Gain = 20 * yawSign });
                    break;
                case "airbrake":
                    s.Role = "airbrake"; s.MinDeg = 0; s.MaxDeg = 60;
                    s.Inputs.Add(new InputLink { Axis = "brake", Gain = 60 });
                    break;
                case "split-rudder":
                    // Opens (each half up to 45°) on the side the plane yaws towards; which side opens comes from where it sits.
                    s.Role = "split-rudder"; s.MinDeg = 0; s.MaxDeg = 45;
                    s.Inputs.Add(new InputLink { Axis = "yaw", Gain = 45 * yawSign });
                    break;
                case "slat":
                    s.Role = "slat"; s.MinDeg = 0; s.MaxDeg = 25;
                    s.Inputs.Add(new InputLink { Axis = "flaps", Gain = 25 });
                    break;
                default:
                    s.Role = "fixed"; s.MinDeg = 0; s.MaxDeg = 0;
                    break;
            }
            s.ServoDegPerSec = type == "flap" || type == "slat" ? 20 : type == "airbrake" ? 45 : 90;
        }

        private static SwingDef? SwingAt(SwingDef? s, System.Func<double[], double[]> move)
        {
            if (s == null) return null;
            var c = s.Clone();
            c.Pivot = move(c.Pivot);
            return c;
        }

        private static List<WingPanel> TransformPanels(WingSpec w)
        {
            var pts = w.Panels.SelectMany(Corners).ToList();
            var pivot = pts.Count > 0 ? pts.Aggregate(Vec3.Zero, (a, b) => a + b) / pts.Count : Vec3.Zero;
            double scale = w.Scale > 0 ? w.Scale : 1;
            var offset = Vec3.FromArray(w.Offset ?? new double[3]);
            double[] T(double[] p) => (pivot + (Vec3.FromArray(p) - pivot) * scale + offset).ToArray();
            return w.Panels.Select(p => new WingPanel
            {
                Name = p.Name, SourcePartId = p.SourcePartId,
                RootLeading = T(p.RootLeading), RootTrailing = T(p.RootTrailing), TipLeading = T(p.TipLeading), TipTrailing = T(p.TipTrailing),
                Up = Copy(p.Up), RootTwistDeg = p.RootTwistDeg, TipTwistDeg = p.TipTwistDeg,
                ThicknessRaw = p.ThicknessRaw, ThicknessRatio = p.ThicknessRatio, Section = WingSection.Of(w.Section) ?? WingSection.Copy(p.Section), FuelTank = p.FuelTank, HoldsG = p.HoldsG, Material = p.Material, Paint = PaintPatch.Copy(p.Paint),
                Inputs = (p.Inputs ?? new List<InputLink>()).Select(i => new InputLink { Axis = i.Axis, Gain = i.Gain }).ToList(),
                MinDeg = p.MinDeg, MaxDeg = p.MaxDeg, ServoDegPerSec = p.ServoDegPerSec,
                Surfaces = p.Surfaces.Select(s => new SurfaceDef
                {
                    SourcePartId = s.SourcePartId, Role = s.Role, Edge = s.Edge,
                    RootLeading = T(s.RootLeading), RootTrailing = T(s.RootTrailing), TipLeading = T(s.TipLeading), TipTrailing = T(s.TipTrailing),
                    MinDeg = s.MinDeg, MaxDeg = s.MaxDeg, ServoDegPerSec = s.ServoDegPerSec, Material = s.Material, Paint = PaintPatch.Copy(s.Paint),
                    Inputs = s.Inputs.Select(i => new InputLink { Axis = i.Axis, Gain = i.Gain }).ToList(),
                }).ToList(),
                FoldDeg = p.FoldDeg, TiltPivot = (double[]?)p.TiltPivot?.Clone(), Swing = SwingAt(p.Swing, T),
            }).ToList();
        }

        /// <summary>The left twin of a panel: x reflected, lift direction reflected, roll and yaw gains reversed.</summary>
        public static WingPanel MirrorPanel(WingPanel p, string name)
        {
            return new WingPanel
            {
                Name = name, SourcePartId = p.SourcePartId,
                RootLeading = MirrorPoint(p.RootLeading), RootTrailing = MirrorPoint(p.RootTrailing),
                TipLeading = MirrorPoint(p.TipLeading), TipTrailing = MirrorPoint(p.TipTrailing),
                Up = MirrorPoint(p.Up), RootTwistDeg = p.RootTwistDeg, TipTwistDeg = p.TipTwistDeg,
                ThicknessRaw = p.ThicknessRaw, ThicknessRatio = p.ThicknessRatio, Section = WingSection.Copy(p.Section), FuelTank = p.FuelTank, HoldsG = p.HoldsG, Material = p.Material, Paint = PaintPatch.Copy(p.Paint),
                Inputs = (p.Inputs ?? new List<InputLink>()).Select(i => new InputLink { Axis = i.Axis, Gain = MirrorsGain(i.Axis) ? -i.Gain : i.Gain }).ToList(),
                MinDeg = p.MinDeg, MaxDeg = p.MaxDeg, ServoDegPerSec = p.ServoDegPerSec, FoldDeg = p.FoldDeg, TiltPivot = p.TiltPivot == null ? null : MirrorPoint(p.TiltPivot),
                Swing = p.Swing == null ? null : new SwingDef { Pivot = MirrorPoint(p.Swing.Pivot), SweptDeg = p.Swing.SweptDeg, Mode = p.Swing.Mode, ForwardMach = p.Swing.ForwardMach, SweptMach = p.Swing.SweptMach },
                Surfaces = p.Surfaces.Select(s => new SurfaceDef
                {
                    SourcePartId = s.SourcePartId, ItemId = s.ItemId, Role = s.Role, Edge = s.Edge,
                    RootLeading = MirrorPoint(s.RootLeading), RootTrailing = MirrorPoint(s.RootTrailing),
                    TipLeading = MirrorPoint(s.TipLeading), TipTrailing = MirrorPoint(s.TipTrailing),
                    MinDeg = s.MinDeg, MaxDeg = s.MaxDeg, ServoDegPerSec = s.ServoDegPerSec, Material = s.Material, Paint = PaintPatch.Copy(s.Paint),
                    Inputs = s.Inputs.Select(i => new InputLink { Axis = i.Axis, Gain = MirrorsGain(i.Axis) ? -i.Gain : i.Gain }).ToList(),
                }).ToList(),
            };
        }

        /// <summary>Roll and yaw reverse on the other side of the plane; pitch, flaps and brakes don't.</summary>
        public static bool MirrorsGain(string axis) => axis == "roll" || axis == "yaw";

        // ---------------------------------------------------------------- engines and helpers

        /// <summary>True when an engine drives a propeller (its variant wins over its type).</summary>
        public static bool IsProp(EngineSpec e)
            => e.Variant != null ? e.Variant == "piston" || e.Variant == "turboprop" || e.Variant == "electric" : e.Type == EngineSpec.Prop;

        /// <summary>The design's engine type: the variant's, else the converted type, else from Type.</summary>
        public static string DesignEngineType(EngineSpec e)
        {
            switch (e.Variant)
            {
                case "turbofan": return "turbofan";
                case "turbojet": return "turbojet";
                case "ramjet": return Physics.EngineCurves.Ramjet;
                case "rocket": return Physics.EngineCurves.Rocket;
                case "piston": return "piston-prop";
                case "turboprop": return "turboprop";
                case "electric": return "electric-prop";
                case "turboshaft": return "turboshaft";
            }
            if (e.Type == EngineSpec.Shaft) return "turboshaft";
            return e.SourceType ?? (e.Type == EngineSpec.Prop ? "piston-prop" : "turbojet");
        }

        /// <summary>A builder rotor as the design's rotor: the axis from the tilt (main) or the push side (tail), numbers kept sane.</summary>
        public static RotorDef MakeRotor(RotorSpec s, List<BuilderNote> notes, PlaneSpec? plane = null)
        {
            string role = RotorDef.Roles.Contains(s.Role) ? s.Role : RotorDef.Main;
            bool main = role == RotorDef.Main;
            double Clamp(double v, double lo, double hi, string what)
            {
                double c = double.IsNaN(v) ? lo : System.Math.Max(lo, System.Math.Min(hi, v));
                if (System.Math.Abs(c - v) > 1e-9)
                    notes.Add(new BuilderNote { Level = "note", ItemId = s.Id, Message = $"\"{s.Name}\": {what} was kept between {lo:0.##} and {hi:0.##}." });
                return c;
            }
            double tilt = Clamp(main ? s.TiltDeg : 0, -15, 15, "the mast tilt") * System.Math.PI / 180;
            return new RotorDef
            {
                Role = role,
                Title = string.IsNullOrWhiteSpace(s.Name) ? null : s.Name.Trim(),
                Position = Copy(s.Position ?? new double[3]),
                // z is forward: a mast tilted forward leans its top towards +z.
                Axis = main ? new[] { 0, System.Math.Round(System.Math.Cos(tilt), 6), System.Math.Round(System.Math.Sin(tilt), 6) } : new double[] { s.PushLeft ? -1 : 1, 0, 0 },
                RadiusM = Clamp(s.RadiusM, main ? 1 : 0.2, main ? 20 : role == RotorDef.Notar ? 1.5 : 4, "the radius"),
                Blades = (int)Clamp(s.Blades, 2, role == RotorDef.Fan ? 13 : 8, "the blade count"),
                ChordM = Clamp(s.ChordM, 0.05, 1.5, "the blade chord"),
                Rpm = Clamp(s.Rpm, main ? 100 : 400, main ? 800 : 8000, "the RPM"),
                Direction = s.Direction == "cw" ? "cw" : "ccw",
                CollectiveMaxDeg = Clamp(s.CollectiveMaxDeg, 2, 25, "the collective range"),
                CyclicDeg = Clamp(s.CyclicDeg, 2, 20, "the cyclic range"),
                Look = LookOf(s, plane),
            };
        }

        /// <summary>A rotor's look with its blades in the material picked for them.</summary>
        private static RotorLook? LookOf(RotorSpec s, PlaneSpec? plane)
        {
            var c = s.Material == null ? null : plane?.Materials?.FirstOrDefault(m => m.Id == s.Material)?.Color;
            if (s.Look == null && c == null) return null;
            var l = s.Look ?? new RotorLook();
            return new RotorLook { Head = l.Head, Fairing = l.Fairing, RootCutPct = l.RootCutPct, TipChordPct = l.TipChordPct, Tip = l.Tip, DroopDeg = l.DroopDeg, StartDeg = l.StartDeg, BladeColor = (l.BladeColor ?? c)?.ToArray(), TipColor = l.TipColor?.ToArray() };
        }

        /// <summary>
        /// Dry static thrust (N) of a jet from its size and turbine temperature, fitted to the Jumo 004B (0.74 m, 1050 K,
        /// 8.8 kN) and the AL-31F (1.28 m, 1665 K, 76 kN): 0.1697 A (tt4 - 300)^1.766 with A the face area (m²). The same rule
        /// the Flyout converter uses.
        /// </summary>
        public static double JetThrustN(double diameterM, double turbineTempK)
        {
            double r = System.Math.Max(0, diameterM) / 2;
            return 0.1697 * System.Math.PI * r * r * System.Math.Pow(System.Math.Max(0, turbineTempK - 300), 1.766);
        }

        /// <summary>The engine a spec stands for, at the origin.</summary>
        public static EngineDef EngineOf(EngineSpec e) => MakeEngine(e, new double[3]);

        private static EngineDef MakeEngine(EngineSpec e, double[] pos)
        {
            bool prop = IsProp(e);
            var def = new EngineDef
            {
                SourcePartId = e.SourcePartId,
                Type = DesignEngineType(e),
                Title = string.IsNullOrWhiteSpace(e.Title) ? e.Name : e.Title,
                Position = pos,
                ThrustDirection = new double[] { 0, 0, 1 },
                Estimated = e.Estimated,
            };
            if (def.Type == "turboshaft")
            {
                // Drives the rotors through the transmission; no thrust of its own.
                def.PowerKw = System.Math.Max(0, e.PowerKw);
                def.MaxThrustN = 0;
                return def;
            }
            if (e.Hover == true) def.Hover = true;
            if (!prop) { def.VectoringDeg = e.VectoringDeg; def.VectoringYaw = e.VectoringDeg > 0 && e.VectoringYaw == true ? true : (bool?)null; }
            if (prop && e.PropDesign != null)
            {
                // The kind of engine is the design's, whatever was picked before.
                var made = Engines.PropEngine.For(e.PropDesign);
                def.PropDesign = made.D; def.Type = made.D.Kind == Engines.PropDesign.Turboprop ? "turboprop" : made.D.Kind == Engines.PropDesign.Electric ? "electric-prop" : "piston-prop";
                def.PowerKw = System.Math.Round(made.PowerKw, 1); def.PropDiameterM = made.D.PropM; def.MaxThrustN = System.Math.Round(made.ThrustN); def.DiameterM = System.Math.Round(made.WidthM, 3);
            }
            else if (prop)
            {
                def.PowerKw = System.Math.Max(0, e.PowerKw);
                def.PropDiameterM = e.PropDiameterM > 0 ? e.PropDiameterM : (double?)null;
                def.MaxThrustN = System.Math.Round(PropThrustN(e.PowerKw, e.PropDiameterM));
            }
            else if (def.Type == Physics.EngineCurves.Rocket)
            {
                var made = new Engines.RocketEngine(e.RocketDesign ?? new Engines.RocketDesign());
                def.RocketDesign = made.D; def.DiameterM = System.Math.Round(made.WidthM, 3); def.MaxThrustN = System.Math.Round(made.ThrustN(0));
            }
            else if (e.RamDesign != null && def.Type == Physics.EngineCurves.Ramjet)
            {
                var made = new Engines.RamEngine(e.RamDesign);
                def.RamDesign = made.D; def.DiameterM = System.Math.Round(made.WidthM, 3); def.MaxThrustN = System.Math.Round(made.BestN);
            }
            else if (e.Design != null && def.Type != Physics.EngineCurves.Ramjet)
            {
                var made = Engines.JetEngine.For(e.Design);
                def.Design = made.Design; def.DiameterM = System.Math.Round(made.WidthM, 3);
                def.MaxThrustN = System.Math.Round(made.Ground.ThrustN); def.AfterburnerThrustN = System.Math.Round(made.GroundWet?.ThrustN ?? 0);
            }
            else if (e.Sizing == EngineSpec.SizingDesigned)
            {
                def.DiameterM = System.Math.Max(0, e.DiameterM);
                double dry = JetThrustN(e.DiameterM, e.TurbineTempK);
                def.MaxThrustN = System.Math.Round(dry);
                def.AfterburnerThrustN = def.Type != Physics.EngineCurves.Ramjet && e.Afterburner ? System.Math.Round(dry * 1.55) : 0;
            }
            else
            {
                def.DiameterM = System.Math.Max(0, e.DiameterM);
                def.MaxThrustN = System.Math.Max(0, e.ThrustKn) * 1000;
                def.AfterburnerThrustN = def.Type != Physics.EngineCurves.Ramjet && e.AfterburnerKn > e.ThrustKn ? e.AfterburnerKn * 1000 : 0;
            }
            return def;
        }

        /// <summary>Static thrust of a propeller from power and diameter (momentum theory, 75 % efficient).
        /// The same formula the Flyout converter uses, so built and converted planes compare fairly.</summary>
        public static double PropThrustN(double powerKw, double diameterM)
        {
            double powerW = System.Math.Max(0, powerKw) * 1000;
            if (diameterM <= 0) return powerW / 40;
            return System.Math.Pow(0.75 * powerW, 2.0 / 3) * System.Math.Pow(2 * FlightModelDensity * System.Math.PI * diameterM * diameterM / 4, 1.0 / 3);
        }

        private const double FlightModelDensity = 1.225;

        private static IEnumerable<(double[] pos, bool mirrored)> Placements(double[] position, bool mirror)
        {
            var p = Copy(position);
            yield return (p, false);
            if (mirror && System.Math.Abs(p[0]) > CentreTolerance) yield return (MirrorPoint(p), true);
        }

        public static double[] MirrorPoint(double[] p) => new[] { -p[0], p[1], p[2] };

        /// <summary>A rotation reflected across x = 0.</summary>
        public static double[] MirrorRotation(double[] q)
        {
            var c = Copy(q, 4);
            return new[] { c[0], -c[1], -c[2], c[3] };
        }

        internal static double[] Copy(double[]? a, int n = 3)
        {
            var r = new double[n];
            if (a != null) Array.Copy(a, r, System.Math.Min(n, a.Length));
            if (n == 4 && (a == null || a.Length < 4)) r[3] = 1;
            return r;
        }

        internal static double Clamp(double v, double lo, double hi) => double.IsNaN(v) ? lo : System.Math.Max(lo, System.Math.Min(hi, v));
    }
}
