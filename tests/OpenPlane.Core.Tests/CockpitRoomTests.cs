using System;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using Xunit;
using Xunit.Abstractions;

namespace OpenPlane.Core.Tests
{
    /// <summary>A cockpit kit stays inside the body and its canopy, however slim the nose is.</summary>
    public class CockpitRoomTests
    {
        private readonly ITestOutputHelper _out;
        public CockpitRoomTests(ITestOutputHelper o) => _out = o;

        [Fact]
        public void NothingSticksOutThroughTheSkin()
        {
            foreach (var t in Templates.All.Concat(Templates.Helicopters))
                foreach (var kind in CockpitKits.All)
                {
                    var s = t.Create();
                    if (s.Cockpit == null) continue;
                    if (!CockpitKits.Apply(s, kind)) continue;
                    Inside(s, $"{t.Id} {kind}");
                }
        }

        /// <summary>No nose skin shows between the pilot's feet and the panel: the hole in the body reaches the panel's face.</summary>
        [Fact]
        public void TheOpeningReachesThePanel()
        {
            var shorts = new System.Collections.Generic.List<string>(); var cabins = new System.Collections.Generic.List<string>();
            foreach (var t in Templates.All.Concat(Templates.Helicopters))
            {
                var s = t.Create();
                if (s.Cockpit?.Open != true) continue;
                var g = DesignGenerator.Generate(s);
                var o = OpenPlane.Core.Skin.CockpitOpening.Plan(g.Design, g.Meshes);
                var eye = s.Cockpit.EyeOrDefault();
                _out.WriteLine($"{t.Id}: " + (o == null ? "closed" : $"{o.Z0 - eye[2]:0.00} to {o.Z1 - eye[2]:0.00}, {o.X1 - o.X0:0.00} wide, floor {o.Floor - eye[1]:0.00}"));
                // A crew inside the body, behind windows cut in its skin (the Heron, the Shrike), has a roof and no hole under a canopy.
                if (o == null && s.Openings.Any(w => w.Kind == OpeningSpec.Glass)) { cabins.Add(t.Id); continue; }
                if (o == null || o.Z1 - eye[2] < 0.60) shorts.Add(t.Id);
            }
            Assert.True(shorts.Count == 0, string.Join(", ", shorts));
            Assert.Equal(new[] { "bomber", "heli-attack", "heli-transport" }, cabins);
        }

        /// <summary>Under a canopy that ends in a point the opening narrows with it: no hole beside the glass, and nothing but the hole is cut.</summary>
        [Fact]
        public void TheOpeningStaysUnderTheGlass()
        {
            foreach (var t in Templates.All.Where(t => t.Id != "blank"))
            {
                var g = DesignGenerator.Generate(t.Create());
                var (cut, o) = OpenPlane.Core.Skin.CockpitOpening.Cut(g.Design, g.Meshes);
                if (o == null) { _out.WriteLine($"{t.Id}: no opening"); continue; }
                double mid = (o.X0 + o.X1) / 2, top = o.Top + 1.5;
                bool Glass(double x, double y, double z) => OpenPlane.Core.Skin.CockpitOpening.UnderGlass(g.Design, g.Meshes, x, y, z);
                int bare = 0, all = 0;
                for (int i = 1; i < 40; i++)
                    foreach (double s in new[] { -1.0, 1.0 })
                    {
                        double z = o.Z0 + (o.Z1 - o.Z0) * i / 40; all++;
                        if (!Glass(mid + s * (o.HalfAt(z) - 0.02), o.SkinAt(mid + s * (o.HalfAt(z) - 0.02), z) - 0.05 ?? o.Floor, z)) bare++;
                    }
                double Area(System.Collections.Generic.IEnumerable<MeshData> of, bool inside) => of.Where(m => m.Role == null && m.Motion == null).Sum(m => Enumerable.Range(0, m.Triangles.Length / 3).Sum(k =>
                {
                    double[] P(int c) { int v = m.Triangles[k * 3 + c] * 3; return new double[] { m.Vertices[v], m.Vertices[v + 1], m.Vertices[v + 2] }; }
                    double[] a = P(0), b = P(1), c = P(2);
                    if (inside && !o.Holds((a[0] + b[0] + c[0]) / 3, (a[1] + b[1] + c[1]) / 3, (a[2] + b[2] + c[2]) / 3)) return 0;
                    double ux = b[0] - a[0], uy = b[1] - a[1], uz = b[2] - a[2], wx = c[0] - a[0], wy = c[1] - a[1], wz = c[2] - a[2];
                    double nx = uy * wz - uz * wy, ny = uz * wx - ux * wz, nz = ux * wy - uy * wx; return System.Math.Sqrt(nx * nx + ny * ny + nz * nz) / 2;
                }));
                double hole = Area(g.Meshes, false) - Area(cut, false), flat = Enumerable.Range(0, 200).Sum(i => 2 * o.HalfAt(o.Z0 + (o.Z1 - o.Z0) * (i + 0.5) / 200)) * (o.Z1 - o.Z0) / 200;
                _out.WriteLine($"{t.Id}: {o.X1 - o.X0:0.00} x {o.Z1 - o.Z0:0.00} m, narrows {o.RearSlope:0.00} behind {o.ZRear - o.Z0:0.00} m and {o.FrontSlope:0.00} ahead of {o.Z1 - o.ZFront:0.00} m; {bare} of {all} places at its edge without glass; cut {hole:0.000} m2 of skin for a hole of {flat:0.000} m2");
                Assert.True(bare <= all / 10, $"{t.Id}: {bare} of {all}");
                // What is cut is the opening, seen from above: not less, and not much more (a rounded back, the skin of one more piece).
                Assert.InRange(hole, flat * 0.97, flat * 2.6);
            }
        }

        /// <summary>The panel stands in a cowl that comes down to the body's edge and runs forward onto the nose: nothing floats.</summary>
        [Theory, InlineData(CockpitKits.AnalogJet), InlineData(CockpitKits.Glass), InlineData(CockpitKits.StrikeFighter)]
        public void ThePanelStandsInACowl(string kind)
        {
            var s = Templates.Fighter();
            CanopyFit.Apply(s); CockpitKits.Seat(s); Assert.True(CockpitKits.Apply(s, kind));
            var g = DesignGenerator.Generate(s); var o = OpenPlane.Core.Skin.CockpitOpening.Plan(g.Design, g.Meshes)!;
            var eye = s.Cockpit!.EyeOrDefault(); var cowl = s.Shapes.First(x => x.Id == "ck-cowl");
            var at = cowl.Vertices.Select(v => new[] { v[0] + cowl.Position[0], v[1] + cowl.Position[1], v[2] + cowl.Position[2] }).ToList();
            Assert.True(at.Min(v => v[1]) < o.SideSill(eye[2] + 0.63) + 0.005, "it stops above the body's edge");
            var tip = at.OrderByDescending(v => v[2]).First();
            Assert.True(tip[2] > eye[2] + 0.85, "it doesn't reach the nose");
            Assert.True(at.Where(v => v[2] > tip[2] - 0.01).Max(v => v[1]) < (o.SkinAt(eye[0], tip[2]) ?? 9) + 0.03, "it ends in the air");
            Inside(s, "cowl " + kind);

            // Ahead of the opening it covers the skin out to the glass and ends there: no black patch with an edge of its own across the nose.
            var flat = new MeshData { Vertices = at.SelectMany(v => v).Select(v => (float)v).ToArray(), Triangles = cowl.Faces.SelectMany(f => Enumerable.Range(1, f.Length - 2).SelectMany(i => new[] { f[0], f[i], f[i + 1] })).ToArray() };
            var glass = s.Shapes.First(x => x.Id == CanopyFit.GlassId); var rim = Enumerable.Range(0, glass.Vertices.Count / 29).Select(i => glass.Vertices[i * 29]).Select(v => (Half: System.Math.Abs(v[0]), Z: v[2] + glass.Position[2])).OrderBy(v => v.Z).ToList();
            double Glass(double z) { int i = rim.FindIndex(r => r.Z >= z); var (a, b) = (rim[i - 1], rim[i]); return a.Half + (b.Half - a.Half) * (z - a.Z) / (b.Z - a.Z); }
            int seen = 0;
            for (double z = o.Z1 + 0.02; z < tip[2] - 0.05; z += 0.03)
                for (double x = 0; x < 0.6; x += 0.02)
                {
                    double? skin = o.SkinAt(eye[0] + x, z), over = OpenPlane.Core.Skin.CockpitOpening.HighestAt(new[] { flat }, eye[0] + x, z, eye[1] + 0.3); if (skin == null) break;
                    if (x < Glass(z) - 0.035) { seen++; Assert.True(over > skin, $"{kind}: the skin comes through the cowl at {x:0.00}, {z - eye[2]:0.00}"); }
                    if (x > Glass(z) + 0.005) Assert.False(over > skin + 0.001, $"{kind}: the cowl lies outside the glass at {x:0.00}, {z - eye[2]:0.00}");
                }
            Assert.True(seen > 20, "nothing was looked at");
        }

        /// <summary>"Seat the pilot": the body's edge comes to the shoulder from a seat too high or too low, and kit and canopy follow.</summary>
        [Theory, InlineData(0.20), InlineData(-0.10)]
        public void ThePilotIsSeatedAtTheShoulder(double off)
        {
            var s = Templates.Fighter(); CockpitKits.Seat(s);
            var eye = s.Cockpit!.EyeOrDefault(); double right = eye[1];
            s.Cockpit.Eye = new[] { eye[0], eye[1] + off, eye[2] };
            CanopyFit.Apply(s); CockpitKits.Apply(s, CockpitKits.Glass);
            Assert.NotNull(CockpitKits.Seat(s));
            Assert.InRange(s.Cockpit.EyeOrDefault()[1], right - 0.03, right + 0.03);
            Assert.InRange(s.Instruments.First(i => i.Id == "ck-mfd-c").Position[1], right - 0.36, right - 0.24);
            Inside(s, "seated");
        }

        [Fact]
        public void ASlimNoseGetsASmallerPanel()
        {
            var wide = Templates.Fighter(); var slim = Templates.Fighter();
            foreach (var r in slim.Fuselages[0].Rings) r.Width *= 0.75;
            CanopyFit.Apply(slim);
            CockpitKits.Apply(wide, CockpitKits.Glass); CockpitKits.Apply(slim, CockpitKits.Glass);
            double Screen(PlaneSpec s) => s.Instruments.First(i => i.Id == "ck-mfd-l").Size;
            _out.WriteLine($"screens {Screen(wide):0.000} -> {Screen(slim):0.000}");
            Assert.InRange(Screen(slim), 0.55 * 0.18 - 1e-6, Screen(wide) - 0.005);
            Inside(slim, "slim");
            // Its screens stay on their bezels, a little in front of the board's face, and don't touch each other.
            var m = new[] { "ck-mfd-l", "ck-mfd-c", "ck-mfd-r" }.Select(id => slim.Instruments.First(i => i.Id == id)).ToList();
            for (int i = 0; i < 2; i++) Assert.True(m[i + 1].Position[0] - m[i].Position[0] > m[i].Size * 1.1);
        }

        private void Inside(PlaneSpec s, string what)
        {
            var eye = s.Cockpit!.EyeOrDefault();
            var room = new CockpitRoom(s, eye);
            double worst = 0; string where = "";
            foreach (var x in s.Shapes.Where(x => x.Id.StartsWith(CockpitKits.IdPrefix)))
                foreach (var v in x.Vertices)
                {
                    double at = v[0] + x.Position[0] - eye[0], dx = System.Math.Abs(at), dy = v[1] + x.Position[1] - eye[1], dz = v[2] + x.Position[2] - eye[2];
                    double by = dx - room.Side(dy, dz, at < 0 ? -1 : 1);
                    if (by > worst) { worst = by; where = $"{x.Name} at {dx:0.00},{dy:0.00},{dz:0.00}"; }
                }
            _out.WriteLine($"{what}: panel room {room.Half(-0.44, -0.18, 0.595, 0.665):0.00}, console room {room.Half(-0.73, -0.53, -0.28, 0.46):0.00}, screens {s.Instruments.Where(i => i.Kind == "screen").Select(i => i.Size).DefaultIfEmpty().Max():0.000}; out by {worst:0.000} {where}");
            Assert.True(worst < CockpitRoom.Skin, $"{what}: {where} sticks out {worst:0.000} m");
            foreach (var i in s.Instruments.Where(i => i.Id?.StartsWith(CockpitKits.IdPrefix) == true && i.Kind != "hud"))
                Assert.True(System.Math.Abs(i.Position[0] - eye[0]) + i.Size / 2 * (i.Kind == "lever" ? 0.2 : 1) < room.Side(i.Position[1] - eye[1], i.Position[2] - eye[2], i.Position[0] < eye[0] ? -1 : 1) + CockpitRoom.Skin, $"{what}: {i.Name} sticks out");
        }
    }
}
