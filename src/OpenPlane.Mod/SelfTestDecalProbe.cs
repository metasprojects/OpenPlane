using System;
using System.Linq;
using UnityEngine;

namespace OpenPlane.Mod
{
    internal sealed partial class SelfTest
    {
        /// <summary>
        /// For decals (pictures on a plane's paint, planned for 0.2): writes which shaders the game has, and which of its
        /// loaded materials are transparent or alpha-clipped with a texture slot, so a decal material can copy one whose
        /// shader variant the game ships (URP strips the variants a game doesn't use). Logging only; changes nothing.
        /// </summary>
        private void ProbeDecalShaders()
        {
            try
            {
                foreach (var name in new[]
                {
                    "Universal Render Pipeline/Lit", "Universal Render Pipeline/Unlit", "Universal Render Pipeline/Simple Lit",
                    "Universal Render Pipeline/Particles/Unlit", "Shader Graphs/Decal", "Sprites/Default", "UI/Default",
                })
                {
                    var s = Shader.Find(name);
                    Line($"[decal probe] shader \"{name}\": {(s == null ? "missing" : s.isSupported ? "found" : "found, not supported")}");
                }
                var slots = new[] { "_BaseMap", "_MainTex", "_Cutoff", "_Surface", "_Blend", "_ZWrite", "_Cull", "_BaseColor" };
                var groups = Resources.FindObjectsOfTypeAll<Material>()
                    .Where(m => m != null && m.shader != null)
                    .GroupBy(m => (shader: m.shader.name, transparentQueue: m.renderQueue >= 2450, clip: m.IsKeywordEnabled("_ALPHATEST_ON"),
                                   transparent: m.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT")))
                    .OrderByDescending(g => g.Count())
                    .Take(40);
                foreach (var g in groups)
                {
                    var m = g.First();
                    Line($"[decal probe] {g.Key.shader} x{g.Count()}: queue {m.renderQueue}, alpha clip {g.Key.clip}, transparent {g.Key.transparent}, " +
                         $"slots {string.Join(",", slots.Where(m.HasProperty))}, e.g. \"{m.name}\", keywords {string.Join(" ", m.shaderKeywords.Take(8))}");
                }
            }
            catch (Exception e) { Line("[decal probe] failed: " + e.Message); }
        }
    }
}
