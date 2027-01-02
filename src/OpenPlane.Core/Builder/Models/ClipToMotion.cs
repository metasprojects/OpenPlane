using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;

namespace OpenPlane.Core.Builder.Models
{
    /// <summary>
    /// A part's movement in a clip as OpenPlane's own: a turn about one hinge, a slide along one line, or a spin. A part at
    /// rest stands as the model shows it; the clip's farthest point is "full".
    /// </summary>
    public static class ClipToMotion
    {
        /// <summary>Words in a clip's or a part's name and what moves such a part, the surest first.</summary>
        private static readonly (string word, string driver)[] Words =
        {
            ("airbrake", MotionDef.Airbrake), ("air brake", MotionDef.Airbrake), ("speedbrake", MotionDef.Airbrake), ("speed brake", MotionDef.Airbrake), ("spoiler", MotionDef.Airbrake),
            ("canopy", MotionDef.Canopy), ("hood", MotionDef.Canopy), ("ladder", MotionDef.Canopy),
            ("bay", MotionDef.Bay), ("weapon", MotionDef.Bay), ("bomb", MotionDef.Bay),
            ("propeller", MotionDef.Spin), ("prop", MotionDef.Spin), ("rotor", MotionDef.Spin), ("fan", MotionDef.Spin), ("spin", MotionDef.Spin),
            ("gear", MotionDef.Gear), ("wheel", MotionDef.Gear), ("strut", MotionDef.Gear), ("flap", MotionDef.Gear), ("slat", MotionDef.Gear), ("undercarriage", MotionDef.Gear),
            ("aileron", MotionDef.Roll), ("elevon", MotionDef.Pitch), ("elevator", MotionDef.Pitch), ("stabil", MotionDef.Pitch), ("tailplane", MotionDef.Pitch), ("canard", MotionDef.Pitch), ("rudder", MotionDef.Yaw),
            ("throttle", MotionDef.Throttle), ("nozzle", MotionDef.Throttle), ("door", MotionDef.Bay), ("brake", MotionDef.Airbrake),
        };

        public const string PickOne = "Pick what moves it";

        /// <summary>What moves a part, by the name of the part or of its clip; null when neither says.</summary>
        public static string? DriverFromName(params string?[] names)
        {
            foreach (var name in names)
            {
                var low = System.Text.RegularExpressions.Regex.Replace(name ?? "", "([a-z])([A-Z])", "$1 $2").ToLowerInvariant().Replace('_', ' ').Replace('-', ' ').Replace('.', ' ');
                foreach (var (word, driver) in Words)
                {
                    // Short words only on their own ("bay", but not "Bayonet"; "propeller" is a word of its own).
                    int at = low.IndexOf(word, StringComparison.Ordinal);
                    if (at < 0) continue;
                    bool starts = at == 0 || !char.IsLetter(low[at - 1]) || word.Length > 4;
                    int end = at + word.Length;
                    bool ends = end >= low.Length || !char.IsLetter(low[end]) || word.Length > 4 || low[end] == 's';
                    if (starts && ends) return driver;
                }
            }
            return null;
        }

        /// <summary>
        /// How a node moves by its own track in the model's clips, in the plane's axes (<paramref name="toPlane"/> takes the
        /// model there). Null and no reason when it doesn't move by itself; null and a reason when OpenPlane can't move it so.
        /// </summary>
        public static (MotionDef? motion, string? why) From(ModelScene s, int node, double[] toPlane)
        {
            string? why = null;
            foreach (var clip in s.Clips)
            {
                var tracks = clip.Tracks.Where(t => t.Node == node).ToList();
                if (tracks.Count == 0) continue;
                var (motion, reason) = From(s, clip, tracks, node, toPlane);
                if (motion != null) return (motion, reason);
                why ??= reason;
            }
            return (null, why);
        }

        private static (MotionDef?, string?) From(ModelScene s, ModelClip clip, List<ModelTrack> tracks, int node, double[] toPlane)
        {
            string name = s.Nodes[node].Name;
            var scale = tracks.FirstOrDefault(t => t.Path == "scale");
            if (scale != null && scale.Values.Any(v => Enumerable.Range(0, 3).Any(i => System.Math.Abs(v[i] - scale.Values[0][i]) > 0.01)))
                return (null, $"\"{name}\" grows or shrinks in its clip; OpenPlane's parts turn and slide.");

            // Where the part is at each moment, against where it rests, in the plane's axes.
            var rest = s.Nodes[node].Local;
            var parent = s.Nodes[node].Parent >= 0 ? s.World(s.Nodes[node].Parent) : Mat4.Identity;
            var stage = Mat4.Multiply(toPlane, parent);
            var back = Inverse(Mat4.Multiply(stage, rest));
            if (back == null) return (null, null);
            var times = tracks.SelectMany(t => t.Times).Distinct().OrderBy(t => t).ToList();
            // Half-way moments too, so a turn of half a circle between two keys keeps its direction.
            times = times.SelectMany((t, i) => i + 1 < times.Count ? new[] { t, (t + times[i + 1]) / 2 } : new[] { t }).ToList();
            if (times.Count > 4000) times = times.Where((_, i) => i % (times.Count / 2000) == 0).ToList();
            var (t0, r0, s0) = Split(rest);
            var moves = times.Select(time =>
            {
                double[] At(string path, double[] still) => tracks.FirstOrDefault(t => t.Path == path) is ModelTrack t ? Value(t, time) : still;
                return Mat4.Multiply(Mat4.Multiply(stage, Mat4.Trs(At("translation", t0), At("rotation", r0), s0)), back);
            }).ToList();

            var turns = moves.Select(Turn).ToList();
            var origin = Mat4.Apply(Mat4.Multiply(stage, rest), Vec3.Zero);
            var shifts = moves.Select(m => Mat4.Apply(m, origin) - origin).ToList();
            double most = turns.Max(t => t.angle), farthest = shifts.Max(v => v.Length);
            if (most < 0.5 && farthest < 0.002) return (null, null);

            MotionDef motion;
            int full;
            if (most < 0.5)
            {
                full = shifts.FindIndex(v => v.Length == farthest);
                var way = shifts[full].Normalized;
                if (shifts.Any(v => (v - way * Vec3.Dot(v, way)).Length > 0.01 * farthest + 0.0005))
                    return (null, $"\"{name}\" goes round a corner in its clip; OpenPlane slides a part along one line.");
                motion = new MotionDef { Slide = true, Axis = way.ToArray(), Amount = farthest, Pivot = origin.ToArray() };
            }
            else
            {
                full = turns.FindIndex(t => t.angle == most);
                var axis = turns[full].axis;
                if (turns.Any(t => t.angle > 1 && System.Math.Abs(Vec3.Dot(t.axis, axis)) < System.Math.Cos(2.0 / 180 * System.Math.PI)))
                    return (null, $"\"{name}\" turns about more than one line in its clip; OpenPlane turns a part about one hinge.");
                var pivot = Pivot(origin, shifts[full], axis, most);
                if (pivot == null) return (null, $"\"{name}\" turns and slides at once in its clip; OpenPlane's parts do one of the two.");

                // The turn from moment to moment, so it can go on past half a circle.
                double total = 0, forth = 0, away = 0;
                for (int i = 1; i < moves.Count; i++)
                {
                    var (angle, about) = Turn(Mat4.Multiply(moves[i], Inverse(moves[i - 1])!));
                    double step = Vec3.Dot(about, axis) < 0 ? -angle : angle;
                    total += step;
                    if (step > 0) forth += step; else away -= step;
                }
                double seconds = times[times.Count - 1] - times[0];
                if (System.Math.Abs(total) > 180 && System.Math.Min(forth, away) < 1 && seconds > 0)
                    motion = new MotionDef { Driver = MotionDef.Spin, Axis = axis.ToArray(), Pivot = pivot.Value.ToArray(), Amount = System.Math.Round(total / 6 / seconds, 1) };
                else
                {
                    // The hinge must hold at every moment, not only at the farthest.
                    double reach = System.Math.Max(0.05, farthest);
                    for (int i = 0; i < moves.Count; i++)
                        if ((Mat4.Apply(moves[i], pivot.Value) - pivot.Value).Length > 0.02 * reach + 0.002)
                            return (null, $"\"{name}\" turns and slides at once in its clip; OpenPlane's parts do one of the two.");
                    motion = new MotionDef { Axis = axis.ToArray(), Pivot = pivot.Value.ToArray(), Amount = most };
                }
            }

            // The axis points the usual way (right, up or forward) and the amount says which way round.
            var a = Vec3.FromArray(motion.Axis);
            double big = System.Math.Abs(a.X) >= System.Math.Abs(a.Y) && System.Math.Abs(a.X) >= System.Math.Abs(a.Z) ? a.X : System.Math.Abs(a.Y) >= System.Math.Abs(a.Z) ? a.Y : a.Z;
            if (big < 0) { motion.Axis = (-a).ToArray(); motion.Amount = -motion.Amount; }
            motion.Axis = motion.Axis.Select(v => System.Math.Round(v, 5) + 0.0).ToArray();
            motion.Pivot = motion.Pivot.Select(v => System.Math.Round(v, 4) + 0.0).ToArray();
            if (motion.Driver == MotionDef.Spin) return (motion, null);
            motion.Amount = System.Math.Round(motion.Amount, motion.Slide ? 4 : 2);

            var driver = DriverFromName(name, clip.Name);
            if (driver == MotionDef.Spin) driver = null;   // (a rotor that only folds)
            motion.Driver = driver ?? MotionDef.Airbrake;
            // When it starts and stops within its clip, so doors still open before the legs come.
            double start = clip.Tracks.Min(t => t.Times[0]), length = clip.Tracks.Max(t => t.Times[t.Times.Length - 1]) - start;
            double Far(int i) => motion.Slide ? shifts[i].Length / farthest : turns[i].angle / most;
            int from = 0;
            while (from + 1 < full && Far(from + 1) < 0.01) from++;
            if (length > 0 && full > from)
            {
                motion.Seconds = System.Math.Round(System.Math.Max(0.1, System.Math.Min(30, times[full] - times[from])), 2);
                if (!MotionDef.IsStick(motion.Driver) && Far(moves.Count - 1) > 0.98 && Far(0) < 0.02)
                {
                    motion.From = System.Math.Round((times[from] - start) / length, 2);
                    motion.To = System.Math.Round((times[full] - start) / length, 2);
                    if (motion.To - motion.From < 0.02) { motion.From = 0; motion.To = 1; }
                }
            }
            return (motion, driver == null ? PickOne : null);
        }

        /// <summary>The point the turn leaves where it is, nearest to the part's own middle; null when it also slides along the hinge.</summary>
        private static Vec3? Pivot(Vec3 origin, Vec3 shift, Vec3 axis, double degrees)
        {
            double along = Vec3.Dot(shift, axis);
            if (System.Math.Abs(along) > 0.01 * shift.Length + 0.0005) return null;
            var flat = shift - axis * along;
            double half = degrees / 360 * System.Math.PI;
            // In the plane of the turn: the middle of the way, then sideways by half the way over tan(half the turn).
            return origin + flat * 0.5 + Vec3.Cross(axis, flat) * (0.5 / System.Math.Tan(half));
        }

        private static double[] Value(ModelTrack t, double time)
        {
            int i = Array.BinarySearch(t.Times, time);
            if (i >= 0) return t.Values[i];
            i = ~i;
            if (i == 0) return t.Values[0];
            if (i >= t.Times.Length) return t.Values[t.Values.Length - 1];
            double k = (time - t.Times[i - 1]) / System.Math.Max(1e-9, t.Times[i] - t.Times[i - 1]);
            double[] a = t.Values[i - 1], b = t.Values[i];
            double sign = t.Path == "rotation" && a.Zip(b, (x, y) => x * y).Sum() < 0 ? -1 : 1;   // (the short way round)
            return a.Zip(b, (x, y) => x * (1 - k) + y * sign * k).ToArray();
        }

        /// <summary>A matrix as move, turn and scale.</summary>
        internal static (double[] t, double[] r, double[] s) Split(double[] m)
        {
            double Len(int c) => System.Math.Sqrt(m[c] * m[c] + m[c + 1] * m[c + 1] + m[c + 2] * m[c + 2]);
            double sx = Len(0), sy = Len(4), sz = Len(8);
            if (Mat4.Det3(m) < 0) sx = -sx;
            return (new[] { m[12], m[13], m[14] }, Quaternion(m, sx, sy, sz), new[] { sx, sy, sz });
        }

        private static double[] Quaternion(double[] m, double sx, double sy, double sz)
        {
            double S(double v) => System.Math.Abs(v) < 1e-12 ? 1 : v;
            double m00 = m[0] / S(sx), m10 = m[1] / S(sx), m20 = m[2] / S(sx), m01 = m[4] / S(sy), m11 = m[5] / S(sy), m21 = m[6] / S(sy), m02 = m[8] / S(sz), m12 = m[9] / S(sz), m22 = m[10] / S(sz);
            double tr = m00 + m11 + m22;
            double[] q;
            if (tr > 0) { double k = System.Math.Sqrt(tr + 1) * 2; q = new[] { (m21 - m12) / k, (m02 - m20) / k, (m10 - m01) / k, k / 4 }; }
            else if (m00 > m11 && m00 > m22) { double k = System.Math.Sqrt(System.Math.Max(0, 1 + m00 - m11 - m22)) * 2; q = new[] { k / 4, (m01 + m10) / k, (m02 + m20) / k, (m21 - m12) / k }; }
            else if (m11 > m22) { double k = System.Math.Sqrt(System.Math.Max(0, 1 + m11 - m00 - m22)) * 2; q = new[] { (m01 + m10) / k, k / 4, (m12 + m21) / k, (m02 - m20) / k }; }
            else { double k = System.Math.Sqrt(System.Math.Max(0, 1 + m22 - m00 - m11)) * 2; q = new[] { (m02 + m20) / k, (m12 + m21) / k, k / 4, (m10 - m01) / k }; }
            return q;
        }

        /// <summary>How far a movement turns (0 to 180 degrees) and about which line.</summary>
        private static (double angle, Vec3 axis) Turn(double[] m)
        {
            var (_, q, _) = Split(m);
            if (q[3] < 0) q = q.Select(v => -v).ToArray();
            var v3 = new Vec3(q[0], q[1], q[2]);
            double angle = 2 * System.Math.Atan2(v3.Length, q[3]) * 180 / System.Math.PI;
            return (angle, v3.Length < 1e-9 ? Vec3.Up : v3.Normalized);
        }

        private static double[]? Inverse(double[] m)
        {
            double det = Mat4.Det3(m);
            if (System.Math.Abs(det) < 1e-18) return null;
            var r = new double[16];
            r[0] = (m[5] * m[10] - m[9] * m[6]) / det; r[4] = (m[8] * m[6] - m[4] * m[10]) / det; r[8] = (m[4] * m[9] - m[8] * m[5]) / det;
            r[1] = (m[9] * m[2] - m[1] * m[10]) / det; r[5] = (m[0] * m[10] - m[8] * m[2]) / det; r[9] = (m[8] * m[1] - m[0] * m[9]) / det;
            r[2] = (m[1] * m[6] - m[5] * m[2]) / det; r[6] = (m[4] * m[2] - m[0] * m[6]) / det; r[10] = (m[0] * m[5] - m[4] * m[1]) / det;
            var at = Mat4.Apply(r, new Vec3(m[12], m[13], m[14]));
            r[12] = -at.X; r[13] = -at.Y; r[14] = -at.Z; r[15] = 1;
            return r;
        }
    }
}
