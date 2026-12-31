using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using KMH.Sdk.Client;
using KMHPatch.Diagnostics;
using Verse;

namespace KMHPatch.Extensibility
{
    // Client extensions are ordinary RimWorld mods, so they are already in the AppDomain by the Mod ctor.
    internal static class ExtensionLoader
    {
        private static readonly List<LoadedExtension> _loaded = new List<LoadedExtension>();
        public static IReadOnlyList<LoadedExtension> Loaded => _loaded;

        // Handed out on their own before this release; run beside the built-in ones they would do everything twice.
        internal static readonly string[] BuiltIn = { "RwtSaveFix", "RwtJoinFix", "RwtClientFixes" };

        public static void DiscoverAndLoad()
        {
            try
            {
                Assembly self = typeof(ExtensionLoader).Assembly;
                Assembly sdk  = typeof(IKmhClientExtension).Assembly;
                string sdkName = sdk.GetName().Name;

                int candidateCount = 0;
                foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (asm == self || asm == sdk)                       continue;
                    if (asm.IsDynamic || asm.GlobalAssemblyCache)        continue;
                    if (Array.IndexOf(BuiltIn, asm.GetName().Name) >= 0)
                    {
                        KmhLog.Info($"Extensions: '{asm.GetName().Name}' is part of Colony Nexus now and was left out.");
                        continue;
                    }

                    // Skips GetTypes() on the ~150 assemblies a typical load carries.
                    bool refsSdk = false;
                    try
                    {
                        foreach (AssemblyName n in asm.GetReferencedAssemblies())
                        {
                            if (n.Name == sdkName) { refsSdk = true; break; }
                        }
                    }
                    catch { continue; }
                    if (!refsSdk) continue;
                    candidateCount++;

                    TryLoadFromAssembly(asm);
                }

                KmhLog.Info($"Extensions: scanned {candidateCount} candidate assembly/ies, loaded {_loaded.Count}.");
            }
            catch (Exception ex)
            {
                KmhLog.Error("Extension discovery threw", ex);
            }
        }

        public static void ShutdownAll()
        {
            foreach (LoadedExtension ext in _loaded)
            {
                try { ext.Instance.Shutdown(); }
                catch (Exception ex)
                {
                    KmhLog.Warn($"Extension '{ext.Name}' Shutdown threw: {ex.Message}");
                }
            }
        }

        private static void TryLoadFromAssembly(Assembly asm)
        {
            Type[] types;
            try { types = asm.GetTypes(); }
            catch (ReflectionTypeLoadException ex)
            {
                KmhLog.Warn($"Extensions: type load failure in '{asm.GetName().Name}':");
                foreach (Exception inner in ex.LoaderExceptions.Take(3))
                    KmhLog.Warn($"  - {inner.Message}");
                types = ex.Types.Where(t => t != null).ToArray();
            }
            catch (Exception ex)
            {
                KmhLog.Warn($"Extensions: GetTypes failed for '{asm.GetName().Name}': {ex.Message}");
                return;
            }

            foreach (Type t in types)
            {
                if (t == null || t.IsAbstract || t.IsInterface) continue;
                if (!typeof(IKmhClientExtension).IsAssignableFrom(t)) continue;
                TryInstantiate(t, asm);
            }
        }

        // Everything the extension runs is inside the try: a throwing getter must not stop discovery of the rest.
        internal static void TryInstantiate(Type type, Assembly asm)
        {
            string name = type.FullName, version = "0.0.0";
            try
            {
                var instance = (IKmhClientExtension)Activator.CreateInstance(type);
                if (!string.IsNullOrWhiteSpace(instance.Name)) name = instance.Name;
                if (!string.IsNullOrWhiteSpace(instance.Version)) version = instance.Version;

                var host = new KmhClientHost(name);
                instance.Register(host);
                host.CommitRegistrations();

                _loaded.Add(new LoadedExtension { Name = name, Instance = instance });
                KmhLog.Info($"Extensions: loaded '{name}' v{version} (from {asm.GetName().Name})");
            }
            catch (Exception ex)
            {
                // A warning: the extension failed, not Colony Nexus, and the error-report offer is for the latter.
                KmhLog.Warn($"Extensions: '{name}' v{version} from '{asm.GetName().Name}' failed to load - disabled: {ex}");
            }
        }
    }

    internal sealed class LoadedExtension
    {
        public string              Name     { get; set; }
        public IKmhClientExtension Instance { get; set; }
    }
}
