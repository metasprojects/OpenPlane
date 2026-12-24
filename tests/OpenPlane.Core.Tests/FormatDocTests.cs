using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using Xunit;

namespace OpenPlane.Core.Tests
{
    /// <summary>docs/FORMAT.md is for people who write other tools: every field in a plane's files has to be in it.</summary>
    public class FormatDocTests
    {
        [Theory]
        [InlineData(typeof(AircraftDesign))]
        [InlineData(typeof(PlaneSpec))]
        [InlineData(typeof(MeshData))]
        public void EveryFieldIsDescribed(Type root)
        {
            var at = new DirectoryInfo(AppContext.BaseDirectory);
            while (at != null && !File.Exists(Path.Combine(at.FullName, "docs", "FORMAT.md"))) at = at.Parent;
            Assert.NotNull(at);
            string doc = File.ReadAllText(Path.Combine(at!.FullName, "docs", "FORMAT.md"));
            var snake = new SnakeCaseNamingStrategy();
            var missing = new List<string>();
            var seen = new HashSet<Type>();
            void Look(Type t)
            {
                t = Nullable.GetUnderlyingType(t) ?? t;
                if (t.IsArray) { Look(t.GetElementType()!); return; }
                if (t.IsGenericType && typeof(IEnumerable).IsAssignableFrom(t)) { foreach (var a in t.GetGenericArguments()) Look(a); return; }
                if (t.Assembly != typeof(AircraftDesign).Assembly || t.IsEnum || t == typeof(DesignStatsResult) || !seen.Add(t)) return;   // ("stats" are never read)
                foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanRead && p.CanWrite && p.GetCustomAttribute<JsonIgnoreAttribute>() == null))
                {
                    string name = p.GetCustomAttribute<JsonPropertyAttribute>()?.PropertyName ?? snake.GetPropertyName(p.Name, false);
                    if (!doc.Contains("\"" + name + "\"") && !doc.Contains("`" + name + "`")) missing.Add(t.Name + "." + name);
                    Look(p.PropertyType);
                }
            }
            Look(root);
            Assert.True(missing.Count == 0, "Not in docs/FORMAT.md: " + string.Join(", ", missing));
        }

        [Fact]
        public void StockPlanesGoByTheSameNamesEverywhere()
        {
            var at = new DirectoryInfo(AppContext.BaseDirectory);
            while (at != null && !File.Exists(Path.Combine(at.FullName, "docs", "FORMAT.md"))) at = at.Parent;
            string page = File.ReadAllText(Path.Combine(at!.FullName, "src", "OpenPlane.App", "wwwroot", "js", "ui.js"));
            foreach (var key in DonorPicker.StockKeys.Concat(new[] { "AttackHelo1", "UtilityHelo1" }))
            {
                Assert.NotEqual(key, DonorPicker.NameOf(key));
                Assert.Contains($"{key}: '{DonorPicker.NameOf(key)} (", page);
            }
        }
    }
}
