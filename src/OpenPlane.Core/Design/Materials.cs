using System;
using System.Collections.Generic;
using System.Linq;

using OpenPlane.Core.Skin;

namespace OpenPlane.Core.Design
{
    /// <summary>
    /// A material in the plane's palette (<see cref="AircraftDesign.Materials"/>). Meshes, wing panels and control surfaces
    /// point at palette entries by index.
    /// </summary>
    public sealed class MaterialDef
    {
        public const string Paint = "paint";
        public const string Glass = "glass";
        public const string Light = "light";

        /// <summary>A stable id for the builder (palette entries are referenced by id there, by index in aircraft.json).</summary>
        public string? Id { get; set; }
        public string Name { get; set; } = "Paint";
        /// <summary>"paint" (solid), "glass" (see-through, its alpha is how clear it is) or "light" (glows in its colour).</summary>
        public string Kind { get; set; } = Paint;
        /// <summary>[r, g, b, a] in 0..1.</summary>
        public double[] Color { get; set; } = new double[] { 0.6, 0.62, 0.64, 1 };
        public double Metallic { get; set; }
        public double Smoothness { get; set; } = 0.3;
        /// <summary>The original surface finish when it had a texture OpenPlane approximates (Flyout's "CarbonFiber", "Fabric").</summary>
        public string? Finish { get; set; }
        /// <summary>Its own skin detail (see <see cref="PaintDef.Skin"/>); null for the plane's.</summary>
        public string? Skin { get; set; }
        /// <summary>A picture laid on the parts by their own places on it (<see cref="MeshData.PictureUvs"/>), times <see cref="Color"/>. Its name, like a decal's.</summary>
        public string? Picture { get; set; }
        /// <summary>A picture of the surface's bumps (OpenGL kind: green is up).</summary>
        public string? NormalPicture { get; set; }
        /// <summary>A picture of how metallic (its blue) and how rough (its green) the surface is, times <see cref="Metallic"/> and 1 - <see cref="Smoothness"/>, as in glTF.</summary>
        public string? MetalPicture { get; set; }
        /// <summary>A picture of the light it gives off by itself.</summary>
        public string? GlowPicture { get; set; }

        /// <summary>The most pictures a plane's materials can have between them.</summary>
        public const int MaxPictures = 64;
        /// <summary>The most pixels a side the game gets; bigger pictures are made smaller when they come in.</summary>
        public const int MaxPictureSide = 2048;

        /// <summary>On a part without places of its own on them, the pictures repeat every so many metres (as the skin detail does).</summary>
        public const double PictureM = 2;

        /// <summary>The names of its pictures.</summary>
        public IEnumerable<string> Pictures() => new[] { Picture, NormalPicture, MetalPicture, GlowPicture }.Where(p => p != null).Select(p => p!);

        public MaterialDef Clone() => new MaterialDef
        {
            Id = Id, Name = Name, Kind = Kind, Color = (double[])Color.Clone(), Metallic = Metallic, Smoothness = Smoothness, Finish = Finish, Skin = Skin,
            Picture = Picture, NormalPicture = NormalPicture, MetalPicture = MetalPicture, GlowPicture = GlowPicture,
        };

        /// <summary>The default see-through canopy glass.</summary>
        public static MaterialDef DefaultGlass() => new MaterialDef { Id = "glass", Name = "Glass", Kind = Glass, Color = new double[] { 0.55, 0.65, 0.72, 0.25 }, Metallic = 0.2, Smoothness = 0.95 };
    }

    /// <summary>
    /// A cockpit instrument OpenPlane builds and animates in the game: a dial gauge, an artificial horizon, a compass,
    /// a screen, a head-up display frame, a mirror or a lever. Flyout's own instrument models are never copied; OpenPlane
    /// draws its own at the same place and size.
    /// </summary>
    public sealed class InstrumentDef
    {
        public static readonly string[] Kinds = { "gauge", "attitude", "compass", "screen", "hud", "mirror", "lever", "warning" };
        /// <summary>What a gauge shows: airspeed, altitude, radar-altitude, vertical-speed, rpm, throttle, fuel, g, aoa, heading, clock.</summary>
        public static readonly string[] Readings = { "airspeed", "altitude", "radar-altitude", "vertical-speed", "rpm", "throttle", "fuel", "g", "aoa", "heading", "clock" };
        /// <summary>A screen page the player lays out (<see cref="Readouts"/>).</summary>
        public const string OwnPage = "own";
        /// <summary>What a screen shows: a flight page (attitude, speed, altitude, heading, g), an engine page or a navigation page.</summary>
        public static readonly string[] ScreenPages = { "flight", "engine", "nav", "tactical", "camera", "fuel", "weapons", "threat", OwnPage };
        /// <summary>What lights a warning light: a missile coming (the game's own missile warning), low fuel, a stall, the
        /// landing gear down (green), damage, or any of them (master caution).</summary>
        public static readonly string[] WarningReads = { "missile", "fuel-low", "stall", "gear", "damage", "master" };
        /// <summary>Levers that are switches the pilot works: engines, radar, navigation lights, flight assist, linked guns.</summary>
        public static readonly string[] Switches = { "engine", "radar", "lights", "assist", "guns" };
        /// <summary>What moves a lever: the throttle, the landing gear, the stick (pitch and roll) or what it switches (<see cref="Switches"/>).</summary>
        public static readonly string[] LeverMotions = { "throttle", "gear", "stick", "engine", "radar", "lights", "assist", "guns" };

        /// <summary>True when <paramref name="reads"/> means something for an instrument of this kind.</summary>
        public static bool ReadsFits(string? kind, string? reads)
            => reads != null && (kind == "screen" ? System.Array.IndexOf(ScreenPages, reads) >= 0
                               : kind == "lever" ? System.Array.IndexOf(LeverMotions, reads) >= 0
                               : kind == "warning" ? System.Array.IndexOf(WarningReads, reads) >= 0
                               : System.Array.IndexOf(Readings, reads) >= 0);

        public string? Id { get; set; }
        public string Name { get; set; } = "Gauge";
        public string Kind { get; set; } = "gauge";
        /// <summary>For gauges: what the needle shows (see <see cref="Readings"/>); for screens, the page they show
        /// (<see cref="ScreenPages"/>); for levers, what moves them (<see cref="LeverMotions"/>).</summary>
        public string? Reads { get; set; }
        /// <summary>The face's centre (aircraft space); the face looks along the rotation's forward axis.</summary>
        public double[] Position { get; set; } = new double[3];
        public double[] Rotation { get; set; } = new double[] { 0, 0, 0, 1 };
        /// <summary>Face diameter (gauges) or width (screens, mirrors), metres.</summary>
        public double Size { get; set; } = 0.08;
        /// <summary>A screen's height for each metre of its width (1 is square); null: three quarters.</summary>
        public double? Aspect { get; set; }
        public bool ShouldSerializeAspect() => Aspect.HasValue && Kind == "screen";
        public const double UsualAspect = 0.75, LeastAspect = 0.2, MostAspect = 2;
        /// <summary>A screen's height, metres.</summary>
        public double ScreenHeight() => Size * (Aspect is double a && !double.IsNaN(a) ? System.Math.Max(LeastAspect, System.Math.Min(MostAspect, a)) : UsualAspect);
        /// <summary>Dial: the value at <see cref="MinDeg"/> and at <see cref="MaxDeg"/> (needle angles clockwise from 12 o'clock).</summary>
        public double Min { get; set; }
        public double Max { get; set; } = 1;
        public double MinDeg { get; set; } = 30;
        public double MaxDeg { get; set; } = 330;
        public int? SourcePartId { get; set; }
        /// <summary>Builder only: also place a copy on the other side (x mirrored).</summary>
        public bool Mirror { get; set; }
        /// <summary>A screen's pages, cycled in the game with the screen-page key (the first is shown at the start); null or one
        /// page: just <see cref="Reads"/>.</summary>
        public List<string>? Pages { get; set; }
        public bool ShouldSerializePages() => Pages != null && Pages.Count > 1;
        /// <summary>What a screen's own page, or a head-up display's glass, shows and where.</summary>
        public List<ReadoutDef>? Readouts { get; set; }
        public bool ShouldSerializeReadouts() => Readouts != null && Readouts.Count > 0;

        /// <summary>The pages a screen shows: its <see cref="Pages"/> (known ones, without repeats), else its one page.</summary>
        public List<string> AllPages()
        {
            var list = (Pages ?? new List<string>()).Where(p => System.Array.IndexOf(ScreenPages, p) >= 0).Distinct().ToList();
            if (list.Count == 0 && Reads != null && System.Array.IndexOf(ScreenPages, Reads) >= 0) list.Add(Reads);
            return list;
        }
    }

    /// <summary>A light on the plane: navigation (steady), strobe or beacon (blinking), landing (bright, forward) or a strip.</summary>
    public sealed class LightDef
    {
        public static readonly string[] Kinds = { "nav", "strobe", "beacon", "landing", "strip" };

        public string? Id { get; set; }
        public string Name { get; set; } = "Light";
        public string Kind { get; set; } = "nav";
        public double[] Position { get; set; } = new double[3];
        public double[] Rotation { get; set; } = new double[] { 0, 0, 0, 1 };
        /// <summary>[r, g, b, a] in 0..1. Navigation lights: red on the left, green on the right, white at the tail.</summary>
        public double[] Color { get; set; } = new double[] { 1, 1, 1, 1 };
        /// <summary>Size of the lamp (m); a strip's length.</summary>
        public double Size { get; set; } = 0.12;
        public int? SourcePartId { get; set; }
        /// <summary>Builder only: also place a copy on the other side (x mirrored; red and green swap).</summary>
        public bool Mirror { get; set; }
    }

    /// <summary>How a design's meshes, wings and surfaces resolve to palette materials.</summary>
    public static class DesignMaterials
    {
        public const string DefaultSkin = "panels";
        public const int DefaultWear = 1;
        /// <summary>Pieces smaller than this from corner to corner (wheels, probes, aerials) are drawn without skin detail.</summary>
        public const double PlainBelowM = 0.9;

        /// <summary>The skin detail a material is drawn with: its own, else the plane's (a material with a finish of its own,
        /// such as fabric, stays plain). Glass and lights have none.</summary>
        public static string SkinOf(AircraftDesign d, MaterialDef m)
        {
            if (m.Kind != MaterialDef.Paint) return SkinTexture.Smooth;
            if (m.Pictures().Any()) return SkinTexture.Smooth;   // (its pictures are its detail)
            if (SkinTexture.IsStyle(m.Skin)) return m.Skin!;
            if (m.Finish != null) return SkinTexture.Smooth;
            return SkinTexture.IsStyle(d.Paint?.Skin) ? d.Paint!.Skin! : DefaultSkin;
        }

        public static int WearOf(AircraftDesign d) => System.Math.Max(0, System.Math.Min(SkinTexture.MaxWear, d.Paint?.Wear ?? DefaultWear));

        /// <summary>
        /// The material a triangle uses: its slot through the mesh's <see cref="MeshData.Materials"/> into the palette. Older
        /// files have no table: slot 0 is the plane's paint, any other slot is glass.
        /// </summary>
        public static MaterialDef ForSlot(AircraftDesign d, MeshData m, int slot)
        {
            if (m.Materials != null && slot >= 0 && slot < m.Materials.Length) return At(d, m.Materials[slot]);
            return slot == 0 ? PaintOf(d) : GlassOf(d);
        }

        /// <summary>The palette entry at <paramref name="index"/>, or the plane's paint when it isn't one.</summary>
        public static MaterialDef At(AircraftDesign d, int? index)
            => index.HasValue && index.Value >= 0 && d.Materials != null && index.Value < d.Materials.Count && d.Materials[index.Value] != null
                ? d.Materials[index.Value] : PaintOf(d);

        /// <summary>
        /// Whether the plane wears the stock plane's livery in the game: when it asks for it, or when nobody ever painted it (no materials, and the base colour
        /// every new design starts with). A plane with one colour and nothing else came out in the stock plane's grey until 1.0.0.
        /// </summary>
        public static bool WearsStockLivery(AircraftDesign d)
        {
            if (d.Paint?.StockLivery == true) return true;
            if (d.Materials != null && d.Materials.Count > 0) return false;
            var now = d.Paint?.BaseColor; var fresh = new PaintDef().BaseColor;
            if (now == null || now.Length < 3) return true;
            for (int i = 0; i < 3; i++) if (System.Math.Abs(now[i] - fresh[i]) > 0.005) return false;
            return true;
        }

        /// <summary>The plane's base paint (<see cref="PaintDef"/>) as a material.</summary>
        public static MaterialDef PaintOf(AircraftDesign d)
        {
            var p = d.Paint ?? new PaintDef();
            return new MaterialDef { Id = "paint", Name = "Paint", Color = p.BaseColor ?? new double[] { 0.6, 0.62, 0.64, 1 }, Metallic = p.Metallic, Smoothness = p.Smoothness };
        }

        /// <summary>The palette's first glass, or the default glass.</summary>
        public static MaterialDef GlassOf(AircraftDesign d)
            => d.Materials?.FirstOrDefault(m => m != null && m.Kind == MaterialDef.Glass) ?? MaterialDef.DefaultGlass();

        /// <summary>The index of a material equal to <paramref name="m"/> in the palette, adding it when there is none.</summary>
        public static int IndexOf(List<MaterialDef> palette, MaterialDef m)
        {
            for (int i = 0; i < palette.Count; i++)
            {
                var p = palette[i];
                if (p.Kind == m.Kind && p.Finish == m.Finish && p.Skin == m.Skin && SamePictures(p, m) && Near(p.Metallic, m.Metallic) && Near(p.Smoothness, m.Smoothness)
                    && p.Color.Length == m.Color.Length && p.Color.Zip(m.Color, (a, b) => Near(a, b)).All(x => x))
                    return i;
            }
            palette.Add(m);
            return palette.Count - 1;
        }

        public static bool SamePictures(MaterialDef a, MaterialDef b)
            => a.Picture == b.Picture && a.NormalPicture == b.NormalPicture && a.MetalPicture == b.MetalPicture && a.GlowPicture == b.GlowPicture;

        private static bool Near(double a, double b) => System.Math.Abs(a - b) < 0.004;
    }
}
