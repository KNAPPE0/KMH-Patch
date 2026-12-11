using KMHPatch.Features.Chat;
using KMHPatch.Features.Guilds;
using KMHPatch.SubProtocol;
using KMHPatch.UI;
using UnityEngine;
using Verse;

namespace KMHPatch.Features.Comms
{
    // Read with RimWorld's low-priority shortcuts, after every window: a focused text field has used the key by then.
    internal static class KmhChatHotkey
    {
        // Looked up, not held: a language change reloads every def, and a [DefOf] in the payload is never bound.
        internal static KeyBindingDef Binding => DefDatabase<KeyBindingDef>.GetNamedSilentFail("KMH_OpenChat");
        internal static KeyBindingCategoryDef Category => DefDatabase<KeyBindingCategoryDef>.GetNamedSilentFail("KMH");

        internal enum Surface { Hub, Popout }

        internal static Surface LastOpened = Surface.Hub;
        private static string _hubChannel, _hubServer;

        private static KeyCode _hintKey = (KeyCode)(-1);
        private static string _hintLang, _hint;

        internal static void OnLowPriorityShortcuts()
        {
            Event e = Event.current;
            KeyBindingDef def = Binding;
            if (e == null || def == null || !Pressed(def, e)) return;
            e.Use();
            Activate();
        }

        // 1.7's Keyboard config also binds mouse buttons; 1.6's KeyDownEvent reads keys only, so a button is matched here.
        private static bool Pressed(KeyBindingDef def, Event e)
            => e.type == EventType.KeyDown ? def.KeyDownEvent
             : e.type == EventType.MouseDown && e.button >= 0 && e.button <= 6 && IsBound(def, KeyCode.Mouse0 + e.button);

        private static bool IsBound(KeyBindingDef def, KeyCode key)
            => KeyPrefs.KeyPrefsData.GetBoundKeyCode(def, KeyPrefs.BindingSlot.A) == key
            || KeyPrefs.KeyPrefsData.GetBoundKeyCode(def, KeyPrefs.BindingSlot.B) == key;

        internal enum Step { CloseHub, FocusPopout, OpenPopout, OpenHub }

        // Toggles like a main tab: an open hub closes, a pop-out gets the caret, otherwise chat opens where it was left.
        // The pop-out exists only on a server, so off one the hub opens on Global.
        internal static Step Decide(bool hubOpen, bool popoutOpen, Surface last, bool onServer)
            => hubOpen ? Step.CloseHub
             : popoutOpen ? Step.FocusPopout
             : last == Surface.Popout && onServer ? Step.OpenPopout
             : Step.OpenHub;

        internal static Step Activate()
        {
            WindowStack ws = Find.WindowStack;
            Dialog_KMHComms hub = ws.WindowOfType<Dialog_KMHComms>();
            Dialog_KMHChatPopout pop = ws.WindowOfType<Dialog_KMHChatPopout>();
            Step step = Decide(hub != null, pop != null, LastOpened, KmhDispatcher.IsKmhServer);
            switch (step)
            {
                case Step.CloseHub:    hub.Close(); break;
                case Step.FocusPopout: pop.FocusInput(); break;
                case Step.OpenPopout:
                    Dialog_KMHChatPopout.Open();
                    ws.WindowOfType<Dialog_KMHChatPopout>()?.FocusInput();
                    break;
                default:
                    Dialog_KMHComms.OpenOn(Resume(_hubChannel, _hubServer, KmhDispatcher.IsKmhServer, KmhDispatcher.ServerId, OwnGuildChannel()));
                    break;
            }
            return step;
        }

        // Lets a self-test drive the real windows and then put the player's own memory back.
        internal static (Surface, string, string) SaveForTest() => (LastOpened, _hubChannel, _hubServer);
        internal static void RestoreForTest((Surface Last, string Channel, string Server) saved)
        {
            LastOpened = saved.Last; _hubChannel = saved.Channel; _hubServer = saved.Server;
        }

        internal static void HubClosed(string channel)
        {
            _hubChannel = channel;
            _hubServer = KmhDispatcher.ServerId ?? "";
        }

        // Global conversations follow the player anywhere; a server's own only back onto that server, and a guild only while in it.
        internal static string Resume(string channel, string savedOn, bool onServer, string serverNow, string ownGuild)
        {
            if (string.IsNullOrEmpty(channel)) return null;
            if (ChatChannels.IsGlobal(channel) || ChatChannels.IsGlobalDm(channel)) return channel;
            if (!onServer || !string.Equals(savedOn ?? "", serverNow ?? "", System.StringComparison.Ordinal)) return null;
            if (ChatChannels.IsServerLocal(channel) || ChatChannels.IsDm(channel)) return channel;
            return ChatChannels.IsGuild(channel) && channel == ownGuild ? channel : null;
        }

        private static string OwnGuildChannel()
            => GuildCache.InGuild && !string.IsNullOrEmpty(GuildCache.Guild?.Name) ? ChatChannels.Guild(GuildCache.Guild.Name) : null;

        // Def text lives in the Keyed files with the rest, applied when the key settings open so a language change follows.
        internal static void ApplyTexts()
        {
            KeyBindingDef def = Binding;
            if (def != null)
            {
                def.label = KmhText.Get("KMH_ChatKey_Label", "open Colony Nexus chat");
                def.description = KmhText.Get("KMH_ChatKey_Desc", "Opens Colony Nexus chat where you left it. Pressed again, it closes the Communications window. It does nothing while you are typing.");
                def.ClearCachedData();
            }
            KeyBindingCategoryDef cat = Category;
            if (cat != null)
            {
                cat.description = KmhText.Get("KMH_ChatKey_Category", "Colony Nexus shortcuts.");
                cat.ClearCachedData();
            }
        }

        internal static KeyCode BoundKey()
        {
            KeyBindingDef def = Binding;
            if (def == null) return KeyCode.None;
            KeyCode a = KeyPrefs.KeyPrefsData.GetBoundKeyCode(def, KeyPrefs.BindingSlot.A);
            return a != KeyCode.None ? a : KeyPrefs.KeyPrefsData.GetBoundKeyCode(def, KeyPrefs.BindingSlot.B);
        }

        // Names the key, or where to set one, in RimWorld's own words for its menus.
        internal static string Hint()
        {
            KeyCode key = BoundKey();
            string lang = LanguageDatabase.activeLanguage?.folderName;
            if (key == _hintKey && lang == _hintLang && _hint != null) return _hint;
            _hintKey = key;
            _hintLang = lang;
            _hint = key == KeyCode.None
                ? KmhText.Get("KMH_ChatKey_Unbound", "No chat shortcut is set. Assign one under {0} > {1}, in the Colony Nexus section.",
                              "Options".Translate().ToString(), "KeyboardConfig".Translate().ToString())
                : KmhText.Get("KMH_ChatKey_Bound", "Chat shortcut: {0}", key.ToStringReadable());
            return _hint;
        }
    }
}
