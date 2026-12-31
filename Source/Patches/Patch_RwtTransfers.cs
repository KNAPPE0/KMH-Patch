using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using KMHPatch.Diagnostics;
using KMHPatch.Items;
using KMHPatch.SubProtocol;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace KMHPatch.Patches
{
    // RWT destroys what a player sends before the other side has it, applies any reply to whatever transfer is open, and drops
    // or skips things on several paths. Here every reply must match the manifest it answers, and nothing sent is destroyed.
    internal static class Patch_RwtTransfers
    {
        internal const int Gift = 0, Trade = 1, Rebound = 2, Pod = 3;
        internal const int Request = 0, Accept = 1, Reject = 2, ReRequest = 3, ReAccept = 4, ReReject = 5, Recover = 6;
        private const int ToCaravan = 0;
        private const string Open = "open";
        private const float CancelAfterSeconds = 30f;

        private static Type _packet;
        private static PropertyInfo _out, _in, _busy, _caravan, _things, _pawns, _step, _mode, _to, _from, _endpoint, _listingMode;
        private static FieldInfo _autoReject;
        private static MethodInfo _receiveRequest, _finish, _items, _add, _toCaravan, _toMap, _spot, _enqueue, _decode, _push, _serialize, _rtSettlementAt, _loadPawn, _loadThing, _reject;
        private static ConstructorInfo _waitCtor, _podCtor;
        private static object _transferHeader;
        private static bool _replay, _restoreAutoReject;
        private static float _nextPump, _waitSince = -1f;
        private static Game _readyFor;
        // Ids this game asked the server for, in order per contents: identical packets are interchangeable, their ids are not.
        private static readonly Dictionary<string, List<string>> _expected = new Dictionary<string, List<string>>();
        // The id of the gift RWT has open in its listing, until it is accepted or declined.
        private static string _openId = "", _openHash;
        private static readonly Dictionary<int, float> _calledOff = new Dictionary<int, float>();
        private static readonly List<(string Id, string Hash, string Outcome)> _afterSave = new List<(string, string, string)>();
        internal static Action<string, string> AckForTest;
        internal static Func<string, object, bool> RwtSendForTest;
        internal static bool Applied { get; private set; }
        internal static int Guarded { get; private set; }

        public static void TryApply(Harmony harmony)
        {
            try
            {
                string ns = RwtCompat.ClientNsRoot;
                Type pm = RwtCompat.ResolveType(ns, "PM_Transfers", ns + ".PacketManagers.PM_Transfers");
                Type session = RwtCompat.ResolveType(ns, "SessionManager", ns + ".Managers.SessionManager");
                Type rw = RwtCompat.ResolveType(ns, "RimworldManager", ns + ".Managers.RimworldManager");
                Type listing = RwtCompat.ResolveType(ns, "DLG_TradeListing", ns + ".Dialogs.Trade.DLG_TradeListing");
                Type wait = RwtCompat.ResolveType(ns, "DLG_Wait", ns + ".Dialogs.Default.DLG_Wait");
                Type dlg = RwtCompat.ResolveType(ns, "DLG_Base", ns + ".Dialogs.DLG_Base");
                Type options = RwtCompat.ResolveType(ns, "DLG_Options", ns + ".Dialogs.DLG_Options");
                Type finder = RwtCompat.ResolveType(ns, "Finder", ns + ".Misc.Finder");
                Type scribe = RwtCompat.ResolveType(ns, "ScribeManager", ns + ".Managers.ScribeManager");
                Type responses = RwtCompat.ResolveType(ns, "PM_ResponseShortcuts", ns + ".PacketManagers.PM_ResponseShortcuts");
                Type settlement = RwtCompat.ResolveType(ns, "WO_Settlement", ns + ".WorldObjects.WO_Settlement");
                Type podAction = settlement?.GetNestedType("RTTransportersArrivalAction_TransportPod", BindingFlags.Public | BindingFlags.NonPublic);
                _packet = AccessTools.TypeByName("RTNetwork.Packets.PKT_Transfer");
                Type network = AccessTools.TypeByName("RTNetwork.Components.Network");
                Type listener = AccessTools.TypeByName("RTNetwork.Components.Listener");
                Type serializer = AccessTools.TypeByName("RTShared.Misc.Serializer");
                if (pm == null || session == null || rw == null || _packet == null || network == null || listener == null || serializer == null)
                {
                    KmhLog.Info("Transfers: this RWT build has no transfer manager by the known names - RWT handles transfers as it is.");
                    return;
                }

                _out = AccessTools.Property(session, "OutgoingManifest");
                _in = AccessTools.Property(session, "IncomingManifest");
                _busy = AccessTools.Property(session, "IsInTransfer");
                _caravan = AccessTools.Property(session, "ChosenCaravan");
                _things = AccessTools.Property(_packet, "Things");
                _pawns = AccessTools.Property(_packet, "Pawns");
                _step = AccessTools.Property(_packet, "CurrentStepMode");
                _mode = AccessTools.Property(_packet, "CurrentTransferMode");
                _to = AccessTools.Property(_packet, "ToTile");
                _from = AccessTools.Property(_packet, "FromTile");
                _endpoint = AccessTools.Property(network, "ServerEndpoint");
                _enqueue = AccessTools.Method(listener, "EnqueuePacket");
                _decode = AccessTools.Method(serializer, "ConvertBytesToObject")?.MakeGenericMethod(_packet);
                _autoReject = options == null ? null : AccessTools.Field(options, "AutorejectTransfersBool") ?? AccessTools.Field(options, "AutoRejectTransfersBool");
                _receiveRequest = AccessTools.Method(pm, "ReceiveRequest");
                _finish = AccessTools.Method(pm, "FinishTransfer");
                _items = AccessTools.Method(pm, "GetAllTransferedItems");
                _add = AccessTools.Method(pm, "AddToTransferManifest");
                _toCaravan = AccessTools.Method(rw, "PlaceThingIntoCaravan");
                _toMap = AccessTools.Method(rw, "PlaceThingIntoMap");
                _spot = AccessTools.Method(rw, "GetTransferLocationInMap");
                _push = dlg == null ? null : AccessTools.Method(dlg, "PushNewDialog");
                _waitCtor = wait == null ? null : AccessTools.Constructor(wait, new[] { typeof(string) });
                _serialize = scribe == null ? null : AccessTools.Method(scribe, "SerializeToString");
                MethodInfo load = scribe == null ? null : AccessTools.GetDeclaredMethods(scribe).FirstOrDefault(m => m.Name == "SerializeFromString" && m.IsGenericMethodDefinition);
                _loadPawn = load?.MakeGenericMethod(typeof(Pawn));
                _loadThing = load?.MakeGenericMethod(typeof(Thing));
                _reject = AccessTools.Method(pm, "RejectRequest");
                _rtSettlementAt = finder == null ? null : AccessTools.Method(finder, "GetRTSettlementFromTile");
                _listingMode = listing == null ? null : AccessTools.Property(listing, "TransferMode");
                _podCtor = podAction == null ? null : AccessTools.GetDeclaredConstructors(podAction).FirstOrDefault(c => c.GetParameters().Length == 1);
                if (_enqueue != null) _transferHeader = Enum.Parse(_enqueue.GetParameters()[0].ParameterType, "Transfer");

                if (new object[] { _out, _in, _busy, _things, _pawns, _step, _mode, _to, _from, _endpoint, _enqueue, _decode, _receiveRequest, _finish, _items, _transferHeader }.Any(x => x == null))
                {
                    KmhLog.Info("Transfers: this RWT build's transfer manager differs from 26.11.21.1 - RWT handles transfers as it is.");
                    return;
                }

                int hooked = 0;
                MethodInfo receive = AccessTools.GetDeclaredMethods(pm).FirstOrDefault(m => m.Name == "Receive" && m.GetParameters().Length == 3 && m.GetParameters()[1].ParameterType == typeof(byte[]));
                hooked += Hook(harmony, receive, prefix: nameof(GuardReply), first: true);
                hooked += Hook(harmony, _receiveRequest, prefix: nameof(OnRequest), postfix: nameof(AfterRequest));
                hooked += Hook(harmony, AccessTools.Method(pm, "RecoverTransferManifest"), prefix: nameof(OnRecover));
                if (load != null)
                {
                    hooked += Hook(harmony, _items, prefix: nameof(LoadItems));
                    harmony.Patch(AccessTools.Method(typeof(CrossRefHandler), "ResolveAllCrossReferences"), prefix: new HarmonyMethod(typeof(KmhPawnParcel), nameof(KmhPawnParcel.KnowThisWorld)));
                }
                hooked += Hook(harmony, AccessTools.Method(pm, "SendRequest"), prefix: nameof(BeforeSend));
                hooked += Hook(harmony, _add, prefix: nameof(MoveCargoOff));
                hooked += Hook(harmony, listing == null ? null : AccessTools.Method(listing, "Reject"), prefix: nameof(OnListingReject));
                hooked += Hook(harmony, listing == null ? null : AccessTools.Method(listing, "Accept"), prefix: nameof(OnListingAccept), postfix: nameof(AfterListingAccept));
                hooked += Hook(harmony, podAction == null ? null : AccessTools.Method(podAction, "TakeTransferItemsFromPods"), prefix: nameof(TakeAllFromPods));
                hooked += Hook(harmony, podAction == null ? null : AccessTools.Method(podAction, "Arrived"), prefix: nameof(PodArrived));
                hooked += Hook(harmony, AccessTools.Method(typeof(TravellingTransporters), "Arrived"), prefix: nameof(RestorePodGift));
                hooked += Hook(harmony, wait == null ? null : AccessTools.Method(wait, "DoWindowContents"), postfix: nameof(CancelButton));
                hooked += Hook(harmony, responses == null ? null : AccessTools.Method(responses, "Receive"), postfix: nameof(AfterRefusal));
                Type saves = Features.Treasury.KmhSaveNow.RwtType();
                hooked += Hook(harmony, saves == null ? null : AccessTools.Method(saves, "SendSaveToServer"), postfix: nameof(AfterSaveSent));
                Applied = hooked >= 3;
                if (Applied) KmhDispatcher.RegisterHandler(KmhProtocol.Kind.RwtTransferAnnounce, OnAnnounce);
                KmhLog.Info($"Transfers: replies must match the transfer they answer, gifts are queued or returned instead of destroyed, pods deliver everything ({hooked} of 14 hooks).");
            }
            catch (Exception ex) { KmhLog.Warn($"Transfers setup threw: {ex.Message}"); }
        }

        private static int Hook(Harmony harmony, MethodBase target, string prefix = null, string postfix = null, bool first = false)
        {
            if (target == null) return 0;
            HarmonyMethod Make(string name) => name == null ? null : new HarmonyMethod(typeof(Patch_RwtTransfers).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)) { priority = first ? Priority.First : Priority.Normal };
            try { harmony.Patch(target, prefix: Make(prefix), postfix: Make(postfix)); return 1; }
            catch (Exception ex) { KmhLog.Warn($"Transfers: could not hook {target.DeclaringType?.Name}.{target.Name} ({ex.Message})."); return 0; }
        }

        private static WorldComponent_KmhTransfers Escrow => WorldComponent_KmhTransfers.Instance;
        private static object Out() => _out.GetValue(null);
        private static object In() => _in.GetValue(null);
        // Ours: what this player sent and got back. Its ids are of this world; anything else is cleaned first.
        private static bool _ours;

        private static bool LoadItems(object __0, ref List<Thing> __result)
        {
            if (__0 == null || _loadPawn == null) return true;
            var list = new List<Thing>();
            bool ours = _ours;
            foreach (string s in PawnsOf(__0))
                try
                {
                    KmhPawnParcel.Status status = KmhPawnParcel.Status.None;
                    string xml = ours ? s : KmhPawnParcel.Clean(s, Faction.OfPlayer.GetUniqueLoadID(), KmhPawnParcel.NextId, out status);
                    Pawn pawn = Load(_loadPawn, xml, 1, ours) as Pawn;
                    if (pawn?.def == null) { KmhLog.Warn("Transfers: a pawn did not load; it is left out."); continue; }
                    if (ours) KmhPawnParcel.Rejoin(pawn); else KmhPawnParcel.Settle(pawn, status);
                    list.Add(pawn);
                }
                catch (Exception ex) { KmhLog.Warn($"Transfers: a pawn did not load ({ex.InnerException?.Message ?? ex.Message})."); }
            foreach (string s in ThingsOf(__0))
                try { if (Load(_loadThing, ours ? s : KmhPawnParcel.CleanThing(s, KmhPawnParcel.NextId), 0, ours) is Thing t && t.def != null) list.Add(t); }
                catch (Exception ex) { KmhLog.Warn($"Transfers: a thing did not load ({ex.InnerException?.Message ?? ex.Message})."); }
            __result = list;
            return false;
        }

        // Already renumbered or our own, so RWT gives no further id: a verb's or a relative's link to it would break.
        private static object Load(MethodInfo with, string xml, int kind, bool ours)
        {
            ParameterInfo[] ps = with.GetParameters();
            object[] args = ps.Select(x => x.HasDefaultValue ? x.DefaultValue : null).ToArray();
            args[0] = xml;
            if (args.Length > 1) args[1] = Enum.ToObject(ps[1].ParameterType, kind);
            for (int i = 2; i < ps.Length; i++) if (ps[i].ParameterType == typeof(bool)) args[i] = true;
            KmhPawnParcel.ComingHome = ours;
            try { return with.Invoke(null, args); }
            finally { KmhPawnParcel.ComingHome = false; }
        }

        // One pawn out and back in the way a foreign one comes, with its ids spoiled on the way.
        internal static Pawn RoundTripForTest(Pawn pawn, Func<string, string> spoil, out string sent)
        {
            object[] args = _serialize.GetParameters().Select(x => x.HasDefaultValue ? x.DefaultValue : null).ToArray();
            args[0] = pawn;
            args[1] = Enum.ToObject(_serialize.GetParameters()[1].ParameterType, 1);
            sent = spoil((string)_serialize.Invoke(null, args));
            return (_items.Invoke(null, new[] { NewPacket(Gift, Request, 1, 2, new string[0], new[] { sent }) }) as List<Thing>)?.FirstOrDefault() as Pawn;
        }

        internal static bool CanLoadPawns => _loadPawn != null && _serialize != null && _items != null;

        // The counter-offer this player accepted, until the server hands it over: called off there, neither side lost anything.
        private static string _awaited;

        private static bool ServerSettles => KmhCapabilities.Has(KmhCapabilities.TradeDelivery);

        private static bool AcceptCounter(object listing)
        {
            object counter = In(), mine = Out();
            if (!ServerSettles || Empty(counter) || Empty(mine) || _waitCtor == null || _push == null) return true;
            _awaited = HashOf(counter);
            _step.SetValue(mine, Enum.ToObject(_step.PropertyType, ReAccept));
            _step.SetValue(counter, Enum.ToObject(_step.PropertyType, ReAccept));
            (listing as Window)?.Close(true);
            _push.Invoke(null, new[] { _waitCtor.Invoke(new object[] { UI.KmhText.Get("KMH_Transfer_Settling", "Completing the trade...") }) });
            Send(counter);
            return false;
        }

        // The traded goods: into the caravan that made the offer, like RWT does it.
        private static bool TakeAwaited(object packet, string hash, string id)
        {
            if (_awaited == null || _awaited != hash) return false;
            _awaited = null;
            Caravan c = _caravan?.GetValue(null) as Caravan;
            PlaceOrPark(packet, c != null && c.Spawned && !c.Destroyed && c.IsPlayerControlled ? c : null,
                UI.KmhText.Get("KMH_Transfer_Traded_Body", "The trade went through. What you were offered is yours."), UI.KmhText.Get("KMH_Transfer_Traded_Title", "Trade completed"));
            Escrow?.Remember(WorldComponent_KmhTransfers.Received, hash, Gift, -1, -1, "placed", id);
            foreach (Window w in Find.WindowStack.Windows.Where(w => w.GetType() == _waitCtor.DeclaringType).ToList()) w.Close(false);
            Finish(true);
            AckAfterSave(id, hash, "placed", save: false);
            return true;
        }

        // A race or kind from a mod or DLC this player does not have cannot load; it goes back whole instead of vanishing.
        private static bool SendUnknownBack(object packet, bool counter, int mode, string hash, string id)
        {
            string missing = PawnsOf(packet).Select(p => KmhPawnParcel.Missing(p)).FirstOrDefault(m => m != null);
            if (missing == null) return false;
            WorldComponent_KmhTransfers esc = Escrow;
            if (counter)
            {
                if (_reject == null) return false;
                _in.SetValue(null, packet);
                _reject.Invoke(null, new[] { Enum.ToObject(_reject.GetParameters()[0].ParameterType, Rebound) });
            }
            else if (GiftLike(mode))
            {
                if (esc == null) return false;
                esc.Add(WorldComponent_KmhTransfers.Returning, mode, FromTileOf(packet), ToTileOf(packet), ThingsOf(packet), PawnsOf(packet));
                esc.Remember(WorldComponent_KmhTransfers.Received, hash, mode, FromTileOf(packet), ToTileOf(packet), "returned", id);
                AckAfterSave(id, hash, "returned", save: true);
            }
            else Send(NewPacket(Trade, Reject, FromTileOf(packet), ToTileOf(packet), ThingsOf(packet), PawnsOf(packet)));
            Messages.Message(UI.KmhText.Get("KMH_Transfer_PawnUnknown", "You were sent someone who cannot exist in your game: {0} is from a mod or DLC you do not have. They went back.", missing), MessageTypeDefOf.NeutralEvent, false);
            return true;
        }

        private static bool Busy => _busy.GetValue(null) is true;
        private static bool AutoReject => _autoReject?.GetValue(null) is true;
        internal static int StepOf(object p) => Convert.ToInt32(_step.GetValue(p));
        internal static int ModeOf(object p) => Convert.ToInt32(_mode.GetValue(p));
        private static int ToTileOf(object p) => Convert.ToInt32(_to.GetValue(p));
        private static int FromTileOf(object p) => Convert.ToInt32(_from.GetValue(p));
        private static List<string> ThingsOf(object p) => _things.GetValue(p) as List<string> ?? new List<string>();
        private static List<string> PawnsOf(object p) => _pawns.GetValue(p) as List<string> ?? new List<string>();
        private static bool Empty(object p) => p == null || (ThingsOf(p).Count == 0 && PawnsOf(p).Count == 0);
        internal static string HashOf(object p) => p == null ? "" : KmhManifestHash.Of(ThingsOf(p), PawnsOf(p));
        private static bool GiftLike(int mode) => mode == Gift || mode == Pod;

        private static object NewPacket(int mode, int step, int from, int to, IEnumerable<string> things, IEnumerable<string> pawns)
        {
            object p = Activator.CreateInstance(_packet);
            _mode.SetValue(p, Enum.ToObject(_mode.PropertyType, mode));
            _step.SetValue(p, Enum.ToObject(_step.PropertyType, step));
            _from.SetValue(p, from);
            _to.SetValue(p, to);
            _things.SetValue(p, things.ToList());
            _pawns.SetValue(p, pawns.ToList());
            return p;
        }

        private static void Send(object p) => _enqueue.Invoke(_endpoint.GetValue(null), new[] { _transferHeader, p });

        private static void Finish(bool success)
        {
            _replay = true;
            try { _finish.Invoke(null, new object[] { success }); }
            finally { _replay = false; }
        }

        // "held" changes nothing the server keeps; any other outcome drops its copy, so it goes on RWT's own connection, behind
        // the save upload that holds it, where the server handles the two in order.
        private static void Ack(string id, string hash, string outcome)
        {
            if (AckForTest != null) { AckForTest(string.IsNullOrEmpty(id) ? hash : id, outcome); return; }
            try
            {
                if (!KmhCapabilities.Has(KmhCapabilities.RwtTransfers)) return;
                var data = new { i = id ?? "", h = hash, o = outcome };
                if (outcome == "held") { KmhDispatcher.Send(KmhProtocol.Kind.RwtTransferAck, data); return; }
                if (!(RwtSendForTest?.Invoke(KmhProtocol.Kind.RwtTransferAck, data) ?? KmhDispatcher.SendOnRwtConnection(KmhProtocol.Kind.RwtTransferAck, data)))
                    KmhLog.Warn("Transfers: confirmation not sent; the server offers the delivery again at the next load.");
            }
            catch (Exception ex) { KmhLog.Warn($"Transfers: acknowledgement not sent ({ex.Message})."); }
        }

        // The server drops its copy on "placed", "returned" or "traded", so it hears each only behind the upload of a save that holds the outcome.
        internal static void AckAfterSave(string id, string hash, string outcome, bool save)
        {
            lock (_afterSave) _afterSave.Add((id ?? "", hash, outcome));
            if (save) KmhMainThread.Later(() => LongEventHandler.ExecuteWhenFinished(() => Features.Treasury.KmhSaveNow.SaveForWorldChange("a transfer was settled")));
        }

        internal static int AcksWaiting { get { lock (_afterSave) return _afterSave.Count; } }

        internal static void AfterSaveSent()
        {
            List<(string Id, string Hash, string Outcome)> due;
            lock (_afterSave)
            {
                if (_afterSave.Count == 0) return;
                due = _afterSave.ToList();
                _afterSave.Clear();
            }
            foreach ((string id, string hash, string outcome) in due) Ack(id, hash, outcome);
        }

        internal static void ResetAcksForTest() { lock (_afterSave) _afterSave.Clear(); }

        // What this save already did with an announced delivery: settled, still held here, or nothing (null), so it is asked for.
        internal static string HaveOutcome(string kind, string note)
            => kind == null ? null : kind == WorldComponent_KmhTransfers.Received ? (note == "returned" ? "returned" : "placed") : "held";

        internal static void Expect(Dictionary<string, List<string>> expected, string hash, string id)
        {
            if (string.IsNullOrEmpty(hash) || string.IsNullOrEmpty(id)) return;
            if (!expected.TryGetValue(hash, out List<string> ids)) expected[hash] = ids = new List<string>();
            if (!ids.Contains(id)) ids.Add(id);
        }

        internal static string TakeExpected(Dictionary<string, List<string>> expected, string hash)
        {
            if (hash == null || !expected.TryGetValue(hash, out List<string> ids) || ids.Count == 0) return "";
            string id = ids[0];
            ids.RemoveAt(0);
            if (ids.Count == 0) expected.Remove(hash);
            return id;
        }

        internal static void Forget(Dictionary<string, List<string>> expected, string id)
        {
            foreach (string h in expected.Where(kv => kv.Value.Remove(id) && kv.Value.Count == 0).Select(kv => kv.Key).ToList()) expected.Remove(h);
        }

        // The server names a delivery before sending it: one this save already holds is answered from the save, anything else is asked for.
        private static void OnAnnounce(KmhEnvelope env)
        {
            string id = env?.GetString("i") ?? "";
            if (id.Length == 0) return;
            if (env.GetBool("n") == true) { Forget(_expected, id); return; }
            // Not loaded yet: the server announces it again once this game says it is ready.
            if (_readyFor != Current.Game || Current.Game == null) return;
            WorldComponent_KmhTransfers esc = Escrow;
            if (esc == null) return;
            string hash = env.GetString("h") ?? "";
            WorldComponent_KmhTransfers.Entry have = esc.ById(id);
            string outcome = HaveOutcome(have?.Kind, have?.Note);
            if (outcome == "held") { Ack(id, hash, outcome); return; }
            if (outcome != null) { AckAfterSave(id, hash, outcome, save: false); return; }
            Expect(_expected, hash, id);
            KmhDispatcher.Send(KmhProtocol.Kind.RwtTransferReady, new { i = id });
        }

        private static string OpenIdFor(string hash) => _openHash == hash ? _openId : "";

        private static void Letter(string key, string english, string body, LetterDef def)
            => Find.LetterStack?.ReceiveLetter(UI.KmhText.Get(key + "_Title", english), body, def ?? LetterDefOf.NeutralEvent);

        // RWT runs each reply on whatever transfer is open, so a late or foreign one cancels, completes or recovers the wrong things.
        private static bool GuardReply(byte[] __1)
        {
            if (_replay || __1 == null) return true;
            try
            {
                object p = _decode.Invoke(null, new object[] { __1, true });
                if (p == null) return true;
                int step = StepOf(p);
                if (step == Request) return true;
                object mine = Out();
                string hash = step == ReRequest ? null : HashOf(p);
                string verdict = step == ReRequest ? ReplyVerdict(step, null, null, OwnTradeOpen() && !CalledOff(FromTileOf(p)))
                                                   : ReplyVerdict(step, hash, mine == null ? null : HashOf(mine), false);
                if (verdict == RefuseCounter)
                {
                    _step.SetValue(p, Enum.ToObject(_step.PropertyType, ReReject));
                    Send(p);
                    Guarded++;
                    KmhLog.Info($"Transfers: refused a counter-offer from tile {FromTileOf(p)} to a trade that is not open here; its things go back to that player.");
                    return false;
                }
                if (verdict == Pass)
                {
                    if (step == Accept && mine != null && GiftLike(ModeOf(mine)) && !Empty(mine))
                    {
                        WorldComponent_KmhTransfers esc = Escrow;
                        if (esc != null && esc.Take(WorldComponent_KmhTransfers.Returning, hash) == null)
                            esc.Remember(WorldComponent_KmhTransfers.Sent, hash, ModeOf(mine), FromTileOf(mine), ToTileOf(mine));
                    }
                    // The server keeps a trade answer's things owed until a save holding what RWT now does with them has gone up.
                    if (TradeAnswer(step, mine != null && !GiftLike(ModeOf(mine)))) AckAfterSave("", hash, "traded", save: true);
                    return true;
                }
                Guarded++;
                KmhLog.Info($"Transfers: ignored step {step} for a transfer that is not open here - RWT would have applied it to {(Busy ? "the open one" : "nothing")}.");
                return false;
            }
            catch (Exception ex)
            {
                KmhLog.Warn($"Transfers: reply check threw ({ex.GetType().Name}: {ex.Message}) - RWT handles it.");
                return true;
            }
        }

        internal const string Pass = "pass", RefuseCounter = "refuse counter", Ignore = "ignore";

        internal static bool TradeAnswer(int step, bool tradeOpen) => tradeOpen && (step == Reject || step == ReAccept || step == ReReject);

        // A counter-offer only to this player's own open trade; any other reply only to the transfer whose manifest it carries.
        internal static string ReplyVerdict(int step, string hash, string openHash, bool ownTradeOpen)
        {
            if (step == Request) return Pass;
            if (step == ReRequest) return ownTradeOpen ? Pass : RefuseCounter;
            return openHash != null && hash == openHash ? Pass : Ignore;
        }

        internal const string ToRwt = "rwt", PlaceReturned = "place returned", HoldIt = "hold", DeclineTrade = "decline trade";

        // What happens to an incoming request: a gift is never left to RWT while it would destroy it. A repeat never gets here:
        // the server announces each delivery first, and one this save already holds is answered from the save.
        internal static string RequestVerdict(bool giftLike, bool trade, bool busy, bool auto, bool sentFromHere)
        {
            if (giftLike)
            {
                if (sentFromHere) return PlaceReturned;
                return busy || auto ? HoldIt : ToRwt;
            }
            return trade && (busy || auto) ? DeclineTrade : ToRwt;
        }

        private static bool OwnTradeOpen()
        {
            object mine = Out();
            return Busy && mine != null && ModeOf(mine) == Trade && StepOf(mine) == Request && !Empty(mine);
        }

        private static bool CalledOff(int tile)
        {
            float now = Time.realtimeSinceStartup;
            foreach (int stale in _calledOff.Where(kv => now - kv.Value > 3600f).Select(kv => kv.Key).ToList()) _calledOff.Remove(stale);
            return _calledOff.ContainsKey(tile);
        }

        // Busy or auto-reject: RWT rejects with the receiver's OWN manifest, wipes its open transfer, and destroys gifts outright.
        private static bool OnRequest(object __0, bool __1)
        {
            if (_replay || __0 == null) return true;
            try
            {
                if (__1)
                {
                    if (SendUnknownBack(__0, true, Rebound, null, "")) return false;
                    if (AutoReject) { _autoReject.SetValue(null, false); _restoreAutoReject = true; }
                    return true;
                }
                int mode = ModeOf(__0);
                bool busy = Busy, auto = AutoReject, gift = GiftLike(mode);
                WorldComponent_KmhTransfers esc = gift ? Escrow : null;
                if (gift && esc == null) return true;
                string hash = gift ? HashOf(__0) : null;
                // The id this game asked for with these contents; none when the server never announced it.
                string id = gift ? TakeExpected(_expected, hash) : "";
                if (gift && TakeAwaited(__0, hash, id)) return false;
                string verdict = RequestVerdict(gift, mode == Trade, busy, auto, gift && esc.Has(WorldComponent_KmhTransfers.Sent, hash));
                if (verdict != PlaceReturned && SendUnknownBack(__0, false, mode, hash, id)) return false;
                switch (verdict)
                {
                    case PlaceReturned:
                        esc.Take(WorldComponent_KmhTransfers.Sent, hash);
                        PlaceOrPark(__0, null, UI.KmhText.Get("KMH_Transfer_Back_Body", "A gift you sent was declined and came back to you."), ours: true);
                        esc.Remember(WorldComponent_KmhTransfers.Received, hash, mode, FromTileOf(__0), ToTileOf(__0), "placed", id);
                        AckAfterSave(id, hash, "placed", save: true);
                        return false;
                    case HoldIt:
                        esc.Add(WorldComponent_KmhTransfers.Queued, mode, FromTileOf(__0), ToTileOf(__0), ThingsOf(__0), PawnsOf(__0), id: id);
                        Ack(id, hash, "held");
                        KmhLog.Info($"Transfers: a gift arrived while {(busy ? "another transfer was open" : "auto-reject is on")} - held instead of destroyed.");
                        return false;
                    case DeclineTrade:
                        Send(NewPacket(Trade, Reject, FromTileOf(__0), ToTileOf(__0), ThingsOf(__0), PawnsOf(__0)));
                        KmhLog.Info($"Transfers: declined a trade while {(busy ? "another transfer was open" : "auto-reject is on")}; its things go back to the sender.");
                        return false;
                    default:
                        if (gift) { _openId = id; _openHash = hash; }
                        return true;
                }
            }
            catch (Exception ex)
            {
                KmhLog.Warn($"Transfers: incoming request check threw ({ex.GetType().Name}: {ex.Message}) - RWT handles it.");
                return true;
            }
        }

        private static void AfterRequest()
        {
            if (!_restoreAutoReject) return;
            _restoreAutoReject = false;
            _autoReject.SetValue(null, true);
        }

        // RWT puts things back into whichever caravan was last clicked and swallows each failure, so they vanish with no trace.
        private static bool OnRecover(object __0)
        {
            if (_replay) return true;
            try
            {
                object mine = Out();
                if (Empty(mine)) return false;
                bool returning = Escrow?.Take(WorldComponent_KmhTransfers.Returning, HashOf(mine)) != null;
                Caravan c = _caravan?.GetValue(null) as Caravan;
                bool toCaravan = !returning && Convert.ToInt32(__0) == ToCaravan && ModeOf(mine) != Pod && c != null && c.Spawned && !c.Destroyed && c.IsPlayerControlled;
                PlaceOrPark(mine, toCaravan ? c : null, returning
                    ? UI.KmhText.Get("KMH_Transfer_Kept_Body", "A gift you declined could not go back, because its sender is offline or gone. You keep it.")
                    : UI.KmhText.Get("KMH_Transfer_Recovered_Body", "A transfer did not go through. Your things are back."), ours: !returning);
                _awaited = null;
                return false;
            }
            catch (Exception ex)
            {
                KmhLog.Warn($"Transfers: putting things back threw ({ex.GetType().Name}: {ex.Message}).");
                return false;
            }
        }

        // Caravan if asked and valid, else the home map, else any caravan of the player's, else held in the save until a colony exists.
        private static void PlaceOrPark(object packet, Caravan caravan, string body, string title = null, bool ours = false)
        {
            Map home = Find.AnyPlayerHomeMap;
            Caravan any = caravan ?? (home == null ? Find.WorldObjects?.Caravans?.FirstOrDefault(x => x != null && x.IsPlayerControlled && x.Spawned) : null);
            if (home == null && any == null)
            {
                Escrow?.Add(WorldComponent_KmhTransfers.Parked, ModeOf(packet), FromTileOf(packet), ToTileOf(packet), ThingsOf(packet), PawnsOf(packet));
                Letter("KMH_Transfer_Held", "Things held", body + "\n\n" + UI.KmhText.Get("KMH_Transfer_Held_Body", "You have no colony or caravan to put them in, so they wait in your save and arrive at your next colony."), LetterDefOf.NeutralEvent);
                return;
            }
            List<Thing> things;
            _ours = ours;
            try { things = _items.Invoke(null, new[] { packet }) as List<Thing> ?? new List<Thing>(); }
            finally { _ours = false; }
            Place(things, caravan ?? (home == null ? any : null), home);
            if (title != null) Find.LetterStack.ReceiveLetter(title, body, LetterDefOf.PositiveEvent);
            else Letter("KMH_Transfer_Back", "Things returned", body, LetterDefOf.NeutralEvent);
        }

        private static void Place(List<Thing> things, Caravan caravan, Map home)
        {
            var left = new List<Thing>();
            foreach (Thing t in things)
            {
                if (t == null) continue;
                try
                {
                    // RWT makes everyone it puts into a caravan a colonist, prisoners included.
                    if (caravan != null && t is Pawn held && held.IsPrisoner)
                    {
                        if (!Find.WorldPawns.Contains(held)) Find.WorldPawns.PassToWorld(held);
                        caravan.AddPawn(held, false);
                    }
                    else if (caravan != null) _toCaravan.Invoke(null, new object[] { t, caravan });
                    else _toMap.Invoke(null, new object[] { t, home, (IntVec3)_spot.Invoke(null, new object[] { home }) });
                }
                catch (Exception ex)
                {
                    KmhLog.Warn($"Transfers: placing {t.LabelCap} failed ({ex.InnerException?.Message ?? ex.Message}) - dropping it in by pod instead.");
                    if (!t.Spawned && !t.Destroyed) left.Add(t);
                }
            }
            if (left.Count == 0) return;
            Map map = home ?? Find.AnyPlayerHomeMap;
            if (map != null) DropPodUtility.DropThingsNear(DropCellFinder.TradeDropSpot(map), map, left, canRoofPunch: false, forbid: false);
            else if (caravan != null) foreach (Thing t in left) caravan.AddPawnOrItem(t, true);
        }

        // RWT stamps the sender's home tile on every request; with no colony it throws after the things were already taken.
        private static bool BeforeSend()
        {
            if (_replay || Find.AnyPlayerHomeMap != null) return true;
            try
            {
                OnRecover(ToCaravan);
                Finish(false);
                Messages.Message(UI.KmhText.Get("KMH_Transfer_NoColony", "You need a colony to trade with other players. Your things were put back."), MessageTypeDefOf.RejectInput, false);
                return false;
            }
            catch (Exception ex)
            {
                KmhLog.Warn($"Transfers: no-colony check threw ({ex.Message}).");
                return true;
            }
        }

        // RWT sends a caravan pawn with everything it carries, including cargo the player never picked.
        private static void MoveCargoOff(Thing __0)
        {
            try
            {
                if (!(__0 is Pawn p) || p.inventory == null || p.inventory.innerContainer.Count == 0) return;
                Caravan c = p.GetCaravan();
                if (c == null) return;
                List<Pawn> others = c.PawnsListForReading.Where(x => x != p && !x.Dead).ToList();
                if (others.Count > 0) CaravanInventoryUtility.MoveAllInventoryToSomeoneElse(p, others);
            }
            catch (Exception ex) { KmhLog.Warn($"Transfers: moving cargo off a traded pawn threw ({ex.Message}) - it leaves with its pack."); }
        }

        // Declining a gift destroys it in RWT; it goes back to the sender instead, as a gift of its own.
        private static bool OnListingReject(object __instance)
        {
            if (_replay) return true;
            try
            {
                if (_listingMode == null) return true;
                int mode = Convert.ToInt32(_listingMode.GetValue(__instance));
                if (StaleCounter(mode, Busy, Empty(In()))) { (__instance as Window)?.Close(true); return false; }
                if (!GiftLike(mode)) return true;
                object p = In();
                WorldComponent_KmhTransfers esc = Escrow;
                if (Empty(p) || esc == null) return true;
                string hash = HashOf(p);
                string id = esc.Take(Open, hash)?.Id ?? OpenIdFor(hash);
                _openId = ""; _openHash = null;
                esc.Add(WorldComponent_KmhTransfers.Returning, ModeOf(p), FromTileOf(p), ToTileOf(p), ThingsOf(p), PawnsOf(p));
                esc.Remember(WorldComponent_KmhTransfers.Received, hash, ModeOf(p), FromTileOf(p), ToTileOf(p), "returned", id);
                Finish(false);
                (__instance as Window)?.Close(true);
                AckAfterSave(id, hash, "returned", save: true);
                return false;
            }
            catch (Exception ex)
            {
                KmhLog.Warn($"Transfers: declining a gift threw ({ex.Message}) - RWT handles it.");
                return true;
            }
        }

        private static bool OnListingAccept(object __instance, out string __state)
        {
            __state = null;
            if (_replay || _listingMode == null) return true;
            try
            {
                int mode = Convert.ToInt32(_listingMode.GetValue(__instance));
                // RWT places the counter-offer's things from the dialog's own list, even after the trade was called off.
                if (StaleCounter(mode, Busy, Empty(In())))
                {
                    (__instance as Window)?.Close(true);
                    Messages.Message(UI.KmhText.Get("KMH_Transfer_TradeGone", "This trade is no longer open, so nothing was exchanged."), MessageTypeDefOf.RejectInput, false);
                    KmhLog.Info("Transfers: refused accepting a counter-offer whose trade was already closed.");
                    return false;
                }
                if (mode == Rebound) return AcceptCounter(__instance);
                if (!GiftLike(mode)) return true;
                object p = In();
                __state = Empty(p) ? null : HashOf(p);
                if (__state == null || Find.AnyPlayerHomeMap != null) return true;
                PlaceOrPark(p, null, UI.KmhText.Get("KMH_Transfer_Accepted_Body", "You accepted a gift."));
                Finish(true);
                (__instance as Window)?.Close(true);
                return false;
            }
            catch (Exception ex)
            {
                KmhLog.Warn($"Transfers: accepting a gift threw ({ex.Message}) - RWT handles it.");
                return true;
            }
        }

        internal static bool StaleCounter(int listingMode, bool busy, bool incomingEmpty) => listingMode == Rebound && (!busy || incomingEmpty);

        // Only this player's own unanswered offer: its things wait only in memory, and nobody can take them without this game's answer.
        internal static bool PutsBackBeforeSave(bool busy, int mode, int step, bool empty) => busy && mode == Trade && step == Request && !empty;

        private static object _offerAtDrop;

        // RWT clears its open transfer right after a lost connection, before "Save game?" is answered.
        internal static void NoteOpenOffer()
        {
            _offerAtDrop = null;
            if (!Applied) return;
            try
            {
                object mine = Out();
                if (mine != null && PutsBackBeforeSave(Busy, ModeOf(mine), StepOf(mine), Empty(mine))) _offerAtDrop = mine;
            }
            catch (Exception) { _offerAtDrop = null; }
        }

        // "Save game? Yes": the open offer's things go back first, or the save is written without them.
        internal static void PutBackOpenOffer()
        {
            object offer = _offerAtDrop;
            _offerAtDrop = null;
            if (offer == null || Empty(offer)) return;
            try
            {
                PlaceOrPark(offer, null, UI.KmhText.Get("KMH_Transfer_Recovered_Body", "A transfer did not go through. Your things are back."), ours: true);
                KmhLog.Info("Transfers: the connection was lost with a trade offer open; its things were put back before saving.");
            }
            catch (Exception ex) { KmhLog.Warn($"Transfers: putting back an open trade offer before saving threw ({ex.InnerException?.Message ?? ex.Message})."); }
        }

        private static void AfterListingAccept(string __state)
        {
            if (__state == null) return;
            WorldComponent_KmhTransfers esc = Escrow;
            if (esc == null) return;
            string id = esc.Take(Open, __state)?.Id ?? OpenIdFor(__state);
            _openId = ""; _openHash = null;
            esc.Remember(WorldComponent_KmhTransfers.Received, __state, Gift, -1, -1, "placed", id);
            AckAfterSave(id, __state, "placed", save: false);
        }

        // RWT walks each pod by index while every transfer destroys and removes an entry, so every other stack is skipped and lost.
        private static bool TakeAllFromPods(IEnumerable<IThingHolder> __0)
        {
            try
            {
                _mode.SetValue(Out(), Enum.ToObject(_mode.PropertyType, Pod));
                foreach (IThingHolder holder in __0?.ToList() ?? new List<IThingHolder>())
                    foreach (Thing t in holder.GetDirectlyHeldThings().ToList())
                        _add.Invoke(null, new object[] { t, t.stackCount });
            }
            catch (Exception ex) { KmhLog.Error($"Transfers: taking things from gift pods threw ({ex.InnerException?.Message ?? ex.Message})."); }
            return false;
        }

        // With another transfer open RWT does nothing and the game then clears the pods: the contents come home instead.
        private static bool PodArrived(List<ActiveTransporterInfo> __0)
        {
            if (!Busy || __0 == null) return true;
            try
            {
                var things = new List<Thing>();
                foreach (ActiveTransporterInfo info in __0)
                {
                    if (info?.innerContainer == null) continue;
                    things.AddRange(info.innerContainer.ToList());
                    info.innerContainer.Clear();
                }
                Map home = Find.AnyPlayerHomeMap;
                Caravan any = home == null ? Find.WorldObjects?.Caravans?.FirstOrDefault(x => x != null && x.IsPlayerControlled && x.Spawned) : null;
                if (home != null) DropPodUtility.DropThingsNear(DropCellFinder.TradeDropSpot(home), home, things, canRoofPunch: false, forbid: false);
                else if (any != null) foreach (Thing t in things) any.AddPawnOrItem(t, true);
                else Park(things);
                Letter("KMH_Transfer_PodsBack", "Gift pods came back",
                    UI.KmhText.Get("KMH_Transfer_PodsBack_Body", "Your gift pods arrived while another transfer was open, so they could not be handed over. Their contents came back to you."), LetterDefOf.NeutralEvent);
                return false;
            }
            catch (Exception ex)
            {
                KmhLog.Warn($"Transfers: bringing gift pods back threw ({ex.Message}).");
                return true;
            }
        }

        private static void Park(List<Thing> things)
        {
            if (_serialize == null || Escrow == null) return;
            var ts = new List<string>();
            var ps = new List<string>();
            Type kind = _serialize.GetParameters()[1].ParameterType;
            foreach (Thing t in things)
            {
                bool pawn = t is Pawn;
                // Two parameters from RWT 26.12.31.1, four before.
                object[] args = _serialize.GetParameters().Select(x => x.HasDefaultValue ? x.DefaultValue : null).ToArray();
                args[0] = t;
                args[1] = Enum.ToObject(kind, pawn ? 1 : 0);
                (pawn ? ps : ts).Add((string)_serialize.Invoke(null, args));
            }
            Escrow.Add(WorldComponent_KmhTransfers.Parked, Pod, -1, -1, ts, ps);
            foreach (Thing t in things) if (!t.Destroyed) t.Destroy();
        }

        // RWT's pod action cannot be saved, so a gift in flight at a save loads with no action and its contents are lost on arrival.
        private static void RestorePodGift(TravellingTransporters __instance)
        {
            if (_podCtor == null || _rtSettlementAt == null || __instance == null) return;
            try
            {
                Traverse t = Traverse.Create(__instance);
                if (t.Field("arrived").GetValue<bool>() || t.Field("arrivalAction").GetValue() != null) return;
                PlanetTile dest = t.Field("destinationTile").GetValue<PlanetTile>();
                if (!Patch_RwtWorldSweep.OnSurface(dest)) return;
                object settlement = _rtSettlementAt.Invoke(null, new object[] { dest.tileId });
                if (settlement == null) return;
                t.Field("arrivalAction").SetValue(_podCtor.Invoke(new[] { settlement }));
                KmhLog.Info($"Transfers: gift pods saved in flight to tile {dest.tileId} got their delivery back.");
            }
            catch (Exception ex) { KmhLog.Warn($"Transfers: restoring a pod gift threw ({ex.Message})."); }
        }

        // RWT's wait has no way out; the sender of an unanswered request can call it off, and every late answer is then refused.
        private static void CancelButton(Window __instance, Rect __0)
        {
            try
            {
                object mine = Busy ? Out() : null;
                if (mine == null || StepOf(mine) != Request || ModeOf(mine) == Rebound || Empty(mine)) { _waitSince = -1f; return; }
                if (_waitSince < 0f) _waitSince = Time.realtimeSinceStartup;
                if (Time.realtimeSinceStartup - _waitSince < CancelAfterSeconds) return;
                Rect b = new Rect(__0.x + (__0.width - 180f) / 2f, __0.yMax - 30f, 180f, 28f);
                if (Widgets.ButtonText(b, UI.KmhText.Get("KMH_Transfer_CallOff", "Call off the transfer"))) CallOff(__instance, false);
            }
            catch (Exception ex) { KmhLog.Warn($"Transfers: wait dialog button threw ({ex.Message})."); }
        }

        private static void CallOff(Window wait, bool refused)
        {
            object mine = Out();
            _calledOff[ToTileOf(mine)] = Time.realtimeSinceStartup;
            OnRecover(ToCaravan);
            Finish(false);
            wait?.Close(true);
            _waitSince = -1f;
            KmhLog.Info(refused ? "Transfers: the server refused a transfer request; the sender's things were put back."
                                : "Transfers: the player called off an unanswered transfer; any late answer to it will be refused.");
        }

        // A refused request (cooldown, partner gone) leaves RWT's transfer open with the things already destroyed.
        private static void AfterRefusal()
        {
            try
            {
                object mine = Busy ? Out() : null;
                if (mine == null || StepOf(mine) != Request || ModeOf(mine) == Rebound || Empty(mine)) return;
                CallOff(null, true);
            }
            catch (Exception ex) { KmhLog.Warn($"Transfers: refused request check threw ({ex.Message})."); }
        }

        // Called every frame; held gifts open, declined gifts go back and held things arrive once no transfer or load is in the way.
        internal static void Pump()
        {
            if (!Applied || Time.realtimeSinceStartup < _nextPump) return;
            _nextPump = Time.realtimeSinceStartup + 1f;
            try
            {
                if (Current.ProgramState != ProgramState.Playing || LongEventHandler.AnyEventNowOrWaiting) return;
                WorldComponent_KmhTransfers esc = Escrow;
                if (esc == null) return;
                if (_readyFor != Current.Game && KmhCapabilities.Has(KmhCapabilities.RwtTransfers))
                {
                    // Set first: the announcements this asks for may be handled before Send returns.
                    Game was = _readyFor;
                    _readyFor = Current.Game;
                    _expected.Clear();
                    _openId = ""; _openHash = null;
                    if (!KmhDispatcher.Send(KmhProtocol.Kind.RwtTransferReady, new { })) _readyFor = was;
                }
                ReopenAbandoned(esc);
                WorldComponent_KmhTransfers.Entry parked = esc.First(WorldComponent_KmhTransfers.Parked);
                if (parked != null && (Find.AnyPlayerHomeMap != null || Find.WorldObjects?.Caravans?.Any(x => x != null && x.IsPlayerControlled && x.Spawned) == true))
                {
                    esc.Remove(parked);
                    PlaceOrPark(NewPacket(parked.Mode, Request, parked.FromTile, parked.ToTile, parked.Things, parked.Pawns), null,
                        UI.KmhText.Get("KMH_Transfer_Arrived_Body", "Things held in your save while you had no colony have arrived."), ours: parked.FromTile == -1);
                    return;
                }
                if (Busy || Find.WindowStack.WindowsForcePause) return;
                WorldComponent_KmhTransfers.Entry back = esc.First(WorldComponent_KmhTransfers.Returning);
                if (back != null) { SendBack(esc, back); return; }
                WorldComponent_KmhTransfers.Entry held = esc.First(WorldComponent_KmhTransfers.Queued);
                if (held == null) return;
                if (AutoReject) { held.Kind = WorldComponent_KmhTransfers.Returning; return; }
                held.Kind = Open;
                _replay = true;
                try { _receiveRequest.Invoke(null, new[] { NewPacket(held.Mode, Request, held.FromTile, held.ToTile, held.Things, held.Pawns), (object)false }); }
                finally { _replay = false; }
            }
            catch (Exception ex) { KmhLog.Warn($"Transfers: pump threw ({ex.GetType().Name}: {ex.Message})."); }
        }

        // A listing still marked open when no transfer is: the game was left or reloaded with it up.
        private static void ReopenAbandoned(WorldComponent_KmhTransfers esc)
        {
            string current = Busy ? HashOf(In()) : null;
            foreach (WorldComponent_KmhTransfers.Entry e in esc.Of(Open).ToList())
                if (e.Hash != current) e.Kind = WorldComponent_KmhTransfers.Queued;
        }

        private static void SendBack(WorldComponent_KmhTransfers esc, WorldComponent_KmhTransfers.Entry e)
        {
            Map home = Find.AnyPlayerHomeMap;
            if (_rtSettlementAt == null || _rtSettlementAt.Invoke(null, new object[] { e.FromTile }) == null || _waitCtor == null || _push == null)
            {
                esc.Remove(e);
                PlaceOrPark(NewPacket(e.Mode, Request, e.FromTile, e.ToTile, e.Things, e.Pawns), null,
                    UI.KmhText.Get("KMH_Transfer_Kept_Body", "A gift you declined could not go back, because its sender is offline or gone. You keep it."));
                return;
            }
            object p = NewPacket(Gift, Request, home != null ? home.Tile.tileId : e.ToTile, e.FromTile, e.Things, e.Pawns);
            _out.SetValue(null, p);
            _busy.SetValue(null, true);
            _push.Invoke(null, new[] { _waitCtor.Invoke(new object[] { UI.KmhText.Get("KMH_Transfer_Returning", "Returning a gift...") }) });
            Send(p);
            KmhLog.Info($"Transfers: returning a declined gift to tile {e.FromTile}.");
        }
    }
}
