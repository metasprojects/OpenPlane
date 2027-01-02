using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenPlane.Core.Math;

namespace OpenPlane.Core.Builder.Models
{
    /// <summary>Any model file OpenPlane reads, by its extension (or, without one, by how it starts), as a <see cref="ModelScene"/>.</summary>
    public static class ModelReader
    {
        public static ModelScene Read(byte[] data, string? fileName, Func<string, byte[]?>? neighbour = null)
        {
            if (data == null || data.Length == 0) throw new MeshOpException("That model file is empty.");
            var name = Path.GetFileNameWithoutExtension(fileName ?? "");
            switch (ShapeMesh.KindOf(data, fileName))
            {
                case ".glb": case ".gltf": return GltfReader.Read(data, neighbour);
                case ".fbx": return FbxReader.Read(data, neighbour);
                case ".obj": return ObjReader.Read(data, neighbour);
                case ".stl":
                {
                    var (points, faces) = ShapeMesh.ParseStl(data);
                    var mesh = new ModelMesh { Points = points, Faces = faces, FaceMaterials = Enumerable.Repeat(-1, faces.Count).ToList() };
                    var scene = new ModelScene { ZUp = true };
                    scene.Nodes.Add(new ModelNode { Name = name.Length > 0 ? name : "Model", Mesh = mesh });
                    return scene;
                }
                default: throw ShapeMesh.Unreadable(fileName);
            }
        }

        /// <summary>The whole scene as one mesh, every part in its place, in the file's axes; mirrored parts rewound so they stay outward.</summary>
        public static (List<Vec3> points, List<int[]> faces) Flatten(ModelScene s)
        {
            var points = new List<Vec3>();
            var faces = new List<int[]>();
            for (int n = 0; n < s.Nodes.Count; n++)
            {
                var mesh = s.Nodes[n].Mesh;
                if (mesh == null) continue;
                var world = s.World(n);
                bool mirrored = Mat4.Det3(world) < 0;
                int first = points.Count;
                foreach (var p in mesh.Points) points.Add(Mat4.Apply(world, p));
                foreach (var f in mesh.Faces)
                {
                    var g = f.Select(i => first + i).ToArray();
                    if (mirrored) Array.Reverse(g);
                    faces.Add(g);
                }
            }
            return (points, faces);
        }
    }
}
