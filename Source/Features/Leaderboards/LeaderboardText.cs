using System;
using System.Collections.Generic;
using KMHPatch.Features.Leaderboards.Dto;
using KMHPatch.UI;

namespace KMHPatch.Features.Leaderboards
{
    // Keyed by never-changing board keys; a board this client does not know keeps the server's wording.
    internal static class LeaderboardText
    {
        private static readonly Dictionary<string, (Func<string> Title, Func<string> Description)> Boards =
            new Dictionary<string, (Func<string>, Func<string>)>(StringComparer.Ordinal)
        {
            ["economy"]        = (() => KmhText.Get("KMH_LbT_Economy", "Economy score"),
                                   () => KmhText.Get("KMH_LbD_Economy", "Silver donated, half of trade earnings, 100 per contract, 50 per site built and a tenth of worker XP.")),
            ["donated"]        = (() => KmhText.Get("KMH_LbT_Donated", "Silver donated"),
                                   () => KmhText.Get("KMH_LbD_Donated", "Silver given to guilds, net of withdrawals.")),
            ["vault"]          = (() => KmhText.Get("KMH_LbT_Vault", "Vault value"),
                                   () => KmhText.Get("KMH_LbD_Vault", "What the player holds in Colony Nexus storage on this server, valued by the server.")),
            ["trade"]          = (() => KmhText.Get("KMH_LbT_Trade", "Trade earnings"),
                                   () => KmhText.Get("KMH_LbD_Trade", "Silver earned from marketplace sales.")),
            ["largest-sale"]   = (() => KmhText.Get("KMH_LbT_LargestSale", "Largest sale"),
                                   () => KmhText.Get("KMH_LbD_LargestSale", "The single most valuable marketplace sale.")),
            ["purchases"]      = (() => KmhText.Get("KMH_LbT_Purchases", "Purchases"),
                                   () => KmhText.Get("KMH_LbD_Purchases", "Silver spent buying on the marketplace.")),
            ["contracts"]      = (() => KmhText.Get("KMH_LbT_Contracts", "Contracts completed"),
                                   () => KmhText.Get("KMH_LbD_Contracts", "Bounties, deliveries, hunts and defences completed.")),
            ["streak"]         = (() => KmhText.Get("KMH_LbT_Streak", "Contract streak"),
                                   () => KmhText.Get("KMH_LbD_Streak", "Contracts completed in a row since the last failure.")),
            ["posted"]         = (() => KmhText.Get("KMH_LbT_Posted", "Contracts posted"),
                                   () => KmhText.Get("KMH_LbD_Posted", "Contracts offered to other players.")),
            ["sites-built"]    = (() => KmhText.Get("KMH_LbT_SitesBuilt", "Sites built"),
                                   () => KmhText.Get("KMH_LbD_SitesBuilt", "New sites established.")),
            ["sites-held"]     = (() => KmhText.Get("KMH_LbT_SitesHeld", "Sites held"),
                                   () => KmhText.Get("KMH_LbD_SitesHeld", "Sites the player owns right now.")),
            ["site-output"]    = (() => KmhText.Get("KMH_LbT_SiteOutput", "Site production"),
                                   () => KmhText.Get("KMH_LbD_SiteOutput", "Silver produced by the player's sites.")),
            ["frontier"]       = (() => KmhText.Get("KMH_LbT_Frontier", "Frontier captures"),
                                   () => KmhText.Get("KMH_LbD_Frontier", "Sites captured on the frontier.")),
            ["worker-xp"]      = (() => KmhText.Get("KMH_LbT_WorkerXp", "Worker XP"),
                                   () => KmhText.Get("KMH_LbD_WorkerXp", "Experience the player's colonists earned working sites.")),
            ["active"]         = (() => KmhText.Get("KMH_LbT_Active", "Active time"),
                                   () => KmhText.Get("KMH_LbD_Active", "Time spent actively playing on this server.")),
            ["reputation"]     = (() => KmhText.Get("KMH_LbT_Reputation", "Reputation"),
                                   () => KmhText.Get("KMH_LbD_Reputation", "Contracts honoured, less contracts rejected or abandoned.")),
            ["colony-wealth"]  = (() => KmhText.Get("KMH_LbT_ColonyWealth", "Colony wealth"),
                                   () => KmhText.Get("KMH_LbD_ColonyWealth", "The colony's wealth as the player's game reports it.")),
            ["kills"]          = (() => KmhText.Get("KMH_LbT_Kills", "Kills"),
                                   () => KmhText.Get("KMH_LbD_Kills", "Kills by the colony's colonists, hunted animals included, as its game reports.")),
            ["raids"]          = (() => KmhText.Get("KMH_LbT_Raids", "Raids survived"),
                                   () => KmhText.Get("KMH_LbD_Raids", "Raids the colony has survived, as its game reports.")),
            ["colony-age"]     = (() => KmhText.Get("KMH_LbT_ColonyAge", "Colony age"),
                                   () => KmhText.Get("KMH_LbD_ColonyAge", "Days since the colony was founded, as its game reports.")),
            ["guild-members"]  = (() => KmhText.Get("KMH_LbT_GuildMembers", "Guild members"),
                                   () => KmhText.Get("KMH_LbD_GuildMembers", "Members in each guild.")),
            ["guild-treasury"] = (() => KmhText.Get("KMH_LbT_GuildTreasury", "Guild treasury"),
                                   () => KmhText.Get("KMH_LbD_GuildTreasury", "Silver in each guild's vault.")),
        };

        internal static string Title(LeaderboardBoard b)
        {
            if (b == null) return "";
            return b.Key != null && Boards.TryGetValue(b.Key, out var t) ? t.Title() : KmhDisplayText.Inert(b.Title ?? "", 80);
        }

        internal static string Description(LeaderboardBoard b)
        {
            if (b == null) return "";
            return b.Key != null && Boards.TryGetValue(b.Key, out var t) ? t.Description() : KmhDisplayText.Inert(b.Description ?? "", 400);
        }

        internal static string Group(string group)
        {
            switch (group)
            {
                case "Economy":   return KmhText.Get("KMH_LbG_Economy", "Economy");
                case "Trade":     return KmhText.Get("KMH_LbG_Trade", "Trade");
                case "Contracts": return KmhText.Get("KMH_LbG_Contracts", "Contracts");
                case "Sites":     return KmhText.Get("KMH_LbG_Sites", "Sites");
                case "Activity":  return KmhText.Get("KMH_LbG_Activity", "Activity");
                case "Colony":    return KmhText.Get("KMH_LbG_Colony", "Colony");
                case "Guilds":    return KmhText.Get("KMH_LbG_Guilds", "Guilds");
                default:          return KmhDisplayText.Inert(group ?? "", 40);
            }
        }
    }
}
