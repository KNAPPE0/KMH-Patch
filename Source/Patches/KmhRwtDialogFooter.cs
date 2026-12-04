using UnityEngine;
using Verse;

namespace KMHPatch.Patches
{
    internal static class KmhRwtDialogFooter
    {
        // The number the update letter compares, so a hotfix's fourth digit shows.
        internal const string FooterText = Constants.DisplayName + " v" + SubProtocol.KmhProtocol.DisplayVersion;

        internal static void Draw(Rect labelRect, TextAnchor anchor)
        {
            GameFont   prevFont   = Text.Font;
            TextAnchor prevAnchor = Text.Anchor;
            Color      prevColor  = GUI.color;

            Text.Font   = GameFont.Tiny;
            Text.Anchor = anchor;
            GUI.color   = new Color(1f, 1f, 1f, 0.55f);

            Widgets.Label(labelRect, FooterText);

            GUI.color   = prevColor;
            Text.Anchor = prevAnchor;
            Text.Font   = prevFont;
        }
    }
}
