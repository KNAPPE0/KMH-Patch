using System;
using System.Collections.Generic;
using KMHPatch.Features.Chat.Dto;
using KMHPatch.Features.Enforcement;
using KMHPatch.Features.LinkedAccounts;
using KMHPatch.UI;
using UnityEngine;
using Verse;

namespace KMHPatch.Features.Chat
{
    public class ChatPanel
    {
        private readonly string _channel;
        private Vector2 _scroll;
        private string  _input = "";
        private string _countedChannel;
        private long   _countedTop;

        private static long TopId(List<ChatMessage> msgs) => msgs.Count > 0 ? msgs[msgs.Count - 1].Id : 0;

        // Lines are sorted by id, so the new ones are a run at the end.
        internal static int NewerThan(List<ChatMessage> msgs, long seenTop)
        {
            int n = 0;
            for (int i = msgs.Count - 1; i >= 0 && msgs[i].Id > seenTop; i--) n++;
            return n;
        }
        // Media finishing its download moves every offset below it, so the view pins to a MESSAGE, not a pixel row.
        private long  _anchorId;
        private float _anchorOffset;
        private int   _unreadBelow;
        private bool    _pinnedBottom = true;
        private string  _controlName;
        private bool    _refocus;
        private bool    _hadFocus;
        private int     _refocusPasses;
        private int     _heldId;
        private const int RefocusGiveUp = 60;
        private bool    _focusedOnce;

        // False in a floating window: a focused TextField swallows RimWorld's keys and the camera stops responding.
        public bool AutoFocus = true;

        public ChatPanel(string channel) { _channel = channel ?? ChatCache.ServerChannel; _controlName = "kmhChat_" + _channel; }

        public string Channel => _channel;

        // Read a frame later by the window, which decides whether Enter belongs here before anything is drawn.
        public bool InputFocused { get; private set; }

        // Not done on every draw, or focus is yanked back the moment the player clicks anything else.
        public void RequestFocus() => _refocus = true;

        public void InsertMention(string name) => _input = ChatMentions.Insert(_input, name);

        public float Opacity = 1f;

        // Never inherited: rows measured in one font but drawn in whatever the last window left get cut off.
        internal const GameFont LogFont = GameFont.Small;

        private Action<Rect> _drawBody;

        public void Draw(Rect rect) => InLogFont(_drawBody ??= DrawBody, rect);

        internal static void InLogFont(Action<Rect> draw, Rect rect)
        {
            GameFont callerFont = Text.Font;
            Text.Font = LogFont;
            try { draw(rect); }
            finally { Text.Font = callerFont; }
        }

        private void DrawBody(Rect rect)
        {
            ChatCache.MarkRead(_channel);

            const float inputH = 30f, gap = 6f;
            Rect logRect   = new Rect(rect.x, rect.y, rect.width, rect.height - inputH - gap);
            float sendW    = Mathf.Clamp(rect.width * 0.22f, 44f, 80f);
            Rect inputRect = new Rect(rect.x, rect.yMax - inputH, Mathf.Max(40f, rect.width - sendW - 4f), inputH);
            Rect sendRect  = new Rect(inputRect.xMax + 4f, rect.yMax - inputH, sendW, inputH);

            // Laid out BEFORE the log: IMGUI ids follow draw order, so a log gaining a row moves the caret off this field.
            bool enter = EnterPressed();
            bool tab   = TabPressed();

            if (Event.current.type == EventType.MouseDown && inputRect.Contains(Event.current.mousePosition))
                RaiseHost();

            GUI.SetNextControlName(_controlName);
            if (ChatChannels.IsGlobal(_channel) && string.IsNullOrEmpty(_input)) _input = WithFailedDraft(_input);
            _input = Widgets.TextField(inputRect, _input ?? "");

            if (enter)
            {
                // Consumed only now, so _input is current and the keypress cannot reach the window's accept handler.
                Event.current.Use();
                Send();
            }
            if (Widgets.ButtonText(sendRect, KmhText.Get("KMH_Dm_Send", "Send"))) { Send(); _refocus = true; }

            DrawMentionSuggestions(new Rect(inputRect.x, inputRect.y - 26f, inputRect.width, 24f), tab);

            string focusedNow = GUI.GetNameOfFocusedControl();
            if (DriftedOffField(_hadFocus, focusedNow == _controlName, focusedNow, GUIUtility.keyboardControl, _heldId))
                _refocus = true;
            _hadFocus = InputFocused = focusedNow == _controlName;
            if (InputFocused) _heldId = GUIUtility.keyboardControl;

            if (AutoFocus && !_focusedOnce) { _focusedOnce = true; _refocus = true; }

            if (_refocus)
            {
                if (ShouldTakeFocus(InputFocused, ++_refocusPasses)) GUI.FocusControl(_controlName);
                else { _refocus = false; _refocusPasses = 0; }
            }

            UI.KmhGlass.Section(logRect, Opacity);
            DrawLog(logRect.ContractedBy(4f));
        }

        // Drift is only a shifted id (same id, now unnamed); a click into another field is the player's choice to keep.
        internal static bool DriftedOffField(bool hadFocus, bool hasFocus, string focusedName, int keyboardControl, int heldId)
            => hadFocus && !hasFocus && string.IsNullOrEmpty(focusedName) && keyboardControl != 0 && keyboardControl == heldId;

        // Never ask while the field already holds the caret: re-applying focus resets the editor and eats keystrokes.
        internal static bool ShouldTakeFocus(bool alreadyFocused, int passes)
            => !alreadyFocused && passes <= RefocusGiveUp;

        // Text layout is the expensive half and changes only with the log or the width; picture heights are lookups.
        private List<ChatMessage> _measured = new List<ChatMessage>();
        private long   _measuredGeneration = -1;
        private bool   _measuredDiscordTag;
        private bool   _measuredOfficial, _anyDevClaim;

        // The shield sits in a gutter before the line, so its place never depends on how wide the time or name drew.
        private static float Gutter(bool dev) => dev && KmhDeveloperMark.Icon != null ? KmhDeveloperMark.IconSize + 7f : 0f;
        private (bool, bool) _measuredVideo;
        private float  _measuredWidth = -1f;

        // Line() renders linked names, staff badges and the theme too, none of which bumps the chat generation;
        // the shared generation would relayout the whole log for every treasury or world push.
        private (object, object, int, (int, bool, string, string, string, string, string), string) _measuredNames;
        private struct LogRow
        {
            public string Line, Tip, Watch;
            public bool Dev;
            public (string Link, bool NeedsClick) Video;
            public float TextHeight;

            // Playback and downloads can move rows between draws without changing the chat log.
            public string Prepared;
            public float Top, MediaHeight;
            public float Height => TextHeight + MediaHeight + 2f;
        }

        private LogRow[] _rows = Array.Empty<LogRow>();

        private void DrawLog(Rect box)
        {
            float viewW = Mathf.Max(1f, box.width - DialogLayout.ScrollbarReserveWidth);
            long generation = ChatCache.Generation;
            var names = LinkedAccounts.LinkedAccountsCache.NamesKey;
            bool discordTag = KMHPatchMod.Settings?.ShowDiscordTag ?? true;
            var video = (ChatVideoPrepare.Available, ChatVideoPrepare.PlaysYouTube);
            // Asked only while a line claims the mark: a server's card can arrive after its lines.
            bool official = _anyDevClaim && KmhDeveloperMark.OnOfficialServer();
            bool stale = generation != _measuredGeneration
                      || official != _measuredOfficial
                      || !names.Equals(_measuredNames)
                      || discordTag != _measuredDiscordTag
                      || !video.Equals(_measuredVideo);
            bool rewrap = stale || !Mathf.Approximately(_measuredWidth, viewW);

            if (stale)
            {
                int oldCount = _measured.Count;
                _measured = ChatCache.Recent(_channel);
                if (_rows.Length < _measured.Count)
                    _rows = new LogRow[Mathf.NextPowerOfTwo(_measured.Count)];
                else if (_measured.Count < oldCount)
                    Array.Clear(_rows, _measured.Count, oldCount - _measured.Count);
                _anyDevClaim = false;
                for (int i = 0; i < _measured.Count; i++)
                {
                    ChatMessage m = _measured[i];
                    ref LogRow row = ref _rows[i];
                    _anyDevClaim |= m.SenderDeveloper;
                    row.Line = Drawn(Line(m, out bool compacted), Compat.KmhGameVersion.IsCoreClr);
                    row.Tip = TipFor(m, compacted);
                    row.Dev = KmhDeveloperMark.Shows(m);
                    if (row.Dev) row.Tip = row.Tip == null ? KmhDeveloperMark.Tip() : KmhDeveloperMark.Tip() + "\n\n" + row.Tip;
                    bool links = !m.SuppressBodyPreviews && m.Body?.IndexOf("https://", StringComparison.OrdinalIgnoreCase) >= 0;
                    row.Watch = links ? WatchFor(m) : "";
                    string file = links && string.IsNullOrEmpty(m.ImageUrl) && ChatVideoPrepare.Available
                        ? ChatVideoLink.FirstVideoFileUrl(m.Body) : "";
                    row.Video = VideoFor(m, row.Watch, file);
                }
                _measuredGeneration = generation; _measuredVideo = video;
                _measuredNames = names; _measuredDiscordTag = discordTag;
                _measuredOfficial = _anyDevClaim && KmhDeveloperMark.OnOfficialServer();
            }

            List<ChatMessage> msgs = _measured;
            // Keep dimensions and consent live, but reuse the validated URLs until the log or server changes.
            float total = 0f;
            for (int i = 0; i < msgs.Count; i++)
            {
                ref LogRow row = ref _rows[i];
                if (rewrap) row.TextHeight = Mathf.Max(DialogLayout.TextRowH, Text.CalcHeight(row.Line, viewW - Gutter(row.Dev)));
                row.Top = total;
                row.Prepared = ActiveLink(row.Video);
                row.MediaHeight = ImageBlockHeight(msgs[i], viewW, row.Watch, row.Prepared);
                total += row.Height;
            }
            if (rewrap) _measuredWidth = viewW;

            Rect view = new Rect(0f, 0f, viewW, Mathf.Max(total, box.height));
            float maxScroll = Mathf.Max(0f, total - box.height);

            // Counted by id, not by length: a channel at its line cap stays the same length as new lines arrive.
            if (_countedChannel != _channel) { _countedChannel = _channel; _countedTop = TopId(msgs); }
            int added = NewerThan(msgs, _countedTop);
            _countedTop = System.Math.Max(_countedTop, TopId(msgs));

            if (_pinnedBottom)
            {
                _scroll.y = maxScroll;
                _unreadBelow = 0;
            }
            else
            {
                if (_anchorId != 0)
                {
                    int a = IndexOfId(msgs, _anchorId);
                    if (a >= 0) _scroll.y = Mathf.Clamp(_rows[a].Top - _anchorOffset, 0f, maxScroll);
                }
                if (added > 0) _unreadBelow += added;
            }

            Widgets.BeginScrollView(box, ref _scroll, view);
            if (msgs.Count == 0)
                DialogLayout.LabelTrunc(new Rect(2f, 2f, viewW, DialogLayout.TextRowH), Muted(UI.KmhText.Get("KMH_ChatP_NoMessages", "No messages yet. Say hello!")));
            for (int i = 0; i < msgs.Count; i++)
            {
                ref LogRow row = ref _rows[i];
                if (row.Top > _scroll.y + box.height + RowMargin) break;
                if (!OnScreen(row.Top, row.Height, _scroll.y, box.height)) continue;

                Rect r = new Rect(0f, row.Top, viewW, row.TextHeight);
                Widgets.DrawHighlightIfMouseover(r);
                float gutter = Gutter(row.Dev);
                if (gutter > 0f)
                {
                    float s = KmhDeveloperMark.IconSize;
                    // Centred on the first line's letters, which sit a pixel above the line box's middle; whole pixels keep it sharp.
                    GUI.DrawTexture(new Rect(2f, row.Top + Mathf.Max(0f, Mathf.Round((Text.LineHeight - s) / 2f) - 1f), s, s), KmhDeveloperMark.Icon);
                }
                Widgets.Label(new Rect(gutter, row.Top, viewW - gutter, row.TextHeight), row.Line);
                if (row.Tip != null) TooltipHandler.TipRegion(r, row.Tip);
                if (Widgets.ButtonInvisible(r)) ShowMsgMenu(msgs[i]);
                if (row.MediaHeight > 0f)
                    DrawImageBlock(new Rect(0f, r.yMax + 2f, viewW, row.MediaHeight), msgs[i], row.Watch, row.Prepared);
            }
            Widgets.EndScrollView();

            _pinnedBottom = _scroll.y >= maxScroll - 4f;
            if (_pinnedBottom) _unreadBelow = 0;

            // Re-derived from where the player ended up, so their scrolling moves the anchor and a height change does not.
            RememberAnchor(msgs);

            if (!_pinnedBottom && _unreadBelow > 0) DrawNewMessagePill(box, maxScroll);
        }

        internal static bool OnScreen(float rowTop, float rowHeight, float scrollY, float viewHeight)
            => rowTop + rowHeight >= scrollY - RowMargin && rowTop <= scrollY + viewHeight + RowMargin;

        private const float RowMargin = 400f;

        private void RememberAnchor(List<ChatMessage> msgs)
        {
            for (int i = 0; i < msgs.Count; i++)
            {
                if (_rows[i].Top < _scroll.y - 0.5f) continue;
                _anchorId = msgs[i].Id;
                _anchorOffset = _rows[i].Top - _scroll.y;
                return;
            }
            _anchorId = 0;
            _anchorOffset = 0f;
        }

        private static int IndexOfId(List<ChatMessage> msgs, long id)
        {
            for (int i = 0; i < msgs.Count; i++) if (msgs[i].Id == id) return i;
            return -1;
        }

        private void DrawNewMessagePill(Rect box, float maxScroll)
        {
            string label = (_unreadBelow == 1 ? UI.KmhText.Get("KMH_ChatP_NewOne", "1 new message") : UI.KmhText.Get("KMH_ChatP_NewMany", "{0} new messages", _unreadBelow)) + "  v";
            float w = Mathf.Min(box.width - 24f, 190f);
            Rect pill = new Rect(box.x + (box.width - w) * 0.5f, box.yMax - 30f, w, 24f);

            Widgets.DrawBoxSolid(pill, new Color(0f, 0f, 0f, 0.72f));
            Widgets.DrawBox(pill);
            TextAnchor a = Text.Anchor;
            Text.Anchor = TextAnchor.MiddleCenter;
            Widgets.Label(pill, $"<color={UI.KmhTheme.Hex(UI.KmhTheme.Accent)}>{label}</color>");
            Text.Anchor = a;

            if (Widgets.ButtonInvisible(pill))
            {
                _scroll.y = maxScroll;
                _pinnedBottom = true;
                _unreadBelow = 0;
                _anchorId = 0;
            }
        }

        // Resolved via LinkedAccountsCache so a copied Discord name cannot impersonate; colour is never the only signal.
        internal static string Line(ChatMessage m) => Line(m, out _);

        private static string Line(ChatMessage m, out bool compacted)
        {
            string t   = new DateTime(m.SentUtcTicks, DateTimeKind.Utc).ToLocalTime().ToString("HH:mm");
            // A Global name is a Colony Nexus account, not one of this server's players: no local recasing or staff badge.
            bool global = ChatChannels.IsGlobal(m.Channel);
            bool dev = KmhDeveloperMark.Shows(m);
            string who = global ? m.FromUsername : LinkedAccountsCache.Canonical(m.FromUsername);
            if (dev) who = KmhDeveloperMark.Name(who);

            string nameHex = UI.KmhTheme.Hex(dev ? KmhDeveloperMark.Gold : global ? UI.KmhTheme.GlobalName(m.FromDiscord) : m.FromDiscord ? UI.KmhTheme.NameDiscord : UI.KmhTheme.NameNormal);
            string bodyHex = UI.KmhTheme.Hex(global ? UI.KmhTheme.GlobalText(m.FromDiscord) : m.FromDiscord ? UI.KmhTheme.TextDiscord : UI.KmhTheme.TextNormal);

            // [D] relayed from a linked account, [D?] from one with no KMH link; the tag can be hidden, the marker cannot.
            string src = "";
            if (m.FromDiscord)
            {
                bool tag = KMHPatchMod.Settings?.ShowDiscordTag ?? true;
                string mark = (global ? UI.KmhTheme.DefaultDiscordMarker : UI.KmhTheme.DiscordMarker) + (tag ? (m.UnverifiedSender ? " [D?]" : " [D]") : "");
                src = $"<color={UI.KmhTheme.Hex(global ? UI.KmhTheme.GlobalDiscordSrc : UI.KmhTheme.DiscordSrc)}>{mark}</color> ";
            }

            // A server relayed this for someone without an account, so the name is theirs to choose: it says so.
            if (global && !m.FromDiscord && !m.SenderVerified)
                src = "<color=#A9AFB9>[" + UI.KmhText.Get("KMH_ChatP_Relayed", "relayed") + "]</color> ";

            // Unverified senders are excluded outright: a badge must never appear next to a name nobody proved.
            string badge = dev ? KmhDeveloperMark.Label() : m.UnverifiedSender || global ? "" : Identity.KmhStaff.Tag(who);

            // A Discord line relayed by a server names that server, so the relay is never taken for Colony Nexus's own.
            string place = m.FromDiscord ? m.RelayedBy ?? "" : m.Origin ?? "";
            string from = global && place.Length > 0 && place != "global" && place != "discord"
                ? $" <color=#7F8794>· {UI.KmhDisplayText.Inert(place, 24)}</color>" : "";

            string shown = DisplayBodyFor(m, out compacted);

            string atMe = ChatMentions.MentionsMe(m.Body, ChatMentions.SelfIn(m.Channel))
                ? $"<color={UI.KmhTheme.Hex(UI.KmhTheme.Accent)}><b>@</b></color> " : "";

            return $"<color=#A9AFB9>{t}</color>  {atMe}{src}{badge}<color={nameHex}><b>{who}</b></color>{from}: "
                 + $"<color={bodyHex}>{shown}</color>";
        }

        private static string DisplayBodyFor(ChatMessage m, out bool compacted)
        {
            if (ChatChannels.IsGlobal(m.Channel) && !string.IsNullOrEmpty(m.ImageUrl))
            {
                string shown = ChatMediaLabel.GlobalAttachments(m.Body, out compacted);
                // A lookup key is never a link, including when the message has just a share page.
                if (compacted || ChatImageCache.IsGlobalKey(m.ImageUrl)) return shown;
            }
            string body = ChatMediaLabel.DisplayBody(m.Body, m.ImageUrl, out compacted);
            return compacted ? $"<color=#A9AFB9>[</color>{body}<color=#A9AFB9>]</color>" : body;
        }

        // 1.7 draws bold wider than CalcHeight measures it, so a wrapped row lost its last line; there the name goes without.
        internal static string Drawn(string line, bool coreClr)
            => coreClr && line != null ? line.Replace("<b>", "").Replace("</b>", "") : line;

        private static string WatchFor(ChatMessage m)
        {
            if (m.IsVideo && ChatChannels.IsGlobal(m.Channel)) return "";
            string watch = ChatVideoLink.FirstWatchUrl(m.Body);
            return ChatImageCache.IsWebMedia(watch) && Uri.TryCreate(watch, UriKind.Absolute, out Uri uri)
                && uri.IsDefaultPort && uri.IsWellFormedOriginalString() ? watch : "";
        }

        private static bool GlobalWatch(ChatMessage m, string watch)
            => !m.IsVideo && ChatChannels.IsGlobal(m.Channel) && !string.IsNullOrEmpty(watch);

        // Measured from the CACHE, in the same pass as the row heights - this feeds the scroll viewRect.
        private static float ImageBlockHeight(ChatMessage m, float viewW, string watch, string prepared)
        {
            if (prepared.Length > 0) return PreparedBlockHeight(prepared, viewW);
            if (watch.Length == 0 && string.IsNullOrEmpty(m.ImageUrl)) return 0f;

            bool globalWatch = GlobalWatch(m, watch);
            if (watch.Length > 0 && (globalWatch || ChatYouTube.Available))
            {
                // Only a PLAYING stream has real dimensions to reserve; one still opening is a single line like any other.
                if (ChatVideoPlayer.IsPlaying(watch)) return PlayingHeight(viewW);
                if (ChatVideoPlayer.IsActive(watch) || string.IsNullOrEmpty(m.ImageUrl)) return PlaceholderHeight;
            }

            if (string.IsNullOrEmpty(m.ImageUrl)) return 0f;

            if (m.IsVideo) return ChatVideoPlayer.IsPlaying(m.ImageUrl) ? PlayingHeight(viewW) : PlaceholderHeight;
            // Global keeps its watch controls separate from the thumbnail in every loading state.
            float controls = globalWatch ? PlaceholderHeight : 0f;
            // Measured from the animation's STILL size - frames that differ would resize the row and shove the log around.
            if (ChatImageCache.TrySize(MediaKey(m), out int iw, out int ih))
            {
                PreviewSize(iw, ih, viewW, out _, out float h);
                return controls + h + 4f;
            }
            return controls + PlaceholderHeight;
        }

        private static float MaxImageHeight => KMHPatchSettings.PreviewHeight(KMHPatchMod.Settings);
        private const float PlaceholderHeight = 26f;

        private static float ImageWidth(float viewW) => Mathf.Max(32f, viewW - 24f);

        // One scale for both limits so the rect IS the picture and overlays land on it; never upscales.
        internal static void PictureSize(int iw, int ih, float viewW, out float w, out float h, float maxHeight = 220f)
        {
            float scale = Mathf.Min(1f, Mathf.Min(ImageWidth(viewW) / Mathf.Max(1, iw), maxHeight / Mathf.Max(1, ih)));
            w = Mathf.Max(1f, iw * scale);
            h = Mathf.Max(1f, ih * scale);
        }

        private static void PreviewSize(int iw, int ih, float viewW, out float w, out float h)
            => PictureSize(iw, ih, viewW, out w, out h, MaxImageHeight);

        // Measured in one place: the reserved height and the drawn picture feed the same viewRect across both passes.
        private static void VideoPictureSize(float viewW, out float w, out float h)
            => PreviewSize(ChatVideoPlayer.Width, ChatVideoPlayer.Height, viewW, out w, out h);

        private static float PlayingHeight(float viewW)
        {
            VideoPictureSize(viewW, out _, out float h);
            return h + ChatVideoControls.BarHeight + 8f;
        }

        // A placeholder is the normal state: fetching tells the host the player's IP, so the click is the request.
        private void DrawImageBlock(Rect rect, ChatMessage m, string watchLink, string prepared)
        {
            if (prepared.Length > 0) { DrawPreparedBlock(rect, prepared, m.MediaRef); return; }

            bool globalWatch = GlobalWatch(m, watchLink);
            if (watchLink.Length > 0 && (globalWatch || ChatYouTube.Available))
            {
                if (ChatVideoPlayer.IsActive(watchLink)) { DrawVideoBlock(rect, watchLink); return; }
                if (string.IsNullOrEmpty(m.ImageUrl)) { DrawWatch(rect, watchLink); return; }
                if (globalWatch)
                {
                    // Even a queued, refused or expired preview must leave the original page usable.
                    DrawWatch(rect, watchLink);
                    rect.yMin += PlaceholderHeight;
                    watchLink = "";
                }
            }

            string url = MediaKey(m);
            if (string.IsNullOrEmpty(url)) return;

            // Same consent rule as an image: a click starts it and nothing starts on its own.
            if (m.IsVideo)
            {
                // Global video conversion is offered by a connected game server. At the menu or
                // on a browser-only server, opening the external file is always an explicit choice.
                if (ChatChannels.IsGlobal(m.Channel))
                {
                    DrawGlobalBrowserVideo(rect, url);
                    return;
                }
                DrawVideoBlock(rect, url);
                return;
            }

            if (ChatImageCache.IsReady(url, out Texture2D tex) && tex != null
                && ChatImageCache.TrySize(url, out int iw, out int ih))
            {
                PreviewSize(iw, ih, rect.width, out float w, out float h);
                Rect img = new Rect(12f, rect.y + 2f, w, h);
                GUI.DrawTexture(img, tex, ScaleMode.ScaleToFit);
                if (watchLink.Length > 0) { DrawWatch(img, watchLink, overlay: true); return; }

                bool animated = ChatImageCache.IsAnimated(url);
                if (Mouse.IsOver(img))
                    TooltipHandler.TipRegion(img, UI.KmhText.Get("KMH_ChatP_KindFrom", "{0} from {1}",
                        ChatMediaLabel.KindOf(url, animated), ChatImageCache.HostOf(url)) + $"  ({iw}×{ih})\n"
                        + UI.KmhText.Get("KMH_Image_Expand", "Click to enlarge"));
                if (Widgets.ButtonInvisible(img)) Dialog_KMHImage.Open(url);

                if (animated)
                {
                    Rect tag = new Rect(img.x + 2f, img.y + 2f, 34f, 16f);
                    Widgets.DrawBoxSolid(tag, new Color(0f, 0f, 0f, 0.55f));
                    Text.Font = GameFont.Tiny;
                    DialogLayout.LabelTrunc(tag, $"<color={UI.KmhTheme.Hex(UI.KmhTheme.Info)}>{ChatMediaLabel.Badge(url)}</color>",
                                            TextAnchor.MiddleCenter);
                    Text.Font = LogFont;
                }
                return;
            }

            Rect row = new Rect(12f, rect.y, rect.width - 24f, PlaceholderHeight - 2f);
            if (ChatImageCache.IsLoading(url))
            {
                DialogLayout.LabelTrunc(row, LoadingFrom(url));
                return;
            }

            string failed = ChatImageCache.FailureFor(url);
            if (failed != null)
            {
                // An expired Discord signature answers 404 for ever: ask for a fresh url ONCE, then say so plainly.
                // A fresh link that failed too is shown as the failure below, not as another wait.
                if (!ChatImageCache.IsGlobalKey(url) && !string.IsNullOrEmpty(m.MediaRef) && ChatMediaRefreshClient.FreshUrlFor(m.MediaRef).Length == 0)
                {
                    string gone = ChatMediaRefreshClient.GoneReasonFor(m.MediaRef);
                    if (gone != null)
                    {
                        DialogLayout.LabelTrunc(row, Muted(UI.KmhText.Get("KMH_ChatP_MediaGone", "Media no longer available - {0}", gone)));
                        return;
                    }
                    ChatMediaRefreshClient.Request(m.MediaRef);   // idempotent: once per reference per session
                    DialogLayout.LabelTrunc(row, Muted(UI.KmhText.Get("KMH_ChatP_FreshLink", "Getting a fresh link for this media…")));
                    return;
                }

                // Only history saved before media references existed gets here; no retry can fix it.
                if (ChatSignedLink.IsExpired(url))
                {
                    DialogLayout.LabelTrunc(row, Muted(UI.KmhText.Get("KMH_ChatP_MediaGone", "Media no longer available - {0}",
                        UI.KmhText.Get("KMH_ChatP_LinkExpired", "the host's link for it expired"))));
                    return;
                }

                // Offered only where asking again could answer differently: a 404 says the same thing every time.
                bool canRetry = ChatImageCache.CanRetry(url);
                DialogLayout.LabelTrunc(row,
                    $"<color={UI.KmhTheme.Hex(UI.KmhTheme.Warning)}>" + UI.KmhText.Get("KMH_ChatP_ImageFailed", "Image failed: {0}", failed) + "</color>"
                    + (canRetry ? "  " + Muted(UI.KmhText.Get("KMH_ChatP_ClickRetry", "(click to retry)")) : ""));
                if (canRetry && Widgets.ButtonInvisible(row)) ChatImageCache.Retry(url);
                return;
            }

            // The player's standing answer: 'automatically' removes the click, not the queue or the cap.
            if (KMHPatchMod.Settings?.AutoLoadChatImages == true)
            {
                ChatImageCache.Request(url);
                DialogLayout.LabelTrunc(row, LoadingFrom(url));
                return;
            }

            if (watchLink.Length > 0)
            {
                if (ChatYouTube.Available) { DrawWatch(rect, watchLink); return; }
                string site = ChatVideoLink.SiteOf(watchLink);
                DialogLayout.LabelTrunc(row,
                    $"<color={UI.KmhTheme.Hex(UI.KmhTheme.Info)}>[" + UI.KmhText.Get("KMH_ChatP_SiteVideo", "{0} video", site) + "]</color>  "
                    + Muted(UI.KmhText.Get("KMH_ChatP_LoadPreview", "click to load the preview from {0}", ChatImageCache.HostOf(url))));
                TooltipHandler.TipRegion(row, UI.KmhText.Get("KMH_ChatP_PageVideoTip",
                    "{0} serves no playable video file - its own player is the page, so there is nothing here for RimWorld to stream. The thumbnail is what can be shown.\n\nLoad it, then use Watch to open the video in your browser. A link to a video FILE does play in the game.",
                    site));
                if (Widgets.ButtonInvisible(row)) ChatImageCache.Request(url);
                return;
            }

            DialogLayout.LabelTrunc(row,
                $"<color={UI.KmhTheme.Hex(UI.KmhTheme.Info)}>[{ChatMediaLabel.Kind(m.ImageUrl)}]</color>  "
                + Muted(UI.KmhText.Get("KMH_ChatP_ClickLoad", "click to load from {0}", ChatImageCache.HostOf(url))));
            if (ChatImageCache.IsGlobalKey(url))
                TooltipHandler.TipRegion(row, UI.KmhText.Get("KMH_ChatP_GlobalImageTip",
                    "Global Chat retrieves this image for you. Your game contacts Colony Nexus Global directly. You can change automatic image loading in Mod Options."));
            else if (ChatImageCache.IsResolvedId(url))
                TooltipHandler.TipRegion(row, UI.KmhText.Get("KMH_ChatP_ServerImageTip",
                    "The game server provides this image. If it cannot prepare the image, the next request may contact the original host directly."));
            else TooltipHandler.TipRegion(row, UI.KmhText.Get("KMH_ChatP_ImagePrivacyTip",
                "Loading this image contacts {0} directly, which tells that host your IP address.\n\nYou can change automatic image loading in Mod Options.",
                ChatImageCache.HostOf(url)));
            if (Widgets.ButtonInvisible(row)) ChatImageCache.Request(url);
        }

        private static string Muted(string s) => "<color=#A9AFB9>" + s + "</color>";

        private static string LoadingFrom(string url)
            => Muted(UI.KmhText.Get("KMH_ChatP_LoadingImage", "Loading image from {0}…", ChatImageCache.HostOf(url)));

        // Watch pages include Twitch and Vimeo. Only offer local playback for supported YouTube links.
        internal static bool CanPlayHere(string watchUrl)
            => (ChatVideoPrepare.PlaysYouTube || (ChatYouTube.Available && ChatVideoServer.Available))
            && ChatImageCache.IsWebMedia(watchUrl) && ChatYouTube.VideoIdOf(watchUrl).Length > 0;

        private static void DrawWatch(Rect rect, string watchUrl, bool overlay = false)
        {
            var row = overlay ? new Rect(rect.x, rect.yMax - PlaceholderHeight, rect.width, PlaceholderHeight)
                              : new Rect(12f, rect.y, Mathf.Max(120f, rect.width - 24f), PlaceholderHeight - 2f);
            if (overlay) Widgets.DrawBoxSolid(row, new Color(0f, 0f, 0f, 0.65f));
            if (ChatYouTube.CanStop(watchUrl))
            {
                string status = ChatYouTube.StatusFor(watchUrl, out float progress);
                if (DrawTransfer(row, status, true, progress)) ChatYouTube.Stop(watchUrl);
                return;
            }

            string site = ChatVideoLink.SiteOf(watchUrl);
            bool canPlay = (!overlay || row.width > 190f) && CanPlayHere(watchUrl);
            float x = row.x + (overlay ? 4f : 0f);
            float y = row.y + (overlay ? 2f : 0f);
            float h = overlay ? 22f : row.height;
            if (canPlay) x = PlayHereButton(new Rect(x, y, 74f, h), watchUrl, site);
            var open = new Rect(x, y, Mathf.Clamp(row.xMax - x - 4f, 40f, 70f), h);
            if (Widgets.ButtonText(open, UI.KmhText.Get("KMH_VideoRow_Watch", "Watch"))) OpenExternally(watchUrl);
            if (overlay && Mouse.IsOver(open))
                TooltipHandler.TipRegion(open, watchUrl + "\n\n" + UI.KmhText.Get("KMH_ChatP_WatchBarTip",
                    "{0} serves no playable video file - its player is the page itself - so this opens in your browser. A link to a video FILE plays here in the game instead.",
                    site));
            else TooltipHandler.TipRegion(open, watchUrl);

            x = open.xMax + 6f;
            if (row.xMax - x > 40f)
            {
                string note = ChatYouTube.StatusFor(watchUrl) ?? ChatVideoPlayer.FailureFor(watchUrl) ?? WatchNote(site, watchUrl, canPlay);
                var noteRect = new Rect(x, row.y, row.xMax - x, row.height);
                DialogLayout.LabelTrunc(noteRect, Muted(note), TextAnchor.MiddleLeft);
            }
        }

        private static float PlayHereButton(Rect play, string watchUrl, string site)
        {
            if (Widgets.ButtonText(play, UI.KmhText.Get("KMH_VideoRow_PlayHere", "Play here")))
            {
                if (ChatVideoPrepare.PlaysYouTube) ChatVideoPrepare.RequestPlay(watchUrl, "");
                else ChatYouTube.RequestPlay(watchUrl);
            }
            TooltipHandler.TipRegion(play, PlayHereTip(site));
            return play.xMax + 4f;
        }

        private static string WatchNote(string site, string watchUrl, bool canPlay)
        {
            string title = ChatYouTube.TitleFor(watchUrl);
            if (title.Length > 0) return title;
            return canPlay ? UI.KmhText.Get("KMH_ChatP_PlayOrBrowser", "{0} - play here or open in your browser", site)
                           : UI.KmhText.Get("KMH_ChatP_OpensBrowser", "{0} - opens in your browser", site);
        }

        private static string PlayHereTip(string site)
            => UI.KmhText.Get("KMH_ChatP_PlayHereTip",
                "The Colony Nexus server fetches the video from {0} for you. Playback starts when the whole file has downloaded. Stored copies play again without downloading.\n\nUse Cancel to stop a download. You can lower the video quality or clear the cache in Mod Options.",
                site);

        internal static string MediaKey(ChatMessage m)
        {
            if (m == null) return "";
            // Only GlobalChatBridge sets the ignored property. A game-server row can never select a
            // private Global resource, even by supplying its key as a media id or a refreshed URL.
            if (ChatImageCache.IsGlobalKey(m.ImageUrl))
                return !m.IsVideo && ChatChannels.IsGlobal(m.Channel) && m.GlobalImageKey == m.ImageUrl ? m.ImageUrl : "";
            string key = MediaKeyFor(m.IsVideo, m.ImageUrl, m.MediaId, ChatMediaRefreshClient.FreshUrlFor(m.MediaRef),
                                     ChatMediaClient.Available, ChatMediaClient.FailureFor(m.MediaId) != null);
            return ChatImageCache.IsGlobalKey(key) ? "" : key;
        }

        // Pinned by a test: a refreshed link wins, then the resolver id while viable, then the url.
        internal static string MediaKeyFor(bool isVideo, string imageUrl, string mediaId, string freshUrl,
                                           bool resolverAvailable, bool resolvedFailed)
        {
            if (!isVideo && !string.IsNullOrEmpty(freshUrl)) return freshUrl;
            if (isVideo) return imageUrl ?? "";
            if (string.IsNullOrEmpty(mediaId) || !resolverAvailable) return imageUrl ?? "";
            if (resolvedFailed && !string.IsNullOrEmpty(imageUrl)) return imageUrl;
            return mediaId;
        }

        internal static float PreparedBlockHeight(string prepared, float viewW)
        {
            if (ChatVideoPlayer.IsPlaying(prepared)) return PlayingHeight(viewW);
            Texture2D still = ChatVideoPrepare.PictureFor(prepared);
            float rows = ChatVideoPrepare.Busy(prepared) ? 2f * PlaceholderHeight : PlaceholderHeight;
            if (still == null) return rows;
            PreviewSize(still.width, still.height, viewW, out _, out float sh);
            return sh + 4f + rows;
        }

        private static readonly ChatMessage WordsOnly = new ChatMessage();

        // A conversation drawn outside a chat panel, such as a cross-server direct message, offers the video in its words
        // as a chat row does.
        internal static string PreparedLinkForWords(string watch, string file) => PreparedLinkFor(WordsOnly, watch, file);

        // An empty Global Chat box takes back the words of a message Global did not take.
        internal static string WithFailedDraft(string input)
        {
            string back = Features.Global.GlobalChatClient.TakeFailedDraft();
            return back.Length > 0 ? back : input;
        }

        internal static string PreparedLinkFor(ChatMessage m, string watch, string file)
            => ActiveLink(VideoFor(m, watch, file));

        private static string ActiveLink((string Link, bool NeedsClick) video)
            => !video.NeedsClick || ChatVideoPrepare.Started(video.Link) || ChatVideoPlayer.IsActive(video.Link)
                ? video.Link : "";

        // Keep watch previews and their buttons in place until the player requests conversion.
        private static (string Link, bool NeedsClick) VideoFor(ChatMessage m, string watch, string file)
        {
            if (m == null || !ChatVideoPrepare.Available) return ("", false);
            if (m.IsVideo && !string.IsNullOrEmpty(m.ImageUrl)) return (ChatVideoPrepare.Handles(m.ImageUrl) ? m.ImageUrl : "", false);
            if (!string.IsNullOrEmpty(watch))
            {
                // Handles also accepts direct files. A watch page needs the actual YouTube capability.
                if (ChatVideoPrepare.PlaysYouTube && ChatImageCache.IsWebMedia(watch) && ChatYouTube.VideoIdOf(watch).Length > 0)
                    return (watch, GlobalWatch(m, watch) || !string.IsNullOrEmpty(m.ImageUrl));
                if (watch == file) return ("", false);
            }
            return (string.IsNullOrEmpty(m.ImageUrl) && ChatVideoPrepare.Handles(file) ? file : "", false);
        }

        private static void DrawPlayingVideo(Rect rect, string key, bool converted)
        {
            VideoPictureSize(rect.width, out float vw, out float vh);
            Rect pic = new Rect(12f, rect.y + 2f, vw, vh);

            Texture frame = ChatVideoPlayer.Frame;
            if (frame != null) GUI.DrawTexture(pic, frame, ScaleMode.ScaleToFit);

            // Buffering and paused both look like a still picture, so the one that is the network's fault says so.
            string status = ChatVideoControls.StatusWord();
            if (status != null)
            {
                TextAnchor a = Text.Anchor; Text.Anchor = TextAnchor.MiddleCenter;
                Widgets.Label(new Rect(pic.x, pic.center.y - 12f, pic.width, 24f), $"<color=white>{status}</color>");
                Text.Anchor = a;
            }

            if (Mouse.IsOver(pic))
            {
                string from = converted
                    ? UI.KmhText.Get("KMH_VideoRow_PlayingConverted", "Converted for your game by this server and playing from a copy on this computer.")
                    : ChatYouTube.VideoIdOf(key).Length > 0
                        ? UI.KmhText.Get("KMH_ChatP_PlayingLocal", "Sent by this server and playing from a local copy.")
                        : UI.KmhText.Get("KMH_VideoRow_Streaming", "Streaming from {0}.", ChatImageCache.HostOf(key));
                TooltipHandler.TipRegion(pic, from + "\n" + ChatVideoPlayer.ResolutionFor(key) + "\n\n"
                    + UI.KmhText.Get("KMH_VideoRow_Fullscreen", "Click to watch fullscreen."));
            }
            if (Widgets.ButtonInvisible(pic)) Dialog_KMHVideo.Open();

            float barW = Mathf.Clamp(Mathf.Max(vw, 440f), 120f, Mathf.Max(120f, rect.width - 24f));
            if (ChatVideoControls.Draw(new Rect(12f, rect.y + vh + 6f, barW, ChatVideoControls.BarHeight),
                                       inFullscreen: false))
                Dialog_KMHVideo.Open();
        }

        // The status is informational. Only the labelled button discards an in-progress download.
        private static bool DrawTransfer(Rect row, string status, bool canCancel, float progress)
        {
            bool cancel = false;
            if (canCancel)
            {
                float width = Mathf.Min(96f, Mathf.Max(0f, row.width));
                var button = new Rect(row.xMax - width, row.y, width, row.height);
                cancel = Widgets.ButtonText(button, UI.KmhText.Get("KMH_Common_Cancel", "Cancel"));
                row.width = Mathf.Max(0f, row.width - width - 6f);
            }
            if (row.width >= 24f)
            {
                DialogLayout.LabelTrunc(row, Muted(status), TextAnchor.MiddleLeft);
                TooltipHandler.TipRegion(row, status);
                if (progress >= 0f)
                {
                    var track = new Rect(row.x, row.yMax - 1f, row.width, 2f);
                    Widgets.DrawBoxSolid(track, new Color(0f, 0f, 0f, 0.55f));
                    track.width *= Mathf.Clamp01(progress);
                    Widgets.DrawBoxSolid(track, UI.KmhTheme.Info);
                }
            }
            return cancel;
        }

        internal static void DrawPreparedBlock(Rect rect, string link, string mediaRef)
        {
            if (ChatVideoPlayer.IsPlaying(link))
            {
                DrawPlayingVideo(rect, link, converted: true);
                return;
            }

            float y = rect.y;
            bool busy = ChatVideoPrepare.Busy(link);
            Texture2D still = ChatVideoPrepare.PictureFor(link);
            if (still != null)
            {
                PreviewSize(still.width, still.height, rect.width, out float w, out float h);
                Rect pic = new Rect(12f, y + 2f, w, h);
                GUI.DrawTexture(pic, still, ScaleMode.ScaleToFit);
                double seconds = ChatVideoPrepare.SecondsFor(link);
                TextAnchor a = Text.Anchor;
                Text.Anchor = TextAnchor.MiddleCenter;
                if (!busy)
                    Widgets.Label(new Rect(pic.x, pic.center.y - 14f, pic.width, 28f),
                                  ChatVideoPlayer.IsPreparing(link) ? $"<color=white>{UI.KmhText.Get("KMH_VideoRow_Opening", "Opening…")}</color>" : "<color=white><b>▶</b></color>");
                if (seconds > 0)
                {
                    Text.Anchor = TextAnchor.LowerRight;
                    var dur = new Rect(pic.xMax - 64f, pic.yMax - 22f, 60f, 20f);
                    Widgets.DrawBoxSolid(dur, new Color(0f, 0f, 0f, 0.6f));
                    Widgets.Label(dur, $"<color=white>{ChatVideoPlayer.FormatTime(seconds)}</color>");
                }
                Text.Anchor = a;
                if (!busy && Widgets.ButtonInvisible(pic)) ChatVideoPrepare.RequestPlay(link, mediaRef);
                y += h + 4f;
            }

            Rect row = new Rect(12f, y, rect.width - 24f, PlaceholderHeight - 2f);
            string title = ChatVideoPrepare.TitleFor(link);
            string name = title.Length > 0 ? title : ChatYouTube.VideoIdOf(link).Length > 0 ? UI.KmhText.Get("KMH_VideoRow_YouTubeVideo", "YouTube video") : ChatImageCache.HostOf(link);

            if (ChatVideoPlayer.IsPreparing(link))
            {
                DialogLayout.LabelTrunc(row, $"<color=#A9AFB9>{UI.KmhText.Get("KMH_VideoRow_OpeningName", "Opening {0}…", UI.KmhDisplayText.Inert(name, 80))}</color>");
                return;
            }

            string status = ChatVideoPrepare.StatusFor(link);
            if (busy)
            {
                DialogLayout.LabelTrunc(row,
                    $"<color={UI.KmhTheme.Hex(UI.KmhTheme.Info)}>[{VideoTag}]</color>  {Muted(UI.KmhDisplayText.InertLine(name, 120))}");
                TooltipHandler.TipRegion(row, UI.KmhDisplayText.InertLine(name, 120));
                row.y += PlaceholderHeight;
                if (DrawTransfer(row, status, ChatVideoPrepare.CanStop(link), ChatVideoPrepare.ProgressFor(link)))
                    ChatVideoPrepare.Stop(link);
                return;
            }
            string played = ChatVideoPlayer.FailureFor(link);
            bool failed = ChatVideoPrepare.Failed(link) || played != null;
            if (failed)
            {
                // Retry first; the browser is the last resort, and only for a link a browser can open.
                float right = row.xMax;
                bool browser = ChatImageCache.IsWebMedia(link);
                if (browser)
                {
                    var open = new Rect(right - 70f, row.y, 70f, row.height);
                    if (Widgets.ButtonText(open, UI.KmhText.Get("KMH_VideoRow_Browser", "Browser"))) OpenExternally(link);
                    TooltipHandler.TipRegion(open, UI.KmhText.Get("KMH_VideoRow_BrowserTip", "Opens it in your web browser, which leaves the game and tells that site your IP address."));
                    right = open.x - 4f;
                }
                var retry = new Rect(right - 60f, row.y, 60f, row.height);
                if (Widgets.ButtonText(retry, UI.KmhText.Get("KMH_VideoRow_Retry", "Retry"))) ChatVideoPrepare.Retry(link, mediaRef);
                string why = ChatVideoPrepare.Failed(link) ? status : UI.KmhText.Get("KMH_VideoPrep_CantPlay", "Can't play here: {0}", played);
                DialogLayout.LabelTrunc(new Rect(row.x, row.y, Mathf.Max(40f, retry.x - row.x - 6f), row.height),
                    $"<color={UI.KmhTheme.Hex(UI.KmhTheme.Warning)}>{why}</color>");
                return;
            }

            string line = status ?? UI.KmhText.Get("KMH_VideoPrep_ClickToPlay", "Click to play");
            DialogLayout.LabelTrunc(row,
                $"<color={UI.KmhTheme.Hex(UI.KmhTheme.Info)}>[{VideoTag}]</color>  <color=#A9AFB9>{line} · {UI.KmhDisplayText.InertLine(name, 80)}</color>");
            TooltipHandler.TipRegion(row, UI.KmhText.Get("KMH_VideoRow_ConvertedTip",
                "Plays inside the game. This server fetches the video, converts it into a format your game plays and "
                + "sends it on, so the site it came from never sees your IP address and you need no codecs or other programs.\n\n"
                + "Playback starts after the full download. Use Cancel to stop it. You can change video quality and cache size in Mod Options."));
            if (Widgets.ButtonInvisible(row)) ChatVideoPrepare.RequestPlay(link, mediaRef);
        }

        private static void DrawGlobalBrowserVideo(Rect rect, string url)
        {
            if (!ChatImageCache.IsWebMedia(url)) return;
            var button = new Rect(12f, rect.y, 92f, PlaceholderHeight - 2f);
            if (Widgets.ButtonText(button, UI.KmhText.Get("KMH_VideoRow_Browser", "Browser"))) OpenExternally(url);
            TooltipHandler.TipRegion(button, UI.KmhText.Get("KMH_VideoRow_BrowserTip",
                "Opens it in your web browser, which leaves the game and tells that site your IP address."));
            if (rect.width > button.xMax + 54f)
                DialogLayout.LabelTrunc(new Rect(button.xMax + 6f, rect.y, rect.width - button.xMax - 18f, button.height),
                    Muted(UI.KmhText.Get("KMH_ChatP_OpensBrowser", "{0} - opens in your browser", ChatImageCache.HostOf(url))));
        }

        private void DrawVideoBlock(Rect rect, string url)
        {
            if (ChatVideoPlayer.IsPlaying(url))
            {
                DrawPlayingVideo(rect, url, converted: false);
                return;
            }

            Rect row = new Rect(12f, rect.y, rect.width - 24f, PlaceholderHeight - 2f);

            if (ChatVideoPlayer.IsPreparing(url))
            {
                DialogLayout.LabelTrunc(row, Muted(UI.KmhText.Get("KMH_ChatP_OpeningVideo", "Opening video from {0}…", ChatImageCache.HostOf(url))));
                return;
            }

            string failed = ChatVideoPlayer.FailureFor(url);
            if (failed != null)
            {
                // Unity plays only what the platform can decode.
                DialogLayout.LabelTrunc(row,
                    $"<color={UI.KmhTheme.Hex(UI.KmhTheme.Warning)}>" + UI.KmhText.Get("KMH_ChatP_VideoCantPlay", "Video can't play here: {0}", failed) + "</color>  "
                    + Muted(UI.KmhText.Get("KMH_ChatP_ClickBrowser", "(click to open in your browser)")));
                TooltipHandler.TipRegion(row, UI.KmhText.Get("KMH_ChatP_DecodeTip",
                    "RimWorld can only play what your system can decode - mp4 works most reliably.\n\nOpening in a browser leaves the game and tells that host your IP address."));
                if (Widgets.ButtonInvisible(row)) OpenExternally(url);
                return;
            }

            DialogLayout.LabelTrunc(row,
                $"<color={UI.KmhTheme.Hex(UI.KmhTheme.Info)}>[{VideoTag}]</color>  "
                + Muted(UI.KmhText.Get("KMH_ChatP_ClickPlay", "click to play from {0}", ChatImageCache.HostOf(url))));
            TooltipHandler.TipRegion(row, UI.KmhText.Get("KMH_ChatP_DirectVideoTip",
                "Plays inside the game - nothing is downloaded and nothing is written to disk.\n\nStarting it does contact {0} directly, which tells that host your IP address.\n\nPlays with sound at your saved volume, scaled by RimWorld's master volume. Click the picture for fullscreen. Only one video plays at a time.",
                ChatImageCache.HostOf(url)));
            if (Widgets.ButtonInvisible(row)) ChatVideoPlayer.Play(url);
        }

        private static string VideoTag => UI.KmhText.Get("KMH_ChatP_VideoTag", "video");

        internal static Action<string> OpenForTest;

        // The shell hands any other scheme to whatever program claims it.
        internal static void OpenExternally(string url)
        {
            if (!ChatImageCache.IsWebMedia(url)) { Diagnostics.KmhLog.Warn("Chat video: refused to open a link that is not https."); return; }
            if (OpenForTest != null) OpenForTest(url);
            else Launch(url);
        }

        private static void Launch(string url)
        {
            try { Application.OpenURL(url); }
            catch (Exception ex) { Diagnostics.KmhLog.Warn($"Chat video: could not open link ({ex.GetType().Name})"); }
        }

        private static string TipFor(ChatMessage m, bool compacted)
        {
            // A compacted body hides the url, so the hover has to carry it or nobody can see where the media came from.
            if (!compacted) return m.FromDiscord ? DiscordTip(m) : null;
            string where = UI.KmhText.Get("KMH_ChatP_MediaFrom", "Media from {0}", ChatImageCache.HostOf(m.ImageUrl)) + "\n\n" + m.Body;
            return m.FromDiscord ? where + "\n\n" + DiscordTip(m) : where;
        }

        internal const string OfficialDiscord = "Discord";

        internal static string DiscordTip(ChatMessage m)
        {
            bool global = ChatChannels.IsGlobal(m.Channel);
            if (m.UnverifiedSender)
            {
                // The official channel is Colony Nexus Global's own relay: it checks links, so an unverified line there really has none.
                if (global && m.RelayedBy == OfficialDiscord)
                    return UI.KmhText.Get("KMH_DiscordTip_Official",
                        "From the official Colony Nexus Discord - unverified sender.\n\nThis member has not linked a Colony Nexus account, "
                      + "so the name is only what Discord shows; a name that matches a player or staff is replaced. Do not treat it as "
                      + "proof of who they are.");
                // A server's relay: Colony Nexus does not check who wrote the line, linked or not.
                return global
                    ? UI.KmhText.Get("KMH_DiscordTip_ServerRelay",
                        "Relayed from Discord by a server - unverified sender.\n\nColony Nexus does not check who wrote a line a server relays "
                      + "from Discord, even when they linked their account, so the name is only what Discord showed; one that looks like "
                      + "staff or the studio is replaced. Do not treat it as proof of who they are.")
                    : UI.KmhText.Get("KMH_DiscordTip_ServerUnlinked",
                        "Relayed from Discord - unverified sender.\n\nThis person has not linked their Discord to a player on this server, so "
                      + "the name is only their chosen Discord display name. Do not treat it as proof of who they are.");
            }
            // On a server channel the link is the server's own record; only Global's is checked by Colony Nexus.
            return global
                ? UI.KmhText.Get("KMH_DiscordTip_Linked",
                    "From Discord.\n\nThe sender has a verified Colony Nexus account link, so the name shown is their real Colony Nexus identity.")
                : UI.KmhText.Get("KMH_DiscordTip_ServerLinked",
                    "Relayed from Discord by this server.\n\nThe sender linked their Discord to a player on this server, so the "
                  + "name shown is that player's name here. The link is this server's record, not one Colony Nexus checked.");
        }

        // Drawn OVER the log so row heights never move as it appears.
        private void DrawMentionSuggestions(Rect strip, bool completeFirst)
        {
            string partial = ChatMentions.PartialAt(_input);
            if (partial == null || !InputFocused) return;

            List<string> names = ChatRosterCache.Match(partial, 5);
            if (names.Count == 0) return;

            if (completeFirst)
            {
                Event.current.Use();
                _input = ChatMentions.Complete(_input, names[0]);
                _refocus = true;
                return;
            }

            Widgets.DrawBoxSolid(strip, new Color(0f, 0f, 0f, 0.85f));
            float x = strip.x + 2f;
            Text.Font = GameFont.Tiny;
            foreach (string name in names)
            {
                // The name is the server's word, so it is shown inert; completion still inserts it as typed.
                string plain = KmhDisplayText.Inert(name, 40);
                float w = Mathf.Min(120f, Text.CalcSize(plain).x + 16f);
                if (x + w > strip.xMax) break;
                var btn = new Rect(x, strip.y + 2f, w, strip.height - 4f);
                string shown = ChatRosterCache.IsOnline(name) ? $"● {plain}" : $"○ {plain}";
                if (Widgets.ButtonText(btn, shown)) { _input = ChatMentions.Complete(_input, name); _refocus = true; }
                x += w + 3f;
            }
            Text.Font = LogFont;
            TooltipHandler.TipRegion(strip, UI.KmhText.Get("KMH_ChatP_TabCompletes", "Tab completes the first name."));
        }

        // Tab would otherwise move IMGUI's focus off the field, which is the one thing that must not happen mid-word.
        private bool TabPressed()
        {
            Event e = Event.current;
            if (e == null || e.type != EventType.KeyDown || e.keyCode != KeyCode.Tab) return false;
            return GUI.GetNameOfFocusedControl() == _controlName;
        }

        private bool EnterPressed()
        {
            Event e = Event.current;
            if (e == null || e.type != EventType.KeyDown) return false;
            if (e.keyCode != KeyCode.Return && e.keyCode != KeyCode.KeypadEnter) return false;
            // Shift+Enter is not ours - leave it for anything that wants a newline, and never send on it.
            if (e.shift) return false;
            return GUI.GetNameOfFocusedControl() == _controlName;
        }

        // Fronted so RimWorld offers it the keystroke first; harmless when it is already on top.
        private static void RaiseHost()
        {
            try
            {
                Window host = Find.WindowStack?.currentlyDrawnWindow;
                if (host == null) return;
                Find.WindowStack.Notify_ClickedInsideWindow(host);
                Find.WindowStack.Notify_ManuallySetFocus(host);
            }
            catch { }
        }

        private void Send()
        {
            if (string.IsNullOrWhiteSpace(_input)) return;
            if (!ChatHandler.TrySend(_channel, _input)) return;   // rejected (rate limit, offline): keep the draft
            _input = "";
            _pinnedBottom = true;
            _refocus = true;   // applied after the field is laid out, so a run of messages needs no re-clicking
        }

        private void ShowMsgMenu(ChatMessage m)
        {
            if (m == null) return;
            // Global Chat acts on the sender's Global account; a same-named player here is someone else.
            KmhPlayerMenu.Target who = KmhPlayerMenu.TargetFor(m, _channel);
            List<FloatMenuOption> opts = KmhPlayerMenu.Options(who);
            if (ChatChannels.IsGlobal(m.Channel) && !string.IsNullOrEmpty(m.ImageUrl) && !string.IsNullOrWhiteSpace(m.Body))
                opts.Add(new FloatMenuOption(UI.KmhText.Get("KMH_ChatP_CopyMessage", "Copy message"),
                    () => KMHPatch.Dialogs.Dialog_KMHAccount.CopyToClipboard(m.Body, UI.KmhText.Get("KMH_Browser_Copied", "Copied to clipboard."))));
            // Visibility only (the server re-checks removals); Global Chat lines belong to Global, not this server's staff.
            if (!ChatChannels.IsGlobal(_channel) && (EnforcementCache.IsAdmin || Identity.KmhStaff.CanModerate(KmhSession.Me)))
                opts.Add(new FloatMenuOption(UI.KmhText.Get("KMH_ChatP_RemoveStaff", "Remove message (staff)"), () => ChatHandler.TryRemove(_channel, m.Id)));
            if (opts.Count > 0) Find.WindowStack.Add(new FloatMenu(opts, KmhPlayerMenu.Title(who)));
        }
    }
}
