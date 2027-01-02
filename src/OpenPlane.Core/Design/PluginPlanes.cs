using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace OpenPlane.Core.Design
{
    /// <summary>
    /// Planes a mod manager installed: each in its own folder under the game's plugins folder. The files right beside the OpenPlane mod itself are left out;
    /// those are the starter planes, which the mod only offers.
    /// </summary>
    public static class PluginPlanes
    {
        public static List<string> In(string plugins, string? modFolder)
        {
            if (!Directory.Exists(plugins)) return new List<string>();
            string Full(string p) => Path.GetFullPath(p).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string? own = string.IsNullOrEmpty(modFolder) ? null : Full(modFolder!);
            return Directory.GetFiles(Full(plugins), "*" + OplanePackage.Extension, SearchOption.AllDirectories)
                .Where(f => own == null || !string.Equals(Full(Path.GetDirectoryName(f)!), own, StringComparison.OrdinalIgnoreCase)).ToList();
        }
    }
}
