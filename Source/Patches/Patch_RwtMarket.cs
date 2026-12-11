using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using KMHPatch.Diagnostics;
using KMHPatch.SubProtocol;
using Verse;

namespace KMHPatch.Patches
{
    // The mark follows the placement in the same main-thread call, so every save after it holds the payment or purchase.
    internal static class Patch_RwtMarket
    {
        private static PropertyInfo _payment, _entries, _identifier;
        internal static bool Applied { get; private set; }
        internal static Func<string, object, bool> SendForTest;
        internal static Action<string> SaveForTest;

        public static void TryApply(Harmony harmony)
        {
            try
            {
                string ns = RwtCompat.ClientNsRoot;
                Type pm = RwtCompat.ResolveType(ns, "PM_Market", ns + ".PacketManagers.PM_Market");
                Type packet = AccessTools.TypeByName("RTNetwork.Packets.PKT_Market");
                Type entry = AccessTools.TypeByName("RTShared.Files.Marketplace.MarketEntry");
                MethodInfo pay = pm == null ? null : AccessTools.Method(pm, "OnPayment");
                MethodInfo buy = pm == null ? null : AccessTools.Method(pm, "OnBuy");
                _payment = packet == null ? null : AccessTools.Property(packet, "Payment");
                _entries = packet == null ? null : AccessTools.Property(packet, "Entries");
                _identifier = entry == null ? null : AccessTools.Property(entry, "Identifier");
                if (pay == null || buy == null || _payment == null || _entries == null || _identifier == null)
                {
                    KmhLog.Info("Market: this RWT build's market differs from 26.11.21.1 - payments and purchases settle as RWT does it.");
                    return;
                }
                harmony.Patch(pay, postfix: new HarmonyMethod(typeof(Patch_RwtMarket), nameof(AfterPayment)));
                harmony.Patch(buy, postfix: new HarmonyMethod(typeof(Patch_RwtMarket), nameof(AfterBuy)));
                Applied = true;
                KmhLog.Info("Market: a placed payment or purchase is marked before the next save, so the server keeps it until a save has it.");
            }
            catch (Exception ex) { KmhLog.Warn($"Market setup threw: {ex.Message}"); }
        }

        internal static void AfterPayment(object __0)
        {
            if (!KmhCapabilities.Has(KmhCapabilities.RwtMarket) || __0 == null) return;
            int amount = Convert.ToInt32(_payment.GetValue(__0) ?? 0);
            if (amount > 0) Mark(new { k = "pay", n = amount }, "market payment");
        }

        internal static void AfterBuy(object __0)
        {
            if (!KmhCapabilities.Has(KmhCapabilities.RwtMarket) || __0 == null) return;
            string id = _entries.GetValue(__0) is IList l && l.Count > 0 ? _identifier.GetValue(l[0]) as string : null;
            if (!string.IsNullOrEmpty(id)) Mark(new { k = "buy", id }, "market purchase");
        }

        private static void Mark(object data, string what)
        {
            bool sent = SendForTest?.Invoke(KmhProtocol.Kind.RwtMarketPlacing, data) ?? KmhDispatcher.SendOnRwtConnection(KmhProtocol.Kind.RwtMarketPlacing, data);
            if (!sent) KmhLog.Warn($"Market: the server was not told about this {what}; it gives it back when this session ends.");
            if (SaveForTest != null) { SaveForTest(what); return; }
            KmhMainThread.Later(() => LongEventHandler.ExecuteWhenFinished(() => Features.Treasury.KmhSaveNow.SaveForWorldChange($"a {what} was placed")));
        }
    }
}
