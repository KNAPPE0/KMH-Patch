using System;
using System.Collections.Generic;
using KMHPatch.Features.LinkedAccounts;
using KMHPatch.Features.PlayerStats.Dto;
using KMHPatch.Features.Reputation;
using KMHPatch.UI;
using UnityEngine;
using Verse;

namespace KMHPatch.Features.PlayerStats
{
    public class Dialog_KMHColonistProfile : Window_KMHBase
    {
        private readonly string _username;
        private Tab     _tab = Tab.Bio;
        private Vector2 _scroll;

        private enum Tab { Bio, Health, Combat, Skills, History }

        public Dialog_KMHColonistProfile(string username)
        {
            _username = username ?? "";
            doCloseX = true;
            forcePause = false;
            absorbInputAroundWindow = true;
            draggable = true;
            resizeable = true;
            PlayerStatsHandler.RequestColonist(_username);
        }

        public override Vector2 InitialSize => KMHPatch.UI.DialogLayout.FitToScreen(620f, 640f);

        protected override void DrawContents(Rect rect)
        {
            List<PlayerLeaderboardEntry> all = PlayerStatsCache.Entries;
            PlayerLeaderboardEntry e = all?.Find(x => string.Equals(x.Username, _username, StringComparison.OrdinalIgnoreCase));

            float y = DialogLayout.DrawTitle(rect, KmhText.Get("KMH_ColProf_Title", "Colonist Profile"));
            DialogLayout.DrawSectionDivider(rect, ref y);

            if (e == null)
            {
                DialogLayout.LabelTrunc(new Rect(0f, y, rect.width, 24f), Muted(KmhText.Get("KMH_ColProf_NoStats", "No stats for this player yet.")));
                if (DialogLayout.DrawCloseButton(rect)) Close();
                return;
            }

            string guild  = string.IsNullOrEmpty(e.GuildName) ? Muted(KmhText.Get("KMH_ColProf_NoGuild", "no guild")) : KmhDisplayText.GuildName(e.GuildName);
            string colony = string.IsNullOrEmpty(e.ColonyName) ? Muted(KmhText.Get("KMH_ColProf_NoColony", "no colony reported yet")) : $"<b>{I(e.ColonyName)}</b>";
            DialogLayout.LabelTrunc(new Rect(0f, y, rect.width, 22f),
                $"{LinkedAccountsCache.Format(_username)}  <color=#A9AFB9>·</color>  {colony}  <color=#A9AFB9>·</color>  {guild}");
            y += 24f;
            DialogLayout.DrawSectionDivider(rect, ref y);

            ColonistProfile d = ColonistProfileCache.Get(_username);

            string topName = !string.IsNullOrEmpty(e.TopColonistName) ? e.TopColonistName : (d?.Name ?? "");
            if (string.IsNullOrEmpty(topName))
            {
                DialogLayout.LabelTrunc(new Rect(0f, y, rect.width, 22f), Muted(KmhText.Get("KMH_ColProf_NoColonist", "No colonist reported for this colony yet.")));
                if (DialogLayout.DrawCloseButton(rect)) Close();
                return;
            }
            Color old = GUI.color;
            DialogLayout.LabelTrunc(new Rect(0f, y, rect.width, 22f),
                $"<b>{I(topName)}</b>  <color=#A9AFB9>·</color>  {I(string.IsNullOrEmpty(e.TopColonistTitle) ? (d?.Title ?? "") : e.TopColonistTitle)}  <color=#A9AFB9>·</color>  "
                + KmhText.Get("KMH_RecD_Kills", "{0} kills", e.TopColonistKills));
            y += 22f;
            if (d != null && !string.IsNullOrEmpty(d.GenderAge))
            {
                GUI.color = DialogLayout.MutedColor;
                DialogLayout.LabelTrunc(new Rect(0f, y, rect.width, 18f), $"{I(d.GenderAge)} · {I(d.Descriptor)}");
                GUI.color = old;
                y += 20f;
            }

            int cur = 0;
            for (int i = 0; i < TabOrder.Length; i++) if (TabOrder[i] == _tab) { cur = i; break; }
            y = DialogLayout.TabRow(y, rect.width, TabLabels(), cur, i => _tab = TabOrder[i]);

            Rect body = new Rect(0f, y, rect.width, DialogLayout.BodyHeight(rect, y));
            Widgets.DrawMenuSection(body);

            if (!ColonistProfileCache.Has(_username))
                DialogLayout.LabelTrunc(new Rect(body.x + 8f, body.y + 8f, body.width - 16f, 22f), Muted(KmhText.Get("KMH_ColProf_Loading", "Loading colonist…")));
            else if (d == null)
                DialogLayout.LabelTrunc(new Rect(body.x + 8f, body.y + 8f, body.width - 16f, 22f), Muted(KmhText.Get("KMH_ColProf_NoDetail", "No colonist detail available.")));
            else
            {
                // Rebuilt only for a new profile or tab: each arriving profile is a fresh object.
                if (!ReferenceEquals(_linesFor, d) || _linesTab != _tab) { _lines = BuildLines(d); _linesFor = d; _linesTab = _tab; }
                DrawLines(body, _lines);
            }

            if (DialogLayout.DrawCloseButton(rect)) Close();
        }

        private List<(string text, bool header)> _lines;
        private ColonistProfile _linesFor;
        private Tab _linesTab;

        private static readonly Tab[]    TabOrder  = { Tab.Bio, Tab.Health, Tab.Combat, Tab.Skills, Tab.History };
        private static string[] TabLabels() => new[]
        {
            KmhText.Get("KMH_ColProf_TabBio", "Bio"), KmhText.Get("KMH_ColProf_TabHealth", "Health"), KmhText.Get("KMH_ColProf_TabCombat", "Combat"),
            KmhText.Get("KMH_ColProf_TabSkills", "Skills"), KmhText.Get("KMH_ColProf_TabHistory", "History"),
        };

        private static string Muted(string s) => "<color=#A9AFB9>" + s + "</color>";

        private static string Story(string s) => "<color=#c4cad6>" + (string.IsNullOrEmpty(s) ? "-" : I(s)) + "</color>";

        private List<(string text, bool header)> BuildLines(ColonistProfile d)
        {
            List<(string, bool)> L = new List<(string, bool)>();
            void H(string s) => L.Add((s, true));
            void R(string s) => L.Add((s, false));
            string damage = KmhText.Get("KMH_ColProf_DamageTaken", "Damage taken: {0}", d.DamageTaken);

            switch (_tab)
            {
                case Tab.Health:
                    H(KmhText.Get("KMH_ColProf_Overall", "Overall"));
                    R(KmhText.Get("KMH_ColProf_Health", "Health: <b>{0}%</b>", d.HealthPct));
                    R(KmhText.Get("KMH_ColProf_Pain", "Pain: {0}%", d.PainPct));
                    foreach (ColonistCapacity c in d.Capacities) R($"{I(c.Name)}: {c.Pct}%");
                    L.Add(("", false));
                    H(KmhText.Get("KMH_ColProf_Conditions", "Conditions"));
                    if (d.Conditions.Count == 0) R(Muted(KmhText.Get("KMH_ColProf_NoConditions", "No notable long-term conditions.")));
                    else foreach (string c in d.Conditions) R($"• {I(c)}");
                    break;

                case Tab.Combat:
                    H(KmhText.Get("KMH_ColProf_CombatSummary", "Combat Summary"));
                    R(KmhText.Get("KMH_ColProf_TotalKills", "Total kills: <b>{0}</b>", d.TotalKills));
                    R(KmhText.Get("KMH_ColProf_KillKinds", "Humanlike: {0}   Mechanoid: {1}   Animal: {2}", d.HumanlikeKills, d.MechanoidKills, d.AnimalKills));
                    R(damage);
                    R(KmhText.Get("KMH_ColProf_Weapon", "Weapon: {0}", I(d.Weapon)
                        + (string.IsNullOrEmpty(d.WeaponQuality) || d.WeaponQuality == "None" ? "" : $" ({I(d.WeaponQuality)})")));
                    if (d.RecentCombat.Count > 0)
                    {
                        L.Add(("", false));
                        H(KmhText.Get("KMH_ColProf_RecentCombat", "Recent combat"));
                        foreach (string c in d.RecentCombat) R($"• {I(c)}");
                    }
                    break;

                case Tab.Skills:
                    H(KmhText.Get("KMH_ColProf_TabSkills", "Skills"));
                    if (d.Skills.Count == 0) R(Muted(KmhText.Get("KMH_ColProf_NoSkills", "No skills reported.")));
                    else foreach (ColonistSkill sk in d.Skills) R($"{I(sk.Name)}   <b>{sk.Level}</b> {Passion(sk.Passion)}");
                    break;

                case Tab.History:
                {
                    H(KmhText.Get("KMH_ColProf_Service", "Service"));
                    R(KmhText.Get("KMH_ColProf_DaysBold", "Days in colony: <b>{0}</b>", d.DaysInColony)
                      + (d.DaysInColony > 0 ? "  " + Muted(KmhText.Get("KMH_ColProf_Years", "· about {0} year(s) of colony time", Mathf.Max(1, d.DaysInColony / 60))) : ""));
                    R(KmhText.Get("KMH_ColProf_Origin", "Origin: {0}", Story(d.Childhood)));
                    if (!string.IsNullOrEmpty(d.Adulthood))
                        R(KmhText.Get("KMH_ColProf_Became", "Became: {0}", Story(d.Adulthood)));

                    L.Add(("", false));
                    H(KmhText.Get("KMH_ColProf_BeenThrough", "What they have been through"));
                    R(KmhText.Get("KMH_ColProf_KillsLine", "Kills: <b>{0}</b>", d.TotalKills) + "  "
                      + Muted(KmhText.Get("KMH_ColProf_KillsSplit", "· {0} humanlike, {1} mechanoid, {2} animal", d.HumanlikeKills, d.MechanoidKills, d.AnimalKills)));
                    R(damage);
                    if (d.RecentCombat != null && d.RecentCombat.Count > 0)
                        foreach (string c in d.RecentCombat) R($"• {I(c)}");
                    else R(Muted(KmhText.Get("KMH_ColProf_NoRecentCombat", "No recent combat recorded.")));

                    L.Add(("", false));
                    H(KmhText.Get("KMH_ColProf_LastingMarks", "Lasting marks"));
                    if (d.Conditions != null && d.Conditions.Count > 0)
                        foreach (string c in d.Conditions) R($"• {I(c)}");
                    else R(Muted(KmhText.Get("KMH_ColProf_Unscarred", "None - unscarred so far.")));
                    break;
                }

                default:
                    H(KmhText.Get("KMH_ColProf_Backstory", "Backstory"));
                    R(KmhText.Get("KMH_ColProf_Childhood", "Childhood: {0}", Story(d.Childhood)));
                    R(KmhText.Get("KMH_ColProf_Adulthood", "Adulthood: {0}", Story(d.Adulthood)));
                    R(KmhText.Get("KMH_ColProf_Days", "Days in colony: {0}", d.DaysInColony));
                    L.Add(("", false));
                    H(KmhText.Get("KMH_ColProf_Traits", "Traits"));
                    if (d.Traits.Count == 0) R(Muted(KmhText.Get("KMH_ColProf_None", "None.")));
                    else foreach (string t in d.Traits) R($"• {I(t)}");
                    L.Add(("", false));
                    H(KmhText.Get("KMH_ColProf_Incapable", "Incapable Of"));
                    if (d.Incapable.Count == 0) R(Muted(KmhText.Get("KMH_ColProf_NoIncapable", "No incapabilities recorded.")));
                    else R(I(string.Join(", ", d.Incapable)));
                    break;
            }
            return L;
        }

        private void DrawLines(Rect body, List<(string text, bool header)> lines)
        {
            Rect inner = body.ContractedBy(8f);
            float lineH = DialogLayout.TextRowH;
            float viewH = Mathf.Max(inner.height, lines.Count * lineH + 6f);
            Rect viewRect = new Rect(0f, 0f, inner.width - DialogLayout.ScrollbarReserveWidth, viewH);

            Widgets.BeginScrollView(inner, ref _scroll, viewRect);
            float ly = 0f;
            foreach ((string text, bool header) in lines)
            {
                if (header) DialogLayout.LabelTrunc(new Rect(0f, ly, viewRect.width, lineH), $"<color=#f0c04f><b>{text}</b></color>");
                else if (!string.IsNullOrEmpty(text)) DialogLayout.LabelTrunc(new Rect(8f, ly, viewRect.width - 8f, lineH), text);
                ly += lineH;
            }
            Widgets.EndScrollView();
        }

        // Every string here was typed or generated in another player's game.
        private static string I(string s) => KmhDisplayText.Inert(s ?? "");

        private static string Passion(int passion) => passion >= 2 ? "<color=#ff9d4d>++</color>" : passion == 1 ? "<color=#f0c04f>+</color>" : "";
    }
}
