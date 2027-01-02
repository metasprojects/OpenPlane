namespace OpenPlane.Core.Skin
{
    /// <summary>What the blue of a paint's relief picture (<see cref="Design.AircraftDesign.PaintRelief"/>) makes of the paint's own shine.</summary>
    public static class PaintShine
    {
        public const double BareMetal = 0.92, BareSmooth = 0.66, Dullest = 0.75;

        /// <summary>How metallic and how smooth the skin is where the picture's blue is <paramref name="blue"/>: 128 as the paint is, 255 bare metal, 0 dull.</summary>
        public static (double metal, double smooth) At(int blue, double metallic, double smoothness)
        {
            double bare = blue > 128 ? (blue - 128) / 127.0 : 0, dull = blue < 128 ? (128 - blue) / 128.0 : 0;
            return (metallic + (BareMetal - metallic) * bare, (smoothness + (BareSmooth - smoothness) * bare) * (1 - Dullest * dull));
        }
    }
}
