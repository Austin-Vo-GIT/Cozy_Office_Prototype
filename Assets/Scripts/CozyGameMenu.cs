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

        if (CozySaveManager.Instance != null)
        {
            bool ok = CozySaveManager.Instance.SaveAll();
            saveStatusMessage = ok ? "Saved game progress." : "Failed to save progress.";
            saveMessageTimer = SaveToastDuration;
            return;
        }

        if (rapport == null)
        {
            saveStatusMessage = "Assign CozySaveManager or Rapport to save.";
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
        page = Page.Tasks;
        scrollPosition = catalogScroll = Vector2.zero;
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

    private enum Page { Tasks, Stats, BuyItems }
    private Page page;
    private static readonly string[] Tabs = { "Tasks", "Stats", "Buy Items" };
    private static readonly Color Surface = new Color32(41, 53, 74, 255);
    private static readonly Color Card = new Color32(54, 69, 92, 255);
    private static readonly Color Mint = new Color32(140, 239, 204, 255);
    private static readonly Color Soft = new Color32(208, 222, 239, 255);
    private GUIStyle heading, body, small, centered, action;

    private static GUIStyle Text(int size, bool bold, Color color,
        TextAnchor align = TextAnchor.MiddleLeft)
    {
        var style = new GUIStyle(GUI.skin.label)
        {
            fontSize = size, fontStyle = bold ? FontStyle.Bold : FontStyle.Normal,
            wordWrap = true, alignment = align, padding = new RectOffset(0,0,0,0)
        };
        style.normal.textColor = color;
        style.hover.textColor = color;
        return style;
    }

    private void PrepareStyles()
    {
        if (heading != null) return;
        heading = Text(29, true, Color.white);
        body = Text(20, false, Soft);
        small = Text(17, true, Mint);
        centered = Text(21, true, Color.white, TextAnchor.MiddleCenter);
        action = new GUIStyle(GUI.skin.button) { fontSize = 20, wordWrap = true };
    }

    private static void Fill(Rect rect, Color color)
    {
        Color previous = GUI.color;
        GUI.color = color;
        GUI.DrawTexture(rect, Texture2D.whiteTexture);
        GUI.color = previous;
    }

    private bool Control(Rect rect, string caption, Color background, bool selected = false)
    {
        bool hover = rect.Contains(Event.current.mousePosition);
        Fill(rect, hover && !selected ? Color.Lerp(background, Color.white, .12f) : background);
        if (selected) Fill(new Rect(rect.x, rect.y, rect.width, 4), Mint);
        bool pressed = GUI.Button(rect, GUIContent.none, GUIStyle.none);
        GUI.Label(rect, caption, centered);
        return pressed;
    }

    private void OnGUI()
    {
        if (instance != this) return;
        Matrix4x4 savedMatrix = GUI.matrix;
        Color savedColor = GUI.color;
        int savedDepth = GUI.depth;
        try
        {
            PrepareStyles();
            GUI.depth = -1000;
            GUI.color = Color.white;
            float scale = Mathf.Min(Screen.width / 1280f, Screen.height / 720f);
            if (scale <= 0f) return;
            float width = Screen.width / scale;
            float height = Screen.height / scale;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity,
                new Vector3(scale, scale, 1f));
            if (!open)
            {
                if (GUI.Button(new Rect(width - 200, 20, 180, 48), "M: Menu", action))
                {
                    ClickSound();
                    OpenMenu();
                }
            }
            else
            {
                Fill(new Rect(0, 0, width, height), new Color(0f, 0f, 0f, .62f));
                GUI.BeginGroup(new Rect((width - 840) / 2, (height - 622) / 2, 840, 622));
                DrawWindow();
                GUI.EndGroup();
            }
            if (!string.IsNullOrEmpty(saveStatusMessage) && saveMessageTimer > 0f)
            {
                GUI.BeginGroup(new Rect(width - 1280, 0, 1280, 720));
                DrawTopRightSaveToast(saveStatusMessage, saveMessageTimer);
                GUI.EndGroup();
            }
        }
        finally
        {
            GUI.color = savedColor;
            GUI.depth = savedDepth;
            GUI.matrix = savedMatrix;
        }
    }

    private void DrawWindow()
    {
        Fill(new Rect(0, 54, 840, 568), Surface);
        Page next = page;
        for (int i = 0; i < Tabs.Length; ++i)
        {
            bool active = (Page)i == page;
            Rect r = new Rect(i * 282, active ? 0 : 7, 276, active ? 55 : 47);
            if (Control(r, Tabs[i], active ? Surface : new Color32(26, 36, 54, 255), active))
                next = (Page)i;
        }

        switch (page)
        {
            case Page.Tasks: DrawTasks(); break;
            case Page.Stats: DrawStats(); break;
            case Page.BuyItems: DrawCatalog(); break;
        }

        Fill(new Rect(28, 534, 784, 1), Card);
        if (Control(new Rect(28, 552, 380, 48),
            enableQuickSaveKey ? "Save Progress (F5)" : "Save Progress", Card))
            SaveRapportProgress();
        if (Control(new Rect(422, 552, 390, 48), "Close", new Color32(27, 111, 102, 255)))
        {
            ClickSound();
            CloseMenu();
        }

        // Finish the current IMGUI layout before switching scroll views.
        if (next != page)
        {
            ClickSound();
            page = next;
            GUI.FocusControl(null);
        }
    }

    private void DrawTasks()
    {
        GUI.Label(new Rect(28, 69, 780, 42), "First Day Tasks", heading);
        string delivery = coworkerTask != null ? coworkerTask.Objective : "Talk to Beth.";
        if (delivery == "Talk to your coworker.") delivery = "Talk to Beth.";
        string printer = printerTask != null ? printerTask.ProgressSummary : "Collect the papers by the printer.";
        bool inboxDone = workspaceShop != null && workspaceShop.InboxCompleted;
        bool deskDone = deskOrganizer != null && deskOrganizer.OrganizationCompleted;
        GUILayout.BeginArea(new Rect(28, 124, 784, 400));
        scrollPosition = GUILayout.BeginScrollView(scrollPosition, false, false);
        TaskRow("01", "Special Delivery", delivery, coworkerTask != null && coworkerTask.IsSpecialDeliveryComplete);
        TaskRow("02", "Printer Cleanup", printer, printer != null && printer.StartsWith("Complete!"));
        TaskRow("03", "Inbox Cleanup", inboxDone ? "Inbox cleared." : "Check your computer.",
            inboxDone);
        TaskRow("04", "Desk Organization", deskDone ? "Desk organized." :
            "Straighten your desk and close the drawer.", deskDone);
        TaskRow("05", "Cabinet Cleanup", cabinetTask != null ? cabinetTask.ProgressSummary :
            "Open the messy cabinet.", cabinetTask != null && cabinetTask.Completed);
        GUILayout.EndScrollView();
        GUILayout.EndArea();
    }

    private void TaskRow(string number, string title, string objective, bool done)
    {
        float h = Mathf.Max(70, 24 + body.CalcHeight(new GUIContent(objective), 459));
        Rect row = GUILayoutUtility.GetRect(0f, h, GUILayout.ExpandWidth(true));
        Fill(row, done ? new Color32(33, 79, 78, 255) : Card);
        if (done) Fill(new Rect(row.x, row.y, 4, h), Mint);
        GUI.Label(new Rect(row.x + 12, row.y, 58, h), done ? "Done" : number, small);
        GUI.Label(new Rect(row.x + 75, row.y, 191, h), title, small);
        GUI.Label(new Rect(row.x + 277, row.y, row.width - 295, h), objective, body);
        GUILayout.Space(8);
    }

    private void DrawStats()
    {
        GUI.Label(new Rect(28, 69, 784, 42), "Stats", heading);
        Fill(new Rect(28, 124, 784, 86), Card);
        GUI.Label(new Rect(48, 124, 310, 86), "Money balance", body);
        GUI.Label(new Rect(360, 124, 430, 86), workspaceShop != null
            ? $"${workspaceShop.Balance}" : "Unavailable", heading);
        GUI.Label(new Rect(28, 232, 784, 48), rapport != null
            ? $"Rapport Points: {rapport.Balance}" : "Rapport Points unavailable", heading);
        if (rapport != null && showMeterInMenu)
            rapport.DrawMeter(28, 288, 784, alpha: 1f, showLastAward: false);
        if (workspaceShop != null && !string.IsNullOrEmpty(workspaceShop.LatestNotification))
            GUI.Label(new Rect(28, 452, 784, 72), workspaceShop.LatestNotification, body);
    }

    private void DrawCatalog()
    {
        GUI.Label(new Rect(28, 69, 784, 42), "Buy Items", heading);
        GUILayout.BeginArea(new Rect(28, 124, 784, 400));
        catalogScroll = GUILayout.BeginScrollView(catalogScroll);
        if (workspaceShop != null)
            workspaceShop.DrawMainMenuCatalog(body, action);
        else
            GUILayout.Label("Assign Workspace Shop on GameMenu.", body);
        GUILayout.EndScrollView();
        GUILayout.EndArea();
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