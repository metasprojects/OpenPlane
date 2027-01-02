using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using OpenPlane.Core.Skin;
using Xunit;

namespace OpenPlane.Core.Tests
{
    /// <summary>Weapon bays cut out of the belly, armour and self-sealing tanks.</summary>
    public class WeaponBayTests
    {
        /// <summary>A round body 12 m long and 2.4 m across, along z, its normals outward.</summary>
        private static MeshData Tube(double r = 1.2, double half = 6, int around = 48, int along = 24)
        {
            var v = new List<float>(); var t = new List<int>();
            for (int i = 0; i <= along; i++)
                for (int k = 0; k < around; k++)
                {
                    double a = 2 * System.Math.PI * k / around;
                    v.Add((float)(r * System.Math.Cos(a))); v.Add((float)(r * System.Math.Sin(a))); v.Add((float)(-half + 2 * half * i / along));
                }
            for (int i = 0; i < along; i++)
                for (int k = 0; k < around; k++)
                {
                    int a = i * around + k, b = i * around + (k + 1) % around, c = a + around, d = b + around;
                    t.AddRange(new[] { a, c, b, b, c, d });
                }
            return new MeshData { Name = "body", Vertices = v.ToArray(), Triangles = t.ToArray(), TriangleMaterials = new int[t.Count / 3] };
        }

        private static AircraftDesign With(params double[][] inside)
        {
            var d = new AircraftDesign();
            foreach (var p in inside) d.Hardpoints.Add(new HardpointDef { Position = p, Internal = true });
            return d;
        }

        private static double Area(IEnumerable<MeshData> ms)
        {
            double sum = 0;
            foreach (var m in ms)
                for (int i = 0; i + 2 < m.Triangles.Length; i += 3)
                {
                    double[] P(int k) => new double[] { m.Vertices[m.Triangles[i + k] * 3], m.Vertices[m.Triangles[i + k] * 3 + 1], m.Vertices[m.Triangles[i + k] * 3 + 2] };
                    double[] a = P(0), b = P(1), c = P(2), u = { b[0] - a[0], b[1] - a[1], b[2] - a[2] }, w = { c[0] - a[0], c[1] - a[1], c[2] - a[2] };
                    double x = u[1] * w[2] - u[2] * w[1], y = u[2] * w[0] - u[0] * w[2], z = u[0] * w[1] - u[1] * w[0];
                    sum += 0.5 * System.Math.Sqrt(x * x + y * y + z * z);
                }
            return sum;
        }

        [Fact]
        public void APairOfStationsSharesOneBayWithTwoDoors()
        {
            var body = Tube();
            var (now, bays) = WeaponBay.Cut(With(new[] { -0.4, -0.3, 0.5 }, new[] { 0.4, -0.3, 0.5 }), new[] { body });
            var bay = Assert.Single(bays);
            Assert.True(bay.HasDoors);
            Assert.Equal(2, bay.Stations.Count);
            Assert.InRange(bay.X1 - bay.X0, 1.4, 1.8);
            Assert.InRange(bay.Z1 - bay.Z0, 3.5, 4.5);
            // The doors are the skin that was taken out: nothing lost, nothing doubled.
            double before = Area(new[] { body }), rest = Area(now), doors = Area(bay.Left) + Area(bay.Right);
            Assert.InRange((rest + doors) / before, 0.9999, 1.0001);
            Assert.InRange(Area(bay.Left) / Area(bay.Right), 0.99, 1.01);
            // They lie on the belly, meet in the middle, and hang on the outer edges.
            foreach (var m in bay.Left.Concat(bay.Right))
                for (int i = 0; i < m.Vertices.Length; i += 3)
                {
                    Assert.InRange(m.Vertices[i + 1], -1.21, 0);
                    Assert.InRange(m.Vertices[i], bay.X0 - 1e-4, bay.X1 + 1e-4);
                }
            Assert.True(bay.Left.All(m => Enumerable.Range(0, m.Vertices.Length / 3).All(i => m.Vertices[i * 3] <= bay.MidX + 1e-4)));
            Assert.Equal(bay.X0, bay.LeftHingeA[0], 6); Assert.Equal(bay.X1, bay.RightHingeB[0], 6);
            Assert.InRange(bay.LeftHingeA[1], -1.0, -0.7);
            Assert.True(bay.LeftHingeB[2] > bay.LeftHingeA[2]);
            // You can look up into it: no skin of the body is left under the opening.
            Assert.Null(WeaponBay.LowestAt(now, 0.1, 0.5, 0));
            Assert.NotNull(WeaponBay.LowestAt(now, 0.1, -4, 0));
            Assert.True(bay.Inside.Triangles.Length > 0 && bay.LeftInside.Triangles.Length == bay.Left.Sum(m => m.Triangles.Length));
            Assert.InRange(bay.Outline(new[] { body }).Count, 40, 48);
        }

        /// <summary>Doors with teeth: still the very skin that was taken out, the teeth within the same opening, both sides alike, and the bay fitted out.</summary>
        [Theory, InlineData("pointed", 1, 0.3), InlineData("saw", 4, 0.15), InlineData("saw", 3, 0.2)]
        public void DoorsCanEndInTeeth(string ends, int teeth, double deep)
        {
            var body = Tube(); var at = new[] { new[] { -0.4, -0.3, 0.5 }, new[] { 0.4, -0.3, 0.5 } };
            var plain = Assert.Single(WeaponBay.Cut(With(at), new[] { body }).bays);
            var d = With(at); d.BayDoors = new BayDoorsDef { Ends = ends, Teeth = teeth, DeepM = deep };
            var (now, bays) = WeaponBay.Cut(d, new[] { body }); var bay = Assert.Single(bays);
            Assert.True(bay.HasDoors); Assert.Equal(teeth, bay.Teeth); Assert.Equal(plain.Z1, bay.Z1, 9); Assert.Equal(plain.X0, bay.X0, 9);
            double doors = Area(bay.Left) + Area(bay.Right);
            Assert.InRange((Area(now) + doors) / Area(new[] { body }), 0.9999, 1.0001);
            Assert.InRange((doors + Area(bay.Between)) / (Area(plain.Left) + Area(plain.Right)), 0.999, 1.001);
            Assert.InRange(Area(bay.Left) / Area(bay.Right), 0.99, 1.01);
            double Front(double x0, double x1) => bay.Left.Concat(bay.Right).SelectMany(m => Enumerable.Range(0, m.Vertices.Length / 3).Where(i => m.Vertices[i * 3] >= x0 && m.Vertices[i * 3] <= x1).Select(i => (double)m.Vertices[i * 3 + 2])).Max();
            double tooth = (bay.X1 - bay.X0) / teeth;
            Assert.Equal(bay.Z1, Front(bay.X0 + tooth * 0.45, bay.X0 + tooth * 0.55), 3);
            Assert.InRange(Front(bay.X0 - 1, bay.X0 + tooth * 0.02), bay.Z1 - deep - 1e-3, bay.Z1 - deep * 0.9);
            foreach (var m in new[] { bay.Inside, bay.Ribs, bay.LeftRibs, bay.RightRibs, bay.Rails, bay.Pipes })
            {
                Assert.NotEmpty(m.Triangles);
                for (int i = 0; i < m.Vertices.Length; i += 3) { Assert.InRange(m.Vertices[i], bay.X0 - 1e-4, bay.X1 + 1e-4); Assert.InRange(m.Vertices[i + 2], bay.Z0 - 1e-4, bay.Z1 + 1e-4); }
            }
            Assert.NotEmpty(bay.Outline(new[] { body })); Assert.NotEmpty(bay.MiddleSeam(new[] { body }));
        }

        [Fact]
        public void StationsFarApartGetBaysOfTheirOwn()
        {
            var (_, bays) = WeaponBay.Cut(With(new[] { 0, -0.3, 3.2 }, new[] { 0, -0.3, -2.8 }), new[] { Tube() });
            Assert.Equal(2, bays.Count);
            Assert.All(bays, b => Assert.True(b.HasDoors));
            Assert.True(bays[0].Z0 > bays[1].Z1 || bays[1].Z0 > bays[0].Z1);
        }

        [Fact]
        public void BaysKeepClearOfEachOtherAndOfTheBellysEnd()
        {
            // One behind the other, closer than two stores are long; and one on each side of a middle one.
            foreach (var stations in new[]
            {
                new[] { new[] { 0, -0.6, 1.4 }, new[] { 0, -0.6, -1.6 } },
                new[] { new[] { 0, -0.6, 0.5 }, new[] { 1.0, -0.6, 0.5 }, new[] { -1.0, -0.6, 0.5 } },
            })
            {
                var (_, bays) = WeaponBay.Cut(With(stations), new[] { Tube(1.8) });
                Assert.Equal(stations.Length, bays.Count);
                Assert.All(bays, b => Assert.True(b.HasDoors));
                for (int i = 0; i < bays.Count; i++)
                    for (int k = i + 1; k < bays.Count; k++)
                        Assert.True(bays[i].X1 <= bays[k].X0 - 0.1 || bays[k].X1 <= bays[i].X0 - 0.1 || bays[i].Z1 <= bays[k].Z0 - 0.1 || bays[k].Z1 <= bays[i].Z0 - 0.1);
                foreach (var b in bays)
                    foreach (int s in b.Stations)
                    { Assert.InRange(stations[s][0], b.X0, b.X1); Assert.InRange(stations[s][2], b.Z0, b.Z1); }
            }
            // A pod that ends 1 m ahead of the station, under a longer body: the opening stops before the pod's lip.
            var pod = Tube(0.9, 4); var body = Tube(0.5, 8);
            for (int i = 1; i < pod.Vertices.Length; i += 3) pod.Vertices[i] -= 0.8f;
            for (int i = 2; i < pod.Vertices.Length; i += 3) pod.Vertices[i] -= 3f;
            var one = Assert.Single(WeaponBay.Cut(With(new[] { 0, -1.2, 0.0 }), new[] { body, pod }).bays);
            Assert.InRange(one.Z1, 0.5, 0.81);
            Assert.InRange(one.Z0, -2.3, -2.0);
            Assert.True(one.HasDoors);
        }

        [Fact]
        public void NoSkinNoDoorsAndNoBayNoChange()
        {
            var body = Tube();
            var (now, bays) = WeaponBay.Cut(With(new[] { 5.0, 0, 0 }), new[] { body });
            Assert.False(Assert.Single(bays).HasDoors);
            Assert.Same(body, Assert.Single(now));
            var (same, none) = WeaponBay.Cut(new AircraftDesign(), new[] { body });
            Assert.Empty(none); Assert.Same(body, Assert.Single(same));
        }

        [Fact]
        public void RealBodiesGetTheirDoorsToo()
        {
            foreach (var id in new[] { "strike", "fighter", "bomber" })
            {
                var spec = Templates.Find(id)!.Create();
                var g = DesignGenerator.Generate(spec, new List<MeshData>());
                var skin = g.Meshes.Where(m => m.Role != MeshData.Interior).ToList();
                double z = g.Design.Stats!.BoundsMin[2] + 0.45 * g.Design.Stats.LengthM;
                var s = BodySection.At(skin, z, 1);
                g.Design.Hardpoints.Clear();
                g.Design.Hardpoints.Add(new HardpointDef { Position = new[] { 0, s.MinY + 0.35, z }, Internal = true });
                var (_, bays) = WeaponBay.Cut(g.Design, g.Meshes);
                var b = Assert.Single(bays);
                Assert.True(b.HasDoors, $"{id}: no doors in {b.X0:0.00}..{b.X1:0.00} x {b.Z0:0.0}..{b.Z1:0.0} below {b.Top:0.00} (belly {s.MinY:0.00})");
            }
        }

        [Fact]
        public void ArmourWeighsAndIsKept()
        {
            var spec = Templates.StrikeFighter();
            var bare = DesignGenerator.Generate(spec, new List<MeshData>());
            Assert.DoesNotContain("protection", OplanePackage.ToJson(bare.Design));
            double kg = FlightModel.Analyze(bare.Design, bare.Meshes).EmptyMassKg, last = 0;
            foreach (var a in new[] { ProtectionDef.None, ProtectionDef.Light, ProtectionDef.Medium, ProtectionDef.Heavy })
            {
                spec.Protection = new ProtectionDef { Armor = a, SelfSealing = true };
                var g = DesignGenerator.Generate(spec, new List<MeshData>());
                double more = FlightModel.Analyze(g.Design, g.Meshes).EmptyMassKg - kg;
                Assert.True(more > last && more < 0.25 * kg, $"{a}: {more} kg on {kg}");
                last = more;
                var back = SpecFromDesign.Create(OplanePackage.FromJson<AircraftDesign>(OplanePackage.ToJson(g.Design)), g.Meshes);
                Assert.Equal(a, back.Protection!.Armor); Assert.True(back.Protection.SelfSealing);
            }
            // A ten-tonne plane in a ground attack plane's armour carries about a tonne of it.
            Assert.InRange(ProtectionDef.ArmorKg(ProtectionDef.Heavy, 10000), 900, 1300);
        }

        [Fact]
        public void TurretsAreKeptAndTheGameWeighsThem()
        {
            var spec = Templates.StrikeFighter();
            spec.Guns.Clear();
            double kg = FlightModel.Analyze(DesignGenerator.Generate(spec, new List<MeshData>()).Design, new List<MeshData>()).EmptyMassKg;
            spec.Guns.Add(new GunSpec { Id = "g1", Name = "Door guns", Turret = "Turret_12.7mm_door", Position = new[] { 0.8, 0, 0 }, Direction = new double[] { 1, 0, 0 }, Mirror = true });
            spec.Guns.Add(new GunSpec { Id = "g2", Name = "Bad", Turret = "../x y", Position = new[] { 0.0, -0.5, 2 }, CaliberMm = 20 });
            var g = DesignGenerator.Generate(spec, new List<MeshData>());
            Assert.Equal(new[] { "Turret_12.7mm_door", "Turret_12.7mm_door", null }, g.Design.Guns.Select(x => x.Turret));
            Assert.Equal(-1, g.Design.Guns[1].Direction[0], 6);
            var json = OplanePackage.ToJson(g.Design);
            var back = SpecFromDesign.Create(OplanePackage.FromJson<AircraftDesign>(json), g.Meshes);
            Assert.Equal(2, back.Guns.Count);
            Assert.True(back.Guns[0].Mirror); Assert.Equal("Turret_12.7mm_door", back.Guns[0].Turret); Assert.Equal("12.7 mm door gun", back.Guns[0].Name);
            Assert.Null(back.Guns[1].Turret);
            // Only the fixed gun is in the plane's own weight: the game adds the turrets with the load.
            double more = FlightModel.Analyze(g.Design, new List<MeshData>()).EmptyMassKg - kg;
            Assert.InRange(more, 0, 130);
            Assert.All(Turrets.All, k => Assert.Equal(k.Key, Turrets.Clean(k.Key)));
            Assert.All(Turrets.All, k => Assert.InRange(k.MassKg, 200, 5000));
            // On the balance point they move nothing; at the tail they pull it back, and the flight check says so.
            var light = Templates.Trainer();
            light.Guns.Clear();
            light.Guns.Add(new GunSpec { Id = "g1", Name = "Door guns", Turret = "Turret_12.7mm_door", Position = new double[3], Direction = new double[] { 1, 0, 0 }, Mirror = true });
            FlightReport Look(double z) { light.Guns[0].Position = new[] { 0.8, 0, z }; return FlightModel.Analyze(DesignGenerator.Generate(light, new List<MeshData>()).Design, new List<MeshData>()); }
            bool Warned(FlightReport r) => r.Checks.Any(c => c.Message.Contains("turrets weigh"));
            double balance = Look(0).CenterOfMass[2];
            Assert.False(Warned(Look(balance))); Assert.True(Warned(Look(balance - 3)));
        }
    }
}
