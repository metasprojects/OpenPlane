using System;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Builder.Models;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;
using Xunit;

namespace OpenPlane.Core.Tests
{
    /// <summary>Clips from other programs as OpenPlane's own movement.</summary>
    public class ClipToMotionTests
    {
        private static double[] Q(double x, double y, double z, double degrees)
        {
            double h = degrees / 360 * System.Math.PI, s = System.Math.Sin(h);
            return new[] { x * s, y * s, z * s, System.Math.Cos(h) };
        }

        private static ModelScene Scene(string part, string clip, string path, double[] times, params double[][] values)
        {
            var s = new ModelScene { Forward = "+z" };
            s.Nodes.Add(new ModelNode { Name = "Body", Local = Mat4.Trs(new double[] { 0, 1, 0 }, Q(0, 1, 0, 30), new double[] { 1, 1, 1 }) });
            s.Nodes.Add(new ModelNode { Name = part, Parent = 0, Local = Mat4.Trs(new double[] { 2, 0, 3 }, new double[] { 0, 0, 0, 1 }, new double[] { 2, 2, 2 }) });
            var c = new ModelClip { Name = clip };
            c.Tracks.Add(new ModelTrack { Node = 1, Path = path, Times = times, Values = values });
            s.Clips.Add(c);
            return s;
        }

        private static double[] ToPlane(ModelScene s) => ModelAxes.For(s, new ImportOptions { Units = "m" }).Matrix;

        /// <summary>The movement does to the part's points exactly what the clip does.</summary>
        private static void SameAsClip(ModelScene s, MotionDef m, double[] local, double share)
        {
            var toPlane = ToPlane(s);
            foreach (var p in new[] { new Vec3(0, 0, 0), new Vec3(1, 0, 0), new Vec3(0, 1, 0), new Vec3(0.3, 0.2, 1) })
            {
                var at = Mat4.Apply(Mat4.Multiply(toPlane, s.World(1)), p);
                var there = Mat4.Apply(Mat4.Multiply(toPlane, Mat4.Multiply(s.World(0), local)), p);
                Assert.True((m.Place(at, share) - there).Length < 0.002, $"{m.Place(at, share)} is not {there}");
            }
        }

        [Fact]
        public void DoorTurnsNinetyDegrees()
        {
            var s = Scene("Gear door", "Extend", "rotation", new double[] { 0, 1 }, Q(0, 0, 1, 0), Q(0, 0, 1, 90));
            var (m, why) = ClipToMotion.From(s, 1, ToPlane(s));
            Assert.Null(why);
            Assert.Equal(MotionDef.Gear, m!.Driver);
            Assert.False(m.Slide);
            Assert.Equal(90, System.Math.Abs(m.Amount), 2);
            SameAsClip(s, m, Mat4.Trs(new double[] { 2, 0, 3 }, Q(0, 0, 1, 90), new double[] { 2, 2, 2 }), 1);
            SameAsClip(s, m, Mat4.Trs(new double[] { 2, 0, 3 }, Q(0, 0, 1, 45), new double[] { 2, 2, 2 }), 0.5);
        }

        [Fact]
        public void NegativeTurnKeepsItsSign()
        {
            var a = Scene("Door", "Bay", "rotation", new double[] { 0, 1 }, Q(0, 0, 1, 0), Q(0, 0, 1, 70));
            var b = Scene("Door", "Bay", "rotation", new double[] { 0, 1 }, Q(0, 0, 1, 0), Q(0, 0, 1, -70));
            var ma = ClipToMotion.From(a, 1, ToPlane(a)).motion!;
            var mb = ClipToMotion.From(b, 1, ToPlane(b)).motion!;
            Assert.Equal(ma.Axis, mb.Axis);
            Assert.Equal(-ma.Amount, mb.Amount, 2);
            SameAsClip(b, mb, Mat4.Trs(new double[] { 2, 0, 3 }, Q(0, 0, 1, -70), new double[] { 2, 2, 2 }), 1);
        }

        [Fact]
        public void SlidingCanopy()
        {
            var s = Scene("Canopy", "Open", "translation", new double[] { 0, 2 }, new double[] { 2, 0, 3 }, new double[] { 2, 0, 2 });
            var (m, _) = ClipToMotion.From(s, 1, ToPlane(s));
            Assert.Equal(MotionDef.Canopy, m!.Driver);
            Assert.True(m.Slide);
            Assert.Equal(1, System.Math.Abs(m.Amount), 4);
            Assert.Equal(2, m.Seconds, 2);
            SameAsClip(s, m, Mat4.Trs(new double[] { 2, 0, 2 }, Q(0, 0, 1, 0), new double[] { 2, 2, 2 }), 1);
        }

        [Fact]
        public void PropellerSpins()
        {
            // One turn in a tenth of a second, in quarter turns: 600 a minute.
            var s = Scene("Blades", "Run", "rotation", new[] { 0, 0.025, 0.05, 0.075, 0.1 }, Q(0, 0, 1, 0), Q(0, 0, 1, 90), Q(0, 0, 1, 180), Q(0, 0, 1, 270), Q(0, 0, 1, 360));
            var (m, why) = ClipToMotion.From(s, 1, ToPlane(s));
            Assert.Null(why);
            Assert.Equal(MotionDef.Spin, m!.Driver);
            Assert.Equal(600, System.Math.Abs(m.Amount), 1);
        }

        [Fact]
        public void ATurnAboutAHingeElsewhere()
        {
            // Turned and moved so that the point 1 m to the side stays put: how a program without pivots writes a hinge.
            var t = Mat4.Trs(new double[] { 0, 0, 0 }, Q(0, 0, 1, 60), new double[] { 1, 1, 1 });
            var moved = new Vec3(3, 0, 3) - Mat4.Apply(t, new Vec3(1, 0, 0));
            var s = Scene("Speedbrake", "", "rotation", new double[] { 0, 1 }, Q(0, 0, 1, 0), Q(0, 0, 1, 60));
            s.Clips[0].Tracks.Add(new ModelTrack { Node = 1, Path = "translation", Times = new double[] { 0, 1 }, Values = new[] { new double[] { 2, 0, 3 }, moved.ToArray() } });
            var (m, why) = ClipToMotion.From(s, 1, ToPlane(s));
            // Between its two keys such a part cuts the corner, which no hinge does.
            Assert.Null(m);
            Assert.Contains("slides", why);
            // With enough keys on the circle it is one.
            var turns = Enumerable.Range(0, 13).Select(i => i * 5.0).ToArray();
            s.Clips[0].Tracks[0] = new ModelTrack { Node = 1, Path = "rotation", Times = turns, Values = turns.Select(a => Q(0, 0, 1, a)).ToArray() };
            s.Clips[0].Tracks[1] = new ModelTrack { Node = 1, Path = "translation", Times = turns, Values = turns.Select(a => (new Vec3(3, 0, 3) - Mat4.Apply(Mat4.Trs(new double[3], Q(0, 0, 1, a), new double[] { 1, 1, 1 }), new Vec3(1, 0, 0))).ToArray()).ToArray() };
            (m, why) = ClipToMotion.From(s, 1, ToPlane(s));
            Assert.Null(why);
            Assert.Equal(MotionDef.Airbrake, m!.Driver);
            SameAsClip(s, m, Mat4.Trs(moved.ToArray(), Q(0, 0, 1, 60), new double[] { 2, 2, 2 }), 1);
        }

        [Fact]
        public void ABendIsRefusedWithAReason()
        {
            var s = Scene("Leg", "Gear", "rotation", new double[] { 0, 1, 2 }, Q(0, 0, 1, 0), Q(0, 0, 1, 40), Q(1, 0, 0, 60));
            var (m, why) = ClipToMotion.From(s, 1, ToPlane(s));
            Assert.Null(m);
            Assert.Contains("more than one line", why);
        }

        [Fact]
        public void ScaleClipIsRefused()
        {
            var s = Scene("Balloon", "Grow", "scale", new double[] { 0, 1 }, new double[] { 1, 1, 1 }, new double[] { 2, 2, 2 });
            var (m, why) = ClipToMotion.From(s, 1, ToPlane(s));
            Assert.Null(m);
            Assert.Contains("grows", why);
        }

        [Fact]
        public void DoorsOpenBeforeTheLegs()
        {
            var s = Scene("Leg", "Gear", "rotation", new double[] { 0, 4, 10 }, Q(1, 0, 0, 0), Q(1, 0, 0, 0), Q(1, 0, 0, 80));
            var m = ClipToMotion.From(s, 1, ToPlane(s)).motion!;
            Assert.Equal(0.4, m.From, 2);
            Assert.Equal(1, m.To, 2);
            Assert.Equal(6, m.Seconds, 2);
        }

        [Fact]
        public void AStillPartHasNoMovement()
        {
            var s = Scene("Body", "Idle", "rotation", new double[] { 0, 1 }, Q(0, 0, 1, 0), Q(0, 0, 1, 0));
            Assert.Equal((null, null), ClipToMotion.From(s, 1, ToPlane(s)));
            Assert.Equal((null, null), ClipToMotion.From(s, 0, ToPlane(s)));
        }

        [Theory]
        [InlineData("Main_Gear_L", "gear")] [InlineData("AirBrake.001", "airbrake")] [InlineData("canopy glass", "canopy")] [InlineData("bay_door", "bay")] [InlineData("Door 2", "bay")]
        [InlineData("Flaps", "gear")] [InlineData("aileron-left", "roll")] [InlineData("Elevator", "pitch")] [InlineData("H_Stabilizer", "pitch")] [InlineData("Rudder", "yaw")]
        [InlineData("prop", "spin")] [InlineData("MainGearLeg", "gear")] [InlineData("MainRotor", "spin")] [InlineData("fan blades", "spin")] [InlineData("Bayonet", null)] [InlineData("Cube.014", null)] [InlineData("gear door", "gear")]
        public void DriverFromName(string name, string? driver) => Assert.Equal(driver, ClipToMotion.DriverFromName(name));

        [Fact]
        public void AnUnknownPartAsksWhatMovesIt()
        {
            var s = Scene("Cube.014", "Action", "rotation", new double[] { 0, 1 }, Q(0, 0, 1, 0), Q(0, 0, 1, 30));
            var (m, why) = ClipToMotion.From(s, 1, ToPlane(s));
            Assert.Equal(MotionDef.Airbrake, m!.Driver);
            Assert.Equal(ClipToMotion.PickOne, why);
        }
    }
}
