using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;

namespace OpenPlane.Core.Builder
{
    /// <summary>
    /// The modelled parts of a cockpit, placed from the pilot's eye (metres): panel and glare shield, screens' bezels with their
    /// keys, dial plates with screws, side consoles full of switches, seat, pedals. Parts of the same thing in the same material
    /// make one shape, so a whole cockpit is about a dozen items in the parts list.
    /// </summary>
    internal sealed class CockpitFittings
    {
        public const string Grey = "cockpit", Black = "ck-black", Fabric = "ck-fabric", Strap = "ck-strap", Yellow = "ck-yellow", Red = "ck-red", Metal = "ck-metal", White = "ck-white";

        private static readonly Dictionary<string, (string name, double r, double g, double b, double metal, double smooth)> Colours =
            new Dictionary<string, (string, double, double, double, double, double)>
            {
                [Grey] = ("Cockpit grey", 0.17, 0.18, 0.19, 0.1, 0.35),
                [Black] = ("Panel black", 0.05, 0.05, 0.055, 0.05, 0.25),
                [Fabric] = ("Seat cushion", 0.19, 0.20, 0.145, 0, 0.12),
                [Strap] = ("Harness webbing", 0.40, 0.37, 0.28, 0, 0.15),
                [Yellow] = ("Warning yellow", 0.80, 0.58, 0.04, 0, 0.4),
                [Red] = ("Guard red", 0.52, 0.05, 0.04, 0, 0.45),
                [Metal] = ("Bare metal", 0.52, 0.53, 0.55, 0.85, 0.6),
                [White] = ("Switch grey", 0.62, 0.63, 0.62, 0.1, 0.45),
            };

        private readonly PlaneSpec _s;
        private readonly double[] _eye;
        private readonly List<(string id, string name, string material, KitMesh mesh)> _parts = new List<(string, string, string, KitMesh)>();

        public CockpitFittings(PlaneSpec s, double[] eye) { _s = s; _eye = eye; }

        private KitMesh Part(string id, string name, string material)
        {
            var had = _parts.FirstOrDefault(p => p.id == id);
            if (had.mesh != null) return had.mesh;
            var m = new KitMesh();
            _parts.Add((id, name, material, m));
            return m;
        }

        /// <summary>Puts everything made so far in the plane, with the materials it uses.</summary>
        public void Finish(string idPrefix)
        {
            foreach (var (id, name, material, mesh) in _parts)
            {
                if (mesh.IsEmpty) continue;
                if (!_s.Materials.Any(m => m.Id == material))
                {
                    var c = Colours[material];
                    _s.Materials.Add(new MaterialDef { Id = material, Name = c.name, Color = new[] { c.r, c.g, c.b, 1.0 }, Metallic = c.metal, Smoothness = c.smooth });
                }
                _s.Shapes.Add(mesh.ToShape(idPrefix + id, name, _eye, material));
            }
        }

        // ------------------------------------------------------------------ the panel

        private Dictionary<string, int> _before = new Dictionary<string, int>();
        private int _dials;

        /// <summary>The panel starts here: everything up to <see cref="EndPanel"/> belongs to it.</summary>
        public void BeginPanel() { _before = _parts.ToDictionary(p => p.id, p => p.mesh.Count); _dials = _s.Instruments.Count; }

        /// <summary>Makes the panel, its dials and screens smaller together (<paramref name="k"/> of their size), hung from the glare shield.</summary>
        public void EndPanel(double k, double top, double face)
        {
            if (k >= 0.999) return;
            foreach (var (id, _, _, mesh) in _parts)
                mesh.Move(_before.TryGetValue(id, out int from) ? from : 0, p => new Math.Vec3(p.X * k, top + (p.Y - top) * k, face + (p.Z - face) * k));
            for (int i = _dials; i < _s.Instruments.Count; i++)
            {
                var ins = _s.Instruments[i]; var p = ins.Position;
                ins.Position = new[] { _eye[0] + (p[0] - _eye[0]) * k, _eye[1] + top + (p[1] - _eye[1] - top) * k, _eye[2] + face + (p[2] - _eye[2] - face) * k };
                ins.Size = System.Math.Max(0.01, ins.Size * k);   // (the least a file may hold)
            }
        }

        /// <summary>Everything <paramref name="make"/> puts in goes this far to the side: the place of a second pilot next to the first.</summary>
        public void Beside(double dx, System.Action make)
        {
            var before = _parts.ToDictionary(p => p.id, p => p.mesh.Count); int dials = _s.Instruments.Count;
            make();
            foreach (var (id, _, _, mesh) in _parts)
                mesh.Move(before.TryGetValue(id, out int from) ? from : 0, p => new Math.Vec3(p.X + dx, p.Y, p.Z));
            for (int i = dials; i < _s.Instruments.Count; i++) _s.Instruments[i].Position[0] += dx;
        }

        private static double Arch(double x, double half) => -0.055 * System.Math.Pow(System.Math.Abs(x) / half, 2.2);

        /// <summary>The instrument board, its top following the glare shield's arch, and the glare shield over it.</summary>
        /// <param name="top">The glare shield's top at its lip.</param>
        /// <param name="face">Where the board's face is (forward of the eye).</param>
        /// <param name="level">Straight across, as low as an arched one is at its ends: the piece that joins two of those.</param>
        public void Board(double top, double bottom, double face, double half, string material, bool level = false)
        {
            double Bend(double x, double to) => Arch(level ? to : x, to);
            Part("panel", "Instrument panel", material)
                .Across(new[] { new[] { top - 0.035, face }, new[] { top - 0.035, face + 0.05 }, new[] { bottom, face + 0.05 }, new[] { bottom, face } }, half, 16, (k, x) => k < 2 ? Bend(x, half) : 0);
            // It falls away ahead of the pilot, so it doesn't stand between them and the runway.
            double lip = face - 0.125;
            Part("glare", "Glare shield", Black)
                .Across(new[] { new[] { top - 0.036, lip + 0.008 }, new[] { top - 0.006, lip }, new[] { top, lip + 0.012 }, new[] { top - 0.045, face + 0.17 }, new[] { top - 0.075, face + 0.17 } }, half + 0.012, 16, (k, x) => Bend(x, half + 0.012));
        }

        private KitMesh Trim => Part("fittings", "Panel fittings", Grey);
        private KitMesh Keys => Part("keys", "Keys and switches", White);
        private KitMesh Dark => Part("plates", "Switch plates", Black);
        private KitMesh Steel => Part("metal", "Screws and metal parts", Metal);
        private KitMesh Guard => Part("guards", "Switch guards", Red);

        /// <summary>A screen's raised bezel with keys all round it (the screen itself is <paramref name="size"/> wide and three quarters as high).</summary>
        public void Bezel(double x, double y, double face, double size)
        {
            double w = size / 2 + 0.002, h = size * 0.375 + 0.002, z = face - 0.004;
            var t = Trim;
            t.Box(x, y + h + 0.012, z, 2 * w + 0.028, 0.024, 0.022, 0.003).Box(x, y - h - 0.012, z, 2 * w + 0.028, 0.024, 0.022, 0.003);
            t.Box(x - w - 0.007, y, z, 0.014, 2 * h, 0.022, 0.003).Box(x + w + 0.007, y, z, 0.014, 2 * h, 0.022, 0.003);
            for (int i = -2; i <= 2; i++)
                foreach (int s in new[] { -1, 1 })
                {
                    Keys.Box(x + i * size * 0.17, y + s * (h + 0.012), z - 0.0125, 0.013, 0.009, 0.005, 0.0012);
                    if (i > -2) Keys.Box(x + s * (w + 0.007), y + (i - 0.5) * size * 0.16, z - 0.0125, 0.007, 0.013, 0.005, 0.0012);
                }
            // Brightness and contrast knobs in the lower corners.
            foreach (int s in new[] { -1, 1 }) Dark.Round(x + s * (w + 0.004), y - h - 0.012, z - 0.016, 0.0065, 0.012, 'z', sides: 10);
        }

        /// <summary>The plate a round dial sits in, with a screw in each corner.</summary>
        public void DialPlate(double x, double y, double face, double size)
        {
            double half = size * 0.62;
            Dark.Box(x, y, face - 0.0005, 2 * half, 2 * half, 0.007, 0.0025);
            foreach (int sx in new[] { -1, 1 })
                foreach (int sy in new[] { -1, 1 })
                    Steel.Round(x + sx * half * 0.86, y + sy * half * 0.86, face - 0.005, 0.0028, 0.003, 'z', sides: 6);
        }

        /// <summary>The keypad under the head-up display: a small readout, number keys and a knob at each end.</summary>
        public void UpFrontPanel(double y, double z)
        {
            Trim.Box(0, y, z, 0.20, 0.056, 0.05, 0.004);
            double f = z - 0.026;
            Dark.Box(0, y + 0.015, f, 0.13, 0.015, 0.004, 0.001);
            for (int r = 0; r < 2; r++)
                for (int c = 0; c < 8; c++) Keys.Box(-0.0595 + c * 0.017, y - 0.003 - r * 0.0135, f - 0.001, 0.0125, 0.010, 0.005, 0.0012);
            foreach (int s in new[] { -1, 1 }) Dark.Round(s * 0.083, y - 0.002, f - 0.006, 0.0095, 0.016, 'z', 0.008, 12);
        }

        /// <summary>The head-up display's foot, let into the glare shield so the pilot sees over it, and the two struts that hold its glass.</summary>
        public void HudStand(double glassY, double glassZ, double width, double shieldTop)
        {
            double half = width / 2, low = System.Math.Min(glassY - width * 0.4 - 0.015, shieldTop - 0.009);
            Dark.Box(0, shieldTop - 0.026, glassZ + 0.035, width * 0.72, 0.034, 0.11, 0.006);
            Steel.Round(0, shieldTop - 0.007, glassZ + 0.045, width * 0.27, 0.006, 'y', sides: 20);
            foreach (int s in new[] { -1, 1 })
                Trim.Box(s * (half + 0.004), (glassY + width * 0.36 + low) / 2, glassZ, 0.006, glassY + width * 0.36 - low + 0.02, 0.022, 0.0015);
        }

        /// <summary>A small plate with rows of breakers, toggles or keys, for the ends of the panel.</summary>
        public void PanelSwitches(double x, double y, double face, double w, double h, int columns, int rows, bool toggles)
        {
            Dark.Box(x, y, face - 0.0005, w, h, 0.007, 0.002);
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < columns; c++)
                {
                    double px = x + (columns == 1 ? 0 : (c / (columns - 1.0) - 0.5) * (w - 0.022)), py = y + (rows == 1 ? 0 : (0.5 - r / (rows - 1.0)) * (h - 0.026));
                    if (toggles) { Steel.Round(px, py, face - 0.005, 0.0045, 0.004, 'z', sides: 8); Keys.Round(px, py + 0.004, face - 0.013, 0.0016, 0.016, 'z', 0.0024, 6, tilt: 25); }
                    else Keys.Round(px, py, face - 0.007, 0.0042, 0.009, 'z', sides: 8);
                }
        }

        // ------------------------------------------------------------------ the consoles

        /// <summary>A console beside the seat, its top covered in plates of knobs, switches and keys.</summary>
        /// <param name="kinds">The plates, front to back: k knobs, t toggles, n number keys, g guarded switches, s the lever's slot, a an armrest, - a blank.</param>
        public void Console(double x, double top, double width, double front, double back, string kinds)
        {
            var body = Part("console", "Side consoles", Grey);
            body.Box(x, top - 0.09, (front + back) / 2, width, 0.18, front - back, 0.008);
            double step = (front - back - 0.02) / kinds.Length;
            for (int i = 0; i < kinds.Length; i++)
            {
                double z = front - 0.01 - step * (i + 0.5), y = top + 0.0025, w = width - 0.022, l = step - 0.006;
                Dark.Box(x, y, z, w, 0.006, l, 0.002);
                foreach (int sx in new[] { -1, 1 })
                    foreach (int sz in new[] { -1, 1 }) Steel.Round(x + sx * (w / 2 - 0.007), y + 0.0035, z + sz * (l / 2 - 0.007), 0.0028, 0.002, 'y', sides: 6);
                y += 0.003;
                switch (kinds[i])
                {
                    case 'k':
                        foreach (int s in new[] { -1, 0, 1 })
                        {
                            Trim.Round(x + s * w * 0.29, y + 0.003, z + l * 0.16, 0.0145, 0.006, 'y', 0.013, 14);
                            Dark.Round(x + s * w * 0.29, y + 0.012, z + l * 0.16, 0.0105, 0.016, 'y', 0.009, 12);
                            Keys.Box(x + s * w * 0.29, y + 0.0205, z + l * 0.16 + 0.004, 0.0018, 0.0015, 0.009);
                            Keys.Box(x + s * w * 0.29, y + 0.002, z - l * 0.27, 0.014, 0.004, 0.009, 0.001);
                        }
                        break;
                    case 't':
                        for (int r = 0; r < 2; r++)
                            for (int c = 0; c < 4; c++)
                            {
                                double px = x + (c - 1.5) * w * 0.22, pz = z + (0.5 - r) * l * 0.44;
                                Steel.Round(px, y + 0.002, pz, 0.0052, 0.004, 'y', sides: 8);
                                Keys.Round(px, y + 0.011, pz, 0.0017, 0.017, 'y', 0.0027, 6, tilt: (c + r) % 3 == 0 ? -22 : 22);
                            }
                        break;
                    case 'n':
                        Trim.Box(x, y + 0.004, z + l * 0.3, w * 0.7, 0.008, l * 0.22, 0.002);
                        for (int r = 0; r < 3; r++)
                            for (int c = 0; c < 5; c++) Keys.Box(x + (c - 2) * w * 0.165, y + 0.003, z + l * (0.06 - r * 0.17), w * 0.125, 0.006, l * 0.12, 0.0012);
                        break;
                    case 'g':
                        foreach (int s in new[] { -1, 1 })
                        {
                            Guard.Box(x + s * w * 0.24, y + 0.010, z + l * 0.12, 0.020, 0.018, 0.036, 0.003);
                            Steel.Round(x + s * w * 0.24, y + 0.004, z - l * 0.28, 0.007, 0.008, 'y', sides: 10);
                        }
                        Dark.Round(x, y + 0.010, z, 0.016, 0.020, 'y', 0.013, 14);
                        break;
                    case 's':
                        // The slot a lever runs in, between two rails.
                        foreach (int s in new[] { -1, 1 }) Trim.Box(x + s * 0.014, y + 0.004, z, 0.008, 0.010, l * 0.96, 0.002);
                        for (int c = 0; c < 4; c++) Keys.Box(x + w * 0.33, y + 0.002, z + (c - 1.5) * l * 0.2, 0.012, 0.004, 0.007, 0.001);
                        break;
                    case 'a':
                        Trim.Box(x, y + 0.016, z, 0.05, 0.032, l * 0.85, 0.006);
                        Part("cushions", "Seat cushions", Fabric).Box(x, y + 0.040, z, 0.07, 0.022, l * 0.98, 0.008);
                        break;
                }
            }
        }

        /// <summary>The pedestal between the pilot's legs: two air vents and a few knobs.</summary>
        public void Pedestal(double y, double face, double w, double h)
        {
            Part("console", "Side consoles", Grey).Box(0, y, face + 0.06, w, h, 0.12, 0.008);
            foreach (int s in new[] { -1, 1 })
            {
                Dark.Round(s * w * 0.27, y + h * 0.27, face - 0.004, 0.022, 0.012, 'z', sides: 16);
                for (int i = -1; i <= 1; i++) Trim.Box(s * w * 0.27, y + h * 0.27 + i * 0.011, face - 0.011, 0.036, 0.003, 0.004);
                Dark.Round(s * w * 0.27, y - h * 0.08, face - 0.008, 0.010, 0.016, 'z', 0.0085, 12);
            }
            for (int c = 0; c < 4; c++) Keys.Box((c - 1.5) * w * 0.2, y - h * 0.32, face - 0.002, w * 0.13, 0.012, 0.006, 0.0015);
        }

        // ------------------------------------------------------------------ seat and pedals

        /// <summary>The pilot's seat, leaning back <paramref name="lean"/> degrees; an ejection seat has rails, headbox, tubes and the yellow handle.</summary>
        public void Seat(double lean, bool ejection)
        {
            var shell = Part("seat", ejection ? "Ejection seat" : "Seat", Black);
            var soft = Part("cushions", "Seat cushions", Fabric);
            var webbing = Part("harness", "Harness", Strap);
            double t = -lean, sin = System.Math.Sin(lean * System.Math.PI / 180), cos = System.Math.Cos(lean * System.Math.PI / 180);
            // Along the seat back: up from the hip (0, -0.80, -0.27) and out of it, towards the pilot.
            (double y, double z) Back(double up, double toPilot) => (-0.80 + up * cos + toPilot * sin, -0.27 - up * sin + toPilot * cos);
            void Slab(KitMesh m, double x, double up, double toPilot, double w, double h, double thick, double bevel)
            { var p = Back(up, toPilot); m.Box(x, p.y, p.z, w, h, thick, bevel, t); }

            Slab(shell, 0, 0.33, -0.03, 0.43, 0.70, 0.05, 0.012);
            foreach (int s in new[] { -1, 1 }) Slab(shell, s * 0.215, 0.36, 0.015, 0.03, 0.56, 0.09, 0.008);
            Slab(soft, 0, 0.17, 0.018, 0.35, 0.25, 0.05, 0.016);
            Slab(soft, 0, 0.44, 0.014, 0.33, 0.27, 0.045, 0.016);
            Slab(shell, 0, 0.745, 0.0, ejection ? 0.30 : 0.24, 0.20, 0.10, 0.018);
            Slab(soft, 0, 0.745, 0.058, 0.20, 0.15, 0.022, 0.009);
            // Pan, its raised sides and the cushion.
            shell.Box(0, -0.885, -0.09, 0.43, 0.10, 0.44, 0.012, 4);
            foreach (int s in new[] { -1, 1 }) shell.Box(s * 0.215, -0.815, -0.10, 0.035, 0.15, 0.42, 0.010, 4);
            soft.Box(0, -0.818, -0.075, 0.36, 0.055, 0.40, 0.018, 5);
            // Shoulder straps over the back cushions, lap straps and the round buckle.
            foreach (int s in new[] { -1, 1 })
            {
                Slab(webbing, s * 0.075, 0.42, 0.043, 0.042, 0.42, 0.006, 0);
                webbing.Box(s * 0.105, -0.775, -0.12, 0.155, 0.005, 0.042, 0, 5, s * 12);
                Steel.Box(s * 0.075, Back(0.27, 0.05).y, Back(0.27, 0.05).z, 0.05, 0.022, 0.006, 0.002, t);
            }
            Steel.Round(0, -0.777, -0.115, 0.026, 0.016, 'y', 0.022, 16, 5);
            if (!ejection) return;
            foreach (int s in new[] { -1, 1 })
            {
                var lo = Back(-0.12, -0.085); var hi = Back(0.92, -0.085);
                Trim.Tube(0.016, 6, new[] { s * 0.13, lo.y, lo.z }, new[] { s * 0.13, hi.y, hi.z });
                var a = Back(0.30, -0.075); var b = Back(0.80, -0.075);
                Steel.Tube(0.024, 12, new[] { s * 0.185, a.y, a.z }, new[] { s * 0.185, b.y, b.z });
                // The canopy breakers standing up at each side of the headbox.
                var c = Back(0.80, 0.0); var d = Back(0.90, 0.0);
                Steel.Tube(0.008, 6, new[] { s * 0.13, c.y, c.z }, new[] { s * 0.13, d.y, d.z });
            }
            Slab(shell, 0, 0.80, -0.075, 0.27, 0.17, 0.07, 0.012);
            // The ejection handle between the knees, and the arming lever.
            var pull = Part("handles", "Warning handles", Yellow);
            pull.Tube(0.0075, 8, new[] { -0.045, -0.80, 0.125 }, new[] { -0.05, -0.735, 0.13 }, new[] { -0.02, -0.712, 0.13 }, new[] { 0.02, -0.712, 0.13 }, new[] { 0.05, -0.735, 0.13 }, new[] { 0.045, -0.80, 0.125 });
            pull.Box(-0.232, -0.735, 0.03, 0.012, 0.018, 0.09, 0.004);
        }

        /// <summary>Rudder pedals with toe brakes, on their arms.</summary>
        public void Pedals(double y, double z)
        {
            var m = Part("pedals", "Rudder pedals", Metal);
            foreach (int s in new[] { -1, 1 })
            {
                m.Box(s * 0.12, y, z, 0.085, 0.125, 0.014, 0.004, 28);
                for (int i = -2; i <= 2; i++) Dark.Box(s * 0.12, y + i * 0.022, z - 0.009 + i * 0.0115, 0.075, 0.006, 0.006, 0, 28);
                m.Box(s * 0.12, y - 0.065, z - 0.055, 0.085, 0.012, 0.06, 0.003);
                m.Tube(0.010, 8, new[] { s * 0.12, y - 0.04, z + 0.01 }, new[] { s * 0.12, y + 0.10, z + 0.10 }, new[] { s * 0.05, y + 0.12, z + 0.11 });
            }
        }

        /// <summary>Pipes and wiring along the side walls, a grab handle and the canopy's lever.</summary>
        public void WallLines(double x, double y, double front, double back, bool canopyLever)
        {
            var hoses = Part("hoses", "Hoses and wiring", Black);
            foreach (int s in new[] { -1, 1 })
            {
                hoses.Tube(0.007, 6, new[] { s * x, y, front }, new[] { s * x, y + 0.01, (front + back) / 2 }, new[] { s * x, y - 0.03, back });
                hoses.Tube(0.0045, 6, new[] { s * (x - 0.004), y - 0.022, front }, new[] { s * (x - 0.004), y - 0.012, (front + back) / 2 }, new[] { s * (x - 0.004), y - 0.052, back });
                for (int i = 0; i < 4; i++) Steel.Box(s * x, y - 0.012 + (i == 3 ? -0.012 : 0.0), front + (back - front) * (i + 0.5) / 4, 0.008, 0.044, 0.012, 0.002);
            }
            // The pilot's air hose, from the left console to the harness.
            hoses.Tube(0.0125, 8, new[] { -x + 0.07, -0.60, -0.16 }, new[] { -0.26, -0.55, -0.15 }, new[] { -0.17, -0.545, -0.19 }, new[] { -0.09, -0.56, -0.235 });
            if (canopyLever)
                Part("handles", "Warning handles", Yellow).Tube(0.0065, 8, new[] { -x + 0.01, y + 0.03, front - 0.10 }, new[] { -x + 0.045, y + 0.035, front - 0.12 }, new[] { -x + 0.045, y + 0.035, front - 0.21 }, new[] { -x + 0.01, y + 0.03, front - 0.23 });
        }
    }
}
