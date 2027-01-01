#if RWT_RT
using System;
using System.IO;
using System.Reflection;
using HarmonyLib;
using KMHPatch.Diagnostics;

namespace KMHPatch.Patches
{
    // The repairs for RWT itself are bound to its newer types, so they sit in their own assembly inside this one.
    internal static class KmhRwtFixes
    {
        internal const string Resource = "KMHPatch.RwtFixes.dll", Marker = "rwt.clientfixes", HarmonyId = "knappe.kmh.rwtfixes";
        internal static readonly Version First = new Version(26, 11, 21, 1), Newest = new Version(26, 12, 31, 1);
        internal static string Said { get; private set; } = "";

        internal static bool Fits(string rwt) => Version.TryParse(rwt, out Version v) && v >= First && v <= Newest;

        internal static void TryApply()
        {
            string rwt = AccessTools.Field(AccessTools.TypeByName("RTShared.Misc.CommonValues"), "ExecutableVersion")?.GetRawConstantValue() as string;
            if (!Fits(rwt)) { KmhLog.Info($"RWT fixes: written for RWT {First} to {Newest}; this is {rwt ?? "unknown"}, so RWT runs as it is."); return; }
            // Handed out on its own before this release; whichever is there first stays.
            if (AppDomain.CurrentDomain.GetData(Marker) != null) { KmhLog.Info("RWT fixes: already active from another mod."); return; }
            AppDomain.CurrentDomain.SetData(Marker, "1");
            try
            {
                Assembly fixes;
                using (Stream s = typeof(KmhRwtFixes).Assembly.GetManifestResourceStream(Resource) ?? throw new FileNotFoundException(Resource))
                using (var m = new MemoryStream()) { s.CopyTo(m); fixes = Assembly.Load(m.ToArray()); }
                fixes.GetType("KMHPatch.RwtFixes.Fixes").GetMethod("Install").Invoke(null, new object[] { (Action<string>)(s => { Said = s; KmhLog.Info("RWT fixes: " + s); }) });
            }
            catch (Exception ex) { KmhLog.Warn($"RWT fixes: could not be started, so RWT runs as it is ({(ex.InnerException ?? ex).Message})."); }
        }
    }
}
#endif
