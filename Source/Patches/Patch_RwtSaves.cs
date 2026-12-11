using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using HarmonyLib;
using KMHPatch.Diagnostics;
using RimWorld;
using Verse;

namespace KMHPatch.Patches
{
    // RWT replaces this computer's copy of the colony with the server's without comparing them, saves nothing when a new
    // colony is settled or a site worker comes back, and its "Connection lost. Save game?" Yes runs after the game is gone.
    internal static class Patch_RwtSaves
    {
        internal const int BackupsKept = 3;
        private static PropertyInfo _localPath, _saveName;
        private static MethodInfo _toMenu;
        [ThreadStatic] private static string _backup;
        [ThreadStatic] private static long _localTicks;
        private static string _pendingLetter, _nameAtDrop;
        internal static bool Applied { get; private set; }

        public static void TryApply(Harmony harmony)
        {
            try
            {
                string ns = RwtCompat.ClientNsRoot;
                Type saves = Features.Treasury.KmhSaveNow.RwtType();
                Type settlements = RwtCompat.ResolveType(ns, "PM_Settlements", ns + ".PacketManagers.PM_Settlements");
                Type sites = RwtCompat.ResolveType(ns, "PM_Sites", ns + ".PacketManagers.PM_Sites");
                Type disconnect = RwtCompat.ResolveType(ns, "DisconnectionManager", ns + ".Managers.DisconnectionManager");
                _localPath = saves == null ? null : AccessTools.Property(saves, "SaveFilePath");
                _saveName = Features.Treasury.KmhSaveNow.SaveNameOn(saves);
                _toMenu = disconnect == null ? null : AccessTools.Method(disconnect, "DisconnectToMenu");
                int hooked = 0;
                hooked += Hook(harmony, saves == null ? null : AccessTools.Method(saves, "OnSaveReceived"), nameof(BeforeServerCopy), nameof(AfterServerCopy));
                hooked += Hook(harmony, settlements == null ? null : AccessTools.Method(settlements, "SendNewPlayerSettlement"), null, nameof(AfterSettle));
                MethodInfo retrieve = sites?.GetNestedTypes(BindingFlags.NonPublic | BindingFlags.Public)
                    .SelectMany(t => t.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly))
                    .FirstOrDefault(m => m.Name.StartsWith("<RequestRetrieveWorker>", StringComparison.Ordinal));
                hooked += Hook(harmony, retrieve, null, nameof(AfterWorkerBack));
                MethodInfo yes = disconnect?.GetNestedTypes(BindingFlags.NonPublic | BindingFlags.Public)
                    .SelectMany(t => t.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    .FirstOrDefault(m => m.Name == "<HandleDisconnect>b__0_0");
                hooked += _toMenu == null || _saveName == null || yes == null ? 0 : Hook(harmony, yes, nameof(SaveBeforeMenu), null);
                if (yes != null) Hook(harmony, AccessTools.Method(disconnect, "HandleDisconnect"), nameof(RememberName), null);
                Applied = hooked > 0;
                KmhLog.Info($"Saves: this computer's copy is kept when the server's replaces it, new colonies and returning site workers are saved, and \"Save game? Yes\" saves before leaving ({hooked} of 4 hooks).");
            }
            catch (Exception ex) { KmhLog.Warn($"Saves setup threw: {ex.Message}"); }
        }

        private static int Hook(Harmony harmony, MethodBase target, string prefix, string postfix)
        {
            if (target == null) return 0;
            try
            {
                harmony.Patch(target,
                    prefix: prefix == null ? null : new HarmonyMethod(typeof(Patch_RwtSaves).GetMethod(prefix, BindingFlags.NonPublic | BindingFlags.Static)),
                    postfix: postfix == null ? null : new HarmonyMethod(typeof(Patch_RwtSaves).GetMethod(postfix, BindingFlags.NonPublic | BindingFlags.Static)));
                return 1;
            }
            catch (Exception ex) { KmhLog.Warn($"Saves: could not hook {target.Name} ({ex.Message})."); return 0; }
        }

        internal static string BackupFolder => Path.Combine(GenFilePaths.SaveDataFolderPath, "ColonyNexus", "SaveBackups");

        // The server's copy is about to overwrite this computer's: keep a dated copy until the two are compared.
        private static void BeforeServerCopy(object __0)
        {
            _backup = null;
            try
            {
                string local = _localPath?.GetValue(null) as string;
                bool force = Traverse.Create(__0).Property("ForceUseSave").GetValue() is true;
                if (!force || string.IsNullOrEmpty(local) || !File.Exists(local)) return;
                _localTicks = TicksIn(local);
                Directory.CreateDirectory(BackupFolder);
                _backup = Path.Combine(BackupFolder, Path.GetFileNameWithoutExtension(local) + " " + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + Path.GetExtension(local));
                File.Copy(local, _backup, true);
            }
            catch (Exception ex)
            {
                _backup = null;
                KmhLog.Warn($"Saves: keeping this computer's copy before the server's replaced it failed ({ex.Message}).");
            }
        }

        // Kept only when this computer's copy was further along; older copies are the server's own past and need no keeping.
        private static void AfterServerCopy()
        {
            string backup = _backup;
            _backup = null;
            if (backup == null) return;
            try
            {
                long server = TicksIn(_localPath.GetValue(null) as string);
                if (!LocalWasAhead(_localTicks, server))
                {
                    File.Delete(backup);
                    return;
                }
                Prune(Path.GetFileNameWithoutExtension(_localPath.GetValue(null) as string));
                float days = (_localTicks - server) / (float)GenDate.TicksPerDay;
                KmhLog.Info($"Saves: this computer's copy was {days:0.0} day(s) ahead of the server's ({_localTicks} vs {server} ticks); kept as {backup}.");
                _pendingLetter = UI.KmhText.Get("KMH_SaveAhead_Body",
                    "The copy of this colony on your computer was {0} in-game day(s) further along than the server's, which RimWorld Together loaded instead. Your copy is kept at:\n\n{1}\n\nAsk the server owner if you want it restored.",
                    days.ToString("0.0"), backup);
            }
            catch (Exception ex) { KmhLog.Warn($"Saves: comparing the two copies failed ({ex.Message}); kept {backup}."); }
        }

        // Both ticks read, and this computer's strictly further along.
        internal static bool LocalWasAhead(long local, long server) => local > 0 && server >= 0 && local > server;

        private static void Prune(string saveName)
        {
            foreach (FileInfo old in new DirectoryInfo(BackupFolder).GetFiles(saveName + " *").OrderByDescending(f => f.Name, StringComparer.Ordinal).Skip(BackupsKept))
                old.Delete();
        }

        // The game tick from a save's header; -1 when it is not there.
        internal static long TicksIn(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return -1;
            using (var reader = new StreamReader(path, Encoding.UTF8, true, 1 << 16))
            {
                var buf = new char[1 << 16];
                var window = new StringBuilder();
                for (int read, total = 0; (read = reader.Read(buf, 0, buf.Length)) > 0 && total < (8 << 20); total += read)
                {
                    window.Append(buf, 0, read);
                    Match m = Regex.Match(window.ToString(), @"<ticksGame>(\d+)</ticksGame>");
                    if (m.Success) return long.Parse(m.Groups[1].Value);
                    if (window.Length > 64) window.Remove(0, window.Length - 64);
                }
            }
            return -1;
        }

        internal static void Pump()
        {
            if (_pendingLetter == null || Current.ProgramState != ProgramState.Playing || LongEventHandler.AnyEventNowOrWaiting || Find.LetterStack == null) return;
            Find.LetterStack.ReceiveLetter(UI.KmhText.Get("KMH_SaveAhead_Title", "Your copy was further along"), _pendingLetter, LetterDefOf.NegativeEvent);
            _pendingLetter = null;
        }

        private static void AfterSettle() => SaveSoon("new colony settled");
        private static void AfterWorkerBack() => SaveSoon("site worker came back");

        private static void SaveSoon(string why)
            => KmhMainThread.Later(() => LongEventHandler.ExecuteWhenFinished(() => Features.Treasury.KmhSaveNow.SaveForWorldChange(why)));

        // RWT clears its session before the player answers, and the save's name is built from that session.
        private static void RememberName()
        {
            try { _nameAtDrop = _saveName?.GetValue(null) as string; }
            catch (Exception) { _nameAtDrop = null; }
        }

        // RWT's Yes queues its save for after it has already left for the menu, where no game is left to save.
        private static bool SaveBeforeMenu()
        {
            try
            {
                if (Current.Game == null || Current.ProgramState != ProgramState.Playing) return true;
                string name = _nameAtDrop;
                if (string.IsNullOrEmpty(name)) return true;
                GameDataSaveLoader.SaveGame(name);
                KmhLog.Info($"Saves: connection lost - saved \"{name}\" on this computer before leaving, as the player asked.");
                _toMenu.Invoke(null, null);
                return false;
            }
            catch (Exception ex)
            {
                KmhLog.Warn($"Saves: saving after the lost connection threw ({ex.InnerException?.Message ?? ex.Message}) - RimWorld Together tries its own way.");
                return true;
            }
        }
    }
}
