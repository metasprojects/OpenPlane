using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security;
using System.Text;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;

namespace OpenPlane.Core.Builder.Models
{
    using Math = System.Math;

    /// <summary>
    /// A plane as a folder FlightGear flies: its flight data (<see cref="FlightGearData"/>), its model with the parts that move,
    /// and the file that ties them together.
    /// </summary>
    public sealed class FlightGearPack
    {
        /// <summary>The name of the plane's folder, which FlightGear also calls it by.</summary>
        public string Id { get; private set; } = "";
        /// <summary>Every file of the folder by its path in it.</summary>
        public SortedDictionary<string, byte[]> Files { get; } = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        public List<string> Notes { get; } = new List<string>();

        private static string N(double v) => (Math.Abs(v) < 1e-9 ? 0 : v).ToString("0.#####", CultureInfo.InvariantCulture);
        private static string X(string s) => SecurityElement.Escape(s) ?? "";

        /// <summary>A folder name every system takes, from the plane's own.</summary>
        public static string IdOf(string name)
        {
            var s = new StringBuilder();
            foreach (char c in (name ?? "").ToLowerInvariant()) if (c is >= 'a' and <= 'z' or >= '0' and <= '9') s.Append(c); else if (s.Length > 0 && s[s.Length - 1] != '-') s.Append('-');
            string id = s.ToString().Trim('-');
            return id.Length == 0 ? "plane" : id.Length > 48 ? id.Substring(0, 48).Trim('-') : id;
        }

        public static FlightGearPack Of(AircraftDesign d, IList<MeshData> meshes, ModelScene scene)
        {
            var p = new FlightGearPack { Id = IdOf(d.Name) };
            var data = FlightGearData.Of(d, meshes, p.Id);
            foreach (var (path, text) in data.Files) p.Text(path, text);
            p.Notes.AddRange(data.Notes);
            p.Model(scene);
            p.Text(p.Id + "-set.xml", p.Set(d));
            return p;
        }

        private void Text(string path, string text) => Files[path] = new UTF8Encoding(false).GetBytes(text);

        private string Set(AircraftDesign d)
        {
            var eye = d.Cockpit?.Eye ?? d.Cockpit?.Position ?? new double[] { 0, 1, 0 };
            double size = Math.Max(4, d.Wings.SelectMany(w => new[] { Math.Abs(w.TipLeading[0]) * 2, Math.Abs(w.TipTrailing[2]) }).DefaultIfEmpty(10).Max());
            string engines = string.Concat(Enumerable.Range(0, Math.Max(1, d.Engines.Count)).Select(i => $"   <engine n=\"{i}\"> <cutoff type=\"bool\">false</cutoff> </engine>\n"));
            return $@"<?xml version=""1.0""?>
<!-- Written by OpenPlane. -->
<PropertyList>
 <sim>
  <description>{X(d.Name)}</description>
  <author>{X(string.IsNullOrWhiteSpace(d.Author) ? "Made with OpenPlane" : d.Author + " (made with OpenPlane)")}</author>
  <long-description>{X(d.Description ?? "")}</long-description>
  <status>beta</status>
  <flight-model>jsb</flight-model>
  <aero>{Id}</aero>
  <model> <path>Aircraft/{Id}/Models/{Id}.xml</path> </model>
  <presets> <running type=""bool"">true</running> </presets>
  <view n=""0"">
   <internal type=""bool"" archive=""y"">true</internal>
   <config> <x-offset-m type=""double"">{N(eye[0])}</x-offset-m> <y-offset-m type=""double"">{N(eye[1])}</y-offset-m> <z-offset-m type=""double"">{N(-eye[2])}</z-offset-m> <pitch-offset-deg type=""double"">-8</pitch-offset-deg> </config>
  </view>
  <chase-distance-m type=""double"">{N(-2.2 * size)}</chase-distance-m>
  <help>
   <title>{X(d.Name)}</title>
   <line>The stick asks for a turn, a flight computer flies it: let go and the plane keeps its path.</line>
   <line>Full throttle lights the afterburner, if the plane has one.</line>
  </help>
 </sim>
 <controls>
  <engines>
{engines}  </engines>
  <gear> <gear-down type=""bool"">true</gear-down> </gear>
 </controls>
</PropertyList>
";
        }

        // ---------------------------------------------------------------- the model

        /// <summary>What moves a part there, by the name of its clip, and how far along the clip a value of the property is.</summary>
        private static readonly Dictionary<string, (string property, bool stick, bool backwards)> Drivers = new Dictionary<string, (string, bool, bool)>
        {
            ["Pitch"] = ("/fdm/jsbsim/fcs/pitch-pos-norm", true, false), ["Roll"] = ("/fdm/jsbsim/fcs/roll-pos-norm", true, false), ["Yaw"] = ("/fdm/jsbsim/fcs/yaw-pos-norm", true, false),
            ["Flaps"] = ("/fdm/jsbsim/fcs/flap-pos-norm", false, false), ["Airbrake"] = ("/fdm/jsbsim/fcs/speedbrake-pos-norm", false, false),
            ["Gear up"] = ("/fdm/jsbsim/gear/gear-pos-norm", false, true), ["Throttle"] = ("/controls/engines/engine[0]/throttle", false, false),
        };

        /// <summary>From the model's axes (y up, z forward, x left) to those of an AC3D file (y up, x backward, z left).</summary>
        private static Vec3 Ac(Vec3 p) => new Vec3(-p.Z, p.Y, p.X);
        /// <summary>... and to those of FlightGear's own files (x backward, y right, z up).</summary>
        private static Vec3 Fg(Vec3 p) => new Vec3(-p.Z, -p.X, p.Y);

        private void Model(ModelScene s)
        {
            int count = s.Nodes.Count; var world = new double[count][]; var kids = Enumerable.Range(0, count).Select(_ => new List<int>()).ToArray(); var tops = new List<int>();
            double[] World(int i) => world[i] ??= s.Nodes[i].Parent >= 0 ? Mat4.Multiply(World(s.Nodes[i].Parent), s.Nodes[i].Local) : s.Nodes[i].Local;
            for (int i = 0; i < count; i++) { World(i); if (s.Nodes[i].Parent >= 0) kids[s.Nodes[i].Parent].Add(i); else tops.Add(i); }
            var names = new string[count]; var had = new HashSet<string>();
            for (int i = 0; i < count; i++) { string name = Plain(s.Nodes[i].Name); for (int k = 2; !had.Add(names[i] = k == 2 ? name : $"{name}-{k - 1}"); k++) { } }

            var pictures = new string?[s.Images.Count];
            string Picture(int i)
            {
                if (pictures[i] == null) { var b = s.Images[i].Bytes; pictures[i] = $"picture{i + 1}{(b.Length > 2 && b[0] == 0xFF && b[1] == 0xD8 ? ".jpg" : ".png")}"; Files["Models/" + pictures[i]] = b; }
                return pictures[i]!;
            }
            var ac = new StringBuilder("AC3Db\n"); int parts = 0;
            var materials = s.Materials.Count > 0 ? s.Materials : new List<ModelMaterial> { new ModelMaterial { Name = "plain" } };
            foreach (var m in materials)
            {
                double shine = Math.Max(0, 1 - m.Roughness), spec = 0.1 + 0.6 * shine * shine;
                string rgb = $"{N(Unit(m.Color[0]))} {N(Unit(m.Color[1]))} {N(Unit(m.Color[2]))}";
                ac.Append($"MATERIAL \"{Plain(m.Name)}\" rgb {rgb} amb {rgb} emis {N(Unit(m.Glow[0]))} {N(Unit(m.Glow[1]))} {N(Unit(m.Glow[2]))} spec {N(spec)} {N(spec)} {N(spec)} shi {(int)(8 + 110 * shine)} trans {N(m.SeeThrough ? Math.Max(0.3, Math.Min(0.85, 1 - m.Color[3])) : 0)}\n");
            }
            void Object(int i)
            {
                var mesh = s.Nodes[i].Mesh; var byPicture = new List<IGrouping<int, int>>();
                if (mesh != null) byPicture = Enumerable.Range(0, mesh.Faces.Count).Where(f => mesh.Faces[f].Length >= 3).GroupBy(f => Material(mesh, f).ColorImage).OrderBy(g => g.Key).ToList();
                ac.Append($"OBJECT group\nname \"{names[i]}\"\nkids {byPicture.Count + kids[i].Count}\n");
                foreach (var g in byPicture)
                {
                    parts++; var at = new Dictionary<int, int>(); var points = new List<int>();
                    foreach (int f in g) foreach (int v in mesh!.Faces[f]) if (!at.ContainsKey(v)) { at[v] = points.Count; points.Add(v); }
                    ac.Append($"OBJECT poly\nname \"{names[i]}-{(g.Key < 0 ? "plain" : "picture" + (g.Key + 1))}\"\n");
                    if (g.Key >= 0 && g.Key < s.Images.Count) ac.Append($"texture \"{Picture(g.Key)}\"\n");
                    ac.Append("crease 35.0\n").Append($"numvert {points.Count}\n");
                    foreach (int v in points) { var p = Ac(Mat4.Apply(world[i], mesh!.Points[v])); ac.Append(N(p.X)).Append(' ').Append(N(p.Y)).Append(' ').Append(N(p.Z)).Append('\n'); }
                    bool mirrored = Mat4.Det3(world[i]) < 0;
                    ac.Append($"numsurf {g.Count()}\n");
                    foreach (int f in g)
                    {
                        var face = mesh!.Faces[f]; var uv = mesh.FaceUvs != null && f < mesh.FaceUvs.Count ? mesh.FaceUvs[f] : null; int mat = f < mesh.FaceMaterials.Count ? mesh.FaceMaterials[f] : 0;
                        ac.Append($"SURF 0x{(Material(mesh, f).SeeThrough ? "30" : "10")}\nmat {(mat >= 0 && mat < materials.Count ? mat : 0)}\nrefs {face.Length}\n");
                        for (int k = 0; k < face.Length; k++) { int c = mirrored ? face.Length - 1 - k : k; ac.Append(at[face[c]]).Append(' ').Append(uv != null ? N(uv[c][0]) + " " + N(uv[c][1]) : "0 0").Append('\n'); }
                    }
                    ac.Append("kids 0\n");
                }
                foreach (int k in kids[i]) Object(k);
            }
            ModelMaterial Material(ModelMesh m, int f) => f < m.FaceMaterials.Count && m.FaceMaterials[f] >= 0 && m.FaceMaterials[f] < materials.Count ? materials[m.FaceMaterials[f]] : materials[0];
            ac.Append($"OBJECT world\nkids {tops.Count}\n");
            foreach (int i in tops) Object(i);
            Files[$"Models/{Id}.ac"] = Encoding.ASCII.GetBytes(ac.ToString());

            var xml = new StringBuilder($"<?xml version=\"1.0\"?>\n<!-- Written by OpenPlane. -->\n<PropertyList>\n <path>{Id}.ac</path>\n");
            var still = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var clip in s.Clips)
                foreach (var t in clip.Tracks)
                    if (Animation(s, clip, t, names, world) is string one) xml.Append(one); else still.Add(clip.Name);
            Files[$"Models/{Id}.xml"] = new UTF8Encoding(false).GetBytes(xml.Append("</PropertyList>\n").ToString());
            if (still.Count > 0) Notes.Add($"These movements stay still in FlightGear: {string.Join(", ", still.Select(n => n.ToLowerInvariant()))}.");
        }

        private static double Unit(double v) => Math.Max(0, Math.Min(1, v));

        private static string Plain(string name)
        {
            var s = new StringBuilder(); foreach (char c in name) s.Append(c < 128 && (char.IsLetterOrDigit(c) || c == '-' || c == '_') ? c : '-');
            return s.Length == 0 ? "part" : s.ToString();
        }

        /// <summary>One moving part: a turn about its hinge or a slide, driven by the property that goes with the clip. Null when nothing there drives it.</summary>
        private static string? Animation(ModelScene s, ModelClip clip, ModelTrack t, string[] names, double[][] world)
        {
            var node = s.Nodes[t.Node]; var parent = node.Parent >= 0 ? world[node.Parent] : Mat4.Identity;
            Vec3 Way(Vec3 v) => Mat4.Apply(parent, v) - Mat4.Apply(parent, Vec3.Zero);
            var pivot = Mat4.Apply(world[t.Node], Vec3.Zero);
            if (t.Times.Length < 2) return null;
            string Axis(Vec3 way) { Vec3 a = Fg(pivot), b = Fg(pivot + way.Normalized); return $"  <axis> <x1-m>{N(a.X)}</x1-m> <y1-m>{N(a.Y)}</y1-m> <z1-m>{N(a.Z)}</z1-m> <x2-m>{N(b.X)}</x2-m> <y2-m>{N(b.Y)}</y2-m> <z2-m>{N(b.Z)}</z2-m> </axis>\n"; }

            // How far it is from rest at each moment: turned about one axis, or moved along one line.
            var home = new Vec3(node.Local[12], node.Local[13], node.Local[14]);
            bool slide = t.Path == "translation"; if (!slide && t.Path != "rotation") return null;
            Vec3 axis = Vec3.Zero; var far = new double[t.Times.Length]; double best = 0;
            var back = new Quat(-Rotation(node)[0], -Rotation(node)[1], -Rotation(node)[2], Rotation(node)[3]);
            var turns = t.Values.Select(v => { if (slide) { var m = new Vec3(v[0], v[1], v[2]) - home; return (m, m.Length); } var q = new Quat(v[0], v[1], v[2], v[3]) * back; var n = new Vec3(q.X, q.Y, q.Z); if (q.W < 0) { n = -n; q = new Quat(-q.X, -q.Y, -q.Z, -q.W); } return (n, 2 * Math.Atan2(n.Length, q.W) * 180 / Math.PI); }).ToList();
            foreach (var (way, amount) in turns) if (amount > best && way.Length > 1e-9) { best = amount; axis = way.Normalized; }
            if (best < 1e-4) return "";
            for (int i = 0; i < far.Length; i++) far[i] = turns[i].Item1.Length < 1e-9 ? 0 : turns[i].Item2 * (Vec3.Dot(turns[i].Item1, axis) < 0 ? -1 : 1);

            double most = t.Times.Max();
            if (clip.Name == "Spin" || clip.Name.IndexOf("propeller", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                // Round and round with the engine; the axis is the way the first step turns.
                var first = turns.FirstOrDefault(x => x.Item2 > 1); if (first.Item1.Length < 1e-9) return null;
                return $" <animation>\n  <type>spin</type>\n  <object-name>{names[t.Node]}</object-name>\n  <property>/engines/engine[0]/n2</property>\n  <factor>12</factor>\n{Axis(Way(first.Item1))} </animation>\n";
            }
            if (!Drivers.TryGetValue(clip.Name, out var by)) return null;
            double At(double time)
            {
                if (time <= t.Times[0]) return far[0];
                for (int i = 1; i < far.Length; i++) if (time <= t.Times[i]) return far[i - 1] + (far[i] - far[i - 1]) * (time - t.Times[i - 1]) / Math.Max(1e-9, t.Times[i] - t.Times[i - 1]);
                return far[far.Length - 1];
            }
            var steps = by.stick
                ? new List<(double, double)> { (-1, At(0.75 * most)), (0, At(0)), (1, At(0.25 * most)) }
                : t.Times.Select((x, i) => (by.backwards ? 1 - x / most : x / most, far[i])).OrderBy(x => x.Item1).ToList();
            string table = "  <interpolation>\n" + string.Concat(steps.Select(x => $"   <entry> <ind>{N(x.Item1)}</ind> <dep>{N(x.Item2)}</dep> </entry>\n")) + "  </interpolation>\n";
            return $" <animation>\n  <type>{(slide ? "translate" : "rotate")}</type>\n  <object-name>{names[t.Node]}</object-name>\n  <property>{by.property}</property>\n{table}{Axis(Way(axis))} </animation>\n";
        }

        /// <summary>The turn a node rests at.</summary>
        private static double[] Rotation(ModelNode n)
        {
            var m = n.Local; Vec3 x = new Vec3(m[0], m[1], m[2]).Normalized, y = new Vec3(m[4], m[5], m[6]).Normalized, z = new Vec3(m[8], m[9], m[10]).Normalized;
            double trace = x.X + y.Y + z.Z; double[] q;
            if (trace > 0) { double s = Math.Sqrt(trace + 1) * 2; q = new[] { (y.Z - z.Y) / s, (z.X - x.Z) / s, (x.Y - y.X) / s, s / 4 }; }
            else if (x.X > y.Y && x.X > z.Z) { double s = Math.Sqrt(1 + x.X - y.Y - z.Z) * 2; q = new[] { s / 4, (y.X + x.Y) / s, (z.X + x.Z) / s, (y.Z - z.Y) / s }; }
            else if (y.Y > z.Z) { double s = Math.Sqrt(1 + y.Y - x.X - z.Z) * 2; q = new[] { (y.X + x.Y) / s, s / 4, (z.Y + y.Z) / s, (z.X - x.Z) / s }; }
            else { double s = Math.Sqrt(1 + z.Z - x.X - y.Y) * 2; q = new[] { (z.X + x.Z) / s, (z.Y + y.Z) / s, s / 4, (x.Y - y.X) / s }; }
            return q;
        }
    }
}
