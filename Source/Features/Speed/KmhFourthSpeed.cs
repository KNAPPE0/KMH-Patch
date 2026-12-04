using System;
using HarmonyLib;
using KMHPatch.Diagnostics;
using KMHPatch.SubProtocol;
using KMHPatch.UI;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace KMHPatch.Features.Speed
{
    // RimWorld's own Ultrafast offered to every player where the server allows it; tick rate, forced slowdown, pauses and
    // RimWorld Together's synchronous lock all stay RimWorld's, because every change goes through the CurTimeSpeed setter.
    internal static class KmhFourthSpeed
    {
        internal const string Feature = "fourth_speed";

        internal enum Policy { NotKmh, Unsupported, Off, On }

        // Loaded on the first draw, which is on the main thread; a hello can touch this class from elsewhere first.
        private static Texture2D _icon;
        private static bool _iconLoaded;
        private static readonly Color OffColor = new Color(1f, 1f, 1f, 0.35f), OffHover = new Color(1f, 1f, 1f, 0.5f);
        private static readonly Action<TimeSpeed> PlaySoundOf = TrySoundDelegate();

        // Tooltips are cached per bound key and language, so drawing allocates nothing.
        private static KeyCode _tipKey = (KeyCode)(-1);
        private static string _tipLang, _onTip, _offTip;

        internal static Policy Now
        {
            get
            {
                if (!KmhDispatcher.IsKmhServer) return Policy.NotKmh;
                if (!KmhCapabilities.Has(KmhCapabilities.FourthSpeed) || !KmhDashboardState.HaveDisabledList) return Policy.Unsupported;
                return KmhFeatures.IsEnabled(Feature) ? Policy.On : Policy.Off;
            }
        }

        // Development mode is RimWorld Together's admin privilege and already reaches Ultrafast; this never widens it.
        internal static bool Usable(Policy p, bool devMode) => p == Policy.On || (devMode && p != Policy.NotKmh);

        internal static bool ShowsButton(Policy p) => p == Policy.On || p == Policy.Off;

        // Grows the controls by one button to the left, so the right edge stays where RimWorld put it.
        internal static Rect Widened(Rect timerRect, out Rect button)
        {
            float w = TimeControls.TimeButSize.x;
            timerRect.x -= w;
            timerRect.width += w;
            button = new Rect(timerRect.x + 4f * w, timerRect.y, w, TimeControls.TimeButSize.y);
            return timerRect;
        }

        // Runs before RimWorld's own controls, so a click reaches this button before they absorb the rest of the rect.
        internal static void BeforeTimeControls(ref Rect timerRect)
        {
            if (!KmhDispatcher.IsKmhServer) return;
            Policy p = Now;
            Event e = Event.current;
            if (e != null && e.type == EventType.KeyDown) HandleKey(p, e, Prefs.DevMode);
            if (!ShowsButton(p)) return;
            timerRect = Widened(timerRect, out Rect button);
            DrawButton(button, p);
        }

        internal static bool HandleKey(Policy p, Event e, bool devMode)
        {
            // RimWorld's own development-mode path handles the key for an admin, unchanged.
            if (devMode || p == Policy.NotKmh || !KeyBindingDefOf.TimeSpeed_Ultrafast.KeyDownEvent) return false;
            if (p == Policy.On)
            {
                // As for keys 1-3: a window that pauses the game also holds the speed.
                if (Find.WindowStack.WindowsForcePause) return false;
                Select(Find.TickManager);
            }
            else Refuse(p);
            e.Use();
            return true;
        }

        private static void DrawButton(Rect button, Policy p)
        {
            TickManager tm = Find.TickManager;
            bool usable = Usable(p, Prefs.DevMode);
            RefreshTips();
            if (!_iconLoaded) { _iconLoaded = true; _icon = ContentFinder<Texture2D>.Get("KMHPatch/TimeControls/TimeSpeedButton_Ultrafast", false); }
            Texture2D tex = _icon ?? TexButton.SpeedButtonTextures[(int)TimeSpeed.Superfast];
            string tip = p == Policy.On ? _onTip : _offTip;
            bool clicked = usable
                ? Widgets.ButtonImage(button, tex, Color.white, GenUI.MouseoverColor, true, tip)
                : Widgets.ButtonImage(button, tex, OffColor, OffHover, false, tip);
            if (clicked && !tm.ForcePaused)
            {
                if (usable) Select(tm);
                else Refuse(p);
            }
            if (usable && !tm.ForcePaused && tm.CurTimeSpeed == TimeSpeed.Ultrafast) GUI.DrawTexture(button, TexUI.HighlightTex);
            // RimWorld strikes through the speeds a forced slowdown or a forced pause holds; this one is held too.
            if (tm.slower.ForcedNormalSpeed || tm.ForcePaused) Widgets.DrawLineHorizontal(button.x, button.y + button.height / 2f, button.width);
        }

        // Through the setter, so RimWorld's control checks and RimWorld Together's synchronous patch can still refuse it.
        internal static void Select(TickManager tm)
        {
            if (tm == null) return;
            tm.CurTimeSpeed = TimeSpeed.Ultrafast;
            PlayerKnowledgeDatabase.KnowledgeDemonstrated(ConceptDefOf.TimeControls, KnowledgeAmount.SpecificInteraction);
            PlaySound(tm.CurTimeSpeed);
        }

        private static void Refuse(Policy p)
            => Messages.Message(p == Policy.Off
                    ? KmhText.Get("KMH_FourthSpeed_Off", "This server's owner has turned fourth speed off.")
                    : KmhText.Get("KMH_FourthSpeed_Unsupported", "This server runs an older Colony Nexus that does not offer fourth speed."),
                MessageTypeDefOf.RejectInput, false);

        // Called when a hello changes what the server allows; it never runs per frame.
        internal static void PolicyChanged() => KmhMainThread.Post(() => Enforce(Current.Game?.tickManager, Now, Prefs.DevMode));

        // A server that turns it off takes the game back to third speed, including the speed a pause would resume.
        internal static bool Enforce(TickManager tm, Policy p, bool devMode)
        {
            if (tm == null || devMode || p == Policy.On || p == Policy.NotKmh) return false;
            bool held = false;
            if (tm.prePauseTimeSpeed == TimeSpeed.Ultrafast) { tm.prePauseTimeSpeed = TimeSpeed.Superfast; held = true; }
            if (tm.CurTimeSpeed == TimeSpeed.Ultrafast)
            {
                tm.CurTimeSpeed = TimeSpeed.Superfast;
                held = true;
                Messages.Message(KmhText.Get("KMH_FourthSpeed_Dropped", "This server has turned fourth speed off, so the game is back at third speed."),
                                 MessageTypeDefOf.NeutralEvent, false);
            }
            if (held) KmhLog.Info("Fourth speed: this server does not allow it, so the game was set back to third speed.");
            return held;
        }

        internal static void RefreshTips()
        {
            KeyCode key = KeyPrefs.KeyPrefsData.GetBoundKeyCode(KeyBindingDefOf.TimeSpeed_Ultrafast, KeyPrefs.BindingSlot.A);
            string lang = LanguageDatabase.activeLanguage?.folderName;
            if (key == _tipKey && lang == _tipLang && _onTip != null) return;
            _tipKey = key;
            _tipLang = lang;
            string hotkey = "HotKeyTip".Translate() + ": " + key.ToStringReadable();
            _onTip  = KmhText.Get("KMH_FourthSpeed_Tip", "Fourth speed, allowed by this server.") + "\n\n" + hotkey;
            _offTip = KmhText.Get("KMH_FourthSpeed_OffTip", "Fourth speed: this server's owner has turned it off.");
        }

        private static void PlaySound(TimeSpeed speed)
        {
            if (PlaySoundOf != null) { PlaySoundOf(speed); return; }
            SoundDefOf.Clock_Superfast.PlayOneShotOnCamera();
        }

        private static Action<TimeSpeed> TrySoundDelegate()
        {
            try { return AccessTools.MethodDelegate<Action<TimeSpeed>>(AccessTools.Method(typeof(TimeControls), "PlaySoundOf")); }
            catch (Exception ex) { KmhLog.Debug($"Fourth speed: RimWorld's speed sound is not reachable ({ex.Message}); using the third-speed clock."); return null; }
        }
    }
}
