using UnityEngine;

namespace SbgSplitScreen.UI
{
    /// <summary>IMGUI drawing helpers. IMGUI gets its events from Windows directly, so it works even when the
    /// Input System's keyboard/mouse devices are disabled in this window.</summary>
    internal static class Overlay
    {
        private static GUIStyle title, body, small, button, toggle, box, centered, centeredSmall;
        private static Texture2D dim, panelBg;
        private static float styledFor = -1f;

        public static float Scale => Mathf.Clamp(Screen.height / 1080f, 0.5f, 2f);

        public static GUIStyle Title { get { Ensure(); return title; } }
        public static GUIStyle Body { get { Ensure(); return body; } }
        public static GUIStyle Small { get { Ensure(); return small; } }
        public static GUIStyle Button { get { Ensure(); return button; } }
        public static GUIStyle Toggle { get { Ensure(); return toggle; } }
        public static GUIStyle Box { get { Ensure(); return box; } }

        /// <summary>Only call from OnGUI (GUI.skin is only valid there).</summary>
        private static void Ensure()
        {
            if (dim == null)
            {
                // Created once; they don't depend on the window size.
                dim = Solid(new Color(0.05f, 0.06f, 0.09f, 0.88f));
                panelBg = Solid(new Color(0.09f, 0.10f, 0.14f, 0.96f));
                styledFor = -1f;
            }
            float s = Scale;
            if (title != null && Mathf.Approximately(styledFor, s)) return;
            styledFor = s;

            title = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(34 * s), fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, wordWrap = true };
            title.normal.textColor = Color.white;
            body = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(22 * s), alignment = TextAnchor.MiddleLeft, wordWrap = true };
            body.normal.textColor = new Color(0.92f, 0.94f, 0.97f);
            small = new GUIStyle(body) { fontSize = Mathf.RoundToInt(17 * s) };
            small.normal.textColor = new Color(0.70f, 0.74f, 0.80f);
            centered = new GUIStyle(body) { alignment = TextAnchor.MiddleCenter };
            centeredSmall = new GUIStyle(small) { alignment = TextAnchor.MiddleCenter };
            button = new GUIStyle(GUI.skin.button) { fontSize = Mathf.RoundToInt(20 * s), padding = new RectOffset(14, 14, 8, 8) };
            toggle = new GUIStyle(GUI.skin.toggle) { fontSize = Mathf.RoundToInt(20 * s) };
            toggle.normal.textColor = body.normal.textColor;
            toggle.onNormal.textColor = body.normal.textColor;
            box = new GUIStyle(GUI.skin.box) { padding = new RectOffset(24, 24, 20, 20) };
            box.normal.background = panelBg;
        }

        private static Texture2D Solid(Color c)
        {
            var t = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
            t.SetPixel(0, 0, c);
            t.Apply();
            return t;
        }

        /// <summary>Covers the whole window (used while a guest waits in the main menu).</summary>
        public static void FullPanel(string heading, string line1, string line2)
        {
            Ensure();
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), dim);
            float w = Screen.width, h = Screen.height, s = Scale;
            GUI.Label(new Rect(0, h * 0.30f, w, 60 * s), heading, title);
            GUI.Label(new Rect(w * 0.08f, h * 0.30f + 70 * s, w * 0.84f, 40 * s), line1, centered);
            GUI.Label(new Rect(w * 0.08f, h * 0.30f + 120 * s, w * 0.84f, 60 * s), line2, centeredSmall);
        }

        /// <summary>A small label in the top-left corner.</summary>
        public static void Banner(string text, bool small)
        {
            Ensure();
            var style = small ? Overlay.small : body;
            var size = style.CalcSize(new GUIContent(text));
            var r = new Rect(12 * Scale, 12 * Scale, size.x + 24 * Scale, size.y + 12 * Scale);
            GUI.DrawTexture(r, dim);
            GUI.Label(new Rect(r.x + 12 * Scale, r.y + 6 * Scale, size.x, size.y), text, style);
        }

        /// <summary>A small label in the top-right corner (the frame-rate counter).</summary>
        public static void Corner(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            Ensure();
            var size = small.CalcSize(new GUIContent(text));
            var r = new Rect(Screen.width - size.x - 20 * Scale, 8 * Scale, size.x + 12 * Scale, size.y + 6 * Scale);
            GUI.DrawTexture(r, dim);
            GUI.Label(new Rect(r.x + 6 * Scale, r.y + 3 * Scale, size.x, size.y), text, small);
        }
    }
}
