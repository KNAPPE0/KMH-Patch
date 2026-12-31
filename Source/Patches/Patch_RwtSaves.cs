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
        internal const int BackupsKept = 10;
        private static Func<string> _localPath, _saveName;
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
                _localPath = Features.Treasury.KmhSaveNow.SavePathOn(saves);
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

        internal static string BackupFolder => FolderForTest ?? Path.Combine(GenFilePaths.SaveDataFolderPath, "ColonyNexus", "SaveBackups");
        internal const string PendingExt = ".pending";
        internal static Func<string, string, bool> CopyForTest;
        internal static string FolderForTest, LocalForTest;
        internal static Action ToMenuForTest;
        internal static string RefusalForTest { get => _refusal; set => _refusal = value; }

        // The server's copy is about to overwrite this computer's: keep a verified copy, or let nothing be overwritten.
        private static bool BeforeServerCopy(object __0)
        {
            _backup = null;
            if (!Finishes(__0)) return true;
            string local = null;
            try
            {
                local = LocalForTest ?? _localPath?.Invoke();
                bool force = Traverse.Create(__0).Property("ForceUseSave").GetValue() is true;
                if (!force || string.IsNullOrEmpty(local) || !File.Exists(local)) return true;
                _localTicks = SafeTicks(local);
                _backup = KeepCopy(local, BackupFolder, DateTime.UtcNow, _localTicks);
                return true;
            }
            catch (Exception ex)
            {
                _backup = null;
                KmhLog.Warn($"Saves: no verified copy of {Path.GetFileName(local ?? "?")} could be kept ({ex.Message}); the server's copy was not written and the load was stopped.");
                _refusal = UI.KmhText.Get("KMH_SaveBackupFailed", "Colony Nexus could not make a safe copy of your colony before RimWorld Together replaced it with the server's copy, so nothing was changed and the load was stopped. Make sure your disk has free space, then join again.");
                if (ToMenuForTest != null) ToMenuForTest();
                else KmhMainThread.Later(() =>
                {
                    try { _toMenu?.Invoke(null, null); }
                    catch (Exception e) { KmhLog.Warn($"Saves: leaving for the menu threw ({e.InnerException?.Message ?? e.Message})."); }
                });
                return false;
            }
        }

        private static string _refusal;

        // From RWT 26.12.31.1 a save comes in parts, and only the last one replaces this computer's copy.
        internal static bool Finishes(object packet)
        {
            object part = packet == null ? null : AccessTools.Property(packet.GetType(), "PSavePart")?.GetValue(packet);
            return part == null || AccessTools.Property(part.GetType(), "IsLastPart")?.GetValue(part) is true;
        }

        // Copied under a temporary name, compared byte for byte, then named; a note beside it keeps it if the load is interrupted.
        internal static string KeepCopy(string local, string folder, DateTime now, long ticks)
        {
            Directory.CreateDirectory(folder);
            string stem = Path.Combine(folder, Path.GetFileNameWithoutExtension(local) + " " + now.ToString("yyyyMMdd-HHmmss")), ext = Path.GetExtension(local);
            string backup = stem + ext;
            for (int n = 2; File.Exists(backup) || File.Exists(backup + PendingExt); n++) backup = stem + "-" + n + ext;
            string tmp = backup + ".tmp";
            if (CopyForTest != null) { if (!CopyForTest(local, tmp)) throw new IOException("copy refused"); }
            else File.Copy(local, tmp, true);
            if (!SameBytes(local, tmp)) { try { File.Delete(tmp); } catch (Exception) { } throw new IOException("the copy does not match the original"); }
            File.WriteAllText(backup + PendingExt, local + "\n" + ticks);
            File.Move(tmp, backup);
            return backup;
        }

        internal static bool SameBytes(string a, string b)
        {
            var fa = new FileInfo(a);
            var fb = new FileInfo(b);
            if (!fa.Exists || !fb.Exists || fa.Length != fb.Length) return false;
            using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
            {
                byte[] ha, hb;
                using (FileStream s = File.OpenRead(a)) ha = sha.ComputeHash(s);
                using (FileStream s = File.OpenRead(b)) hb = sha.ComputeHash(s);
                return ha.SequenceEqual(hb);
            }
        }

        // Ticks prove nothing, a paused game saves different colonies at one tick: only a byte-identical copy goes now.
        private static void AfterServerCopy()
        {
            string backup = _backup;
            _backup = null;
            if (backup == null) return;
            try { Settle(backup + PendingExt, onlyIfSame: true); }
            catch (Exception ex) { KmhLog.Warn($"Saves: comparing the two copies failed ({ex.Message}); kept {backup}."); }
        }

        // A note's copy, compared with what is on this computer now: identical goes; anything else stays, with a letter.
        // Returns the letter, or null.
        internal static (string Title, string Body) Settle(string note, bool onlyIfSame)
        {
            string backup = note.Substring(0, note.Length - PendingExt.Length);
            string[] lines = File.Exists(note) ? File.ReadAllLines(note) : new string[0];
            string local = lines.Length > 0 ? lines[0] : null;
            long localTicks = lines.Length > 1 && long.TryParse(lines[1], out long t) ? t : -1;
            if (!File.Exists(backup)) { File.Delete(note); return (null, null); }
            if (!string.IsNullOrEmpty(local) && SameBytes(backup, local)) { File.Delete(backup); File.Delete(note); return (null, null); }
            if (onlyIfSame) return (null, null);
            long server = SafeTicks(local);
            Prune(Path.GetDirectoryName(backup), Path.GetFileNameWithoutExtension(local ?? backup));
            File.Delete(note);
            if (LocalWasAhead(localTicks, server))
            {
                float days = (localTicks - server) / (float)GenDate.TicksPerDay;
                KmhLog.Info($"Saves: this computer's copy was {days:0.0} day(s) ahead of the server's ({localTicks} vs {server} ticks); kept as {backup}.");
                return (UI.KmhText.Get("KMH_SaveAhead_Title", "Your copy was further along"), UI.KmhText.Get("KMH_SaveAhead_Body",
                    "The copy of this colony on your computer was {0} in-game day(s) further along than the server's, which RimWorld Together loaded instead. Your copy is kept at:\n\n{1}\n\nAsk the server owner if you want it restored.",
                    days.ToString("0.0"), backup));
            }
            KmhLog.Info($"Saves: this computer's copy differed from the server's ({localTicks} vs {server} ticks); kept as {backup}.");
            return (UI.KmhText.Get("KMH_SaveDiffers_Title", "Your copy was different"), UI.KmhText.Get("KMH_SaveDiffers_Body",
                "The copy of this colony on your computer was not the same as the server's, which RimWorld Together loaded instead. Your copy is kept at:\n\n{0}\n\nAsk the server owner if you want it restored.",
                backup));
        }

        // Both ticks read, and this computer's strictly further along; it only picks the letter's wording.
        internal static bool LocalWasAhead(long local, long server) => local > 0 && server >= 0 && local > server;

        private static long SafeTicks(string path)
        {
            try { return TicksIn(path); }
            catch (Exception) { return -1; }
        }

        // Only differing copies are here; the newest of each colony are kept, and none still waiting for its comparison goes.
        private static void Prune(string folder, string saveName)
        {
            foreach (FileInfo old in new DirectoryInfo(folder).GetFiles(saveName + " *")
                         .Where(f => !f.Name.EndsWith(PendingExt, StringComparison.Ordinal) && !f.Name.EndsWith(".tmp", StringComparison.Ordinal) && !File.Exists(f.FullName + PendingExt))
                         .OrderByDescending(f => f.Name, StringComparer.Ordinal).Skip(BackupsKept))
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

        private static float _nextNoteCheck;

        // Notes are read once a game runs, so a copy kept by a load that crashed is still compared and reported.
        internal static void Pump()
        {
            if (_refusal != null && Current.ProgramState == ProgramState.Entry && !LongEventHandler.AnyEventNowOrWaiting && Find.WindowStack != null)
            {
                Find.WindowStack.Add(new Dialog_MessageBox(_refusal));
                _refusal = null;
            }
            if (Current.ProgramState != ProgramState.Playing || LongEventHandler.AnyEventNowOrWaiting || Find.LetterStack == null) return;
            if (_pendingLetter == null && UnityEngine.Time.realtimeSinceStartup >= _nextNoteCheck)
            {
                _nextNoteCheck = UnityEngine.Time.realtimeSinceStartup + 30f;
                try
                {
                    if (Directory.Exists(BackupFolder))
                        foreach (string note in Directory.GetFiles(BackupFolder, "*" + PendingExt))
                        {
                            (string title, string body) = Settle(note, onlyIfSame: false);
                            if (body != null) { _pendingTitle = title; _pendingLetter = body; break; }
                        }
                }
                catch (Exception ex) { KmhLog.Warn($"Saves: checking kept copies threw ({ex.Message}); they stay where they are."); }
            }
            if (_pendingLetter == null) return;
            Find.LetterStack.ReceiveLetter(_pendingTitle, _pendingLetter, LetterDefOf.NegativeEvent);
            _pendingLetter = null;
            _nextNoteCheck = 0f;
        }

        private static string _pendingTitle;

        private static void AfterSettle() => SaveSoon("new colony settled");
        private static void AfterWorkerBack() => SaveSoon("site worker came back");

        private static void SaveSoon(string why)
            => KmhMainThread.Later(() => LongEventHandler.ExecuteWhenFinished(() => Features.Treasury.KmhSaveNow.SaveForWorldChange(why)));

        // RWT clears its session before the player answers, and the save's name is built from that session.
        private static void RememberName()
        {
            try { _nameAtDrop = _saveName?.Invoke(); }
            catch (Exception) { _nameAtDrop = null; }
            Patch_RwtTransfers.NoteOpenOffer();
        }

        // RWT's Yes queues its save for after it has already left for the menu, where no game is left to save.
        private static bool SaveBeforeMenu()
        {
            try
            {
                if (Current.Game == null || Current.ProgramState != ProgramState.Playing) return true;
                string name = _nameAtDrop;
                if (string.IsNullOrEmpty(name)) return true;
                Patch_RwtTransfers.PutBackOpenOffer();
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
