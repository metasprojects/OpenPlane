using System;
using System.Collections.Generic;
using OpenPlane.Core.Design;

namespace OpenPlane.Core.Physics
{
    /// <summary>The body cut across at one place along the plane: how wide, low and high its skin is there.</summary>
    public sealed class BodySection
    {
        public double MinX { get; private set; } = double.PositiveInfinity;
        public double MaxX { get; private set; } = double.NegativeInfinity;
        public double MinY { get; private set; } = double.PositiveInfinity;
        public double MaxY { get; private set; } = double.NegativeInfinity;
        public bool Any => MaxX >= MinX;

        /// <summary>Cuts the meshes with the plane z = <paramref name="z"/>, keeping what's within <paramref name="halfWidth"/> of the middle.</summary>
        public static BodySection At(IList<MeshData> meshes, double z, double halfWidth = 3)
        {
            var s = new BodySection();
            foreach (var m in meshes)
            {
                var v = m.Vertices; var t = m.Triangles;
                if (v == null || t == null) continue;
                for (int i = 0; i + 2 < t.Length; i += 3)
                    for (int e = 0; e < 3; e++)
                    {
                        int a = t[i + e] * 3, b = t[i + (e + 1) % 3] * 3;
                        double za = v[a + 2] - z, zb = v[b + 2] - z;
                        if (za > 0 == zb > 0) continue;
                        double k = za / (za - zb), x = v[a] + k * (v[b] - v[a]), y = v[a + 1] + k * (v[b + 1] - v[a + 1]);
                        if (System.Math.Abs(x) > halfWidth) continue;
                        s.MinX = System.Math.Min(s.MinX, x); s.MaxX = System.Math.Max(s.MaxX, x);
                        s.MinY = System.Math.Min(s.MinY, y); s.MaxY = System.Math.Max(s.MaxY, y);
                    }
            }
            return s;
        }

        /// <summary>The body's front and back (z) near the middle of the plane.</summary>
        public static (double front, double back) Ends(IList<MeshData> meshes, double halfWidth = 1.5)
        {
            double front = double.NegativeInfinity, back = double.PositiveInfinity;
            foreach (var m in meshes)
                for (int i = 0; m.Vertices != null && i + 2 < m.Vertices.Length; i += 3)
                {
                    if (System.Math.Abs(m.Vertices[i]) > halfWidth) continue;
                    front = System.Math.Max(front, m.Vertices[i + 2]); back = System.Math.Min(back, m.Vertices[i + 2]);
                }
            return (front, back);
        }
    }
}
