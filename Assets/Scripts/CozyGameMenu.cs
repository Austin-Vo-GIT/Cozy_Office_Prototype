using UnityEngine;
using UnityEngine.InputSystem;

// Runs before gameplay input scripts, so M blocks other actions immediately.
[DefaultExecutionOrder(-10000)]
public class CozyGameMenu : MonoBehaviour
{
    [Header("Menu References")]
    [SerializeField] private CozyNPCInteraction coworkerTask;
    [SerializeField] private PrinterCleanupTask printerTask;
    [SerializeField] private CabinetCleanupTask cabinetTask;
    [SerializeField] private PlayerWorkspaceShop workspaceShop;
    [SerializeField] private CozyDeskSeat deskSeat;
    [SerializeField] private CanvasGroup computerDesktop;

    [Header("Rapport")]
    [SerializeField] private CozyRapport rapport;
    [SerializeField] private CozyDeskOrganizer deskOrganizer;
    [SerializeField] private bool showMeterInMenu = true;
    [SerializeField] private bool enableQuickSaveKey = true;

    [Header("Optional Menu Click Sound")]
    [SerializeField] private AudioSource menuAudioSource;
    [SerializeField] private AudioClip menuClickSound;
    [SerializeField, Range(0f, 1f)] private float clickVolume = 0.4f;

    private const float SaveToastDuration = 2.5f;

    private static CozyGameMenu instance;
    private bool open;
    private bool firstMenuDismissed;
    private int closedFrame = -1;
    private bool cursorWasVisible;
    private CursorLockMode cursorWasLocked;
    private Vector2 scrollPosition;
    private Vector2 catalogScroll;
    private bool shopPage;
    private bool desktopWasInteractable;
    private bool desktopBlockedRaycasts;
    private string saveStatusMessage;
    private float saveMessageTimer;

    public static bool IsOpen => instance != null && instance.open;
    public static bool BlocksGameplay => instance != null &&
        (instance.open || instance.closedFrame == Time.frameCount);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() { instance = null; }

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Debug.LogError("Only one CozyGameMenu should be active.", this);
            enabled = false;
            return;
        }
        instance = this;
        OpenMenu();
    }

    private void Update()
    {
        if (saveMessageTimer > 0f)
        {
            saveMessageTimer -= Time.unscaledDeltaTime;
            if (saveMessageTimer <= 0f)
            {
                saveMessageTimer = 0f;
                saveStatusMessage = null;
            }
        }

        if (!Application.isFocused) return;
        Keyboard keyboard = Keyboard.current;
        if (keyboard == null) return;

        if (enableQuickSaveKey && open && keyboard.f5Key.wasPressedThisFrame)
        {
            SaveRapportProgress();
            return;
        }

        if (!keyboard.mKey.wasPressedThisFrame) return;
        if (!open) OpenMenu();
        else if (firstMenuDismissed) CloseMenu();
        // The first menu must be dismissed with its Close button.
    }

    public void SaveRapportProgress()
    {
        ClickSound();

        if (rapport == null)
        {
            saveStatusMessage = "Assign Rapport on GameMenu to save.";
            saveMessageTimer = SaveToastDuration;
            return;
        }

        rapport.SaveGame();
        saveStatusMessage = "Saved rapport progress.";
        saveMessageTimer = SaveToastDuration;
    }

    private void OpenMenu()
    {
        if (open) return;
        if (deskSeat != null) deskSeat.SuspendLookForMenu();
        cursorWasVisible = Cursor.visible;
        cursorWasLocked = Cursor.lockState;
        open = true;
        shopPage = false;
        if (computerDesktop != null)
        {
            desktopWasInteractable = computerDesktop.interactable;
            desktopBlockedRaycasts = computerDesktop.blocksRaycasts;
            computerDesktop.interactable = false;
            computerDesktop.blocksRaycasts = false;
        }
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    private void CloseMenu()
    {
        if (!open) return;
        open = false;
        firstMenuDismissed = true;
        closedFrame = Time.frameCount;
        Cursor.lockState = cursorWasLocked;
        Cursor.visible = cursorWasVisible;
        RestoreDesktopInput();
    }

    private void RestoreDesktopInput()
    {
        if (computerDesktop == null) return;
        computerDesktop.interactable = desktopWasInteractable;
        computerDesktop.blocksRaycasts = desktopBlockedRaycasts;
    }

    private void ClickSound()
    {
        if (menuAudioSource != null && menuClickSound != null)
            menuAudioSource.PlayOneShot(menuClickSound, clickVolume);
    }

    private void OnGUI()
    {
        if (instance != this) return;
        Matrix4x4 savedMatrix = GUI.matrix;
        Color savedColor = GUI.color;
        int savedDepth = GUI.depth;
        GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity,
            new Vector3(Screen.width / 1280f, Screen.height / 720f, 1f));
        GUI.depth = -1000;
        GUIStyle label = new GUIStyle(GUI.skin.label)
        { fontSize = 21, wordWrap = true };
        GUIStyle title = new GUIStyle(label)
        { fontSize = 30, fontStyle = FontStyle.Bold };
        GUIStyle button = new GUIStyle(GUI.skin.button)
        { fontSize = 21, wordWrap = true };

        if (!open)
        {
            if (GUI.Button(new Rect(1080, 20, 180, 48), "M: Menu", button))
            {
                ClickSound();
                OpenMenu();
            }
        }
        else
        {
            GUI.color = new Color(0f, 0f, 0f, 0.62f);
            GUI.DrawTexture(new Rect(0, 0, 1280, 720), Texture2D.whiteTexture);
            GUI.color = new Color(0.12f, 0.15f, 0.21f, 1f);
            GUI.DrawTexture(new Rect(240, 35, 800, 650), Texture2D.whiteTexture);
            GUI.color = Color.white;

            const float areaX = 270f;
            const float areaY = 55f;
            const float areaWidth = 740f;

            GUILayout.BeginArea(new Rect(areaX, areaY, areaWidth, 605f));
            GUILayout.Label(shopPage ? "Cubicle Shop" : "First Day Tasks:", title);
            GUILayout.Label(rapport != null
                ? $"Rapport Points: {rapport.Balance}"
                : "Rapport Points: Assign Rapport on GameMenu", label);

            float meterReservedHeight = 0f;
            if (showMeterInMenu && rapport != null)
            {
                meterReservedHeight = rapport.GetMeterHeight(areaWidth) + 12f;
                GUILayout.Space(meterReservedHeight);
            }
            else
            {
                GUILayout.Space(12f);
            }

            float scrollHeight = Mathf.Max(140f, 310f - meterReservedHeight);

            if (shopPage)
            {
                catalogScroll = GUILayout.BeginScrollView(catalogScroll,
                    GUILayout.Height(scrollHeight));
                if (workspaceShop != null)
                    workspaceShop.DrawMainMenuCatalog(label, button);
                else
                    GUILayout.Label("Assign Workspace Shop on GameMenu.", label);
                GUILayout.EndScrollView();
            }
            else
            {
                scrollPosition = GUILayout.BeginScrollView(scrollPosition,
                    GUILayout.Height(scrollHeight));
                GUILayout.Label("Special Delivery - Talk to your coworker.", label);
                GUILayout.Label("Printer Cleanup - The printer broke again.", label);
                GUILayout.Label("Inbox Cleanup - Check your computer.", label);
                GUILayout.Label("Desk Organization - Keeps the boss happy.", label);
                GUILayout.Label("Cabinet Cleanup - Give those binders a proper home.", label);
                GUILayout.Space(20);

                if (firstMenuDismissed)
                {
                    GUILayout.Label("Current progress", title);
                    if (coworkerTask != null)
                        GUILayout.Label("Special Delivery: " + coworkerTask.Objective, label);
                    if (printerTask != null)
                        GUILayout.Label("Printer Cleanup: " + printerTask.ProgressSummary, label);
                    if (cabinetTask != null)
                        GUILayout.Label("Cabinet Cleanup: " + cabinetTask.ProgressSummary, label);
                    if (workspaceShop != null)
                        GUILayout.Label("Inbox Cleanup: " +
                            (workspaceShop.InboxCompleted ? "Complete" : "Check your computer."), label);
                    if (deskOrganizer != null)
                        GUILayout.Label("Desk Organization: " +
                            (deskOrganizer.OrganizationCompleted ? "Complete" : "Straighten your desk and close the drawer."), label);
                    GUILayout.Space(15);
                }

                if (firstMenuDismissed && workspaceShop != null)
                {
                    GUILayout.Label($"Balance: ${workspaceShop.Balance}", label);
                    if (!string.IsNullOrEmpty(workspaceShop.LatestNotification))
                        GUILayout.Label(workspaceShop.LatestNotification, label);
                    GUILayout.Space(12);
                    GUILayout.Label("Your cubicle", title);
                    GUILayout.Label($"Decorations owned: {workspaceShop.PurchasedCount}", label);
                }
                GUILayout.EndScrollView();
            }

            GUILayout.Space(8);
            if (GUILayout.Button(shopPage ? "Back to Main Menu" : "Buy Items",
                button, GUILayout.Height(42)))
            {
                ClickSound();
                shopPage = !shopPage;
            }
            GUILayout.Space(6);
            if (GUILayout.Button(enableQuickSaveKey ? "Save Progress (F5)" : "Save Progress",
                button, GUILayout.Height(42)))
            {
                SaveRapportProgress();
            }
            GUILayout.Space(6);
            if (GUILayout.Button("Close", button, GUILayout.Height(44)))
            {
                ClickSound();
                CloseMenu();
            }
            GUILayout.EndArea();

            // Draw the meter directly in the space reserved right below "Rapport Points".
            if (showMeterInMenu && rapport != null)
            {
                float titleHeight = title.CalcHeight(
                    new GUIContent(shopPage ? "Cubicle Shop" : "First Day Tasks:"), areaWidth);
                float rapportLineHeight = label.CalcHeight(
                    new GUIContent($"Rapport Points: {rapport.Balance}"), areaWidth);
                float meterX = areaX;
                float meterY = areaY + titleHeight + rapportLineHeight + 6f;
                rapport.DrawMeter(meterX, meterY, areaWidth, alpha: 1f, showLastAward: false);
            }
        }

        if (!string.IsNullOrEmpty(saveStatusMessage) && saveMessageTimer > 0f)
        {
            DrawTopRightSaveToast(saveStatusMessage, saveMessageTimer);
        }

        GUI.color = savedColor;
        GUI.depth = savedDepth;
        GUI.matrix = savedMatrix;
    }

    private void DrawTopRightSaveToast(string message, float remainingTime)
    {
        const float width = 340f;
        const float padding = 12f;
        const float x = 1280f - width - 20f;
        const float y = 20f;
        const float fadeWindow = 0.5f;

        float alpha = Mathf.Clamp01(remainingTime / fadeWindow);

        GUIStyle toastStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 18,
            fontStyle = FontStyle.Bold,
            wordWrap = true,
            padding = new RectOffset(0, 0, 0, 0)
        };
        toastStyle.normal.textColor = new Color(0.86f, 1f, 0.93f);

        float textHeight = toastStyle.CalcHeight(new GUIContent(message), width - padding * 2f - 8f);
        float boxHeight = padding * 2f + textHeight;

        GUI.color = new Color(0.10f, 0.22f, 0.23f, 0.95f * alpha);
        GUI.DrawTexture(new Rect(x, y, width, boxHeight), Texture2D.whiteTexture);

        GUI.color = new Color(0.45f, 0.9f, 0.75f, alpha);
        GUI.DrawTexture(new Rect(x, y, 4f, boxHeight), Texture2D.whiteTexture);

        GUI.color = new Color(1f, 1f, 1f, alpha);
        GUI.Label(new Rect(x + padding + 6f, y + padding, width - padding * 2f - 8f, textHeight),
            message, toastStyle);
    }

    private void OnDisable()
    {
        if (instance != this) return;
        if (open)
        {
            Cursor.lockState = cursorWasLocked;
            Cursor.visible = cursorWasVisible;
            RestoreDesktopInput();
        }
        instance = null;
        open = false;
    }
    // Add inside CozyGameMenu class:
    public bool FirstMenuDismissed => firstMenuDismissed;

    public void SetFirstMenuDismissedFromSave(bool dismissed)
    {
        firstMenuDismissed = dismissed;
    }
}