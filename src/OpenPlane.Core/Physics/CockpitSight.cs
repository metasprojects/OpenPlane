using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;
using OpenPlane.Core.Skin;

namespace OpenPlane.Core.Physics
{
    /// <summary>One instrument as the pilot sees it.</summary>
    public sealed class SeenInstrument
    {
        public string? Id { get; set; }
        public string Name { get; set; } = "";
        public bool Seen { get; set; } = true;
        /// <summary>Why it can't be seen or read, to follow its name: "hidden behind "Panel"".</summary>
        public string? Why { get; set; }
        public double DistanceM { get; set; }
        /// <summary>How big it looks (degrees across).</summary>
        public double AcrossDeg { get; set; }
    }

    /// <summary>
    /// What the pilot sees from the seat: which instruments are in view and big enough to read, whether anything stands in front
    /// of the head-up display, how far down past the nose they can look, and whether their head has room. Worked out with sight
    /// lines from the pilot's eye against the body and the interior.
    /// </summary>
    public sealed class CockpitSight
    {
        /// <summary>How far below straight ahead they see past the panel and the nose (degrees); null when nothing ends it by 60.</summary>
        public double? OverNoseDeg { get; set; }
        /// <summary>How much of the patch straight ahead, where the head-up display is, nothing stands in front of (0 to 1).</summary>
        public double HudClear { get; set; } = 1;
        /// <summary>What stands in front of it most.</summary>
        public string? HudBehind { get; set; }
        /// <summary>From the eye up to the canopy or the roof (m); null in an open cockpit.</summary>
        public double? HeadroomM { get; set; }
        /// <summary>How far the body's edge beside the pilot lies below the eye (m); null without an open cockpit.</summary>
        public double? SillM { get; set; }
        public List<SeenInstrument> Instruments { get; set; } = new List<SeenInstrument>();

        private const string SkinName = "the plane's skin";
        /// <summary>A helmet's top is this far above the eyes (m).</summary>
        private const double Helmet = 0.12;

        private readonly struct Tri
        {
            public readonly Vec3 A, B, C; public readonly int Of; public readonly bool Glass;
            public Tri(Vec3 a, Vec3 b, Vec3 c, int of, bool glass) { A = a; B = b; C = c; Of = of; Glass = glass; }
        }

        /// <summary>Looks round from the design's eye; null for a plane without a cockpit of its own.</summary>
        public static CockpitSight? Look(AircraftDesign d, IList<MeshData> meshes, CockpitOpening? opening, StockCockpitShape? stock = null)
        {
            if (d.Cockpit == null || d.Cockpit.OwnView == false || meshes == null || meshes.Count == 0) return null;
            var eye = Vec3.FromArray(d.Cockpit.EyeOrDefault());
            var rear = d.Cockpit.RearEye() is { } r ? Vec3.FromArray(r) : (Vec3?)null; double further = rear is Vec3 back ? eye.Z - back.Z : 0;
            var near = new List<Tri>(); var ahead = new List<Tri>();
            for (int k = 0; k < meshes.Count; k++)
            {
                var m = meshes[k];
                if (m.Role == MeshData.Hover || m.Vertices == null || m.Triangles == null) continue;
                var v = m.Vertices; var t = m.Triangles;
                var see = new Dictionary<int, bool>();
                for (int i = 0; i + 2 < t.Length; i += 3)
                {
                    double x0 = v[t[i] * 3], x1 = v[t[i + 1] * 3], x2 = v[t[i + 2] * 3], z0 = v[t[i] * 3 + 2], z1 = v[t[i + 1] * 3 + 2], z2 = v[t[i + 2] * 3 + 2];
                    double lx = System.Math.Min(x0, System.Math.Min(x1, x2)) - eye.X, hx = System.Math.Max(x0, System.Math.Max(x1, x2)) - eye.X;
                    double lz = System.Math.Min(z0, System.Math.Min(z1, z2)) - eye.Z, hz = System.Math.Max(z0, System.Math.Max(z1, z2)) - eye.Z;
                    bool close = lx < 1.5 && hx > -1.5 && lz < 2 && hz > -1.5 - further;
                    // (Straight ahead only a narrow strip counts, however far it goes.)
                    bool front = hz > 0 && lx < 1.2 && hx > -1.2;
                    if (!close && !front) continue;
                    int slot = m.TriangleMaterials != null && i / 3 < m.TriangleMaterials.Length ? m.TriangleMaterials[i / 3] : 0;
                    if (!see.TryGetValue(slot, out bool glass)) see[slot] = glass = DesignMaterials.ForSlot(d, m, slot).Kind == MaterialDef.Glass;
                    Vec3 P(int c) => new Vec3(v[c * 3], v[c * 3 + 1], v[c * 3 + 2]);
                    var tri = new Tri(P(t[i]), P(t[i + 1]), P(t[i + 2]), k, glass);
                    if (close) near.Add(tri);
                    if (front && !glass) ahead.Add(tri);
                }
            }

            // The skin inside an open cockpit is cut away.
            bool Cut(Tri t, Vec3 at) => opening != null && meshes[t.Of].Role == null && opening.Holds(at.X, at.Y, at.Z);
            int First(List<Tri> among, Vec3 dir, double from, double to, bool glass, Vec3? seat = null)
            {
                var origin = seat ?? eye;
                double best = to; int by = -1;
                foreach (var t in among)
                {
                    if (t.Glass && !glass) continue;
                    double far = CockpitView.Hit(origin, dir, t.A, t.B, t.C);
                    if (far <= from || far >= best || Cut(t, origin + dir * far)) continue;
                    best = far; by = t.Of;
                }
                return by;
            }
            string Name(int k) => meshes[k].Role == MeshData.Interior && !string.IsNullOrWhiteSpace(meshes[k].Name) ? $"\"{meshes[k].Name}\"" : SkinName;
            Vec3 Dir(double yaw, double pitch)
            {
                double y = yaw * System.Math.PI / 180, p = pitch * System.Math.PI / 180;
                return new Vec3(System.Math.Sin(y) * System.Math.Cos(p), System.Math.Sin(p), System.Math.Cos(y) * System.Math.Cos(p));
            }

            var s = new CockpitSight();
            if (opening != null) s.SillM = System.Math.Round(eye.Y - opening.SideSill(eye.Z), 3);
            // Down over the nose: the middle of three looks, so a thin post in the way doesn't decide it; nor does a thin bar across.
            var downs = new List<double>();
            foreach (double yaw in new[] { -4.0, 0, 4 })
            {
                int down = 0, hidden = 0;
                for (; down <= 60 && hidden < 4; down++) hidden = First(ahead, Dir(yaw, -down), 0.02, 60, false) < 0 ? 0 : hidden + 1;
                downs.Add(hidden < 4 ? 61 : down - 4);
            }
            double middle = downs.OrderBy(x => x).ElementAt(1);
            s.OverNoseDeg = middle > 60 ? (double?)null : System.Math.Max(0, middle - 1);
            // A stock plane's panel comes up in front of them as well.
            foreach (var p in stock?.Rim ?? new List<double[]>())
                if (p[2] > eye.Z + 0.3 && System.Math.Abs(p[0] - eye.X) < 0.12)
                    s.OverNoseDeg = System.Math.Min(s.OverNoseDeg ?? 60, System.Math.Max(0, System.Math.Floor(System.Math.Atan2(eye.Y - p[1], p[2] - eye.Z) * 180 / System.Math.PI)));

            var before = new Dictionary<string, int>();
            int looks = 0, clear = 0;
            foreach (double yaw in new[] { -6.0, -3, 0, 3, 6 })
                foreach (double pitch in new[] { -6.0, -3, 0, 3, 6 })
                {
                    looks++;
                    int by = First(ahead, Dir(yaw, pitch), 0.02, 60, false);
                    if (by < 0) clear++;
                    else before[Name(by)] = (before.TryGetValue(Name(by), out int n) ? n : 0) + 1;
                }
            s.HudClear = clear / (double)looks;
            if (before.Count > 0) s.HudBehind = before.OrderByDescending(b => b.Value).First().Key;

            foreach (var t in near)
            {
                double up = CockpitView.Hit(eye, Vec3.Up, t.A, t.B, t.C);
                if (up > 0.005 && up < 1.2 && !Cut(t, eye + Vec3.Up * up) && !(up >= (s.HeadroomM ?? 9))) s.HeadroomM = up;
            }

            foreach (var n in d.Instruments ?? new List<InstrumentDef>())
            {
                if (n == null || n.Kind == "lever" || n.Kind == "mirror" || n.Position == null || n.Position.Length < 3) continue;
                var at = Vec3.FromArray(n.Position);
                // A pilot who sits to one side has a copilot on the other: what is in front of that seat is read from there.
                var seat = System.Math.Abs(eye.X) > 0.18 && System.Math.Abs(at.X + eye.X) < System.Math.Abs(at.X - eye.X) - 0.02 ? new Vec3(-eye.X, eye.Y, eye.Z) : eye;
                // And one who sits behind has a panel of their own, behind the front seat.
                if (rear is Vec3 second && at.Z < eye.Z - 0.35) seat = second;
                var to = at - seat; double far = to.Length;
                var one = new SeenInstrument { Id = n.Id, Name = n.Name, DistanceM = far, AcrossDeg = far > 1e-6 ? 2 * System.Math.Atan(n.Size / 2 / far) * 180 / System.Math.PI : 180 };
                s.Instruments.Add(one);
                void No(string why) { one.Seen = false; one.Why = why; }
                if (far < 0.05) { No("on the pilot's eye"); continue; }
                double ahead1 = to.Z / far;
                if (ahead1 < -0.17) { No("behind the pilot"); continue; }
                if (n.Kind == "hud")
                {
                    // The game's symbols are straight ahead, far away: the glass has to stand between them and the eye.
                    double side = System.Math.Atan2(to.X, to.Z) * 180 / System.Math.PI, high = System.Math.Atan2(to.Y, to.Z) * 180 / System.Math.PI;
                    if (System.Math.Abs(side) > 9 || System.Math.Abs(high) > 14) No("not straight ahead of the eye, where the game draws the head-up display");
                    continue;
                }
                var turn = n.Rotation != null && n.Rotation.Length == 4 ? Quat.FromArray(n.Rotation) : Quat.Identity;
                var face = turn * Vec3.Up;
                if (n.Kind != "warning" && Vec3.Dot(face, to * (-1 / far)) < 0.28) { No("turned away from the pilot"); continue; }
                if (n.Kind != "warning" && one.AcrossDeg < (n.Kind == "screen" ? 4 : 1.8)) { No($"too small to read from {far:0.0} m"); continue; }
                // Its middle and four places on its face; one clear sight line is enough.
                double part = n.Size * 0.32;
                int hidden = 0, spots = 0; int behind = -1;
                foreach (var spot in new[] { new Vec3(0, 0, 0), new Vec3(part, 0, 0), new Vec3(-part, 0, 0), new Vec3(0, 0, part * 0.8), new Vec3(0, 0, -part * 0.8) })
                {
                    var p = at + turn * spot - seat; double reach = p.Length; spots++;
                    int by = First(near, p * (1 / reach), 0.03, reach - 0.02, false, seat);
                    if (by >= 0) { hidden++; behind = by; }
                }
                if (hidden == spots) No($"hidden behind {Name(behind)}");
            }
            return s;
        }

        /// <summary>What to tell the builder about it.</summary>
        public IEnumerable<FlightCheck> Checks(AircraftDesign d)
        {
            var no = Instruments.Where(i => !i.Seen).ToList();
            if (no.Count > 0)
            {
                string list = string.Join(", ", no.Take(4).Select(i => $"{i.Name} ({i.Why})")) + (no.Count > 4 ? $" and {no.Count - 4} more" : "");
                yield return new FlightCheck { Level = CheckLevel.Warning, Message = $"From the pilot's eye {(no.Count == 1 ? "one instrument can't" : $"{no.Count} of {Instruments.Count} instruments can't")} be seen: {list}. Move them, or the eye (Cockpit, Pilot's eye)." };
            }
            if (HudClear < 0.6 && d.Cockpit?.Hud != CockpitDef.HudNone)
                yield return new FlightCheck { Level = CheckLevel.Warning, Message = $"{(HudBehind == SkinName ? "The plane's skin" : HudBehind)} stands in front of the head-up display ({(1 - HudClear) * 100:0} % of it). Raise the pilot's eye, or lower what is in the way." };
            if (HeadroomM < Helmet)
                yield return new FlightCheck { Level = CheckLevel.Note, Message = $"The pilot's helmet touches the canopy: there are {HeadroomM * 100:0} cm above the eye and a helmet needs about {Helmet * 100:0}. Lower the seat and eye, or fit the canopy again." };
            if (SillM > Builder.CockpitKits.SillTooLow && Instruments.Count > 0)
                yield return new FlightCheck { Level = CheckLevel.Note, Message = $"The pilot sits high: the body's edge is {SillM * 100:0} cm below the eye, in a real fighter about {Builder.CockpitKits.SillBelowEye * 100:0}. The panel then stands up in the glass and the canopy gets tall. \"Seat the pilot\" in the cockpit's properties puts it right." };
            if (d.Cockpit?.Eye != null && d.Cockpit.Position != null)
            {
                var e = d.Cockpit.Eye; var p = d.Cockpit.Position;
                double up = e[1] - p[1];
                if (up < 0.45 || up > 1.15 || System.Math.Abs(e[0] - p[0]) > 0.3 || System.Math.Abs(e[2] - p[2]) > 0.5)
                    yield return new FlightCheck { Level = CheckLevel.Note, Message = $"The pilot's eye is {up:0.0} m above the seat{(System.Math.Abs(e[2] - p[2]) > 0.5 || System.Math.Abs(e[0] - p[0]) > 0.3 ? " and well to one side of it" : "")}; sitting, it is about 0.7 m above. In the game the pilot goes where the eye is." };
            }
        }
    }
}
