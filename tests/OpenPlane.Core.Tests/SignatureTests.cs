using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using Xunit;

namespace OpenPlane.Core.Tests
{
    /// <summary>Radar size from the shape, stealth fittings and the plane's own sensors.</summary>
    public class SignatureTests
    {
        private static (GeneratedPlane plane, SignatureEstimate s) Of(string template, StealthDef? stealth = null)
        {
            var spec = template == "strike" ? Templates.StrikeFighter() : Templates.Find(template)!.Create();
            spec.Stealth = stealth;
            var g = DesignGenerator.Generate(spec, new System.Collections.Generic.List<MeshData>());
            return (g, Signature.Estimate(g.Design, g.Meshes));
        }
        private static StealthDef All() => new StealthDef { Coating = StealthDef.Full, HiddenIntakes = true, ShieldedExhaust = true };

        [Fact]
        public void StarterPlanesLandOnTheGamesScale()
        {
            foreach (var t in Templates.All.Select(x => x.Id).Where(x => x != "blank"))
            {
                var spec = Templates.Find(t)!.Create();
                if (spec.Rotors != null && spec.Rotors.Count > 0) continue;
                var s = Of(t).s;
                // The game: attack planes 0.6, a light prop 0.5, a big transport 20, its stealth jets 0.001 to 0.01.
                Assert.InRange(s.MeanM2, 0.05, 3);
                var hidden = Of(t, All()).s;
                // (Nothing hides a big propeller.)
                Assert.InRange(hidden.MeanM2, Signature.MinM2, 0.08 + 0.02 * spec.Engines.Where(e => e.Type == EngineSpec.Prop).Sum(e => e.PropDiameterM * (e.Mirror ? 2 : 1)));
                Assert.True(hidden.FrontM2 < s.FrontM2 && hidden.SideM2 < s.SideM2 && hidden.RearM2 < s.RearM2, t);
            }
        }

        [Fact]
        public void EachFittingWorksWhereItShould()
        {
            var bare = Of("strike").s;
            var intakes = Of("strike", new StealthDef { HiddenIntakes = true }).s;
            Assert.True(intakes.FrontM2 < 0.8 * bare.FrontM2, $"{bare.FrontM2} -> {intakes.FrontM2}");
            Assert.Equal(bare.RearM2, intakes.RearM2, 6);
            var exhaust = Of("strike", new StealthDef { ShieldedExhaust = true }).s;
            Assert.True(exhaust.RearM2 < 0.8 * bare.RearM2, $"{bare.RearM2} -> {exhaust.RearM2}");
            Assert.Equal(bare.FrontM2, exhaust.FrontM2, 6);
            Assert.True(exhaust.HeatFactor < 0.5 && bare.HeatFactor == 1);
            var partial = Of("strike", new StealthDef { Coating = StealthDef.Partial }).s;
            var full = Of("strike", new StealthDef { Coating = StealthDef.Full }).s;
            Assert.True(full.SideM2 < partial.SideM2 && partial.SideM2 < bare.SideM2);
        }

        [Fact]
        public void ShapeDecidesMost()
        {
            // The same box twice: once slab-sided, once with its sides leaned 35 degrees. The leaned one hardly shows from the side.
            static SignatureEstimate Box(double lean)
            {
                float t = (float)(1.0 * System.Math.Tan(lean * System.Math.PI / 180));
                var v = new float[] { -1, -1, -5, 1, -1, -5, 1 - t, 1, -5, -1 + t, 1, -5, -1, -1, 5, 1, -1, 5, 1 - t, 1, 5, -1 + t, 1, 5 };
                var tri = new[] { 0, 2, 1, 0, 3, 2, 4, 5, 6, 4, 6, 7, 0, 1, 5, 0, 5, 4, 3, 7, 6, 3, 6, 2, 1, 2, 6, 1, 6, 5, 0, 4, 7, 0, 7, 3 };
                return Signature.Estimate(new AircraftDesign(), new[] { new MeshData { Vertices = v, Triangles = tri, TriangleMaterials = new int[12] } });
            }
            var slab = Box(0); var leaned = Box(35);
            Assert.True(leaned.ByDirection[1][6] < 0.05 * slab.ByDirection[1][6], $"{slab.ByDirection[1][6]} -> {leaned.ByDirection[1][6]}");
        }

        [Fact]
        public void HiddenSkinDoesntCount()
        {
            // A plate behind a bigger plate, both facing ahead: the hidden one adds nothing.
            static MeshData Plate(float half, float z) => new MeshData { Vertices = new[] { -half, -half, z, half, -half, z, half, half, z, -half, half, z }, Triangles = new[] { 0, 1, 2, 0, 2, 3 }, TriangleMaterials = new int[2] };
            var one = Signature.Estimate(new AircraftDesign(), new[] { Plate(2, 5) });
            var both = Signature.Estimate(new AircraftDesign(), new[] { Plate(2, 5), Plate(1, 0) });
            Assert.True(one.ByDirection[1][0] > 0.05);
            Assert.InRange(both.ByDirection[1][0] / one.ByDirection[1][0], 0.95, 1.05);
        }

        [Fact]
        public void DirectionsReadBackAndNothingJumps()
        {
            var s = Of("strike").s;
            Assert.Equal(s.ByDirection[1][0], Signature.At(s.ByDirection, 0, 0, 1), 9);
            Assert.Equal(s.ByDirection[1][6], Signature.At(s.ByDirection, 1, 0, 0), 9);
            Assert.Equal(s.ByDirection[1][12], Signature.At(s.ByDirection, 0, 0, -1), 9);
            Assert.Equal(Signature.At(s.ByDirection, 0.4, 0.2, 0.8), Signature.At(s.ByDirection, -0.4, 0.2, 0.8), 12);
            double last = Signature.At(s.ByDirection, 0, 0, 1);
            for (int i = 1; i <= 720; i++)
            {
                double a = i * System.Math.PI / 720, now = Signature.At(s.ByDirection, System.Math.Sin(a), 0.1, System.Math.Cos(a));
                Assert.InRange(now, Signature.MinM2 * 0.99, Signature.MaxM2);
                if (i > 1) Assert.InRange(now / last, 0.8, 1.25);
                last = now;
            }
            // Worked out in parallel, but always the same: every computer in a game must agree.
            var again = Of("strike").s;
            for (int e = 0; e < 3; e++) for (int a = 0; a < Signature.Azimuths; a++) Assert.Equal(s.ByDirection[e][a], again.ByDirection[e][a], 9);
        }

        [Fact]
        public void WeaponsOutsideAreCountedAndInsideTheyAreNot()
        {
            var g = Of("strike").plane; var d = g.Design;
            d.Hardpoints.Clear(); d.Munitions.Clear();
            var bare = Signature.Estimate(d, g.Meshes);
            Assert.Equal(0, bare.StoresM2); Assert.Equal(bare.FrontRangeKm, bare.ArmedFrontRangeKm);
            foreach (double x in new[] { -2.0, 2.0 })
                d.Hardpoints.Add(new HardpointDef { Position = new[] { x, -0.3, 0 }, Allows = new System.Collections.Generic.List<string> { WeaponKinds.IrMissile, WeaponKinds.Bomb } });
            var outside = Signature.Estimate(d, g.Meshes);
            Assert.Equal(0.01, outside.StoresM2, 9);
            Assert.Equal(bare.FrontRangeKm, outside.FrontRangeKm);
            Assert.True(outside.ArmedFrontRangeKm > outside.FrontRangeKm);
            foreach (var h in d.Hardpoints) h.Internal = true;
            Assert.Equal(0, Signature.StoresOf(d));
            // The research's example: a plane seen at 18 km with one missile outside is seen at 28 km.
            Assert.Equal(28, Signature.DetectionKm(System.Math.Pow(0.18, 4) + 0.005), 0);
        }

        [Fact]
        public void OpenBaysAndGearShowFromBelowAndTheSide()
        {
            var s = new SignatureEstimate { BaysOpenM2 = 0.06, GearDownM2 = 0.06 };
            double Bay(double x, double y, double z) => Signature.OpenedM2(s, x, y, z, 1, false);
            Assert.Equal(0, Signature.OpenedM2(s, 0, 0, 1, 0, false));
            Assert.True(Bay(0, -1, 0) > Bay(0, 0, 1) && Bay(1, 0, 0) > Bay(0, 0, 1) && Bay(0, 0, 1) > 0, "a bay shows most from below and beside");
            Assert.Equal(0, Bay(0, 1, 0));
            Assert.Equal(Bay(0, -1, 0) / 2, Signature.OpenedM2(s, 0, -1, 0, 0.5, false), 9);
            Assert.True(Signature.OpenedM2(s, 0, 0, 1, 0, true) > 0);
        }

        [Fact]
        public void ThePlotShowsTheSpikesAndNamesTheParts()
        {
            var (g, s) = Of("strike");
            var all = Signature.Around(g.Design, g.Meshes);
            Assert.Equal(73, all.Length);
            Assert.All(all, v => Assert.InRange(v, Signature.MinM2, Signature.MaxM2));
            Assert.True(all.Max() >= s.ByDirection[1].Max() * 0.9, "the fine plot keeps the biggest flash");
            foreach (double az in new[] { 0.0, 90, 180 })
            {
                var hot = Signature.Hot(g.Design, g.Meshes, az);
                Assert.NotEmpty(hot);
                Assert.All(hot, h => Assert.False(string.IsNullOrWhiteSpace(h.part)));
                Assert.InRange(hot.Sum(h => h.share), 0.8, 1.0001);
                for (int i = 1; i < hot.Count; i++) Assert.True(hot[i].share <= hot[i - 1].share);
            }
        }

        [Fact]
        public void RangeFollowsTheGamesRadarRule()
        {
            // RadarParams.GetSignalStrength: maxRange / distance x size^0.25 reaches the bar (0.5) at 2 x range x size^0.25, and
            // Radar.RadarCheck looks no further than twice the range.
            Assert.Equal(100 * System.Math.Pow(0.0015, 0.25), Signature.DetectionKm(0.0015), 6);
            Assert.Equal(100, Signature.DetectionKm(5), 6);
        }

        [Fact]
        public void SettingsAreKeptAndOldFilesStayTheSame()
        {
            var (bare, _) = Of("strike");
            var json = OplanePackage.ToJson(bare.Design);
            Assert.DoesNotContain("\"stealth\"", json);
            var spec = Templates.StrikeFighter();
            spec.Stealth = All();
            spec.Sensors.Own = true; spec.Sensors.RadarRangeKm = 80; spec.Sensors.RadarAngleDeg = 45;
            var g = DesignGenerator.Generate(spec, new System.Collections.Generic.List<MeshData>());
            var read = OplanePackage.FromJson<AircraftDesign>(OplanePackage.ToJson(g.Design));
            var back = SpecFromDesign.Create(read, g.Meshes);
            foreach (var (st, se) in new[] { (read.Stealth!, read.Sensors), (back.Stealth!, back.Sensors) })
            {
                Assert.Equal(StealthDef.Full, st.Coating); Assert.True(st.HiddenIntakes && st.ShieldedExhaust);
                Assert.True(se.Own); Assert.Equal(80, se.RadarRangeKm); Assert.Equal(45, se.RadarAngleDeg);
            }
            // Stealth isn't free: the coating and fittings weigh something.
            double light = FlightModel.Analyze(bare.Design, bare.Meshes).EmptyMassKg, heavy = FlightModel.Analyze(g.Design, g.Meshes).EmptyMassKg;
            Assert.InRange(heavy - light, 100, 1500);
        }

        [Fact]
        public void TheRoleFollowsTheWeapons()
        {
            (double air, double ground, double radar) Of(string id, System.Action<OpenPlane.Core.Design.AircraftDesign>? change = null)
            {
                var g = OpenPlane.Core.Builder.DesignGenerator.Generate(id == "strike" ? OpenPlane.Core.Builder.Templates.StrikeFighter() : OpenPlane.Core.Builder.Templates.Find(id)!.Create());
                change?.Invoke(g.Design);
                return GameEstimates.Role(g.Design, FlightModel.Analyze(g.Design, g.Meshes));
            }
            var strike = Of("strike");
            Assert.True(strike.air > 0.8 && strike.ground < 0.6, $"{strike}");
            var bomber = Of("bomber");
            Assert.True(bomber.ground > strike.ground && bomber.air < strike.air, $"{bomber}");
            Assert.Equal((0.0, 0.0, 0.0), Of("fighter", d => { d.Hardpoints.Clear(); d.Guns.Clear(); }));
        }
    }
}
