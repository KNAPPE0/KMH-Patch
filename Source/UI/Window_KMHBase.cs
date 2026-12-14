using System;
using KMHPatch.Diagnostics;
using KMHPatch.UI;
using UnityEngine;
using Verse;

namespace KMHPatch
{
    // A draw that throws logs once and shows a fallback, rather than taking the window down with it.
    public abstract class Window_KMHBase : Window
    {
        private bool _loggedThisOpen;
        private bool _claimedAccept;
        private readonly int _openedInSession = SubProtocol.KmhDispatcher.SessionGeneration;

        // A window holding another session's data or approval must not act against the next connection.
        protected virtual bool ClosesOnSessionEnd => true;

        protected abstract void DrawContents(Rect inRect);

        // Below 1 the window's background is drawn see-through (Patch_WindowDrawing_KmhGlass); contents stay solid.
        internal virtual float BackgroundOpacity => 1f;

        // What this screen means on Discord. None for screens that are nobody else's business.
        protected virtual Features.Discord.KmhActivity PresenceActivity
            => Features.Discord.KmhActivity.None;

        private Action   _autoRefresh;
        private float    _refreshTimer;
        // Marked on RECEIPT, never on send, or a screen reads "live" while no snapshot has ever arrived.
        private DateTime _lastRefreshUtc = DateTime.MinValue;
        private DateTime _firstRequestUtc = DateTime.MinValue;

        private const int NoResponseSeconds = 15;

        protected void EnableAutoRefresh(Action requestSnapshot)
        {
            _autoRefresh     = requestSnapshot;
            _refreshTimer    = DialogLayout.AutoRefreshSeconds;
            _firstRequestUtc = DateTime.UtcNow;
            try { requestSnapshot?.Invoke(); } catch (Exception ex) { KmhLog.Warn($"{GetType().Name} auto-refresh initial request threw: {ex.Message}"); }
        }

        // Call ONLY from a feature cache's Updated event - never after merely sending a request.
        protected void MarkRefreshed() => _lastRefreshUtc = DateTime.UtcNow;

        protected bool HasReceivedData => _lastRefreshUtc != DateTime.MinValue;

        // True once a first snapshot is overdue, so a screen can say what happened instead of loading forever.
        protected bool WaitedTooLong => !HasReceivedData && _firstRequestUtc != DateTime.MinValue
                                        && (DateTime.UtcNow - _firstRequestUtc).TotalSeconds >= NoResponseSeconds;

        // A server with the feature off drops the request unanswered, so say that instead of loading forever.
        protected string LoadingText(string feature, string loading)
            => WaitingText(feature, WaitedTooLong, loading);

        // Null while the feature is on; otherwise the reason a button for it is greyed out.
        internal static string FeatureOff(string feature)
            => string.IsNullOrEmpty(feature) || Features.KmhFeatures.IsEnabled(feature)
                ? null : KmhText.Get("KMH_UI_FeatureOff", "This is turned off on this server.");

        internal static string WaitingText(string feature, bool waitedTooLong, string loading)
        {
            string off = FeatureOff(feature);
            if (off != null) return off;
            if (waitedTooLong)
                return KmhText.Get("KMH_UI_NoAnswer", "The server has not answered yet. This window keeps asking; if nothing comes, reconnect.");
            return loading;
        }

        protected int SecondsSinceRefresh
            => HasReceivedData ? Math.Max(0, (int)(DateTime.UtcNow - _lastRefreshUtc).TotalSeconds) : 0;

        public override void WindowUpdate()
        {
            base.WindowUpdate();
            HoldCameraWhileHovered();
            ClaimAcceptKeyWhileTyping();
            HoldMinimumSize();
            if (CloseIfSessionEnded()) return;
            if (_autoRefresh == null) return;
            _refreshTimer -= Time.unscaledDeltaTime;
            if (_refreshTimer <= 0f)
            {
                _refreshTimer = DialogLayout.AutoRefreshSeconds;
                try { _autoRefresh(); } catch (Exception ex) { KmhLog.Warn($"{GetType().Name} auto-refresh threw: {ex.Message}"); }
            }
        }

        private bool CloseIfSessionEnded()
        {
            if (!ClosesOnSessionEnd || SubProtocol.KmhDispatcher.SessionGeneration == _openedInSession) return false;
            Close(false);
            return true;
        }

        // RimWorld's camera eats the scroll wheel first, so a non-absorbing window's scroll views never see one.
        private void HoldCameraWhileHovered()
        {
            if (absorbInputAroundWindow) return;
            try { preventCameraMotion = Find.WindowStack?.GetWindowAt(Verse.UI.MousePositionOnUIInverted) == this; }
            catch { }
        }

        // True while a text field in this window holds the keyboard. Windows with one override it.
        protected virtual bool TypingInThisWindow => false;

        // RimWorld gives Enter to the topmost window that closes on it, skipping any that do not - so it must stop here.
        private void ClaimAcceptKeyWhileTyping()
        {
            bool typing = TypingInThisWindow;
            if (typing == _claimedAccept) return;   // windows without a text field never reach the assignment
            _claimedAccept = typing;
            closeOnAccept  = typing;
        }

        public override void OnAcceptKeyPressed()
        {
            if (_claimedAccept) return;
            if (OnAccept()) { try { Event.current?.Use(); } catch { } return; }
            base.OnAcceptKeyPressed();
        }

        // True when Enter was handled; otherwise the window closes and what was typed is lost.
        protected virtual bool OnAccept() => false;

        // Clearing the SAVED placement is the caller's job; only it knows which settings are its own.
        protected void CentreAt(float w, float h)
        {
            float sw = Verse.UI.screenWidth, sh = Verse.UI.screenHeight;
            w = Mathf.Min(w, Mathf.Max(100f, sw - 40f));
            h = Mathf.Min(h, Mathf.Max(100f, sh - 40f));
            windowRect = new Rect((sw - w) / 2f, (sh - h) / 2f, w, h);
        }

        // RimWorld's resizer does not know a layout's minimum, so a window can be dragged down to a sliver.
        protected Vector2 minSize;

        private void HoldMinimumSize()
        {
            if (minSize.x <= 0f && minSize.y <= 0f) return;
            if (windowRect.width >= minSize.x && windowRect.height >= minSize.y) return;
            windowRect.width  = Mathf.Max(windowRect.width,  minSize.x);
            windowRect.height = Mathf.Max(windowRect.height, minSize.y);
        }

        protected static Vector2 SizeWithin(float savedW, float savedH, float minW, float minH)
            => new Vector2(Mathf.Clamp(savedW, minW, Mathf.Max(minW, Verse.UI.screenWidth  - 40f)),
                           Mathf.Clamp(savedH, minH, Mathf.Max(minH, Verse.UI.screenHeight - 40f)));

        // Negative means never placed; a window saved on a monitor since detached still comes back clickable.
        protected void PlaceAt(float savedX, float savedY)
        {
            if (savedX < 0f && savedY < 0f) return;
            windowRect.x = Mathf.Clamp(savedX, 0f, Mathf.Max(0f, Verse.UI.screenWidth  - windowRect.width));
            windowRect.y = Mathf.Clamp(savedY, 0f, Mathf.Max(0f, Verse.UI.screenHeight - windowRect.height));
        }

        public sealed override void DoWindowContents(Rect inRect)
        {
            // Snapshot text state so a broken draw can't leak anchor/font settings into the rest of the UI.
            TextAnchor anchor = Text.Anchor;
            GameFont   font   = Text.Font;
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                Features.Discord.KmhPresenceActivity.Note(PresenceActivity);
                DrawContents(inRect);
                long took = System.Diagnostics.Stopwatch.GetTimestamp() - started;
                if (took >= KmhSlowWork.SlowTicks) KmhSlowWork.Note(GetType().Name, took);
            }
            catch (Exception ex)
            {
                Text.Anchor = anchor;
                Text.Font   = font;
                if (!_loggedThisOpen)
                {
                    _loggedThisOpen = true; // once per open - don't flood the log at 60fps
                    _drawFault = ex.GetType().Name + ": " + ex.Message;
                    KmhLog.Error($"{GetType().Name}.DrawContents threw: {ex}");
                }
                DrawError(inRect);
            }
        }

        private string _drawFault = "";

        public override void PostClose()
        {
            base.PostClose();
            _loggedThisOpen = false;
        }

        private void DrawError(Rect inRect)
        {
            GameFont   font   = Text.Font;
            TextAnchor anchor = Text.Anchor;
            Color      color  = GUI.color;
            try
            {
                Text.Font   = GameFont.Small;
                Text.Anchor = TextAnchor.UpperLeft;
                string text = "<color=#f07167>" + KmhText.Get("KMH_Error_PanelFailed", "This Colony Nexus panel hit an error and couldn't finish drawing.")
                            + "</color>\n\n" + KmhText.Get("KMH_Error_PanelHelp",
                                "It's safe to close and reopen it. Details are in the Colony Nexus log (Mods → {0} settings → Open Colony Nexus log folder).",
                                Constants.DisplayName);
                float h = Text.CalcHeight(text, inRect.width);
                Widgets.Label(new Rect(inRect.x, inRect.y, inRect.width, h), text);

                Rect button = new Rect(inRect.x, inRect.y + h + 10f, Mathf.Min(260f, inRect.width), 32f);
                if (button.yMax <= inRect.yMax && !(this is Features.Reports.Dialog_KMHReport)
                    && Widgets.ButtonText(button, KmhText.Get("KMH_Error_Report", "Report this problem")))
                    Features.Reports.KmhReportClient.Open(Features.Reports.ReportKinds.Bug,
                        KmhText.Get("KMH_Error_ReportTitle", "{0} could not draw", GetType().Name),
                        _drawFault);
            }
            finally
            {
                Text.Anchor = anchor;
                Text.Font   = font;
                GUI.color   = color;
            }
        }
    }
}
