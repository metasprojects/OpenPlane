using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;

namespace OpenPlane.Core.Physics
{
    /// <summary>
    /// A jump jet's swivelling nozzles. An engine that hovers (<see cref="EngineDef.Hover"/>) blows part of its thrust out of two
    /// nozzles on the body's sides in front of the balance point and the rest out of its own exhaust behind it. All of them point back
    /// in flight and swing down to hover.
    /// </summary>
    public static class HoverJets
    {
        /// <summary>Thrust over weight a plane needs to climb away from a hover with some control left.</summary>
        public const double LiftMargin = 1.08;

        public static bool Hovers(EngineDef e) => e != null && e.Hover == true && EngineExits.IsJet(e) && e.Type != EngineCurves.Ramjet && e.Type != EngineCurves.Rocket && e.MaxThrustN > 0;
        public static bool Any(AircraftDesign d) => d.Engines.Any(Hovers);

        /// <summary>The nozzles (none when no engine hovers). <paramref name="com"/> is the balance point.</summary>
        public static List<HoverNozzleDef> Layout(AircraftDesign d, IList<MeshData> meshes, double[] com)
        {
            var list = new List<HoverNozzleDef>();
            var exits = EngineExits.Find(d, meshes).Where(e => Hovers(d.Engines[e.Engine])).ToList();
            if (exits.Count == 0) return list;
            double total = exits.Sum(e => d.Engines[e.Engine].MaxThrustN);
            double back = exits.Sum(e => e.Position[2] * d.Engines[e.Engine].MaxThrustN) / total;
            double high = exits.Sum(e => e.Position[1] * d.Engines[e.Engine].MaxThrustN) / total;
            double behind = com[2] - back;
            if (behind < 0.5) return list;   // the exhaust is at or in front of the balance point: nothing in front can balance it

            var (front, _) = BodySection.Ends(meshes);
            double room = double.IsInfinity(front) ? behind : System.Math.Max(0.8, (front - com[2]) * 0.6);
            double ahead = System.Math.Max(0.8, System.Math.Min(behind, room));
            double z = com[2] + ahead, share = behind / (behind + ahead);
            // Air for the front nozzles: their two exits together are as big as their part of the engine's.
            double r = exits.Max(e => e.RadiusM) * System.Math.Sqrt(System.Math.Max(0.2, share) * exits.Count / 2);
            r = System.Math.Max(0.12, System.Math.Min(0.6, r));
            double y = high, side = 0.5;
            var cut = BodySection.At(meshes, z, 2.5);
            if (cut.Any)
            {
                y = System.Math.Max(cut.MinY + r, System.Math.Min(cut.MaxY - r, high));
                side = SideAt(meshes, z, y, r) ?? System.Math.Max(cut.MaxX, -cut.MinX);
            }
            foreach (int s in new[] { -1, 1 })
                list.Add(new HoverNozzleDef { Position = new[] { s * (side + 0.35 * r), y, z }, RadiusM = r, Share = share / 2, Front = true });
            foreach (var e in exits)
                list.Add(new HoverNozzleDef { Position = (double[])e.Position.Clone(), RadiusM = e.RadiusM, Share = (1 - share) * d.Engines[e.Engine].MaxThrustN / total });
            return list;
        }

        /// <summary>How far out the body's side is at this height (the wing, thinner than the nozzle, doesn't count).</summary>
        private static double? SideAt(IList<MeshData> meshes, double z, double y, double r)
        {
            double best = -1;
            foreach (var m in meshes)
            {
                if (!m.IsBody() || m.Vertices == null) continue;
                var v = m.Vertices; var t = m.Triangles;
                for (int i = 0; i + 2 < t.Length; i += 3)
                {
                    // Where a line from the middle straight out to the side meets this triangle.
                    double ay = v[t[i] * 3 + 1] - y, az = v[t[i] * 3 + 2] - z, by = v[t[i + 1] * 3 + 1] - y, bz = v[t[i + 1] * 3 + 2] - z,
                           cy = v[t[i + 2] * 3 + 1] - y, cz = v[t[i + 2] * 3 + 2] - z;
                    double wa = by * cz - bz * cy, wb = cy * az - cz * ay, wc = ay * bz - az * by, w = wa + wb + wc;
                    if (System.Math.Abs(w) < 1e-12 || wa / w < 0 || wb / w < 0 || wc / w < 0) continue;
                    double x = System.Math.Abs((wa * v[t[i] * 3] + wb * v[t[i + 1] * 3] + wc * v[t[i + 2] * 3]) / w);
                    if (x <= 2.5) best = System.Math.Max(best, x);
                }
            }
            return best > 0 ? best : (double?)null;
        }

        /// <summary>One nozzle, pointing back, around its own swivel point (its <see cref="HoverNozzleDef.Position"/>).</summary>
        public static MeshData Mesh(HoverNozzleDef n, int material)
        {
            var b = new Lathe();
            double r = n.RadiusM;
            // Outside: a round joint, then the duct narrowing to its lip; inside: back up the duct to a dark end.
            var outer = n.Front
                ? new[] { (0.95, 0.0), (0.8, 0.62), (0.35, 0.98), (-0.1, 1.08), (-0.55, 1.06), (-1.2, 1.0), (-2.1, 0.92), (-2.15, 0.86) }
                : new[] { (0.35, 1.16), (0.3, 1.2), (-0.2, 1.18), (-0.8, 1.1), (-1.5, 1.0), (-1.55, 0.94) };
            var inner = n.Front ? new[] { (-2.15, 0.86), (-1.2, 0.84), (-0.9, 0.0) } : new[] { (-1.55, 0.94), (-0.6, 0.98), (-0.2, 0.0) };
            b.Add(outer, r); b.Add(inner, r);
            var mesh = new MeshData { Name = n.Front ? "Front nozzle" : "Rear nozzle", Role = MeshData.Hover, Vertices = b.V.ToArray(), Triangles = b.T.ToArray(), TriangleMaterials = new int[b.T.Count / 3], Materials = material >= 0 ? new[] { material } : null };
            for (int i = 0; i < mesh.Vertices.Length; i++) mesh.Vertices[i] += (float)n.Position[i % 3];
            return mesh;
        }

        private sealed class Lathe
        {
            private const int Sides = 20;
            public readonly List<float> V = new List<float>();
            public readonly List<int> T = new List<int>();

            /// <summary>Rings of (z, radius), each in radii of the nozzle: the faces look outwards where the profile runs back, inwards where it runs forward.</summary>
            public void Add((double z, double r)[] profile, double size)
            {
                int start = V.Count / 3;
                foreach (var (z, r) in profile)
                    for (int k = 0; k < Sides; k++)
                    {
                        double a = 2 * System.Math.PI * k / Sides;
                        V.Add((float)(size * r * System.Math.Cos(a))); V.Add((float)(size * r * System.Math.Sin(a))); V.Add((float)(size * z));
                    }
                for (int i = 0; i + 1 < profile.Length; i++)
                    for (int k = 0; k < Sides; k++)
                    {
                        int a = start + i * Sides + k, b = start + i * Sides + (k + 1) % Sides, c = a + Sides, d = b + Sides;
                        if (profile[i].r > 0) { T.Add(a); T.Add(c); T.Add(b); }
                        if (profile[i + 1].r > 0) { T.Add(b); T.Add(c); T.Add(d); }
                    }
            }
        }

        /// <summary>What the builder says about hovering.</summary>
        public static IEnumerable<FlightCheck> Checks(AircraftDesign d, FlightReport r)
        {
            if (!Any(d)) yield break;
            if (d.HoverNozzles == null || d.HoverNozzles.Count == 0)
            {
                yield return new FlightCheck { Level = CheckLevel.Problem, Message = "It can't hover: its engine's exhaust has to be behind the balance point. Move the engine back." };
                yield break;
            }
            double lift = d.Engines.Where(Hovers).Sum(e => e.MaxThrustN), most = lift / (9.81 * LiftMargin), spare = most - r.EmptyMassKg;
            if (spare <= 0)
                yield return new FlightCheck { Level = CheckLevel.Problem, Message = $"Too weak to hover: its nozzles lift {most:#,0} kg and it weighs {r.EmptyMassKg:#,0} kg empty. More dry thrust or less weight (an afterburner doesn't help here)." };
            else if (most < r.GrossMassKg)
                yield return new FlightCheck { Level = CheckLevel.Warning, Message = $"It hovers only when light: up to {spare:#,0} kg of fuel and weapons. Heavier, it needs a short runway." };
            else
                yield return new FlightCheck { Level = CheckLevel.Note, Message = $"It hovers with full fuel and up to {most - r.GrossMassKg:#,0} kg of weapons." };
        }
    }
}
