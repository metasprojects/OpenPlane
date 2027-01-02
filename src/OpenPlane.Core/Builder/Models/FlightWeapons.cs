using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;
using OpenPlane.Core.Physics;

namespace OpenPlane.Core.Builder.Models
{
    using Math = System.Math;

    /// <summary>A weapon on one of the plane's stations: what it weighs there, and how it flies once it is let go (metres, kilograms, newtons, seconds).</summary>
    public sealed class FlightStore
    {
        public string Name { get; set; } = "";
        /// <summary>As <see cref="MunitionDef.Kind"/>, or "rockets" for a pod.</summary>
        public string Kind { get; set; } = "";
        /// <summary>Its middle, in the plane's axes (x right, y up, z forward).</summary>
        public double[] At { get; set; } = new double[3];
        /// <summary>In a bay: no drag, and the doors open before it leaves.</summary>
        public bool Inside { get; set; }
        /// <summary>All of it; what one shot takes away, and how many shots there are (one, except for a pod of rockets).</summary>
        public double Kg { get; set; }
        public double RoundKg { get; set; }
        public int Rounds { get; set; } = 1;
        /// <summary>Its drag on the plane, and by itself (the air's pressure on so many square metres).</summary>
        public double HungM2 { get; set; }
        public double DragM2 { get; set; }
        /// <summary>The area of its fins, wings and body that can hold it up.</summary>
        public double LiftM2 { get; set; }
        public double DiameterM { get; set; }
        public double WarheadKg { get; set; }
        /// <summary>The hardest turn it is built for (g).</summary>
        public double GLimit { get; set; }
        /// <summary>Each stage of its motor: push, seconds, fuel. None for a bomb.</summary>
        public double[][] Motors { get; set; } = new double[0][];
    }

    /// <summary>A fixed gun of the plane.</summary>
    public sealed class FlightGun
    {
        public string Name { get; set; } = "";
        public double[] At { get; set; } = new double[3];
        public double[] Way { get; set; } = { 0, 0, 1 };
        public double CaliberMm { get; set; }
        public double PerMinute { get; set; }
        /// <summary>How fast a round leaves the barrel (m/s), what it weighs, and how many there are.</summary>
        public double Muzzle { get; set; }
        public double RoundKg { get; set; }
        public int Rounds { get; set; }
    }

    public sealed partial class FlightGearData
    {
        /// <summary>
        /// A weapon's drag is known for it flying alone. Under a wing the gap above it and what holds it drag too; no number for that is known from
        /// the game, so this is an estimate on the careful side (real planes: one and a half to three times).
        /// </summary>
        private const double HungDrag = 2;

        /// <summary>How many rounds the game's own guns have, by calibre (version 0.35: the built-in 20 and 27 mm guns, the 12.7, 25 and 57 mm pods, the 30 mm turret).</summary>
        private static readonly (double mm, int rounds)[] GameRounds = { (12.7, 500), (20, 500), (25, 460), (27, 540), (30, 575), (57, 50) };

        /// <summary>
        /// What hangs on the stations: the plane's own weapon where one is chosen, else one of the game's that the station takes, since there the player
        /// picks it before each flight. A station only for drop tanks or gun pods stays empty. The game's rails (15 to 40 kg, left behind by a missile) are not counted.
        /// </summary>
        private List<FlightStore> Hung()
        {
            var all = new List<FlightStore>(); var made = new Dictionary<string, MunitionReport>();
            foreach (var h in _d.Hardpoints)
            {
                var own = string.IsNullOrEmpty(h.Carries) ? null : _d.Munitions.FirstOrDefault(m => m.Id == h.Carries);
                FlightStore? s;
                if (own != null)
                {
                    if (!made.TryGetValue(own.Id, out var r)) made[own.Id] = r = Munitions.Of(own);
                    s = new FlightStore
                    {
                        Name = r.Name, Kind = r.Kind, Kg = r.MassKg, DragM2 = r.DragAreaM2, LiftM2 = r.FinAreaM2, DiameterM = own.DiameterM, WarheadKg = r.WarheadKg, GLimit = r.GLimit,
                        Motors = r.Motors.Select(m => new[] { m.thrust, m.burn, m.fuel }).ToArray(),
                    };
                }
                else s = (h.Allows ?? new List<string>()).Select(OfTheGame).FirstOrDefault(x => x != null);
                if (s == null) continue;
                if (s.Rounds == 1) s.RoundKg = s.Kg;
                s.Inside = h.Internal; if (!(s.HungM2 > 0)) s.HungM2 = HungDrag * s.DragM2; if (s.Inside) s.HungM2 = 0;
                s.At = new[] { h.Position[0], h.Position[1] - 0.09 - s.DiameterM / 2, h.Position[2] };
                all.Add(s);
            }
            return all;
        }

        /// <summary>A usual weapon of the game for a kind of station; none for drop tanks and gun pods.</summary>
        private FlightStore? OfTheGame(string kind)
        {
            if (kind == WeaponKinds.Rockets)
                // The game's pod of seven 70 mm rockets: 127 kg full, 50 kg empty, each pushed with 5800 N for 1.1 s. Its drag isn't known: a round front of 25 cm, estimated.
                return new FlightStore { Name = "AGR-18 Lynchpin", Kind = kind, Kg = 127, RoundKg = 11, Rounds = 7, DragM2 = 0.0022, HungM2 = 0.03, LiftM2 = 0.02, DiameterM = 0.25, WarheadKg = 4, GLimit = 10, Motors = new[] { new[] { 5800, 1.1, 4.5 } } };
            string? label = kind switch
            {
                WeaponKinds.IrMissile => "MMR-S3",
                WeaponKinds.RadarMissile => "AAM-29 Scythe",
                WeaponKinds.GroundMissile => "AGM-48",
                WeaponKinds.Bomb => _r.GrossMassKg < 5000 ? "PAB-125" : "PAB-250",
                _ => null,
            };
            var w = Munitions.Stock.FirstOrDefault(x => x.Label == label);
            return w == null ? null : new FlightStore
            {
                Name = w.Label, Kind = w.Kind, Kg = w.MassKg, DragM2 = w.DragAreaM2, LiftM2 = w.FinAreaM2, DiameterM = w.DiameterM, WarheadKg = w.BlastKg, GLimit = w.GLimit > 0 ? w.GLimit : 8,
                Motors = w.Motors.Select(m => new[] { m.thrust, m.burn, m.fuel }).ToArray(),
            };
        }

        /// <summary>The fixed guns. (Turrets aim by themselves, in the game only.) Gun and rounds weigh in the plane's own weight, also when it flies "empty", and stay there.</summary>
        private List<FlightGun> FixedGuns() => _d.Guns.Where(g => g.CaliberMm > 0 && !Turrets.Is(g)).Select(g => new FlightGun
        {
            Name = g.CaliberMm.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " mm gun", At = g.Position.ToArray(), Way = Vec3.FromArray(g.Direction).Normalized.ToArray(), CaliberMm = g.CaliberMm,
            PerMinute = g.RoundsPerMinute > 0 ? Math.Min(g.RoundsPerMinute, 8000) : 1200, Muzzle = g.MuzzleVelocity > 0 ? g.MuzzleVelocity : 1000,
            RoundKg = Math.Pow(g.CaliberMm / 43, 3), Rounds = GameRounds.OrderBy(x => Math.Abs(Math.Log(x.mm / g.CaliberMm))).First().rounds,
        }).ToList();
    }
}
