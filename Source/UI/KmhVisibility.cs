using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace KMHPatch.UI
{
    // The wire values every board shares for who may see a post.
    internal static class KmhVisibility
    {
        public const string Public    = "public";
        public const string GuildOnly = "guild_only";

        public static void Row(Rect rect, float y, float labelW, string current, Action<string> set)
        {
            string pub   = KmhText.Get("KMH_PostListing_VisPublic", "Public (all servers)");
            string guild = KmhText.Get("KMH_PostListing_VisGuild", "Guild + allies only");
            if (DialogLayout.FormButton(rect, y, labelW, KmhText.Get("KMH_PostListing_Visibility", "Visibility"), current == GuildOnly ? guild : pub))
                Find.WindowStack.Add(new FloatMenu(new List<FloatMenuOption>
                {
                    new FloatMenuOption(pub,   () => set(Public)),
                    new FloatMenuOption(guild, () => set(GuildOnly)),
                }));
        }
    }
}
