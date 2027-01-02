using OpenPlane.App.Services;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Engines;

namespace OpenPlane.App.Api;

/// <summary>An engine's shape as the game will show it: the part that stands still and the part that turns.</summary>
public static class EngineEndpoints
{
    public static void Map(WebApplication app, OpenPlaneServices s)
    {
        app.MapPost("/api/engines/look", async (HttpRequest req) =>
        {
            var e = (await ApiJson.Body<EngineRequest>(req)).Engine ?? throw new UserFacingException("The request has no engine.");
            var def = DesignGenerator.EngineOf(e);
            object? Shape(MeshData? m) => m == null ? null : new { name = m.Name, vertices = m.Vertices, triangles = m.Triangles, triangle_materials = m.TriangleMaterials };
            return ApiJson.Ok(new { blades = EngineMesh.IsProp(def) ? EngineMesh.BladeCount(def) : 0, parts = new[] { Shape(EngineMesh.Body(def)), Shape(EngineMesh.Spinner(def)), Shape(EngineMesh.Turning(def)) }.Where(p => p != null), materials = EngineMesh.Materials() });
        });

        // A rotor's shape: what stands still (mast, swash plate, fairing), its head and its blades at rest, and the axes they are placed along.
        app.MapPost("/api/rotors/look", async (HttpRequest req) =>
        {
            var q = await ApiJson.Body<RotorRequest>(req);
            var r = DesignGenerator.MakeRotor(q.Rotor ?? throw new UserFacingException("The request has no rotor."), []);
            var (still, head, blades) = RotorMesh.All(r, In(q.MastM, 0.05, 6), In(q.FairingM, 0, 3)); var (x, y, z) = RotorMesh.Frame(r);
            return ApiJson.Ok(new
            {
                parts = new[] { still, head, blades }.Where(m => m != null).Select(m => new { name = m!.Name, vertices = m.Vertices, triangles = m.Triangles, triangle_materials = m.TriangleMaterials }),
                materials = RotorMesh.Materials(r, q.Paint), x = x.ToArray(), y = y.ToArray(), z = z.ToArray(),
            });
        });

        // The engine builder: a design (or the easy questions) in; its numbers and where its pieces sit out.
        app.MapPost("/api/engines/design", async (HttpRequest req) =>
        {
            var r = await ApiJson.Body<DesignRequest>(req);
            return ApiJson.Ok(Shown(new JetEngine(r.Ask?.Answer() ?? r.Design ?? throw new UserFacingException("The request has no engine design."))));
        });

        // The same for engines with a propeller.
        app.MapPost("/api/engines/prop", async (HttpRequest req) =>
        {
            var r = await ApiJson.Body<PropRequest>(req);
            return ApiJson.Ok(Shown(new PropEngine(r.Ask?.Answer() ?? r.Design ?? throw new UserFacingException("The request has no engine design."))));
        });
        app.MapPost("/api/engines/prop/run", async (HttpRequest req) =>
        {
            var r = await ApiJson.Body<PropRequest>(req);
            var e = new PropEngine(r.Design ?? throw new UserFacingException("The request has no engine design."));
            double height = In(r.HeightM, 0, 14000), v = In(r.SpeedMs, 0, 260), throttle = In(r.Throttle, 0, 1); var (kw, fuel) = e.At(height, v);
            var heights = Enumerable.Range(0, 25).Select(i => i * 500.0).ToList(); var speeds = Enumerable.Range(0, 14).Select(i => i * 20.0).ToList();
            double push = e.Thrust(height, v, throttle);
            return ApiJson.Ok(new
            {
                now = new
                {
                    power_kw = Math.Round(kw * throttle, 1), thrust_kn = Kn(push), fuel_kg_min = Math.Round(fuel * (0.12 + 0.88 * throttle) * 60, 3), pipe_atm = Math.Round(e.Pipe(height) * (0.35 + 0.65 * throttle), 2),
                    good = v > 5 && kw * throttle > 0.1 ? Math.Round(Math.Min(1, push * v / (kw * throttle * 1000)), 3) : 0, tip_mach = Math.Round(Math.Sqrt(e.TipMs * e.TipMs + v * v) / Sound(height), 3),
                },
                heights, power_kw = heights.Select(h => Math.Round(e.At(h, v).Kw, 1)).ToList(),
                speeds, lines = new[] { 0.0, 3000, 6000, 9000 }.Select(h => new { height_m = h, thrust_kn = speeds.Select(x => Kn(e.Thrust(h, x))).ToList() }).ToList(),
            });
        });

        // Ramjets and rockets: the design or the easy questions in; numbers, and with a speed and height the test stand's too, out.
        app.MapPost("/api/engines/fast", async (HttpRequest req) =>
        {
            var r = await ApiJson.Body<FastRequest>(req);
            double height = In(r.HeightM, 0, 40000), mach = In(r.Mach, 0, 5), throttle = In(r.Throttle, 0, 1);
            if (r.RamAsk != null || r.RamDesign != null)
            {
                var e = new RamEngine(r.RamAsk?.Answer() ?? r.RamDesign!); var (n, f, a) = e.Run(mach, height); var best = e.Run(e.D.BestMach, 11000);
                var speeds = Enumerable.Range(0, 21).Select(i => i * 0.2).ToList();
                return ApiJson.Ok(new
                {
                    ram_design = e.D,
                    numbers = new { thrust_kn = Kn(e.BestN), slow_kn = Kn(e.Run(1.2, 11000).ThrustN), faster_kn = Kn(e.Run(e.D.BestMach + 0.7, 15000).ThrustN), fuel_kg_min = Math.Round(best.FuelKgS * 60, 2), weight_kg = Math.Round(e.WeightKg, 1), width_m = Math.Round(e.WidthM, 3), length_m = Math.Round(e.LengthM, 3), ground_kn = Kn(e.Run(0, 0).ThrustN) },
                    now = new { thrust_kn = Kn(n * throttle), fuel_kg_min = Math.Round(f * throttle * 60, 2), air_kg_s = Math.Round(a, 1) },
                    speeds, lines = new[] { 0.0, 5000, 11000, 18000 }.Select(h => new { height_m = h, thrust_kn = speeds.Select(m => Kn(e.Run(m, h).ThrustN)).ToList() }).ToList(),
                });
            }
            var k = new RocketEngine(r.RocketAsk?.Answer() ?? r.RocketDesign ?? throw new UserFacingException("The request has no engine design."));
            var heights = Enumerable.Range(0, 31).Select(i => i * 1000.0).ToList();
            return ApiJson.Ok(new
            {
                rocket_design = k.D,
                numbers = new { thrust_kn = Kn(k.ThrustN(0)), high_kn = Kn(k.ThrustN(20000)), fuel_kg_min = Math.Round(k.FlowKgS * 60, 1), push_per_kg = Math.Round(k.PushPerKg(10000)), weight_kg = Math.Round(k.WeightKg, 1), width_m = Math.Round(k.WidthM, 3), length_m = Math.Round(k.LengthM, 3), kg_per_l = k.Mix.KgPerL },
                now = new { thrust_kn = Kn(k.ThrustN(height) * throttle), fuel_kg_min = Math.Round(k.FlowKgS * throttle * 60, 1), push_per_kg = Math.Round(k.PushPerKg(height)) },
                heights, thrust_kn = heights.Select(h => Kn(k.ThrustN(h))).ToList(), mixes = RocketEngine.Mixes.Select(m => new { id = m.Id, name = m.Name }).ToList(),
            });
        });

        // Engines to start from, and "My engines": those the player kept.
        app.MapGet("/api/engines/saved", () => ApiJson.Ok(new
        {
            ready = JetReady.All.Select(r => { var ask = r.Ask(); return Line(r.Id, r.Name, r.Text, ask.Answer(), ask); }).Concat(PropReady.All.Select(r => { var ask = r.Ask(); return Line(r.Id, r.Name, r.Text, ask.Answer(), ask); }))
                .Concat(FastReady.All.Select(r => r.Ram != null ? Line(r.Id, r.Name, r.Text, r.Ram.Answer(), r.Ram) : Line(r.Id, r.Name, r.Text, r.Rocket!.Answer(), r.Rocket))).ToList(),
            mine = s.Engines.List().Select(Line).ToList(),
        }));
        app.MapPost("/api/engines/saved", async (HttpRequest req) =>
        {
            var r = await ApiJson.Body<KeepRequest>(req);
            var e = s.Engines.Save(r.Id, r.Name, r.Design, r.Ask, r.PropDesign, r.PropAsk, r.RamDesign, r.RamAsk, r.RocketDesign, r.RocketAsk);
            return ApiJson.Ok(new { engine = Line(e) });
        });
        app.MapDelete("/api/engines/saved/{id}", (string id) => { s.Engines.Remove(id); return ApiJson.Ok(new { ok = true }); });

        // The test stand: the engine at one throttle, speed and height, and its curves there.
        app.MapPost("/api/engines/run", async (HttpRequest req) =>
        {
            var r = await ApiJson.Body<RunRequest>(req);
            var e = new JetEngine(r.Design ?? throw new UserFacingException("The request has no engine design."));
            double mach = In(r.Mach, 0, 3.5), height = In(r.HeightM, 0, 25000), throttle = In(r.Throttle, 0, 1);
            var speeds = Enumerable.Range(0, 13).Select(i => i * 0.2).ToList();
            object Line(double at, bool wet) => new { height_m = at, afterburner = wet, thrust_kn = speeds.Select(m => e.Run(m, at, 1, wet)).Select(p => p.TooHot ? (double?)null : Kn(p.ThrustN)).ToList() };
            var heights = new[] { 0.0, 5000, 11000, 15000 };
            return ApiJson.Ok(new
            {
                now = Point(e.Run(mach, height, throttle, r.Afterburner)),
                throttle = Enumerable.Range(0, 11).Select(i => e.Run(mach, height, i / 10.0)).Select((p, i) => new { at = i / 10.0, thrust_kn = Kn(p.ThrustN), fuel_kg_min = Math.Round(p.Fuel * 60, 2) }).ToList(),
                speeds, lines = heights.Select(h => Line(h, e.Design.AfterburnerK > 0)).ToList(),
            });
        });
    }

    private sealed class PropRequest { public PropDesign? Design { get; set; } public PropAsk? Ask { get; set; } public double HeightM { get; set; } public double SpeedMs { get; set; } public double Throttle { get; set; } = 1; }
    private static double Sound(double h) => OpenPlane.Core.Physics.Performance.Atmosphere(h).a;

    private static object Shown(PropEngine e) => new
    {
        design = e.D,
        numbers = new
        {
            power_kw = Math.Round(e.PowerKw, 1), best_kw = Math.Round(e.BestKw, 1), best_at_m = e.BestAtM, high_kw = Math.Round(e.At(7000, 0).Kw, 1), thrust_kn = Kn(e.ThrustN), fast_kn = Kn(e.Thrust(5000, 150)),
            fuel_kg_min = Math.Round(e.FuelKgS * 60, 3), weight_kg = Math.Round(e.WeightKg, 1), length_m = Math.Round(e.LengthM, 3), width_m = Math.Round(e.WidthM, 3),
        },
        jet = e.D.Kind == PropDesign.Turboprop ? Shown(JetEngine.For(new JetDesign { AirflowKgS = e.D.AirflowKgS, Bypass = 0, Pressure = e.D.Pressure, TurbineK = e.D.TurbineK, Year = e.D.Year })) : null,
        made = new { swept_l = Math.Round(e.D.SweptM3 * 1000, 2), liquid = e.D.WaterCooled, prop_rpm = Math.Round(e.PropRpm), tip_ms = Math.Round(e.TipMs), gear = Math.Round(e.PropRpm / Math.Max(1, e.D.Rpm), 3), good = Math.Round(Propeller.Blade(e.TipMs, 120, 330, e.D.Blades), 3) },
    };

    /// <summary>One line of the list of engines: enough to choose by.</summary>
    private static object Line(string id, string name, string? text, JetDesign design, JetAsk? ask)
    {
        var e = JetEngine.For(design);
        return new { id, name, text, ask, design, thrust_kn = Kn(e.Ground.ThrustN), afterburner_kn = e.GroundWet is { } w ? Kn(w.ThrustN) : 0, weight_kg = Math.Round(e.WeightKg), width_m = Math.Round(e.WidthM, 2) };
    }

    private static object Line(string id, string name, string? text, PropDesign design, PropAsk? ask)
    {
        var e = new PropEngine(design);
        return new { id, name, text, prop_ask = ask, prop_design = e.D, power_kw = Math.Round(e.PowerKw), high_kw = Math.Round(e.At(7000, 0).Kw), weight_kg = Math.Round(e.WeightKg), width_m = Math.Round(e.WidthM, 2) };
    }
    private static object Line(string id, string name, string? text, RamDesign design, RamAsk? ask) { var e = new RamEngine(design); return new { id, name, text, ram_ask = ask, ram_design = e.D, thrust_kn = Kn(e.BestN), weight_kg = Math.Round(e.WeightKg), width_m = Math.Round(e.WidthM, 2) }; }
    private static object Line(string id, string name, string? text, RocketDesign design, RocketAsk? ask) { var e = new RocketEngine(design); return new { id, name, text, rocket_ask = ask, rocket_design = e.D, thrust_kn = Kn(e.ThrustN(0)), weight_kg = Math.Round(e.WeightKg), width_m = Math.Round(e.WidthM, 2) }; }
    private static object Line(SavedEngine e) => e.RamDesign != null ? Line(e.Id, e.Name, null, e.RamDesign, e.RamAsk) : e.RocketDesign != null ? Line(e.Id, e.Name, null, e.RocketDesign, e.RocketAsk) : e.PropDesign != null ? Line(e.Id, e.Name, null, e.PropDesign, e.PropAsk) : Line(e.Id, e.Name, null, e.Design!, e.Ask);

    private static double In(double v, double least, double most) => double.IsNaN(v) ? least : Math.Max(least, Math.Min(most, v));
    private static double Kn(double n) => Math.Round(n / 1000, 3);
    private static double C(double k) => Math.Round(k - 273.15);

    private static object Point(JetPoint p) => new
    {
        thrust_kn = Kn(p.ThrustN), fuel_kg_min = Math.Round(p.Fuel * 60, 2), air_kg_s = Math.Round(p.AirKgS, 2), speed = Math.Round(p.Speed, 3), fan_c = C(p.T13), compressor_c = C(p.T3), turbine_c = C(p.T4), behind_turbine_c = C(p.T5),
        exhaust_c = C(p.TOut), pressure = Math.Round(p.P3 / 101325, 2), exhaust_ms = Math.Round(p.ExhaustMs), afterburner = p.Afterburner, too_hot = p.TooHot,
    };

    private static object Shown(JetEngine e) => new
    {
        design = e.Design,
        numbers = new
        {
            thrust_kn = Kn(e.Ground.ThrustN), afterburner_kn = e.GroundWet is { } w ? Kn(w.ThrustN) : 0, fuel_kg_min = Math.Round(e.Ground.Fuel * 60, 2), afterburner_fuel_kg_min = e.GroundWet is { } f ? Math.Round(f.Fuel * 60, 2) : 0,
            weight_kg = Math.Round(e.WeightKg, 1), spool_s = Math.Round(e.SpoolS, 2), exhaust_c = C(e.Ground.TOut), afterburner_c = e.GroundWet is { } x ? C(x.TOut) : 0,
            fan_m = Math.Round(e.FanM, 3), width_m = Math.Round(e.WidthM, 3), length_m = Math.Round(e.LengthM, 3), fan_area_m2 = Math.Round(Math.PI / 4 * e.FanM * e.FanM, 3),
            // Fuel for a kilonewton while cruising (g/s): what "far" is about.
            cruise_thirst = Math.Round(e.Run(0.8, 10000).Thirst, 2), fast_kn = Kn(e.Run(1.6, 11000, 1, e.Design.AfterburnerK > 0).ThrustN),
        },
        ground = Point(e.Ground),
        made = new
        {
            fan_pressure = Math.Round(e.FanPressure, 2), fan_stages = e.FanStages, compressor_stages = e.CompressorStages, turbine_stages = e.TurbineStages, fan_turbine_stages = e.FanTurbineStages, shafts = e.FanStages > 0 ? 2 : 1,
            idle = Math.Round(e.Idle, 3), blades = e.Blades, most_compressor_c = C(e.MostCompressorK), cooling = Math.Round(e.Cooling, 3), mixed = e.Mixed,
        },
        sections = JetLayout.Of(e).Select(s => new { id = s.Id, name = s.Name, from = s.From, to = s.To, hub = s.Hub, tip = s.Tip, stages = s.Stages, out_c = C(s.OutK), out_pressure = Math.Round(s.OutPressure, 2) }).ToList(),
        materials = JetDesign.Materials.Select(m => new { id = m.Id, name = m.Name, most_c = C(m.MostK) }).ToList(),
    };

    private sealed class DesignRequest { public JetDesign? Design { get; set; } public JetAsk? Ask { get; set; } }
    private sealed class KeepRequest { public string? Id { get; set; } public string? Name { get; set; } public JetDesign? Design { get; set; } public JetAsk? Ask { get; set; } public PropDesign? PropDesign { get; set; } public PropAsk? PropAsk { get; set; } public RamDesign? RamDesign { get; set; } public RamAsk? RamAsk { get; set; } public RocketDesign? RocketDesign { get; set; } public RocketAsk? RocketAsk { get; set; } }
    private sealed class FastRequest { public RamDesign? RamDesign { get; set; } public RamAsk? RamAsk { get; set; } public RocketDesign? RocketDesign { get; set; } public RocketAsk? RocketAsk { get; set; } public double Mach { get; set; } public double HeightM { get; set; } public double Throttle { get; set; } = 1; }
    private sealed class RunRequest { public JetDesign? Design { get; set; } public double Mach { get; set; } public double HeightM { get; set; } public double Throttle { get; set; } = 1; public bool Afterburner { get; set; } }

    private sealed class EngineRequest { public EngineSpec? Engine { get; set; } }
    private sealed class RotorRequest { public RotorSpec? Rotor { get; set; } public double MastM { get; set; } = 0.6; public double FairingM { get; set; } public MaterialDef? Paint { get; set; } }
}
