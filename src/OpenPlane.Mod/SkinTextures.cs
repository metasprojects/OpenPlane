using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using OpenPlane.Core.Skin;
using UnityEngine;

namespace OpenPlane.Mod
{
    /// <summary>
    /// Skin detail for the planes' paint: the tile OpenPlane.Core draws (panel lines, rivets, hatches, wear) as textures for
    /// the game's own lit shader. A tile takes a second or two to draw, so it is drawn on another thread; the textures are
    /// plain until it is done, and shared by every plane with the same style and wear.
    /// </summary>
    internal static class SkinTextures
    {
        internal sealed class Tile
        {
            public string Style = "";
            public int Wear;
            public Texture2D Shade = null!, Normal = null!;
            /// <summary>The shade as see-through black, for laying panel lines and rivets over paint; made when first asked for.</summary>
            public Texture2D? Lines;
            public byte[]? Dark;
            /// <summary>Metal (red) and shine (alpha) for each tenth of metalness asked for.</summary>
            public readonly Dictionary<int, Texture2D> Metal = new Dictionary<int, Texture2D>();
            public Task<SkinTexture?>? Job;
            public byte[]? Shine;
            public int Size;
        }

        private const int Size = 2048;
        private static readonly Dictionary<string, Tile> _tiles = new Dictionary<string, Tile>();

        /// <summary>The tile for a style and wear, or null for a smooth skin.</summary>
        public static Tile? Get(string style, int wear)
        {
            if (style == SkinTexture.Smooth || !SkinTexture.IsStyle(style)) return null;
            string id = $"{style}|{wear}";
            if (_tiles.TryGetValue(id, out var t) && t.Shade != null) return t;
            t = new Tile { Style = style, Wear = wear, Size = Size };
            byte level = (byte)(SkinTexture.Level * 255);
            t.Shade = Plain($"OpenPlane skin {id}", TextureFormat.RGB24, false, new Color32(level, level, level, 255));
            t.Normal = Plain($"OpenPlane skin {id} bumps", TextureFormat.RGBA32, true, new Color32(255, 128, 255, 128));
            t.Job = Task.Run(() => SkinTexture.Make(style, wear, Size));
            _tiles[id] = t;
            Pump.Ensure();
            return t;
        }

        /// <summary>The metal and shine map for paint this metallic (the shader takes metalness from the map when it has one).</summary>
        public static Texture2D MetalMap(Tile t, double metallic)
        {
            int m = Mathf.Clamp(Mathf.RoundToInt((float)metallic * 10), 0, 10);
            if (t.Metal.TryGetValue(m, out var tex) && tex != null) return tex;
            byte v = (byte)(m * 255 / 10), s = (byte)(SkinTexture.ShineLevel * 255);
            tex = Plain($"OpenPlane skin {t.Style}|{t.Wear} metal {m}", TextureFormat.RGBA32, true, new Color32(v, v, v, s), Size / 2);
            t.Metal[m] = tex;
            if (t.Shine != null) FillMetal(t, m, tex);
            return tex;
        }

        /// <summary>The tile's panel lines, rivets and wear as see-through black (see <see cref="Tile.Lines"/>).</summary>
        public static Texture2D LinesOf(Tile t)
        {
            if (t.Lines != null) return t.Lines;
            t.Lines = Plain($"OpenPlane skin {t.Style}|{t.Wear} lines", TextureFormat.RGBA32, true, new Color32(0, 0, 0, 0));
            if (t.Dark != null) FillLines(t);
            return t.Lines;
        }

        private static void FillLines(Tile t)
        {
            var px = new byte[t.Dark!.Length * 4];
            for (int i = 0; i < t.Dark.Length; i++) px[i * 4 + 3] = t.Dark[i];
            t.Lines!.SetPixelData(px, 0);
            t.Lines.Apply(true, false);
            t.Lines.Compress(true);
        }

        private static Texture2D Plain(string name, TextureFormat format, bool linear, Color32 c, int size = Size)
        {
            var t = new Texture2D(size, size, format, true, linear) { name = name, wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 8 };
            int bytes = format == TextureFormat.RGB24 ? 3 : 4;
            var px = new byte[size * size * bytes];
            for (int i = 0; i < px.Length; i += bytes) { px[i] = c.r; px[i + 1] = c.g; px[i + 2] = c.b; if (bytes == 4) px[i + 3] = c.a; }
            t.SetPixelData(px, 0);
            t.Apply(true, false);
            return t;
        }

        private static void FillMetal(Tile t, int metal, Texture2D tex)
        {
            int n = t.Size, half = n / 2;
            byte v = (byte)(metal * 255 / 10);
            var px = new byte[half * half * 4];
            for (int y = 0; y < half; y++)
                for (int x = 0; x < half; x++)
                {
                    int a = (y * 2 * n) + x * 2, o = (y * half + x) * 4;
                    px[o] = px[o + 1] = px[o + 2] = v;
                    px[o + 3] = (byte)((t.Shine![a] + t.Shine[a + 1] + t.Shine[a + n] + t.Shine[a + n + 1] + 2) / 4);
                }
            tex.SetPixelData(px, 0);
            tex.Apply(true, false);
            tex.Compress(true);
        }

        /// <summary>Puts finished tiles into their textures, one a frame.</summary>
        private static bool Step()
        {
            bool waiting = false;
            foreach (var t in _tiles.Values)
            {
                if (t.Job == null) continue;
                if (!t.Job.IsCompleted) { waiting = true; continue; }
                var job = t.Job;
                t.Job = null;
                try
                {
                    var s = job.Result;
                    if (s == null || t.Shade == null || t.Normal == null) continue;
                    int n = s.Size * s.Size;
                    t.Shade.SetPixelData(s.Shade, 0);
                    t.Shade.Apply(true, false);
                    t.Shade.Compress(true);
                    // The shader reads a bump map's x from alpha times red and its y from green, however it is packed.
                    var nm = new byte[n * 4];
                    for (int i = 0; i < n; i++) { nm[i * 4] = 255; nm[i * 4 + 1] = s.Normal[i * 3 + 1]; nm[i * 4 + 2] = 255; nm[i * 4 + 3] = s.Normal[i * 3]; }
                    t.Normal.SetPixelData(nm, 0);
                    t.Normal.Apply(true, false);
                    t.Normal.Compress(true);
                    t.Dark = s.Dark();
                    if (t.Lines != null) FillLines(t);
                    t.Shine = s.Shine;
                    foreach (var kv in t.Metal) if (kv.Value != null) FillMetal(t, kv.Key, kv.Value);
                    Plugin.Log.LogInfo($"Skin detail ready: {t.Style}, wear {t.Wear}.");
                }
                catch (Exception e) { Plugin.Log.LogWarning($"Skin detail {t.Style} failed, planes stay plain: {(e.InnerException ?? e).Message}"); }
                return true;
            }
            return waiting;
        }

        private sealed class Pump : MonoBehaviour
        {
            private static Pump? _it;
            public static void Ensure()
            {
                if (_it != null) return;
                var go = new GameObject("OpenPlane Skin Textures") { hideFlags = HideFlags.HideAndDontSave };
                DontDestroyOnLoad(go);
                _it = go.AddComponent<Pump>();
            }

            private void Update()
            {
                if (Step()) return;
                _it = null;
                Destroy(gameObject);
            }
        }
    }
}
