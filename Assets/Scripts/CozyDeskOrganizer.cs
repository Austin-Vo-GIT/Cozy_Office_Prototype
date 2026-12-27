using System;
using UnityEngine;
using UnityEngine.InputSystem;

[DefaultExecutionOrder(100)]
public class CozyDeskOrganizer : MonoBehaviour, ICozySaveable
{
    [Serializable]
    private struct SaveState
    {
        public bool completionArmed;
        public bool organizationCompleted;
        public bool[] itemTidyStates;
    }

    [Header("Save System")]
    [SerializeField] private string saveId = "cozy_desk_organizer";

    [Header("References")]
    [SerializeField] private CozyDeskSeat deskSeat;
    [SerializeField] private Camera gameCamera;
    [SerializeField] private CozyDeskItem[] deskItems;
    [Header("Rapport Reward")]
    [SerializeField] private CozyRapport rapport;
    [SerializeField, Min(1)] private int organizationReward = 10;
    private bool completionArmed;
    private bool organizationCompleted;
    private CozySaveManager saveManager;

    public string SaveId => saveId;
    public bool OrganizationCompleted => organizationCompleted;

    [Header("Interaction")]
    [SerializeField, Min(0.1f)] private float interactionRange = 3f;
    private CozyDeskItem hoveredItem;

    public string CaptureStateJson()
    {
        bool[] tidyStates = null;
        if (deskItems != null && deskItems.Length > 0)
        {
            tidyStates = new bool[deskItems.Length];
            for (int i = 0; i < deskItems.Length; i++)
                tidyStates[i] = deskItems[i] != null && deskItems[i].IsTidy;
        }

        return JsonUtility.ToJson(new SaveState
        {
            completionArmed = completionArmed,
            organizationCompleted = organizationCompleted,
            itemTidyStates = tidyStates
        });
    }

    public void RestoreStateJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return;

        SaveState state = JsonUtility.FromJson<SaveState>(json);
        completionArmed = state.completionArmed;
        organizationCompleted = state.organizationCompleted;
        hoveredItem = null;
        if (deskItems == null || state.itemTidyStates == null) return;
        int count = Mathf.Min(deskItems.Length, state.itemTidyStates.Length);
        for (int i = 0; i < count; i++)
            if (deskItems[i] != null)
                deskItems[i].RestoreTidyState(state.itemTidyStates[i]);

        // A legacy award-triggered save could precede the completion flag.
        if (!organizationCompleted && rapport != null &&
            rapport.HasAwardedTask("desk-organization") && count == deskItems.Length &&
            count > 0 && System.Array.TrueForAll(deskItems, item => item != null && item.IsTidy))
            organizationCompleted = true;
    }

    // Resolve any click already made before the manager snapshots Rapport and items.
    public void PrepareForManualSave()
    {
        if (deskItems == null) return;
        foreach (CozyDeskItem item in deskItems)
            if (item != null) item.FinishPendingMove();
        CheckOrganizationCompletion();
    }

    private void Start()
    {
        if (deskSeat == null || gameCamera == null)
        {
            Debug.LogError("CozyDeskOrganizer: Assign Desk Seat and Game Camera.", this);
            enabled = false;
            return;
        }
        if (rapport == null)
            Debug.LogWarning("CozyDeskOrganizer: Assign Rapport to award points.", this);
        if (deskItems == null || deskItems.Length == 0)
            Debug.LogWarning("CozyDeskOrganizer: Add all desk items, including the drawer.", this);
        else
            foreach (CozyDeskItem item in deskItems)
                if (item == null)
                    Debug.LogWarning("CozyDeskOrganizer: A Desk Items entry is missing; completion is blocked.", this);

        // Register once after Awake. A temporary disable must not reload the desk.
        saveManager = CozySaveManager.Instance;
        if (saveManager != null) saveManager.RegisterModule(this);
    }

    private void LateUpdate()
    {
        CheckOrganizationCompletion();
        hoveredItem = null;
        CozyFocusHighlighter.SetDeskTarget(null);
        if (PlayerWorkspaceShop.PointerOverPurchasePanel()) return;
        if (CozyGameMenu.BlocksGameplay || !Application.isFocused ||
            deskSeat == null || !deskSeat.CanInteractWithDesk) return;
        Mouse mouse = Mouse.current;
        if (mouse == null || mouse.rightButton.isPressed) return;
        if (Cursor.lockState == CursorLockMode.Locked) return;
        Vector2 position = mouse.position.ReadValue();
        if (!gameCamera.pixelRect.Contains(position)) return;
        Ray ray = gameCamera.ScreenPointToRay(new Vector3(position.x, position.y, 0f));
        // Preserve the fix for the invisible player blocking the drawer.
        int mask = Physics.DefaultRaycastLayers & ~LayerMask.GetMask("Player");
        if (!Physics.Raycast(ray, out RaycastHit hit, interactionRange, mask,
            QueryTriggerInteraction.Ignore)) return;
        CozyDeskItem item = hit.collider.GetComponentInParent<CozyDeskItem>();
        if (item == null || !item.CanStraighten || !BelongsToThisDesk(item)) return;
        hoveredItem = item;
        if (mouse.leftButton.wasPressedThisFrame)
        {
            hoveredItem.Straighten();
            hoveredItem = null;
        }
        CozyFocusHighlighter.SetDeskTarget(hoveredItem != null ? hoveredItem.gameObject : null);
    }

    private void CheckOrganizationCompletion()
    {
        if (organizationCompleted || deskItems == null || deskItems.Length == 0) return;
        bool allTidy = true;
        foreach (CozyDeskItem item in deskItems)
        {
            // Missing or inactive unfinished items must never count as completed.
            if (item == null) return;
            if (!item.IsTidy) allTidy = false;
        }
        if (!allTidy)
        {
            completionArmed = true;
            return;
        }
        // An already tidy desk at scene startup does not give free points.
        if (!completionArmed || rapport == null || !rapport.isActiveAndEnabled) return;
        rapport.TryAwardOnce("desk-organization", organizationReward, "Desk organized!");
        organizationCompleted = true;
    }

    private bool BelongsToThisDesk(CozyDeskItem item)
    {
        if (deskItems == null) return false;
        foreach (CozyDeskItem deskItem in deskItems)
            if (deskItem == item) return true;
        return false;
    }

    private void OnDisable() { hoveredItem = null; }

    private void OnDestroy()
    {
        if (saveManager != null) saveManager.UnregisterModule(this);
    }

    private void OnGUI()
    {
        if (CozyGameMenu.BlocksGameplay || hoveredItem == null ||
            !hoveredItem.CanStraighten || deskSeat == null || !deskSeat.CanInteractWithDesk) return;
        Matrix4x4 previousMatrix = GUI.matrix;
        GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity,
            new Vector3(Screen.width / 1280f, Screen.height / 720f, 1f));
        string text = "Click to " + hoveredItem.ActionText.ToLowerInvariant()
            + "\n" + hoveredItem.ItemName;
        CozyOverlayGUI.Draw(text, 420f, 550f);
        GUI.matrix = previousMatrix;
    }
}
