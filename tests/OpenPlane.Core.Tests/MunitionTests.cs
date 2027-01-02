using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using Xunit;
using Xunit.Abstractions;

namespace OpenPlane.Core.Tests
{
    public class MunitionTests
    {
        private readonly ITestOutputHelper _out;
        public MunitionTests(ITestOutputHelper o) => _out = o;

        [Fact]
        public void TheGamesOwnStoresHaveAPicture()
        {
            foreach (var kind in StoreMesh.Kinds)
            {
                var mesh = StoreMesh.Build(kind)!; var v = mesh.Vertices; double half = StoreMesh.Diameter(kind) / 2;
                Assert.Equal(mesh.Triangles.Length / 3, mesh.TriangleMaterials.Length); Assert.All(mesh.TriangleMaterials, m => Assert.InRange(m, 0, StoreMesh.Materials(kind).Count - 1)); Assert.All(mesh.Triangles, i => Assert.InRange(i, 0, v.Length / 3 - 1));
                // As thick as it says, its lugs reaching up to the pylon, and nothing but them standing out.
                Assert.InRange(Enumerable.Range(0, v.Length / 3).Max(i => System.Math.Abs(v[i * 3])), half * 0.99, half * 1.35); Assert.InRange(Enumerable.Range(0, v.Length / 3).Max(i => v[i * 3 + 1]), half, half + 0.05);
            }
            Assert.Null(StoreMesh.Build(WeaponKinds.Bomb));
        }

        [Fact]
        public void EveryStartingPointIsASoundWeapon()
        {
            foreach (var kind in MunitionDef.Kinds)
            {
                var m = MunitionDef.Start(kind);
                Assert.Equal(kind, m.Kind);
                var r = Munitions.Of(m);
                _out.WriteLine($"{m.Name} -> {r.BasedOn}: {r.MassKg:0} kg (room {r.RoomKg:0}), top {r.TopSpeed:0} m/s, {r.RangeKm:0.0} km, fins {r.FinAreaM2:0.00}, drag {r.DragAreaM2:0.0000}, blast {r.Blast:0}, pierce {r.Pierce:0}, {r.PriceM:0.000} M; {string.Join(" ", r.Tips)}");
                Assert.True(r.Fits, m.Name);
                Assert.Empty(r.Tips);
                Assert.InRange(r.MassKg / r.Stock.MassKg, 0.5, 1.7);
                Assert.InRange(r.RangeKm * 1000 / r.Stock.RangeM, 0.35, 2.5);
                Assert.InRange(r.PriceM / r.Stock.PriceM, 0.4, 2.5);
                if (!m.Unpowered) Assert.InRange(r.TopSpeed, kind == MunitionDef.Cruise ? 190 : 450, 1700);
            }
        }

        [Fact]
        public void TheYardstickLooksLikeTheGamesOwnWeapons()
        {
            // Each stock weapon described as one of ours should come out close to what the game says it weighs and drags.
            foreach (var s in Munitions.Stock)
            {
                var m = MunitionDef.Start(s.Kind);
                m.LengthM = s.LengthM; m.DiameterM = s.DiameterM; m.FinSpanM = s.SpanM; m.WarheadKg = s.BlastKg; m.FuelKg = s.Motors.Sum(q => q.fuel); m.Piercing = s.Pierce > 1000;
                if (s.GLimit > 0) m.GLimit = s.GLimit;
                var r = Munitions.Of(m);
                _out.WriteLine($"{s.Label} -> {r.MassKg:0} kg (game {s.MassKg}), fins {r.FinAreaM2:0.00} ({s.FinAreaM2}), drag {r.DragAreaM2:0.0000} ({s.DragAreaM2}), room {r.RoomKg:0} for {m.WarheadKg + m.FuelKg:0}, built on {r.BasedOn}");
                Assert.InRange(r.MassKg / s.MassKg, 0.6, 1.6);
                Assert.InRange(r.DragAreaM2 / s.DragAreaM2, 0.3, 3.2);
            }
        }

        [Fact]
        public void TheDrawnFlightEndsWhereItsReachDoes()
        {
            foreach (var kind in MunitionDef.Kinds)
            {
                var m = MunitionDef.Start(kind); var r = Munitions.Of(m);
                if (m.Unpowered) { Assert.Empty(r.Path); Assert.Equal(0, r.ChaseKm); continue; }
                _out.WriteLine($"{m.Name}: {r.Path.Count} points to {r.Path.Last()[0]:0.0} km in {r.Path.Last()[2]:0} s, catches a runner from {r.ChaseKm:0.0} km");
                Assert.InRange(r.Path.Count, 10, 200); Assert.InRange(r.Path.Last()[0] / r.RangeKm, 0.98, 1.02);
                Assert.All(r.Path.Zip(r.Path.Skip(1), (a, b) => b[0] - a[0]), step => Assert.True(step >= 0));
                Assert.All(r.Path, p => Assert.InRange(p[3], 0, m.GLimit)); Assert.InRange(r.ChaseKm, kind == MunitionDef.Cruise ? -1 : 0.5, 0.8 * r.RangeKm);
            }
        }

        [Fact]
        public void MoreFuelFliesFurtherAndASmallBodyHoldsLess()
        {
            var small = MunitionDef.Start(MunitionDef.Radar); var big = small.Clone();
            big.LengthM += 0.8; big.FuelKg += 30;
            var a = Munitions.Of(small); var b = Munitions.Of(big);
            Assert.True(b.RangeKm > a.RangeKm * 1.1, $"{a.RangeKm} -> {b.RangeKm}");
            Assert.True(b.MassKg > a.MassKg + 30);

            var stuffed = small.Clone(); stuffed.WarheadKg = 400;
            var c = Munitions.Of(stuffed);
            Assert.False(c.Fits);
            Assert.True(c.WarheadKg + c.FuelKg <= c.RoomKg + 0.01);
            Assert.Contains(c.Tips, t => t.Contains("room"));

            var finless = small.Clone(); finless.FinSpanM = 0;
            Assert.Contains(Munitions.Of(finless).Tips, t => t.Contains("wander"));

            // Numbers no one can build are pulled back, never passed on.
            var odd = new MunitionDef { LengthM = double.NaN, DiameterM = 99, WarheadKg = -5, GLimit = double.PositiveInfinity, Kind = "?", Nose = "?", Color = new double[0] };
            var d = Munitions.Of(odd);
            Assert.InRange(d.MassKg, 1, 20000);
            Assert.False(double.IsNaN(d.RangeKm));
        }

        [Fact]
        public void TheBodyIsClosedAndFacesOutwards()
        {
            foreach (var kind in MunitionDef.Kinds)
                foreach (var nose in MunitionDef.Noses)
                {
                    var m = MunitionDef.Start(kind); m.Nose = nose;
                    var mesh = MunitionMesh.Build(m);
                    Assert.All(mesh.Vertices, v => Assert.False(float.IsNaN(v)));
                    // Every edge is walked once each way: no holes, no faces turned inwards against their neighbours.
                    var walk = new Dictionary<(int, int), int>();
                    var t = mesh.Triangles; double volume = 0;
                    for (int i = 0; i < t.Length; i += 3)
                    {
                        for (int k = 0; k < 3; k++) { var e = (t[i + k], t[i + (k + 1) % 3]); walk[e] = walk.TryGetValue(e, out var n) ? n + 1 : 1; }
                        double X(int k) => mesh.Vertices[t[i + k] * 3]; double Y(int k) => mesh.Vertices[t[i + k] * 3 + 1]; double Z(int k) => mesh.Vertices[t[i + k] * 3 + 2];
                        volume += (X(0) * (Y(1) * Z(2) - Y(2) * Z(1)) - Y(0) * (X(1) * Z(2) - X(2) * Z(1)) + Z(0) * (X(1) * Y(2) - X(2) * Y(1))) / 6;
                    }
                    Assert.All(walk, e => Assert.True(e.Value == 1 && walk.ContainsKey((e.Key.Item2, e.Key.Item1)), $"{kind} {nose}"));
                    double tube = System.Math.PI / 4 * m.DiameterM * m.DiameterM * m.LengthM;
                    Assert.InRange(volume / tube, 0.6, 1.5);
                    float front = Enumerable.Range(0, mesh.Vertices.Length / 3).Max(i => mesh.Vertices[i * 3 + 2]), back = Enumerable.Range(0, mesh.Vertices.Length / 3).Min(i => mesh.Vertices[i * 3 + 2]);
                    Assert.InRange(front - back, m.LengthM * 0.99, m.LengthM * 1.02);
                    Assert.True(t.Length / 3 < 6000, $"{t.Length / 3} triangles");
                    Assert.Equal(6, MunitionMesh.Materials(m).Count);
                    Assert.True(mesh.TriangleMaterials.Max() < 6);
                }
        }
    }
}
