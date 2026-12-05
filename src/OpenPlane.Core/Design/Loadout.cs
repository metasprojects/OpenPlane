using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace OpenPlane.Core.Design
{
    /// <summary>Plane-wide weapon rules (shared by the builder's spec and the design).</summary>
    public sealed class LoadoutDef
    {
        /// <summary>
        /// Weapon kinds this plane never carries, on any station (<see cref="WeaponKinds"/>): for example "missile-ir" keeps
        /// heat-seeking missiles off it, "nuclear" keeps nuclear weapons off it.
        /// </summary>
        public List<string> Never { get; set; } = new List<string>();
        public bool ShouldSerializeNever() => Never != null && Never.Count > 0;

        public bool HasRules() => Never != null && Never.Count > 0;
    }

    /// <summary>What the game says about one of its weapon choices (read in the game by the mod; plain data here so the rules can be tested).</summary>
    public sealed class MountFacts
    {
        public string Name { get; set; } = "";
        public bool Missile { get; set; }
        public bool Bomb { get; set; }
        public bool Gun { get; set; }
        public bool Nuclear { get; set; }
        /// <summary>The missile's seeker type name in the game (IRSeeker, ARHSeeker, SARHSeeker, LaserSeeker, OpticalSeeker, ...), null for none.</summary>
        public string? Seeker { get; set; }
        public double AntiAir { get; set; }
        public double AntiSurface { get; set; }
        /// <summary>A pod of unguided rockets.</summary>
        public bool Rockets { get; set; }
        public bool FuelTank { get; set; }
        /// <summary>Not a weapon: a tail hook, radar, countermeasures, cargo, troops or a sling hook. Never filtered.</summary>
        public bool Special { get; set; }
    }

    /// <summary>The weapon kinds a hardpoint can allow, and which kind each of the game's weapons is.</summary>
    public static class WeaponKinds
    {
        public const string IrMissile = "missile-ir";
        public const string RadarMissile = "missile-radar";
        public const string GroundMissile = "missile-ground";
        public const string Bomb = "bomb";
        public const string Rockets = "rockets";
        public const string Tank = "tank";
        public const string GunPod = "gun-pod";
        /// <summary>Not a kind of its own: a tag on any nuclear weapon, for the plane-wide "never" list.</summary>
        public const string Nuclear = "nuclear";
        public const string Other = "other";

        public static readonly string[] StationKinds = { IrMissile, RadarMissile, GroundMissile, Bomb, Rockets, Tank, GunPod };
        public static readonly string[] NeverKinds = { IrMissile, RadarMissile, GroundMissile, Bomb, Rockets, Tank, GunPod, Nuclear };

        public static string Label(string kind) => kind switch
        {
            IrMissile => "heat-seeking missiles",
            RadarMissile => "radar missiles",
            GroundMissile => "air-to-ground missiles",
            Bomb => "bombs",
            Rockets => "rockets",
            Tank => "drop tanks",
            GunPod => "gun pods",
            Nuclear => "nuclear weapons",
            _ => kind,
        };

        private static bool Has(string? s, string word) => s != null && s.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>Which kind a weapon is: by its seeker and what it is meant to hit, falling back on its name.</summary>
        public static string Classify(MountFacts f)
        {
            if (f == null || f.Special) return Other;
            if (f.FuelTank || (!f.Missile && !f.Bomb && !f.Gun && (Has(f.Name, "fuel") || Has(f.Name, "drop tank")))) return Tank;
            if (f.Gun) return GunPod;
            if (f.Bomb) return Bomb;
            if (f.Rockets || Has(f.Name, "rocket")) return Rockets;
            if (f.Missile)
            {
                bool air = f.AntiAir > 0 && f.AntiAir >= f.AntiSurface;
                switch (f.Seeker)
                {
                    case null: case "": return Rockets;
                    case "IRSeeker": return air ? IrMissile : GroundMissile;
                    case "ARHSeeker": case "SARHSeeker": return air ? RadarMissile : GroundMissile;
                    default: return GroundMissile;
                }
            }
            return Other;
        }

        /// <summary>
        /// May a station carry this weapon? The plane-wide never list wins; then the station's own list (an empty list takes
        /// everything). Drop tanks and gun pods are offered wherever the stock plane offers them unless the station's list or
        /// the never list names them (older planes' lists never named them). Tail hooks, radars, cargo and the like always stay.
        /// </summary>
        public static bool Allowed(MountFacts f, IEnumerable<string>? stationAllows, IEnumerable<string>? never)
        {
            if (f == null || f.Special) return true;
            string kind = Classify(f);
            if (kind == Other) return true;
            var nev = never as ICollection<string> ?? never?.ToList();
            if (nev != null && (nev.Contains(kind) || (f.Nuclear && nev.Contains(Nuclear)))) return false;
            var allows = stationAllows?.ToList();
            if (allows == null || allows.Count == 0) return true;
            if (kind == Tank || kind == GunPod) return allows.Contains(kind) || !allows.Contains(Tank) && !allows.Contains(GunPod);
            return allows.Contains(kind);
        }

        /// <summary>
        /// What a station set may carry when it sits on several of the design's hardpoints at once (a left and right pair): only
        /// what every one of them allows. Null (no rule) when none of them has a list.
        /// </summary>
        public static List<string>? Common(IEnumerable<IList<string>?> lists)
        {
            List<string>? common = null;
            foreach (var l in lists)
            {
                if (l == null || l.Count == 0) continue;
                common = common == null ? l.Distinct().ToList() : common.Where(l.Contains).ToList();
            }
            return common;
        }

        /// <summary>What a weapons bay may carry: anything any of the design's bay hardpoints allows. Null when none has a list.</summary>
        public static List<string>? Any(IEnumerable<IList<string>?> lists)
        {
            var all = lists.Where(l => l != null && l.Count > 0).ToList();
            return all.Count == 0 ? null : all.SelectMany(l => l!).Distinct().ToList();
        }
    }

    /// <summary>Picks which of the game's guns a design's gun becomes, by calibre.</summary>
    public static class GunCalibre
    {
        private static readonly Regex Mm = new Regex(@"(\d+(?:[.,]\d+)?)\s*mm", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>The calibre written in a name ("30mm Cannon", "12.7 mm MG"), or 0.</summary>
        public static double Parse(string? text)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            var m = Mm.Match(text);
            return m.Success && double.TryParse(m.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 3 && v < 200 ? v : 0;
        }

        /// <summary>Calibre from the weight of one round (kg), for a gun whose name doesn't say: about 20 mm at 0.1 kg, 30 mm at 0.35 kg.</summary>
        public static double FromRoundMass(double kg) => kg > 0 ? 43.0 * System.Math.Pow(kg, 1.0 / 3.0) : 0;

        /// <summary>
        /// The index of the stock gun nearest the wanted calibre (by ratio), or -1 to keep the gun the plane has: when no calibre
        /// is set, when nothing is known, or when the current gun is within 10 % of the wanted calibre or no worse than the best.
        /// </summary>
        public static int Pick(double wantedMm, IList<double> stockMm, double currentMm)
        {
            if (!(wantedMm > 0) || stockMm == null || stockMm.Count == 0) return -1;
            double Off(double mm) => mm > 0 ? System.Math.Abs(System.Math.Log(mm / wantedMm)) : double.MaxValue;
            if (currentMm > 0 && Off(currentMm) <= System.Math.Log(1.10)) return -1;
            int best = -1;
            for (int i = 0; i < stockMm.Count; i++)
                if (stockMm[i] > 0 && (best < 0 || Off(stockMm[i]) < Off(stockMm[best]) - 1e-9)) best = i;
            if (best < 0) return -1;
            return currentMm > 0 && Off(currentMm) <= Off(stockMm[best]) + 1e-9 ? -1 : best;
        }

        /// <summary>Rounds to carry after a change of gun: the same weight of ammunition, within a quarter and four times the stock count.</summary>
        public static int Ammo(int stockRounds, double stockRoundKg, double newRoundKg)
        {
            if (stockRounds <= 0 || !(stockRoundKg > 0) || !(newRoundKg > 0)) return stockRounds;
            double n = stockRounds * stockRoundKg / newRoundKg;
            return (int)System.Math.Round(System.Math.Max(stockRounds * 0.25, System.Math.Min(stockRounds * 4.0, n)));
        }
    }
}
