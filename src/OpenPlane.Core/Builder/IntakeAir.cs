using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;

namespace OpenPlane.Core.Builder
{
    /// <summary>
    /// The air a plane's intakes let in against the air its engines swallow at full power, standing still. An engine from the engine builder that gets too
    /// little gives that much less thrust. Engines out in the open bring their own intake; planes with no opening drawn are left alone, since nobody can tell.
    /// </summary>
    public static class IntakeAir
    {
        /// <summary>What goes through a square metre of opening standing still (kg/s): air at three quarters of the speed of sound, about the most before it chokes.</summary>
        public const double PerSquareMetre = 227;
        /// <summary>A jet that wasn't designed: thrust (N) for each kg/s of air, without its afterburner.</summary>
        private const double PushPerAir = 650;

        /// <summary>One opening that lets air in: the body or hole it belongs to (both sides together) and its size.</summary>
        public sealed class Opening
        {
            public string Id { get; set; } = "";
            public string Name { get; set; } = "";
            public double AreaM2 { get; set; }
        }

        public sealed class Facts
        {
            public List<Opening> Openings { get; } = new List<Opening>();
            public double AreaM2 => Openings.Sum(o => o.AreaM2);
            /// <summary>The air the engines inside the plane want (kg/s), and how much of it goes to designed ones.</summary>
            public double WantsKgS { get; set; }
            public double DesignedKgS { get; set; }
            /// <summary>The same for each engine of the builder, both sides together.</summary>
            public Dictionary<string, double> ByEngine { get; } = new Dictionary<string, double>();
            public double LetsInKgS => AreaM2 * PerSquareMetre;
            /// <summary>The share of it that gets in, 1 when it is enough or can't be told.</summary>
            public double Share => AreaM2 > 0 && WantsKgS > 0 ? System.Math.Min(1, LetsInKgS / WantsKgS) : 1;
            /// <summary>How much bigger the openings would have to be.</summary>
            public double By => Share < 1 ? 1 / Share : 1;
        }

        public static Facts Of(PlaneSpec spec, IEnumerable<(string id, EngineDef def)> engines)
        {
            var f = new Facts(); var bodies = new List<List<(Vec3[] pts, bool point)>>();
            foreach (var b in spec.Fuselages ?? new List<FuselageSpec>())
            {
                if (b == null || b.Rings == null || b.Rings.Count < 2) continue;
                var rings = FuselageLoft.PlaneRings(b); if (rings.Count < 2) continue;
                bool twin = b.Mirror && b.Position != null && b.Position.Length > 0 && System.Math.Abs(b.Position[0]) > 1e-3;
                bodies.Add(rings); if (twin) bodies.Add(rings.Select(r => (r.pts.Select(p => new Vec3(-p.X, p.Y, p.Z)).ToArray(), r.point)).ToList());
                if (!(b.OpenNose >= FuselageLoft.LeastOpen) || rings[0].point) continue;
                double least = Smallest(rings[0].pts), k = 1 - System.Math.Min(0.3, FuselageLoft.Wall / System.Math.Max(1e-6, least));
                f.Openings.Add(new Opening { Id = b.Id, Name = b.Name, AreaM2 = FrontArea(rings[0].pts) * k * k * (twin ? 2 : 1) });
            }
            foreach (var o in spec.Openings ?? new List<OpeningSpec>())
            {
                if (o == null || o.Kind != OpeningSpec.Hole || o.Normal == null || o.Normal.Length < 3) continue;
                double long_ = System.Math.Sqrt(o.Normal[0] * o.Normal[0] + o.Normal[1] * o.Normal[1] + o.Normal[2] * o.Normal[2]), ahead = long_ > 1e-9 ? o.Normal[2] / long_ : 0;
                if (!(ahead > 0.5)) continue;
                double corner = 1 - (1 - System.Math.PI / 4) * System.Math.Max(0, System.Math.Min(1, o.Corners));
                f.Openings.Add(new Opening { Id = o.Id, Name = o.Name, AreaM2 = System.Math.Max(0, o.WidthM * o.HeightM) * corner * ahead * System.Math.Max(1, o.Count) * (o.Mirror ? 2 : 1) });
            }
            foreach (var (id, e) in engines)
            {
                if (!Physics.EngineExits.IsJet(e) || e.Type == Physics.EngineCurves.Rocket || e.RamDesign != null || !(e.MaxThrustN > 0) || e.Position == null || e.Position.Length < 3) continue;
                // An engine sits by its nozzle, which may stick out behind the body: a little further forward counts too.
                double ahead = System.Math.Max(0.5, 1.5 * e.DiameterM);
                if (!bodies.Any(b => Inside(b, e.Position) || Inside(b, new[] { e.Position[0], e.Position[1], e.Position[2] + ahead }))) continue;
                double air = e.Design?.AirflowKgS ?? e.MaxThrustN / PushPerAir;
                f.WantsKgS += air; if (e.Design != null) f.DesignedKgS += air;
                f.ByEngine[id] = (f.ByEngine.TryGetValue(id, out double had) ? had : 0) + air;
            }
            return f;
        }

        /// <summary>Takes the missing air off the designed engines' thrust and says so, with the size that would do.</summary>
        internal static Facts? Apply(PlaneSpec spec, AircraftDesign design, List<(string id, EngineDef def)> engines, List<BuilderNote> notes)
        {
            if (!design.Engines.Any(Physics.EngineExits.IsJet)) return null;
            var f = Of(spec, engines); double share = f.Share;
            if (share >= 0.995) return f;
            var o = f.Openings.OrderByDescending(x => x.AreaM2).First();
            if (!(f.DesignedKgS > 0))
            {
                // Nothing is known of these engines but their thrust, so it stays as typed in: only said, with the size that would do.
                notes.Add(new BuilderNote
                {
                    Level = "note", ItemId = o.Id, Fix = BuilderNote.WiderIntakes, By = f.By,
                    Message = $"The air intakes are small for these engines: they let in about {f.LetsInKgS:0} kg of air a second, and jets with this thrust want about {f.WantsKgS:0}. The plane keeps the thrust you typed in. The openings are {f.AreaM2:0.00} m²; {f.AreaM2 * f.By:0.00} would do.",
                });
                return f;
            }
            double Most() => design.Engines.Sum(e => System.Math.Max(e.MaxThrustN, e.AfterburnerThrustN));
            double before = Most();
            foreach (var e in design.Engines.Where(e => e.Design != null)) { e.MaxThrustN = System.Math.Round(e.MaxThrustN * share); e.AfterburnerThrustN = System.Math.Round(e.AfterburnerThrustN * share); }
            notes.Add(new BuilderNote
            {
                Level = "warning", ItemId = o.Id, Fix = BuilderNote.WiderIntakes, By = f.By,
                Message = $"The air intakes let in {share * 100:0} % of the air the engines want, so they give {Most() / 1000:0.0} kN at take-off instead of {before / 1000:0.0}. The openings are {f.AreaM2:0.00} m²; {f.AreaM2 * f.By:0.00} would do.",
            });
            return f;
        }

        /// <summary>The size of a ring seen from the front.</summary>
        internal static double FrontArea(Vec3[] ring)
        {
            double a = 0; for (int i = 0; i < ring.Length; i++) { var p = ring[i]; var q = ring[(i + 1) % ring.Length]; a += p.X * q.Y - q.X * p.Y; }
            return System.Math.Abs(a) / 2;
        }

        private static double Smallest(Vec3[] ring)
        {
            var c = Vec3.Zero; foreach (var p in ring) c += p; c /= ring.Length;
            return ring.Min(p => Vec3.Distance(p, c));
        }

        /// <summary>Whether a point lies in a body: inside its outline at that station.</summary>
        private static bool Inside(List<(Vec3[] pts, bool point)> rings, double[] at)
        {
            double z = at[2]; double Z(Vec3[] r) => r.Average(p => p.Z);
            for (int i = 1; i < rings.Count; i++)
            {
                Vec3[] a = rings[i - 1].pts, b = rings[i].pts; double za = Z(a), zb = Z(b);
                if (z > System.Math.Max(za, zb) || z < System.Math.Min(za, zb) || System.Math.Abs(za - zb) < 1e-9) continue;
                double t = (z - za) / (zb - za); int n = System.Math.Max(a.Length, b.Length); bool inside = false;
                Vec3 P(int k) { var p = a[a.Length == 1 ? 0 : k % a.Length]; var q = b[b.Length == 1 ? 0 : k % b.Length]; return Vec3.Lerp(p, q, t); }
                for (int k = 0, j = n - 1; k < n; j = k++)
                {
                    var p = P(k); var q = P(j);
                    if (p.Y > at[1] != q.Y > at[1] && at[0] < (q.X - p.X) * (at[1] - p.Y) / (q.Y - p.Y) + p.X) inside = !inside;
                }
                if (inside) return true;
            }
            return false;
        }
    }
}
