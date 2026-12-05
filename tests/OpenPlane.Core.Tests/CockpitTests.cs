using System.Linq;
using Newtonsoft.Json.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using Xunit;

namespace OpenPlane.Core.Tests
{
    /// <summary>The cockpit builder: kits, pages, warning lights, HUD and HMD choices, checks.</summary>
    public class CockpitTests
    {
        [Theory]
        [InlineData(CockpitKits.AnalogJet)]
        [InlineData(CockpitKits.Glass)]
        [InlineData(CockpitKits.Helicopter)]
        public void EachKitBuildsAWorkingCockpit(string kind)
        {
            var spec = Templates.Fighter();
            int ownShapes = spec.Shapes.Count, ownInstruments = spec.Instruments.Count;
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
            Assert.Equal(ownInstruments - 4, spec.Instruments.Count(i => !i.Id!.StartsWith(CockpitKits.IdPrefix)));   // the starter dials go
            Assert.Equal(ownShapes - 1, spec.Shapes.Count(s => !s.Id.StartsWith(CockpitKits.IdPrefix)));   // the starter panel goes
            // Everything sits within reach of the eye, and the plane still builds and passes its checks' cockpit part.
            var g = DesignGenerator.Generate(spec);
            var f = FlightModel.Analyze(g.Design, g.Meshes);
            Assert.DoesNotContain(f.Checks, c => c.Message.Contains("more than 1.6 m from the pilot's eye"));
            Assert.Equal(kind == CockpitKits.Helicopter ? CockpitDef.HudNone : null, g.Design.Cockpit!.Hud);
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
            var plain = JObject.FromObject(DesignGenerator.Generate(Templates.Fighter()).Design, Newtonsoft.Json.JsonSerializer.Create(OplanePackage.Json));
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
    }
}
