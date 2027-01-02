using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace OpenPlane.Core.Builder.Models
{
    /// <summary>
    /// The files a model names (its data, its materials, its pictures). Only plain names inside the model's own folder count:
    /// a model from the internet can't make OpenPlane open anything else.
    /// </summary>
    public static class NeighbourFiles
    {
        public const long MaxFile = 64L << 20, MaxAll = 256L << 20;

        /// <summary>A plain name inside the folder ("textures/body.png"), or null for anything that could lead out of it.</summary>
        public static string? Plain(string? name)
        {
            if (string.IsNullOrWhiteSpace(name) || name!.Length > 400 || name.IndexOf(':') >= 0 || name.Any(c => c < ' ')) return null;
            var parts = name.Replace('\\', '/').Split('/').Where(p => p != ".").ToList();
            if (parts.Count == 0 || parts.Any(p => p.Length == 0 || p.Trim(' ', '.').Length == 0)) return null;   // (.., an empty one from a leading slash, or only dots)
            return string.Join("/", parts);
        }

        /// <summary>Files in a folder on this computer.</summary>
        public static Func<string, byte[]?> In(string folder)
        {
            var root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            long used = 0;
            return name =>
            {
                if (Plain(name) is not string plain) return null;
                var full = Path.GetFullPath(Path.Combine(root, plain));
                if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return null;
                try
                {
                    var info = new FileInfo(full);
                    if (!info.Exists || info.Length > MaxFile || used + info.Length > MaxAll) return null;
                    used += info.Length;
                    return File.ReadAllBytes(full);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return null; }
            };
        }

        /// <summary>Files the player picked together with the model: by their path, else by the file name alone when only one has it.</summary>
        public static Func<string, byte[]?> Of(IReadOnlyDictionary<string, byte[]> files) => name =>
        {
            if (Plain(name) is not string plain) return null;
            var same = files.Where(f => string.Equals(f.Key.Replace('\\', '/'), plain, StringComparison.OrdinalIgnoreCase)).ToList();
            if (same.Count == 0)
            {
                string Leaf(string p) => p.Substring(p.Replace('\\', '/').LastIndexOf('/') + 1);
                same = files.Where(f => string.Equals(Leaf(f.Key), Leaf(plain), StringComparison.OrdinalIgnoreCase)).ToList();
            }
            return same.Count == 1 ? same[0].Value : null;
        };
    }
}
