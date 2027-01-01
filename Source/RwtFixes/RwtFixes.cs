using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using RTClient.Defs;
using RTClient.Dialogs;
using RTClient.Dialogs.Default;
using RTClient.Dialogs.Marketplace;
using RTClient.Hooks.TCPNetwork;
using RTClient.Managers;
using RTClient.Misc;
using RTClient.PacketManagers;
using RTClient.Patches;
using RTNetwork.Components;
using RTNetwork.Packets;
using RTShared.Files.Default;
using RTShared.Files.Marketplace;
using RTShared.Misc;
using UnityEngine;
using Verse;

namespace KMHPatch.RwtFixes
{
    public static class Fixes
    {
        internal static Harmony H;

        public static void Install(Action<string> log)
        {
            H = new Harmony("knappe.kmh.rwtfixes");
            var parts = new (string, Action)[]
            {
                ("map upload", MapUpload.Install), ("placing and paying", Things.Install), ("pawn conversion", Convert.Install), ("refunds", Owed.Install), ("aid", Aid.Install),
                ("market", Market.Install), ("events and rewards", Events.Install), ("roads and rivers", Roads.Install), ("caravans", Caravans.Install),
                ("saving", Saving.Install), ("world setup", Setup.Install), ("raids", Raids.Install), ("leaving", Leaving.Install),
            };
            var off = new List<string>();
            foreach ((string name, Action install) in parts)
                try { install(); } catch (Exception e) { off.Add($"{name} ({(e.InnerException ?? e).Message})"); }
            log($"{parts.Length - off.Count} of {parts.Length} parts on" + (off.Count == 0 ? "" : "; off: " + string.Join(", ", off)));
        }

        internal static MethodInfo M(Type t, string name) => AccessTools.DeclaredMethod(t, name) ?? throw new MissingMethodException(t.Name, name);
        private static HarmonyMethod Mine(Type t, string name) => name == null ? null : new HarmonyMethod(AccessTools.Method(t, name));
        internal static void Hook(Type mine, MethodBase target, string pre = null, string post = null, string fin = null, string il = null)
            => H.Patch(target, Mine(mine, pre), Mine(mine, post), Mine(mine, il), Mine(mine, fin));

        internal static IEnumerable<CodeInstruction> Swap(IEnumerable<CodeInstruction> code, MethodInfo from, MethodInfo to)
        {
            int n = 0;
            List<CodeInstruction> all = code.ToList();
            foreach (CodeInstruction c in all) if (c.Calls(from)) { c.opcode = System.Reflection.Emit.OpCodes.Call; c.operand = to; n++; }
            if (n == 0) throw new InvalidOperationException(from.Name + " not found");
            return all;
        }

        internal static void CloseWait()
        {
            if (DLG_Wait.Instance != null && Find.WindowStack.IsOpen(DLG_Wait.Instance)) DLG_Wait.Instance.Close();
        }

        internal static void Tell(string text) => DLG_Base.PushNewDialog(new DLG_Message("MESSAGE", new[] { text }));

        private static readonly MethodInfo ToText = M(typeof(ScribeManager), "SerializeToString");

        // RWT 26.12.31.1 dropped two of its optional parameters.
        internal static string Text(Thing thing)
        {
            object[] args = ToText.GetParameters().Select(p => p.HasDefaultValue ? p.DefaultValue : null).ToArray();
            args[0] = thing;
            try { return (string)ToText.Invoke(null, args); }
            catch (TargetInvocationException e) { Log.Warning($"{thing} could not be written down: {e.InnerException}"); return null; }
        }

        internal static Map Home() => Find.AnyPlayerHomeMap ?? Find.Maps.FirstOrDefault(RimworldManager.CheckIfMapHasPlayerPawns);
        public static Map Here() => Find.CurrentMap ?? Home();

        internal static void Deliver(Thing thing, Map map = null, Caravan caravan = null)
        {
            if (thing == null) return;
            if (thing.def.CanHaveFaction && thing.Faction == null) thing.SetFactionDirect(Faction.OfPlayer);
            if (caravan != null && !caravan.Destroyed) { RimworldManager.PlaceThingIntoCaravan(thing, caravan); return; }
            map = map ?? Home();
            if (map != null) { RimworldManager.PlaceThingIntoMap(thing, map, RimworldManager.GetTransferLocationInMap(map)); return; }
            caravan = Find.WorldObjects.Caravans.FirstOrDefault(c => c.IsPlayerControlled);
            if (caravan != null) RimworldManager.PlaceThingIntoCaravan(thing, caravan);
            else Log.Error($"No colony or caravan to put {thing.LabelCap} into.");
        }

        internal static Thing Silver(int amount)
        {
            Thing s = ThingMaker.MakeThing(ThingDefOf.Silver);
            s.stackCount = amount;
            return s;
        }
    }

    internal static class MapUpload
    {
        internal static void Install() => Fixes.Hook(typeof(MapUpload), Fixes.M(typeof(PM_Map), "SendMapToServer"), pre: nameof(Before), fin: nameof(After));

        private static void Before(Map map, out List<Thing> __state) => __state = map.listerThings.AllThings.Where(t => t.def.CanHaveFaction && t.Faction == Faction.OfPlayer).ToList();

        private static Exception After(Map map, List<Thing> __state, Exception __exception)
        {
            if (__exception == null) return null;
            foreach (Thing t in __state ?? new List<Thing>()) if (t.Faction != Faction.OfPlayer) t.SetFactionDirect(Faction.OfPlayer);
            Log.Warning($"The map of tile {map?.Tile} was not uploaded: {__exception}");
            return null;
        }
    }

    internal static class Things
    {
        internal static void Install()
        {
            Type rw = typeof(RimworldManager);
            Fixes.Hook(typeof(Things), Fixes.M(rw, "PlaceThingIntoMap"), pre: nameof(Place));
            Fixes.Hook(typeof(Things), Fixes.M(rw, "RemoveThingFromSettlement"), pre: nameof(Take));
            // RWT 26.12.31.1 no longer asks for a talker, so there is nothing to correct there.
            if (AccessTools.Method(rw, "GetIfSocialPawnInCaravan") == null) return;
            Fixes.Hook(typeof(Things), Fixes.M(rw, "GetIfSocialPawnInCaravan"), pre: nameof(SocialInCaravan));
            Fixes.Hook(typeof(Things), Fixes.M(rw, "CheckIfSocialPawnInMap"), pre: nameof(SocialInMap));
            Fixes.Hook(typeof(Things), Fixes.M(rw, "GetNegotiatorAtMap"), pre: nameof(Negotiator));
        }

        private static bool Place(Thing thing, Map map, IntVec3 position)
        {
            if (thing is Pawn) return true;
            IntVec3 spot = position != IntVec3.Invalid ? position : map.Center;
            if (!DropCellFinder.TryFindDropSpotNear(spot, map, out IntVec3 cell, false, true)) cell = CellFinderLoose.RandomCellWith(c => c.Standable(map) && !c.Fogged(map), map);
            while (thing.stackCount > thing.def.stackLimit) Put(thing.SplitOff(thing.def.stackLimit), cell, map);
            Put(thing, cell, map);
            return false;
        }

        private static void Put(Thing t, IntVec3 cell, Map map)
        {
            if (!GenPlace.TryPlaceThing(t, cell, map, ThingPlaceMode.Near, null, null, t.Rotation)) TradeUtility.SpawnDropPod(cell, map, t);
        }

        private static bool Take(Map map, ThingDef thingDef, int requiredQuantity)
        {
            int left = requiredQuantity;
            foreach (Map m in new[] { map }.Concat(Find.Maps.Where(x => x != map && x.IsPlayerHome)).Where(x => x != null).ToList())
            {
                List<Thing> all = m.listerThings.ThingsOfDef(thingDef).Where(t => t.Spawned && !t.Position.Fogged(m)).ToList();
                foreach (Thing t in all.OrderBy(t => t.IsInAnyStorage() ? 0 : 1)) if (!Use(t, ref left)) return false;
            }
            foreach (Caravan c in Find.WorldObjects.Caravans.Where(c => c.IsPlayerControlled).ToList())
                foreach (Thing t in CaravanInventoryUtility.AllInventoryItems(c).Where(t => t.def == thingDef).ToList()) if (!Use(t, ref left)) return false;
            if (left > 0) Log.Warning($"{left} of {requiredQuantity} {thingDef.label} could not be found to pay with.");
            return false;
        }

        private static bool Use(Thing t, ref int left)
        {
            if (left <= 0) return false;
            int n = Mathf.Min(left, t.stackCount);
            t.SplitOff(n).Destroy();
            left -= n;
            return left > 0;
        }

        private static bool Social(Pawn p) => p.IsColonist && p.skills?.GetSkill(SkillDefOf.Social) is SkillRecord s && !s.PermanentlyDisabled;
        private static bool SocialInCaravan(Caravan caravan, ref Pawn __result) { __result = caravan.PawnsListForReading.FirstOrDefault(Social); return false; }
        private static bool SocialInMap(Map map, ref bool __result) { __result = map != null && map.mapPawns.AllPawns.Any(Social); return false; }
        private static bool Negotiator(Map map, ref Pawn __result) { __result = (map ?? Fixes.Home())?.mapPawns.AllPawns.FirstOrDefault(Social); return false; }
    }

    internal static class Convert
    {
        private struct Was { public Thing Thing; public int Count; public int Id; public bool Idle; }

        internal static void Install()
        {
            Fixes.Hook(typeof(Convert), Fixes.M(typeof(ScribeManager), "SerializeToString"), pre: nameof(BeforeSave), fin: nameof(AfterSave));
            foreach (Type t in new[] { typeof(Thing), typeof(Pawn) })
                Fixes.Hook(typeof(Convert), Fixes.M(typeof(ScribeManager), "SerializeFromString").MakeGenericMethod(t), pre: nameof(BeforeLoad), fin: nameof(AfterLoad));
        }

        private static void BeforeSave(object toSave, out Was __state)
        {
            var t = toSave as Thing;
            __state = new Was { Thing = t, Count = t?.stackCount ?? 0, Id = t?.thingIDNumber ?? 0, Idle = Scribe.mode == LoadSaveMode.Inactive };
        }

        private static void AfterSave(Was __state)
        {
            if (__state.Thing != null)
            {
                if (__state.Thing.stackCount != __state.Count) __state.Thing.stackCount = __state.Count;
                if (__state.Thing.thingIDNumber != __state.Id) __state.Thing.thingIDNumber = __state.Id;
            }
            Clear(__state.Idle);
        }

        private static void BeforeLoad(out bool __state) => __state = Scribe.mode == LoadSaveMode.Inactive;
        private static void AfterLoad(bool __state) => Clear(__state);
        private static void Clear(bool idle) { if (idle && Scribe.mode != LoadSaveMode.Inactive) Scribe.ForceStop(); }
    }

    internal static class Owed
    {
        internal enum Kind { Site, Road, Worker, Listing, Aid }
        internal sealed class Debt { public Kind Kind; public float Until; public int Tile; public bool Saved; public Action Give; }
        internal static readonly List<Debt> Open = new List<Debt>();

        internal static void Install()
        {
            Fixes.Hook(typeof(Owed), Fixes.M(typeof(Listener), "EnqueuePacket"), pre: nameof(Outgoing));
            Fixes.Hook(typeof(Owed), Fixes.M(typeof(PM_ResponseShortcuts), "Receive"), post: nameof(Refused));
            Fixes.Hook(typeof(Owed), Fixes.M(typeof(PM_Sites), "OnSiteAccept"), post: nameof(SiteBuilt));
            Fixes.Hook(typeof(Owed), Fixes.M(typeof(PM_Roads), "AddRoadSimple"), post: nameof(RoadBuilt));
            Fixes.Hook(typeof(Owed), Fixes.M(typeof(PM_Saves), "OnSave"), post: nameof(Written));
            Fixes.Hook(typeof(Owed), Fixes.M(typeof(DisconnectionManager), "HandleDisconnect"), pre: nameof(LineLost));
        }

        internal static void Add(Kind kind, float seconds, int tile, Action give)
        {
            Settle(kind);
            Open.Add(new Debt { Kind = kind, Until = Time.realtimeSinceStartup + seconds, Tile = tile, Give = give });
        }

        internal static bool Settle(Kind kind) => Open.RemoveAll(d => d.Kind == kind) > 0;

        internal static void GiveBack(Debt d)
        {
            Open.Remove(d);
            try { d.Give(); } catch (Exception e) { Log.Error($"Giving back what the server refused failed: {e}"); }
        }

        private static void Outgoing(PacketHeader header, object obj)
        {
            try
            {
                Caravan caravan = SessionManager.ChosenCaravan;
                if (header == PacketHeader.Site && obj is PKT_Site site)
                {
                    int cost = SessionManager.CurrentActionValues.SiteAction.BuildingCost;
                    if (site.StepMode == PKT_Site.SiteStepMode.Build && cost > 0) Add(Kind.Site, 60, site.File.Tile, () => Fixes.Deliver(Fixes.Silver(cost), null, caravan));
                    string worker = site.File?.WorkerString;
                    if (site.StepMode == PKT_Site.SiteStepMode.Worker && !string.IsNullOrEmpty(worker)) Add(Kind.Worker, 15, site.File.Tile, () => Fixes.Deliver(Pawn(worker), null, caravan));
                }
                else if (header == PacketHeader.Road && obj is PKT_Road road && road.CurrentStepMode == PKT_Road.StepMode.Add)
                {
                    int i = PM_Roads.AllowedRoads.IndexOf(DefDatabase<RoadDef>.AllDefs.ElementAt(road.Roads[0].RoadDefId));
                    int cost = i < 0 ? 0 : PM_Roads.RoadCosts[i];
                    if (cost > 0) Add(Kind.Road, 60, road.Roads[0].Tile, () => { Fixes.Deliver(Fixes.Silver(cost), null, caravan); PM_Saves.ForceSave(); });
                }
            }
            catch (Exception e) { Log.Warning($"A payment could not be remembered: {e.Message}"); }
        }

        internal static Pawn Pawn(string data) => ScribeManager.SerializeFromString<Pawn>(data, ScribeManager.SerializableType.Pawn);

        private static void Refused(byte[] bytes)
        {
            PKT_ResponseShortcut.ResponseStepMode step = Serializer.ConvertBytesToObject<PKT_ResponseShortcut>(bytes).StepMode;
            if (step == PKT_ResponseShortcut.ResponseStepMode.Pop) return;
            Open.RemoveAll(d => Time.realtimeSinceStartup > d.Until);
            Debt last = Open.LastOrDefault();
            if (last != null) GiveBack(last);
        }

        private static void SiteBuilt() => Settle(Kind.Site);
        private static void RoadBuilt(int tileID) => Open.RemoveAll(d => d.Kind == Kind.Road && d.Tile == tileID);
        private static void Written() { foreach (Debt d in Open) d.Saved = true; }

        private static void LineLost()
        {
            foreach (Debt d in Open.Where(d => d.Kind == Kind.Aid && !d.Saved).ToList()) if (Current.ProgramState == ProgramState.Playing) GiveBack(d);
            Open.Clear();
        }
    }

    internal static class Aid
    {
        internal static void Install()
        {
            foreach (string s in new[] { "SendAidRequest", "OnAidReject", "AcceptAid" }) Fixes.Hook(typeof(Aid), Fixes.M(typeof(PM_Aid), s), pre: s);
            Fixes.Hook(typeof(Aid), Fixes.M(typeof(PM_Aid), "OnAidAccept"), pre: nameof(Accepted));
        }

        private static bool SendAidRequest()
        {
            Pawn[] pawns = RimworldManager.GetAllSettlementsPawns(Faction.OfPlayer, false);
            Map home = Fixes.Home();
            int i = DLG_ListingWithButton.ResultInt;
            Pawn pawn = i >= 0 && i < pawns.Length ? pawns[i] : null;
            if (pawn == null || pawn.LabelCap != DLG_ListingWithButton.ResultString || home == null) { Fixes.Tell("This colonist is not available anymore."); return false; }
            string data = Fixes.Text(pawn);
            if (string.IsNullOrEmpty(data)) { Fixes.Tell("This colonist could not be sent."); return false; }
            var packet = new PKT_Aid { StepMode = PKT_Aid.AidStepMode.Send, FromTile = home.Tile, ToTile = SessionManager.ChosenSettlement.Tile, HumanData = data };
            RimworldManager.RemovePawnFromGame(pawn);
            Owed.Add(Owed.Kind.Aid, float.MaxValue, home.Tile, () => Back(data, home.Tile));
            Network.ServerEndpoint.EnqueuePacket(PacketHeader.Aid, packet);
            DLG_Base.PushNewDialog(new DLG_Wait());
            return false;
        }

        private static Map MapOf(int tile) => Find.WorldObjects.SettlementAt(tile)?.Map ?? Fixes.Home();
        private static void Back(string data, int tile) => Fixes.Deliver(Owed.Pawn(data), MapOf(tile));
        private static void Accepted() => Owed.Settle(Owed.Kind.Aid);

        private static bool OnAidReject(PKT_Aid data)
        {
            Fixes.CloseWait();
            Owed.Settle(Owed.Kind.Aid);
            Back(data.HumanData, data.FromTile);
            RimworldManager.GenerateLetter("Aid rejected", "The aid was rejected", LetterDefOf.NeutralEvent);
            PM_Saves.ForceSave();
            return false;
        }

        private static bool AcceptAid(PKT_Aid data)
        {
            Map map = MapOf(data.ToTile);
            Pawn pawn = map == null ? null : Owed.Pawn(data.HumanData);
            if (pawn == null)
            {
                Fixes.M(typeof(PM_Aid), "RejectAid").Invoke(null, new object[] { data });
                Fixes.Tell("The colonist could not come and was sent back.");
                return false;
            }
            RimworldManager.DropThingIntoMap(pawn, map, RimworldManager.GetTransferLocationInMap(map));
            pawn.SetFactionDirect(Faction.OfPlayer);
            data.StepMode = PKT_Aid.AidStepMode.Accept;
            Network.ServerEndpoint.EnqueuePacket(PacketHeader.Aid, data);
            RimworldManager.GenerateLetter("Received aid", "You have received aid from a player! The pawn should come to help soon", LetterDefOf.PositiveEvent);
            PM_Saves.ForceSave();
            return false;
        }
    }

    internal static class Market
    {
        private static Thing _listing;
        private static bool _listed;

        internal static void Install()
        {
            Type pm = typeof(PM_Market);
            Fixes.Hook(typeof(Market), Fixes.M(pm, "AddMarketEntry"), pre: nameof(BeforeAdd), il: nameof(RealPrice));
            Fixes.Hook(typeof(Market), Fixes.M(typeof(DLG_MarketplaceAdd), "DrawCustomRow"), il: nameof(OnlyIfListed));
            foreach (string s in new[] { "OnRemove", "OnBuy", "OnPayment", "OnMaxEntries" }) Fixes.Hook(typeof(Market), Fixes.M(pm, s), il: nameof(AnyMap));
            Fixes.Hook(typeof(Market), Fixes.M(pm, "OnAdd"), post: nameof(Answered));
            Fixes.Hook(typeof(Market), Fixes.M(pm, "OnMaxEntries"), post: nameof(Answered));
            Fixes.Hook(typeof(Market), AccessTools.DeclaredConstructor(typeof(DLG_MarketplaceAdd)), il: nameof(AnyMap));
            foreach (string s in new[] { "DoWindowContents", "DrawNameRow" }) Fixes.Hook(typeof(Market), Fixes.M(typeof(DLG_Marketplace), s), il: nameof(AnyMap));
            Fixes.Hook(typeof(Market), Fixes.M(typeof(GlobalMarketManager), "ConnectToServer"), post: nameof(Connected));
        }

        private static bool BeforeAdd(Thing thing)
        {
            _listed = false;
            _listing = thing;
            if (thing == null || thing.Destroyed || string.IsNullOrEmpty(Fixes.Text(thing))) { Fixes.Tell("This item is not available anymore."); return false; }
            return true;
        }

        private static IEnumerable<CodeInstruction> RealPrice(IEnumerable<CodeInstruction> code)
            => Fixes.Swap(code, AccessTools.PropertySetter(typeof(MarketEntry), "ThingCost"), AccessTools.Method(typeof(Market), nameof(SetCost)));

        public static void SetCost(MarketEntry entry, int cost)
        {
            double full = Math.Round((double)_listing.MarketValue * _listing.stackCount);
            entry.ThingCost = (int)Math.Max(1, Math.Min(int.MaxValue, full));
            string data = entry.ThingData;
            _listed = true;
            Owed.Add(Owed.Kind.Listing, 60, -1, () => Fixes.Deliver(ScribeManager.SerializeFromString<Thing>(data), Fixes.Here()));
        }

        private static IEnumerable<CodeInstruction> OnlyIfListed(IEnumerable<CodeInstruction> code)
            => Fixes.Swap(code, AccessTools.Method(typeof(Thing), nameof(Thing.Destroy)), AccessTools.Method(typeof(Market), nameof(Gone)));

        public static void Gone(Thing thing, DestroyMode mode) { if (_listed && !thing.Destroyed) thing.Destroy(mode); }

        private static IEnumerable<CodeInstruction> AnyMap(IEnumerable<CodeInstruction> code)
            => Fixes.Swap(code, AccessTools.PropertyGetter(typeof(Find), nameof(Find.CurrentMap)), AccessTools.Method(typeof(Fixes), nameof(Fixes.Here)));

        private static void Answered() => Owed.Settle(Owed.Kind.Listing);

        private static void Connected(bool __result)
        {
            if (__result) return;
            MainThreadManager.Instance.Enqueue(() => { foreach (Owed.Debt d in Owed.Open.Where(d => d.Kind == Owed.Kind.Listing).ToList()) Owed.GiveBack(d); });
        }
    }

    internal static class Events
    {
        internal static void Install()
        {
            Fixes.Hook(typeof(Events), Fixes.M(typeof(PM_Events), "SendEvent"), pre: nameof(NeedsHome));
            Fixes.Hook(typeof(Events), Fixes.M(typeof(PM_Events), "OnEventReceived"), pre: nameof(Received));
            Fixes.Hook(typeof(Events), Fixes.M(typeof(PM_Events), "OnRecoverEventSilver"), pre: nameof(Recover));
            Fixes.Hook(typeof(Events), Fixes.M(typeof(PM_Sites), "OnReceiveRewards"), pre: nameof(Rewards));
        }

        private static bool NeedsHome()
        {
            if (Find.AnyPlayerHomeMap != null) return true;
            Fixes.Tell("You need a colony with a map for this.");
            return false;
        }

        private static bool Received(PKT_Event eventData)
        {
            Map map = eventData.ToTile == -1 ? Find.AnyPlayerHomeMap : Find.WorldObjects.Settlements.FirstOrDefault(s => s.Tile == eventData.ToTile)?.Map;
            if (map != null) return true;
            Log.Warning($"An event for tile {eventData.ToTile} was skipped: there is no loaded colony there.");
            return false;
        }

        private static bool Recover(FL_Event file)
        {
            Fixes.CloseWait();
            if (file.Cost > 0) Fixes.Deliver(Fixes.Silver(file.Cost));
            DLG_Base.PushNewDialog(new DLG_Message("ERROR", new[] { "The event could not be sent right now. You got your silver back." }));
            return false;
        }

        private static bool Rewards(List<FL_Site> files)
        {
            if (Find.AnyPlayerHomeMap != null || files == null || files.Count == 0) return true;
            int each = SessionManager.CurrentActionValues.SiteAction.RewardsCount;
            if (each <= 0) return false;
            Fixes.Deliver(Fixes.Silver(each * files.Count));
            RimworldManager.GenerateLetter("Site rewards", "You've received your site rewards", LetterDefOf.PositiveEvent);
            return false;
        }
    }

    internal static class Roads
    {
        internal static void Install()
        {
            Fixes.Hook(typeof(Roads), Fixes.M(typeof(PM_Roads), "GetRoadDef"), pre: nameof(Road));
            Fixes.Hook(typeof(Roads), Fixes.M(typeof(PM_Rivers), "GetRiverDef"), pre: nameof(River));
            Fixes.Hook(typeof(Roads), Fixes.M(typeof(PM_Roads), "AddRoadSimple"), pre: nameof(Known));
            Fixes.Hook(typeof(Roads), Fixes.M(typeof(PM_Rivers), "AddRiverSimple"), pre: nameof(Known));
            Fixes.Hook(typeof(Roads), Fixes.M(typeof(PM_Roads), "RemoveRoadSimple"), pre: nameof(HasRoad));
            Fixes.Hook(typeof(Roads), Fixes.M(typeof(Patch_WorldPathGrid_CalculatedMovementDifficultyAt), "DoPost"), pre: nameof(OnSurface));
            Fixes.Hook(typeof(Roads), Fixes.M(typeof(Patch_Caravan_GetGizmos), "ModifyPost"), pre: nameof(CaravanOnSurface));
        }

        private static bool Road(byte index, ref RoadDef __result) { __result = DefDatabase<RoadDef>.AllDefs.ElementAtOrDefault(index); return false; }
        private static bool River(byte index, ref RiverDef __result) { __result = DefDatabase<RiverDef>.AllDefs.ElementAtOrDefault(index); return false; }
        private static bool Known(Def def) => def != null;

        private static bool HasRoad(int tileID)
        {
            if (Find.WorldGrid[tileID].Roads != null) return true;
            SessionManager.GlobalData?.Roads?.RemoveAll(r => r.Tile == tileID);
            return false;
        }

        private static bool OnSurface(PlanetTile tile) => tile.Valid && tile.LayerDef == PlanetLayerDefOf.Surface;
        // By place, not by name: RWT's hook is static, so "__instance" here would be null instead of its caravan.
        private static bool CaravanOnSurface(Caravan __1) => OnSurface(__1.Tile);
    }

    internal static class Caravans
    {
        private static Func<object> _guests;
        private static readonly AccessTools.FieldRef<Caravan_PathFollower, bool> Moving = AccessTools.FieldRefAccess<Caravan_PathFollower, bool>("moving");

        internal static void Install()
        {
            MethodInfo guests = AccessTools.PropertyGetter(typeof(PM_Caravan), "GuestCaravans") ?? throw new MissingMemberException("GuestCaravans");
            _guests = () => guests.Invoke(null, null);
            Fixes.Hook(typeof(Caravans), Fixes.M(typeof(PM_Caravan), "RemoveCaravan"), pre: nameof(Remove));
            Fixes.Hook(typeof(Caravans), Fixes.M(typeof(Patch_Caravan_PathFollower_TryEnterNextPathTile), "DoPre"), pre: nameof(NextTile));
        }

        private static bool Remove(FL_Caravan file)
        {
            var guests = (List<FL_Caravan>)_guests();
            foreach (FL_Caravan g in guests.Where(g => g.Username == file.Username && g.ID == file.ID).ToList())
            {
                guests.Remove(g);
                WorldObject shown = Find.WorldObjects.AllWorldObjects.FirstOrDefault(o => o.def == RTWorldObjectDefOf.RTCaravan && o.Tile == g.Tile);
                if (shown == null) continue;
                // From RWT 26.12.31.1 a caravan is a MapParent in all of the holder's lists; before, it is in this one only.
                if (Find.WorldObjects.Contains(shown)) Find.WorldObjects.Remove(shown);
                else Find.WorldObjects.AllWorldObjects.Remove(shown);
                Find.World.renderer.SetDirty<WorldDrawLayer>(Find.WorldGrid.FirstLayerOfDef(PlanetLayerDefOf.Surface));
            }
            return false;
        }

        private static bool NextTile(Caravan __0, ref bool __result)
        {
            __result = true;
            if (!SessionManager.CurrentActionValues.CaravanAction.IsEnabled) return false;
            PlanetTile next = Moving(__0.pather) && __0.pather.nextTile.Valid ? __0.pather.nextTile : __0.Tile;
            Network.ServerEndpoint.EnqueuePacket(PacketHeader.Caravan, new PKT_Caravan
            {
                StepMode = PKT_Caravan.CaravanStepMode.Move,
                CaravanFile = new FL_Caravan { Tile = next, Username = SessionManager.Username, ID = __0.ID },
            });
            return false;
        }
    }

    internal static class Saving
    {
        internal static void Install() => Fixes.Hook(typeof(Saving), Fixes.M(typeof(SaveOnlineGame), "DoPre"), fin: nameof(After));

        // Neither exists from RWT 26.12.31.1, where saving takes its turn instead.
        private static readonly Func<bool> Busy = Flag("IsSavingGame"), Visiting = Flag("SynchronousMap");

        private static Func<bool> Flag(string name)
        {
            MethodInfo get = AccessTools.PropertyGetter(typeof(SessionManager), name);
            return get == null ? (Func<bool>)(() => false) : () => get.Invoke(null, null) is object o && !(o is false);
        }

        private static void After() { if (!Busy() && !Visiting() && Current.ProgramState == ProgramState.Playing) Fixes.CloseWait(); }
    }

    internal static class Setup
    {
        internal static float Limit = 300f;
        private static DateTime _since;

        internal static void Install() => Fixes.Hook(typeof(Setup), Fixes.M(typeof(InitModePatch), "ModifyPre"), pre: nameof(Start), il: nameof(Watched));

        private static void Start() => _since = DateTime.UtcNow;
        private static IEnumerable<CodeInstruction> Watched(IEnumerable<CodeInstruction> code)
            => Fixes.Swap(code, AccessTools.PropertyGetter(typeof(SessionManager), "IsAdmin"), AccessTools.Method(typeof(Setup), nameof(Ready)));

        public static bool Ready()
        {
            if (SessionManager.IsAdmin) return true;
            if (SessionManager.CurrentNetworkState != ClientNetwork.ClientNetworkState.Connected) throw new InvalidOperationException("The connection was lost while the server's world was set up. Join again to repeat it.");
            if ((DateTime.UtcNow - _since).TotalSeconds > Limit) throw new TimeoutException("The server did not confirm its new world. Join again to repeat it.");
            return false;
        }
    }

    internal static class Raids
    {
        internal static void Install() => Fixes.Hook(typeof(Raids), Fixes.M(typeof(PM_Raid), "PrepareMap"), fin: nameof(After));

        private static Exception After(Exception __exception)
        {
            if (__exception == null) return null;
            Log.Error($"The raid could not start: {__exception}");
            Map map = SessionManager.ChosenSettlement?.Map;
            if (map != null && !RimworldManager.CheckIfMapHasPlayerPawns(map)) Current.Game.DeinitAndRemoveMap(map, false);
            Fixes.Tell("This map could not be loaded. Your caravan stays where it is.");
            return null;
        }
    }

    internal static class Leaving
    {
        internal static void Install() => Fixes.Hook(typeof(Leaving), Fixes.M(typeof(MainThreadManager), "DoOnEndMethods"), pre: nameof(EachOnItsOwn));

        private static bool EachOnItsOwn()
        {
            foreach (MethodInfo m in MethodGatherer.OnEndMethods)
                try { m.Invoke(null, null); } catch (Exception e) { Log.Error($"{m.DeclaringType?.Name}.{m.Name} failed while leaving the server: {e.InnerException ?? e}"); }
            return false;
        }
    }
}
