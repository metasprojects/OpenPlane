using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;
using OpenPlane.Core.Physics;
using OpenPlane.Core.Skin;
using Xunit;

namespace OpenPlane.Core.Tests
{
    /// <summary>The cockpit builder: kits, pages, warning lights, HUD and HMD choices, checks.</summary>
    public class CockpitTests
    {
        [Theory]
        [InlineData(CockpitKits.AnalogJet)]
        [InlineData(CockpitKits.Glass)]
        [InlineData(CockpitKits.StrikeFighter)]
        [InlineData(CockpitKits.Helicopter)]
        public void EachKitBuildsAWorkingCockpit(string kind)
        {
            var spec = Templates.Fighter();
            int ownShapes = spec.Shapes.Count(s => !s.Id.StartsWith(CockpitKits.IdPrefix)), ownInstruments = spec.Instruments.Count(i => !i.Id!.StartsWith(CockpitKits.IdPrefix));
            // The simple panel, box seat and dials that starter planes had up to 0.2.3: a kit replaces those too.
            foreach (var id in new[] { "panel", "seat", "seat-back" }) spec.Shapes.Add(new ShapeSpec { Id = id, Name = id, Interior = true });
            foreach (var id in new[] { "airspeed", "horizon", "altimeter", "compass" }) spec.Instruments.Add(new InstrumentDef { Id = id, Name = id });
            Assert.True(CockpitKits.Apply(spec, kind));
            var kit = spec.Instruments.Where(i => i.Id!.StartsWith(CockpitKits.IdPrefix)).ToList();
            Assert.True(kit.Count >= 10);
            Assert.All(kit, i => Assert.True(i.Reads == null || InstrumentDef.ReadsFits(i.Kind, i.Reads), $"{i.Name}: {i.Kind}/{i.Reads}"));
            Assert.Contains(kit, i => i.Kind == "warning" && i.Reads == "missile");
            Assert.Contains(kit, i => i.Kind == "lever" && i.Reads == "stick");
            Assert.Contains(kit, i => i.Kind == "screen" && i.AllPages().Any(p => p == "tactical" || p == "camera"));
            // Putting a kit in again replaces it; the plane's own parts stay.
            Assert.True(CockpitKits.Apply(spec, kind));
            Assert.Equal(kit.Count, spec.Instruments.Count(i => i.Id!.StartsWith(CockpitKits.IdPrefix)));
            Assert.Equal(ownInstruments, spec.Instruments.Count(i => !i.Id!.StartsWith(CockpitKits.IdPrefix)));   // the starter dials go
            Assert.Equal(ownShapes, spec.Shapes.Count(s => !s.Id.StartsWith(CockpitKits.IdPrefix)));   // the starter panel and box seat go
            // Everything sits within reach of the eye, and the plane still builds and passes its checks' cockpit part.
            var g = DesignGenerator.Generate(spec);
            var f = FlightModel.Analyze(g.Design, g.Meshes);
            Assert.DoesNotContain(f.Checks, c => c.Message.Contains("more than 1.6 m from the pilot's eye"));
            Assert.Equal(kind == CockpitKits.Helicopter ? CockpitDef.HudNone : null, g.Design.Cockpit!.Hud);
        }

        /// <summary>The screens show what the plane has: no radar page without a radar, and it comes back with one. A plane with the stock plane's sensors keeps them all.</summary>
        [Theory]
        [InlineData(CockpitKits.AnalogJet)]
        [InlineData(CockpitKits.Glass)]
        [InlineData(CockpitKits.StrikeFighter)]
        [InlineData(CockpitKits.Helicopter)]
        public void TheScreensShowWhatThePlaneHas(string kind)
        {
            var s = Templates.Fighter(); s.Sensors = new SensorSet();
            s.Cockpit!.RearSeat = new RearSeatDef { BehindM = 1.4, UpM = 0.2 };
            List<InstrumentDef> Screens() => s.Instruments.Where(i => i.Kind == "screen").ToList();
            Assert.True(CockpitKits.Apply(s, kind)); var stock = Screens().Select(i => (i.Id, i.Name, Pages: string.Join(" ", i.AllPages()))).ToList();
            Assert.Contains(stock, i => i.Pages.Contains("tactical"));

            s.Sensors = new SensorSet { Own = true }; Assert.True(CockpitKits.Pages(s));
            Assert.Equal(stock.Count, Screens().Count);
            Assert.All(Screens(), i => { Assert.NotEmpty(i.AllPages()); Assert.Equal(i.Reads, i.AllPages().First()); Assert.DoesNotContain(i.AllPages(), p => p == "tactical" || p == "camera" || p == "threat"); Assert.True(InstrumentDef.ReadsFits(i.Kind, i.Reads), i.Reads); Assert.DoesNotContain("adar", i.Name); });
            foreach (var seat in Screens().GroupBy(i => i.Id!.StartsWith("ck-2-"))) Assert.Equal(seat.Count(), seat.Select(i => i.Reads).Distinct().Count());      // no page twice side by side
            Assert.Contains(Screens(), i => i.AllPages().Contains("nav")); Assert.DoesNotContain(s.Instruments, i => i.Kind == "lever" && i.Reads == "radar");
            string now = string.Join("|", s.Instruments.Select(i => i.Id + i.Reads + string.Join(" ", i.AllPages()))); Assert.True(CockpitKits.Apply(s, kind));
            Assert.Equal(now, string.Join("|", s.Instruments.Select(i => i.Id + i.Reads + string.Join(" ", i.AllPages()))));      // a kit put in now has the same

            s.Hardpoints.Clear(); s.Guns.Clear(); CockpitKits.Pages(s); Assert.DoesNotContain(Screens(), i => i.AllPages().Contains("weapons")); Assert.All(Screens(), i => Assert.NotNull(i.Reads));
            s = Templates.Fighter(); s.Sensors = new SensorSet { Own = true, Radar = true }; CockpitKits.Apply(s, kind); Assert.Contains(Screens(), i => i.AllPages().Contains("tactical")); Assert.DoesNotContain(Screens(), i => i.AllPages().Contains("threat"));
        }

        /// <summary>Every fitting is a set of closed solids facing outwards, near the pilot, and light enough to edit.</summary>
        [Theory]
        [InlineData(CockpitKits.AnalogJet)]
        [InlineData(CockpitKits.Glass)]
        [InlineData(CockpitKits.StrikeFighter)]
        [InlineData(CockpitKits.Helicopter)]
        public void KitPartsAreSolid(string kind)
        {
            var spec = Templates.Fighter();
            CockpitKits.Apply(spec, kind);
            var eye = spec.Cockpit!.EyeOrDefault();
            var parts = spec.Shapes.Where(s => s.Id.StartsWith(CockpitKits.IdPrefix)).ToList();
            Assert.InRange(parts.Count, 8, 20);
            int triangles = 0;
            var front = parts.First(s => s.Id == "ck-panel");
            double nose = PolyMesh.FromShape(front).Vertices.Min(v => front.Position[2] + v.Z - eye[2]) + 0.63;
            foreach (var s in parts)
            {
                Assert.True(s.Interior);
                Assert.Contains(spec.Materials, m => m.Id == s.MaterialId);
                var poly = PolyMesh.FromShape(s);
                Assert.Equal(0, ShapeMesh.OpenEdges(poly));
                double volume = 0;
                foreach (var f in poly.Faces)
                    for (int k = 1; k + 1 < f.Length; k++) volume += Vec3.Dot(poly.Vertices[f[0]], Vec3.Cross(poly.Vertices[f[k]], poly.Vertices[f[k + 1]])) / 6;
                Assert.True(volume > 0, $"{s.Name} is inside out");
                triangles += ShapeMesh.TriangleCount(poly.Faces);
                foreach (var v in poly.Vertices)
                {
                    Assert.InRange(System.Math.Abs(s.Position[0] + v.X - eye[0]), 0, 0.50);
                    Assert.InRange(s.Position[1] + v.Y - eye[1], -1.05, 0.12);      // on the tub's floor, and not in the way of the view
                    Assert.InRange(s.Position[2] + v.Z - eye[2], -0.75, s.Id == CockpitKits.IdPrefix + "cowl" ? nose : 0.90);      // the panel's surround runs on under the windscreen, at most 62 cm past the board
                }
            }
            Assert.InRange(triangles, 4000, kind == CockpitKits.StrikeFighter ? 45000 : 16000);
            // Sticks and throttles stand up (an instrument's face looks along its rotation's up axis).
            foreach (var l in spec.Instruments.Where(i => i.Kind == "lever" && i.Reads != "gear" && !InstrumentDef.Switches.Contains(i.Reads)))
            {
                var up = new Quat(l.Rotation[0], l.Rotation[1], l.Rotation[2], l.Rotation[3]) * Vec3.Up;
                Assert.True(up.Y > 0.5 && up.Z >= -0.01, $"{l.Name} points {up}");
            }
            // Nothing sits inside something else: lamps, dials and screens clear the board behind them.
            var board = PolyMesh.FromShape(parts.First(s => s.Id == "ck-panel"));
            double face = parts.First(s => s.Id == "ck-panel").Position[2] + board.Vertices.Min(v => v.Z);
            Assert.All(spec.Instruments.Where(i => i.Id.StartsWith(CockpitKits.IdPrefix) && i.Kind != "lever"), i => Assert.True(i.Position[2] < face, $"{i.Name} is behind the panel's face"));
        }

        /// <summary>The front and back walls of the opened cockpit are whole: no slits beside the sill where the body curves away.</summary>
        [Theory]
        [InlineData("fighter")]
        [InlineData("strike")]
        public void TheTubsEndWallsAreWhole(string template)
        {
            var spec = Templates.Find(template)!.Create();
            spec.Cockpit!.Open = true;
            var g = DesignGenerator.Generate(spec);
            var o = OpenPlane.Core.Skin.CockpitOpening.Plan(g.Design, g.Meshes)!; var rear = g.Design.Cockpit!.RearEye();
            foreach (double z in new[] { o.Z0, o.Z1 })
            {
                var edges = new Dictionary<(int, int, int, int), int>();
                (int, int) At(int i) => ((int)System.Math.Round(o.Tub.Vertices[i * 3] * 5000), (int)System.Math.Round(o.Tub.Vertices[i * 3 + 1] * 5000));
                for (int t = 0; t < o.Tub.Triangles.Length; t += 3)
                {
                    var c = new[] { o.Tub.Triangles[t], o.Tub.Triangles[t + 1], o.Tub.Triangles[t + 2] };
                    if (c.Any(i => System.Math.Abs(o.Tub.Vertices[i * 3 + 2] - z) > 1e-4)) continue;
                    if (c.Max(i => o.Tub.Vertices[i * 3]) - c.Min(i => o.Tub.Vertices[i * 3]) < 0.012) continue;      // the stringers' ends
                    for (int k = 0; k < 3; k++)
                    {
                        var (a, b) = (At(c[k]), At(c[(k + 1) % 3]));
                        if (a.CompareTo(b) > 0) (a, b) = (b, a);
                        if (a != b) edges[(a.Item1, a.Item2, b.Item1, b.Item2)] = edges.GetValueOrDefault((a.Item1, a.Item2, b.Item1, b.Item2)) + 1;
                    }
                }
                // Only the outline is open: 12 pieces along the sill, 12 along the floor and up to three down each side. A cockpit for two
                // is longer and has 24, and the raised floor under its rear seat ends on the back wall with four edges of its own.
                int pieces = rear == null ? 12 : 24, floor = rear != null && z == o.Z0 ? 4 : 0;
                Assert.InRange(edges.Values.Count(n => n == 1), 2 * pieces + 2 + floor, 2 * pieces + 6 + floor);
                Assert.All(edges.Values, n => Assert.InRange(n, 1, 2));
            }
        }

        [Fact]
        public void TheBodyOpensUnderTheCanopy()
        {
            var spec = Templates.Fighter();
            spec.Cockpit!.Open = null;
            var closed = DesignGenerator.Generate(spec);
            Assert.Null(FlightModel.Analyze(closed.Design, closed.Meshes).CockpitOpening);
            CockpitKits.Apply(spec, CockpitKits.Glass);
            var g = DesignGenerator.Generate(spec);
            Assert.True(g.Design.Cockpit!.Open);
            Assert.True(SpecFromDesign.Create(g.Design, g.Meshes).Cockpit!.Open);
            var (cut, o) = CockpitOpening.Cut(g.Design, g.Meshes);
            Assert.NotNull(o);
            var eye = g.Design.Cockpit.EyeOrDefault();
            Assert.InRange(o!.X1 - o.X0, 0.44, 0.86);
            Assert.InRange(o.Z1 - o.Z0, 1.0, 1.6);
            Assert.True(o.Floor < eye[1] - 0.6);
            // From the eye straight down: the floor, no skin in between. The skin beside and ahead of the opening is still there.
            var skin = cut.Where((m, i) => m.Role == null && (m.Materials == null || m.Materials[0] < 0 || g.Design.Materials[m.Materials[0]].Kind != MaterialDef.Glass)).ToList();
            var under = CockpitOpening.HighestAt(skin, eye[0] + 0.01, eye[2] + 0.013, eye[1]);
            Assert.True(under == null || under <= o.Floor + 1e-6, $"skin at {under}, floor at {o.Floor}");
            Assert.NotNull(CockpitOpening.HighestAt(skin, eye[0] + 0.013, o.Z1 + 0.05, eye[1]));
            // The skin that is left and the piece that went make the whole: nothing torn at the edges.
            double Area(System.Collections.Generic.IEnumerable<MeshData> ms) => ms.Where(m => m.Role == null).Sum(m => Enumerable.Range(0, m.Triangles.Length / 3).Sum(i =>
            {
                Vec3 P(int k) { int a = m.Triangles[i * 3 + k] * 3; return new Vec3(m.Vertices[a], m.Vertices[a + 1], m.Vertices[a + 2]); }
                return Vec3.Cross(P(1) - P(0), P(2) - P(0)).Length / 2;
            }));
            double gone = Area(g.Meshes) - Area(cut);
            Assert.InRange(gone, 0.9 * (o.X1 - o.X0) * (o.Z1 - o.Z0), 1.6 * (o.X1 - o.X0) * (o.Z1 - o.Z0));
            // Drag, weight and size are the closed body's: only what is seen changes.
            Assert.Equal(FlightModel.Analyze(closed.Design, closed.Meshes).WettedAreaM2, FlightModel.Analyze(g.Design, g.Meshes).WettedAreaM2, 3);
        }

        [Fact]
        public void DialsHaveReadableNumbers()
        {
            DialScale Of(string reads, double lo, double hi) => DialScale.Of(new InstrumentDef { Kind = "gauge", Reads = reads, Min = lo, Max = hi, MinDeg = 30, MaxDeg = 330 });
            var speed = Of("airspeed", 0, 1000);
            Assert.Equal(new[] { "0", "2", "4", "6", "8", "10" }, speed.Marks.Where(m => m.Label != null).Select(m => m.Label!));
            Assert.Equal("x100", speed.Times);
            Assert.Equal(new[] { "-60", "-40", "-20", "0", "20", "40", "60" }, Of("vertical-speed", -60, 60).Marks.Where(m => m.Label != null).Select(m => m.Label!));
            Assert.Equal(new[] { "E", "1/4", "1/2", "3/4", "F" }, Of("fuel", 0, 1).Marks.Where(m => m.Label != null).Select(m => m.Label!));
            Assert.Contains(Of("rpm", 0, 110).Bands, b => b.Colour == "red" && b.To == 1);
            Assert.All(new[] { ("airspeed", 0.0, 1.0), ("g", -4.0, 10.0), ("altitude", 0.0, 10000.0), ("clock", 0.0, 12.0), ("airspeed", 0.0, 437.0) }, c =>
            {
                var s = Of(c.Item1, c.Item2, c.Item3);
                Assert.InRange(s.Marks.Count(m => m.Label != null), 4, 8);
                Assert.All(s.Marks, m => Assert.InRange(m.At, -1e-9, 1 + 1e-9));
            });
            Assert.Equal(speed.Marks.Count, Of("airspeed", 5, 5).Marks.Count);      // no range set: the dial's usual one
        }

        [Fact]
        public void PagesHudAndHmdAreSavedOnlyWhenSet()
        {
            var spec = Templates.Fighter();
            CockpitKits.Apply(spec, CockpitKits.Glass);
            spec.Cockpit!.Hmd = false;
            var d = DesignGenerator.Generate(spec).Design;
            var json = JObject.FromObject(d, Newtonsoft.Json.JsonSerializer.Create(OplanePackage.Json));
            Assert.Equal(false, (bool?)json["cockpit"]!["hmd"]);
            Assert.Null(json["cockpit"]!["hud"]);
            var mfd = json["instruments"]!.First(i => (string?)i["id"] == "ck-mfd-r");
            Assert.Equal(new[] { "engine", "fuel", "weapons" }, mfd["pages"]!.Select(p => (string)p!).ToArray());
            var dials = Templates.Fighter();
            CockpitKits.Apply(dials, CockpitKits.AnalogJet);
            var plain = JObject.FromObject(DesignGenerator.Generate(dials).Design, Newtonsoft.Json.JsonSerializer.Create(OplanePackage.Json));
            Assert.Null(plain["cockpit"]!["hmd"]);
            Assert.DoesNotContain(plain["instruments"]!, i => i["pages"] != null);
            Assert.False(CockpitKits.Apply(new PlaneSpec(), CockpitKits.Glass));   // no cockpit, no kit
        }

        [Fact]
        public void CockpitChecksSayWhatIsMissing()
        {
            var spec = Templates.Fighter();
            spec.Instruments.Clear();
            var d = DesignGenerator.Generate(spec).Design;
            Assert.Contains(CockpitKits.Checks(d), n => n.StartsWith("The cockpit has no instruments"));
            CockpitKits.Apply(spec, CockpitKits.AnalogJet);
            spec.Sensors = new SensorSet();
            spec.Cockpit!.Hud = CockpitDef.HudNone;
            var notes = CockpitKits.Checks(DesignGenerator.Generate(spec).Design);
            Assert.Contains(notes, n => n.StartsWith("A screen shows the radar"));
            Assert.Contains(notes, n => n.StartsWith("No head-up display"));
            Assert.DoesNotContain(notes, n => n.StartsWith("No missile warning"));
        }

        /// <summary>A cabin with two seats side by side has two: the panel goes on across, with a second seat and stick. One in the middle has one.</summary>
        [Fact]
        public void PilotsSideBySideEachHaveASeat()
        {
            List<double> Across(PlaneSpec s, string id)
            {
                var part = s.Shapes.First(x => x.Id == CockpitKits.IdPrefix + id);
                var m = DesignGenerator.Generate(new PlaneSpec { Name = "t", Materials = s.Materials, Shapes = new List<ShapeSpec> { part } }).Meshes;
                return m.SelectMany(q => Enumerable.Range(0, q.Vertices.Length / 3).Select(k => (double)q.Vertices[k * 3])).OrderBy(x => x).ToList();
            }
            var two = Templates.UtilityHelicopter(); var seats = Across(two, "seat"); double l = seats[0], r = seats[seats.Count - 1];
            Assert.InRange(l + r, -0.05, 0.05);
            Assert.True(r - l > 1.2, $"seats from {l:0.00} to {r:0.00}");
            // One panel and glare shield from side to side, with no hole in the middle.
            foreach (string id in new[] { "panel", "glare" })
            {
                var x = Across(two, id);
                double hole = Enumerable.Range(1, x.Count - 1).Max(i => x[i] - x[i - 1]);
                Assert.True(x[0] < -0.6 && x[x.Count - 1] > 0.6 && hole < 0.08, $"{id} from {x[0]:0.00} to {x[x.Count - 1]:0.00}, widest hole {hole:0.00} m");
            }
            var screen = two.Instruments.Single(x => x.Id == CockpitKits.IdPrefix + "mfd-2");
            Assert.InRange(screen.Position[0], -0.45, -0.39);
            Assert.DoesNotContain(Templates.LightHelicopter().Instruments, x => x.Id == CockpitKits.IdPrefix + "mfd-2");
            Assert.Contains(Templates.LightHelicopter().Instruments, x => x.Id == CockpitKits.IdPrefix + "cyclic-2");
            Assert.DoesNotContain(Templates.AttackHelicopter().Instruments, x => x.Id.EndsWith("-2"));
        }

        /// <summary>The glass cockpit in a wide cabin is a flight deck: two seats, two sets of screens, one panel across. With the pilot in the middle it stays as it was.</summary>
        [Fact]
        public void AGlassCockpitWithThePilotToOneSideIsAFlightDeck()
        {
            var two = Templates.UtilityHelicopter(); double x = two.Cockpit!.EyeOrDefault()[0];
            Assert.True(CockpitKits.Apply(two, CockpitKits.Glass));
            string Id(string id) => CockpitKits.IdPrefix + id;
            foreach (string id in new[] { "mfd-l2", "mfd-c2", "mfd-r2", "stick-2" }) Assert.Equal(-System.Math.Sign(x), System.Math.Sign(two.Instruments.Single(i => i.Id == Id(id)).Position[0]));
            Assert.Equal(-x, two.Instruments.Single(i => i.Id == Id("mfd-c2")).Position[0], 3); Assert.Equal(x, two.Instruments.Single(i => i.Id == Id("mfd-c")).Position[0], 3);
            Assert.Equal(two.Instruments.Count, two.Instruments.Select(i => i.Id).Distinct().Count());
            // Changed for another kit and back, nothing of it is left over.
            int shapes = two.Shapes.Count, dials = two.Instruments.Count;
            CockpitKits.Apply(two, CockpitKits.Helicopter); Assert.DoesNotContain(two.Instruments, i => i.Id == Id("stick-2"));
            CockpitKits.Apply(two, CockpitKits.Glass); Assert.Equal((shapes, dials), (two.Shapes.Count, two.Instruments.Count));
            // Without a radar the pilot gets the map in its place, also when the copilot has one: each seat's screens are fitted by themselves.
            two.Sensors = new SensorSet { Own = true }; Assert.True(CockpitKits.Pages(two));
            string First(string id) => two.Instruments.Single(i => i.Id == Id(id)).Reads!;
            Assert.Equal(new[] { "nav", "nav" }, new[] { First("mfd-l"), First("mfd-l2") });
            Assert.DoesNotContain(two.Instruments.Where(i => i.Kind == "screen").SelectMany(i => i.AllPages()), p => p == "tactical");
            var one = Templates.Find("fighter")!.Create(); CockpitKits.Apply(one, CockpitKits.Glass); Assert.DoesNotContain(one.Instruments, i => i.Id.EndsWith("2"));
        }
    }
}
