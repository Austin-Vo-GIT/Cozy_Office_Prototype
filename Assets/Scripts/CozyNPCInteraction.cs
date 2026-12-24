using System;
using UnityEngine;
using UnityEngine.InputSystem;

public class CozyNPCInteraction : MonoBehaviour, ICozySaveable
{
    [Serializable]
    private struct SaveState
    {
        public TaskStage stage;
        public bool rewardGranted;
        public bool hasHelpedNPC;
    }

    [Header("Save System")]
    [SerializeField] private string saveId = "cozy_npc_paperwork";
    [SerializeField] private bool saveOnStateChange = true;

    [Header("Dialogue Portrait")]
    [SerializeField] private Texture2D dialoguePortrait;

    [Header("Paperwork Audio")]
    [SerializeField] private AudioSource paperworkAudioSource;
    [SerializeField] private AudioClip paperworkSound;
    [SerializeField, Range(0f, 1f)] private float paperworkVolume = 0.5f;

    [Header("References")]
    [SerializeField] private Transform player;
    [SerializeField] private GameObject paperwork;
    [SerializeField] private Transform deliveryPoint;
    [SerializeField] private GameObject deliveredPaperwork;
    [SerializeField] private PlayerWorkspaceShop workspaceShop;

    [Header("Conversation")]
    [SerializeField] private string coworkerName = "Coworker";
    [TextArea(3, 6)]
    [SerializeField]
    private string dialogue =
        "Could you take this paperwork to the manager's office? " +
        "I emailed it already, but apparently it feels more official on paper.";

    [Header("Interaction")]
    [SerializeField, Min(0.1f)] private float interactionDistance = 1.5f;

    private enum TaskStage { NotStarted, CollectPaperwork, DeliverPaperwork, Completed }
    private TaskStage stage = TaskStage.NotStarted;
    private bool rewardGranted;
    private bool hasHelpedNPC;
    private bool dialogueOpen;
    private bool isRestoring;
    private string pendingRestoreJson;
    private bool referencesValidated;

    public string SaveId => saveId;
    public string Objective => GetObjective();
    public bool HasHelpedNPC => hasHelpedNPC || stage == TaskStage.Completed;
    public bool IsSpecialDeliveryComplete => stage == TaskStage.Completed;
    public bool IsAwaitingPickup => isActiveAndEnabled &&
        stage == TaskStage.CollectPaperwork &&
        paperwork != null && paperwork.activeInHierarchy;
    public bool IsAwaitingDelivery => isActiveAndEnabled &&
        stage == TaskStage.DeliverPaperwork;

    public string CaptureStateJson()
    {
        return JsonUtility.ToJson(new SaveState
        {
            stage = stage,
            rewardGranted = rewardGranted,
            hasHelpedNPC = HasHelpedNPC
        });
    }

    public void RestoreStateJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return;

        if (!referencesValidated)
        {
            pendingRestoreJson = json;
            return;
        }

        isRestoring = true;
        try
        {
            SaveState state = JsonUtility.FromJson<SaveState>(json);
            stage = state.stage;
            rewardGranted = state.rewardGranted;
            hasHelpedNPC = state.hasHelpedNPC || stage == TaskStage.Completed;

            if (hasHelpedNPC && stage != TaskStage.Completed)
                stage = TaskStage.Completed;

            dialogueOpen = false;
            ApplyStageVisuals();

            // Recover a reward if the game closed during the audio delay after delivery.
            if (stage == TaskStage.Completed && !rewardGranted && workspaceShop != null)
            {
                rewardGranted = true;
                workspaceShop.GrantTaskReward();
            }
        }
        finally
        {
            isRestoring = false;
        }
    }

    private void ApplyStageVisuals()
    {
        if (paperwork != null)
            paperwork.SetActive(stage == TaskStage.CollectPaperwork);

        if (deliveredPaperwork != null)
            deliveredPaperwork.SetActive(stage == TaskStage.Completed);
    }

    private void TriggerSaveIfEnabled()
    {
        if (!isRestoring && saveOnStateChange && CozySaveManager.Instance != null)
            CozySaveManager.Instance.SaveAll();
    }

    public CozyFocusHighlighter.Candidate GetFocusCandidate()
    {
        if (!isActiveAndEnabled || player == null || CozyGameMenu.BlocksGameplay)
            return default;
        PlayerPrototype movement = player.GetComponent<PlayerPrototype>();
        if (movement != null && !movement.isActiveAndEnabled) return default;
        if (dialogueOpen && IsNear(transform))
            return new CozyFocusHighlighter.Candidate(this, null, 0f, 100);
        if (stage == TaskStage.CollectPaperwork && paperwork != null
            && paperwork.activeInHierarchy && IsNear(paperwork.transform))
            return new CozyFocusHighlighter.Candidate(this, paperwork,
                Vector3.Distance(player.position, paperwork.transform.position), 20);
        if (stage == TaskStage.DeliverPaperwork && IsNear(deliveryPoint))
            return new CozyFocusHighlighter.Candidate(this, null,
                Vector3.Distance(player.position, deliveryPoint.position), 20);
        if (IsNear(transform))
            return new CozyFocusHighlighter.Candidate(this, null,
                Vector3.Distance(player.position, transform.position), 10);
        return default;
    }

    private void OnEnable()
    {
        CozyFocusHighlighter.RegisterSource(this);
        if (CozySaveManager.Instance != null)
            CozySaveManager.Instance.RegisterModule(this);
    }

    private void Start()
    {
        if (player == null || paperwork == null || deliveryPoint == null)
        {
            Debug.LogError("CozyNPCInteraction: Assign Player, Paperwork, and Delivery Point.", this);
            enabled = false;
            return;
        }

        referencesValidated = true;

        // Ensure registration even if CozySaveManager initialized after OnEnable.
        if (CozySaveManager.Instance != null)
            CozySaveManager.Instance.RegisterModule(this);

        if (!string.IsNullOrWhiteSpace(pendingRestoreJson))
        {
            string queued = pendingRestoreJson;
            pendingRestoreJson = null;
            RestoreStateJson(queued);
        }
    }

    private bool IsNear(Transform point)
    {
        return player != null && point != null &&
            Vector3.Distance(player.position, point.position) <= interactionDistance;
    }

    private void PlayPaperworkSound()
    {
        if (paperworkAudioSource != null && paperworkSound != null)
            paperworkAudioSource.PlayOneShot(paperworkSound, paperworkVolume);
    }

    private System.Collections.IEnumerator GrantDeliveryRewardAfterPaperSound()
    {
        float delay = 0f;
        if (paperworkAudioSource != null &&
            paperworkAudioSource.isActiveAndEnabled && paperworkSound != null)
        {
            float pitch = Mathf.Max(0.01f, Mathf.Abs(paperworkAudioSource.pitch));
            delay = paperworkSound.length / pitch + 0.15f;
        }
        if (delay > 0f) yield return new WaitForSeconds(delay);
        if (!rewardGranted && workspaceShop != null)
        {
            rewardGranted = true;
            workspaceShop.GrantTaskReward();
            TriggerSaveIfEnabled();
        }
    }

    private void Update()
    {
        if (CozyGameMenu.BlocksGameplay || !Application.isFocused || player == null) return;
        if (dialogueOpen && !IsNear(transform)) dialogueOpen = false;
        Keyboard keyboard = Keyboard.current;
        if (keyboard == null) return;
        if (keyboard.escapeKey.wasPressedThisFrame)
        {
            dialogueOpen = false;
            return;
        }
        if (!CozyFocusHighlighter.TryInteract(this)) return;
        if (dialogueOpen)
        {
            if (stage == TaskStage.NotStarted)
            {
                stage = TaskStage.CollectPaperwork;
                ApplyStageVisuals();
                TriggerSaveIfEnabled();
            }
            dialogueOpen = false;
            return;
        }
        if (stage == TaskStage.CollectPaperwork &&
            paperwork != null && paperwork.activeInHierarchy && IsNear(paperwork.transform))
        {
            paperwork.SetActive(false);
            PlayPaperworkSound();
            stage = TaskStage.DeliverPaperwork;
            TriggerSaveIfEnabled();
            return;
        }
        if (stage == TaskStage.DeliverPaperwork && IsNear(deliveryPoint))
        {
            stage = TaskStage.Completed;
            hasHelpedNPC = true;
            PlayPaperworkSound();
            if (deliveredPaperwork != null) deliveredPaperwork.SetActive(true);
            TriggerSaveIfEnabled();
            StartCoroutine(GrantDeliveryRewardAfterPaperSound());
            return;
        }
        if (IsNear(transform)) dialogueOpen = true;
    }

    private string GetObjective()
    {
        switch (stage)
        {
            case TaskStage.CollectPaperwork:
                return "Pick up the paperwork from your coworker's desk.";
            case TaskStage.DeliverPaperwork:
                return "Deliver the paperwork to the manager's office.";
            case TaskStage.Completed:
                return "Task complete: Paperwork delivered!";
            default: return "Talk to your coworker.";
        }
    }

    private string GetDialogue()
    {
        switch (stage)
        {
            case TaskStage.CollectPaperwork:
                return "The paperwork is on my desk. Try not to read it. I certainly didn't.";
            case TaskStage.DeliverPaperwork:
                return "Take it to the manager's desk. Congratulations on becoming our email attachment.";
            case TaskStage.Completed:
                return "Thanks! You've mastered our \"paperless\" workflow.";
            default: return dialogue;
        }
    }

    private string GetPrompt()
    {
        if (stage == TaskStage.CollectPaperwork &&
            paperwork != null && paperwork.activeInHierarchy && IsNear(paperwork.transform))
            return "I: Pick up paperwork";
        if (stage == TaskStage.DeliverPaperwork && IsNear(deliveryPoint))
            return "I: Deliver paperwork";
        if (IsNear(transform)) return "I: Talk";
        return "";
    }

    private void OnGUI()
    {
        if (CozyGameMenu.BlocksGameplay || player == null ||
            !CozyFocusHighlighter.AllowsTask(this)) return;
        Matrix4x4 previousMatrix = GUI.matrix;
        GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity,
            new Vector3(Screen.width / 1280f, Screen.height / 720f, 1f));
        if (dialogueOpen)
        {
            string instructions = stage == TaskStage.NotStarted
                ? "I: Accept task     Esc: Not now" : "I or Esc: Close";
            string text = coworkerName + "\n\n" + GetDialogue()
                + "\n\n" + instructions;
            CozyDialoguePortrait.Draw(text, dialoguePortrait);
        }
        else
        {
            CozyOverlayGUI.Draw(GetPrompt(), 600f, 700f);
        }
        GUI.matrix = previousMatrix;
    }

    private void OnDisable()
    {
        CozyFocusHighlighter.UnregisterSource(this);
        if (CozySaveManager.Instance != null)
            CozySaveManager.Instance.UnregisterModule(this);
        dialogueOpen = false;
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(transform.position, interactionDistance);
    }
}