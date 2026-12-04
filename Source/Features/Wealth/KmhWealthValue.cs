using System;
using System.Collections.Generic;
using KMHPatch.Features.Treasury.Dto;
using KMHPatch.Items;
using KMHPatch.UI;
using Verse;

namespace KMHPatch.Features.Wealth
{
    // The one valuation for KMH-held goods, at market value; asking and bid prices never count.
    internal static class KmhWealthValue
    {
        public static float Payload(KmhThingPayload p)
            => p != null && p.MarketValue > 0 ? (float)p.MarketValue * Math.Max(1, p.StackCount) : 0f;

        public static float Payloads(IEnumerable<KmhThingPayload> payloads)
        {
            float v = 0f;
            if (payloads != null) foreach (KmhThingPayload p in payloads) v += Payload(p);
            return v;
        }

        // Only the def drives base market value.
        public static float CompactKey(string itemKey, int count)
        {
            if (count <= 0 || string.IsNullOrEmpty(itemKey)) return 0f;
            ItemKeys.Split(itemKey, out string defName, out _, out _);
            return CompactDef(defName, count);
        }

        public static float CompactDef(string defName, int count)
        {
            if (count <= 0) return 0f;
            ThingDef def = ColonyGoods.Def(defName);
            return def != null && def.BaseMarketValue > 0f ? def.BaseMarketValue * count : 0f;
        }

        // Every keyed holding goes through here: a key may carry stuff and quality, which a raw def lookup values at 0.
        public static float Keyed(IEnumerable<KeyValuePair<string, int>> items)
        {
            float v = 0f;
            if (items != null) foreach (KeyValuePair<string, int> kv in items) v += CompactKey(kv.Key, kv.Value);
            return v;
        }

        public static float OfTreasury(TreasurySnapshot s)
            => s == null ? 0f : s.SilverBalance + Keyed(s.Items) + Payloads(s.ItemPayloads);

        public static float OfGuildVault(Guilds.Dto.GuildSnapshot g)
            => g == null ? 0f : Math.Max(0, g.GuildSilver) + Keyed(g.GuildItems) + Payloads(g.GuildPayloads);
    }
}
