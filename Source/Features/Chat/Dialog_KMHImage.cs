using UnityEngine;
using Verse;

namespace KMHPatch.Features.Chat
{
    // Keep only the cache key. Each draw checks access and borrows the current animation frame.
    internal sealed class Dialog_KMHImage : Window_KMHBase
    {
        private readonly string _key;
        private float _zoom; // zero follows the available space
        private Vector2 _pan;

        private Dialog_KMHImage(string key)
        {
            _key = key;
            absorbInputAroundWindow = closeOnCancel = onlyOneOfTypeAllowed = true;
            forcePause = draggable = resizeable = doWindowBackground = drawShadow = false;
            doCloseX = closeOnClickedOutside = closeOnAccept = false;
            soundAppear = soundClose = null;
        }

        public override Vector2 InitialSize => new Vector2(Verse.UI.screenWidth, Verse.UI.screenHeight);
        protected override float Margin => 0f;
        protected override void SetInitialSizeAndPosition() => windowRect = new Rect(Vector2.zero, InitialSize);

        internal static void Open(string key)
        {
            if (Find.WindowStack != null && !Find.WindowStack.IsOpen(typeof(Dialog_KMHImage)))
                Find.WindowStack.Add(new Dialog_KMHImage(key));
        }

        protected override void DrawContents(Rect area)
        {
            if (!ChatImageCache.IsReady(_key, out Texture2D frame)) { Close(false); return; }
            Widgets.DrawBoxSolid(area, new Color(0.055f, 0.06f, 0.07f, 0.97f));
            Rect view = new Rect(area.x, area.y + 48f, area.width, area.height - 48f);
            // One texture pixel per screen pixel at 100%, including non-default RimWorld UI scales.
            float ui = Mathf.Max(0.1f, Prefs.UIScale);
            Vector2 native = new Vector2(frame.width, frame.height) / ui;
            float fit = Mathf.Min(1f, Mathf.Min(view.width / native.x, view.height / native.y));
            float scale = Mathf.Max(fit, _zoom);
            Event e = Event.current;
            Vector2 anchor = Vector2.zero;
            float factor = 1f;

            if (Widgets.ButtonText(new Rect(10f, 8f, 96f, 32f), UI.KmhText.Get("KMH_Image_Fit", "Fit")))
            { _zoom = 0f; _pan = Vector2.zero; }
            if (Widgets.ButtonText(new Rect(112f, 8f, 56f, 32f), "1:1"))
            { _zoom = 1f; _pan = Vector2.zero; }
            if (Widgets.ButtonText(new Rect(174f, 8f, 34f, 32f), "−")) factor = 0.8f;
            if (Widgets.ButtonText(new Rect(214f, 8f, 34f, 32f), "+")) factor = 1.25f;
            if (Widgets.ButtonText(new Rect(area.xMax - 118f, 8f, 108f, 32f), UI.KmhText.Get("KMH_Common_Close", "Close")))
            { Close(false); return; }

            if (view.Contains(e.mousePosition))
            {
                if (e.type == EventType.ScrollWheel)
                {
                    anchor = e.mousePosition - view.center;
                    factor = e.delta.y > 0f ? 0.8f : 1.25f;
                    e.Use();
                }
                else if (e.type == EventType.MouseDrag && e.button == 0) { _pan += e.delta; e.Use(); }
            }
            if (factor != 1f)
            {
                _zoom = Mathf.Clamp(scale * factor, fit, 4f);
                _pan = anchor + (_pan - anchor) * (_zoom / scale);
            }
            scale = Mathf.Max(fit, _zoom);
            Vector2 size = native * scale;
            Vector2 limit = Vector2.Max(Vector2.zero, (size - view.size) * 0.5f);
            _pan = Vector2.Min(limit, Vector2.Max(-limit, _pan));
            Vector2 pos = (view.size - size) * 0.5f + _pan;
            pos.x = Mathf.Round(pos.x * ui) / ui;
            pos.y = Mathf.Round((view.y + pos.y) * ui) / ui - view.y;
            GUI.BeginGroup(view);
            try { GUI.DrawTexture(new Rect(pos, size), frame, ScaleMode.StretchToFill); }
            finally { GUI.EndGroup(); }

            string info = $"{frame.width} × {frame.height}    {Mathf.RoundToInt(scale * 100f)}%";
            if (area.width > 820f) info += "    " + UI.KmhText.Get("KMH_Image_Hint", "Scroll to zoom, drag to pan");
            UI.DialogLayout.LabelTrunc(new Rect(260f, 8f, area.width - 390f, 32f), info, TextAnchor.MiddleCenter);
        }
    }
}
