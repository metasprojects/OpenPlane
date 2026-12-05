using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using Xunit;

namespace OpenPlane.Core.Tests
{
    /// <summary>Weapon rules (what each station takes, what the plane never carries), gun calibre and hidden barrels.</summary>
    public class LoadoutTests
    {
        private static MountFacts Ir => new MountFacts { Name = "AIM IR", Missile = true, Seeker = "IRSeeker", AntiAir = 1 };
        private static MountFacts Radar => new MountFacts { Name = "AAM radar", Missile = true, Seeker = "ARHSeeker", AntiAir = 1 };
        private static MountFacts AntiShip => new MountFacts { Name = "AShM", Missile = true, Seeker = "ARHSeeker", AntiSurface = 1 };
        private static MountFacts Laser => new MountFacts { Name = "AGM", Missile = true, Seeker = "LaserSeeker", AntiSurface = 1 };
        private static MountFacts Rockets => new MountFacts { Name = "Rocket pod", Missile = true };
        private static MountFacts Bomb => new MountFacts { Name = "500 kg bomb", Bomb = true };
        private static MountFacts Nuke => new MountFacts { Name = "Nuclear bomb", Bomb = true, Nuclear = true };
        private static MountFacts Tank => new MountFacts { Name = "Fuel tank" };
        private static MountFacts Hook => new MountFacts { Name = "Tail hook", Special = true };

        [Fact]
        public void ClassifiesTheGamesWeapons()
        {
            Assert.Equal(WeaponKinds.IrMissile, WeaponKinds.Classify(Ir));
            Assert.Equal(WeaponKinds.RadarMissile, WeaponKinds.Classify(Radar));
            Assert.Equal(WeaponKinds.GroundMissile, WeaponKinds.Classify(AntiShip));
            Assert.Equal(WeaponKinds.GroundMissile, WeaponKinds.Classify(Laser));
            Assert.Equal(WeaponKinds.Rockets, WeaponKinds.Classify(Rockets));
            Assert.Equal(WeaponKinds.Bomb, WeaponKinds.Classify(Bomb));
            Assert.Equal(WeaponKinds.Bomb, WeaponKinds.Classify(Nuke));
            Assert.Equal(WeaponKinds.Tank, WeaponKinds.Classify(Tank));
            Assert.Equal(WeaponKinds.GunPod, WeaponKinds.Classify(new MountFacts { Name = "Gun pod", Gun = true }));
            Assert.Equal(WeaponKinds.Other, WeaponKinds.Classify(Hook));
        }

        [Fact]
        public void StationListsAndTheNeverListDecide()
        {
            var irOnly = new List<string> { WeaponKinds.IrMissile };
            Assert.True(WeaponKinds.Allowed(Ir, irOnly, null));
            Assert.False(WeaponKinds.Allowed(Radar, irOnly, null));
            Assert.False(WeaponKinds.Allowed(Bomb, irOnly, null));
            // No list: everything the stock plane offers.
            Assert.True(WeaponKinds.Allowed(Bomb, null, null));
            Assert.True(WeaponKinds.Allowed(Bomb, new List<string>(), null));
            // The never list wins over the station's list.
            var all = WeaponKinds.StationKinds.ToList();
            Assert.False(WeaponKinds.Allowed(Ir, all, new[] { WeaponKinds.IrMissile }));
            Assert.True(WeaponKinds.Allowed(Radar, all, new[] { WeaponKinds.IrMissile }));
            // "nuclear" takes nuclear bombs off but not ordinary ones.
            Assert.False(WeaponKinds.Allowed(Nuke, all, new[] { WeaponKinds.Nuclear }));
            Assert.True(WeaponKinds.Allowed(Bomb, all, new[] { WeaponKinds.Nuclear }));
            // Drop tanks stay where older lists never named them; a list that names tanks decides.
            var missiles = new List<string> { WeaponKinds.IrMissile, WeaponKinds.RadarMissile };
            Assert.True(WeaponKinds.Allowed(Tank, missiles, null));
            Assert.False(WeaponKinds.Allowed(Tank, missiles, new[] { WeaponKinds.Tank }));
            Assert.False(WeaponKinds.Allowed(Tank, new List<string> { WeaponKinds.GunPod }, null));
            Assert.True(WeaponKinds.Allowed(Tank, new List<string> { WeaponKinds.Tank }, null));
            // Tail hooks and other non-weapons always stay.
            Assert.True(WeaponKinds.Allowed(Hook, irOnly, WeaponKinds.NeverKinds));
        }

        [Fact]
        public void PairsTakeWhatBothSidesAllowBaysWhatAnyAllows()
        {
            var left = new List<string> { "missile-ir", "bomb" };
            var right = new List<string> { "missile-ir", "rockets" };
            Assert.Equal(new[] { "missile-ir" }, WeaponKinds.Common(new IList<string>?[] { left, right }));
            Assert.Null(WeaponKinds.Common(new IList<string>?[] { null, new List<string>() }));
            Assert.Equal(new[] { "missile-ir", "bomb", "rockets" }, WeaponKinds.Any(new IList<string>?[] { left, right }));
        }

        [Fact]
        public void GunCalibrePicksTheNearestGun()
        {
            Assert.Equal(30, GunCalibre.Parse("30mm Cannon"));
            Assert.Equal(12.7, GunCalibre.Parse("12.7 mm MG"));
            Assert.Equal(0, GunCalibre.Parse("Autocannon"));
            Assert.InRange(GunCalibre.FromRoundMass(0.1), 19, 21);
            var stock = new List<double> { 12.7, 20, 27, 30 };
            Assert.Equal(1, GunCalibre.Pick(23, stock, 30));      // 23 mm: 20 mm is nearest
            Assert.Equal(-1, GunCalibre.Pick(29, stock, 30));     // within 10 % of the gun it has: keep it
            Assert.Equal(-1, GunCalibre.Pick(0, stock, 30));      // no calibre set: keep it
            Assert.Equal(0, GunCalibre.Pick(7.62, stock, 30));    // a machine gun: 12.7 mm
            Assert.Equal(-1, GunCalibre.Pick(40, stock, 30));     // nothing bigger than the 30 mm it has
            // Same weight of ammunition, within a quarter and four times.
            Assert.Equal(300, GunCalibre.Ammo(150, 0.4, 0.2));
            Assert.Equal(400, GunCalibre.Ammo(100, 1.0, 0.05));
        }

        [Fact]
        public void RulesAndHiddenBarrelsSurviveTheBuilderAndTheFile()
        {
            var spec = Templates.Fighter();
            spec.Loadout = new LoadoutDef { Never = new List<string> { "missile-ir", "nuclear", "made-up" } };
            spec.Guns[0].HideBarrel = true;
            var d = DesignGenerator.Generate(spec).Design;
            Assert.Equal(new[] { "missile-ir", "nuclear" }, d.Loadout!.Never);
            Assert.All(d.Guns, g => Assert.True(g.HideBarrel));
            var json = JObject.FromObject(d, Newtonsoft.Json.JsonSerializer.Create(OplanePackage.Json));
            Assert.Equal("missile-ir", (string?)json["loadout"]?["never"]?[0]);
            Assert.True((bool?)json["guns"]?[0]?["hide_barrel"]);
            var back = SpecFromDesign.Create(d, DesignGenerator.Generate(spec).Meshes);
            Assert.Equal(d.Loadout.Never, back.Loadout!.Never);
            Assert.True(back.Guns[0].HideBarrel);
            // A plane without rules writes nothing new.
            var plain = DesignGenerator.Generate(Templates.Fighter()).Design;
            var pj = JObject.FromObject(plain, Newtonsoft.Json.JsonSerializer.Create(OplanePackage.Json));
            Assert.Null(pj["loadout"]);
            Assert.Null(pj["guns"]?[0]?["hide_barrel"]);
        }
    }
}
