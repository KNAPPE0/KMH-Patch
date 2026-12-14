using System.Collections.Generic;
using KMHPatch.Features.Wealth;
using KMHPatch.UI;
using UnityEngine;
using Verse;

namespace KMHPatch.Dialogs
{
    // Reports the same numbers the storyteller reads, so a deposit can be checked against the raid maths directly.
    public class Dialog_KMHWealthDiagnostic : Window_KMHBase
    {
        protected override bool ClosesOnSessionEnd => false;

        public override Vector2 InitialSize => KMHPatch.UI.DialogLayout.FitToScreen(560f, 520f);

        public Dialog_KMHWealthDiagnostic()
        {
            doCloseX                = true;
            absorbInputAroundWindow = true;
            forcePause              = false;
            draggable               = true;
            resizeable              = true;
        }

        public static void Open() => Find.WindowStack.Add(new Dialog_KMHWealthDiagnostic());

        private Vector2 _scroll;

        protected override void DrawContents(Rect rect)
        {
            if (KmhStack.Page(rect, KmhText.Get("KMH_WealthDiag_Title", "Colony Nexus storyteller wealth"), ref _scroll, Body)) Close();
        }

        private void Body(KmhStack st)
        {
            if (!KmhWealthLedger.Enabled)
            {
                st.Header(KmhText.Get("KMH_WealthDiag_OffMap", "Off-map wealth"));
                st.Label("<color=#C8A24A>" + KmhText.Get("KMH_WealthDiag_Off", "The server has turned the wealth feature off, so Colony Nexus adds nothing to threat scaling.") + "</color>");
                return;
            }

            st.Header(KmhText.Get("KMH_WealthDiag_Holdings", "Colony Nexus off-map holdings"));

            List<KeyValuePair<string, float>> parts = KmhWealthLedger.Breakdown();
            float kmh = 0f;
            foreach (KeyValuePair<string, float> p in parts)
            {
                kmh += p.Value;
                Money(st, SourceLabel(p.Key), p.Value, p.Value <= 0f);
            }

            st.Gap(6f);
            Money(st, KmhText.Get("KMH_WealthDiag_Contribution", "Colony Nexus contribution"), kmh, false);

            st.Header(KmhText.Get("KMH_WealthDiag_Storyteller", "Storyteller"));
            Map map = Find.CurrentMap;
            if (map?.wealthWatcher == null)
            {
                st.Label("<color=#9A9A9A>" + KmhText.Get("KMH_WealthDiag_NoMap", "No active map.") + "</color>");
                return;
            }

            float vanilla = map.wealthWatcher.WealthTotal;
            Money(st, KmhText.Get("KMH_WealthDiag_MapWealth", "Map wealth (vanilla)"), vanilla, false);
            Money(st, KmhText.Get("KMH_WealthDiag_ReadByStoryteller", "Read by the storyteller"), map.PlayerWealthForStoryteller, false);

            st.Gap(6f);
            st.Label("<color=#9A9A9A>" + KmhText.Get("KMH_WealthDiag_Lag", "Map wealth is recounted by RimWorld on its own schedule, so it lags a deposit. The Colony Nexus figure is added on every read and follows the treasury within a second.") + "</color>");
        }

        // Source names are ids another mod may register; only the built-in ones have a translation.
        private static string SourceLabel(string name)
        {
            switch (name)
            {
                case "Auctions":     return KmhText.Get("KMH_Report_Area_Auctions", name);
                case "Guild vault":  return KmhText.Get("KMH_WealthDiag_GuildVault", name);
                case "Mail":         return KmhText.Get("KMH_Report_Area_Mail", name);
                case "Marketplace":  return KmhText.Get("KMH_Report_Area_Marketplace", name);
                case "Quests":       return KmhText.Get("KMH_Report_Area_Quests", name);
                case "Roadworks":    return KmhText.Get("KMH_Report_Area_Roadworks", name);
                case "Site storage": return KmhText.Get("KMH_WealthDiag_SiteStorage", name);
                case "Treasury":     return KmhText.Get("KMH_Report_Area_Treasury", name);
                case "Want Board":   return KmhText.Get("KMH_Report_Area_WantBoard", name);
                default:             return KmhDisplayText.Inert(name ?? "?", 60);
            }
        }

        private static void Money(KmhStack st, string label, float value, bool dim)
        {
            string v = value.ToString("N0");
            if (dim) { label = $"<color=#7A7A7A>{label}</color>"; v = $"<color=#7A7A7A>{v}</color>"; }
            st.ValueRow(label, v);
        }
    }
}
