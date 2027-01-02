using System;
using System.IO;
using System.Linq;
using OpenPlane.Core.Design;
using Xunit;

namespace OpenPlane.Core.Tests
{
    /// <summary>Planes that a mod manager put into the plugins folder.</summary>
    public class PluginPlanesTests
    {
        [Fact]
        public void PlanesInTheirOwnFoldersAreFoundAndTheStartersBesideTheModAreNot()
        {
            string root = Path.Combine(Path.GetTempPath(), "op-plugins-" + Guid.NewGuid().ToString("N")), mod = Path.Combine(root, "com.meta.openplane");
            try
            {
                foreach (var f in new[] { "com.meta.openplane/OP-1 Wren.oplane", "com.meta.openplane/OpenPlane.dll", "com.meta.openplane.shrike/OP-6 Shrike.oplane", "pack/planes/Other.oplane", "pack/readme.txt" })
                { var p = Path.Combine(root, f); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllText(p, "x"); }
                string[] Names(string? own) => PluginPlanes.In(root, own).Select(f => Path.GetFileName(f)).OrderBy(n => n, StringComparer.Ordinal).ToArray();
                Assert.Equal(new[] { "OP-6 Shrike.oplane", "Other.oplane" }, Names(mod));
                Assert.Equal(new[] { "OP-6 Shrike.oplane", "Other.oplane" }, Names(mod + Path.DirectorySeparatorChar));
                Assert.Equal(3, Names(null).Length);
                Assert.Empty(PluginPlanes.In(Path.Combine(root, "none"), mod));
            }
            finally { Directory.Delete(root, true); }
        }
    }
}
