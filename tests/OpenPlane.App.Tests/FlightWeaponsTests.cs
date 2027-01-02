using System;
using System.IO;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Builder.Models;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using Xunit;
using Xunit.Abstractions;

namespace OpenPlane.App.Tests;

/// <summary>What a plane carries in the app's flight: it weighs and drags, and it can be used (js/flight/sim.js, weapons.js).</summary>
public class FlightWeaponsTests
{
    private readonly ITestOutputHelper _out;
    public FlightWeaponsTests(ITestOutputHelper output) { _out = output; }

    private static string Url(string f) => PreviewParityTests.Js(new Uri(Path.Combine(TestPaths.RepoRoot, "src", "OpenPlane.App", "wwwroot", "js", f)).AbsoluteUri);
    private static FlightNumbers Numbers(string id) { var p = DesignGenerator.Generate(PlaneSpec.Upgrade(Templates.Find(id)!.Create())); return FlightGearData.Of(p.Design, p.Meshes, "x").Numbers(p.Meshes); }

    private Newtonsoft.Json.Linq.JObject? Node(string body, params (string, object)[] inputs)
    {
        var dir = TestPaths.NewScratch("flightweapons");
        try { return PreviewParityTests.RunNode(_out, dir, $"const S = await import({Url("flight/sim.js")}), M = await import({Url("flight/measure.js")}), {{ Arms, Range }} = await import({Url("flight/weapons.js")});\n" + body, inputs); }
        finally { TestPaths.TryDelete(dir); }
    }

    /// <summary>The weapons the plane's maker drew count with their own numbers, a station without one with a usual weapon of the game's.</summary>
    [Fact]
    public void EveryStationCarriesWhatItHolds()
    {
        foreach (var t in Templates.All.Where(t => t.Create().Wings.Count > 0))
        {
            var p = DesignGenerator.Generate(PlaneSpec.Upgrade(t.Create())); var n = FlightGearData.Of(p.Design, p.Meshes, "x").Numbers(p.Meshes);
            var holds = p.Design.Hardpoints.Where(h => !string.IsNullOrEmpty(h.Carries) || (h.Allows ?? new()).Any(a => a != WeaponKinds.Tank && a != WeaponKinds.GunPod)).ToList();
            _out.WriteLine($"{t.Id}: {string.Join(", ", n.Stores.GroupBy(s => s.Name).Select(g => $"{g.Count()} x {g.Key} {g.First().Kg:0} kg{(g.First().Inside ? " inside" : "")}"))}; {string.Join(", ", n.Guns.Select(g => $"{g.Name}, {g.Rounds} rounds"))}");
            Assert.Equal(holds.Count, n.Stores.Count);
            foreach (var (h, s) in holds.Zip(n.Stores))
            {
                Assert.Equal(h.Internal, s.Inside); Assert.Equal(h.Position[0], s.At[0], 6); Assert.Equal(h.Position[2], s.At[2], 6); Assert.True(s.At[1] < h.Position[1]);
                Assert.True(s.Kg > 1 && s.DragM2 > 0 && s.LiftM2 > 0, s.Name); Assert.True(h.Internal ? s.HungM2 == 0 : s.HungM2 > s.DragM2, s.Name);
                if (p.Design.Munitions.FirstOrDefault(m => m.Id == h.Carries) is { } own) { var r = Munitions.Of(own); Assert.Equal(r.MassKg, s.Kg); Assert.Equal(r.DragAreaM2, s.DragM2); Assert.Equal(r.Name, s.Name); }
            }
            Assert.All(n.Guns, g => { Assert.InRange(g.RoundKg, 0.005, 10); Assert.InRange(g.Rounds, 50, 1200); Assert.Equal(1, Math.Sqrt(g.Way.Sum(x => x * x)), 6); });
        }
    }

    /// <summary>Loaded it is heavier, runs longer and climbs slower. What leaves takes its weight and drag along at once, and with everything gone it is the empty plane again.</summary>
    [Theory]
    [InlineData("trainer")] [InlineData("fighter")] [InlineData("bomber")] [InlineData("strike")]
    public void ALoadedPlaneIsHeavierUntilTheLastOneLeaves(string id)
    {
        var n = Numbers(id);
        var r = Node("""
            const f = new S.Flight(n), x = n.expected, at = { height: 1500, speed: Math.max(1.8 * x.stall, 80) }, drag = armed => { f.start({ ...at, armed }); f.run(0.1); return f.drag; }, empty = f.mass;
            f.start({ armed: true }); const loaded = f.mass, sits = f.crashed; const quiet = [drag(false), drag(true)];
            // Everything off on one side, then the rest: how it rolls by itself, hands off.
            f.start({ ...at, armed: true }); f.run(1); const level = f.roll, place = () => S.add(f.p, S.out(f.q, f.arm([0, 0, 0]))), was = place();
            n.stores.forEach((s, i) => { if (s.at[0] < -0.3) while (f.release(i)); }); const jump = Math.hypot(...S.sub(place(), was)), side = f.side; f.run(2); const rolled = f.roll, height = f.height;
            n.stores.forEach((s, i) => { while (f.release(i)); }); const after = [f.mass - f.fuel, f.side, f.carried.drag, f.cg], slow = f.inertia.every((v, i) => v === n.inertia[i]);
            f.start({ ...at }); const bare = [f.mass - f.fuel, f.side, f.carried.drag];
            // With nothing on, the same flight to the last digit whether it has stations or not.
            const fly = (m, armed) => { const g = new S.Flight(m); g.start({ ...at, armed }); for (let i = 0; i < 300; i++) { g.stick.pitch = Math.sin(i / 40) * 0.4; g.stick.roll = Math.sin(i / 25) * 0.6; g.run(0.02); } return JSON.stringify([g.p, g.v, g.q, g.fuel]); };
            console.log(JSON.stringify({ empty, loaded, sits, quiet, level, jump, side, rolled, height, after, bare, slow, same: fly(n, false) === fly({ ...n, stores: [], guns: [] }, true),
              run: [M.takeOff(n).m, M.takeOff(n, true).m], climb: [M.spare(n, x.climb_speed), M.spare(n, x.climb_speed, 0, 0, true)] }));
            """, ("n", n));
        if (r == null) return;
        double D(string k, int i) => (double)r[k]![i]!; double kg = n.Stores.Sum(s => s.Kg);
        _out.WriteLine($"{id}: {(double)r["empty"]!:0} kg empty, {(double)r["loaded"]!:0} loaded; take-off run {D("run", 0):0} and {D("run", 1):0} m; climb {D("climb", 0):0.0} and {D("climb", 1):0.0} m/s; one side off: rolls {(double)r["rolled"]! * 57.3:0.0} degrees in 2 s");
        Assert.Null((string?)r["sits"]); Assert.Equal(kg, (double)r["loaded"]! - (double)r["empty"]!, 3);
        Assert.True(D("run", 0) > 0 && D("run", 1) > D("run", 0) * 1.01, "a longer run"); Assert.True(D("climb", 1) < D("climb", 0) - 0.1, "a slower climb"); Assert.True(D("quiet", 1) > D("quiet", 0), "more drag");
        Assert.Equal(D("bare", 0), D("after", 0), 6); Assert.Equal(0, D("after", 1)); Assert.Equal(0, D("after", 2)); Assert.True((bool)r["slow"]!); Assert.True((bool)r["same"]!);
        // Only the right side still loaded: it leans right, a little, and doesn't jump.
        Assert.True((double)r["side"]! > 0); Assert.InRange(Math.Abs((double)r["level"]!), 0, 0.01); Assert.InRange((double)r["rolled"]!, 0.003, 0.6); Assert.InRange((double)r["jump"]!, 0, 1e-6);
    }

    /// <summary>Flying along the row of targets and letting a bomb go whenever the display says it would come down on one takes all four; a missile pointed at the balloon takes that, so do a few rounds from near by. A start puts them back.</summary>
    [Fact]
    public void TargetsCountWhatHitsThem()
    {
        var n = Numbers("strike"); n.Stores = n.Stores.Where(s => s.Kind != "glide").ToList(); Assert.True(n.Stores.Count(s => s.Kind == "bomb") >= 4 && n.Stores.Any(s => s.Motors.Length > 0) && n.Guns.Count > 0);
        var r = Node("""
            const T = 1 / 60, out = {}, f = new S.Flight(n), range = new Range(), arms = new Arms(f, range), pick = kind => { arms.picked = arms.groups.findIndex(g => kind(g)); }, go = (s, each) => { for (let t = 0; t < s; t += T) { f.run(T); f.nose = S.out(f.q, [1, 0, 0]); arms.run(T); each?.(); } };
            const v = Math.max(1.9 * n.expected.stall * f.heavier, 130); f.start({ north: -500, east: -150, height: 400, speed: v, throttle: 0.9, armed: true }); arms.reset(); pick(g => g.kind === 'bomb'); const tried = [];
            go(60, () => { const at = arms.lands(), t = range.all.find(t => !t.air && !t.hit && !tried.includes(t)); if (at && t && at.p[0] >= t.p[0] - 3) { tried.push(t); arms.trigger(true); arms.trigger(false); } }); out.bombs = range.hits;
            for (const [k, far, kind] of [['missile', 1400, g => g.kind === 'ir'], ['gun', 500, g => g.kind === 'gun'], ['wide', 1400, g => g.kind === 'ir']]) {
              const to = k === 'wide' ? 0.2 : 0; f.start({ north: 4800 - far, east: -700, height: 500, speed: v, throttle: 0.8, armed: true }); arms.reset(); pick(kind); f.run(0.01); const t = range.all[4].p, d = S.sub(t, f.p), yaw = Math.atan2(d[1], d[0]) + to, up = Math.asin(-d[2] / Math.hypot(...d)) + (k === 'gun' ? 0.003 : 0);
              f.q = S.times(S.turn([0, 0, 1], yaw), S.turn([0, 1, 0], up)); f.v = S.out(f.q, [v, 0, 0]); f.nose = S.out(f.q, [1, 0, 0]); arms.trigger(true); go(0.3); arms.trigger(false); go(5); out[k] = [range.hits, arms.says];
            }
            arms.reset(); out.again = range.hits; console.log(JSON.stringify(out));
            """, ("n", n));
        if (r == null) return; _out.WriteLine(r.ToString(Newtonsoft.Json.Formatting.None));
        Assert.Equal(4, (int)r["bombs"]!); Assert.Equal(1, (int)r["missile"]![0]!); Assert.Equal(1, (int)r["gun"]![0]!); Assert.Equal(0, (int)r["wide"]![0]!); Assert.Equal(0, (int)r["again"]!);
    }

    /// <summary>
    /// A kilometre up over flat ground, one of each weapon after the other: a bomb comes down where the hand calculation says, a glide bomb goes further, a missile runs ahead and
    /// out, rounds go faster than the plane. From a bay nothing leaves before the doors are open. With everything gone the plane weighs what the empty one does.
    /// </summary>
    [Theory]
    [InlineData("trainer")] [InlineData("fighter")] [InlineData("bomber")] [InlineData("strike")]
    public void WeaponsFlyAndFallAsTheyShould(string id)
    {
        var n = Numbers(id);
        var r = Node("""
            const T = 1 / 60, f = new S.Flight(n), arms = new Arms(f), go = (s, each) => { for (let t = 0; t < s - 1e-9; t += T) { f.run(T); f.nose = S.out(f.q, [1, 0, 0]); arms.run(T); each?.(); } };
            f.start({ armed: true }); arms.reset(); arms.trigger(true); go(0.5); const ground = { says: arms.says, left: arms.groups.map(g => arms.left(g)), kg: f.carried.kg };
            const found = {}, V0 = Math.max(1.9 * n.expected.stall * f.heavier, 110);
            for (const [k, g] of arms.groups.entries()) {
              f.start({ height: 1000, speed: V0, throttle: 0.7, armed: true }); arms.reset(); arms.picked = k; go(0.2);
              const before = arms.left(g), aim = arms.lands(), from = [...f.p], V = Math.hypot(f.v[0], f.v[1]), h = f.height; let shut = 1, shot = null, start = from, fast = 0, far = 0, turned = 0, doors = 0;
              arms.trigger(true); if (g.kind !== 'gun') arms.trigger(false);
              go(1.6, () => { doors = Math.max(doors, arms.doors); if (!shot && arms.shots[0]) { shot = arms.shots[0]; shut = arms.doors; start = [...f.p]; } if (arms.rounds[0]) fast = Math.max(fast, Math.hypot(...arms.rounds[0].v)); }); arms.trigger(false);
              const left = arms.left(g), close = g.kind === 'gun' ? 0 : arms.fell ? 0 : 1; if (close) go(150, () => { const x = arms.shots[0]; if (x) { fast = Math.max(fast, Math.hypot(...x.v)); far = Math.max(far, x.p[0] - from[0]); } });
              found[g.name] = { kind: g.kind, inside: !!shot?.s.inside, before, left, shut, doors, end: arms.doors, V, h, fast, far, flying: arms.shots.length + arms.rounds.length, drag: shot && shot.s.drag_m2, kg: shot && shot.s.round_kg,
                fell: arms.fell && { x: arms.fell.p[0] - start[0], press: arms.fell.p[0] - from[0], z: -arms.fell.p[2], age: arms.fell.age }, aim: aim && { x: aim.p[0] - from[0] } }; arms.fell = null;
            }
            // Everything off, one press each.
            f.start({ height: 3000, speed: V0, throttle: 0.7, armed: true }); arms.reset(); let most = 0;
            for (let i = 0; i < 400 && f.carried.kg > 0 && arms.now.kind !== 'gun'; i++) { arms.trigger(true); arms.trigger(false); go(0.1, () => { most = Math.max(most, Math.abs(f.roll)); }); } go(3);
            console.log(JSON.stringify({ ground, found, most, left: f.carried.kg, mass: f.mass - f.fuel, empty: n.empty_kg, doors: arms.doors, crashed: f.crashed }));
            """, ("n", n));
        if (r == null) return;
        Assert.Equal("Take off first", (string?)r["ground"]!["says"]); Assert.Equal(n.Stores.Sum(s => s.Kg), (double)r["ground"]!["kg"]!, 6);
        foreach (var (name, w) in ((Newtonsoft.Json.Linq.JObject)r["found"]!).Properties().Select(p => (p.Name, (Newtonsoft.Json.Linq.JObject)p.Value)))
        {
            double D(string k) => (double)w[k]!; string kind = (string)w["kind"]!; double V = D("V"), h = D("h");
            if (kind == "gun")
            {
                _out.WriteLine($"{id}, {name}: {D("before") - D("left"):0} rounds in 1.6 s, {D("fast"):0} m/s"); var g = n.Guns[0];
                Assert.InRange(D("before") - D("left"), Math.Min(D("before"), g.PerMinute / 60 * 1.5) * 0.95, g.PerMinute / 60 * 1.7); Assert.InRange(D("fast"), g.Muzzle, g.Muzzle + V + 5); continue;
            }
            Assert.Equal(D("before") - 1, D("left"));
            if ((bool)w["inside"]!) { Assert.Equal(1, D("shut"), 6); Assert.Equal(0, D("end"), 6); } else Assert.Equal(0, D("doors"));
            if (kind == "bomb")
            {
                // By hand: it falls for t = sqrt(2 h / g) and the air takes k = half the density x its drag / its weight off its speed.
                double t = Math.Sqrt(2 * h / 9.80665), k = 0.5 * 1.17 * D("drag") / D("kg"), x = Math.Log(1 + k * V * t) / k, fell = (double)w["fell"]!["x"]!, press = (double)w["fell"]!["press"]!, aim = (double)w["aim"]!["x"]!;
                _out.WriteLine($"{id}, {name}: {D("kg"):0} kg from {h:0} m at {V * 3.6:0} km/h: down after {(double)w["fell"]!["age"]!:0.0} s and {fell:0} m; by hand {t:0.0} s and {x:0} m; {press:0} m from where Space was pressed, the display says {aim:0} m");
                Assert.InRange(fell, x * 0.95, x * 1.05); Assert.InRange((double)w["fell"]!["z"]!, -0.5, 0.5); Assert.InRange(aim - press, -0.02 * x - 5, 0.02 * x + 5);
            }
            else if (kind == "glide") { double fell = (double)w["fell"]!["x"]!, stone = V * Math.Sqrt(2 * h / 9.80665); _out.WriteLine($"{id}, {name}: glides {fell:0} m, {fell / h:0.0} for each metre of height"); Assert.True(fell > stone * 1.15, "further than a bomb"); Assert.InRange(fell / h, 2, 14); }
            else { _out.WriteLine($"{id}, {name}: {D("fast"):0} m/s at most, {D("far") / 1000:0.0} km ahead"); Assert.True(D("fast") > V + 100, "faster than the plane"); Assert.True(D("far") > 2000); }
        }
        _out.WriteLine($"{id}: one after the other, the plane leans {(double)r["most"]! * 57.3:0.0} degrees at most");
        Assert.Equal(0, (double)r["left"]!, 6); Assert.Equal((double)r["empty"]!, (double)r["mass"]!, 6); Assert.Equal(0, (double)r["doors"]!); Assert.InRange((double)r["most"]!, 0, 0.5);
    }
}
