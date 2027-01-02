using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;
using OpenPlane.Core.Preview;

namespace OpenPlane.Core.Physics
{
    using Math = System.Math;

    /// <summary>
    /// The plane for the builder's wind tunnel: its outside skin as the radar and drag sums see it, its wings cut into strips
    /// along the wind, and what weighs where. Metres, in the plane's own axes: x right, y up, z forward.
    /// </summary>
    public sealed class TunnelModel
    {
        /// <summary>One slice of a wing, front to back: inner front, inner back, outer back, outer front corner, and the way its top faces.</summary>
        public sealed class Strip
        {
            public double[] InnerFront { get; set; } = new double[3];
            public double[] InnerBack { get; set; } = new double[3];
            public double[] OuterBack { get; set; } = new double[3];
            public double[] OuterFront { get; set; } = new double[3];
            public double[] Up { get; set; } = new double[3];
            public int Wing { get; set; }
            /// <summary>Lies flat enough to carry the plane; a fin doesn't.</summary>
            public bool Flat { get; set; }
            /// <summary>Not a real piece: the lift going through the body from one wing to the other.</summary>
            public bool Through { get; set; }
        }

        /// <summary>Nine numbers a triangle, and the part each triangle belongs to.</summary>
        public float[] Corners { get; set; } = new float[0];
        public int[] Part { get; set; } = new int[0];
        public List<string> Parts { get; set; } = new List<string>();
        public List<Strip> Strips { get; set; } = new List<Strip>();

        public static TunnelModel Of(AircraftDesign d, IList<MeshData> meshes)
        {
            var (corners, part, names) = Signature.Skin(d, meshes);
            return new TunnelModel { Corners = corners, Part = part, Parts = names, Strips = Cut(d) };
        }

        private static List<Strip> Cut(AircraftDesign d)
        {
            var strips = new List<Strip>(); double span = Math.Max(1, d.Stats?.SpanM > 0 ? d.Stats.SpanM : 10);
            for (int w = 0; w < d.Wings.Count; w++)
            {
                var p = d.Wings[w]; var rf = Vec3.FromArray(p.RootLeading); var rb = Vec3.FromArray(p.RootTrailing); var tf = Vec3.FromArray(p.TipLeading); var tb = Vec3.FromArray(p.TipTrailing);
                var along = (tf + tb) / 2 - (rf + rb) / 2; along = new Vec3(along.X, along.Y, 0);   // straight across: along a swept wing a flap would come out too far in
                double length = along.Length; if (length < 0.05) continue; along = along / length;
                bool flat = DesignStats.IsHorizontal(p); int n = Math.Max(2, Math.Min(12, (int)Math.Round(length / Math.Max(0.35, span / 24))));
                double At(Vec3 v) => Vec3.Dot(v - (rf + rb) / 2, along) / length;
                Vec3 Back(double s)
                {
                    var back = Vec3.Lerp(rb, tb, s);
                    // Flaps, ailerons and rudders hang on behind the fixed part.
                    foreach (var f in p.Surfaces)
                    {
                        var a = Vec3.FromArray(f.RootTrailing); var b = Vec3.FromArray(f.TipTrailing); double sa = At(a), sb = At(b); if (Math.Abs(sb - sa) < 1e-6) continue;
                        double t = (s - sa) / (sb - sa); if (t < -0.02 || t > 1.02) continue;
                        var q = Vec3.Lerp(a, b, Math.Max(0, Math.Min(1, t))); if (q.Z < back.Z) back = q;
                    }
                    return back;
                }
                for (int i = 0; i < n; i++)
                {
                    double s0 = (double)i / n, s1 = (i + 1.0) / n, mid = (s0 + s1) / 2; Vec3 f0 = Vec3.Lerp(rf, tf, s0), f1 = Vec3.Lerp(rf, tf, s1), bm = Back(mid);
                    // The back edge at the slice's middle, laid parallel to the wing's own, so a flap that ends inside a slice doesn't leave a spike.
                    var shift = bm - Vec3.Lerp(rb, tb, mid);
                    strips.Add(new Strip { Wing = w, Flat = flat, Up = p.Up.ToArray(), InnerFront = f0.ToArray(), InnerBack = (Vec3.Lerp(rb, tb, s0) + shift).ToArray(), OuterBack = (Vec3.Lerp(rb, tb, s1) + shift).ToArray(), OuterFront = f1.ToArray() });
                }
                // From the root to the middle of the body, when nothing else of the plane's wings lies there: the lift doesn't stop at the skin.
                if (!flat || Math.Abs(rf.X) < 0.02 || Math.Abs(rf.X) > 0.3 * span || Math.Abs(tf.X) < Math.Abs(rf.X)) continue;
                var root = strips[strips.Count - n]; double z = (root.InnerFront[2] + root.InnerBack[2]) / 2, y = root.InnerFront[1];
                bool inner = d.Wings.Where((o, k) => k != w && DesignStats.IsHorizontal(o) && Math.Sign(o.TipLeading[0]) == Math.Sign(rf.X)).Any(o =>
                    Math.Abs(o.RootLeading[0]) < Math.Abs(rf.X) - 0.05 && Math.Abs(o.TipLeading[0]) > Math.Abs(rf.X) - 0.3 && Math.Abs(o.TipLeading[1] - y) < 0.5 && o.RootLeading[2] > z - 0.5 && o.RootTrailing[2] < z + 0.5);
                if (inner) continue;
                double[] Mid(double[] v) => new[] { 0, v[1], v[2] };
                strips.Add(new Strip { Wing = w, Flat = true, Through = true, Up = new double[] { 0, 1, 0 }, InnerFront = Mid(root.InnerFront), InnerBack = Mid(root.InnerBack), OuterBack = root.InnerBack.ToArray(), OuterFront = root.InnerFront.ToArray() });
            }
            return strips;
        }
    }
}
