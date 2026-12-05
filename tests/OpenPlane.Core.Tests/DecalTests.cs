using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;
using Xunit;

namespace OpenPlane.Core.Tests
{
    /// <summary>Decals: projection onto the skin, mirroring, and the pictures in the .oplane.</summary>
    public class DecalTests
    {
        private static readonly byte[] Png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 1, 2, 3, 4 };
        private static readonly string PngName = new string('a', 40) + ".png";

        [Fact]
        public void ProjectsOntoTheTopOfAWingOnly()
        {
            var wing = new WingPanel { RootLeading = new double[] { 0, 0, 2 }, RootTrailing = new double[] { 0, 0, -2 }, TipLeading = new double[] { 6, 0, 1 }, TipTrailing = new double[] { 6, 0, -1 } };
            var roundel = new DecalDef { Image = PngName, Position = new double[] { 4, 0.1, 0 }, Normal = new double[] { 0, 1, 0 }, Up = new double[] { 0, 0, 1 }, WidthM = 1, HeightM = 1, DepthM = 0.3 };
            var m = Decals.Project(roundel, Decals.Skin(new MeshData[0], new[] { wing }));
            Assert.True(m.TriangleCount > 0);
            int n = m.Vertices.Length / 3;
            for (int i = 0; i < n; i++)
            {
                Assert.InRange(m.Vertices[i * 3], 3.49f, 4.51f);
                Assert.InRange(m.Vertices[i * 3 + 2], -0.51f, 0.51f);
                Assert.True(m.Vertices[i * 3 + 1] > 0, "only the top face, lifted off the skin");
                Assert.InRange(m.Uvs[i * 2], -0.001f, 1.001f);
                Assert.InRange(m.Uvs[i * 2 + 1], -0.001f, 1.001f);
            }
            // The clipped patch covers the decal's square.
            double area = 0;
            for (int t = 0; t < m.Triangles.Length; t += 3)
            {
                Vec3 P(int k) => new Vec3(m.Vertices[k * 3], m.Vertices[k * 3 + 1], m.Vertices[k * 3 + 2]);
                area += Vec3.Cross(P(m.Triangles[t + 1]) - P(m.Triangles[t]), P(m.Triangles[t + 2]) - P(m.Triangles[t])).Length / 2;
            }
            Assert.InRange(area, 0.98, 1.02);
            // Off the skin: nothing.
            var away = new DecalDef { Image = PngName, Position = new double[] { 20, 0, 0 }, Normal = new double[] { 0, 1, 0 }, Up = new double[] { 0, 0, 1 } };
            Assert.Equal(0, Decals.Project(away, Decals.Skin(new MeshData[0], new[] { wing })).TriangleCount);
        }

        [Fact]
        public void ThePictureReadsTheRightWayFromOutsideOnBothSides()
        {
            var right = new DecalDef { Image = PngName, Position = new double[] { 1, 0, 0 }, Normal = new double[] { 1, 0, 0 }, Up = new double[] { 0, 1, 0 } };
            // Seen from the right, the picture's right points at the nose.
            Assert.True(Decals.Frame(right).right.Z > 0.99);
            var left = Decals.Mirror(right);
            Assert.Equal(-1, left.Position[0]);
            Assert.True(Decals.Frame(left).right.Z < -0.99, "seen from the left, its right points at the tail: text reads normally");
            Assert.False(left.FlipX);
            Assert.True(Decals.Mirror(right, readSame: false).FlipX);
        }

        [Fact]
        public void TheBuilderAndThePlaneFileCarryDecalsAndTheirPictures()
        {
            var spec = Templates.Fighter();
            spec.Decals.Add(new DecalSpec { Id = "d1", Name = "Number", Image = PngName, Position = new double[] { 1.2, 0.3, 2.0 }, Normal = new double[] { 1, 0, 0 }, WidthM = 0.8, HeightM = 0.5, Mirror = true });
            spec.Decals.Add(new DecalSpec { Id = "bad", Image = "not-a-picture.gif" });
            var g = DesignGenerator.Generate(spec);
            Assert.Equal(2, g.Design.Decals.Count);   // the number and its mirror; the bad one is left out
            Assert.Contains(g.Design.Decals, d => d.Position[0] < 0);
            var up = Vec3.FromArray(g.Design.Decals[0].Up);
            Assert.True(up.Y > 0.99, "rotation 0: top towards the sky");
            var path = Path.Combine(Path.GetTempPath(), "openplane-decal-test-" + Guid.NewGuid().ToString("N") + ".oplane");
            try
            {
                OplanePackage.Write(path, g.Design, g.Meshes, decalImages: new Dictionary<string, byte[]> { [PngName] = Png });
                var back = OplanePackage.Read(path, OplanePackage.ReadOptions.DesignOnly);
                Assert.Equal(2, back.Design.Decals.Count);
                Assert.Equal(Png, back.DecalImages[PngName]);
            }
            finally { File.Delete(path); }
            // Planes without decals write nothing new.
            var plain = OplanePackage.ToJson(DesignGenerator.Generate(Templates.Fighter()).Design);
            Assert.DoesNotContain("\"decals\"", plain);
        }

        [Fact]
        public void PictureKindsAndNames()
        {
            Assert.Equal("png", Decals.Kind(Png));
            Assert.Equal("jpg", Decals.Kind(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0, 0, 0, 0 }));
            Assert.Null(Decals.Kind(new byte[] { (byte)'G', (byte)'I', (byte)'F', (byte)'8', 0, 0, 0, 0 }));
            Assert.True(Decals.IsImageName(PngName));
            Assert.False(Decals.IsImageName("../x.png"));
            Assert.False(Decals.IsImageName(new string('a', 40) + ".webp"));
        }
    }
}
