using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenPlane.Core.Design
{
    /// <summary>
    /// A missile or bomb of the plane's own. In the game it is one of the stock weapons underneath (its seeker, fuse, smoke and
    /// sound: <see cref="Physics.Munitions"/>) with this body, warhead, motor and fins.
    /// </summary>
    public sealed class MunitionDef
    {
        public const string Heat = "ir", Radar = "radar", AntiRadar = "antiradar", Ground = "ground", Cruise = "cruise", Glide = "glide", Bomb = "bomb";
        public static readonly string[] Kinds = { Heat, Radar, AntiRadar, Ground, Cruise, Glide, Bomb };
        public static readonly string[] Noses = { "ogive", "cone", "dome", "flat" };
        /// <summary>The most weapons of its own a plane can have.</summary>
        public const int Max = 8;

        public string Id { get; set; } = "";
        public string Name { get; set; } = "Missile";
        /// <summary>How it finds its target: ir, radar, antiradar, ground (picture), cruise, glide or bomb.</summary>
        public string Kind { get; set; } = Heat;

        public double LengthM { get; set; } = 3;
        public double DiameterM { get; set; } = 0.15;
        /// <summary>ogive, cone, dome (a glass ball) or flat (a flat window).</summary>
        public string Nose { get; set; } = "ogive";
        /// <summary>The nose's length, in diameters.</summary>
        public double NoseLength { get; set; } = 2.5;

        /// <summary>Tail fins, tip to tip (m); no more than the diameter for none.</summary>
        public double FinSpanM { get; set; } = 0.5;
        public double FinChordM { get; set; } = 0.35;
        public double FinSweepDeg { get; set; } = 45;
        /// <summary>Small fins behind the nose, tip to tip (m); 0 for none.</summary>
        public double CanardSpanM { get; set; }
        public double CanardChordM { get; set; } = 0.14;
        /// <summary>A pair of wings, tip to tip (m); 0 for none.</summary>
        public double WingSpanM { get; set; }
        public double WingChordM { get; set; } = 0.25;

        public double WarheadKg { get; set; } = 10;
        /// <summary>A warhead that goes through armour (or concrete) instead of a bigger blast.</summary>
        public bool Piercing { get; set; }
        public double FuelKg { get; set; } = 36;
        /// <summary>How long the motor pushes at full power (s).</summary>
        public double BurnS { get; set; } = 4;
        /// <summary>Part of the fuel kept for a longer, weaker push afterwards (0..0.95).</summary>
        public double SustainShare { get; set; }
        public double SustainS { get; set; }
        /// <summary>The hardest turn it is built for (g).</summary>
        public double GLimit { get; set; } = 40;

        /// <summary>Red, green, blue, 0..1.</summary>
        public double[] Color { get; set; } = { 0.80, 0.81, 0.80 };
        /// <summary>The yellow and brown rings that mark a live warhead and motor.</summary>
        public bool Bands { get; set; } = true;

        public MunitionDef Clone()
        {
            var c = (MunitionDef)MemberwiseClone();
            c.Color = Color?.ToArray() ?? new[] { 0.80, 0.81, 0.80 };
            return c;
        }

        /// <summary>Which of a hardpoint's kinds of weapon it counts as (<see cref="WeaponKinds"/>).</summary>
        public string StationKind => Kind == Heat ? WeaponKinds.IrMissile : Kind == Radar ? WeaponKinds.RadarMissile
                                   : Kind == Glide || Kind == Bomb ? WeaponKinds.Bomb : WeaponKinds.GroundMissile;

        public bool Unpowered => Kind == Glide || Kind == Bomb;

        /// <summary>Every number inside what can be built; not-a-number becomes the default.</summary>
        public MunitionDef Tidy()
        {
            var d = new MunitionDef();
            double In(double v, double lo, double hi, double otherwise) => double.IsNaN(v) || double.IsInfinity(v) ? otherwise : System.Math.Max(lo, System.Math.Min(hi, v));
            Id = Id ?? ""; Name = string.IsNullOrWhiteSpace(Name) ? "Weapon" : Name.Trim();
            if (Name.Length > 40) Name = Name.Substring(0, 40);
            if (!Kinds.Contains(Kind)) Kind = Heat;
            if (!Noses.Contains(Nose)) Nose = "ogive";
            DiameterM = In(DiameterM, 0.06, 1.2, d.DiameterM);
            LengthM = In(LengthM, System.Math.Max(0.8, DiameterM * 3), 9, d.LengthM);
            NoseLength = In(NoseLength, 0.3, 6, d.NoseLength);
            FinSpanM = In(FinSpanM, 0, 4, d.FinSpanM); FinChordM = In(FinChordM, 0.03, LengthM * 0.6, d.FinChordM); FinSweepDeg = In(FinSweepDeg, 0, 75, d.FinSweepDeg);
            CanardSpanM = In(CanardSpanM, 0, 3, 0); CanardChordM = In(CanardChordM, 0.02, LengthM * 0.3, d.CanardChordM);
            WingSpanM = In(WingSpanM, 0, 6, 0); WingChordM = In(WingChordM, 0.03, LengthM * 0.6, d.WingChordM);
            WarheadKg = In(WarheadKg, 0.5, 6000, d.WarheadKg);
            FuelKg = Unpowered ? 0 : In(FuelKg, 0.5, 4000, d.FuelKg);
            BurnS = In(BurnS, 0.5, 1200, d.BurnS); SustainShare = In(SustainShare, 0, 0.95, 0); SustainS = In(SustainS, 0, 1200, 0);
            GLimit = In(GLimit, 2, 100, d.GLimit);
            if (Color == null || Color.Length < 3 || Color.Any(c => double.IsNaN(c))) Color = d.Color;
            Color = Color.Take(3).Select(c => In(c, 0, 1, 0.8)).ToArray();
            return this;
        }

        /// <summary>A sound starting point for each kind.</summary>
        public static MunitionDef Start(string kind)
        {
            switch (kind)
            {
                case Radar: return new MunitionDef { Name = "Radar missile", Kind = kind, LengthM = 3.7, DiameterM = 0.18, NoseLength = 3, FinSpanM = 0.62, FinChordM = 0.34, FinSweepDeg = 40, WingSpanM = 0, CanardSpanM = 0.5, CanardChordM = 0.24, WarheadKg = 19, FuelKg = 58, BurnS = 3, SustainShare = 0.5, SustainS = 7, GLimit = 35 };
                case AntiRadar: return new MunitionDef { Name = "Anti-radar missile", Kind = kind, LengthM = 4.1, DiameterM = 0.25, NoseLength = 2.8, FinSpanM = 0.75, FinChordM = 0.4, FinSweepDeg = 35, CanardSpanM = 1.0, CanardChordM = 0.3, WarheadKg = 60, FuelKg = 130, BurnS = 3, SustainShare = 0.7, SustainS = 9, GLimit = 20 };
                case Ground: return new MunitionDef { Name = "Ground missile", Kind = kind, LengthM = 2.6, DiameterM = 0.3, Nose = "dome", NoseLength = 0.9, FinSpanM = 0.75, FinChordM = 0.6, FinSweepDeg = 55, WarheadKg = 90, Piercing = true, FuelKg = 70, BurnS = 4, GLimit = 20 };
                case Cruise: return new MunitionDef { Name = "Cruise missile", Kind = kind, LengthM = 4.0, DiameterM = 0.42, Nose = "ogive", NoseLength = 1.4, FinSpanM = 1.08, FinChordM = 0.3, FinSweepDeg = 25, WingSpanM = 2.4, WingChordM = 0.32, WarheadKg = 220, FuelKg = 110, BurnS = 320, GLimit = 6, Color = new[] { 0.62, 0.65, 0.67 } };
                case Glide: return new MunitionDef { Name = "Glide bomb", Kind = kind, LengthM = 2.3, DiameterM = 0.3, Nose = "dome", NoseLength = 1.1, FinSpanM = 0.62, FinChordM = 0.24, FinSweepDeg = 25, WingSpanM = 1.8, WingChordM = 0.24, WarheadKg = 180, FuelKg = 0, GLimit = 8, Color = new[] { 0.42, 0.46, 0.38 } };
                case Bomb: return new MunitionDef { Name = "Bomb", Kind = kind, LengthM = 2.3, DiameterM = 0.3, NoseLength = 1.8, FinSpanM = 0.55, FinChordM = 0.36, FinSweepDeg = 40, WarheadKg = 190, FuelKg = 0, GLimit = 4, Color = new[] { 0.36, 0.40, 0.31 } };
                default: return new MunitionDef { Name = "Heat-seeking missile", Kind = Heat, LengthM = 3.0, DiameterM = 0.14, Nose = "dome", NoseLength = 1.6, FinSpanM = 0.5, FinChordM = 0.36, FinSweepDeg = 45, CanardSpanM = 0.4, CanardChordM = 0.15, WarheadKg = 10, FuelKg = 34, BurnS = 4, GLimit = 60 };
            }
        }
    }
}
