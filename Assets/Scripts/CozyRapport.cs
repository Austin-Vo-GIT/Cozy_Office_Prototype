using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

// Stores Rapport separately from spendable money and exposes meter data/drawing.
public class CozyRapport : MonoBehaviour
{
    [Serializable]
    private class RapportSaveData
    {
        public int balance;
        public int lastAwardAmount;
        public string popupMessage;
        public List<string> awardedTasks = new List<string>();
    }

    [Header("Completion Audio")]
    [SerializeField] private AudioSource rewardAudioSource;
    [SerializeField] private AudioClip rewardSound;
    [SerializeField, Range(0f, 1f)] private float rewardVolume = 0.4f;

    [Header("Rapport Meter")]
    [SerializeField, Min(1)] private int pointsPerTier = 100;
    [SerializeField, Min(0.1f)] private float meterFillSpeed = 80f;
    [SerializeField, Min(0f)] private float holdDuration = 2.5f;
    [SerializeField, Min(0.1f)] private float fadeDuration = 1.5f;
    [Tooltip("Position in a virtual 1280 x 720 screen when drawn as a standalone HUD popup.")]
    [SerializeField] private Vector2 meterPosition = new Vector2(20f, 20f);
    [Tooltip("Draw a standalone corner popup when the menu is closed.")]
    [SerializeField] private bool showStandalonePopup = true;

    [Header("Save / Load")]
    [SerializeField] private bool loadOnAwake = true;
    [SerializeField] private bool saveOnAward = true;
    [SerializeField] private bool saveOnQuit = true;
    [SerializeField] private string saveFileName = "cozy_rapport_save.json";

    private readonly HashSet<string> awardedTasks = new HashSet<string>();
    private int balance;
    private float displayedBalance;
    private int lastAwardAmount;
    private string popupMessage;
    private float popupElapsed;
    private bool popupActive;

    public int Balance => balance;
    public int PointsPerTier => Mathf.Max(1, pointsPerTier);
    public string SaveFilePath => Path.Combine(Application.persistentDataPath, saveFileName);

    public float NormalizedProgress => pointsPerTier > 0
        ? Mathf.Repeat(displayedBalance, pointsPerTier) / pointsPerTier
        : 1f;

    public int CurrentTier => pointsPerTier > 0
        ? Mathf.FloorToInt(displayedBalance / pointsPerTier)
        : 0;

    private void Awake()
    {
        if (loadOnAwake)
            LoadGame();
    }

    /*private void OnApplicationQuit()
    {
        if (saveOnQuit)
            SaveGame();
    }*/

    public bool TryAwardOnce(string taskId, int amount, string message)
    {
        if (string.IsNullOrEmpty(taskId) || amount <= 0 || !awardedTasks.Add(taskId))
            return false;

        balance += amount;
        lastAwardAmount = amount;
        popupMessage = string.IsNullOrWhiteSpace(message) ? "Rapport Increased" : message;
        popupElapsed = 0f;
        popupActive = true;

        if (rewardAudioSource != null && rewardAudioSource.isActiveAndEnabled && rewardSound != null)
            rewardAudioSource.PlayOneShot(rewardSound, rewardVolume);

        if (saveOnAward && CozySaveManager.Instance != null)
            CozySaveManager.Instance.SaveAll();

        return true;
    }

    public void SaveGame()
    {
        try
        {
            string directory = Path.GetDirectoryName(SaveFilePath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            RapportSaveData data = new RapportSaveData
            {
                balance = Mathf.Max(0, balance),
                lastAwardAmount = Mathf.Max(0, lastAwardAmount),
                popupMessage = popupMessage ?? string.Empty,
                awardedTasks = new List<string>(awardedTasks)
            };

            string json = JsonUtility.ToJson(data, prettyPrint: true);
            File.WriteAllText(SaveFilePath, json);
        }
        catch (Exception ex)
        {
            Debug.LogError($"Failed to save CozyRapport JSON to '{SaveFilePath}': {ex.Message}", this);
        }
    }

    public bool LoadGame()
    {
        if (!File.Exists(SaveFilePath))
            return false;

        try
        {
            string json = File.ReadAllText(SaveFilePath);
            if (string.IsNullOrWhiteSpace(json))
                return false;

            RapportSaveData data = JsonUtility.FromJson<RapportSaveData>(json);
            if (data == null)
                return false;

            awardedTasks.Clear();
            if (data.awardedTasks != null)
            {
                for (int i = 0; i < data.awardedTasks.Count; i++)
                {
                    if (!string.IsNullOrEmpty(data.awardedTasks[i]))
                        awardedTasks.Add(data.awardedTasks[i]);
                }
            }

            balance = Mathf.Max(0, data.balance);
            displayedBalance = balance; // Snap to loaded balance on startup instead of sliding from 0.
            lastAwardAmount = Mathf.Max(0, data.lastAwardAmount);
            popupMessage = string.IsNullOrWhiteSpace(data.popupMessage) ? "Rapport Increased" : data.popupMessage;
            popupElapsed = 0f;
            popupActive = false;

            return true;
        }
        catch (Exception ex)
        {
            Debug.LogError($"Failed to load CozyRapport JSON from '{SaveFilePath}': {ex.Message}", this);
            return false;
        }
    }

    public void DeleteSaveFile()
    {
        if (File.Exists(SaveFilePath))
            File.Delete(SaveFilePath);
    }

    private void Update()
    {
        if (!Application.isFocused) return;

        bool menuOpen = CozyGameMenu.IsOpen;
        bool shouldAnimateBar = !Mathf.Approximately(displayedBalance, balance);

        // Keep animating the bar if the popup is active OR the menu is open so the player sees it fill.
        if (!popupActive && !menuOpen && !shouldAnimateBar) return;

        if (shouldAnimateBar)
        {
            displayedBalance = Mathf.MoveTowards(
                displayedBalance,
                balance,
                Mathf.Max(0.1f, meterFillSpeed) * Time.unscaledDeltaTime);
        }

        // Only advance the standalone popup timer while the menu is closed.
        if (popupActive && !menuOpen)
        {
            popupElapsed += Time.unscaledDeltaTime;
            if (popupElapsed >= Mathf.Max(0f, holdDuration) + Mathf.Max(0.1f, fadeDuration))
                popupActive = false;
        }
    }

    public bool HasAwardedTask(string taskId)
    {
        return !string.IsNullOrEmpty(taskId)
            && awardedTasks != null
            && awardedTasks.Contains(taskId);
    }

    private void OnGUI()
    {
        if (!showStandalonePopup || !popupActive || CozyGameMenu.IsOpen) return;

        float alpha = 1f - Mathf.Clamp01(
            (popupElapsed - Mathf.Max(0f, holdDuration)) / Mathf.Max(0.1f, fadeDuration));

        Matrix4x4 oldMatrix = GUI.matrix;
        Color oldColor = GUI.color;
        int oldDepth = GUI.depth;

        GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity,
            new Vector3(Screen.width / 1280f, Screen.height / 720f, 1f));
        GUI.depth = -500;

        const float width = 380f;
        float estimatedHeight = GetMeterHeight(width);
        float x = Mathf.Clamp(meterPosition.x, 0f, 1280f - width);
        float y = Mathf.Clamp(meterPosition.y, 0f, 720f - estimatedHeight);

        DrawMeter(x, y, width, alpha, showLastAward: true);

        GUI.depth = oldDepth;
        GUI.color = oldColor;
        GUI.matrix = oldMatrix;
    }

    public float GetMeterHeight(float width)
    {
        const float padding = 14f;
        const float barHeight = 16f;
        const float gapAfterMessage = 8f;
        const float gapAfterBar = 8f;

        GUIStyle tempMessage = new GUIStyle(GUI.skin.label) { fontSize = 20, wordWrap = true };
        GUIStyle tempStats = new GUIStyle(GUI.skin.label) { fontSize = 16 };

        float innerWidth = Mathf.Max(120f, width - padding * 2f);
        string headerText = string.IsNullOrWhiteSpace(popupMessage) ? "Rapport Status" : popupMessage;
        float messageHeight = tempMessage.CalcHeight(new GUIContent(headerText), innerWidth - 76f);
        float statsHeight = tempStats.CalcHeight(new GUIContent($"Tier 0  •  0/{PointsPerTier} to next  •  Total: 0"), innerWidth);

        return padding * 2f + messageHeight + gapAfterMessage + barHeight + gapAfterBar + statsHeight;
    }

    // Callable from CozyGameMenu (or another script) inside an active 1280x720 OnGUI pass.
    public void DrawMeter(float x, float y, float width, float alpha = 1f, bool showLastAward = true)
    {
        const float padding = 14f;
        const float barHeight = 16f;
        const float gapAfterMessage = 8f;
        const float gapAfterBar = 8f;

        Color oldColor = GUI.color;

        GUIStyle messageStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 20,
            wordWrap = true,
            padding = new RectOffset(0, 0, 0, 0)
        };
        messageStyle.normal.textColor = Color.white;

        GUIStyle deltaStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 18,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleRight,
            padding = new RectOffset(0, 0, 0, 0)
        };
        deltaStyle.normal.textColor = new Color(0.55f, 1f, 0.82f);

        GUIStyle statsStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 16,
            padding = new RectOffset(0, 0, 0, 0)
        };
        statsStyle.normal.textColor = new Color(0.82f, 0.94f, 0.92f);

        float innerWidth = Mathf.Max(120f, width - padding * 2f);
        string headerText = string.IsNullOrWhiteSpace(popupMessage) ? "Rapport Status" : popupMessage;
        float messageHeight = messageStyle.CalcHeight(new GUIContent(headerText), innerWidth - 76f);
        float statsHeight = statsStyle.CalcHeight(new GUIContent($"Tier 0  •  0/{PointsPerTier} to next  •  Total: 0"), innerWidth);
        float totalHeight = padding * 2f + messageHeight + gapAfterMessage + barHeight + gapAfterBar + statsHeight;

        // Card background + left accent strip
        GUI.color = new Color(0.10f, 0.22f, 0.23f, 0.94f * alpha);
        GUI.DrawTexture(new Rect(x, y, width, totalHeight), Texture2D.whiteTexture);

        GUI.color = new Color(0.45f, 0.9f, 0.75f, alpha);
        GUI.DrawTexture(new Rect(x, y, 4f, totalHeight), Texture2D.whiteTexture);

        // Header message + optional "+X" gain
        float cursorY = y + padding;
        GUI.color = new Color(1f, 1f, 1f, alpha);
        GUI.Label(new Rect(x + padding, cursorY, innerWidth - 76f, messageHeight), headerText, messageStyle);

        if (showLastAward && lastAwardAmount > 0)
        {
            GUI.color = new Color(0.55f, 1f, 0.82f, alpha);
            GUI.Label(new Rect(x + width - padding - 72f, cursorY, 72f, messageHeight), $"+{lastAwardAmount}", deltaStyle);
        }

        // Meter track + animated fill bar
        cursorY += messageHeight + gapAfterMessage;
        Rect trackRect = new Rect(x + padding, cursorY, innerWidth, barHeight);
        GUI.color = new Color(0.05f, 0.12f, 0.13f, 0.95f * alpha);
        GUI.DrawTexture(trackRect, Texture2D.whiteTexture);

        float fillFraction = Mathf.Clamp01(NormalizedProgress);
        if (displayedBalance > 0f && Mathf.Approximately(fillFraction, 0f))
            fillFraction = 1f;

        Rect fillRect = new Rect(trackRect.x, trackRect.y, trackRect.width * fillFraction, trackRect.height);
        GUI.color = new Color(0.35f, 0.88f, 0.68f, alpha);
        GUI.DrawTexture(fillRect, Texture2D.whiteTexture);

        // Tier and total rapport readout
        cursorY += barHeight + gapAfterBar;
        int shownBalance = Mathf.RoundToInt(displayedBalance);
        int tierProgress = shownBalance % PointsPerTier;
        string statsText = $"Tier {CurrentTier}  •  {tierProgress}/{PointsPerTier} to next  •  Total: {balance}";
        GUI.color = new Color(0.82f, 0.94f, 0.92f, alpha);
        GUI.Label(new Rect(x + padding, cursorY, innerWidth, statsHeight), statsText, statsStyle);

        GUI.color = oldColor;
    }
    // Add inside CozyRapport class:
    public void ExportSaveData(CozySaveManager.GameSaveData data)
    {
        if (data == null) return;
        data.rapportBalance = Mathf.Max(0, balance);
        data.rapportLastAwardAmount = Mathf.Max(0, lastAwardAmount);
        data.rapportPopupMessage = popupMessage ?? string.Empty;
        data.rapportAwardedTasks = new List<string>(awardedTasks);
    }

    public void ImportSaveData(CozySaveManager.GameSaveData data)
    {
        if (data == null) return;

        awardedTasks.Clear();
        if (data.rapportAwardedTasks != null)
        {
            for (int i = 0; i < data.rapportAwardedTasks.Count; i++)
            {
                if (!string.IsNullOrEmpty(data.rapportAwardedTasks[i]))
                    awardedTasks.Add(data.rapportAwardedTasks[i]);
            }
        }

        balance = Mathf.Max(0, data.rapportBalance);
        displayedBalance = balance;
        lastAwardAmount = Mathf.Max(0, data.rapportLastAwardAmount);
        popupMessage = string.IsNullOrWhiteSpace(data.rapportPopupMessage)
            ? "Rapport Increased"
            : data.rapportPopupMessage;
        popupElapsed = 0f;
        popupActive = false;
    }
}