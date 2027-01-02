using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;
using OpenPlane.Core.Physics;
using OpenPlane.Core.Skin;
using Xunit;

namespace OpenPlane.Core.Tests
{
    /// <summary>A model part becomes a working wing, flap, leg or body: measured right, worn by the part, cut where it moves.</summary>
    public class MakePartTests
    {
        private static WingSpec Known(bool vertical = false) => new WingSpec
        {
            Id = "w0", Name = "Known", Mirror = !vertical, Vertical = vertical, Root = vertical ? new[] { 0, 0.8, -3.0 } : new[] { 0.9, 0.15, 1.2 }, Span = vertical ? 2.4 : 4.6, RootChord = 3.1, TipChord = 1.1,
            SweepDeg = 38, DihedralDeg = vertical ? 0 : -3, IncidenceDeg = vertical ? 0 : 1.5, TwistDeg = vertical ? 0 : -2, ThicknessRatio = 0.06,
        };

        /// <summary>What a wing looks like, as a model part (all its pieces in one mesh).</summary>
        private static ShapeSpec Model(string id, IEnumerable<WingPanel> panels, Func<SurfaceDef, bool>? only = null, bool panel = true)
        {
            var s = new ShapeSpec { Id = id, Name = id };
            var at = new Dictionary<(long, long, long), int>();
            var d = new AircraftDesign { Wings = panels.ToList() };
            var shapes = WingShape.Of(d);
            for (int i = 0; i < d.Wings.Count; i++)
                foreach (var m in (panel ? new[] { shapes[i].Panel() } : new SkinMesh[0]).Concat(d.Wings[i].Surfaces.Where(x => only == null || only(x)).Select(x => shapes[i].Surface(x, false))))
                    for (int t = 0; t + 2 < m.Triangles.Count; t += 3)
                    {
                        var f = new int[3];
                        for (int k = 0; k < 3; k++)
                        {
                            var p = m.P(m.Triangles[t + k]); var key = ((long)System.Math.Round(p.X * 1e5), (long)System.Math.Round(p.Y * 1e5), (long)System.Math.Round(p.Z * 1e5));
                            if (!at.TryGetValue(key, out f[k])) { at[key] = f[k] = s.Vertices.Count; s.Vertices.Add(p.ToArray()); }
                        }
                        if (f.Distinct().Count() == 3) s.Faces.Add(f);
                    }
            return s;
        }

        private static PlaneSpec Plane(params ShapeSpec[] shapes) => new PlaneSpec
        {
            Name = "Test", Shapes = shapes.ToList(),
            Fuselages = new List<FuselageSpec> { new FuselageSpec { Id = "f", Rings = new List<FuselageRing> { new FuselageRing { Z = 6, Width = 0.2, Height = 0.2 }, new FuselageRing { Z = 2, Width = 1.8, Height = 1.6 }, new FuselageRing { Z = -6, Width = 1.2, Height = 1.2 } } } },
        };

        private static void Apply(PlaneSpec spec, MakePart.Result r)
        {
            foreach (var w in r.Wings) { spec.Wings.RemoveAll(x => x.Id == w.Id); spec.Wings.Add(w); }
            spec.Gear.AddRange(r.Gear); spec.Fuselages.AddRange(r.Fuselages); spec.Shapes.RemoveAll(s => r.Remove.Contains(s.Id));
            foreach (var c in r.Shapes) { var s = spec.Shapes.Single(x => x.Id == c.Id); s.Covers = c.Covers; if (c.Motion != null) s.Motion = c.Motion; }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheSameWingComesBackOut(bool vertical)
        {
            var known = Known(vertical);
            var r = MakePart.Make(Plane(Model("m", DesignGenerator.BuildWing(known))), new[] { "m" }, vertical ? MakePart.Fin : MakePart.Wing);
            var w = Assert.Single(r.Wings);
            Assert.Equal(!vertical, w.Mirror); Assert.Equal(vertical, w.Vertical);
            Assert.InRange(w.Span, known.Span - 0.05, known.Span + 0.05);
            Assert.InRange(w.RootChord, known.RootChord - 0.06, known.RootChord + 0.06);
            Assert.InRange(w.TipChord, known.TipChord - 0.08, known.TipChord + 0.08);
            Assert.InRange(w.SweepDeg, 37.4, 38.6);
            Assert.InRange(w.DihedralDeg, known.DihedralDeg - 0.4, known.DihedralDeg + 0.4);
            Assert.InRange(w.IncidenceDeg, known.IncidenceDeg - 0.3, known.IncidenceDeg + 0.3);
            Assert.InRange(w.TwistDeg, known.TwistDeg - 0.4, known.TwistDeg + 0.4);
            Assert.InRange(w.ThicknessRatio, 0.052, 0.068);
            for (int i = 0; i < 3; i++) Assert.InRange(w.Root[i], known.Root[i] - 0.06, known.Root[i] + 0.06);
            Assert.Null(w.Section);
            Assert.Equal("wing:" + w.Id, r.Select);
            Assert.Equal(w.Id, Assert.Single(r.Shapes).Covers!.Part);
        }

        [Fact]
        public void TwoHalvesAreOneWing()
        {
            var panels = DesignGenerator.BuildWing(Known());
            var spec = Plane(Model("right", panels.Take(1)), Model("left", panels.Skip(1)));
            var r = MakePart.Make(spec, new[] { "left" }, MakePart.Wing);
            Assert.True(r.Wings[0].Mirror); Assert.Equal(new[] { "left", "right" }, r.Shapes.Select(s => s.Id).OrderBy(x => x));
            Assert.InRange(r.Wings[0].Root[0], 0.85, 0.95);
        }

        [Fact]
        public void TheModelIsCutWhereItMovesAndTheWingDoesTheFlying()
        {
            var spec = Plane(Model("m", DesignGenerator.BuildWing(Known())));
            Apply(spec, MakePart.Make(spec, new[] { "m" }, MakePart.Wing));
            var made = DesignGenerator.Generate(spec); var d = made.Design;
            var worn = made.Meshes.Where(m => m.Role == MeshData.Cover).ToList();
            // Both sides: the wing, its flap and its aileron.
            Assert.Equal(6, worn.Count);
            Assert.Equal(2, worn.Count(m => m.Covers!.Surface == null));
            Assert.Single(d.Fuselages);   // (only the body itself)
            foreach (var m in worn.Where(m => m.Covers!.Surface != null))
            {
                var s = d.Wings[m.Covers!.Wing!.Value].Surfaces[m.Covers.Surface!.Value];
                Assert.True(ModelCut.Moves(s));
                // Every corner of the piece lies behind its hinge, but for the round nose.
                var a = Vec3.FromArray(s.RootLeading); var b = Vec3.FromArray(s.TipLeading); var back = Vec3.FromArray(s.RootTrailing) - a;
                var n = Vec3.Cross((b - a).Normalized, Vec3.Up); if (Vec3.Dot(n, back) < 0) n = n * -1;
                Assert.All(Points(m), p => Assert.True(Vec3.Dot(p - a, n) > -0.12));
                Assert.True(Closed(m) < 0.02, $"{Closed(m):0.000} of its edges are open");
            }
            // Cut up, it is still all there.
            Assert.InRange(worn.Sum(Volume), 0.97 * Volume(ShapeMesh.ToMeshData(spec.Shapes[0])), 1.05 * Volume(ShapeMesh.ToMeshData(spec.Shapes[0])));
            // And the plane weighs and flies as the one with a plain wing.
            var plain = Plane(); plain.Wings.Add(spec.Wings[0]); plain.Shapes.Clear();
            var without = DesignGenerator.Generate(plain);
            var f1 = FlightModel.Analyze(d, made.Meshes); var f2 = FlightModel.Analyze(without.Design, without.Meshes);
            Assert.Equal(f2.EmptyMassKg, f1.EmptyMassKg, 3); Assert.Equal(f2.CenterOfMass[2], f1.CenterOfMass[2], 4);
            // The wing gone, its model is a loose shape again.
            spec.Wings.Clear();
            var loose = DesignGenerator.Generate(spec);
            Assert.DoesNotContain(loose.Meshes, m => m.Role == MeshData.Cover); Assert.Equal(2, loose.Design.Fuselages.Count);
        }

        [Fact]
        public void AFoldingWingIsCutAtItsHinge()
        {
            var spec = Plane(Model("m", DesignGenerator.BuildWing(Known())));
            Apply(spec, MakePart.Make(spec, new[] { "m" }, MakePart.Wing));
            spec.Wings[0].Fold = new FoldDef { At = 0.6 };
            var made = DesignGenerator.Generate(spec);
            var panels = made.Meshes.Where(m => m.Role == MeshData.Cover && m.Covers!.Surface == null).ToList();
            Assert.Equal(new[] { 0, 1, 2, 3 }, panels.Select(m => m.Covers!.Wing!.Value).OrderBy(x => x));
            foreach (var m in panels)
            {
                var w = made.Design.Wings[m.Covers!.Wing!.Value];
                double lo = System.Math.Min(System.Math.Abs(w.RootLeading[0]), System.Math.Abs(w.TipLeading[0])), hi = System.Math.Max(System.Math.Abs(w.RootLeading[0]), System.Math.Abs(w.TipLeading[0]));
                Assert.All(Points(m), p => Assert.InRange(System.Math.Abs(p.X), lo - 0.12, hi + 0.12));
            }
        }

        [Fact]
        public void AFlapOfItsOwnIsTheWholeSurface()
        {
            var known = Known(); known.Surfaces.Add(new SurfaceSpec { Type = "aileron", FromPct = 60, ToPct = 92, ChordPct = 26 });
            var panels = DesignGenerator.BuildWing(known);
            var spec = Plane(Model("box", panels, x => x.Role == "fixed"), Model("ail", panels, x => x.Role == "aileron", false));
            var refused = Assert.Throws<MeshOpException>(() => MakePart.Make(spec, new[] { "ail" }, "aileron"));
            Assert.Contains("first", refused.Message);
            Apply(spec, MakePart.Make(spec, new[] { "box" }, MakePart.Wing));
            var r = MakePart.Make(spec, new[] { "ail" }, "aileron");
            Apply(spec, r);
            var w = Assert.Single(spec.Wings); var s = w.Surfaces.Single(x => x.Id != null);
            Assert.InRange(s.FromPct, 57, 63); Assert.InRange(s.ToPct, 89, 95); Assert.InRange(s.ChordPct, 22, 31);
            Assert.DoesNotContain(w.Surfaces, x => x.Id == null && x.Type == "aileron");
            Assert.InRange(w.RootChord, 3.04, 3.16);
            var made = DesignGenerator.Generate(spec);
            var own = made.Meshes.Where(m => m.Role == MeshData.Cover && m.Name == "ail").ToList();
            Assert.Equal(2, own.Count);
            Assert.All(own, m => Assert.Equal("aileron", made.Design.Wings[m.Covers!.Wing!.Value].Surfaces[m.Covers.Surface!.Value].Role));
            // Named parts sort themselves out when all of the wing is picked at once.
            var again = Plane(Model("Wing", panels, x => x.Role == "fixed"), Model("Aileron_LR", panels, x => x.Role == "aileron", false));
            var all = MakePart.Make(again, new[] { "Wing", "Aileron_LR" }, MakePart.Wing);
            Assert.Equal("aileron", Assert.Single(all.Wings[0].Surfaces).Type);
        }

        [Fact]
        public void ALegGetsItsWheelAndFolds()
        {
            var leg = Leg(1.2, -0.7, 0.34);
            var spec = Plane(leg); leg.Mirror = true;
            var r = MakePart.Make(spec, new[] { "leg" }, MakePart.Gear);
            var g = Assert.Single(r.Gear);
            Assert.Equal("main", g.Kind); Assert.True(g.Mirror);
            Assert.InRange(g.WheelRadius, 0.31, 0.37); Assert.InRange(g.Position[0], 1.1, 1.3); Assert.InRange(g.Position[2], -0.75, -0.65);
            Assert.InRange(g.Position[1] - g.StrutLength - g.WheelRadius, -2.02, -1.98);   // (it stands on the model's own wheel)
            Apply(spec, r);
            var made = DesignGenerator.Generate(spec);
            var legs = made.Meshes.Where(m => m.Role == MeshData.Cover).ToList();
            Assert.Equal(new int?[] { 0, 1 }, legs.Select(m => m.Covers!.Gear)); Assert.All(legs, m => Assert.True(m.Motion!.Reverse));
            Assert.True(Points(legs[0]).Average(p => p.X) > 0 && made.Design.Gear[0].Position[0] > 0);
            // In the middle and in front it is a nose leg, one of it.
            var nose = MakePart.Make(Plane(Leg(0, 4, 0.25)), new[] { "leg" }, MakePart.Gear).Gear[0];
            Assert.Equal("nose", nose.Kind); Assert.False(nose.Mirror); Assert.True(nose.Steerable); Assert.Equal(0, nose.Position[0]);
        }

        [Theory]
        [InlineData("Main_Wing.L", "wing")] [InlineData("wing", "wing")] [InlineData("Wingtip rail", null)] [InlineData("Wing_Pylon_1", null)] [InlineData("Static wicks, wing", null)]
        [InlineData("StabilatorRight", "tail")] [InlineData("Canard", "tail")] [InlineData("Vertical Stabilizer", "fin")] [InlineData("Fin (left)", "fin")] [InlineData("Fin pod, upper", null)]
        [InlineData("Flap fairing (left).001", null)] [InlineData("Aileron_LR", "aileron")] [InlineData("Main gear door", null)] [InlineData("NoseWheel", "gear")] [InlineData("Landing_Gear", "gear")] [InlineData("Cube.003", null)]
        [InlineData("Finish", null)] [InlineData("Rudder pedals", null)] [InlineData("Belly strake (left)", null)] [InlineData(null, null)]
        public void NamesSayWhatAPartIs(string? name, string? kind) => Assert.Equal(kind, MakePart.KindNamed(name));

        [Fact]
        public void AWholeModelWorksAtOnce()
        {
            var known = Known(); known.Surfaces.Add(new SurfaceSpec { Type = "aileron", FromPct = 60, ToPct = 92, ChordPct = 26 });
            var tail = Known(); tail.Root = new[] { 0.6, 0.1, -4.4 }; tail.Span = 1.8; tail.RootChord = 1.4; tail.TipChord = 0.7; tail.TwistDeg = tail.IncidenceDeg = 0;
            var panels = DesignGenerator.BuildWing(known);
            ShapeSpec Named(ShapeSpec s, string name) { s.Id = s.Name = name; return s; }
            var spec = Plane(Model("Main_Wing", panels, x => x.Role == "fixed"), Model("Aileron", panels, x => x.Role == "aileron", false), Model("Vertical_Stabilizer", DesignGenerator.BuildWing(Known(true))),
                Model("Stabilizer.L", DesignGenerator.BuildWing(tail).Skip(1)), Model("Stabilizer.R", DesignGenerator.BuildWing(tail).Take(1)), Named(Leg(1.2, -0.7, 0.34), "Main gear R"), Named(Leg(-1.2, -0.7, 0.34), "Main gear L"), Named(Leg(0, 4, 0.25), "Nose gear"),
                Named(Leg(3, 1, 0.1), "Pylon"));
            var r = MakePart.MakeAll(spec);
            Assert.Equal(new[] { "Fin", "Tailplane", "Wing" }, r.Wings.Select(w => w.Name).OrderBy(x => x)); Assert.Equal(new[] { "main", "nose" }, r.Gear.Select(g => g.Kind).OrderBy(x => x));
            Assert.True(r.Gear.Single(g => g.Kind == "main").Mirror); Assert.True(r.Wings.Single(w => w.Name == "Tailplane").Mirror); Assert.False(r.Wings.Single(w => w.Name == "Fin").Mirror);
            Assert.Equal("aileron", Assert.Single(r.Wings.Single(w => w.Name == "Wing").Surfaces).Type);   // (the flap a plain wing gets is not on the model)
            Assert.Empty(r.Notes); Assert.Contains("main gear", r.Message); Assert.Contains("ailerons", r.Message);
            Assert.Null(spec.Shapes.Single(s => s.Id == "Pylon").Covers); Assert.Equal(8, spec.Shapes.Count(s => s.Covers != null));
            Assert.Contains("Make it work as", Assert.Throws<MeshOpException>(() => MakePart.MakeAll(Plane(Named(Leg(0, 1, 0.3), "Cube.001")))).Message);
        }

        /// <summary>A wheel (its axle across the plane, its lowest point 2 m down) under a strut 1.6 m high.</summary>
        private static ShapeSpec Leg(double x, double z, double radius)
        {
            var s = new ShapeSpec { Id = "leg", Name = "leg" };
            void Box(double x0, double x1, double y0, double y1, double z0, double z1)
            {
                int n = s.Vertices.Count;
                foreach (double a in new[] { x0, x1 }) foreach (double b in new[] { y0, y1 }) foreach (double c in new[] { z0, z1 }) s.Vertices.Add(new[] { a, b, c });
                foreach (var f in new[] { new[] { 0, 1, 3, 2 }, new[] { 4, 6, 7, 5 }, new[] { 0, 4, 5, 1 }, new[] { 2, 3, 7, 6 }, new[] { 0, 2, 6, 4 }, new[] { 1, 5, 7, 3 } }) s.Faces.Add(f.Select(i => i + n).ToArray());
            }
            Box(x - 0.05, x + 0.05, -2 + radius, -0.4, z - 0.05, z + 0.05);
            int first = s.Vertices.Count; const int N = 32;
            for (int side = 0; side < 2; side++) for (int i = 0; i < N; i++) { double a = 2 * System.Math.PI * i / N; s.Vertices.Add(new[] { x + (side == 0 ? -0.1 : 0.1), -2 + radius + radius * System.Math.Cos(a), z + radius * System.Math.Sin(a) }); }
            for (int i = 0; i < N; i++) s.Faces.Add(new[] { first + i, first + (i + 1) % N, first + N + (i + 1) % N, first + N + i });
            s.Faces.Add(Enumerable.Range(0, N).Select(i => first + N - 1 - i).ToArray()); s.Faces.Add(Enumerable.Range(0, N).Select(i => first + N + i).ToArray());
            return s;
        }

        [Fact]
        public void ABodyIsMadeOfRings()
        {
            var known = Plane().Fuselages[0];
            var mesh = FuselageLoft.Build(known); var poly = ShapeMesh.FromMesh(mesh);
            var spec = Plane(); spec.Fuselages.Clear();
            spec.Shapes.Add(new ShapeSpec { Id = "body", Name = "Hull", Vertices = poly.Vertices.Select(v => v.ToArray()).ToList(), Faces = poly.Faces.ToList() });
            var r = MakePart.Make(spec, new[] { "body" }, MakePart.Body);
            Assert.Equal(new[] { "body" }, r.Remove);
            var f = Assert.Single(r.Fuselages); Assert.InRange(f.Rings.Count, 3, 24);
            Assert.Equal(f.Rings.OrderByDescending(x => x.Z).Select(x => x.Z), f.Rings.Select(x => x.Z));
            Assert.InRange(Volume(FuselageLoft.Build(f)) / Volume(mesh), 0.96, 1.03);
        }

        private static IEnumerable<Vec3> Points(MeshData m) => Enumerable.Range(0, m.Vertices.Length / 3).Select(i => new Vec3(m.Vertices[i * 3], m.Vertices[i * 3 + 1], m.Vertices[i * 3 + 2]));

        private static double Volume(MeshData m)
        {
            double v = 0; var p = Points(m).ToArray();
            for (int i = 0; i + 2 < m.Triangles.Length; i += 3) v += Vec3.Dot(p[m.Triangles[i]], Vec3.Cross(p[m.Triangles[i + 1]], p[m.Triangles[i + 2]])) / 6;
            return v;
        }

        /// <summary>The length of its edges that no second triangle joins nearby, as a share of all of them.</summary>
        private static double Closed(MeshData m)
        {
            var p = Points(m).ToArray(); var open = new List<(Vec3 a, Vec3 b)>(); double all = 0;
            var edges = new Dictionary<((long, long, long), (long, long, long)), (int n, Vec3 a, Vec3 b)>();
            (long, long, long) K(Vec3 v) => ((long)System.Math.Round(v.X * 1e4), (long)System.Math.Round(v.Y * 1e4), (long)System.Math.Round(v.Z * 1e4));
            for (int i = 0; i + 2 < m.Triangles.Length; i += 3)
                for (int e = 0; e < 3; e++)
                {
                    var a = p[m.Triangles[i + e]]; var b = p[m.Triangles[i + (e + 1) % 3]]; var key = K(a).CompareTo(K(b)) < 0 ? (K(a), K(b)) : (K(b), K(a));
                    edges[key] = edges.TryGetValue(key, out var had) ? (had.n + 1, a, b) : (1, a, b); all += (b - a).Length;
                }
            // A closed cut has corners of its own, so its edge only has to run along the cut's.
            var lone = edges.Values.Where(x => x.n == 1).ToList(); double left = 0;
            foreach (var x in lone)
            {
                var mid = (x.a + x.b) / 2;
                if (!lone.Any(y => !(y.a.Equals(x.a) && y.b.Equals(x.b)) && Off(mid, y.a, y.b) < 0.004)) left += (x.b - x.a).Length;
            }
            return left / all;
        }

        private static double Off(Vec3 p, Vec3 a, Vec3 b) { var d = b - a; double t = d.LengthSquared < 1e-12 ? 0 : System.Math.Max(0, System.Math.Min(1, Vec3.Dot(p - a, d) / d.LengthSquared)); return (p - a - d * t).Length; }
    }
}
