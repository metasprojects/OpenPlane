using System.Collections.Generic;
using OpenPlane.Core.Design;

namespace OpenPlane.Core.Builder
{
    /// <summary>
    /// What the game's own stores look like hanging there, for the builder's view: a pod of 19 rockets and a drop tank. The nose points along +z, the
    /// middle of the length is the origin and the lugs stand on top. Only a picture: in the game the pod or tank picked in the loadout hangs there.
    /// </summary>
    public static class StoreMesh
    {
        public static readonly string[] Kinds = { WeaponKinds.Rockets, WeaponKinds.Tank };
        private const int Skin = 0, Lip = 1, Plate = 2, Bore = 3, Mark = 4;

        /// <summary>How thick it is, in metres: half of it hangs below its pylon's foot and half above the middle.</summary>
        public static double Diameter(string kind) => kind == WeaponKinds.Tank ? 0.50 : 0.41;

        public static List<MaterialDef> Materials(string kind)
        {
            MaterialDef Of(string name, double r, double g, double b, double metal, double smooth) => new MaterialDef { Name = name, Kind = MaterialDef.Paint, Color = new[] { r, g, b, 1 }, Metallic = metal, Smoothness = smooth };
            return new List<MaterialDef> { Of("Store", 0.36, 0.37, 0.33, 0.1, 0.38), Of("Worn metal", 0.42, 0.42, 0.41, 0.75, 0.5), Of("Dark plate", 0.13, 0.13, 0.13, 0.5, 0.35), Of("Bore", 0.02, 0.02, 0.02, 0, 0.1), Of("Yellow", 0.74, 0.56, 0.10, 0, 0.35) };
        }

        /// <summary>Null for a kind that has no picture.</summary>
        public static MeshData? Build(string kind) => kind == WeaponKinds.Rockets ? Pod() : kind == WeaponKinds.Tank ? Tank() : null;

        private static MeshData Pod()
        {
            const double R = 0.205, front = 0.83, back = -0.83; const int sides = 40;
            var b = new SolidMesh(Plate);
            // The shell: in over its front edge, along the barrel with two raised bands at the lugs, and drawn in at the back.
            b.Wall(new List<(double, double, int)>
            {
                (front - 0.05, R - 0.014, Lip), (front, R - 0.010, Lip), (front, R, Skin), (front - 0.10, R, Mark), (front - 0.125, R, Skin),
                (0.27, R, Skin), (0.265, R + 0.005, Skin), (0.205, R + 0.005, Skin), (0.20, R, Skin), (-0.20, R, Skin), (-0.205, R + 0.005, Skin), (-0.265, R + 0.005, Skin), (-0.27, R, Skin),
                (-0.62, R, Skin), (-0.72, R * 0.985, Skin), (back, R * 0.93, Lip), (back, R * 0.90, Lip), (back + 0.03, R * 0.90, Lip),
            }, sides);
            b.Face(front - 0.05, R - 0.014, true, Plate, sides); b.Face(back + 0.03, R * 0.90, false, Plate, sides);
            // One tube in the middle, six round it and twelve round those: a rim, and a dark bore behind it. Behind, each tube's nozzle.
            var tube = new SolidMesh(Plate); tube.Wall(new List<(double, double, int)> { (front - 0.045, 0.0285, Bore), (front - 0.018, 0.0285, Lip), (front - 0.018, 0.0345, Lip), (front - 0.05, 0.0345, Lip) }, 16); tube.Face(front - 0.045, 0.0285, true, Bore, 16);
            tube.Wall(new List<(double, double, int)> { (back + 0.03, 0.030, Plate), (back + 0.008, 0.026, Plate), (back + 0.008, 0.019, Bore), (back + 0.028, 0.014, Bore) }, 12); tube.Face(back + 0.028, 0.014, false, Bore, 12);
            b.Add(tube, 0, 0);
            foreach (var (n, at, turn) in new[] { (6, 0.0760, 0.0), (12, 0.1490, 15.0) })
                for (int i = 0; i < n; i++) { double a = (turn + 360.0 * i / n) * System.Math.PI / 180; b.Add(tube, at * System.Math.Cos(a), at * System.Math.Sin(a)); }
            b.Box(0, R + 0.012, 0.235, 0.05, 0.05, 0.05, Lip); b.Box(0, R + 0.012, -0.235, 0.05, 0.05, 0.05, Lip); b.Box(0, R + 0.004, 0, 0.07, 0.03, 0.34, Skin);
            return b.ToMesh("Rocket pod");
        }

        private static MeshData Tank()
        {
            const double R = 0.25, L = 2.9; var b = new SolidMesh(Skin); var rings = new List<(double z, double r, int mat)>();
            for (int i = 1; i <= 9; i++) { double t = i / 9.0; rings.Add((L / 2 - 0.85 * t, R * System.Math.Pow(1 - (1 - t) * (1 - t), 0.62), Skin)); }
            foreach (double z in new[] { 0.42, -0.34 }) { rings.Add((z + 0.02, R, Skin)); rings.Add((z + 0.017, R + 0.005, Lip)); rings.Add((z - 0.017, R + 0.005, Skin)); rings.Add((z - 0.02, R, Skin)); }
            for (int i = 1; i <= 9; i++) { double t = i / 9.0; rings.Add((-0.45 - (L / 2 - 0.45) * t, R * (1 - 0.90 * System.Math.Pow(t, 1.9)), Skin)); }
            b.Lathe(rings, 32);
            foreach (double a in new[] { 0.0, 180.0, 270.0 }) b.Fin(a, -0.98, 0.40, 0.24, 42, R * 0.45, R * 1.28, 0.014, Skin);
            b.Box(0, R + 0.012, 0.235, 0.05, 0.05, 0.05, Lip); b.Box(0, R + 0.012, -0.235, 0.05, 0.05, 0.05, Lip);
            return b.ToMesh("Drop tank");
        }
    }
}
