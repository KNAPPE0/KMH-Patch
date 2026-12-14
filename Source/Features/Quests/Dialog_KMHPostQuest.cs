using System;
using System.Collections.Generic;
using KMHPatch.Features.Quests.Dto;
using KMHPatch.UI;
using UnityEngine;
using Verse;

namespace KMHPatch.Features.Quests
{
    public class Dialog_KMHPostQuest : Window_KMHBase
    {
        public override Vector2 InitialSize => KMHPatch.UI.DialogLayout.FitToScreen(620f, 700f);

        private string _kind              = QuestEntry.KindDeliverItem;
        private string _visibility        = KmhVisibility.Public;
        private string _title             = "";
        private string _description       = "";
        private string _bountySilver      = "0";
        // Auto-cancel after this many hours; 0 / blank = the longest the server allows (it has no "never").
        private string _expiresHours      = "0";
        private string _targetItemDefName = "";
        private string _targetItemQty     = "1";
        private int    _targetQualityIdx  = 0; // 0 = any, 1..7 = Awful..Legendary (or better)

        private string _escortPickupTile  = "";
        private string _escortDropoffTile = "";
        private string _escortTargetDesc  = "";
        private string _defendColonyTile  = "";
        private string _defendDurationDays = "1";
        private string _huntTargetKind     = QuestEntry.HuntAnimalSpecies;
        private string _huntTargetDefName  = "";
        private string _huntTargetLabel    = "";
        private string _huntTargetCount    = "1";
        private string _buildAtTile        = "";
        private string _buildStructureDef  = "";
        private string _buildStructureLabel = "";
        private string _buildCount         = "1";

        public Dialog_KMHPostQuest()
        {
            doCloseX                = true;
            absorbInputAroundWindow = true;
            forcePause              = false;
            draggable               = true;
        }

        protected override void DrawContents(Rect rect)
        {
            float y = DialogLayout.DrawTitle(rect, KmhText.Get("KMH_PostQ_Title", "Post a new quest"));
            DialogLayout.DrawSectionDivider(rect, ref y);

            Color oldCol = GUI.color;
            GUI.color = DialogLayout.MutedColor;
            y += DialogLayout.LabelWrapped(0f, y, rect.width,
                KmhText.Get("KMH_PostQ_Escrow", "Bounty silver is escrowed from your treasury / personal vault at post time.")) + 4f;
            GUI.color = oldCol;

            const float labelW = 180f;
            if (ButtonRow(rect, y, KmhText.Get("KMH_PostQ_Kind", "Kind"), KindLabel(_kind)))
            {
                List<FloatMenuOption> opts = new List<FloatMenuOption>
                {
                    new FloatMenuOption(KindLabel(QuestEntry.KindDeliverItem), () => _kind = QuestEntry.KindDeliverItem),
                    new FloatMenuOption(KindLabel(QuestEntry.KindBounty),      () => _kind = QuestEntry.KindBounty),
                    new FloatMenuOption(KindLabel(QuestEntry.KindEscort),      () => _kind = QuestEntry.KindEscort),
                    new FloatMenuOption(KindLabel(QuestEntry.KindDefend),      () => _kind = QuestEntry.KindDefend),
                    new FloatMenuOption(KindLabel(QuestEntry.KindHunt),        () => _kind = QuestEntry.KindHunt),
                    new FloatMenuOption(KindLabel(QuestEntry.KindBuild),       () => _kind = QuestEntry.KindBuild),
                    new FloatMenuOption(KindLabel(QuestEntry.KindCustom),      () => _kind = QuestEntry.KindCustom),
                };
                Find.WindowStack.Add(new FloatMenu(opts));
            }
            y += 30f;

            // The snapshot never says if an owner routes auto-verified kinds to review, so nothing may promise settlement.
            y += DialogLayout.LabelWrapped(0f, y, rect.width,
                "<color=#A9AFB9>" + KmhText.Get("KMH_PostQ_AutoNote", "Auto-verified kinds settle without you acting - unless this server asks the poster to sign off first.") + "</color>") + 2f;

            // The server refuses guild-only from a poster with no guild: there is no guild key to scope the quest against.
            KmhVisibility.Row(rect, y, 180f, _visibility, v => _visibility = v);
            y += 30f;

            y = DrawTextRow(rect, y, KmhText.Get("KMH_PostQ_FieldTitle", "Title"), ref _title);

            DialogLayout.LabelTrunc(new Rect(0f, y + 4f, labelW, 22f), KmhText.Get("KMH_Fed_Description", "Description"));
            // One line and inert: a line break would draw a second line, and markup would restyle the button.
            string descPreview = string.IsNullOrEmpty(_description)
                ? "<color=#A9AFB9>" + KmhText.Get("KMH_PostQ_ClickToEdit", "(click to edit)") + "</color>"
                : KmhDisplayText.Inert(DialogLayout.OneLine(_description));
            if (IconButton.Draw(new Rect(labelW, y, rect.width - labelW, 26f), null, descPreview))
            {
                Find.WindowStack.Add(new Dialog_KMHMultilineTextInput(
                    title:        KmhText.Get("KMH_PostQ_DescTitle", "Quest description"),
                    confirmLabel: KmhText.Get("KMH_GH_Save", "Save"),
                    initial:      _description ?? "",
                    maxChars:     1024,
                    rejectEmpty:  false,
                    onConfirm:    s => _description = s));
            }
            y += 30f;

            y += 8f;

            Text.Font = GameFont.Medium;
            DialogLayout.LabelTrunc(new Rect(0f, y, rect.width, 22f), KmhText.Get("KMH_PostQ_BountyDelivery", "Bounty + delivery"));
            Text.Font = GameFont.Small;
            y += 26f;

            y = DrawTextRow(rect, y, KmhText.Get("KMH_PostQ_BountySilver", "Bounty silver"), ref _bountySilver);
            y = DrawTextRow(rect, y, KmhText.Get("KMH_PostQ_ExpiresIn", "Expires in (hours, 0 = longest allowed)"), ref _expiresHours);
            y = DrawPerKindFields(rect, y);

            const float btnW = 120f;
            const float btnH = 32f;
            float btnY = rect.height - btnH - 4f;

            if (IconButton.Draw(new Rect(0f, btnY, btnW, btnH), KMHTextures.Cancel, KmhText.Get("KMH_Common_Cancel", "Cancel")))
            {
                Close();
            }
            if (IconButton.Draw(new Rect(rect.width - btnW, btnY, btnW, btnH), KMHTextures.Post, KmhText.Get("KMH_PostListing_Post", "Post")))
            {
                Submit();
            }
        }

        // The label wraps and the row grows with it: "Expires in (hours, 0 = longest allowed)" does not fit 180px.
        private static float DrawTextRow(Rect rect, float y, string label, ref string value) => DialogLayout.FormField(rect, y, 180f, label, ref value, wrapLabel: true);

        private static bool ButtonRow(Rect rect, float y, string label, string value) => DialogLayout.FormButton(rect, y, 180f, label, value);

        private static float DrawPickRow(Rect rect, float y, string label, string pickTitle, string currentLabel,
            string placeholder, List<Dialog_KMHDefPicker.Entry> source, Action<string, string> onPick)
        {
            string display = string.IsNullOrEmpty(currentLabel) ? $"<color=#A9AFB9>{placeholder}</color>" : currentLabel;
            if (ButtonRow(rect, y, label, display))
                Find.WindowStack.Add(new Dialog_KMHDefPicker(pickTitle, source, onPick));
            return y + 30f;
        }

        private static float DrawTileRow(Rect rect, float y, string label, ref string value)
        {
            const float labelW = 180f;
            const float btnW   = 76f;
            DialogLayout.LabelTrunc(new Rect(0f, y + 4f, labelW, 22f), label);
            float fieldW = rect.width - labelW - btnW - 6f;
            value = Widgets.TextField(new Rect(labelW, y, fieldW, 26f), value ?? "");
            if (Widgets.ButtonText(new Rect(labelW + fieldW + 6f, y, btnW, 26f), KmhText.Get("KMH_PostQ_CurrentTile", "Current")))
            {
                int tile = Find.CurrentMap?.Tile ?? -1;
                if (tile >= 0) value = tile.ToString();
                else Notifications.KmhNotifications.Neutral(KmhText.Get("KMH_PostQ_NoMapTile", "No current map tile - enter one manually."));
            }
            return y + 30f;
        }

        internal static string KindLabel(string kind)
        {
            switch (kind)
            {
                case QuestEntry.KindBounty: return KmhText.Get("KMH_PostQ_KindBounty", "Bounty (manual sign-off)");
                // Nothing watches an escort or a defence: the claimer reports it, and the server always sends a build to review.
                case QuestEntry.KindEscort: return KmhText.Get("KMH_PostQ_KindEscort", "Escort (claimer reports)");
                case QuestEntry.KindDefend: return KmhText.Get("KMH_PostQ_KindDefend", "Defend (claimer reports)");
                case QuestEntry.KindHunt:   return KmhText.Get("KMH_PostQ_KindHunt", "Hunt (auto-verified)");
                case QuestEntry.KindBuild:  return KmhText.Get("KMH_PostQ_KindBuild", "Build (auto-checked, you sign off)");
                case QuestEntry.KindCustom: return KmhText.Get("KMH_PostQ_KindCustom", "Custom (proof + review)");
                default:                    return KmhText.Get("KMH_PostQ_KindDeliver", "Deliver item (auto-verified)");
            }
        }

        private float DrawPerKindFields(Rect rect, float y)
        {
            switch (_kind)
            {
                case QuestEntry.KindDeliverItem:
                    string targetDisplay = string.IsNullOrEmpty(_targetItemDefName)
                        ? "<color=#A9AFB9>" + KmhText.Get("KMH_PostQ_PickAnItem", "(pick an item)") + "</color>"
                        : ItemLabels.ResolveLabel(_targetItemDefName);
                    if (ButtonRow(rect, y, KmhText.Get("KMH_PostQ_TargetItem", "Target item"), targetDisplay))
                    {
                        UI.KmhItemPickerService.Open(
                            title:           KmhText.Get("KMH_PostQ_PickTargetItem", "Pick target item"),
                            pickActionLabel: KmhText.Get("KMH_PostListing_Select", "Select"),
                            source:          UI.KmhItemPickerService.AllPickableItems(),
                            onPick:          (defName, qty) => { _targetItemDefName = defName; _targetItemQty = qty.ToString(); },
                            closeOnPick:     true);
                    }
                    y += 30f;
                    y = DrawTextRow(rect, y, KmhText.Get("KMH_PostQ_TargetQty", "Target item qty"), ref _targetItemQty);

                    string qLabel = _targetQualityIdx > 0 ? KmhText.Get("KMH_Want_QualityOrBetter", "{0} or better", ItemKeys.QualityName(_targetQualityIdx))
                                                          : KmhText.Get("KMH_PostWant_Any", "Any");
                    if (ButtonRow(rect, y, KmhText.Get("KMH_PostQ_RequiredQuality", "Required quality"), qLabel))
                    {
                        List<FloatMenuOption> qOpts = new List<FloatMenuOption>
                        {
                            new FloatMenuOption(KmhText.Get("KMH_PostWant_Any", "Any"), () => _targetQualityIdx = 0),
                        };
                        for (int qi = 1; qi <= 7; qi++)
                        {
                            int captured = qi;
                            qOpts.Add(new FloatMenuOption(KmhText.Get("KMH_Want_QualityOrBetter", "{0} or better", ItemKeys.QualityName(captured)),
                                () => _targetQualityIdx = captured));
                        }
                        Find.WindowStack.Add(new FloatMenu(qOpts));
                    }
                    return y + 30f;

                case QuestEntry.KindEscort:
                    y = DrawTileRow(rect, y, KmhText.Get("KMH_PostQ_PickupTile", "Pickup tile"),  ref _escortPickupTile);
                    y = DrawTileRow(rect, y, KmhText.Get("KMH_PostQ_DropoffTile", "Dropoff tile"), ref _escortDropoffTile);
                    return DrawTextRow(rect, y, KmhText.Get("KMH_PostQ_EscortWho", "Who/what to escort"), ref _escortTargetDesc);

                case QuestEntry.KindDefend:
                    y = DrawTileRow(rect, y, KmhText.Get("KMH_PostQ_DefendTile", "Colony tile to defend"), ref _defendColonyTile);
                    return DrawTextRow(rect, y, KmhText.Get("KMH_PostQ_DefendDays", "Defense window (days)"), ref _defendDurationDays);

                case QuestEntry.KindHunt:
                    if (ButtonRow(rect, y, KmhText.Get("KMH_PostQ_HuntType", "Hunt target type"), HuntKindLabel(_huntTargetKind)))
                    {
                        Find.WindowStack.Add(new FloatMenu(new List<FloatMenuOption>
                        {
                            new FloatMenuOption(HuntKindLabel(QuestEntry.HuntAnimalSpecies), () => SetHuntKind(QuestEntry.HuntAnimalSpecies)),
                            new FloatMenuOption(HuntKindLabel(QuestEntry.HuntPawnKind),      () => SetHuntKind(QuestEntry.HuntPawnKind)),
                            new FloatMenuOption(HuntKindLabel(QuestEntry.HuntNamedRaider),   () => SetHuntKind(QuestEntry.HuntNamedRaider)),
                        }));
                    }
                    y += 30f;
                    if (_huntTargetKind == QuestEntry.HuntNamedRaider)
                        y = DrawTextRow(rect, y, KmhText.Get("KMH_PostQ_RaiderName", "Raider name"), ref _huntTargetDefName);
                    else
                        y = DrawPickRow(rect, y, KmhText.Get("KMH_PostQ_Target", "Target"), KmhText.Get("KMH_PostQ_PickTarget", "Pick target"),
                            _huntTargetLabel, KmhText.Get("KMH_PostQ_PickATarget", "(pick a target)"),
                            _huntTargetKind == QuestEntry.HuntPawnKind ? DefBrowsers.PawnKinds() : DefBrowsers.Animals(),
                            (d, l) => { _huntTargetDefName = d; _huntTargetLabel = l; });
                    return DrawTextRow(rect, y, KmhText.Get("KMH_PostQ_HowMany", "How many"), ref _huntTargetCount);

                case QuestEntry.KindBuild:
                    y = DrawTileRow(rect, y, KmhText.Get("KMH_PostQ_BuildTile", "Build at tile"), ref _buildAtTile);
                    y = DrawPickRow(rect, y, KmhText.Get("KMH_PostQ_Structure", "Structure"), KmhText.Get("KMH_PostQ_PickStructure", "Pick structure"),
                        _buildStructureLabel, KmhText.Get("KMH_PostQ_PickAStructure", "(pick a structure)"),
                        DefBrowsers.Buildings(),
                        (d, l) => { _buildStructureDef = d; _buildStructureLabel = l; });
                    return DrawTextRow(rect, y, KmhText.Get("KMH_PostQ_HowMany", "How many"), ref _buildCount);

                case QuestEntry.KindCustom:
                {
                    Color old = GUI.color;
                    GUI.color = DialogLayout.MutedColor;
                    float h = DialogLayout.LabelWrapped(0f, y + 4f, rect.width,
                        KmhText.Get("KMH_PostQ_CustomNote", "Custom quests are judged by you: the claimer submits proof and you approve or reject. Put clear instructions (20+ chars) in the description."));
                    GUI.color = old;
                    return y + h + 8f;
                }

                default:
                {
                    Color old = GUI.color;
                    GUI.color = DialogLayout.MutedColor;
                    float h = DialogLayout.LabelWrapped(0f, y + 4f, rect.width,
                        KmhText.Get("KMH_PostQ_BountyNote", "Bounty quests have no automatic target - the claimer marks for your sign-off."));
                    GUI.color = old;
                    return y + Mathf.Max(30f, h + 8f);
                }
            }
        }

        // An animal defName is not a valid pawn-kind, so switching sub-kind must clear the picked target.
        private void SetHuntKind(string k)
        {
            if (_huntTargetKind == k) return;
            _huntTargetKind    = k;
            _huntTargetDefName = "";
            _huntTargetLabel   = "";
        }

        private static string HuntKindLabel(string k)
        {
            switch (k)
            {
                case QuestEntry.HuntPawnKind:    return KmhText.Get("KMH_PostQ_HuntPawnKind", "Pawn kind");
                case QuestEntry.HuntNamedRaider: return KmhText.Get("KMH_PostQ_HuntRaider", "Named raider");
                default:                         return KmhText.Get("KMH_PostQ_HuntAnimal", "Animal species");
            }
        }

        private void Submit()
        {
            if (!int.TryParse((_bountySilver ?? "").Trim(), out int bounty) || bounty < 0)
            {
                Notifications.KmhNotifications.Rejected(KmhText.Get("KMH_PostQ_BadBounty", "Bounty silver: enter a whole number (0 allowed)"));
                return;
            }

            // Expiry: empty, "0" and omitted all mean the server maximum.
            string expRaw = (_expiresHours ?? "").Trim();
            int expHours = 0;
            if (expRaw.Length > 0 && (!int.TryParse(expRaw, out expHours) || expHours < 0))
            {
                Notifications.KmhNotifications.Rejected(KmhText.Get("KMH_PostQ_BadExpiry", "Expires in: enter 0 (the longest allowed) or a positive whole number of hours"));
                return;
            }

            QuestEntry draft = new QuestEntry
            {
                Kind         = _kind,
                Visibility   = _visibility,
                Title        = (_title ?? "").Trim(),
                Description  = (_description ?? "").Trim(),
                BountySilver = bounty,
            };

            // Light client-side checks only; the server re-validates and replies with a chat reason on rejection.
            switch (_kind)
            {
                case QuestEntry.KindDeliverItem:
                    if (!int.TryParse((_targetItemQty ?? "").Trim(), out int dq) || dq <= 0)
                    { Notifications.KmhNotifications.Rejected(KmhText.Get("KMH_PostQ_BadQty", "Target item qty: enter a positive whole number")); return; }
                    draft.TargetItemDefName  = (_targetItemDefName ?? "").Trim();
                    draft.TargetItemQty      = dq;
                    draft.TargetQualityIndex = _targetQualityIdx;
                    break;

                case QuestEntry.KindEscort:
                    if (!TryTile(_escortPickupTile, out int ep) || !TryTile(_escortDropoffTile, out int ed))
                    { Notifications.KmhNotifications.Rejected(KmhText.Get("KMH_PostQ_BadEscortTiles", "Pickup/dropoff tiles must be whole numbers")); return; }
                    draft.EscortPickupTile        = ep;
                    draft.EscortDropoffTile       = ed;
                    draft.EscortTargetDescription = (_escortTargetDesc ?? "").Trim();
                    break;

                case QuestEntry.KindDefend:
                    if (!TryTile(_defendColonyTile, out int dc))
                    { Notifications.KmhNotifications.Rejected(KmhText.Get("KMH_PostQ_BadColonyTile", "Colony tile must be a whole number")); return; }
                    if (!UI.KmhNumberInput.TryParse(_defendDurationDays, out decimal days, out bool ambiguous) || days <= 0m)
                    { Notifications.KmhNotifications.Rejected(ambiguous ? UI.KmhNumberInput.AmbiguousText() : KmhText.Get("KMH_PostQ_BadDays", "Defense window: enter days > 0")); return; }
                    draft.DefendColonyTile        = dc;
                    draft.DefendDurationGameTicks = (long)(days * 60000m); // 60k ticks per in-game day
                    break;

                case QuestEntry.KindHunt:
                    if (string.IsNullOrWhiteSpace(_huntTargetDefName))
                    { Notifications.KmhNotifications.Rejected(_huntTargetKind == QuestEntry.HuntNamedRaider ? KmhText.Get("KMH_PostQ_EnterRaider", "Enter a raider name")
                                                                                                         : KmhText.Get("KMH_PostQ_PickHunt", "Pick a hunt target")); return; }
                    if (!int.TryParse((_huntTargetCount ?? "").Trim(), out int hc) || hc <= 0)
                    { Notifications.KmhNotifications.Rejected(KmhText.Get("KMH_PostQ_BadHuntCount", "Hunt count: enter a positive whole number")); return; }
                    draft.HuntTargetKind    = _huntTargetKind;
                    draft.HuntTargetDefName = (_huntTargetDefName ?? "").Trim();
                    draft.HuntTargetCount   = hc;
                    break;

                case QuestEntry.KindBuild:
                    if (string.IsNullOrWhiteSpace(_buildStructureDef))
                    { Notifications.KmhNotifications.Rejected(KmhText.Get("KMH_PostQ_PickStructureToBuild", "Pick a structure to build")); return; }
                    if (!TryTile(_buildAtTile, out int bt))
                    { Notifications.KmhNotifications.Rejected(KmhText.Get("KMH_PostQ_BadBuildTile", "Build tile must be a whole number")); return; }
                    if (!int.TryParse((_buildCount ?? "").Trim(), out int bc) || bc <= 0)
                    { Notifications.KmhNotifications.Rejected(KmhText.Get("KMH_PostQ_BadBuildCount", "Build count: enter a positive whole number")); return; }
                    draft.BuildAtTile           = bt;
                    draft.BuildStructureDefName = (_buildStructureDef ?? "").Trim();
                    draft.BuildCount            = bc;
                    break;

                case QuestEntry.KindCustom:
                    if (draft.Description.Length < 20)
                    { Notifications.KmhNotifications.Rejected(KmhText.Get("KMH_PostQ_CustomShort", "Custom quests need a 20+ char description")); return; }
                    break;
            }

            if (QuestHandler.TryPostDraft(draft, expHours))
                Close();
        }

        private static bool TryTile(string s, out int tile)
            => int.TryParse((s ?? "").Trim(), out tile) && tile >= 0;
    }
}
