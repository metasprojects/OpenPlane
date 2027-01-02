using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using OpenPlane.App.Api;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using Xunit;

namespace OpenPlane.App.Tests;

public class FlightJsonTests
{
    // Worked out for the game or for other numbers; the page shows none of these itself.
    private static readonly string[] NotShown = { "GameMarginPercent", "HoverLiftKg", "BoosterN", "MostLift", "ReachLift", "MainAspectRatio", "WingAero", "Munitions", "LoadedPitchReach", "WeaponsMoveBalanceM" };   // (own weapons go beside the flight numbers; the last two become a tip)

    [Fact]
    public void ThePageGetsEveryFlightNumber()
    {
        var made = DesignGenerator.Generate(Templates.Find("tiltrotor")!.Create());
        var json = JObject.Parse(JsonConvert.SerializeObject(ApiJson.Flight(FlightModel.Analyze(made.Design, made.Meshes))));
        var names = new SnakeCaseNamingStrategy();
        var missing = typeof(FlightReport).GetProperties().Select(p => p.Name).Where(n => !NotShown.Contains(n) && json[names.GetPropertyName(n, false)] == null).ToList();
        Assert.Empty(missing);
        Assert.Equal(2, ((JArray)json["tilt_pivots"]!).Count);
        // The builder's panel for the plane's own weapons reads these.
        var spec = Templates.StrikeFighter();
        var own = MunitionDef.Start(MunitionDef.Radar);
        own.Id = "mun1";
        spec.Munitions.Add(own);
        var whole = JObject.Parse(JsonConvert.SerializeObject(Endpoints.Analyze(spec, new List<MeshData>(), false), ApiJson.Settings));
        Assert.True((double)whole["munitions"]![0]!["range_km"]! > 1);
        Assert.NotNull(whole["flight"]!["area"]!["max_area_m2"]);
    }

    [Fact]
    public void TheFlightComputersAngleLimitSetsTheSlowestSpeed()
    {
        static FlightReport Of(double limit) { var spec = Templates.Find("fighter")!.Create(); (spec.Handling ??= new OpenPlane.Core.Design.HandlingDef()).AoaLimitDeg = limit; var made = DesignGenerator.Generate(spec); return FlightModel.Analyze(made.Design, made.Meshes); }
        var free = Of(0); var held = Of(14);
        Assert.Equal(free.StallSpeedMs, free.SlowestMs, 3);
        Assert.InRange(held.SlowestMs / held.StallSpeedMs, 1.08, 1.4);
        Assert.InRange(held.ReachLift, 0.7, 1.15);
    }

    [Theory]
    [InlineData("flyingwing")]
    [InlineData("strike")]
    [InlineData("trainer")]
    public void TheAppsFlightUsesTheWholeWing(string id)
    {
        // A wing panel's four corners leave out its flaps and ailerons; the area it flies with has them.
        var made = DesignGenerator.Generate(Templates.Find(id)!.Create()); var r = FlightModel.Analyze(made.Design, made.Meshes);
        Assert.Equal(r.WingAreaM2, r.WingAero.Where(w => DesignStats.IsHorizontal(made.Design.Wings[w.Wing])).Sum(w => w.Area), 6);
        Assert.True(r.WingAreaM2 > 1.05 * made.Design.Wings.Where(DesignStats.IsHorizontal).Sum(DesignStats.PanelArea));
    }

    [Fact]
    public void ThePageGetsThePylonsTheGameMakes()
    {
        var spec = Templates.StrikeFighter();
        var json = JObject.Parse(JsonConvert.SerializeObject(Endpoints.Analyze(spec, new List<MeshData>(), false), ApiJson.Settings));
        var pylons = (JArray)json["pylons"]!;
        Assert.NotEmpty(pylons);
        foreach (var p in pylons)
        {
            Assert.Equal(3, ((JArray)p["at"]!).Count);
            // Triangles, corner by corner, that reach up from the station.
            var corners = ((JArray)p["corners"]!).Select(c => (double)c).ToList();
            Assert.True(corners.Count > 0 && corners.Count % 9 == 0);
            Assert.True(corners.Where((_, i) => i % 3 == 1).Max() > 0.02);
        }
    }

    [Fact]
    public void ThePageGetsTheBayDoorsTheGameCuts()
    {
        var spec = Templates.StrikeFighter();
        JObject Look() => JObject.Parse(JsonConvert.SerializeObject(Endpoints.Analyze(spec, new List<MeshData>(), false), ApiJson.Settings));
        foreach (var h in spec.Hardpoints) h.Internal = false;
        Assert.Equal(JTokenType.Null, Look()["weapon_bays"]!.Type);
        var size = DesignGenerator.Generate(spec, new List<MeshData>()).Design.Stats!;
        spec.Hardpoints.Add(new HardpointSpec { Id = "bay", Position = new[] { 0, 0, size.BoundsMin[2] + 0.45 * size.LengthM }, Internal = true, Mirror = false });
        var bay = Assert.Single((JArray)Look()["weapon_bays"]!);
        Assert.True((bool)bay["doors"]!);
        Assert.InRange(((JArray)bay["outline"]!).Count, 40, 48);
        // The doors hang on the opening's two sides, and are drawn corner by corner.
        Assert.Equal((double)bay["min"]![0]!, (double)bay["left"]!["hinge"]![0]![0]!, 6);
        Assert.Equal((double)bay["max"]![0]!, (double)bay["right"]!["hinge"]![1]![0]!, 6);
        foreach (var side in new[] { "left", "right" })
        {
            int corners = ((JArray)bay[side]!["skin"]!).Sum(c => ((JArray)c["corners"]!).Count);
            Assert.True(corners > 0 && corners % 9 == 0);
            Assert.Equal(corners, ((JArray)bay[side]!["inner"]!).Count);
        }
    }
}
