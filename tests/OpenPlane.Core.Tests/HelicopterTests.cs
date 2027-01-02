using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using Xunit;
using Xunit.Abstractions;

namespace OpenPlane.Core.Tests
{
    /// <summary>Helicopters in the builder: rotors in the design, hover estimates and the checks.</summary>
    public class HelicopterTests
    {
        private readonly ITestOutputHelper _out;
        public HelicopterTests(ITestOutputHelper output) { _out = output; }

        private static (GeneratedPlane g, FlightReport f) Build(PlaneSpec spec)
        {
            var g = DesignGenerator.Generate(spec);
            return (g, FlightModel.Analyze(g.Design, g.Meshes));
        }

        [Fact]
        public void TemplatesHoverWithSaneNumbers()
        {
            var all = Templates.Helicopters.Select(t => (t, b: Build(t.Create()))).ToList();
            foreach (var (t, (g, f)) in all)
            {
                var h = f.Hover!;
                _out.WriteLine($"{t.Id}: donor {g.Design.Donor}, empty {f.EmptyMassKg} kg, gross {f.GrossMassKg} kg, layout {h.Layout}/{h.AntiTorque}, " +
                               $"disc {h.DiscLoadingNm2} N/m², hover {h.HoverPowerKw} kW of {h.PowerKw} (x{h.PowerMargin}), ceiling {h.HoverCeilingM} m, " +
                               $"top {h.TopSpeedMs * 3.6:0} km/h ({h.TopSpeedLimit}), climb {h.VerticalClimbMs} m/s, tip {h.TipSpeedMs}, CT/s {h.BladeLoading}, " +
                               $"tail {h.TailThrustN}/{h.TailThrustNeededN} N; checks: {string.Join(" | ", f.Checks.Select(c => c.Level + ": " + c.Message))}");
            }
            foreach (var (t, (g, f)) in all)
            {
                var h = f.Hover!;
                Assert.True(g.Design.IsHelicopter());
                Assert.Null(f.Performance);
                Assert.Equal("Helicopter", f.Stability);
                Assert.InRange(h.PowerMargin, 1.1, 3);
                Assert.InRange(h.TipSpeedMs, 180, 235);
                Assert.InRange(h.DiscLoadingNm2, 100, 600);
                Assert.InRange(h.TopSpeedMs, 45, 110);
                Assert.InRange(h.HoverCeilingM, 1000, 9000);
                Assert.DoesNotContain(f.Checks, c => c.Level == CheckLevel.Problem);
                Assert.Contains(f.MassBreakdown, m => m.Name == "Transmission");
                // It hangs under its mast, or midway between two, not metres behind.
                Assert.InRange(f.CenterOfMass[2] - g.Design.Rotors.Where(r => r.Role == RotorDef.Main).Average(r => r.Position[2]), -0.35, 0.35);
            }
        }

        [Fact]
        public void DonorsAndFormat()
        {
            // One main rotor needs a stock helicopter with a tail rotor, whatever its own tail is; two main rotors the one with two.
            Assert.Equal("AttackHelo1", Build(Templates.LightHelicopter()).g.Design.Donor);
            Assert.Equal("AttackHelo1", Build(Templates.UtilityHelicopter()).g.Design.Donor);
            Assert.Equal("AttackHelo1", Build(Templates.AttackHelicopter()).g.Design.Donor);
            Assert.Equal("UtilityHelo1", DonorPicker.PickHelicopter(new AircraftDesign { Rotors = { new RotorDef(), new RotorDef() } }));
            Assert.Equal("UtilityHelo1", DonorPicker.PickHelicopter(new AircraftDesign { Rotors = { new RotorDef(), new RotorDef(), new RotorDef { Role = RotorDef.Tail } } }));
            var (g, _) = Build(Templates.LightHelicopter());
            var json = OplanePackage.ToJson(g.Design);
            Assert.Contains("\"rotors\"", json);
            Assert.Contains("\"skid\": true", json.Replace("\"skid\":true", "\"skid\": true"));
            var back = OplanePackage.FromJson<AircraftDesign>(json);
            Assert.Equal(2, back.Rotors.Count);
            Assert.Equal("turboshaft", back.Engines.Single().Type);
            // A plane's file doesn't change: no rotors key at all.
            var plane = DesignGenerator.Generate(Templates.Trainer()).Design;
            Assert.DoesNotContain("rotors", OplanePackage.ToJson(plane));
            Assert.DoesNotContain("\"skid\"", OplanePackage.ToJson(plane));
        }

        [Fact]
        public void ProblemsAreCaught()
        {
            // No tail rotor: it would spin.
            var s = Templates.LightHelicopter();
            s.Rotors.RemoveAll(r => r.Role == RotorDef.Tail);
            Assert.Contains(Build(s).f.Checks, c => c.Level == CheckLevel.Problem && c.Message.Contains("torque"));

            // Too little power to hover.
            s = Templates.UtilityHelicopter();
            foreach (var e in s.Engines) e.PowerKw = 150;
            Assert.Contains(Build(s).f.Checks, c => c.Level == CheckLevel.Problem && c.Message.Contains("can't hover"));

            // A coaxial pair turning opposite ways needs no tail; the same way, it spins.
            s = Templates.LightHelicopter();
            s.Rotors.RemoveAll(r => r.Role == RotorDef.Tail);
            s.Rotors.Add(new RotorSpec { Id = "upper", Name = "Upper rotor", Role = RotorDef.Main, Position = new[] { 0, 2.3, 0 }, RadiusM = 5.0, Blades = 2, ChordM = 0.33, Rpm = 394, Direction = "cw" });
            var (_, coax) = Build(s);
            Assert.Equal("coaxial", coax.Hover!.Layout);
            Assert.Equal("rotors", coax.Hover.AntiTorque);
            Assert.DoesNotContain(coax.Checks, c => c.Level == CheckLevel.Problem);
            Assert.Contains(coax.Checks, c => c.Level == CheckLevel.Note && c.Message.Contains("each lifts"));
            s.Rotors.Last().Direction = "ccw";
            Assert.Contains(Build(s).f.Checks, c => c.Level == CheckLevel.Problem && c.Message.Contains("same way"));

            // A tail rotor inside the main rotor's disc.
            s = Templates.LightHelicopter();
            s.Rotors.First(r => r.Role == RotorDef.Tail).Position = new[] { 0.2, 1.5, -4.5 };
            Assert.Contains(Build(s).f.Checks, c => c.Level == CheckLevel.Warning && c.Message.Contains("strike"));

            // Silly numbers are kept sane, with a note.
            s = Templates.LightHelicopter();
            s.Rotors[0].RadiusM = 80;
            var (g, _) = Build(s);
            Assert.Equal(20, g.Design.Rotors[0].RadiusM);
            Assert.Contains(g.Notes, n => n.Message.Contains("radius"));
        }

        [Fact]
        public void AMastFarFromTheBalancePointIsCaught()
        {
            var s = Templates.LightHelicopter();
            s.Rotors.First(r => r.Role == RotorDef.Main).Position[2] = 1.6;
            Assert.Contains(Build(s).f.Checks, c => c.Level == CheckLevel.Warning && c.Message.Contains("mast") && c.Message.Contains("nose up"));
        }

        [Fact]
        public void MorePowerHoversHigher()
        {
            var s = Templates.UtilityHelicopter();
            var before = Build(s).f.Hover!;
            foreach (var e in s.Engines) e.PowerKw *= 1.3;
            var after = Build(s).f.Hover!;
            Assert.True(after.HoverCeilingM >= before.HoverCeilingM);
            Assert.True(after.TopSpeedMs >= before.TopSpeedMs);
            Assert.True(after.PowerMargin > before.PowerMargin);
        }
    }
}
