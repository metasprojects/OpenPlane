using System.Collections.Generic;
using System.Linq;

namespace OpenPlane.Core.Design
{
    /// <summary>
    /// How a drawn piece moves in flight: turning about a hinge, sliding along a line or spinning, driven by something the plane
    /// does. What you see only: its drag, weight and lift stay as if it sat still.
    /// </summary>
    public sealed class MotionDef
    {
        public const string Gear = "gear", Airbrake = "airbrake", Canopy = "canopy", Bay = "bay", Throttle = "throttle",
            Speed = "speed", Pitch = "pitch", Roll = "roll", Yaw = "yaw", Spin = "spin", Tilt = "tilt", None = "none";
        /// <summary>
        /// What moves it. gear (the game's flaps go with it), airbrake, canopy, bay: 0 shut or up, 1 open or down. throttle: 0 to 1. speed: 0 to 1 between
        /// two Mach numbers. pitch, roll, yaw: -1 to 1 with the stick. spin: turns all the time. tilt: up with the tilting propellers (0 in flight,
        /// 1 to hover), about the pivot of the nearest one. none: only goes with the piece it hangs on.
        /// </summary>
        public static readonly string[] Drivers = { Gear, Airbrake, Canopy, Bay, Throttle, Speed, Pitch, Roll, Yaw, Spin, Tilt, None };

        public string Driver { get; set; } = Gear;
        /// <summary>Slides along <see cref="Axis"/> instead of turning about it.</summary>
        public bool Slide { get; set; }
        /// <summary>A point on the hinge line (m).</summary>
        public double[] Pivot { get; set; } = new double[3];
        /// <summary>The hinge line's direction, or the way it slides.</summary>
        public double[] Axis { get; set; } = new double[] { 1, 0, 0 };
        /// <summary>How far at full: degrees, or metres when it slides; for spin, turns a minute.</summary>
        public double Amount { get; set; } = 90;
        /// <summary>The part of the driver's way it moves in (0 to 1), so a door can open before the leg comes; for speed, the two Mach numbers.</summary>
        public double From { get; set; }
        public double To { get; set; } = 1;
        /// <summary>It is drawn at the far end of its way, as a landing gear leg is, down: with the driver at 1 it stays as drawn, at 0 it has moved.</summary>
        public bool Reverse { get; set; }
        public bool ShouldSerializeReverse() => Reverse;
        /// <summary>How long it takes over its whole way, at least (s).</summary>
        public double Seconds { get; set; } = 0.5;
        /// <summary>The builder: the shape it hangs on and moves with (a shape's id).</summary>
        public string? AttachedTo { get; set; }
        /// <summary>The saved plane: the mesh it hangs on.</summary>
        public int? ParentMesh { get; set; }
        public static bool IsStick(string driver) => driver == Pitch || driver == Roll || driver == Yaw;

        /// <summary>A copy with every number in range; null when it doesn't move and hangs on nothing.</summary>
        public static MotionDef? Of(MotionDef? m)
        {
            if (m == null) return null;
            static double In(double v, double lo, double hi, double other) => double.IsNaN(v) || double.IsInfinity(v) ? other : System.Math.Max(lo, System.Math.Min(hi, v));
            static double[] Three(double[]? a) => Enumerable.Range(0, 3).Select(i => a != null && a.Length == 3 ? In(a[i], -200, 200, 0) : 0).ToArray();
            var axis = Math.Vec3.FromArray(Three(m.Axis));
            bool speed = m.Driver == Speed;
            var r = new MotionDef
            {
                Driver = Drivers.Contains(m.Driver) ? m.Driver : None, Slide = m.Slide && m.Driver != Spin, Pivot = Three(m.Pivot),
                Axis = (axis.LengthSquared > 1e-12 ? axis.Normalized : new Math.Vec3(1, 0, 0)).ToArray(),
                Amount = m.Driver == Spin ? In(m.Amount, -6000, 6000, 0) : m.Slide ? In(m.Amount, -20, 20, 0) : In(m.Amount, -360, 360, 0),
                From = In(m.From, 0, speed ? 5 : 1, 0), To = In(m.To, 0, speed ? 6 : 1, 1), Seconds = In(m.Seconds, 0, 30, 0.5),
                Reverse = m.Reverse && !IsStick(m.Driver) && m.Driver != Spin && m.Driver != Tilt && m.Driver != None, AttachedTo = m.AttachedTo, ParentMesh = m.ParentMesh,
            };
            if (r.To - r.From < 0.01) r.To = r.From + 0.01;
            if (r.Amount == 0) r.Driver = None;
            return r.Driver == None && string.IsNullOrEmpty(r.AttachedTo) && r.ParentMesh == null ? null : r;
        }

        public MotionDef Clone()
        {
            var c = (MotionDef)MemberwiseClone();
            c.Pivot = (double[])Pivot.Clone(); c.Axis = (double[])Axis.Clone();
            return c;
        }

        /// <summary>The same movement on the other side of the plane. (The stick's roll and yaw work the other way round there.)</summary>
        public MotionDef Mirrored()
        {
            var r = Clone();
            r.Pivot = new[] { -Pivot[0], Pivot[1], Pivot[2] };
            r.Axis = Slide ? new[] { -Axis[0], Axis[1], Axis[2] } : new[] { Axis[0], -Axis[1], -Axis[2] };
            if (Driver == Roll || Driver == Yaw) r.Amount = -Amount;
            return r;
        }

        /// <summary>How far along its way it is (-1 to 1) for what its driver reads.</summary>
        public double Share(double driver)
            => IsStick(Driver) ? System.Math.Max(-1, System.Math.Min(1, driver)) : System.Math.Max(0, System.Math.Min(1, (driver - From) / System.Math.Max(0.01, To - From)));

        /// <summary>Where a point of the piece at rest is when it is <paramref name="share"/> of its way (without what it hangs on).</summary>
        public Math.Vec3 Place(Math.Vec3 p, double share)
        {
            var a = Math.Vec3.FromArray(Axis).Normalized;
            if (Slide) return p + a * (Amount * share);
            var at = Math.Vec3.FromArray(Pivot);
            return at + Math.Quat.AngleAxis(Driver == Spin ? 360 * share : Amount * share, a) * (p - at);
        }

        /// <summary>Drops links to meshes that aren't there, don't move or go round in a circle.</summary>
        public static void CheckParents(IList<MeshData> meshes)
        {
            foreach (var m in meshes)
                if (m.Motion?.ParentMesh is int p && (p < 0 || p >= meshes.Count || meshes[p].Motion == null)) m.Motion.ParentMesh = null;
            for (int i = 0; i < meshes.Count; i++)
            {
                int at = i, steps = 0;
                while (meshes[at].Motion?.ParentMesh is int p) { at = p; if (++steps > meshes.Count) { meshes[i].Motion!.ParentMesh = null; break; } }
            }
            foreach (var m in meshes) if (m.Motion != null && m.Motion.Driver == None && m.Motion.ParentMesh == null) m.Motion = null;
        }
    }
}
