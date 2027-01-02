using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Preview;
using Xunit;

namespace OpenPlane.Core.Tests
{
    /// <summary>JPEG pictures on a plane's little picture: read at an eighth of their size, whichever way they were written.</summary>
    public class JpegSmallTests
    {
        // 40 x 24 pixels: the left 16 red, right of them blue on top (8 rows) and nearly white below.
        private const string Baseline = "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAAMCAgMCAgMDAwMEAwMEBQgFBQQEBQoHBwYIDAoMDAsKCwsNDhIQDQ4RDgsLEBYQERMUFRUVDA8XGBYUGBIUFRT/2wBDAQMEBAUEBQkFBQkUDQsNFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBT/wAARCAAYACgDASIAAhEBAxEB/8QAFwABAQEBAAAAAAAAAAAAAAAAAAkGB//EABQQAQAAAAAAAAAAAAAAAAAAAAD/xAAYAQADAQEAAAAAAAAAAAAAAAAACAkGB//EABwRAQAABwEAAAAAAAAAAAAAAAAVF2NkoaLh4v/aAAwDAQACEQMRAD8A4IA5+eBjRdUM5MS038J7QOpjqFQuqCYlpv4EDqY6i4AWNQlaMBuCPgAD/9k=";
        private const string Progressive = "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAAMCAgMCAgMDAwMEAwMEBQgFBQQEBQoHBwYIDAoMDAsKCwsNDhIQDQ4RDgsLEBYQERMUFRUVDA8XGBYUGBIUFRT/2wBDAQMEBAUEBQkFBQkUDQsNFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBT/wgARCAAYACgDAREAAhEBAxEB/8QAFwABAQEBAAAAAAAAAAAAAAAAAAgFBv/EABgBAQADAQAAAAAAAAAAAAAAAAAFBwgG/9oADAMBAAIQAxAAAAHgefvAY2gMygbOf9NC0pyjwItg7wFpTlHgf//EABQQAQAAAAAAAAAAAAAAAAAAADD/2gAIAQEAAQUCf//EABQRAQAAAAAAAAAAAAAAAAAAADD/2gAIAQMBAT8Bf//EABQRAQAAAAAAAAAAAAAAAAAAADD/2gAIAQIBAT8Bf//EABQQAQAAAAAAAAAAAAAAAAAAADD/2gAIAQEABj8Cf//EABQQAQAAAAAAAAAAAAAAAAAAADD/2gAIAQEAAT8hf//aAAwDAQACAAMAAAAQktsgAkAH/8QAFBEBAAAAAAAAAAAAAAAAAAAAMP/aAAgBAwEBPxB//8QAFBEBAAAAAAAAAAAAAAAAAAAAMP/aAAgBAgEBPxB//8QAFBABAAAAAAAAAAAAAAAAAAAAMP/aAAgBAQABPxB//9k=";
        private const string Restarts = "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAAUDBAQEAwUEBAQFBQUGBwwIBwcHBw8LCwkMEQ8SEhEPERETFhwXExQaFRERGCEYGh0dHx8fExciJCIeJBweHx7/2wBDAQUFBQcGBw4ICA4eFBEUHh4eHh4eHh4eHh4eHh4eHh4eHh4eHh4eHh4eHh4eHh4eHh4eHh4eHh4eHh4eHh4eHh7/wAARCAAYACgDASIAAhEBAxEB/8QAGAABAAMBAAAAAAAAAAAAAAAAAAcICQX/xAAUEAEAAAAAAAAAAAAAAAAAAAAA/8QAGQEAAgMBAAAAAAAAAAAAAAAAAAgDBgcF/8QAHBEBAAAHAQAAAAAAAAAAAAAAABUWYmOhouHi/90ABAAC/9oADAMBAAIRAxEAPwCNQFZMM4I0aGuztY28lghNeOv/0IXGjQu87WNvLjQmvHVAwGRGff/RtkAiAAA//9k=";
        private const string Grey = "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAAMCAgMCAgMDAwMEAwMEBQgFBQQEBQoHBwYIDAoMDAsKCwsNDhIQDQ4RDgsLEBYQERMUFRUVDA8XGBYUGBIUFRT/wAALCAAYACgBAREA/8QAFwABAQEBAAAAAAAAAAAAAAAAAAkGB//EABQQAQAAAAAAAAAAAAAAAAAAAAD/2gAIAQEAAD8A4IMaDZC0YIuC0YP/2Q==";

        /// <summary>A plane that is one box with the picture on all its faces.</summary>
        private static byte[] Card(string? jpeg)
        {
            var spec = Templates.Fighter();
            spec.Fuselages.Clear(); spec.Wings.Clear(); spec.Engines.Clear(); spec.Shapes.Clear(); spec.Decals.Clear(); spec.Cockpit = null; spec.Openings.Clear();
            var images = new Dictionary<string, byte[]>();
            var def = new MaterialDef { Id = "own", Name = "Own", Color = new double[] { 1, 1, 1, 1 }, Smoothness = 0.2 };
            if (jpeg != null) { var bytes = Convert.FromBase64String(jpeg); def.Picture = BuilderJson.Sha1(bytes) + ".jpg"; images[def.Picture] = bytes; }
            spec.Materials.Add(def);
            var uv = new double[] { 0, 0, 1, 0, 1, 1, 0, 1 };
            spec.Shapes.Add(new ShapeSpec
            {
                Id = "box", Name = "Box", MaterialId = "own", Scale = new double[] { 3, 3, 3 },
                Vertices = new List<double[]> { new[] { -.5, -.5, -.5 }, new[] { .5, -.5, -.5 }, new[] { .5, .5, -.5 }, new[] { -.5, .5, -.5 }, new[] { -.5, -.5, .5 }, new[] { .5, -.5, .5 }, new[] { .5, .5, .5 }, new[] { -.5, .5, .5 } },
                Faces = new List<int[]> { new[] { 0, 3, 2, 1 }, new[] { 4, 5, 6, 7 }, new[] { 0, 1, 5, 4 }, new[] { 2, 3, 7, 6 }, new[] { 1, 2, 6, 5 }, new[] { 0, 4, 7, 3 } },
                FaceUvs = Enumerable.Range(0, 6).Select(_ => (double[]?)uv).ToList(),
            });
            var plane = DesignGenerator.Generate(spec);
            return Png.Decode(PlanePicture.RenderPng(plane.Design, plane.Meshes, images, 200), 4096, out _, out _);
        }

        /// <summary>How much of what is drawn is reddish, bluish and neither.</summary>
        private static (double red, double blue, double grey) Shares(byte[] px)
        {
            int red = 0, blue = 0, grey = 0;
            for (int i = 0; i < px.Length; i += 4)
            {
                if (px[i + 3] < 200) continue;
                if (px[i] > px[i + 2] * 1.5) red++; else if (px[i + 2] > px[i] * 1.5) blue++; else grey++;
            }
            double all = red + blue + grey;
            return (red / all, blue / all, grey / all);
        }

        [Theory]
        [InlineData(Baseline)]
        [InlineData(Progressive)]
        [InlineData(Restarts)]
        public void ThePictureIsOnThePlane(string jpeg)
        {
            var (red, blue, grey) = Shares(Card(jpeg));
            Assert.InRange(red, 0.34, 0.46);     // 16 of 40 columns
            Assert.InRange(blue, 0.14, 0.26);    // a third of the other 24
            Assert.InRange(grey, 0.32, 0.48);
        }

        [Fact]
        public void GreyAndDamagedOnesAreFine()
        {
            Assert.InRange(Shares(Card(Grey)).grey, 0.98, 1);
            Assert.InRange(Shares(Card(null)).grey, 0.98, 1);
            var whole = Convert.FromBase64String(Progressive);
            foreach (int n in new[] { 3, 20, 200, whole.Length / 2, whole.Length - 9 }) Card(Convert.ToBase64String(whole.Take(n).ToArray()));
            var random = new Random(5);
            for (int k = 0; k < 40; k++) { var b = (byte[])whole.Clone(); for (int i = 0; i < 6; i++) b[random.Next(2, b.Length)] = (byte)random.Next(256); Card(Convert.ToBase64String(b)); }
        }
    }
}
