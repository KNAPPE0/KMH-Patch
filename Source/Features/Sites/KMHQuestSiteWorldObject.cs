using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace KMHPatch.Features.Sites
{
    // Another player's quest site: a marker with no map, so there is nothing here to enter, attack or loot. It names only the
    // owner; the quest's objective, reward and contents stay in the owner's game. Never saved, rebuilt from the server's list.
    public class KMHQuestSiteWorldObject : WorldObject
    {
        public string Owner = "";

        private string OwnerLabel => LinkedAccounts.LinkedAccountsCache.Format(Owner);

        public override string Label => UI.KmhText.Get("KMH_QuestSite_Label", "{0}'s quest site", OwnerLabel);

        public override Color ExpandingIconColor => new Color(0.72f, 0.66f, 0.94f);

        public override string GetInspectString()
            => UI.KmhText.Get("KMH_QuestSite_Inspect", "A private quest site of {0}. Only {0} can enter it, and nobody can settle or build here while it lasts.", OwnerLabel);

        // The info card's text, in the player's language; the def's own description is English only.
        public override string GetDescription() => GetInspectString();

        public override IEnumerable<Gizmo> GetGizmos() { yield break; }
    }
}
