using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;

namespace OpenPlane.Core.Physics
{
    /// <summary>
    /// Three or more main rotors, each with its own shaft in the game: what each one lifts, which way it turns, and how they steer together (two are a
    /// <see cref="RotorPair"/>). Each lifts a part of the weight so that all of them balance, bigger rotors more; their torques cancel in the gearbox
    /// they share (<see cref="RotorGear"/>). Where the hubs stand apart the helicopter leans by lifting more on one side than on the other; where they stand in
    /// a line, across that line, by tilting all of them the same way. It yaws by tilting every rotor round the balance point. Signs as in the game:
    /// pitch + is nose down, roll + is right, yaw + is nose right; x right, z ahead.
    /// </summary>
    public sealed class RotorSet
    {
        /// <summary>The most main rotors that get a shaft of their own.</summary>
        public const int Most = 8;

        // As in RotorPair (one rotor of the game's two-rotor helicopter at full stick).
        private const double HubMoment = 55.5, AcrossMoment = 39.6, SideForce = 6.36, LiftPerCollective = 93;

        /// <summary>The rotors, as numbers in the list of main rotors.</summary>
        public int[] Index { get; private set; } = new int[0];
        public int Count => Index.Length;
        /// <summary>How much of the weight each lifts (adds up to 1).</summary>
        public double[] Share { get; private set; } = new double[0];
        /// <summary>1 turns clockwise seen from above, -1 the other way.</summary>
        public int[] Turns { get; private set; } = new int[0];
        /// <summary>How many turn the other way from the design, where all turned one way and it would spin.</summary>
        public int TurnedBack { get; private set; }
        /// <summary>No lift on them all holds the balance point up: it is not well between the hubs.</summary>
        public bool OffBalance { get; private set; }
        /// <summary>False when all sit on one mast: they steer as the stock pair does.</summary>
        public bool Separate { get; private set; }
        /// <summary>Most collective added on one rotor and taken off another at full stick.</summary>
        public double Lever { get; private set; }

        private double _leanRoll, _leanPitch, _yawPerTorque, _rr, _rp, _pp;
        private double[] _yawRoll = new double[0], _yawPitch = new double[0], _liftRoll = new double[0], _liftPitch = new double[0];

        /// <summary>The rotors among these (the biggest <see cref="Most"/>), or null with fewer than three. <paramref name="balance"/> and <paramref name="stockRadius"/> as for the pair.</summary>
        public static RotorSet? Of(IList<RotorDef> mains, IList<double> balance, double stockRadius = 7.99)
        {
            var all = mains.Select((r, i) => (r, i)).Where(x => x.r.Position != null && x.r.Position.Length == 3).OrderByDescending(x => x.r.RadiusM).ThenBy(x => x.i).Take(Most).OrderBy(x => x.i).ToList();
            int n = all.Count;
            if (n < 3) return null;
            double small = System.Math.Max(0.2, all.Min(a => a.r.RadiusM));
            var x = all.Select(a => a.r.Position[0] - balance[0]).ToArray();
            var z = all.Select(a => a.r.Position[2] - balance[2]).ToArray();
            var disc = all.Select(a => System.Math.Max(0.04, a.r.RadiusM * a.r.RadiusM)).ToArray();
            var size = all.Select(a => stockRadius > 0.1 ? a.r.RadiusM / stockRadius : 1).ToArray();
            var s = new RotorSet { Index = all.Select(a => a.i).ToArray() };

            double total = disc.Sum(), mx = Sum(disc, x) / total, mz = Sum(disc, z) / total;
            var wide = Axes(disc, x.Select(v => v - mx).ToArray(), z.Select(v => v - mz).ToArray());
            // Apart along a line when the hubs spread more than a third of the smallest rotor.
            var lines = wide.Where(a => System.Math.Sqrt(a.spread / total) >= 0.35 * small).ToList();
            s.Separate = lines.Count > 0;

            (s.Share, s.OffBalance) = Lift(disc, lines.Select(a => x.Select((v, i) => v * a.x + z[i] * a.z).ToArray()).ToList());
            // As designed, if some turn each way; else half of them turned back: the ones that leave the torques most even, and the least lean when it yaws.
            s.Turns = all.Select(a => a.r.Direction == "cw" ? 1 : -1).ToArray();
            if (s.Turns.Distinct().Count() == 1)
            {
                int way = s.Turns[0];
                double Left(int[] t, Func<int, double> by) => System.Math.Abs(s.Share.Select((v, i) => v * t[i] * size[i] * by(i)).Sum());
                s.Turns = Enumerable.Range(1, (1 << n) - 2).Select(m => Enumerable.Range(0, n).Select(i => (m >> i & 1) != 0 ? -way : way).ToArray())
                    .OrderBy(t => System.Math.Round(Left(t, _ => 1), 2)).ThenBy(t => t.Count(d => d != way)).ThenBy(t => System.Math.Round(Left(t, i => x[i]) + Left(t, i => z[i]), 3)).First();
                s.TurnedBack = s.Turns.Count(d => d != way);
            }
            s._yawRoll = new double[n]; s._yawPitch = new double[n]; s._liftRoll = new double[n]; s._liftPitch = new double[n];
            if (!s.Separate) { s._rr = s._pp = 1; return s; }

            // Full stick turns it over as hard as all the rotors' tilt would, so the game's stability system flies it as it flies its own.
            double far = System.Math.Max(0.01, x.Select((v, i) => System.Math.Sqrt(v * v + z[i] * z[i])).Max());
            double moment = HubMoment * 2 * Sum(s.Share, size), lift = 2 * s.Share.Sum();
            foreach (var a in Axes(s.Share.Select(v => 2 * v).ToArray(), x, z))
            {
                var at = x.Select((v, i) => v * a.x + z[i] * a.z).ToArray();
                double end = at.Max(v => System.Math.Abs(v));
                if (System.Math.Sqrt(a.spread / lift) >= 0.35 * small)
                {
                    double lever = System.Math.Max(0.04, System.Math.Min(0.35, moment / System.Math.Max(1, LiftPerCollective * a.spread / end)));
                    s.Lever = System.Math.Max(s.Lever, lever);
                    for (int i = 0; i < n; i++) { s._liftRoll[i] += lever / end * a.x * at[i]; s._liftPitch[i] += lever / end * a.z * at[i]; }
                }
                else { s._rr += a.x * a.x; s._rp += a.x * a.z; s._pp += a.z * a.z; }
            }
            for (int i = 0; i < n; i++) { s._yawRoll[i] = z[i] / far; s._yawPitch[i] = -x[i] / far; }
            // Tilted round the balance point they also lean it (a blade answers a third of a turn late): taken out again.
            double back = 0.9 * AcrossMoment / moment / far;
            s._leanRoll = back * s.Share.Select((v, i) => 2 * v * s.Turns[i] * x[i]).Sum();
            s._leanPitch = back * s.Share.Select((v, i) => 2 * v * s.Turns[i] * z[i]).Sum();
            s._yawPerTorque = PerTorque(s.Share, x, z);
            return s;
        }

        private static double Sum(double[] a, double[] b) => a.Select((v, i) => v * b[i]).Sum();

        private static double PerTorque(double[] share, double[] x, double[] z)
        {
            double far = System.Math.Max(0.01, x.Select((v, i) => System.Math.Sqrt(v * v + z[i] * z[i])).Max());
            return 1 / System.Math.Max(1, SideForce * 2 * share.Select((v, i) => v * (x[i] * x[i] + z[i] * z[i])).Sum() / far);
        }

        /// <summary>The two lines at right angles along which these places spread most and least, and how much (weighted).</summary>
        private static List<(double x, double z, double spread)> Axes(double[] weight, double[] x, double[] z)
        {
            double xx = weight.Select((w, i) => w * x[i] * x[i]).Sum(), zz = weight.Select((w, i) => w * z[i] * z[i]).Sum(), xz = weight.Select((w, i) => w * x[i] * z[i]).Sum();
            double turn = System.Math.Abs(xz) < 1e-9 * (xx + zz) ? (xx > zz ? System.Math.PI / 2 : 0) : 0.5 * System.Math.Atan2(2 * xz, zz - xx);   // from ahead to the right
            double sin = System.Math.Sin(turn), cos = System.Math.Cos(turn);
            double Spread(double ax, double az) => System.Math.Max(0, xx * ax * ax + 2 * xz * ax * az + zz * az * az);
            return new List<(double, double, double)> { (sin, cos, Spread(sin, cos)), (cos, -sin, Spread(cos, -sin)) };
        }

        /// <summary>
        /// Each rotor's part of the weight: as its disc's size asks for, changed as little as it takes to balance along every line in <paramref name="along"/>.
        /// </summary>
        private static (double[] share, bool off) Lift(double[] disc, List<double[]> along)
        {
            int n = disc.Length;
            double total = disc.Sum();
            double[]? Solve(IEnumerable<double[]> level)
            {
                // The least change from the discs' own shares that meets each condition, one at right angles to the next.
                var done = new List<(double[] u, double t)>();
                foreach (var (row, want) in new[] { (Enumerable.Repeat(1.0, n).ToArray(), 1.0) }.Concat(level.Select(l => (l, 0.0))))
                {
                    var h = row.Select((v, i) => v * System.Math.Sqrt(disc[i])).ToArray(); double whole = System.Math.Sqrt(Sum(h, h)), t = want;
                    foreach (var (u, to) in done) { double c = Sum(h, u); for (int i = 0; i < n; i++) h[i] -= c * u[i]; t -= c * to; }
                    double left = System.Math.Sqrt(Sum(h, h));
                    if (left < 1e-6 * System.Math.Max(1e-9, whole)) { if (System.Math.Abs(t) > 1e-6 * whole) return null; continue; }
                    done.Add((h.Select(v => v / left).ToArray(), t / left));
                }
                return Enumerable.Range(0, n).Select(i => System.Math.Sqrt(disc[i]) * done.Sum(d => d.u[i] * d.t)).ToArray();
            }
            // Less than half of what its disc asks for, and a rotor is next to useless.
            var least = disc.Select(d => 0.5 * d / total).ToArray();
            bool Good(double[]? v) => v != null && !v.Where((a, i) => a < least[i] - 1e-9).Any();
            var share = Solve(along) ?? disc.Select(d => d / total).ToArray();
            bool off = !Good(share);
            for (int k = 0; k < 40 && !Good(share); k++)
            {
                share = share.Select((v, i) => System.Math.Max(v, least[i])).ToArray();
                double sum = share.Sum(); share = share.Select(v => v / sum).ToArray();
            }
            return (share, off);
        }

        /// <summary>What <see cref="Mix"/> needs, as plain numbers, for the mod to keep on the helicopter.</summary>
        public double[] Numbers()
            => new[] { Separate ? 1 : 0, _leanRoll, _leanPitch, _yawPerTorque, _rr, _rp, _pp }.Concat(Enumerable.Range(0, Count).SelectMany(i => new[] { _yawRoll[i], _yawPitch[i], _liftRoll[i], _liftPitch[i] })).ToArray();

        /// <summary>The set back from <see cref="Numbers"/>; null when they aren't one.</summary>
        public static RotorSet? From(IList<double> n)
        {
            if (n.Count < 7 + 3 * 4 || (n.Count - 7) % 4 != 0) return null;
            double[] Every(int k) => Enumerable.Range(0, (n.Count - 7) / 4).Select(i => n[7 + 4 * i + k]).ToArray();
            return new RotorSet
            {
                Index = Enumerable.Range(0, (n.Count - 7) / 4).ToArray(), Separate = n[0] == 1, _leanRoll = n[1], _leanPitch = n[2], _yawPerTorque = n[3], _rr = n[4], _rp = n[5], _pp = n[6],
                _yawRoll = Every(0), _yawPitch = Every(1), _liftRoll = Every(2), _liftPitch = Every(3),
            };
        }

        /// <summary>What each rotor does for the pilot's stick; <paramref name="torque"/> as for <see cref="RotorPair.Mix"/>.</summary>
        public RotorStick[] Mix(double pitch, double roll, double yaw, double throttle, double torque = 0)
        {
            double turn = Separate ? RotorPair.Turning(yaw) - System.Math.Max(-0.5, System.Math.Min(0.5, torque * _yawPerTorque)) : 0;
            double r = roll - _leanRoll * turn, p = pitch - _leanPitch * turn;
            return Enumerable.Range(0, Count).Select(i => new RotorStick
            {
                Roll = Clamp(_rr * r + _rp * p + turn * _yawRoll[i]),
                Pitch = Clamp(_rp * r + _pp * p + turn * _yawPitch[i]),
                Collective = throttle - _liftRoll[i] * r - _liftPitch[i] * p,
            }).ToArray();
        }

        private static double Clamp(double v) => System.Math.Max(-1, System.Math.Min(1, v));

        /// <summary>
        /// Blades that pass between each other where discs meet: for each rotor the one it is geared to (-1: none) and the angle (degrees) it is set at: its angle is that one's,
        /// times -1 when they turn opposite ways, plus this. <paramref name="blade"/>: where a blade of each stands with its hub at nought.
        /// </summary>
        public static (int to, double offset)[] Mesh(IList<RotorDef> rotors, IList<int> turns, IList<double> blade)
        {
            var mesh = rotors.Select(_ => (to: -1, offset: 0.0)).ToArray();
            var open = new List<int>(); var left = Enumerable.Range(0, rotors.Count).ToList();
            double Apart(int a, int b) { double dx = rotors[a].Position[0] - rotors[b].Position[0], dz = rotors[a].Position[2] - rotors[b].Position[2]; return System.Math.Sqrt(dx * dx + dz * dz); }
            while (left.Count > 0)
            {
                if (open.Count == 0) { open.Add(left[0]); left.RemoveAt(0); continue; }
                int a = open[0]; open.RemoveAt(0);
                foreach (int b in left.Where(b => rotors[a].Blades == rotors[b].Blades && Apart(a, b) < rotors[a].RadiusM + rotors[b].RadiusM).OrderBy(b => Apart(a, b)).ToList())
                {
                    // (On one mast there is no line between them: any will do.)
                    double line = Apart(a, b) < 0.1 ? 0 : System.Math.Atan2(rotors[b].Position[0] - rotors[a].Position[0], rotors[b].Position[2] - rotors[a].Position[2]) * 180 / System.Math.PI;
                    double gap = 180.0 / System.Math.Max(1, rotors[a].Blades) + 180 - blade[b];
                    mesh[b] = (a, turns[a] == turns[b] ? gap + blade[a] : gap + 2 * line - blade[a]);
                    open.Add(b); left.Remove(b);
                }
            }
            return mesh;
        }
    }
}
