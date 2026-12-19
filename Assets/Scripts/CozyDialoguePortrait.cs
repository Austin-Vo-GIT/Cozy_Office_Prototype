using UnityEngine;

// Shared IMGUI dialogue layout. Call from OnGUI, no component required.
public static class CozyDialoguePortrait
{
    private const float PortraitSize = 128f;
    private const float Gap = 16f;
    private const float PadX = 16f;
    private const float PadY = 12f;
    private const float TextWidth = 800f - 2f * PadX;

    public static void Draw(string text, Texture2D portrait)
    {
        if (portrait == null)
        {
            CozyOverlayGUI.Draw(text, 800f, 700f, fixedWidth: true);
            return;
        }

        Matrix4x4 saved = GUI.matrix;
        try
        {
            // Uniform scale keeps the portrait square outside 16:9 too.
            float scale = Mathf.Min(Screen.width / 1280f, Screen.height / 720f);
            if (scale <= 0f) return;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            GUIStyle style = new GUIStyle(GUI.skin.label)
            {
                fontSize = 22, wordWrap = true, alignment = TextAnchor.UpperLeft,
                padding = new RectOffset(), margin = new RectOffset(),
                fixedWidth = 0f, fixedHeight = 0f
            };
            GUIContent content = new GUIContent(text);
            float textHeight = Mathf.Ceil(style.CalcHeight(content, TextWidth));
            float innerHeight = Mathf.Max(PortraitSize, textHeight);
            float width = PadX * 2f + PortraitSize + Gap + TextWidth;
            float height = innerHeight + PadY * 2f;
            float x = (Screen.width / scale - width) * 0.5f;
            float y = Screen.height / scale - 20f - height;
            GUI.Box(new Rect(x, y, width, height), GUIContent.none);
            Rect face = new Rect(x + PadX, y + (height - PortraitSize) * 0.5f,
                PortraitSize, PortraitSize);
            GUI.DrawTexture(face, portrait, ScaleMode.ScaleToFit, true);
            GUI.Label(new Rect(face.xMax + Gap, y + (height - textHeight) * 0.5f,
                TextWidth, textHeight), content, style);
        }
        finally
        {
            GUI.matrix = saved;
        }
    }
}
