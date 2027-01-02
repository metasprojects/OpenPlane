using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using OpenPlane.Core.Skin;
using Xunit;

namespace OpenPlane.Core.Tests
{
    /// <summary>
    /// What every plane that comes finished with the app must do, whichever one it is: a new player's first plane flies, carries its weapons, opens
    /// its bays and is saved whole. Other tests of single features use the plain samples in Templates.cs; these look at the planes as they are shipped.
    /// </summary>
    public class StarterPlanesTests
    {
        public static TheoryData<string> Ids { get { var d = new TheoryData<string>(); foreach (var id in PlaneFiles.Ids.Where(x => Templates.Find(x) != null)) d.Add(id); return d; } }
        /// <summary>The finished helicopters as well, for what both are checked for.</summary>
        public static TheoryData<string> All { get { var d = new TheoryData<string>(); foreach (var id in PlaneFiles.Ids) d.Add(id); return d; } }

        private static (GeneratedPlane plane, FlightReport flight) Made(string id)
        {
            var g = DesignGenerator.Generate((Templates.Find(id) ?? Templates.FindHelicopter(id))!.Create(), new List<MeshData>());
            return (g, FlightModel.Analyze(g.Design, g.Meshes));
        }

        /// <summary>The attack helicopter to start from is a finished one too. What the planes here are checked for (runway flight, bays) it does not have.</summary>
        [Fact]
        public void TheAttackHelicopterIsAFinishedOne()
        {
            var s = Templates.FindHelicopter("heli-attack")!.Create(); Assert.NotNull(s.PaintSheet); Assert.Equal(2, s.Rotors.Count); Assert.True(s.Openings.Count >= 8);
            Assert.NotEmpty(s.Hardpoints); Assert.All(s.Hardpoints, h => { Assert.NotEmpty(h.Allows!); Assert.All(h.Allows!, k => Assert.Contains(k, WeaponKinds.StationKinds)); });
        }

        /// <summary>The transport helicopter: two main rotors apart from each other whose blades pass between each other, turning against each other, on four legs.</summary>
        [Fact]
        public void TheTransportHelicopterIsAFinishedOne()
        {
            var s = Templates.FindHelicopter("heli-transport")!.Create(); Assert.NotNull(s.PaintSheet); Assert.Equal(2, s.Rotors.Count); Assert.True(s.Openings.Count >= 10); Assert.Equal(2, s.Gear.Count);
            Assert.All(s.Rotors, r => Assert.Equal("main", r.Role)); Assert.NotEqual(s.Rotors[0].Direction, s.Rotors[1].Direction); Assert.True(s.Rotors[0].Position[2] - s.Rotors[1].Position[2] > s.Rotors[0].RadiusM);
            var f = Made("heli-transport").flight; Assert.DoesNotContain(f.Checks, c => c.Level == CheckLevel.Problem || c.Level == CheckLevel.Warning); Assert.NotNull(f.Hover);
        }

        [Theory, MemberData(nameof(Ids))]
        public void ItFliesWithoutAWarning(string id)
        {
            var (g, f) = Made(id);
            Assert.DoesNotContain(g.Notes, n => n.Level == "warning");
            Assert.DoesNotContain(f.Checks, c => c.Level == CheckLevel.Problem || c.Level == CheckLevel.Warning);
            Assert.InRange(f.StaticMarginPercent, 3, 25);
            // The tail can lift the nose to the wing's limit, also with the weapons on.
            Assert.True(f.PitchReach >= 1, $"{id}: pitch reach {f.PitchReach:0.00}"); Assert.True(f.LoadedPitchReach == 0 || f.LoadedPitchReach >= 0.9, $"{id}: loaded {f.LoadedPitchReach:0.00}");
            Assert.InRange(f.ThrustToWeight, 0.15, 1.5);
        }

        [Theory, MemberData(nameof(All))]
        public void ItsStationsHoldSomethingAndHangInPairs(string id)
        {
            var (g, f) = Made(id);
            var stations = g.Design.Hardpoints; var b = g.Design.Stats!;
            Assert.All(stations, h =>
            {
                Assert.NotEmpty(h.Allows); Assert.All(h.Allows, k => Assert.Contains(k, WeaponKinds.StationKinds));
                Assert.InRange(h.Position[2], b.BoundsMin[2], b.BoundsMin[2] + b.LengthM);
                if (h.Carries != null) Assert.Contains(g.Design.Munitions, m => m.Id == h.Carries);
                if (System.Math.Abs(h.Position[0]) > 0.05) Assert.Contains(stations, o => System.Math.Abs(o.Position[0] + h.Position[0]) < 0.01 && System.Math.Abs(o.Position[2] - h.Position[2]) < 0.01 && o.Internal == h.Internal);
            });
            // Its own weapons are sound: each one flies somewhere.
            Assert.Equal(g.Design.Munitions.Count, (f.Munitions ?? new List<MunitionReport>()).Count);
        }

        [Theory, MemberData(nameof(Ids))]
        public void ItsBaysHaveDoorsAndABayCanBeCutInItsBelly(string id)
        {
            var (g, _) = Made(id);
            var (_, own) = WeaponBay.Cut(g.Design, g.Meshes);
            Assert.All(own, b => Assert.True(b.HasDoors, $"{id}: a bay without doors at {b.Z0:0.0}..{b.Z1:0.0}"));
            Assert.Equal(g.Design.Hardpoints.Any(h => h.Internal), own.Count > 0);
            // And where a player puts one in the middle of the body, it opens too.
            var skin = g.Meshes.Where(m => m.Role != MeshData.Interior).ToList();
            double z = g.Design.Stats!.BoundsMin[2] + 0.45 * g.Design.Stats.LengthM;
            g.Design.Hardpoints.Clear(); g.Design.Hardpoints.Add(new HardpointDef { Position = new[] { 0, BodySection.At(skin, z, 1).MinY + 0.35, z }, Internal = true });
            Assert.True(Assert.Single(WeaponBay.Cut(g.Design, g.Meshes).bays).HasDoors, id);
        }

        [Theory, MemberData(nameof(All))]
        public void RadarSeesItOnTheGamesScale(string id)
        {
            var (g, _) = Made(id);
            var s = Signature.Estimate(g.Design, g.Meshes);
            // The game's own stealth jets have 0.001 to 0.01 m² (see Signature); ordinary planes far more.
            if (g.Design.Stealth?.Coating == StealthDef.Full) Assert.InRange(s.MeanM2, 0.001, 0.02); else Assert.InRange(s.MeanM2, 0.02, 30);
            Assert.InRange(s.VisibleRangeM, 500, 60_000); Assert.True(s.ArmedFrontRangeKm >= s.FrontRangeKm);
        }

        [Theory, MemberData(nameof(All))]
        public void ItIsTheSamePlaneAfterSavingAndStaysSmall(string id)
        {
            var (g, f) = Made(id);
            var read = OplanePackage.FromJson<AircraftDesign>(OplanePackage.ToJson(g.Design));
            var again = FlightModel.Analyze(read, g.Meshes);
            Assert.Equal(f.EmptyMassKg, again.EmptyMassKg, 3); Assert.Equal(f.GrossMassKg, again.GrossMassKg, 3); Assert.Equal(f.StaticMarginPercent, again.StaticMarginPercent, 3);
            Assert.Equal(g.Design.Hardpoints.Count, read.Hardpoints.Count); Assert.Equal(g.Design.Guns.Count, read.Guns.Count); Assert.Equal(g.Design.Gear.Count, read.Gear.Count);
            // One download holds them all, so none may be big.
            using var file = PlaneFiles.Open(id)!; Assert.InRange(file.Length, 100_000, 3_000_000);
        }
    }
}
