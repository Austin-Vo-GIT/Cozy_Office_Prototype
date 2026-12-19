using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.InputSystem;

// Select I interactions before gameplay Update; draw after desk hover LateUpdate.
[DefaultExecutionOrder(-500)]
[RequireComponent(typeof(CozyFocusPresenter))]
public class CozyFocusHighlighter : MonoBehaviour
{
    public struct Candidate
    {
        public MonoBehaviour owner;
        public GameObject target;
        public float distance;
        public int priority;
        public Candidate(MonoBehaviour owner, GameObject target, float distance, int priority)
        {
            this.owner = owner; this.target = target;
            this.distance = distance; this.priority = priority;
        }
    }

    [Header("Task Sources")]
    [SerializeField] private CozyNPCInteraction coworkerTask;
    [SerializeField] private PrinterCleanupTask printerTask;
    [SerializeField] private CabinetCleanupTask cabinetTask;
    [Header("Outline Shaders - assign both supplied shader assets")]
    [SerializeField] private Shader maskShader;
    [SerializeField] private Shader edgeShader;
    [Header("Appearance")]
    [SerializeField] private Color outlineColor = new Color(0.1f, 1f, 0.85f, 1f);
    [SerializeField, Range(1f, 8f)] private float widthPixels = 3f;
    [SerializeField, Range(1f, 10f)] private float glowBrightness = 4f;

    [Header("Rounded paper")]
    [SerializeField] private bool roundedPaper = true;
    [SerializeField] private Shader roundedPaperShader;
    [SerializeField, Range(.5f, 3f)] private float paperSoftness = 1.25f;
    private Material paperMaterial;
    private Mesh paperQuad;
    private bool usingPaper;

    private static CozyFocusHighlighter instance;
    private static readonly List<MonoBehaviour> sources = new List<MonoBehaviour>();
    private static Candidate inputSelection;
    private static int selectionFrame = -1;
    private static int consumedFrame = -1;
    private Candidate selected;
    private GameObject deskTarget;
    private int deskFrame = -1;
    private GameObject shownTarget;
    private Material maskMaterial;
    private readonly List<Material> edgeMaterials = new List<Material>();
    private readonly List<GameObject> copies = new List<GameObject>();
    private readonly List<Renderer> originals = new List<Renderer>();
    private readonly List<Renderer> copyRenderers = new List<Renderer>();
    private bool ready;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        instance = null;
        sources.Clear();
        inputSelection = default;
        selectionFrame = -1;
        consumedFrame = -1;
    }

    public static void RegisterSource(MonoBehaviour source)
    {
        if (source != null && !sources.Contains(source)) sources.Add(source);
    }

    public static void UnregisterSource(MonoBehaviour source) { sources.Remove(source); }

    private static Candidate CandidateFor(MonoBehaviour source)
    {
        if (source == null || !source.isActiveAndEnabled) return default;
        if (source is CozyNPCInteraction npc) return npc.GetFocusCandidate();
        if (source is CozyWandaInteraction wanda) return wanda.GetFocusCandidate();
        if (source is PrinterCleanupTask printer) return printer.GetFocusCandidate();
        if (source is CabinetCleanupTask cabinet) return cabinet.GetFocusCandidate();
        if (source is CozyDeskSeat seat) return seat.GetFocusCandidate();
        if (source is CozyDoorInteraction door) return door.GetFocusCandidate();
        return default;
    }

    private static Candidate SelectCandidate()
    {
        Candidate best = default;
        if (CozyGameMenu.BlocksGameplay || !Application.isFocused) return best;
        foreach (MonoBehaviour source in sources)
        {
            Candidate candidate = CandidateFor(source);
            if (candidate.owner == null) continue;
            if (best.owner == null || candidate.priority > best.priority ||
                (candidate.priority == best.priority && candidate.distance < best.distance))
                best = candidate;
        }
        return best;
    }

    private static void PrepareInputSelection()
    {
        if (selectionFrame == Time.frameCount) return;
        selectionFrame = Time.frameCount;
        inputSelection = SelectCandidate();
    }

    // Snapshot the winner once per frame; a state change cannot redirect the same keypress.
    public static bool TryInteract(MonoBehaviour owner)
    {
        if (owner == null || !owner.isActiveAndEnabled ||
            CozyGameMenu.BlocksGameplay || !Application.isFocused ||
            Keyboard.current == null || !Keyboard.current.iKey.wasPressedThisFrame ||
            consumedFrame == Time.frameCount) return false;
        PrepareInputSelection();
        if (inputSelection.owner != owner || CandidateFor(owner).owner != owner) return false;
        consumedFrame = Time.frameCount;
        return true;
    }

    private void OnEnable()
    {
        if (instance != null && instance != this)
        {
            Debug.LogError("Use only one CozyFocusHighlighter per scene.", this);
            enabled = false;
            return;
        }
        instance = this;
        // Preserve existing Inspector links; all updated scene instances also register themselves.
        RegisterSource(coworkerTask);
        RegisterSource(printerTask);
        RegisterSource(cabinetTask);
        if (maskShader == null) maskShader = Shader.Find("CozyOffice/FocusMask");
        if (edgeShader == null) edgeShader = Shader.Find("CozyOffice/FocusEdge");
        ready = maskShader != null && edgeShader != null
            && maskShader.isSupported && edgeShader.isSupported;
        if (!ready)
        {
            Debug.LogError("Assign the two URP focus shaders on CozyFocusHighlighter.", this);
            return;
        }
        if (!roundedPaperShader) roundedPaperShader = Shader.Find("CozyOffice/RoundedPaper");
        if (roundedPaperShader && roundedPaperShader.isSupported)
        {
            paperMaterial = new Material(roundedPaperShader) { hideFlags = HideFlags.DontSave };
            paperQuad = new Mesh { name = "Paper outline", hideFlags = HideFlags.DontSave };
        }
        else if (roundedPaper)
            Debug.LogWarning("Assign CozyRoundedPaper.shader to use rounded paper. Using original outlines.", this);

        maskMaterial = new Material(maskShader) { hideFlags = HideFlags.DontSave };
        for (int i = 0; i < 8; i++)
            edgeMaterials.Add(new Material(edgeShader) { hideFlags = HideFlags.DontSave });
        RefreshMaterials();
    }

    // Prompts share the same winner even when the visual highlighter is disabled.
    public static bool AllowsTask(MonoBehaviour owner)
    {
        if (owner == null || !owner.isActiveAndEnabled ||
            CozyGameMenu.BlocksGameplay || !Application.isFocused) return false;
        return instance != null && instance.isActiveAndEnabled
            ? instance.selected.owner == owner
            : SelectCandidate().owner == owner;
    }

    public static void SetDeskTarget(GameObject target)
    {
        if (instance == null) return;
        instance.deskTarget = target;
        instance.deskFrame = Time.frameCount;
    }

    private void ChooseTask() { selected = SelectCandidate(); }

    private void Update()
    {
        PrepareInputSelection();
        selected = inputSelection;
    }

    // Called by the late presenter, after all interaction scripts have updated.
    public void PresentFocus()
    {
        if (!isActiveAndEnabled) return;
        ChooseTask();
        GameObject target = null;
        if (!CozyGameMenu.BlocksGameplay && Application.isFocused)
            target = deskFrame == Time.frameCount && deskTarget != null
                ? deskTarget : selected.target;
        if (target != null && !target.activeInHierarchy) target = null;
        if (!ready) return;
        RefreshMaterials();
        bool paper = roundedPaper && paperMaterial != null &&
            (selected.owner is PrinterCleanupTask ||
             (selected.owner is CozyNPCInteraction npc && npc.IsAwaitingPickup))
            && target != null && target == selected.target;
        if (target != shownTarget || paper != usingPaper)
        {
            ClearCopies();
            shownTarget = target;
            usingPaper = paper;
            if (target != null && !(paper && BuildPaper(target))) BuildCopies(target);
        }
        for (int i = 0; i < copyRenderers.Count; i++)
            if (copyRenderers[i] != null)
                copyRenderers[i].enabled = originals[i] != null
                    && originals[i].enabled && originals[i].gameObject.activeInHierarchy;
    }

    private void RefreshMaterials()
    {
        Color hdr = outlineColor * glowBrightness;
        hdr.a = 1f;
        if (paperMaterial)
        {
            paperMaterial.SetColor("_OutlineColor", hdr);
            paperMaterial.SetFloat("_WidthPixels", widthPixels);
            paperMaterial.SetFloat("_Softness", paperSoftness);
        }
        for (int i = 0; i < edgeMaterials.Count; i++)
        {
            float angle = i * Mathf.PI / 4f;
            edgeMaterials[i].SetVector("_PixelOffset",
                new Vector4(Mathf.Cos(angle) * widthPixels, Mathf.Sin(angle) * widthPixels, 0, 0));
            edgeMaterials[i].SetColor("_OutlineColor", hdr);
        }
    }

    // The scattered sheets are thin scaled cubes. Keep the ring on a plane
    // just above the sheet so the floor cannot cut through the near corners.
    private bool BuildPaper(GameObject target)
    {
        MeshFilter filter = target.GetComponent<MeshFilter>();
        MeshRenderer source = target.GetComponent<MeshRenderer>();
        Bounds b;
        bool stack = selected.owner is CozyNPCInteraction;
        if (stack)
        {
            // Use the first visible sheet as the axes for the entire stack.
            // A rotated or nonuniformly scaled parent need not have a mesh.
            filter = null;
            source = null;
            b = default;
            foreach (MeshFilter sheet in target.GetComponentsInChildren<MeshFilter>())
            {
                if (!sheet.sharedMesh || (sheet.gameObject.hideFlags & HideFlags.DontSave) != 0)
                    continue;
                MeshRenderer visible = sheet.GetComponent<MeshRenderer>();
                if (!visible || !visible.enabled) continue;
                Bounds local = sheet.sharedMesh.bounds;
                if (!filter)
                {
                    filter = sheet;
                    source = visible;
                    b = local;
                    continue;
                }
                Matrix4x4 toSheet = filter.transform.worldToLocalMatrix * sheet.transform.localToWorldMatrix;
                Vector3 lo = local.min, hi = local.max;
                for (int k = 0; k < 8; k++)
                {
                    Vector3 corner = new Vector3((k & 1) == 0 ? lo.x : hi.x,
                        (k & 2) == 0 ? lo.y : hi.y, (k & 4) == 0 ? lo.z : hi.z);
                    b.Encapsulate(toSheet.MultiplyPoint3x4(corner));
                }
            }
            if (!filter) return false;
        }
        else
        {
            if (!filter || !source || !filter.sharedMesh) return false;
            b = filter.sharedMesh.bounds;
        }
        Vector3 c = b.center, e = b.extents;
        Vector3 scale = filter.transform.lossyScale;
        if (e.x <= 0 || e.z <= 0 || scale.y <= 0 ||
            e.y * scale.y > (stack ? .65f : .20f) * Mathf.Min(e.x * Mathf.Abs(scale.x), e.z * Mathf.Abs(scale.z)))
            return false;

        float y = b.max.y + .0005f / scale.y;
        paperMaterial.SetVector("_Sheet", new Vector4(c.x, c.z, e.x, e.z));
        float x = 3f * e.x, z = 3f * e.z;
        paperQuad.vertices = new Vector3[] {
            new Vector3(c.x-x, y, c.z-z), new Vector3(c.x+x, y, c.z-z),
            new Vector3(c.x+x, y, c.z+z), new Vector3(c.x-x, y, c.z+z)
        };
        paperQuad.triangles = new int[] {0,2,1,0,3,2};
        paperQuad.RecalculateBounds();
        AddCopy(filter, source, paperMaterial, paperQuad);
        return true;
    }

    private void BuildCopies(GameObject target)
    {
        // Copies share mesh data; they do not alter original materials, meshes or colliders.
        MeshFilter[] filters = target.GetComponentsInChildren<MeshFilter>(true);
        foreach (MeshFilter filter in filters)
        {
            MeshRenderer source = filter.GetComponent<MeshRenderer>();
            if (source == null || filter.sharedMesh == null ||
                (filter.gameObject.hideFlags & HideFlags.DontSave) != 0) continue;
            AddCopy(filter, source, maskMaterial);
            foreach (Material material in edgeMaterials) AddCopy(filter, source, material);
        }
        if (copies.Count == 0)
            Debug.LogWarning("Focus outline needs a MeshFilter + MeshRenderer on this prop or its children.", target);
    }

    private void AddCopy(MeshFilter filter, MeshRenderer source, Material material, Mesh overrideMesh = null)
    {
        GameObject copy = new GameObject("Focus visual (runtime)");
        copy.hideFlags = HideFlags.DontSave;
        copy.layer = source.gameObject.layer;
        copy.transform.SetParent(filter.transform, false);
        Mesh mesh = overrideMesh != null ? overrideMesh : filter.sharedMesh;
        copy.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer renderer = copy.AddComponent<MeshRenderer>();
        Material[] materials = new Material[mesh.subMeshCount];
        for (int i = 0; i < materials.Length; i++) materials[i] = material;
        renderer.sharedMaterials = materials;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        copies.Add(copy);
        originals.Add(source);
        copyRenderers.Add(renderer);
    }

    private void ClearCopies()
    {
        foreach (GameObject copy in copies)
        {
            if (copy == null) continue;
            copy.SetActive(false);
            Destroy(copy);
        }
        copies.Clear(); originals.Clear(); copyRenderers.Clear();
        shownTarget = null;
    }

    private void OnDisable()
    {
        ClearCopies();
        if (paperMaterial != null) Destroy(paperMaterial);
        if (paperQuad != null) Destroy(paperQuad);
        usingPaper = false;
        if (maskMaterial != null) Destroy(maskMaterial);
        foreach (Material material in edgeMaterials) if (material != null) Destroy(material);
        edgeMaterials.Clear();
        ready = false;
        if (instance == this) instance = null;
    }
}
