using System;
using KMHPatch.Diagnostics;
using Verse;

namespace KMHPatch.Features.Enforcement
{
    // RimWorld names settings Mod_<FolderName>_<Handle>.xml; FolderName is the Workshop id for Steam mods.
    internal static class EnforcementMods
    {
        internal static ModContentPack OwnerOf(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return null;
            try
            {
                ModContentPack best = null;
                foreach (ModContentPack m in LoadedModManager.RunningModsListForReading)
                    if (Better(fileName, m?.FolderName, best?.FolderName)) best = m;
                return best;
            }
            catch (Exception ex) { KmhLog.Warn($"Settings owner lookup failed: {ex.Message}"); return null; }
        }

        // The longest matching folder owns the file, or a mod "Foo" claims "Foo_Bar"'s settings.
        // Compared in place: built as "Mod_" + folder + "_", it allocated per running mod for every file asked about.
        internal static bool Better(string fileName, string folder, string best)
            => !string.IsNullOrEmpty(folder) && fileName.Length >= folder.Length + 5
            && fileName.StartsWith("Mod_", StringComparison.OrdinalIgnoreCase)
            && string.Compare(fileName, 4, folder, 0, folder.Length, StringComparison.OrdinalIgnoreCase) == 0
            && fileName[4 + folder.Length] == '_'
            && (best == null || folder.Length > best.Length);

        // A file belongs to a folder it is named after, unless a running mod with a longer matching folder claims it.
        internal static bool Owns(string folderName, string fileName)
        {
            if (!Better(fileName ?? "", folderName, null)) return false;
            ModContentPack owner = OwnerOf(fileName);
            return owner == null || owner.FolderName.Length <= folderName.Length;
        }

        public static bool IsSafeModConfigFile(string fileName) => EnforcementCache.IsSafeMod(OwnerOf(fileName));
    }
}
