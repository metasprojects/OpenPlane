using System.Text;
using Newtonsoft.Json;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using OpenPlane.Core.Skin;

namespace OpenPlane.App.Api;

/// <summary>JSON for the web API: the same snake_case style as the .oplane file, without indentation.</summary>
public static class ApiJson
{
    public static readonly JsonSerializerSettings Settings = new()
    {
        ContractResolver = OplanePackage.Json.ContractResolver,
        NullValueHandling = NullValueHandling.Include,
        Formatting = Formatting.None,
        FloatFormatHandling = FloatFormatHandling.DefaultValue,
        Culture = System.Globalization.CultureInfo.InvariantCulture,
    };

    public static string Serialize(object? value) => JsonConvert.SerializeObject(value, Settings);

    public static IResult Ok(object? value, int status = 200)
        => Results.Content(Serialize(value), "application/json", Encoding.UTF8, status);

    public static IResult Error(string message, int status = 400)
        => Results.Content(Serialize(new { error = message }), "application/json", Encoding.UTF8, status);

    /// <summary>
    /// The request body in one memory stream, read no further than <paramref name="limit"/> bytes (the request's own size
    /// limit is raised to it first, for routes that take more than the server's default).
    /// </summary>
    public static async Task<MemoryStream> ReadBody(HttpRequest request, long limit, Func<Exception> tooBig)
    {
        var feature = request.HttpContext.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
        if (feature is { IsReadOnly: false }) feature.MaxRequestBodySize = limit;
        if (request.ContentLength > limit) throw tooBig();
        var ms = new MemoryStream(request.ContentLength is > 0 && request.ContentLength <= limit ? (int)request.ContentLength.Value : 0);
        var buffer = new byte[81920];
        int n;
        while ((n = await request.Body.ReadAsync(buffer)) > 0)
        {
            if (ms.Length + n > limit) { ms.Dispose(); throw tooBig(); }
            ms.Write(buffer, 0, n);
        }
        ms.Position = 0;
        return ms;
    }

    public static async Task<T> Body<T>(HttpRequest request) where T : class
    {
        using var reader = new StreamReader(request.Body, Encoding.UTF8);
        var text = await reader.ReadToEndAsync();
        if (string.IsNullOrWhiteSpace(text)) throw new Services.UserFacingException("The request was empty.");
        try { return JsonConvert.DeserializeObject<T>(text, Settings) ?? throw new Services.UserFacingException("The request was empty."); }
        catch (JsonException e) { throw new Services.UserFacingException("The request wasn't valid JSON: " + e.Message); }
    }

    public static object Report(ImportReport? report)
        => (report?.Items ?? new List<ReportItem>()).Select(i => new { level = i.Level.ToString().ToLowerInvariant(), message = i.Message }).ToList();

    public static object Game((double priceM, int rank) g) => new { price_m = g.priceM, rank = g.rank };

    public static object Seen(SignatureEstimate s) => new
    {
        front_m2 = s.FrontM2, side_m2 = s.SideM2, rear_m2 = s.RearM2, mean_m2 = s.MeanM2,
        front_km = s.FrontRangeKm, side_km = s.SideRangeKm, rear_km = s.RearRangeKm,
        stores_m2 = s.StoresM2, armed_front_km = s.ArmedFrontRangeKm, armed_side_km = s.ArmedSideRangeKm, armed_rear_km = s.ArmedRearRangeKm,
        bays_open_m2 = s.BaysOpenM2, gear_down_m2 = s.GearDownM2,
        level_m2 = s.ByDirection[1], front_causes = s.FrontCauses, heat = s.HeatFactor, visible_m = s.VisibleRangeM,
    };

    public static object Flight(FlightReport f) => new
    {
        empty_mass_kg = f.EmptyMassKg,
        fuel_mass_kg = f.FuelMassKg,
        gross_mass_kg = f.GrossMassKg,
        center_of_mass = f.CenterOfMass,
        neutral_point_z = f.NeutralPointZ,
        mean_chord_m = f.MeanChordM,
        static_margin_percent = f.StaticMarginPercent,
        empty_balance_z = f.EmptyBalanceZ,
        fuel_at = f.FuelAt,
        stability = f.Stability,
        wing_area_m2 = f.WingAreaM2,
        span_m = f.SpanM,
        aspect_ratio = f.AspectRatio,
        wing_loading_kg_m2 = f.WingLoadingKgM2,
        thrust_to_weight = f.ThrustToWeight,
        stall_speed_ms = f.StallSpeedMs, slowest_ms = f.SlowestMs,
        stall_speed_knots = f.StallSpeedKnots,
        // How hard the pitch controls can lift the nose against the plane's stability (null when it has no pitch control), and
        // the runway the game will want: the takeoff panel in the builder shows both.
        pitch_reach = double.IsInfinity(f.PitchReach) || double.IsNaN(f.PitchReach) ? (double?)null : System.Math.Round(f.PitchReach, 2),
        runway_needed_m = f.RunwayNeededM,
        on_propellers = f.OnPropellers,
        has_problems = f.HasProblems,
        checks = f.Checks.Select(c => new { level = c.Level.ToString().ToLowerInvariant(), message = c.Message }).ToList(),
        push = f.Push == null ? null : new { at = f.Push.At, way = f.Push.Way, newtons = f.Push.Newtons, above_m = f.Push.AboveM },
        mass_breakdown = f.MassBreakdown.Select(m => new { name = m.Name, kg = m.Kg, position = m.Position }).ToList(),
        // Top speed, climb, ceiling and turns (estimates; the builder's readouts and flight check show them).
        wetted_area_m2 = f.WettedAreaM2,
        performance = f.Performance,
        area = f.Area,
        hover = f.Hover,
        hover_nozzles = f.HoverNozzles,
        tilt_pivots = f.TiltPivots,
        sight = f.Sight is { } see ? new
        {
            over_nose_deg = see.OverNoseDeg, hud_clear = System.Math.Round(see.HudClear, 2), hud_behind = see.HudBehind, headroom_m = see.HeadroomM, sill_m = see.SillM,
            instruments = see.Instruments.Select(i => new { id = i.Id, name = i.Name, seen = i.Seen, why = i.Why }).ToList(),
        } : null,
        stock_cockpit = f.StockCockpit is { } sc ? new
        {
            rim = sc.Rim, screens = sc.Screens, sticks = sc.Sticks, out_m = System.Math.Round(sc.OutM, 3), fit_scale = sc.FitScale, panel_in_the_open = sc.PanelInTheOpen,
        } : null,
        cockpit_opening = f.CockpitOpening is { } o ? new
        {
            min = new[] { o.X0, o.Floor, o.Z0 }, max = new[] { o.X1, o.Top, o.Z1 },
            // Where it narrows with the glass: behind and ahead of these places, by so much a side for every metre.
            narrows = new[] { o.RearSlope > 0 ? o.ZRear : -1e6, o.FrontSlope > 0 ? o.ZFront : 1e6, o.RearSlope, o.FrontSlope },
            tub = new { vertices = o.Tub.Vertices, triangles = o.Tub.Triangles }, sill = new { vertices = o.Sill.Vertices, triangles = o.Sill.Triangles },
        } : null,
    };

    /// <summary>
    /// The weapon bays as the game cuts them (<see cref="WeaponBay.Cut"/>), for the builder's picture: which stations are in
    /// each, the opening, and its doors' seams, hinges and skin (corner by corner, a list for each colour; no material: the
    /// plane's paint; "places" are the corners' spots on the paint sheet, -1 where bare; "pictures" those on the material's own pictures). "doors" is false where there is too little skin under the stations to cut doors from.
    /// </summary>
    public static object? Bays(AircraftDesign d, List<MeshData> meshes)
    {
        if (!d.Hardpoints.Any(h => h.Internal)) return null;
        var skin = meshes.Where(m => m.Role != MeshData.Hover).ToList();
        return WeaponBay.Cut(d, skin).bays.Select(b => b.HasDoors ? new
        {
            stations = b.Stations, doors = true,
            min = new[] { b.X0, b.LeftHingeA[1] - 100, b.Z0 }, max = new[] { b.X1, b.Top, b.Z1 },
            outline = b.Outline(skin), middle = b.MiddleSeam(skin),
            left = Door(b.Left, b.LeftInside, b.LeftRibs, b.LeftHingeA, b.LeftHingeB), right = Door(b.Right, b.RightInside, b.RightRibs, b.RightHingeA, b.RightHingeB),
            inside = Corners(b.Inside, null), ribs = Corners(b.Ribs, null), rails = Corners(b.Rails, null), pipes = Corners(b.Pipes, null), between = Skin(b.Between), color = d.BayDoors?.Color,
        } : (object)new { stations = b.Stations, doors = false }).ToList();

        object Door(List<MeshData> parts, MeshData inner, MeshData ribs, double[] a, double[] b) => new { hinge = new[] { a, b }, inner = Corners(inner, null), ribs = Corners(ribs, null), skin = Skin(parts) };

        object Skin(List<MeshData> parts)
        {
            var colours = new SortedDictionary<int, (List<double> corners, List<double> places, List<double> pictures)>();
            foreach (var m in parts)
                foreach (var slot in m.TriangleMaterials.Distinct())
                {
                    int key = m.Materials != null && slot >= 0 && slot < m.Materials.Length ? m.Materials[slot] : -1;
                    if (!colours.TryGetValue(key, out var list)) colours[key] = list = (new List<double>(), new List<double>(), new List<double>());
                    list.corners.AddRange(Corners(m, slot));
                    for (int i = 0; i < m.Triangles.Length; i++)
                        if (m.TriangleMaterials[i / 3] == slot)
                            for (int k = 0; k < 2; k++)
                            {
                                list.places.Add(m.Uvs == null ? -1 : Math.Round(m.Uvs[m.Triangles[i] * 2 + k], 5));
                                list.pictures.Add(m.PictureUvs == null ? 0 : Math.Round(m.PictureUvs[m.Triangles[i] * 2 + k], 5));
                            }
                }
            return colours.Select(c => new { material = c.Key >= 0 && c.Key < d.Materials.Count ? d.Materials[c.Key] : null, c.Value.corners, places = c.Value.places.Any(x => x >= 0) ? c.Value.places : null, pictures = c.Value.pictures.Any(x => x != 0) ? c.Value.pictures : null });
        }
    }

    /// <summary>The corners of a mesh's triangles one after the other (of one material slot, or all of them).</summary>
    private static List<double> Corners(MeshData m, int? slot)
    {
        var list = new List<double>();
        for (int i = 0; i < m.Triangles.Length; i++)
        {
            if (slot.HasValue && m.TriangleMaterials[i / 3] != slot) continue;
            for (int k = 0; k < 3; k++) list.Add(Math.Round(m.Vertices[m.Triangles[i] * 3 + k], 4));
        }
        return list;
    }

    /// <summary>The pylons as the game makes them (<see cref="Pylon.For"/>): the station's place and the pylon round it, corner by corner, from that place.</summary>
    public static object Pylons(AircraftDesign d, List<MeshData> meshes) =>
        Pylon.For(d, meshes).Select((m, i) => (m, at: d.Hardpoints[i].Position)).Where(p => p.m != null)
            .Select(p => new { at = p.at, corners = Corners(p.m!, null).Select((v, k) => Math.Round(v - p.at[k % 3], 4)).ToList() }).ToList();

    /// <summary>Where each skid's two legs meet the body (<see cref="Skids.Tops"/>), as the game draws them.</summary>
    public static object SkidLegs(AircraftDesign d, List<MeshData> meshes) =>
        Skids.Tops(d, meshes).Select((t, i) => (t, at: d.Gear[i].Position)).Where(p => p.t != null)
            .Select(p => new { at = p.at, tops = p.t!.Select(v => v.Select(c => Math.Round(c, 4)).ToList()).ToList() }).ToList();

    /// <summary>Where the main rotors' masts, the turrets and a helicopter's wheel legs meet the skin (<see cref="Seats"/>), as the game has them.</summary>
    public static object OnSkin(AircraftDesign d, List<MeshData> meshes) => new
    {
        masts = d.Rotors.Where(r => r != null && r.Role == RotorDef.Main).Zip(Seats.Masts(d, meshes), (r, m) => (r, m)).Where(p => p.m != null)
            .Select(p => new { at = p.r.Position, foot = Math.Round(p.m!.FootY, 4), fairing = Math.Round(p.m.FairingM, 4) }).ToList(),
        turrets = Seats.Turrets(d, meshes).Select((y, i) => (y, at: d.Guns[i].Position)).Where(p => p.y != null).Select(p => new { p.at, y = Math.Round(p.y!.Value, 4) }).ToList(),
        legs = d.IsHelicopter() ? d.Gear.Where(g => !g.Skid).Select(g => (at: g.Position, top: Seats.LegTop(g, meshes))).Where(p => p.top != null)
            .Select(p => new { p.at, top = p.top!.Select(c => Math.Round(c, 4)).ToList() }).ToList() : [],
    };

    /// <summary>Request body for analyse/save: the editable plane and the id of its fixed meshes.</summary>
    public sealed class RadarRequest
    {
        public PlaneSpec Spec { get; set; } = new PlaneSpec();
        public string? MeshSet { get; set; }
        /// <summary>Where the radar stands: degrees from the nose (0 to 180) and up.</summary>
        public double Azimuth { get; set; }
        public double Elevation { get; set; }
    }

    public sealed class SpecRequest
    {
        public PlaneSpec Spec { get; set; } = new PlaneSpec();
        public string? MeshSet { get; set; }
        public string? PlaneId { get; set; }
        public bool IncludeDesign { get; set; }
        /// <summary>When the builder opened (or last saved) the file; saving refuses if the file changed since, unless <see cref="Force"/>.</summary>
        public DateTime? BaseModified { get; set; }
        public bool Force { get; set; }
    }
}
