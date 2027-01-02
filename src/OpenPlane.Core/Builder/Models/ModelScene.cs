using System;
using System.Collections.Generic;
using OpenPlane.Core.Math;

namespace OpenPlane.Core.Builder.Models
{
    /// <summary>
    /// A model from another program as it is in its file: parts with names and places, materials, pictures and moving clips,
    /// in the file's own units and axes. Every reader fills one of these; what comes after knows nothing of file formats.
    /// </summary>
    public sealed class ModelScene
    {
        public List<ModelNode> Nodes { get; } = new List<ModelNode>();
        public List<ModelMaterial> Materials { get; } = new List<ModelMaterial>();
        public List<ModelImage> Images { get; } = new List<ModelImage>();
        public List<ModelClip> Clips { get; } = new List<ModelClip>();
        /// <summary>What was left out or changed while reading, in plain words.</summary>
        public List<string> Notes { get; } = new List<string>();
        /// <summary>True when up is Z in the file (.stl from CAD); glTF and .obj are Y up.</summary>
        public bool ZUp { get; set; }
        /// <summary>Where the nose points in the file, when the file says so (+x, -x, +z, -z); null when it doesn't.</summary>
        public string? Forward { get; set; }
        /// <summary>How long one unit is, when the file says so; 0 when it doesn't.</summary>
        public double UnitMetres { get; set; }

        internal void Note(string text) { if (!Notes.Contains(text)) Notes.Add(text); }

        /// <summary>The node's place in the whole model: its own matrix after all its parents'.</summary>
        public double[] World(int node)
        {
            var m = Mat4.Identity;
            for (int n = node, guard = 0; n >= 0 && n < Nodes.Count && guard < 128; n = Nodes[n].Parent, guard++) m = Mat4.Multiply(Nodes[n].Local, m);
            return m;
        }
    }

    /// <summary>A part of the model: a name, its place against its parent (16 numbers, column by column) and perhaps a mesh.</summary>
    public sealed class ModelNode
    {
        public string Name { get; set; } = "";
        /// <summary>The node it hangs on, or -1.</summary>
        public int Parent { get; set; } = -1;
        public double[] Local { get; set; } = Mat4.Identity;
        public ModelMesh? Mesh { get; set; }
        /// <summary>What else OpenPlane writes about it (glTF "extras").</summary>
        public Newtonsoft.Json.Linq.JObject? Extras { get; set; }
    }

    public sealed class ModelMesh
    {
        public List<Vec3> Points { get; set; } = new List<Vec3>();
        /// <summary>Corner indices per face, wound so the outside shows (right-handed, as in the file).</summary>
        public List<int[]> Faces { get; set; } = new List<int[]>();
        /// <summary>Where each corner of each face sits on its picture, from the bottom left (0 to 1); null for a face without.</summary>
        public List<double[][]?>? FaceUvs { get; set; }
        /// <summary>The material of each face, or -1.</summary>
        public List<int> FaceMaterials { get; set; } = new List<int>();

        public void AddFace(int[] corners, double[][]? uvs, int material)
        {
            if (uvs != null && FaceUvs == null) { FaceUvs = new List<double[][]?>(); for (int i = 0; i < Faces.Count; i++) FaceUvs.Add(null); }
            Faces.Add(corners);
            FaceMaterials.Add(material);
            FaceUvs?.Add(uvs);
        }
    }

    public sealed class ModelMaterial
    {
        public string Name { get; set; } = "";
        /// <summary>Red, green, blue (0 to 1, as a painter sees them: sRGB) and how solid it is.</summary>
        public double[] Color { get; set; } = { 0.8, 0.8, 0.8, 1 };
        public double Metallic { get; set; }
        public double Roughness { get; set; } = 0.6;
        /// <summary>Light it gives off by itself (sRGB); all 0 for none.</summary>
        public double[] Glow { get; set; } = { 0, 0, 0 };
        public bool SeeThrough { get; set; }
        /// <summary>Pictures (index into <see cref="ModelScene.Images"/>), or -1.</summary>
        public int ColorImage { get; set; } = -1;
        public int NormalImage { get; set; } = -1;
        public int MetalRoughImage { get; set; } = -1;
        public int GlowImage { get; set; } = -1;
    }

    public sealed class ModelImage
    {
        public string Name { get; set; } = "";
        public byte[] Bytes { get; set; } = Array.Empty<byte>();
    }

    public sealed class ModelClip
    {
        public string Name { get; set; } = "";
        public List<ModelTrack> Tracks { get; } = new List<ModelTrack>();
    }

    /// <summary>One moving value of one node over time: "translation" (3 numbers), "rotation" (a quaternion x, y, z, w) or "scale" (3).</summary>
    public sealed class ModelTrack
    {
        public int Node { get; set; }
        public string Path { get; set; } = "";
        public double[] Times { get; set; } = Array.Empty<double>();
        public double[][] Values { get; set; } = Array.Empty<double[]>();
    }

    /// <summary>4x4 matrices, column by column (as glTF writes them).</summary>
    public static class Mat4
    {
        public static double[] Identity => new double[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };

        public static double[] Multiply(double[] a, double[] b)
        {
            var r = new double[16];
            for (int col = 0; col < 4; col++)
                for (int row = 0; row < 4; row++)
                {
                    double sum = 0;
                    for (int k = 0; k < 4; k++) sum += a[k * 4 + row] * b[col * 4 + k];
                    r[col * 4 + row] = sum;
                }
            return r;
        }

        public static Vec3 Apply(double[] m, Vec3 p) => new Vec3(
            m[0] * p.X + m[4] * p.Y + m[8] * p.Z + m[12],
            m[1] * p.X + m[5] * p.Y + m[9] * p.Z + m[13],
            m[2] * p.X + m[6] * p.Y + m[10] * p.Z + m[14]);

        /// <summary>Under 0 when the matrix mirrors.</summary>
        public static double Det3(double[] m) =>
            m[0] * (m[5] * m[10] - m[9] * m[6]) - m[4] * (m[1] * m[10] - m[9] * m[2]) + m[8] * (m[1] * m[6] - m[5] * m[2]);

        /// <summary>Move, turn (quaternion x, y, z, w) and scale as one matrix.</summary>
        public static double[] Trs(double[] t, double[] r, double[] s)
        {
            double x = r[0], y = r[1], z = r[2], w = r[3], n = System.Math.Sqrt(x * x + y * y + z * z + w * w);
            if (n > 1e-12) { x /= n; y /= n; z /= n; w /= n; } else { x = y = z = 0; w = 1; }
            return new[]
            {
                (1 - 2 * (y * y + z * z)) * s[0], (2 * (x * y + z * w)) * s[0], (2 * (x * z - y * w)) * s[0], 0,
                (2 * (x * y - z * w)) * s[1], (1 - 2 * (x * x + z * z)) * s[1], (2 * (y * z + x * w)) * s[1], 0,
                (2 * (x * z + y * w)) * s[2], (2 * (y * z - x * w)) * s[2], (1 - 2 * (x * x + y * y)) * s[2], 0,
                t[0], t[1], t[2], 1,
            };
        }

        public static bool IsFinite(double[] m) { foreach (var v in m) if (double.IsNaN(v) || double.IsInfinity(v)) return false; return true; }
    }
}
