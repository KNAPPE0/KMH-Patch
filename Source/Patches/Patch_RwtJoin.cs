using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using KMHPatch.Diagnostics;
using UnityEngine;
using Verse;

namespace KMHPatch.Patches
{
    // RWT gives up on a large download after a few seconds of its own silence, keeps running joins that were left, and opens the
    // colony even when the server has already closed the connection, so the player plays on alone.
    internal static class Patch_RwtJoin
    {
        internal const string Marker = "rwt.joinfix";
        internal static readonly List<string> On = new List<string>();

        internal static void TryApply(Harmony harmony)
        {
            if (AppDomain.CurrentDomain.GetData(Marker) != null) { KmhLog.Info("Joining: already active from another mod."); return; }
            AppDomain.CurrentDomain.SetData(Marker, "1");
            Part("slow downloads", () => Link.Install(harmony));
            Part("abandoned joins", () => Session.InstallRetire(harmony));
            Part("no offline colony", () => Session.InstallGate(harmony));
            KmhLog.Info("Joining: " + (On.Count == 0 ? "this RWT build is different, it joins as it is" : string.Join(", ", On)) + ".");
        }

        private static void Part(string name, Func<bool> install)
        {
            try { if (install()) On.Add(name); }
            catch (Exception ex) { KmhLog.Warn($"Joining: {name} is off ({ex.Message})."); }
        }

        internal static class Link
        {
            internal const int Large = 64 * 1024, SilentMs = 90_000;
            internal const double BeatSeconds = 3;

            private static readonly ConditionalWeakTable<object, object> Retired = new ConditionalWeakTable<object, object>();
            [ThreadStatic] private static object _reading;
            private static PropertyInfo _connection, _stream, _ruleset, _keepAlive, _ending, _onDisconnect;
            private static MethodInfo _mark, _serialize, _encrypt;
            private static Type _beat;
            private static byte _beatHeader;

            internal static volatile string CutOff;

            private static bool Resolve()
            {
                if (_mark != null) return true;
                Type listener = AccessTools.TypeByName("RTNetwork.Components.Listener"), rules = AccessTools.TypeByName("RTNetwork.Components.NetworkRuleset");
                if (listener == null || rules == null) return false;
                _connection = AccessTools.Property(listener, "Connection");
                _stream = AccessTools.Property(listener, "Stream");
                _ruleset = AccessTools.Property(listener, "Ruleset");
                _ending = AccessTools.Property(listener, "IsDisconnecting");
                _keepAlive = AccessTools.Property(rules, "HandleKeepAlive");
                _onDisconnect = AccessTools.Property(rules, "OnDisconnect");
                MethodInfo mark = AccessTools.Method(listener, "MarkForDisconnect", new[] { typeof(bool) });
                if (new object[] { _connection, _stream, _ruleset, _ending, _keepAlive, _onDisconnect, mark }.Any(o => o == null)) return false;
                _mark = mark;
                return true;
            }

            internal static bool Install(Harmony harmony)
            {
                if (!Resolve()) return false;
                _beat = AccessTools.TypeByName("RTNetwork.Packets.PKT_KeepAlive");
                Type header = AccessTools.TypeByName("RTShared.Misc.PacketHeader");
                _serialize = Named("RTShared", "Serializer", "ConvertObjectToBytes");
                if (_serialize != null && _serialize.IsGenericMethodDefinition) _serialize = _serialize.MakeGenericMethod(typeof(object));
                _encrypt = Named("RTShared", "Encryptor", "Encrypt");
                MethodInfo read = AccessTools.Method(_connection.DeclaringType, "Read"), full = AccessTools.Method("RTNetwork.Components.Network:ReadFullPacket");
                if (_beat == null || header == null || _serialize == null || _encrypt == null || read == null || full == null) return false;
                _beatHeader = Convert.ToByte(Enum.Parse(header, "KeepAlive"));
                if (Beat().Length < 6) return false;
                harmony.Patch(read, prefix: Hook(nameof(ReadStarts)), finalizer: Hook(nameof(ReadEnds)));
                harmony.Patch(full, prefix: Hook(nameof(ReadLarge)));
                return true;
            }

            private static MethodInfo Named(string assembly, string type, string method)
                => AppDomain.CurrentDomain.GetAssemblies().Where(a => a.GetName().Name == assembly).SelectMany(AccessTools.GetTypesFromAssembly)
                    .Where(t => t.Name == type).Select(t => AccessTools.Method(t, method)).FirstOrDefault(m => m != null);

            private static HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(Link).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static));

            private static void ReadStarts(object __instance) => _reading = __instance;
            private static void ReadEnds() => _reading = null;

            private static bool ReadLarge(object[] __args)
            {
                object link = _reading;
                byte[] into = __args.OfType<byte[]>().FirstOrDefault();
                if (link == null || into == null || into.Length < Large || !(bool)_keepAlive.GetValue(_ruleset.GetValue(link))) return true;
                Fill(link, ((TcpClient)_connection.GetValue(link)).Client, (Stream)__args[0], into, Beat());
                return false;
            }

            private static void Fill(object link, Socket socket, Stream stream, byte[] into, byte[] beat)
            {
                int at = 0;
                DateTime lastByte = DateTime.UtcNow, lastBeat = DateTime.UtcNow;
                try
                {
                    while (at < into.Length)
                    {
                        if (socket.Poll(500_000, SelectMode.SelectRead))
                        {
                            int n = stream.Read(into, at, Math.Min(Large, into.Length - at));
                            if (n == 0) throw new IOException("the server closed the connection");
                            at += n;
                            lastByte = DateTime.UtcNow;
                        }
                        else if ((DateTime.UtcNow - lastByte).TotalMilliseconds > SilentMs) throw new IOException("the server went silent");
                        if ((DateTime.UtcNow - lastBeat).TotalSeconds < BeatSeconds) continue;
                        lastBeat = DateTime.UtcNow;
                        stream.Write(beat, 0, beat.Length);
                    }
                }
                catch (Exception)
                {
                    if (!IsRetired(link)) CutOff = (at / 1048576f).ToString("0.0") + " of " + (into.Length / 1048576f).ToString("0.0") + " MB";
                    throw;
                }
            }

            private static byte[] Beat()
            {
                object packed = _serialize.Invoke(null, new[] { Activator.CreateInstance(_beat), (object)true });
                // RWT 26.12.31.1 encrypts by packet kind, with the server's own key once it has sent it.
                ParameterInfo[] ps = _encrypt.GetParameters();
                byte[] body = (byte[])_encrypt.Invoke(null, ps.Length == 1 ? new[] { packed } : new[] { packed, Enum.ToObject(ps[1].ParameterType, _beatHeader) });
                return new[] { _beatHeader }.Concat(BitConverter.GetBytes(body.Length)).Concat(body).ToArray();
            }

            internal static bool Ended(object link) => link == null || IsRetired(link) || (_mark != null && (bool)_ending.GetValue(link));

            internal static bool IsRetired(object link) => link != null && Retired.TryGetValue(link, out _);

            internal static void Retire(object link)
            {
                if (link == null || !Resolve() || IsRetired(link)) return;
                Retired.Add(link, link);
                _onDisconnect.SetValue(_ruleset.GetValue(link), null);
                _mark.Invoke(link, new object[] { false });
                try { ((TcpClient)_connection.GetValue(link)).Close(); } catch (Exception) { }
            }
        }

        internal static class Session
        {
            private static PropertyInfo _endpoint, _clientLink, _state;
            private static FieldInfo _jobClient;
            private static MethodInfo _toMenu;
            private static object _loading;
            private static string _tell;

            private static object Endpoint => _endpoint?.GetValue(null);

            private static HarmonyMethod Hook(string name)
                => new HarmonyMethod(typeof(Session).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)) { priority = Priority.First };

            private static bool Resolve()
            {
                _endpoint = AccessTools.Property(AccessTools.TypeByName("RTNetwork.Components.Network"), "ServerEndpoint");
                _toMenu = AccessTools.Method("RTClient.Managers.DisconnectionManager:DisconnectToMenu");
                return _endpoint != null && _toMenu != null;
            }

            internal static bool InstallRetire(Harmony harmony)
            {
                Type net = AccessTools.TypeByName("RTClient.Hooks.TCPNetwork.ClientNetwork");
                MethodInfo connect = AccessTools.Method(net, "TryConnect");
                _state = AccessTools.Property(AccessTools.TypeByName("RTClient.Managers.SessionManager"), "CurrentNetworkState");
                _clientLink = AccessTools.Property(AccessTools.TypeByName("RTNetwork.Components.ServerClient"), "Listener");
                Type job = net?.GetNestedTypes(AccessTools.all).FirstOrDefault(t => AccessTools.Field(t, "client") != null && AccessTools.Field(t, "buffer") != null && AccessTools.Field(t, "header") != null);
                MethodInfo run = job?.GetMethods(AccessTools.all).FirstOrDefault(m => m.DeclaringType == job && m.ReturnType == typeof(void) && m.GetParameters().Length == 0 && m.Name.Contains("b__"));
                _jobClient = job == null ? null : AccessTools.Field(job, "client");
                if (!Resolve() || connect == null || _state == null || _clientLink == null || run == null) return false;
                harmony.Patch(connect, prefix: Hook(nameof(BeforeConnect)));
                harmony.Patch(_toMenu, prefix: Hook(nameof(BeforeMenu)));
                harmony.Patch(run, prefix: Hook(nameof(BeforeJob)));
                return true;
            }

            internal static bool InstallGate(Harmony harmony)
            {
                MethodInfo save = AccessTools.Method("RTClient.PacketManagers.PM_Saves:OnSaveReceived");
                if (!Resolve() || save == null) return false;
                harmony.Patch(save, prefix: Hook(nameof(BeforeSave)));
                harmony.Patch(AccessTools.Method(typeof(Root), "Update"), postfix: Hook(nameof(EachFrame)));
                return true;
            }

            private static void BeforeConnect()
            {
                if (Convert.ToInt32(_state.GetValue(null)) == 0) Link.Retire(Endpoint);
            }

            private static void BeforeMenu()
            {
                if (Current.ProgramState == ProgramState.Entry) Link.Retire(Endpoint);
            }

            private static bool BeforeJob(object __instance)
            {
                object client = _jobClient.GetValue(__instance);
                return client == null || !Link.IsRetired(_clientLink.GetValue(client));
            }

            private static bool BeforeSave(object __0)
            {
                if (!Patch_RwtSaves.Finishes(__0)) return true;
                _loading = Endpoint;
                if (!Link.Ended(_loading)) return true;
                _loading = null;
                _tell = UI.KmhText.Get("KMH_Join_EndedBefore", "The server ended the connection before your colony could load, so it was not opened. Nothing on your computer was changed.");
                _toMenu.Invoke(null, null);
                return false;
            }

            private static void EachFrame()
            {
                if (_loading == null && _tell == null && Link.CutOff == null) return;
                if (LongEventHandler.AnyEventNowOrWaiting) return;
                if (_loading != null && Current.ProgramState == ProgramState.Playing)
                {
                    bool lost = Link.Ended(_loading);
                    _loading = null;
                    if (!lost) return;
                    Log.Warning("[Colony Nexus] The connection ended while the colony was loading; leaving instead of playing on without the server.");
                    _tell = UI.KmhText.Get("KMH_Join_EndedLoading", "The connection ended while your colony was loading. You were returned to the menu so you do not play on without the server. Please join again.");
                    GenScene.GoToMainMenu();
                    return;
                }
                if (Current.ProgramState != ProgramState.Entry || Find.WindowStack == null) return;
                if (Link.CutOff != null)
                {
                    _tell = UI.KmhText.Get("KMH_Join_EndedDownload", "The connection ended while your colony was still downloading ({0}). Nothing on your computer was changed. Please join again.", Link.CutOff);
                    Link.CutOff = null;
                }
                if (_tell == null) return;
                Find.WindowStack.Add(new Dialog_MessageBox(_tell));
                _tell = null;
            }
        }
    }
}
