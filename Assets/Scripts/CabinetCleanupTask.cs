using System;
using UnityEngine;
using UnityEngine.InputSystem;

public class CabinetCleanupTask : MonoBehaviour, ICozySaveable
{
    [Serializable]
    private struct SaveState
    {
        public bool completed;
        public int collectedCount;
        public bool c0;
        public bool c1;
        public bool c2;
    }

    [Serializable]
    public class CabinetDoor
    {
        public Transform hinge;
        public Vector3 closedLocalEuler;
        public Vector3 openLocalEuler;
        [NonSerialized] public Quaternion startRotation;
    }

    [Header("References")]
    [SerializeField] private PlayerPrototype playerMovement;
    [SerializeField] private Transform interactionPoint;
    [SerializeField] private GameObject cabinetHighlight;
    [SerializeField] private CozyRapport rapport;
    [SerializeField] private GameObject[] messObjects;
    [SerializeField] private GameObject[] cleanObjects;
    [SerializeField] private Collider interactTrigger;

    [Header("Doors - assign two hinge transforms")]
    [SerializeField] private CabinetDoor[] doors = new CabinetDoor[2];
    [SerializeField, Min(0.1f)] private float swingDuration = 0.8f;

    [Header("Binders - exactly three messy originals")]
    [SerializeField] private GameObject[] messyBinders = new GameObject[3];
    [Tooltip("Parent of three neatly arranged binder copies on the top shelf.")]
    [SerializeField] private GameObject organizedBinders;

    [Header("Interaction and Reward")]
    [SerializeField, Min(0.1f)] private float interactionDistance = 1.5f;
    [SerializeField, Min(1)] private int rapportReward = 10;

    [Header("Audio")]
    [SerializeField] private AudioSource cabinetAudioSource;
    [SerializeField] private AudioClip openSound;
    [SerializeField] private AudioClip closeSound;
    [SerializeField] private AudioClip placementSound;
    [SerializeField, Range(0f, 1f)] private float soundVolume = 0.4f;

    [Header("Binder Pickup Audio")]
    [SerializeField] private AudioClip binderPickupSound;
    [SerializeField, Range(0f, 1f)] private float binderPickupVolume = 0.4f;

    [Header("Cabinet POV")]
    [SerializeField] private Camera gameCamera;
    [SerializeField] private Transform cabinetViewPoint;
    [Tooltip("Center of the top shelf at the front lip. Keep outside OrganizedBinders.")]
    [SerializeField] private Transform shelfSpot;
    [SerializeField, Range(30, 90)] private float cabinetFov = 60;
    [SerializeField, Min(.1f)] private float transitionDuration = .65f;
    [SerializeField] private Vector2 shelfClickSize = new Vector2(.68f, .38f);

    [Header("Right mouse look")]
    [SerializeField] private float mouseSensitivity = .12f;
    [SerializeField] private float horizontalLookLimit = 70;
    [SerializeField] private float lookUpLimit = 30;
    [SerializeField] private float lookDownLimit = 45;
    [SerializeField] private bool invertMouseY;
    [SerializeField] private float cameraTransitionSpeed = 8;

#if UNITY_EDITOR
    [ContextMenu("Copy look settings from desk")]
    private void CopyDesk()
    {
        if (Application.isPlaying) return;
        var desk = UnityEngine.Object.FindAnyObjectByType<CozyDeskSeat>();
        if (!desk) { Debug.LogWarning("No active desk in this scene.", this); return; }
        var source = new UnityEditor.SerializedObject(desk);
        var dest = new UnityEditor.SerializedObject(this);
        foreach (string key in new[]{"mouseSensitivity","horizontalLookLimit","lookUpLimit",
                                     "lookDownLimit","invertMouseY","cameraTransitionSpeed"})
        {
            var field = source.FindProperty(key);
            if (field != null) dest.CopyFromSerializedProperty(field);
        }
        dest.ApplyModifiedProperties();
    }
#endif

    private enum View { Office, Entering, Inside, Returning }
    private View view;
    private CozyCameraFollow follow;
    private Rigidbody body;
    private Renderer[] renderers;
    private bool[] visibility;
    private bool wasKinematic, wasFollowing, wasVisible, looking;
    private CursorLockMode wasLocked;
    private Vector3 officePos, startPos;
    private Quaternion officeRot, startRot;
    private float officeFov, officeClip, startFov, elapsed, yaw, pitch;
    private int hovered = -1;
    private bool overShelf;
    private readonly MeshFilter[][] meshes = new MeshFilter[3][];
    public Transform ShelfSpot => shelfSpot;
    public bool ShowShelfArrow => isActiveAndEnabled && view == View.Inside && stage == Stage.ReadyToPlace;

    private enum Stage { NotStarted, Opening, Collecting, ReadyToPlace, ReadyToClose, Closing, Completed }
    private Stage stage;
    private readonly bool[] collected = new bool[3];
    private int collectedCount;
    private float swingElapsed;
    private bool initialized;
    private bool rewardHandled;
    private string pendingRestoreJson;

    public string SaveId => "cabinet-cleanup";
    public bool Completed => stage == Stage.Completed;
    public string ProgressSummary
    {
        get
        {
            switch (stage)
            {
                case Stage.Opening: return "Opening the cabinet.";
                case Stage.Collecting: return $"Binders collected: {collectedCount}/3.";
                case Stage.ReadyToPlace: return "Place all three binders on the top shelf.";
                case Stage.ReadyToClose: return "Close the cabinet doors to finish.";
                case Stage.Closing: return "Closing the cabinet.";
                case Stage.Completed: return "Complete! Cabinet organized.";
                default: return "Open the messy cabinet.";
            }
        }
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
        if (view != View.Office) Restore();
    }

    public string CaptureStateJson()
    {
        return JsonUtility.ToJson(new SaveState
        {
            completed = Completed,
            collectedCount = collectedCount,
            c0 = collected[0],
            c1 = collected[1],
            c2 = collected[2]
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

        if (!hasPayload) return;

        collected[0] = state.c0;
        collected[1] = state.c1;
        collected[2] = state.c2;
        collectedCount = (collected[0] ? 1 : 0) + (collected[1] ? 1 : 0) + (collected[2] ? 1 : 0);

        for (int i = 0; i < messyBinders.Length; i++)
            if (messyBinders[i] != null) messyBinders[i].SetActive(!collected[i]);

        if (collectedCount >= 3)
        {
            if (organizedBinders != null) organizedBinders.SetActive(true);
            stage = Stage.ReadyToClose;
        }
        else if (collectedCount > 0)
        {
            stage = Stage.Collecting;
        }
    }

    private void ApplyCompletedState()
    {
        stage = Stage.Completed;
        rewardHandled = true;
        collected[0] = collected[1] = collected[2] = true;
        collectedCount = 3;

        if (interactTrigger != null) interactTrigger.enabled = false;
        if (messObjects != null)
            foreach (GameObject go in messObjects) if (go != null) go.SetActive(false);
        if (cleanObjects != null)
            foreach (GameObject go in cleanObjects) if (go != null) go.SetActive(true);

        if (messyBinders != null)
            foreach (GameObject binder in messyBinders) if (binder != null) binder.SetActive(false);
        if (organizedBinders != null) organizedBinders.SetActive(true);

        if (doors != null)
        {
            foreach (CabinetDoor door in doors)
                if (door != null && door.hinge != null)
                    door.hinge.localRotation = Quaternion.Euler(door.closedLocalEuler);
        }
    }

    private void Start()
    {
        CozySaveManager.Instance?.RegisterModule(this);

        bool valid = playerMovement != null && interactionPoint != null &&
            organizedBinders != null && rapport != null &&
            doors != null && doors.Length == 2 &&
            messyBinders != null && messyBinders.Length == 3;
        if (valid)
        {
            foreach (CabinetDoor door in doors)
                if (door == null || door.hinge == null) valid = false;
            for (int i = 0; i < messyBinders.Length; i++)
            {
                GameObject binder = messyBinders[i];
                if (binder == null || !binder.activeInHierarchy ||
                    binder == organizedBinders ||
                    (binder != null && organizedBinders.transform.IsChildOf(binder.transform)) ||
                    (binder != null && binder.transform.IsChildOf(organizedBinders.transform)))
                    valid = false;
                for (int j = 0; j < i; j++)
                    if (binder == messyBinders[j]) valid = false;
            }
            if (transform.IsChildOf(organizedBinders.transform)) valid = false;
            if (doors[0] != null && doors[1] != null && doors[0].hinge == doors[1].hinge)
                valid = false;
        }
        if (!valid)
        {
            Debug.LogError("CabinetCleanupTask: Assign Player Movement, Interaction Point, Rapport, two distinct hinges, three distinct active messy binders, and a separate organized-binder group.", this);
            enabled = false;
            return;
        }
        if (!gameCamera) gameCamera = Camera.main;
        follow = gameCamera ? gameCamera.GetComponent<CozyCameraFollow>() : null;
        body = playerMovement.GetComponent<Rigidbody>();
        if (!follow || !body || !cabinetViewPoint || !shelfSpot ||
            !shelfSpot.gameObject.activeInHierarchy || cabinetViewPoint.IsChildOf(gameCamera.transform))
        {
            Debug.LogError("Cabinet needs Reference Camera with CozyCameraFollow, player Rigidbody, independent Cabinet View Point and active Shelf Spot.", this);
            enabled = false;
            return;
        }
        for (int i = 0; i < 3; ++i)
        {
            meshes[i] = messyBinders[i].GetComponentsInChildren<MeshFilter>(true);
            if (meshes[i].Length == 0)
            {
                Debug.LogError("No binder mesh found.", messyBinders[i]);
                enabled = false;
                return;
            }
        }
        organizedBinders.SetActive(false);
        // Deliberately leave both hinges in their authored starting poses.
        initialized = true;

        if (pendingRestoreJson != null || (rapport != null && rapport.HasAwardedTask(SaveId)))
        {
            string queued = pendingRestoreJson;
            pendingRestoreJson = null;
            RestoreStateJson(queued);
        }
    }

    [ContextMenu("Capture Current Door Rotations As CLOSED")]
    private void CaptureClosed()
    {
        if (Application.isPlaying || doors == null) return;
#if UNITY_EDITOR
        UnityEditor.Undo.RecordObject(this, "Capture closed cabinet doors");
#endif
        foreach (CabinetDoor door in doors)
            if (door != null && door.hinge != null)
                door.closedLocalEuler = door.hinge.localEulerAngles;
#if UNITY_EDITOR
        UnityEditor.EditorUtility.SetDirty(this);
#endif
    }

    [ContextMenu("Capture Current Door Rotations As OPEN")]
    private void CaptureOpen()
    {
        if (Application.isPlaying || doors == null) return;
#if UNITY_EDITOR
        UnityEditor.Undo.RecordObject(this, "Capture open cabinet doors");
#endif
        foreach (CabinetDoor door in doors)
            if (door != null && door.hinge != null)
                door.openLocalEuler = door.hinge.localEulerAngles;
#if UNITY_EDITOR
        UnityEditor.EditorUtility.SetDirty(this);
#endif
    }

    private bool CanInteract => initialized && isActiveAndEnabled &&
        playerMovement != null && playerMovement.isActiveAndEnabled &&
        !CozyGameMenu.BlocksGameplay && Application.isFocused &&
        stage != Stage.Opening && stage != Stage.Closing && !Completed;

    private float DistanceTo(Vector3 point)
    {
        Vector3 delta = playerMovement.transform.position - point;
        if (Mathf.Abs(delta.y) > 2.5f) return float.PositiveInfinity;
        delta.y = 0f;
        return delta.magnitude;
    }

    public CozyFocusHighlighter.Candidate GetFocusCandidate()
    {
        if (!initialized || !isActiveAndEnabled || CozyGameMenu.BlocksGameplay ||
            !Application.isFocused) return default;
        if (view != View.Office)
            return new CozyFocusHighlighter.Candidate(this,
                hovered >= 0 ? messyBinders[hovered] : null, 0f, 300);
        if (!CanInteract) return default;
        float d = DistanceTo(interactionPoint.position);
        if (d > interactionDistance) return default;
        return new CozyFocusHighlighter.Candidate(this, cabinetHighlight, d, 20);
    }

    private void Enter()
    {
        Transform cam = gameCamera.transform;
        officePos = cam.position;
        officeRot = cam.rotation;
        officeClip = gameCamera.nearClipPlane;
        officeFov = gameCamera.fieldOfView;
        wasVisible = Cursor.visible;
        wasLocked = Cursor.lockState;
        wasFollowing = follow.enabled;
        wasKinematic = body.isKinematic;
        follow.enabled = false;
        playerMovement.enabled = false;
        if (!wasKinematic)
        {
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.isKinematic = true;
        }
        renderers = playerMovement.GetComponentsInChildren<Renderer>(true);
        visibility = new bool[renderers.Length];
        for (int i = 0; i < renderers.Length; ++i)
        {
            visibility[i] = renderers[i].enabled;
            renderers[i].enabled = false;
        }
        yaw = pitch = 0;
        SetLook(false);
        StartTransition(View.Entering);
        if (stage == Stage.NotStarted) BeginSwing(true);
    }

    private void SetLook(bool active)
    {
        looking = active;
        Cursor.lockState = active ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !active;
    }

    private void StartTransition(View next)
    {
        view = next;
        elapsed = 0;
        startPos = gameCamera.transform.position;
        startRot = gameCamera.transform.rotation;
        startFov = gameCamera.fieldOfView;
        hovered = -1;
        overShelf = false;
        SetLook(false);
    }

    private void Restore()
    {
        view = View.Office;
        hovered = -1;
        overShelf = looking = false;
        if (gameCamera)
        {
            gameCamera.transform.SetPositionAndRotation(officePos, officeRot);
            gameCamera.fieldOfView = officeFov;
            gameCamera.nearClipPlane = officeClip;
        }
        for (int i = 0; i < renderers.Length; ++i)
            if (renderers[i]) renderers[i].enabled = visibility[i];
        if (body) body.isKinematic = wasKinematic;
        if (playerMovement) playerMovement.enabled = true;
        if (follow) follow.enabled = wasFollowing;
        Cursor.lockState = wasLocked;
        Cursor.visible = wasVisible;
    }

    private void Update()
    {
        if (!initialized) return;
        if (CozyGameMenu.BlocksGameplay || !Application.isFocused)
        {
            if (view != View.Office && looking) SetLook(false);
            hovered = -1;
            overShelf = false;
            return;
        }
        if (stage == Stage.Opening || stage == Stage.Closing) AnimateDoors();
        if (Completed && !rewardHandled && rapport && rapport.isActiveAndEnabled)
        {
            rewardHandled = true;
            rapport.TryAwardOnce("cabinet-cleanup", rapportReward, "Cabinet organized!");
        }
        if (view == View.Office)
        {
            if (CanInteract && CozyFocusHighlighter.TryInteract(this)) Enter();
            return;
        }
        if (!looking && (Cursor.lockState != CursorLockMode.None || !Cursor.visible))
            SetLook(false);
        if (view == View.Returning || stage == Stage.Closing) return;
        if (Completed || (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame))
        {
            StartTransition(View.Returning);
            return;
        }
        if (view != View.Inside || stage == Stage.Opening) return;
        if (stage == Stage.ReadyToClose && CozyFocusHighlighter.TryInteract(this))
        {
            SetLook(false);
            BeginSwing(false);
            return;
        }

        Mouse mouse = Mouse.current;
        hovered = -1;
        overShelf = false;
        if (mouse == null) { if (looking) SetLook(false); return; }
        if (mouse.rightButton.isPressed != looking)
        {
            SetLook(!looking);
            return;
        }
        if (looking)
        {
            Vector2 delta = mouse.delta.ReadValue() * mouseSensitivity;
            yaw = Mathf.Clamp(yaw + delta.x, -horizontalLookLimit, horizontalLookLimit);
            pitch = Mathf.Clamp(pitch + (invertMouseY ? delta.y : -delta.y), -lookUpLimit, lookDownLimit);
            return;
        }
        Vector2 pointer = mouse.position.ReadValue();
        if (!gameCamera.pixelRect.Contains(pointer)) return;
        Ray ray = gameCamera.ScreenPointToRay(pointer);
        if (stage == Stage.Collecting)
        {
            hovered = PickBinder(ray);
            if (hovered < 0 || !mouse.leftButton.wasPressedThisFrame) return;
            collected[hovered] = true;
            messyBinders[hovered].SetActive(false);
            hovered = -1;
            if (binderPickupSound && cabinetAudioSource && cabinetAudioSource.isActiveAndEnabled)
                cabinetAudioSource.PlayOneShot(binderPickupSound, binderPickupVolume);
            if (++collectedCount == 3) stage = Stage.ReadyToPlace;
        }
        else if (stage == Stage.ReadyToPlace)
        {
            overShelf = OnShelf(ray);
            if (!overShelf || !mouse.leftButton.wasPressedThisFrame) return;
            organizedBinders.SetActive(true);
            PlaySound(placementSound);
            stage = Stage.ReadyToClose;
        }
    }

    // Test each binder's oriented mesh bounds directly. The cabinet shell's
    // solid collision box would intercept an ordinary Physics.Raycast.
    private int PickBinder(Ray ray)
    {
        float best = float.PositiveInfinity;
        int result = -1;
        for (int i = 0; i < 3; ++i)
        {
            if (collected[i] || !messyBinders[i].activeInHierarchy) continue;
            foreach (MeshFilter mesh in meshes[i])
            {
                if (!mesh || !mesh.sharedMesh || !mesh.gameObject.activeInHierarchy) continue;
                Transform t = mesh.transform;
                Ray local = new Ray(t.InverseTransformPoint(ray.origin), t.InverseTransformVector(ray.direction));
                if (!mesh.sharedMesh.bounds.IntersectRay(local, out float depth)) continue;
                float d = (t.TransformPoint(local.GetPoint(depth)) - ray.origin).sqrMagnitude;
                if (d < best) { best = d; result = i; }
            }
        }
        return result;
    }

    private bool OnShelf(Ray ray)
    {
        Vector3 delta = shelfSpot.position - ray.origin;
        if (Vector3.Dot(ray.direction, delta) <= 0) return false;
        Quaternion face = gameCamera.transform.rotation;
        Vector3 center = shelfSpot.position + Vector3.up * (shelfClickSize.y * .42f);
        Plane plane = new Plane(face * Vector3.forward, center);
        if (!plane.Raycast(ray, out float distance)) return false;
        Vector3 offset = Quaternion.Inverse(face) * (ray.GetPoint(distance) - center);
        return Mathf.Abs(offset.x) <= shelfClickSize.x * .5f &&
               Mathf.Abs(offset.y) <= shelfClickSize.y * .5f;
    }

    private void LateUpdate()
    {
        if (view == View.Office || CozyGameMenu.BlocksGameplay || !Application.isFocused) return;
        gameCamera.nearClipPlane = .03f;
        Transform cam = gameCamera.transform;
        if (view == View.Inside)
        {
            Quaternion target = Quaternion.AngleAxis(yaw, Vector3.up) * cabinetViewPoint.rotation *
                                Quaternion.AngleAxis(pitch, Vector3.right);
            cam.SetPositionAndRotation(cabinetViewPoint.position, Quaternion.Slerp(cam.rotation,
                target, 1f - Mathf.Exp(-cameraTransitionSpeed * Time.deltaTime)));
            return;
        }
        bool entering = view == View.Entering;
        elapsed += Time.deltaTime;
        float u = Mathf.Clamp01(elapsed / Mathf.Max(.1f, transitionDuration));
        float t = Mathf.SmoothStep(0, 1, u);
        cam.SetPositionAndRotation(
            Vector3.Lerp(startPos, entering ? cabinetViewPoint.position : officePos, t),
            Quaternion.Slerp(startRot, entering ? cabinetViewPoint.rotation : officeRot, t));
        gameCamera.fieldOfView = Mathf.Lerp(startFov, entering ? cabinetFov : officeFov, t);
        if (u < 1) return;
        if (entering) view = View.Inside;
        else Restore();
    }

    private void BeginSwing(bool opening)
    {
        foreach (CabinetDoor door in doors)
            door.startRotation = door.hinge.localRotation;
        swingElapsed = 0f;
        stage = opening ? Stage.Opening : Stage.Closing;
        PlaySound(opening ? openSound : closeSound);
    }

    private void AnimateDoors()
    {
        bool opening = stage == Stage.Opening;
        swingElapsed += Time.deltaTime;
        float t = Mathf.Clamp01(swingElapsed / Mathf.Max(0.1f, swingDuration));
        foreach (CabinetDoor door in doors)
        {
            if (door.hinge == null) return;
            Quaternion target = Quaternion.Euler(opening ? door.openLocalEuler : door.closedLocalEuler);
            door.hinge.localRotation = Quaternion.Slerp(door.startRotation, target,
                Mathf.SmoothStep(0f, 1f, t));
        }
        if (t < 1f) return;
        stage = opening ? Stage.Collecting : Stage.Completed;
    }

    private void PlaySound(AudioClip clip)
    {
        if (clip != null && cabinetAudioSource != null && cabinetAudioSource.isActiveAndEnabled)
            cabinetAudioSource.PlayOneShot(clip, soundVolume);
    }

    private void OnGUI()
    {
        if (!initialized || CozyGameMenu.BlocksGameplay || !Application.isFocused) return;
        string prompt;
        if (view == View.Office)
        {
            if (!CanInteract || !CozyFocusHighlighter.AllowsTask(this) ||
                GetFocusCandidate().owner == null) return;
            prompt = stage == Stage.NotStarted ? "I: Open cabinet" : "I: Resume cabinet cleanup";
        }
        else
        {
            if (view != View.Inside || stage == Stage.Opening || stage == Stage.Closing || Completed) return;
            prompt = stage switch
            {
                Stage.Collecting => $"Left click a binder ({collectedCount}/3 collected)",
                Stage.ReadyToPlace => overShelf ? "Left click: Place all three binders" : "Click the arrow on the top shelf",
                _ => "I: Close cabinet and finish cleanup"
            };
            prompt += "\nHold right mouse: Look around    Esc: Step away";
        }
        Matrix4x4 previous = GUI.matrix;
        GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity,
            new Vector3(Screen.width / 1280f, Screen.height / 720f, 1f));
        CozyOverlayGUI.Draw(prompt, 600f, 620f);
        GUI.matrix = previous;
    }
}