using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Flyout;
using OpenPlane.Core.Math;
using OpenPlane.Core.Physics;
using OpenPlane.Core.Preview;
using Xunit;

namespace OpenPlane.Core.Tests
{
    public class FlyoutPaintTests
    {
        private static byte[] Picture(int w, int h, System.Func<int, int, byte[]> colour)
        {
            var px = new byte[w * h * 4];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) colour(x, y).CopyTo(px, (y * w + x) * 4);
            return px;
        }

        [Fact]
        public void PicturesReadBackAsWritten()
        {
            var px = Picture(37, 21, (x, y) => new[] { (byte)(x * 6), (byte)(y * 11), (byte)(x * y), (byte)(255 - x) });
            var back = Png.Decode(Png.Encode(37, 21, px), 64, out int w, out int h);
            Assert.Equal((37, 21), (w, h));
            Assert.Equal(px, back);
            Assert.Null(Png.Decode(Png.Encode(37, 21, px), 36, out _, out _));                  // bigger than asked for
            Assert.Null(Png.Decode(Encoding.ASCII.GetBytes(new string('x', 80)), 64, out _, out _));
            var cut = Png.Encode(64, 64, new byte[64 * 64 * 4], CompressionLevel.NoCompression);
            // Its data chunk says it is shorter than the picture needs.
            Assert.ThrowsAny<InvalidDataException>(() => Png.Decode(Shorten(cut), 64, out _, out _));
        }

        /// <summary>A PNG with most of its pixel data gone, but a well-formed file.</summary>
        private static byte[] Shorten(byte[] png)
        {
            int at = 8 + 12 + 13, len = 200;      // after IHDR
            var b = new List<byte>(png.Take(at)) { 0, 0, 0, (byte)len };
            b.AddRange(png.Skip(at + 4).Take(4 + len)); b.AddRange(new byte[4]);
            b.AddRange(png.Skip(png.Length - 12));
            return b.ToArray();
        }

        /// <summary>A round body 4 m long with unevenly spaced rings, painted red on its right side between the second and third ring.</summary>
        private static string Craft(bool mirror, string picture = "body.png")
        {
            var zs = new[] { -2.0, -1.8, 0.0, 2.0 };
            var t = new StringBuilder("Body\nVersion=0.2504\nPart\n{\n resource_path=Parts/EditableFuselage16\n title=Body\n id=1\n parent_id=-1\n *EditableFuselage\n {\n  segments=4\n  slices=9\n  thickness=0.01\n  vert\n  {\n");
            foreach (var z in zs)
                for (int s = 0; s < 9; s++) { double a = 2 * System.Math.PI * s / 8; t.Append(FormattableString($"   v={System.Math.Sin(a) * 0.5:0.######},{System.Math.Cos(a) * 0.5:0.######},{z:0.###}\n")); }
            t.Append("  }\n");
            foreach (var z in zs) t.Append(FormattableString($"  segment\n  {{\n   offset=0,0,{z:0.###}\n   xmirror={mirror}\n   submesh=0,0,0,0,0,0,0,0\n  }}\n"));
            t.Append(" }\n *Paintable\n {\n  enabled=True\n  path=" + picture + "\n }\n}\n");
            return t.ToString();
        }
        private static string FormattableString(System.FormattableString f) => f.ToString(System.Globalization.CultureInfo.InvariantCulture);

        [Fact]
        public void PaintLandsWhereItWasPainted()
        {
            var folder = Path.Combine(Path.GetTempPath(), "op-paint-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(folder, "Textures"));
            try
            {
                // Across: by the length of the body, so the gap from -1.8 to 0 m of its 4 m runs from 5 % to 50 %. Up: once round, from the top over the
                // right side to the bottom (the lower half of the picture) and back up the left.
                var px = Picture(100, 64, (x, y) => x >= 5 && x < 50 && y >= 32 ? new byte[] { 200, 10, 10, 255 } : new byte[4]);
                File.WriteAllBytes(Path.Combine(folder, "Textures", "body.png"), Png.Encode(100, 64, px));
                var r = FlyoutConverter.Convert(FlyoutCraft.FromText(folder, Craft(true), null));
                Assert.NotNull(r.Design.PaintSheet);
                var sheet = Png.Decode(r.Images[r.Design.PaintSheet!], 4096, out int w, out int h)!;
                var m = r.Meshes[r.Design.Fuselages.Single().MeshIndex];
                double painted = 0;
                for (int i = 0; i < m.Triangles.Length; i += 3)
                {
                    var c = m.Triangles.Skip(i).Take(3).ToArray();
                    if (c.Any(k => m.Uvs![k * 2] < 0)) continue;
                    double x = c.Average(k => m.Vertices[k * 3]), z = c.Average(k => m.Vertices[k * 3 + 2]), u = c.Average(k => m.Uvs![k * 2]), v = c.Average(k => m.Uvs![k * 2 + 1]);
                    int at = ((int)((1 - v) * h) * w + (int)(u * w)) * 4;
                    if (sheet[at + 3] < 128) continue;
                    Assert.True(x > 0 && z > -1.8 && z < 0, $"paint at x {x:0.00}, z {z:0.00}");
                    Assert.InRange(sheet[at], 195, 205);
                    painted++;
                }
                Assert.Equal(8, painted);       // the right side's four strips between those two rings

                // It stays on through the file, the builder and a twin on the other side.
                var file = Path.Combine(folder, "p.oplane");
                OplanePackage.Write(file, r.Design, r.Meshes, r.Report, null, r.Images);
                var back = OplanePackage.Read(file);
                Assert.Equal(r.Images[r.Design.PaintSheet!], back.DecalImages[back.Design.PaintSheet!]);
                var spec = SpecFromDesign.Create(back.Design, back.Meshes);
                spec.Fuselages[0].Position = new[] { 1.5, 0, 0 }; spec.Fuselages[0].Mirror = true;
                var g = DesignGenerator.Generate(spec, back.Meshes);
                Assert.Equal(r.Design.PaintSheet, g.Design.PaintSheet);
                Assert.Equal(2, g.Meshes.Count(x => x.Uvs != null));
                spec.Fuselages.Clear();
                Assert.Null(DesignGenerator.Generate(spec, back.Meshes).Design.PaintSheet);

                // Only plain names inside the craft's own folder are read, and a missing or broken picture is no problem.
                foreach (var bad in new[] { "../Textures/body.png", "C:\\body.png", "nothere.png" })
                    Assert.Null(FlyoutConverter.Convert(FlyoutCraft.FromText(folder, Craft(true, bad), null)).Design.PaintSheet);
                File.WriteAllText(Path.Combine(folder, "Textures", "body.png"), "not a picture");
                Assert.Null(FlyoutConverter.Convert(FlyoutCraft.FromText(folder, Craft(true), null)).Design.PaintSheet);
            }
            finally { Directory.Delete(folder, true); }
        }

        /// <summary>A round badge on a body with rings and points at uneven distances comes out round, where it was put.</summary>
        [Fact]
        public void BadgesStayRound()
        {
            var folder = Path.Combine(Path.GetTempPath(), "op-paint-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(folder, "Textures"));
            try
            {
                // 4 m long, 0.5 m across: a badge 0.6 m wide on the right side, 1 m behind the nose (rings run from the tail).
                double round = 2 * System.Math.PI * 0.5;
                var px = Picture(400, 400, (x, y) =>
                {
                    double along = (x + 0.5) / 400 * 4 - 3, up = ((399.5 - y) / 400 - 0.25) * round;
                    return along * along + up * up < 0.09 ? new byte[] { 200, 10, 10, 255 } : new byte[4];
                });
                File.WriteAllBytes(Path.Combine(folder, "Textures", "body.png"), Png.Encode(400, 400, px));
                var turns = new[] { 0, 2, 5, 40, 60, 80, 100, 110, 150, 200, 210, 250, 290, 330, 360 };
                var t = new StringBuilder("Body\nVersion=0.2504\nPart\n{\n resource_path=Parts/EditableFuselage16\n id=1\n parent_id=-1\n *EditableFuselage\n {\n  segments=6\n  slices=15\n  thickness=0.01\n  vert\n  {\n");
                var zs = new[] { -2.0, -1.9, -1.9, 0.9, 1.1, 2.0 };
                foreach (var z in zs) foreach (var d in turns) { double a = d * System.Math.PI / 180; t.Append(FormattableString($"   v={System.Math.Sin(a) * 0.5:0.######},{System.Math.Cos(a) * 0.5:0.######},{z:0.###}\n")); }
                t.Append("  }\n");
                foreach (var z in zs) t.Append(FormattableString($"  segment\n  {{\n   offset=0,0,{z:0.###}\n   submesh=0,0,0,0,0,0,0,0,0,0,0,0,0,0\n  }}\n"));
                t.Append(" }\n *Paintable\n {\n  enabled=True\n  path=body.png\n }\n}\n");
                var made = FlyoutConverter.Convert(FlyoutCraft.FromText(folder, t.ToString(), null));
                var m = made.Meshes[0]; var sheet = Png.Decode(made.Images[made.Design.PaintSheet!], 4096, out int w, out int h)!;
                double z0 = 9, z1 = -9, y0 = 9, y1 = -9;
                for (int i = 0; i < m.Triangles.Length; i += 3)
                    for (int a = 0; a <= 60; a++)
                        for (int b = 0; a + b <= 60; b++)
                        {
                            double[] k = { 1 - (a + b) / 60.0, a / 60.0, b / 60.0 };
                            double On(int c) => Enumerable.Range(0, 3).Sum(q => k[q] * m.Uvs![m.Triangles[i + q] * 2 + c]);
                            double At(int c) => Enumerable.Range(0, 3).Sum(q => k[q] * m.Vertices[m.Triangles[i + q] * 3 + c]);
                            if (Enumerable.Range(0, 3).Any(q => m.Uvs![m.Triangles[i + q] * 2] < 0)) continue;
                            int px0 = System.Math.Min(w - 1, (int)(On(0) * w)), py = System.Math.Min(h - 1, (int)((1 - On(1)) * h));
                            if (sheet[(py * w + px0) * 4 + 3] < 128) continue;
                            Assert.True(At(0) > 0.3, $"the badge at x {At(0):0.00}");
                            z0 = System.Math.Min(z0, At(2)); z1 = System.Math.Max(z1, At(2)); y0 = System.Math.Min(y0, At(1)); y1 = System.Math.Max(y1, At(1));
                        }
                Assert.InRange(z0, 0.67, 0.74); Assert.InRange(z1, 1.26, 1.33);
                // 0.6 m round a body 1 m across is 0.56 m high (its flat facets take a little off).
                Assert.InRange(y1 - y0, 0.5, 0.6); Assert.InRange(y1 + y0, -0.08, 0.08);
            }
            finally { Directory.Delete(folder, true); }
        }

        /// <summary>A swept left wing with a flap and a leading edge, all with pictures of their own, and its mirrored twin.</summary>
        private static string Wings(string twinPicture)
        {
            string One(int id, bool mirrored, string wing) =>
                $"Part\n{{\n resource_path=Parts/ProcWing2\n id={id}\n parent_id=-1\n mirrored={mirrored}\n *ProcWing2\n {{\n  root=0,0,0\n  tip=-4,0,-1\n  root_l=0,0,1\n  root_t=0,0,-1\n  tip_l=0,0,0.5\n  tip_t=0,0,-0.5\n }}\n *Paintable\n {{\n  enabled=True\n  path={wing}\n }}\n}}\n"
                + $"Part\n{{\n resource_path=Parts/ControlSurf\n id={id + 1}\n parent_id={id}\n mirrored={mirrored}\n *WingEdge\n {{\n  root_l=0,0,-1\n  root_t=0,0,-1.5\n  tip_l=-4,0,-1.5\n  tip_t=-4,0,-2\n }}\n *Paintable\n {{\n  enabled=True\n  path=flap.png\n }}\n}}\n"
                + $"Part\n{{\n resource_path=Parts/LeadingEdge\n id={id + 2}\n parent_id={id}\n mirrored={mirrored}\n *WingEdge\n {{\n  root_l=0,0,1.3\n  root_t=0,0,1\n  tip_l=-4,0,-0.3\n  tip_t=-4,0,-0.5\n }}\n *Paintable\n {{\n  enabled=True\n  path=nose.png\n }}\n}}\n";
            return "Wings\nVersion=0.2504\n" + One(1, false, "wing.png") + One(11, true, twinPicture);
        }

        [Fact]
        public void WingPaintLandsWhereItWasPainted()
        {
            var folder = Path.Combine(Path.GetTempPath(), "op-paint-" + System.Guid.NewGuid().ToString("N"));
            var tex = Directory.CreateDirectory(Path.Combine(folder, "Textures")).FullName;
            byte[] red = { 200, 10, 10, 255 }, green = { 10, 200, 10, 255 }, blue = { 10, 10, 200, 255 }, none = new byte[4];
            try
            {
                // Upper side (bottom left quarter): the front half of the root half, which is its bottom left part, red.
                // Underside (bottom right quarter): the back half of the tip half, its bottom right part, green.
                byte[] Wing(int x, int y) => x < 122 && y >= 390 ? red : x >= 390 && y >= 390 ? green : none;
                File.WriteAllBytes(Path.Combine(tex, "wing.png"), Png.Encode(512, 512, Picture(512, 512, Wing)));
                File.WriteAllBytes(Path.Combine(tex, "same.png"), Png.Encode(512, 512, Picture(512, 512, Wing)));
                File.WriteAllBytes(Path.Combine(tex, "other.png"), Png.Encode(512, 512, Picture(512, 512, (x, y) => y >= 390 ? Wing(x, y) : x < 200 && y > 300 ? blue : none)));
                // The flap: blue beside the wing on top (just above the middle). The leading edge: blue beside the wing on top (at the top).
                File.WriteAllBytes(Path.Combine(tex, "flap.png"), Png.Encode(512, 512, Picture(512, 512, (x, y) => x >= 135 && x < 377 && y >= 127 && y < 253 ? blue : none)));
                File.WriteAllBytes(Path.Combine(tex, "nose.png"), Png.Encode(512, 512, Picture(512, 512, (x, y) => x < 268 && y >= 18 && y < 143 ? blue : none)));

                var r = FlyoutConverter.Convert(FlyoutCraft.FromText(folder, Wings("same.png"), null));
                var sheet = Png.Decode(r.Images[r.Design.PaintSheet!], 4096, out int w, out int h)!;
                byte[]? At(PaintPatch p, double t, double f, bool top)
                {
                    if (!(p.At(t, f, top) is (double u, double v))) return null;
                    int at = ((int)((1 - v) * h) * w + (int)(u * w)) * 4;
                    return sheet[at + 3] < 128 ? null : sheet.Skip(at).Take(4).ToArray();
                }
                Assert.Equal(2, r.Design.Wings.Count);
                foreach (var wing in r.Design.Wings)
                {
                    // Root to tip and front to back on the plane, whichever side it is on.
                    Assert.True(wing.RootLeading[2] > wing.RootTrailing[2] && System.Math.Abs(wing.TipLeading[0]) > 3);
                    foreach (double t in new[] { 0.1, 0.4, 0.6, 0.9 })
                        foreach (double f in new[] { 0.1, 0.4, 0.6, 0.9 })
                        {
                            Assert.Equal(t < 0.5 && f < 0.5 ? red : null, At(wing.Paint!, t, f, true));
                            Assert.Equal(t > 0.5 && f > 0.5 ? green : null, At(wing.Paint!, t, f, false));
                        }
                    Assert.Equal(2, wing.Surfaces.Count);
                    foreach (var s in wing.Surfaces)
                    {
                        double near = s.Edge == "leading" ? 0.9 : 0.1;       // beside the wing
                        Assert.Equal(blue, At(s.Paint!, 0.5, near, true));
                        Assert.Null(At(s.Paint!, 0.5, 1 - near, true));
                        Assert.Null(s.Paint!.Under);
                    }
                }

                // The same picture on both sides is one mirrored wing in the builder; a different one keeps two.
                Assert.True(SpecFromDesign.Create(r.Design, r.Meshes).Wings.Single().Mirror);
                var two = FlyoutConverter.Convert(FlyoutCraft.FromText(folder, Wings("other.png"), null));
                var spec = SpecFromDesign.Create(two.Design, two.Meshes);
                Assert.Equal(2, spec.Wings.Count);
                var again = DesignGenerator.Generate(spec, two.Meshes).Design;
                Assert.Equal(two.Design.PaintSheet, again.PaintSheet);
                Assert.All(again.Wings, x => Assert.True(PaintPatch.Same(x.Paint, two.Design.Wings.Single(y => System.Math.Sign(y.TipLeading[0]) == System.Math.Sign(x.TipLeading[0])).Paint)));
            }
            finally { Directory.Delete(folder, true); }
        }

        /// <summary>Every corner of a wing piece's skin knows where on the piece it is, also on parts of a panel cut for an airframe of its own.</summary>
        [Fact]
        public void WingSkinKnowsItsPlaces()
        {
            var d = DesignGenerator.Generate(Templates.Fighter()).Design;
            var shapes = OpenPlane.Core.Skin.WingShape.Of(d);
            for (int i = 0; i < d.Wings.Count; i++)
            {
                var p = d.Wings[i]; var m = shapes[i].Panel();
                OpenPlane.Core.Math.Vec3 V(double[] a) => OpenPlane.Core.Math.Vec3.FromArray(a);
                Assert.Equal(m.Positions.Count, m.Places.Count);
                int seen = 0;
                for (int k = 0; k < m.Places.Count / 3; k++)
                {
                    if (m.Places[k * 3 + 2] == 0 || m.Places[k * 3 + 2] == OpenPlane.Core.Skin.SkinMesh.End) continue;
                    seen++;
                    double t = m.Places[k * 3], f = m.Places[k * 3 + 1];
                    var on = OpenPlane.Core.Math.Vec3.Lerp(OpenPlane.Core.Math.Vec3.Lerp(V(p.RootLeading), V(p.TipLeading), t), OpenPlane.Core.Math.Vec3.Lerp(V(p.RootTrailing), V(p.TipTrailing), t), f);
                    // Straight above or below its place on the flat panel.
                    var off = m.P(k) - on; var up = V(p.Up).Normalized;
                    Assert.True((off - up * OpenPlane.Core.Math.Vec3.Dot(off, up)).Length < 0.02);
                    Assert.True(OpenPlane.Core.Math.Vec3.Dot(off, up) * m.Places[k * 3 + 2] >= -1e-6);
                    var back = OpenPlane.Core.Skin.WingShape.PlaceIn(on, V(p.RootLeading), V(p.RootTrailing), V(p.TipLeading), V(p.TipTrailing));
                    Assert.Equal(t, back.t, 4); Assert.Equal(f, back.f, 4);
                }
                Assert.True(seen > 20);
            }
        }

        /// <summary>Flyout's mirror switch doesn't make a second body.</summary>
        [Fact]
        public void MirroredBodiesComeOnce()
        {
            var one = FlyoutConverter.Convert(FlyoutCraft.FromText("x", Craft(false), null));
            var two = FlyoutConverter.Convert(FlyoutCraft.FromText("x", Craft(true), null));
            Assert.Equal(one.Meshes[0].Triangles.Length, two.Meshes[0].Triangles.Length);
            Assert.Equal(one.Design.Fuselages[0].WettedArea, two.Design.Fuselages[0].WettedArea, 6);
            Assert.Equal(one.Design.Fuselages[0].FrontalArea, two.Design.Fuselages[0].FrontalArea, 6);
        }

        /// <summary>
        /// Every body shows the side Flyout shows: outwards for a hull, inwards for one its builder turned inside out (a cockpit
        /// tub, a weapon bay), both for a skin that folds back into itself, and to the back for a flat screen; mirrored twins too.
        /// </summary>
        [Theory]
        [InlineData("hull", false)] [InlineData("hull", true)] [InlineData("tub", false)] [InlineData("tub", true)]
        [InlineData("lined", false)] [InlineData("lined", true)] [InlineData("screen", false)] [InlineData("screen", true)]
        public void BodiesShowTheSideFlyoutShows(string kind, bool mirrored)
        {
            // Rings (radius, z) from the tail forward make a hull; from the nose back, a tub.
            var rings = kind == "hull" ? new[] { (0.5, -2.0), (0.5, 0.0), (0.4, 2.0) } : kind == "tub" ? new[] { (0.4, 2.0), (0.5, 0.0), (0.5, -2.0) }
                : kind == "lined" ? new[] { (0.5, -2.0), (0.5, 2.0), (0.49, 2.0), (0.49, -2.0) } : new[] { (0.0001, 0.0), (0.3, 0.0) };
            var t = new StringBuilder(FormattableString($"Body\nVersion=0.2504\nPart\n{{\n resource_path=Parts/EditableFuselage16\n id=1\n parent_id=-1\n mirrored={mirrored}\n *EditableFuselage\n {{\n  segments={rings.Length}\n  slices=9\n  thickness=0.01\n  vert\n  {{\n"));
            foreach (var (r, z) in rings)
                for (int s = 0; s < 9; s++) { double a = 2 * System.Math.PI * s / 8; t.Append(FormattableString($"   v={System.Math.Sin(a) * r:0.######},{System.Math.Cos(a) * r:0.######},{z:0.###}\n")); }
            t.Append("  }\n");
            foreach (var (_, z) in rings) t.Append(FormattableString($"  segment\n  {{\n   offset=0,0,{z:0.###}\n   submesh=0,0,0,0,0,0,0,0\n  }}\n"));
            t.Append(" }\n}\n");
            var m = FlyoutConverter.Convert(FlyoutCraft.FromText("x", t.ToString(), null)).Meshes[0];
            int seen = 0;
            for (int i = 0; i < m.Triangles.Length; i += 3)
            {
                Vec3 P(int k) => new Vec3(m.Vertices[m.Triangles[i + k] * 3], m.Vertices[m.Triangles[i + k] * 3 + 1], m.Vertices[m.Triangles[i + k] * 3 + 2]);
                var n = Vec3.Cross(P(1) - P(0), P(2) - P(0)); var mid = (P(0) + P(1) + P(2)) / 3;
                if (n.Length < 1e-4) continue;
                seen++;
                if (kind == "screen")
                {
                    Assert.True(n.Z < 0, $"the screen faces {n.Z}");
                    // Each slice runs from the later of its two middle points, as Flyout cuts it (the paint on it depends on that).
                    var on = m.Triangles.Skip(i).Take(3).ToArray();
                    Assert.Equal(on.Where(k => k >= 9).Max() - 9, on.Single(k => k < 9));
                    continue;
                }
                double outward = mid.X * n.X + mid.Y * n.Y;
                if (kind == "lined" && System.Math.Abs(outward) < 1e-3 * n.Length) continue;      // the lip between the two walls
                bool inner = kind == "tub" || kind == "lined" && i / 3 >= m.Triangles.Length / 3 * 2 / 3;
                Assert.True(inner ? outward < 0 : outward > 0, $"{kind}: face {i / 3} of {m.Triangles.Length / 3} at {mid}");
            }
            Assert.True(seen >= 8);
        }

        /// <summary>Paint is cut with the skin: none hangs over an open cockpit, and what is left keeps its place.</summary>
        [Fact]
        public void PaintIsCutWithTheSkin()
        {
            var spec = Templates.Fighter();
            var g = DesignGenerator.Generate(spec);
            g.Design.PaintSheet = new string('a', 40) + ".png";
            // Every corner's place on the sheet is its place on the plane.
            foreach (var m in g.Meshes.Where(m => m.Role == null))
                m.Uvs = Enumerable.Range(0, m.Vertices.Length / 3).SelectMany(i => new[] { m.Vertices[i * 3] / 20 + 0.5f, m.Vertices[i * 3 + 2] / 20 + 0.5f }).ToArray();
            var (cut, o) = OpenPlane.Core.Skin.CockpitOpening.Cut(g.Design, g.Meshes);
            Assert.NotNull(o);
            Assert.All(cut.Where(m => m.Uvs != null), m =>
            {
                Assert.Equal(m.Vertices.Length / 3 * 2, m.Uvs!.Length);
                for (int i = 0; i < m.Vertices.Length / 3; i++) { Assert.Equal(m.Vertices[i * 3] / 20 + 0.5f, m.Uvs[i * 2], 4); Assert.Equal(m.Vertices[i * 3 + 2] / 20 + 0.5f, m.Uvs[i * 2 + 1], 4); }
            });
        }
    }
}
