using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Preview;
using Xunit;

namespace OpenPlane.Core.Tests
{
    public class TopViewTests
    {
        private const int N = TopView.Size;
        private static TopView Of(string id)
        {
            var g = DesignGenerator.Generate(Templates.All.Concat(Templates.Helicopters).First(t => t.Id == id).Create(), new List<MeshData>());
            return PlanePicture.Top(g.Design, g.Meshes);
        }

        [Fact]
        public void EveryStarterPlaneIsDrawnNoseUpAndTheSameOnBothSides()
        {
            // Set OPENPLANE_PICTURES to a folder to get the drawings there.
            var save = System.Environment.GetEnvironmentVariable("OPENPLANE_PICTURES");
            foreach (var t in Templates.All.Where(t => t.Id != "blank").Concat(Templates.Helicopters))
            {
                var v = Of(t.Id);
                Assert.False(v.Empty);
                int filled = v.Shape.Count(x => x > 0), odd = 0;
                Assert.InRange(filled, N * N / 25, N * N * 3 / 4);
                for (int y = 0; y < N; y++) for (int x = 0; x < N / 2; x++) if (v.Shape[y * N + x] != v.Shape[y * N + N - 1 - x]) odd++;
                if (!Templates.Helicopters.Contains(t)) Assert.True(odd < filled / 40, $"{t.Id}: {odd} of {filled} pixels differ between the sides");
                // Lines run on the plane or right beside it, and leave most of it clear.
                int lines = v.Lines.Count(x => x == 255);
                Assert.InRange(lines, 500, N * N / 8);
                if (save != null)
                {
                    byte[] Rgba(byte[] a) { var p = new byte[a.Length * 4]; for (int i = 0; i < a.Length; i++) { p[i * 4] = p[i * 4 + 1] = p[i * 4 + 2] = a[i]; p[i * 4 + 3] = 255; } return p; }
                    File.WriteAllBytes(Path.Combine(save, "top-" + t.Id + ".png"), Png.Encode(256, 256, Rgba(v.Icon(256))));
                    File.WriteAllBytes(Path.Combine(save, "lines-" + t.Id + ".png"), Png.Encode(N, N, Rgba(v.Lines)));
                }
            }
        }

        [Fact]
        public void TheTopOfThePictureIsTheNose()
        {
            var g = DesignGenerator.Generate(Templates.Fighter(), new List<MeshData>());
            var v = PlanePicture.Top(g.Design, g.Meshes);
            int Row(int y) => Enumerable.Range(0, N).Count(x => v.Shape[y * N + x] > 0);
            int first = Enumerable.Range(0, N).First(y => Row(y) > 0);
            double nose = v.CenterZ + (N / 2.0 - first) * v.MetresPerPixel;
            Assert.InRange(nose, g.Meshes.SelectMany(m => Enumerable.Range(0, m.Vertices.Length / 3).Select(i => (double)m.Vertices[i * 3 + 2])).Max() - 0.2, 100);
        }

        [Fact]
        public void EachPartGetsItsOwnArea()
        {
            var v = Of("fighter");
            double half = N / 2.0 * v.MetresPerPixel;
            var parts = new List<(double, double, double, double)> { (-0.6, 0.6, -half, half), (-half, -0.6, -half, half), (0.6, half, -half, half), (50, 51, 0, 1) };
            var share = v.Share(parts, 128);
            Assert.Equal(new[] { -1, 0, 1, 2 }, share.Distinct().OrderBy(x => x));
            for (int y = 0; y < 128; y++)
                for (int x = 0; x < 128; x++)
                    if (share[y * 128 + x] == 1) Assert.True(x < 64); else if (share[y * 128 + x] == 2) Assert.True(x >= 64);
            Assert.InRange(share.Count(x => x == 1) / (double)share.Count(x => x == 2), 0.95, 1.05);
        }

        [Fact]
        public void APlaneWithoutAShapeHasNoPicture() => Assert.True(PlanePicture.Top(new AircraftDesign(), new List<MeshData>()).Empty);
    }
}
