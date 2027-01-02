using System;
using System.Collections.Generic;
using OpenPlane.Core.Design;
using UnityEngine;

namespace OpenPlane.Mod
{
    /// <summary>
    /// A material's own pictures (from a model made in another program) on the game's lit shader: its colours, its bumps, how
    /// metallic and shiny it is, and what glows. They come with the plane's file and lie where the mesh's own places put them.
    /// </summary>
    internal static class MaterialPictures
    {
        public static void Lay(Material m, MaterialDef def, Color c, IReadOnlyDictionary<string, byte[]>? images)
        {
            if (images == null) return;
            if (m.HasProperty("_BaseMap") && Load(images, def.Picture, false) is Texture2D colours)
            {
                Set(m, "_BaseMap", Done(colours));
                DesignVisuals.MaterialFactory.SetColor(m, new Color(c.r, c.g, c.b, 1));
            }
            if (m.HasProperty("_BumpMap") && Load(images, def.NormalPicture, true) is Texture2D bumps)
            {
                // The shader reads a bump map's x from alpha times red and its y from green, however it is packed.
                Repack(bumps, p => new Color32(255, p.g, 255, p.r));
                Set(m, "_BumpMap", Done(bumps));
                if (m.HasProperty("_BumpScale")) m.SetFloat("_BumpScale", 1f);
                m.EnableKeyword("_NORMALMAP");
            }
            if (m.HasProperty("_MetallicGlossMap") && Load(images, def.MetalPicture, true) is Texture2D metal)
            {
                // In the file blue is metal and green is roughness; the shader wants metal in red and shine in alpha.
                float metallic = (float)def.Metallic, rough = 1f - (float)def.Smoothness;
                Repack(metal, p => { byte v = (byte)Mathf.RoundToInt(p.b * metallic); return new Color32(v, v, v, (byte)Mathf.RoundToInt(255 - p.g * rough)); });
                Set(m, "_MetallicGlossMap", Done(metal));
                m.EnableKeyword("_METALLICSPECGLOSSMAP");
                if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 1f);
            }
            if (m.HasProperty("_EmissionMap") && Load(images, def.GlowPicture, false) is Texture2D glow)
            {
                Set(m, "_EmissionMap", Done(glow));
                if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", Color.white * 2f);
                m.EnableKeyword("_EMISSION");
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            }
        }

        /// <summary>The bumps and the shine of the paint (AircraftDesign.PaintRelief) on the material its sheet is drawn with. False when the picture can't be used.</summary>
        public static bool Relief(Material m, string? name, IReadOnlyDictionary<string, byte[]>? images, MaterialDef paint)
        {
            if (images == null || !m.HasProperty("_BumpMap") || !m.HasProperty("_MetallicGlossMap") || Load(images, name, true) is not Texture2D bumps) return false;
            var px = bumps.GetPixels32(); int w = bumps.width, h = bumps.height;
            var look = new Color32[256];
            for (int b = 0; b < 256; b++)
            {
                var (metal, smooth) = OpenPlane.Core.Skin.PaintShine.At(b, paint.Metallic, paint.Smoothness);
                byte v = (byte)Mathf.RoundToInt(255 * Mathf.Clamp01((float)metal)); look[b] = new Color32(v, v, v, (byte)Mathf.RoundToInt(255 * Mathf.Clamp01((float)smooth)));
            }
            var shine = new Texture2D(w, h, TextureFormat.RGBA32, true, true) { name = "OpenPlane paint shine", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
            var into = new Color32[px.Length];
            for (int i = 0; i < px.Length; i++) into[i] = look[px[i].b];
            shine.SetPixels32(into); shine.Apply(true, false);
            Repack(bumps, p => new Color32(255, p.g, 255, p.r));
            bumps.wrapMode = TextureWrapMode.Clamp;
            m.SetTexture("_BumpMap", Done(bumps)); m.EnableKeyword("_NORMALMAP");
            if (m.HasProperty("_BumpScale")) m.SetFloat("_BumpScale", 1f);
            m.SetTexture("_MetallicGlossMap", Done(shine)); m.EnableKeyword("_METALLICSPECGLOSSMAP");
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 1f);
            return true;
        }

        private static void Set(Material m, string slot, Texture2D t)
        {
            m.SetTexture(slot, t);
            m.SetTextureScale(slot, Vector2.one);
            m.SetTextureOffset(slot, Vector2.zero);
        }

        private static Texture2D? Load(IReadOnlyDictionary<string, byte[]> images, string? name, bool numbers)
        {
            if (name == null || !images.TryGetValue(name, out var bytes)) return null;
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, true, numbers) { name = "OpenPlane picture " + name };
            try { if (ImageConversion.LoadImage(t, bytes, false)) { t.wrapMode = TextureWrapMode.Repeat; t.filterMode = FilterMode.Trilinear; t.anisoLevel = 8; return t; } }
            catch (Exception e) { Plugin.Log.LogWarning($"picture {name}: {e.Message}"); }
            UnityEngine.Object.Destroy(t);
            return null;
        }

        private static void Repack(Texture2D t, Func<Color32, Color32> to)
        {
            // (A JPEG comes in without alpha, and these need it.)
            var px = t.GetPixels32();
            for (int i = 0; i < px.Length; i++) px[i] = to(px[i]);
            if (t.format != TextureFormat.RGBA32) t.Reinitialize(t.width, t.height, TextureFormat.RGBA32, true);
            t.SetPixels32(px);
            t.Apply(true, false);
        }

        /// <summary>Packed small for the graphics card (its size has to go in fours for that) and let go from memory.</summary>
        private static Texture2D Done(Texture2D t)
        {
            if (t.width % 4 == 0 && t.height % 4 == 0) t.Compress(false);
            t.Apply(false, true);
            return t;
        }
    }
}
