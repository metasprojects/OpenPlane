using System;
using System.Collections.Generic;
using OpenPlane.Core.Design;

namespace OpenPlane.Core.Preview
{
    /// <summary>
    /// A plane seen from straight above, nose up: the shape for the game's map marker and hangar button, and the line drawing for its
    /// damage picture. Square, <see cref="Size"/> pixels a side, rows from the top.
    /// </summary>
    public sealed class TopView
    {
        public const int Size = 512;
        /// <summary>255 where the plane is.</summary>
        public byte[] Shape { get; } = new byte[Size * Size];
        /// <summary>How strong a line is: round the plane, between its pieces and where one stands well above another.</summary>
        public byte[] Lines { get; } = new byte[Size * Size];
        /// <summary>The middle of the picture on the plane (m, x to the right and z ahead) and how much a pixel shows.</summary>
        public double CenterX { get; internal set; }
        public double CenterZ { get; internal set; }
        public double MetresPerPixel { get; internal set; } = 1;
        public bool Empty { get; internal set; } = true;

        /// <summary>The shape with smooth edges, <paramref name="size"/> pixels a side (a divisor of <see cref="Size"/>).</summary>
        public byte[] Icon(int size)
        {
            int k = Size / size; var to = new byte[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    int sum = 0;
                    for (int j = 0; j < k; j++) for (int i = 0; i < k; i++) sum += Shape[(y * k + j) * Size + x * k + i];
                    to[y * size + x] = (byte)(sum / (k * k));
                }
            return to;
        }

        /// <summary>
        /// Splits the plane between its parts, each given by the box it fills (m): which part every pixel belongs to, -1 off the plane. A
        /// pixel goes to the part whose box is nearest, and inside several boxes to the one whose middle is nearest.
        /// </summary>
        public int[] Share(IList<(double x0, double x1, double z0, double z1)> parts, int size)
        {
            int k = Size / size; var to = new int[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    int at = y * size + x; to[at] = -1;
                    bool on = false;
                    for (int j = 0; j < k && !on; j++) for (int i = 0; i < k && !on; i++) on = Shape[(y * k + j) * Size + x * k + i] != 0;
                    if (!on) continue;
                    double px = CenterX + ((x + 0.5) * k - Size / 2.0) * MetresPerPixel, pz = CenterZ - ((y + 0.5) * k - Size / 2.0) * MetresPerPixel, best = double.MaxValue;
                    for (int p = 0; p < parts.Count; p++)
                    {
                        var b = parts[p];
                        double dx = System.Math.Max(0, System.Math.Max(b.x0 - px, px - b.x1)), dz = System.Math.Max(0, System.Math.Max(b.z0 - pz, pz - b.z1));
                        double mx = px - (b.x0 + b.x1) / 2, mz = pz - (b.z0 + b.z1) / 2;
                        double far = System.Math.Sqrt(dx * dx + dz * dz) + 0.15 * System.Math.Sqrt(mx * mx + mz * mz);
                        if (far < best) { best = far; to[at] = p; }
                    }
                }
            return to;
        }
    }

    public static partial class PlanePicture
    {
        /// <summary>The plane from straight above.</summary>
        public static TopView Top(AircraftDesign design, IList<MeshData> meshes)
        {
            const int N = TopView.Size;
            var s = Collect(design, meshes, null); var view = new TopView();
            double x0 = double.MaxValue, x1 = double.MinValue, z0 = double.MaxValue, z1 = double.MinValue;
            foreach (var c in s.Corners) { x0 = System.Math.Min(x0, c.P.X); x1 = System.Math.Max(x1, c.P.X); z0 = System.Math.Min(z0, c.P.Z); z1 = System.Math.Max(z1, c.P.Z); }
            double side = System.Math.Max(x1 - x0, z1 - z0);
            if (s.Paints.Count == 0 || !(side > 0.01) || double.IsInfinity(side)) return view;
            view.CenterX = (x0 + x1) / 2; view.CenterZ = (z0 + z1) / 2; view.MetresPerPixel = side / (N * 0.97);

            var piece = new int[N * N]; var high = new float[N * N];
            for (int i = 0; i < piece.Length; i++) { piece[i] = -1; high[i] = float.MinValue; }
            for (int t = 0; t < s.Paints.Count; t++)
            {
                (double x, double y, double h) At(int k)
                {
                    var p = s.Corners[t * 3 + k].P;
                    return (N / 2.0 + (p.X - view.CenterX) / view.MetresPerPixel, N / 2.0 - (p.Z - view.CenterZ) / view.MetresPerPixel, p.Y);
                }
                var a = At(0); var b = At(1); var c = At(2);
                double area = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
                if (System.Math.Abs(area) < 1e-9) continue;
                int left = System.Math.Max(0, (int)System.Math.Floor(System.Math.Min(a.x, System.Math.Min(b.x, c.x)) - 0.5)), right = System.Math.Min(N - 1, (int)System.Math.Ceiling(System.Math.Max(a.x, System.Math.Max(b.x, c.x)) - 0.5));
                int top = System.Math.Max(0, (int)System.Math.Floor(System.Math.Min(a.y, System.Math.Min(b.y, c.y)) - 0.5)), bottom = System.Math.Min(N - 1, (int)System.Math.Ceiling(System.Math.Max(a.y, System.Math.Max(b.y, c.y)) - 0.5));
                for (int y = top; y <= bottom; y++)
                    for (int x = left; x <= right; x++)
                    {
                        double qx = x + 0.5, qy = y + 0.5;
                        double v = ((qx - a.x) * (c.y - a.y) - (qy - a.y) * (c.x - a.x)) / area, w = ((b.x - a.x) * (qy - a.y) - (b.y - a.y) * (qx - a.x)) / area;
                        if (v < -1e-6 || w < -1e-6 || v + w > 1 + 1e-6) continue;
                        float h = (float)(a.h + (b.h - a.h) * v + (c.h - a.h) * w); int at = y * N + x;
                        if (h > high[at]) { high[at] = h; piece[at] = s.Pieces[t]; }
                    }
            }

            var seen = new Dictionary<int, int>(); int filled = 0;
            for (int i = 0; i < piece.Length; i++)
                if (piece[i] >= 0) { view.Shape[i] = 255; filled++; seen.TryGetValue(piece[i], out int n); seen[piece[i]] = n + 1; }
            view.Empty = filled == 0;
            // Rivets, handles and the like would turn it into noise: only pieces that show get a line round them.
            int enough = System.Math.Max(30, filled / 500);
            bool Shows(int id) => seen[id] >= enough;
            // The small ones count as part of what is beside them, so they leave no gap in a line.
            for (int y = 0; y < N; y++)
                for (int x = 1; x < N; x++)
                {
                    int p = y * N + x;
                    if (piece[p] >= 0 && piece[p - 1] >= 0 && !Shows(piece[p])) piece[p] = piece[p - 1];
                }
            float step = (float)(0.02 * side);
            bool Line(int p, int q)
            {
                if (piece[p] < 0 || piece[q] < 0) return piece[p] != piece[q];
                return piece[p] != piece[q] ? Shows(piece[p]) && Shows(piece[q]) : System.Math.Abs(high[p] - high[q]) > step;
            }
            for (int y = 0; y < N - 1; y++)
                for (int x = 0; x < N - 1; x++)
                {
                    int p = y * N + x;
                    if (!Line(p, p + 1) && !Line(p, p + N)) continue;
                    for (int j = -1; j <= 2; j++)
                        for (int i = -1; i <= 2; i++)
                        {
                            if (x + i < 0 || y + j < 0 || x + i >= N || y + j >= N) continue;
                            byte strong = (byte)(i >= 0 && i <= 1 && j >= 0 && j <= 1 ? 255 : 90); int q = (y + j) * N + x + i;
                            if (view.Lines[q] < strong) view.Lines[q] = strong;
                        }
                }
            return view;
        }
    }
}
