using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using OpenPlane.Core.Skin;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenPlane.Mod
{
    /// <summary>
    /// What is painted on a plane, in the builder or in Flyout: one picture for the whole plane, laid just off the skin by each
    /// piece's own places on it, with the skin's panel lines and rivets over it.
    /// </summary>
    internal static partial class PlaneBuilder
    {
        private const float PaintLift = 0.003f, LinesLift = 0.0045f;

        /// <summary>
        /// Panel lines, rivets and dirt for painted skin: see-through black that darkens the paint under it, drawn right after it
        /// (the sprite shader does exactly that, and nothing of the game's haze or light is added a second time). Null for a smooth skin.
        /// </summary>
        private static Material? PaintLines(AircraftDesign design)
        {
            var def = DesignMaterials.PaintOf(design);
            var tile = SkinTextures.Get(DesignMaterials.SkinOf(design, def), DesignMaterials.WearOf(design));
            var shader = tile == null ? null : Shader.Find("Sprites/Default");
            if (tile == null || shader == null) return null;
            return new Material(shader) { name = "OpenPlane paint lines", mainTexture = SkinTextures.LinesOf(tile), color = Color.black, renderQueue = 2460 };
        }

        private static void DrawPaint(AircraftDesign design, Transform visual, Transform cabin, IReadOnlyDictionary<string, Transform> pivots, Material skin, List<string> notes)
        {
            if (design.PaintSheet == null) return;
            if (_decalImages == null || !_decalImages.TryGetValue(design.PaintSheet, out var bytes)) { notes.Add("paint: the picture isn't in the plane's file"); return; }
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = "OpenPlane paint" };
            if (!ImageConversion.LoadImage(tex, bytes, false)) { UnityEngine.Object.Destroy(tex); notes.Add("paint: the picture can't be read"); return; }
            tex.wrapMode = TextureWrapMode.Clamp; tex.anisoLevel = 8;
            tex.Compress(true);
            tex.Apply(false, true);
            var material = DecalMaterial(tex, 1, skin, out var shader);
            var gloss = DesignMaterials.PaintOf(design);
            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", (float)gloss.Smoothness);
            if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", (float)gloss.Metallic);
            bool relief = design.PaintRelief != null && MaterialPictures.Relief(material, design.PaintRelief, _decalImages, gloss);
            var lines = PaintLines(design);
            if (_drawn != null) { _drawn.Paint = material; _drawn.PaintLines = lines; }
            int tris = 0;
            List<MeshRenderer> Draw(string name, PaintBuilder made, Transform under, bool shadows)
            {
                tris += made.T.Count / 3;
                return PaintLayers(name, made, under, material, lines, shadows);
            }
            Draw("body", PaintOn(DesignVisuals.LastSkin.Where(m => m.Role != MeshData.Interior), Vector3.zero), visual, true);
            Draw("cockpit", PaintOn(DesignVisuals.LastSkin.Where(m => m.Role == MeshData.Interior), Vector3.zero), cabin, false);
            for (int bi = 0; bi < DesignVisuals.LastBays.Count; bi++)
                foreach (var (side, door) in new[] { ("L", DesignVisuals.LastBays[bi].Left), ("R", DesignVisuals.LastBays[bi].Right) })
                    if (pivots.TryGetValue($"bay{bi}{side}", out var pivot)) Draw($"bay door {bi}{side}", PaintOn(door, -pivot.localPosition), pivot, true);
            for (int i = 0; i < DesignVisuals.LastMovers.Count; i++)
                if (pivots.TryGetValue($"part{DesignVisuals.LastMoverIndex[i]}", out var own))
                {
                    var at = DesignVisuals.LastMovers[i].Motion!.Pivot;
                    Draw($"moving part {i}", PaintOn(new[] { DesignVisuals.LastMovers[i] }, -new Vector3((float)at[0], (float)at[1], (float)at[2])), own, true);
                }
            foreach (var piece in DesignVisuals.LastWingCovers.Where(x => x.mesh.Uvs != null).GroupBy(x => x.key))
            {
                Transform? pivot = null;
                if (piece.Key.Length > 0 && !pivots.TryGetValue(piece.Key, out pivot)) continue;
                var layers = Draw(piece.Key.Length > 0 ? "model " + piece.Key : "wing models", PaintOn(piece.Select(x => x.mesh), pivot != null ? -visual.InverseTransformPoint(pivot.position) : Vector3.zero), pivot != null ? pivot : visual, true);
                if (pivot == null && _drawn != null) _drawn.Wings.AddRange(layers);
            }
            foreach (var piece in DesignVisuals.LastWingPaint.GroupBy(x => x.key))
            {
                Transform? pivot = null;
                if (piece.Key.Length > 0 && !pivots.TryGetValue(piece.Key, out pivot)) continue;
                var layers = Draw(piece.Key.Length > 0 ? "surface " + piece.Key : "wings", PaintOn(piece.Select(x => (x.mesh, x.paint)), pivot != null ? -visual.InverseTransformPoint(pivot.position) : Vector3.zero), pivot ?? visual, true);
                // On an airframe of its own the fixed wings are drawn piece by piece instead (BuildOwnAirframe).
                if (pivot == null && _drawn != null) _drawn.Wings.AddRange(layers);
            }
            notes.Add($"paint: {tris} triangles, {tex.width} x {tex.height} picture, shader {shader}{(relief ? ", bumps and shine" : "")}{(lines != null ? ", panel lines over it" : "")}");
            if (tris > 0) Change("Its paint is on its skin: colours, camouflage, markings and lettering.");
        }

        /// <summary>A painted piece: its paint, and the panel lines over it.</summary>
        private static List<MeshRenderer> PaintLayers(string name, PaintBuilder made, Transform under, Material paint, Material? lines, bool shadows)
        {
            var layers = new List<MeshRenderer>();
            if (made.Build(name) is Mesh mesh) layers.Add(PaintLayer(name, mesh, under, paint, shadows));
            if (lines != null && made.BuildLines(name) is Mesh over) layers.Add(PaintLayer(name + " lines", over, under, lines, false));
            return layers;
        }

        private static MeshRenderer PaintLayer(string name, Mesh mesh, Transform under, Material material, bool shadows)
        {
            var go = new GameObject("OpenPlane Paint " + name);
            go.transform.SetParent(under, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = material;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = shadows;
            return mr;
        }

        private sealed class PaintBuilder
        {
            public readonly List<Vector3> V = new List<Vector3>(), N = new List<Vector3>();
            public readonly List<Vector2> Uv = new List<Vector2>();
            public readonly List<int> T = new List<int>();
            /// <summary>The panel lines over it: their places are metres along the skin, not places on the sheet.</summary>
            private readonly List<Vector3> _lv = new List<Vector3>();
            private readonly List<Vector2> _luv = new List<Vector2>();

            public void Line(Vector3 p, Vector3 normal, Vector2 metres) { _lv.Add(p + normal * LinesLift); _luv.Add(metres / (float)SkinTexture.TileM); }

            public Mesh? BuildLines(string name)
            {
                if (_lv.Count == 0) return null;
                var mesh = new Mesh { name = $"paint {name} lines (OpenPlane)" };
                if (_lv.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
                mesh.SetVertices(_lv); mesh.SetUVs(0, _luv); mesh.SetTriangles(Enumerable.Range(0, _lv.Count).ToList(), 0);
                mesh.SetColors(Enumerable.Repeat(new Color32(255, 255, 255, 255), _lv.Count).ToList());
                mesh.RecalculateBounds();
                return mesh;
            }

            public Mesh? Build(string name)
            {
                if (T.Count == 0) return null;
                var mesh = new Mesh { name = $"paint {name} (OpenPlane)" };
                if (V.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
                mesh.SetVertices(V); mesh.SetNormals(N); mesh.SetUVs(0, Uv); mesh.SetTriangles(T, 0);
                mesh.RecalculateTangents(); mesh.RecalculateBounds();
                return mesh;
            }
        }

        /// <summary>The painted skin of wing pieces, a hair outside it.</summary>
        private static PaintBuilder PaintOn(IEnumerable<(SkinMesh mesh, PaintPatch paint)> pieces, Vector3 shift)
        {
            var b = new PaintBuilder();
            foreach (var (m, paint) in pieces)
            {
                var index = new Dictionary<int, int>();
                for (int i = 0; i + 2 < m.Triangles.Count; i += 3)
                {
                    // The closing faces of a piece take the colour of the edge they close.
                    float side = m.Places[m.Triangles[i] * 3 + 2];
                    bool top = side == SkinMesh.End ? paint.Top != null : side > 0;
                    if (side == 0 || (top ? paint.Top : paint.Under) == null) continue;
                    for (int k = 0; k < 3; k++)
                    {
                        int c = m.Triangles[i + k];
                        var n = new Vector3(m.Normals[c * 3], m.Normals[c * 3 + 1], m.Normals[c * 3 + 2]);
                        var p = new Vector3(m.Positions[c * 3], m.Positions[c * 3 + 1], m.Positions[c * 3 + 2]) + shift;
                        if (!index.TryGetValue(c, out int at))
                        {
                            index[c] = at = b.V.Count;
                            var uv = paint.At(m.Places[c * 3], m.Places[c * 3 + 1], top)!.Value;
                            b.V.Add(p + n * PaintLift); b.N.Add(n); b.Uv.Add(new Vector2((float)uv.u, (float)uv.v));
                        }
                        b.T.Add(at);
                        b.Line(p, n, new Vector2(m.Uvs[c * 2], m.Uvs[c * 2 + 1]));
                    }
                }
            }
            return b;
        }

        /// <summary>The painted triangles of some bodies as one mesh, a hair outside them.</summary>
        private static PaintBuilder PaintOn(IEnumerable<MeshData> meshes, Vector3 shift)
        {
            var b = new PaintBuilder();
            foreach (var m in meshes)
            {
                if (m.Uvs == null || m.Uvs.Length != m.Vertices.Length / 3 * 2) continue;
                // Smooth directions from all the mesh's triangles round a corner, corners at the same place taken together.
                var sum = new Dictionary<(int, int, int), Vector3>();
                Vector3 P(int i) => new Vector3(m.Vertices[i * 3], m.Vertices[i * 3 + 1], m.Vertices[i * 3 + 2]);
                (int, int, int) At(Vector3 p) => (Mathf.RoundToInt(p.x * 2000), Mathf.RoundToInt(p.y * 2000), Mathf.RoundToInt(p.z * 2000));
                var painted = new List<int>();
                bool plain = DesignVisuals.IsPlain(m);
                for (int i = 0; i + 2 < m.Triangles.Length; i += 3)
                {
                    int a = m.Triangles[i], c = m.Triangles[i + 1], d = m.Triangles[i + 2];
                    var face = Vector3.Cross(P(c) - P(a), P(d) - P(a));
                    foreach (int k in new[] { a, c, d }) { var key = At(P(k)); sum.TryGetValue(key, out var s); sum[key] = s + face; }
                    if (m.Uvs[a * 2] >= 0 && m.Uvs[c * 2] >= 0 && m.Uvs[d * 2] >= 0) painted.Add(i);
                }
                var index = new Dictionary<int, int>();
                foreach (int i in painted)
                {
                    var face = Vector3.Cross(P(m.Triangles[i + 1]) - P(m.Triangles[i]), P(m.Triangles[i + 2]) - P(m.Triangles[i]));
                    for (int k = 0; k < 3; k++)
                    {
                        int c = m.Triangles[i + k];
                        var p = P(c); var normal = DesignVisuals.Facing(sum[At(p)], Vector3.up);
                        if (!index.TryGetValue(c, out int at))
                        {
                            index[c] = at = b.V.Count;
                            b.V.Add(p + shift + normal * PaintLift); b.N.Add(normal); b.Uv.Add(new Vector2(m.Uvs[c * 2], m.Uvs[c * 2 + 1]));
                        }
                        b.T.Add(at);
                        if (!plain) b.Line(p + shift, normal, DesignVisuals.SkinPlace(p, face));
                    }
                }
            }
            return b;
        }
    }
}
