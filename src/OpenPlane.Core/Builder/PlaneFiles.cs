using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using OpenPlane.Core.Design;

namespace OpenPlane.Core.Builder
{
    /// <summary>
    /// The planes that come with OpenPlane as finished plane files, pictures included: src/OpenPlane.Planes holds one for each, named after its
    /// template ("fighter.oplane"). They are in an assembly of their own that the app and the command-line tool bring along. The mod doesn't: it
    /// gets the starter planes as files the tool made, so it never carries them twice. Only what the builder needs is taken from a file (the
    /// builder's data and the pictures); the rest is made anew each time, so a finished plane gets every later improvement like any other.
    /// </summary>
    public static class PlaneFiles
    {
        public const string AssemblyName = "OpenPlane.Planes";

        private sealed class Held
        {
            public Held(string spec, IReadOnlyDictionary<string, byte[]> images) { Spec = spec; Images = images; }
            public string Spec { get; }
            public IReadOnlyDictionary<string, byte[]> Images { get; }
        }

        private static readonly IReadOnlyDictionary<string, byte[]> None = new Dictionary<string, byte[]>();
        private static readonly Lazy<Assembly?> Home = new Lazy<Assembly?>(() =>
        {
            try { return Assembly.Load(AssemblyName); }
            catch (Exception e) when (e is IOException || e is BadImageFormatException) { return null; }
        });
        private static readonly ConcurrentDictionary<string, Lazy<Held?>> Files = new ConcurrentDictionary<string, Lazy<Held?>>(StringComparer.Ordinal);

        /// <summary>The templates that have a finished plane.</summary>
        public static IReadOnlyList<string> Ids => Home.Value?.GetManifestResourceNames()
            .Where(n => n.EndsWith(OplanePackage.Extension, StringComparison.Ordinal)).Select(n => n.Substring(0, n.Length - OplanePackage.Extension.Length))
            .OrderBy(n => n, StringComparer.Ordinal).ToArray() ?? Array.Empty<string>();

        /// <summary>The plane file itself, or null when that template has none.</summary>
        public static Stream? Open(string id) => Home.Value?.GetManifestResourceStream(id + OplanePackage.Extension);

        /// <summary>A fresh copy of the finished plane, or null when that template has none.</summary>
        public static PlaneSpec? Create(string id) => Get(id) is { } held ? OplanePackage.FromJson<PlaneSpec>(held.Spec) : null;

        /// <summary>The pictures the finished plane wears (its paint, decals and layers), by the names its spec gives them.</summary>
        public static IReadOnlyDictionary<string, byte[]> Images(string id) => Get(id)?.Images ?? None;

        private static Held? Get(string id) => Files.GetOrAdd(id, key => new Lazy<Held?>(() =>
        {
            using (var file = Open(key))
            {
                if (file == null) return null;
                var opened = BuilderPackage.Read(file);
                if (!opened.FromBuilderData) throw new InvalidDataException($"The finished plane \"{key}\" can't be opened in the builder: {opened.Note}");
                var images = new Dictionary<string, byte[]>(StringComparer.Ordinal);
                foreach (var p in opened.ReferenceImages) images[p.Key] = p.Value;
                foreach (var p in opened.Contents.DecalImages) images[p.Key] = p.Value;
                return new Held(OplanePackage.ToJson(opened.Spec), images);
            }
        })).Value;
    }
}
