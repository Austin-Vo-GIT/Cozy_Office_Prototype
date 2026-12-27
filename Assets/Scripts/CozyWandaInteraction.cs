using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;

[DisallowMultipleComponent]
public class CozyWandaInteraction : MonoBehaviour, ICozySaveable
{
    [Header("Dialogue Portrait")]
    [SerializeField] private Texture2D dialoguePortrait;

    [Header("References")]
    [SerializeField] private PlayerPrototype playerMovement;
    [Tooltip("Optional marker at Wanda's feet. Defaults to this object's position.")]
    [SerializeField] private Transform interactionPoint;

    [Header("Interaction")]
    [SerializeField, Min(0.1f)] private float interactionDistance = 1.5f;
    [SerializeField] private string speakerName = "Wanda";

    [Header("Introduction - I advances one page")]
    [TextArea(2, 5)]
    [SerializeField] private string[] introduction =
    {
        "New here? Quick tip: the best presentation ideas happen in the break area. Preferably seated. With your work very far away.",
        "I once stared at that wall for twenty minutes and came up with our entire quarterly strategy. Management called it visionary. I was trying to remember if I owned a toaster.",
        "Take a chair or the couch and let your mind wander. Around here we call it a daydream. On the timesheet, it's 'early-stage concept development.'",
        "You get one daydream each workday. Those little adventures earn Creativity Points, which you'll spend on presentation options at team meetings. Apparently imagination needs a budget now.",
        "More elaborate presentations earn more Rapport. Enough Rapport puts you in line for a promotion. Start with the couch. It's the only career ladder in here with cushions."
    };

    [TextArea(2, 5)]
    [SerializeField] private string repeatDialogue =
        "Remember: one daydream each workday. If anyone asks why you're sitting down, say you're developing a presentation. If they ask for details, look thoughtfully at the ceiling.";

    [Header("Optional Unlock Sound")]
    [SerializeField] private AudioSource unlockAudioSource;
    [SerializeField] private AudioClip unlockSound;
    [SerializeField, Range(0f, 1f)] private float unlockVolume = 0.4f;

    [Header("Future Lounge Integration")]
    [Tooltip("Invoked once after the final introduction page is acknowledged. Leave empty for now.")]
    [SerializeField] private UnityEvent onDaydreamingUnlocked = new UnityEvent();

    [Header("Runtime Status - read only during play")]
    [SerializeField] private bool daydreamingUnlocked;
    public bool DaydreamingUnlocked => daydreamingUnlocked;
    public bool IsConversationOpen => dialogueOpen;

    private bool dialogueOpen;
    private bool showingIntroduction;
    private int pageIndex;
    private float popupRemaining;
    private const float PopupDuration = 5f;
    private const float FadeDuration = 2f;
    private Transform InteractionPoint => interactionPoint != null ? interactionPoint : transform;

    private void Awake()
    {
        // Start registers with the manager after Awake has initialized the scene.
        daydreamingUnlocked = false;
        if (playerMovement == null)
        {
            Debug.LogError("CozyWandaInteraction: Assign Player Movement on Wanda.", this);
            enabled = false;
        }
    }

    [System.Serializable]
    private class WandaState
    {
        public bool daydreamingUnlocked;
    }

    public string SaveId => "wanda-daydreaming";
    private CozySaveManager saveManager;

    // Stay registered through temporary disables. Re-enabling must not
    // reapply an older save over a conversation completed this session.
    private void Start()
    {
        saveManager = CozySaveManager.Instance;
        if (saveManager != null)
            saveManager.RegisterModule(this);
        else
            Debug.LogWarning("Wanda could not find the scene's CozySaveManager.", this);
    }

    private void OnDestroy()
    {
        if (saveManager != null)
            saveManager.UnregisterModule(this);
    }

    public string CaptureStateJson()
    {
        return JsonUtility.ToJson(new WandaState
        {
            daydreamingUnlocked = this.daydreamingUnlocked
        });
    }

    public void RestoreStateJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return;
        WandaState state = JsonUtility.FromJson<WandaState>(json);
        if (state == null) return;
        CloseDialogue();
        showingIntroduction = false;
        popupRemaining = 0f;
        daydreamingUnlocked = state.daydreamingUnlocked;
    }

    private void OnEnable() { CozyFocusHighlighter.RegisterSource(this); }

    private bool CanTalk()
    {
        return playerMovement != null && playerMovement.isActiveAndEnabled &&
            Vector3.Distance(playerMovement.transform.position, InteractionPoint.position)
            <= interactionDistance;
    }

    public CozyFocusHighlighter.Candidate GetFocusCandidate()
    {
        if (!isActiveAndEnabled || CozyGameMenu.BlocksGameplay || !CanTalk())
            return default;
        // NPC conversations use a prompt; no mesh outline is required on Wanda's rig.
        return new CozyFocusHighlighter.Candidate(this, null,
            Vector3.Distance(playerMovement.transform.position, InteractionPoint.position),
            dialogueOpen ? 100 : 10);
    }

    private void Update()
    {
        if (CozyGameMenu.BlocksGameplay || !Application.isFocused) return;
        if (!CanTalk()) CloseDialogue();
        popupRemaining = Mathf.Max(0f, popupRemaining - Time.unscaledDeltaTime);
        Keyboard keyboard = Keyboard.current;
        if (keyboard == null) return;

        if (dialogueOpen && keyboard.escapeKey.wasPressedThisFrame)
        {
            CloseDialogue();
            return;
        }
        if (!CozyFocusHighlighter.TryInteract(this)) return;

        if (!dialogueOpen)
        {
            showingIntroduction = !daydreamingUnlocked;
            pageIndex = 0;
            dialogueOpen = true;
            return;
        }
        if (!showingIntroduction)
        {
            CloseDialogue();
            return;
        }
        if (introduction != null && pageIndex + 1 < introduction.Length)
        {
            pageIndex++;
            return;
        }

        CloseDialogue();
        if (daydreamingUnlocked) return;
        daydreamingUnlocked = true;
        popupRemaining = PopupDuration;
        if (unlockAudioSource != null && unlockAudioSource.isActiveAndEnabled && unlockSound != null)
            unlockAudioSource.PlayOneShot(unlockSound, unlockVolume);
        onDaydreamingUnlocked.Invoke();
    }

    private void CloseDialogue()
    {
        dialogueOpen = false;
        pageIndex = 0;
    }

    private void OnGUI()
    {
        if (CozyGameMenu.BlocksGameplay || !Application.isFocused) return;
        Matrix4x4 previousMatrix = GUI.matrix;
        Color previousColor = GUI.color;
        try
        {
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity,
                new Vector3(Screen.width / 1280f, Screen.height / 720f, 1f));

            if (CozyFocusHighlighter.AllowsTask(this))
            {
                if (dialogueOpen)
                {
                    bool hasPages = introduction != null && introduction.Length > 0;
                    string line = showingIntroduction
                        ? (hasPages ? introduction[Mathf.Clamp(pageIndex, 0, introduction.Length - 1)]
                            : "Take a seat in the break area sometime. Great ideas need somewhere comfortable to land.")
                        : repeatDialogue;
                    bool lastPage = !hasPages || pageIndex >= introduction.Length - 1;
                    string command = !showingIntroduction ? "I or Esc: Close"
                        : lastPage ? "I: Finish conversation     Esc: Not now"
                        : "I: Continue     Esc: Not now";
                    string heading = speakerName;
                    if (showingIntroduction && hasPages)
                        heading += "  (" + (pageIndex + 1) + "/" + introduction.Length + ")";
                    CozyDialoguePortrait.Draw(heading + "\n\n" + line + "\n\n" + command, dialoguePortrait);
                }
                else CozyOverlayGUI.Draw("I: Talk to " + speakerName, 600f, 700f);
            }

            if (popupRemaining > 0f)
            {
                GUI.color = new Color(previousColor.r, previousColor.g, previousColor.b,
                    previousColor.a * Mathf.Clamp01(popupRemaining / FadeDuration));
                GUIStyle style = new GUIStyle(GUI.skin.box)
                {
                    fontSize = 22, alignment = TextAnchor.MiddleLeft, wordWrap = true,
                    padding = new RectOffset(16, 16, 12, 12)
                };
                string text = "Daydreaming unlocked!\nWanda's advice: inspiration starts with a seat.";
                float height = style.CalcHeight(new GUIContent(text), 440f);
                GUI.Box(new Rect(20f, 20f, 440f, height), text, style);
            }
        }
        finally
        {
            GUI.matrix = previousMatrix;
            GUI.color = previousColor;
        }
    }

    private void OnDisable()
    {
        CozyFocusHighlighter.UnregisterSource(this);
        CloseDialogue();
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(InteractionPoint.position, interactionDistance);
    }
}
