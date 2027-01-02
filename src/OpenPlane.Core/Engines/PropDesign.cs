using System;

namespace OpenPlane.Core.Engines
{
    using Math = System.Math;

    /// <summary>The numbers an engine with a propeller is made from: a piston engine, a turboprop or an electric motor. Power, fuel, size and weight follow: <see cref="PropEngine"/>.</summary>
    public sealed class PropDesign
    {
        public const string Piston = "piston", Turboprop = "turboprop", Electric = "electric";
        public const string Vee = "v", Line = "line", Radial = "radial", Flat = "flat";
        public const string NoBlower = "none", Geared = "geared", TwoSpeed = "two-speed", Slipping = "slipping", Turbo = "turbo";

        public string Name { get; set; } = "Engine";
        /// <summary>piston, turboprop or electric.</summary>
        public string Kind { get; set; } = Piston;
        public double Year { get; set; } = 1942;

        /// <summary>Piston: how the cylinders stand: v, line, radial or flat.</summary>
        public string Layout { get; set; } = Vee;
        public int Cylinders { get; set; } = 12;
        /// <summary>How wide a cylinder is and how far its piston travels (m).</summary>
        public double BoreM { get; set; } = 0.137;
        public double StrokeM { get; set; } = 0.152;
        public double Rpm { get; set; } = 3000;
        /// <summary>How much a cylinder squeezes what is in it.</summary>
        public double Squeeze { get; set; } = 6.5;
        /// <summary>none, geared, two-speed, slipping (as much as needed) or turbo (driven by the exhaust).</summary>
        public string Blower { get; set; } = TwoSpeed;
        /// <summary>Pressure in the inlet pipe at full power (atmospheres); 1 without a blower.</summary>
        public double Boost { get; set; } = 1.6;
        /// <summary>How high the blower holds that pressure (m).</summary>
        public double BoostToM { get; set; } = 5000;
        /// <summary>Cools the blown air before it goes in.</summary>
        public bool ChargeCooler { get; set; }
        /// <summary>Cooled by liquid and a radiator; else by the air. Null: liquid for a V or a line of eight and more, air for the rest.</summary>
        public bool? Liquid { get; set; }

        /// <summary>Turboprop: air through it (kg/s), how much it is squeezed, and the heat before the turbine (K).</summary>
        public double AirflowKgS { get; set; } = 14;
        public double Pressure { get; set; } = 10;
        public double TurbineK { get; set; } = 1300;

        /// <summary>Electric: what the motor gives for minutes at a time (kW).</summary>
        public double MotorKw { get; set; } = 100;

        /// <summary>The propeller: blades, how wide, and how fast it turns for one turn of the engine; null picks what suits the engine.</summary>
        public int Blades { get; set; } = 4;
        public double PropM { get; set; } = 3.2;
        public double? Gear { get; set; }

        [Newtonsoft.Json.JsonIgnore]
        public bool WaterCooled => Kind == Piston && (Liquid ?? (Layout == Vee || Layout == Line && Cylinders >= 8));
        /// <summary>What the pistons sweep in one go (m³).</summary>
        [Newtonsoft.Json.JsonIgnore]
        public double SweptM3 => Cylinders * Math.PI / 4 * BoreM * BoreM * StrokeM;

        /// <summary>The same with every number inside what this maths can stand.</summary>
        public PropDesign Sane()
        {
            double In(double v, double a, double b, double other) => double.IsNaN(v) || double.IsInfinity(v) ? other : Math.Max(a, Math.Min(b, v));
            var d = (PropDesign)MemberwiseClone();
            if (Kind != Turboprop && Kind != Electric) d.Kind = Piston;
            d.Year = In(Year, 1910, 2040, 1942);
            if (Layout != Line && Layout != Radial && Layout != Flat) d.Layout = Vee;
            d.Cylinders = Math.Max(1, Math.Min(28, Cylinders));
            if (d.Layout == Vee || d.Layout == Flat) d.Cylinders = Math.Max(2, d.Cylinders / 2 * 2);
            // A ring of cylinders fires evenly only with an odd number; big ones have two rings or more.
            if (d.Layout == Radial) { int rings = d.Cylinders <= 9 ? 1 : d.Cylinders <= 18 ? 2 : 4; int each = Math.Max(3, Math.Min(9, (int)Math.Round((double)d.Cylinders / rings))); if (each % 2 == 0) each++; d.Cylinders = rings * each; }
            d.BoreM = In(BoreM, 0.03, 0.2, 0.137); d.StrokeM = In(StrokeM, 0.03, 0.22, 0.152); d.Rpm = In(Rpm, 800, 9000, 2700);
            // The pistons can't run faster than this and last (m/s).
            d.Rpm = Math.Min(d.Rpm, 22 * 30 / d.StrokeM);
            d.Squeeze = In(Squeeze, 4, 13, 6.5);
            if (Blower != Geared && Blower != TwoSpeed && Blower != Slipping && Blower != Turbo) d.Blower = NoBlower;
            d.Boost = d.Blower == NoBlower ? 1 : In(Boost, 1, 3.2, 1.5); d.BoostToM = d.Blower == NoBlower ? 0 : In(BoostToM, 0, 13000, 4000);
            if (d.Blower == NoBlower) d.ChargeCooler = false;
            d.AirflowKgS = In(AirflowKgS, 0.3, 80, 14); d.Pressure = In(Pressure, 3, 35, 10); d.TurbineK = In(TurbineK, 950, 1900, 1300); d.MotorKw = In(MotorKw, 0.5, 5000, 100);
            d.Blades = Math.Max(2, Math.Min(8, Blades)); d.PropM = In(PropM, 0.2, 7, 3.2);
            if (Gear is double g) d.Gear = In(g, 0.03, 1.5, 0.5);
            return d;
        }
    }
}
