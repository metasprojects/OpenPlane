using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using Xunit;

namespace OpenPlane.Core.Tests
{
    /// <summary>Screens and head-up displays the player lays out.</summary>
    public class ReadoutsTests
    {
        [Theory]
        [InlineData("airspeed", 763, false, "SPD 763 KM/H")]
        [InlineData("airspeed-kt", 763, true, "412")]
        [InlineData("mach", 0.666, false, "MACH 0.67")]
        [InlineData("altitude-ft", 5624, true, "18451")]
        [InlineData("vertical-speed", 4.4, false, "CLIMB +4 M/S")]
        [InlineData("vertical-speed", -12, true, "-12")]
        [InlineData("vertical-speed", -0.3, true, "0")]
        [InlineData("heading", 359.7, true, "000")]
        [InlineData("heading", 7, false, "HDG 007")]
        [InlineData("g", -0.04, true, "0.0")]
        [InlineData("g", 8.96, false, "G 9.0")]
        [InlineData("aoa", -0.4, true, "0")]
        [InlineData("throttle", 0.8, false, "THR 80%")]
        [InlineData("rpm", 92.4, true, "92")]
        [InlineData("fuel", double.NaN, false, "")]
        [InlineData("weapon", 1, false, "")]
        public void NumbersAreWrittenAsAPilotReadsThem(string reads, double value, bool bare, string says)
            => Assert.Equal(says, Readouts.Text(reads, value, bare));

        private static InstrumentDef Glass() => new InstrumentDef
        {
            Id = "glass", Name = "Glass", Kind = "hud", Size = 0.14, Position = new[] { 0, 1.2, 3.0 }, Rotation = new[] { -0.70710678, 0, 0, 0.70710678 },
            Readouts = new List<ReadoutDef>
            {
                new ReadoutDef { Reads = "sight", Size = 0.2 }, new ReadoutDef { Reads = "airspeed-kt", X = -0.7, Y = 0.1, Bare = true },
                new ReadoutDef { Reads = "fuel", X = 4, Y = -9, Size = 7, Bar = true }, new ReadoutDef { Reads = "no such thing" }, new ReadoutDef { Reads = "heading", Y = double.NaN, Bar = true },
            },
        };

        [Fact]
        public void ALayoutKeepsWhatFitsAndDropsTheRest()
        {
            var glass = Glass();
            var fit = Readouts.For(glass);
            Assert.Equal(new[] { "sight", "airspeed-kt", "fuel", "heading" }, fit.Select(r => r.Reads));
            Assert.Equal((1.0, -1.0, Readouts.Biggest, true), (fit[2].X, fit[2].Y, fit[2].Size, fit[2].Bar));
            Assert.Equal((0.0, false), (fit[3].Y, fit[3].Bar));                    // a heading is no share: no bar
            glass.Kind = "screen";
            Assert.DoesNotContain(Readouts.For(glass), r => r.Reads == "sight");   // nothing to see through
            glass.Kind = "gauge";
            Assert.Empty(Readouts.For(glass));
            glass.Kind = "hud";
            glass.Readouts = Enumerable.Range(0, 60).Select(_ => new ReadoutDef()).ToList();
            Assert.Equal(Readouts.Max, Readouts.For(glass).Count);
        }

        [Fact]
        public void ALayoutSurvivesSavingAndOpening()
        {
            var spec = Templates.Fighter();
            spec.Instruments.Add(Glass());
            spec.Instruments.Add(new InstrumentDef
            {
                Id = "mine", Name = "My page", Kind = "screen", Reads = InstrumentDef.OwnPage, Pages = new List<string> { InstrumentDef.OwnPage, "nav" }, Size = 0.15,
                Position = new[] { 0.2, 0.9, 3.0 }, Readouts = new List<ReadoutDef> { new ReadoutDef { Reads = "rpm", X = 0.25, Y = -0.5, Size = 0.2, Bar = true, Bare = true } },
            });
            var made = DesignGenerator.Generate(spec);
            var json = OplanePackage.ToJson(made.Design);
            var opened = OplanePackage.FromJson<AircraftDesign>(json);
            DesignValidator.Check(opened, made.Meshes);
            var glass = opened.Instruments.Single(i => i.Name == "Glass");
            Assert.Equal(4, glass.Readouts!.Count);
            var mine = opened.Instruments.Single(i => i.Name == "My page");
            Assert.Equal(new[] { InstrumentDef.OwnPage, "nav" }, mine.AllPages());
            var r = Assert.Single(mine.Readouts!);
            Assert.Equal(("rpm", 0.25, -0.5, 0.2, true, true), (r.Reads, r.X, r.Y, r.Size, r.Bar, r.Bare));
            Assert.All(opened.Instruments.Where(i => i != glass && i != mine), i => Assert.Null(i.Readouts));
            // A plane without its builder file opens with them too.
            var again = SpecFromDesign.Create(opened, made.Meshes).Instruments.Single(i => i.Name == "My page");
            Assert.Equal(new[] { InstrumentDef.OwnPage, "nav" }, again.AllPages());
            Assert.Equal("rpm", Assert.Single(again.Readouts!).Reads);
        }
    }
}
