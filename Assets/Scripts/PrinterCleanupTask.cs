using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

public class PrinterCleanupTask : MonoBehaviour, ICozySaveable
{
    [Serializable]
    private struct SaveState
    {
        public bool completed;
        public bool[] collected;
    }

    [Header("References")]
    [SerializeField] private Transform player;
    [SerializeField] private GameObject[] loosePapers;
    [SerializeField] private Transform deliveryPoint;
    [SerializeField] private GameObject completedStack;
    [Header("Rapport Reward")]
    [SerializeField] private CozyRapport rapport;
    [SerializeField, Min(1)] private int cleanupRapportReward = 10;

    [Header("Interaction")]
    [SerializeField, Min(0.1f)] private float interactionDistance = 1.2f;
    [Header("Paper Audio")]
    [SerializeField] private AudioSource paperAudioSource;
    [SerializeField] private AudioClip paperSound;
    [SerializeField, Range(0f, 1f)] private float paperVolume = 0.5f;

    private bool[] collected;
    private int collectedCount;
    private bool completed;
    private bool initialized;
    private int nearbyPaperIndex = -1;
    private PlayerPrototype playerMovement;
    private string pendingRestoreJson;

    public string SaveId => "printer-cleanup";

    public string ProgressSummary
    {
        get
        {
            if (!initialized) return "The printer broke again.";
            if (completed) return "Complete! All papers neatly stacked.";
            if (collectedCount == loosePapers.Length)
                return "All papers collected. Take them to the printer desk.";
            return $"Papers collected: {collectedCount}/{loosePapers.Length}";
        }
    }

    public bool IsAwaitingDelivery => isActiveAndEnabled && initialized &&
        !completed && collectedCount == loosePapers.Length;

    private bool CanInteract => initialized && player != null &&
        !CozyGameMenu.BlocksGameplay &&
        (playerMovement == null || playerMovement.isActiveAndEnabled);

    public CozyFocusHighlighter.Candidate GetFocusCandidate()
    {
        if (!isActiveAndEnabled || !CanInteract || completed) return default;
        nearbyPaperIndex = FindNearestPaper();
        if (nearbyPaperIndex >= 0)
        {
            GameObject paper = loosePapers[nearbyPaperIndex];
            return new CozyFocusHighlighter.Candidate(this, paper,
                HorizontalDistance(paper.transform.position), 20);
        }
        if (collectedCount == loosePapers.Length &&
            HorizontalDistance(deliveryPoint.position) <= interactionDistance)
            return new CozyFocusHighlighter.Candidate(this, null,
                HorizontalDistance(deliveryPoint.position), 20);
        return default;
    }

    private void OnEnable()
    {
        CozyFocusHighlighter.RegisterSource(this);
        CozySaveManager.Instance?.RegisterModule(this);
    }

    private void OnDisable()
    {
        CozyFocusHighlighter.UnregisterSource(this);
        CozySaveManager.Instance?.UnregisterModule(this);
    }

    public string CaptureStateJson()
    {
        bool[] snapshot = collected != null ? (bool[])collected.Clone() : Array.Empty<bool>();
        return JsonUtility.ToJson(new SaveState
        {
            completed = completed,
            collected = snapshot
        });
    }

    public void RestoreStateJson(string json)
    {
        if (!initialized)
        {
            pendingRestoreJson = json;
            return;
        }

        SaveState state = default;
        bool hasPayload = !string.IsNullOrWhiteSpace(json);
        if (hasPayload)
            state = JsonUtility.FromJson<SaveState>(json);

        bool fromRapport = rapport != null && rapport.HasAwardedTask(SaveId);
        if (state.completed || fromRapport)
        {
            ApplyCompletedState();
            return;
        }

        if (!hasPayload || state.collected == null || collected == null) return;

        collectedCount = 0;
        int count = Mathf.Min(state.collected.Length, collected.Length);
        for (int i = 0; i < count; i++)
        {
            collected[i] = state.collected[i];
            if (collected[i]) collectedCount++;
            if (loosePapers[i] != null)
                loosePapers[i].SetActive(!collected[i]);
        }
    }

    private void ApplyCompletedState()
    {
        completed = true;
        if (collected != null)
        {
            for (int i = 0; i < collected.Length; i++)
                collected[i] = true;
            collectedCount = collected.Length;
        }
        if (loosePapers != null)
        {
            foreach (GameObject paper in loosePapers)
                if (paper != null) paper.SetActive(false);
        }
        if (completedStack != null)
            completedStack.SetActive(true);
    }

    private void Start()
    {
        if (player == null || deliveryPoint == null || completedStack == null ||
            loosePapers == null || loosePapers.Length == 0)
        {
            Debug.LogError("PrinterCleanupTask: Assign Player, Loose Papers, Delivery Point, and Completed Stack.", this);
            enabled = false;
            return;
        }
        HashSet<GameObject> uniquePapers = new HashSet<GameObject>();
        foreach (GameObject paper in loosePapers)
        {
            if (paper == null || paper == completedStack || !uniquePapers.Add(paper))
            {
                Debug.LogError("PrinterCleanupTask: Assign each loose paper exactly once, not the final stack.", this);
                enabled = false;
                return;
            }
        }
        if (rapport == null)
            Debug.LogWarning("PrinterCleanupTask: Assign RapportSystem to the Rapport field to award points.", this);

        playerMovement = player.GetComponent<PlayerPrototype>();
        collected = new bool[loosePapers.Length];
        completedStack.SetActive(false);
        initialized = true;

        CozySaveManager.Instance?.RegisterModule(this);

        if (pendingRestoreJson != null || (rapport != null && rapport.HasAwardedTask(SaveId)))
        {
            string queued = pendingRestoreJson;
            pendingRestoreJson = null;
            RestoreStateJson(queued);
        }
    }

    private void Update()
    {
        nearbyPaperIndex = -1;
        if (!CanInteract || completed) return;
        nearbyPaperIndex = FindNearestPaper();
        Keyboard keyboard = Keyboard.current;
        if (keyboard == null || !CozyFocusHighlighter.TryInteract(this)) return;
        if (collectedCount < loosePapers.Length)
        {
            if (nearbyPaperIndex >= 0) CollectPaper(nearbyPaperIndex);
            return;
        }
        if (HorizontalDistance(deliveryPoint.position) <= interactionDistance)
        {
            completed = true;
            completedStack.SetActive(true);
            PlayPaperSound();

            // Award only on delivery, never while picking up individual sheets.
            // The shared Rapport system also prevents duplicate task rewards.
            if (rapport != null)
                rapport.TryAwardOnce("printer-cleanup", cleanupRapportReward,
                    "Printer cleanup complete!");
        }
    }

    private int FindNearestPaper()
    {
        int nearestIndex = -1;
        float nearestDistance = interactionDistance;
        for (int i = 0; i < loosePapers.Length; i++)
        {
            if (collected[i] || loosePapers[i] == null || !loosePapers[i].activeInHierarchy) continue;
            float distance = HorizontalDistance(loosePapers[i].transform.position);
            if (distance <= nearestDistance)
            {
                nearestDistance = distance;
                nearestIndex = i;
            }
        }
        return nearestIndex;
    }

    private float HorizontalDistance(Vector3 position)
    {
        Vector3 difference = player.position - position;
        difference.y = 0f;
        return difference.magnitude;
    }

    private void CollectPaper(int index)
    {
        if (collected[index]) return;
        collected[index] = true;
        collectedCount++;
        loosePapers[index].SetActive(false);
        PlayPaperSound();
        nearbyPaperIndex = -1;
    }

    private void PlayPaperSound()
    {
        if (paperAudioSource != null && paperSound != null)
            paperAudioSource.PlayOneShot(paperSound, paperVolume);
    }

    private void OnGUI()
    {
        if (!CanInteract || completed || !CozyFocusHighlighter.AllowsTask(this)) return;
        string prompt = "";
        if (collectedCount == loosePapers.Length &&
            HorizontalDistance(deliveryPoint.position) <= interactionDistance)
            prompt = "I: Place the paper stack";
        else if (nearbyPaperIndex >= 0) prompt = "I: Collect paper";
        if (string.IsNullOrEmpty(prompt)) return;

        Matrix4x4 previousMatrix = GUI.matrix;
        GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity,
            new Vector3(Screen.width / 1280f, Screen.height / 720f, 1f));
        CozyOverlayGUI.Draw(prompt, 600f, 620f);
        GUI.matrix = previousMatrix;
    }
}