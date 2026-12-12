using UnityEngine;
using UnityEngine.Rendering;

[DefaultExecutionOrder(1100)]
[DisallowMultipleComponent]
public sealed class CozyNPCIndicator : MonoBehaviour
{
    [Header("Assign exactly one interaction")]
    [SerializeField] private CozyNPCInteraction bethTask;
    [SerializeField] private CozyWandaInteraction wandaConversation;

    [Header("Location")]
    [Tooltip("Place an empty child at the top of the character's hair.")]
    [SerializeField] private Transform headAnchor;
    [SerializeField] private Camera gameCamera;
    [SerializeField] private bool hideWhileMenuOpen = true;

    [Header("Appearance")]
    [Tooltip("Use the same shader assigned to PrinterDeliveryIndicator.")]
    [SerializeField] private Shader arrowShader;
    [SerializeField] private Color markerColor = new Color(1f, 0.82f, 0.015f, 1f);
    [SerializeField, Range(1f, 10f)] private float glowBrightness = 3f;
    [SerializeField, Min(0.01f)] private float markerHeight = 0.34f;
    [SerializeField, Min(0f)] private float hoverHeight = 0.15f;
    [SerializeField, Min(0f)] private float bobDistance = 0.065f;
    [SerializeField, Min(0f)] private float bobCyclesPerSecond = 0.7f;

    private GameObject visual;
    private Mesh mesh;
    private Material material;
    private static readonly int ColorId = Shader.PropertyToID("_ArrowColor");

    private void OnEnable()
    {
        if ((bethTask == null) == (wandaConversation == null) || headAnchor == null)
        {
            Debug.LogError("CozyNPCIndicator needs a Head Anchor and exactly one of Beth Task or Wanda Conversation.", this);
            return;
        }
        if (arrowShader == null) arrowShader = Shader.Find("CozyOffice/DeliveryArrow");
        if (arrowShader == null || !arrowShader.isSupported)
        {
            Debug.LogError("Assign the working printer indicator's Arrow Shader.", this);
            return;
        }

        // The bottom of the dot is the origin. Winding matches the delivery arrow.
        mesh = new Mesh { name = "NPC exclamation mark", hideFlags = HideFlags.DontSave };
        mesh.vertices = new[]
        {
            new Vector3(-0.16f, 1f, 0f), new Vector3(0.16f, 1f, 0f),
            new Vector3(0.085f, 0.34f, 0f), new Vector3(-0.085f, 0.34f, 0f),
            new Vector3(-0.065f, 0.22f, 0f), new Vector3(0.065f, 0.22f, 0f),
            new Vector3(0.11f, 0.175f, 0f), new Vector3(0.11f, 0.045f, 0f),
            new Vector3(0.065f, 0f, 0f), new Vector3(-0.065f, 0f, 0f),
            new Vector3(-0.11f, 0.045f, 0f), new Vector3(-0.11f, 0.175f, 0f)
        };
        mesh.triangles = new[] { 0,1,2, 0,2,3, 4,5,6, 4,6,7, 4,7,8, 4,8,9, 4,9,10, 4,10,11 };
        mesh.RecalculateBounds();
        material = new Material(arrowShader) { hideFlags = HideFlags.DontSave };
        visual = new GameObject(name + " - floating !") { hideFlags = HideFlags.DontSave };
        visual.SetActive(false);
        visual.layer = gameObject.layer;
        visual.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = visual.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
    }

    private void LateUpdate()
    {
        if (visual == null) return;
        if (gameCamera == null) gameCamera = Camera.main;
        // Temporary interaction locks (for example sitting down) do not complete a task.
        bool pending = bethTask != null
            ? !bethTask.IsSpecialDeliveryComplete
            : wandaConversation != null && !wandaConversation.DaydreamingUnlocked;
        bool show = pending && headAnchor != null && headAnchor.gameObject.activeInHierarchy
            && gameCamera != null && (!hideWhileMenuOpen || !CozyGameMenu.BlocksGameplay);
        if (visual.activeSelf != show) visual.SetActive(show);
        if (!show) return;

        float bob = 0.5f * (1f + Mathf.Sin(Time.time * 2f * Mathf.PI * bobCyclesPerSecond));
        visual.transform.SetPositionAndRotation(
            headAnchor.position + Vector3.up * (hoverHeight + bob * bobDistance),
            gameCamera.transform.rotation);
        visual.transform.localScale = Vector3.one * markerHeight;
        Color color = markerColor * glowBrightness;
        color.a = 1f;
        material.SetColor(ColorId, color);
    }

    private void OnDisable()
    {
        if (visual != null) { visual.SetActive(false); Destroy(visual); }
        if (mesh != null) Destroy(mesh);
        if (material != null) Destroy(material);
        visual = null;
        mesh = null;
        material = null;
    }

    private void OnDrawGizmosSelected()
    {
        if (headAnchor == null) return;
        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(headAnchor.position + Vector3.up * hoverHeight, 0.035f);
    }
}
