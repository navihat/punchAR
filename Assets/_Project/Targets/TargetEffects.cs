using UnityEngine;

namespace PunchAR.Targets
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Target))]
    public sealed class TargetEffects : MonoBehaviour
    {
        [SerializeField] private ParticleSystem hitEffect;
        [SerializeField] private ParticleSystem missEffect;
        [SerializeField] private Renderer targetRenderer;

        internal const float DefaultApproachDistance = 1.5f;

        [Header("Hit zone cue")]
        [SerializeField, Min(0f)] private float approachDistance = DefaultApproachDistance;
        [Tooltip("Optional outline on a dedicated child of the target.")]
        [SerializeField] private Transform timingOutline;

        internal float ApproachDistance => approachDistance;

        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        private Target target;
        private TargetSpawner spawner;
        private StrikeJudge judge;
        private MaterialPropertyBlock properties;
        private Color baseTint;
        private Vector3 outlineScale;
        private float appliedTint = -1f;

        private void Awake()
        {
            target = GetComponent<Target>();
            if (targetRenderer == null)
                targetRenderer = GetComponentInChildren<Renderer>();
            if (timingOutline != null && (timingOutline == transform || !timingOutline.IsChildOf(transform)))
                timingOutline = null;
            if (timingOutline != null)
            {
                outlineScale = timingOutline.localScale;
                timingOutline.gameObject.SetActive(false);
            }
        }

        private void OnEnable()
        {
            target.Completed += OnTargetCompleted;
        }

        private void Start()
        {
            // Spawn calls Target.Init after Instantiate, so Kind is available here.
            spawner = GetComponentInParent<TargetSpawner>();
            judge = spawner != null ? spawner.judge : null;
            if (spawner == null || target.Kind == null)
                return;

            baseTint = spawner.ColorFor(target.Kind);
            if (targetRenderer != null)
                properties = new MaterialPropertyBlock();
            ApplyTimingCue(0f, 0f);
        }

        private void LateUpdate()
        {
            if (judge == null || target.Resolved)
                return;

            // Match the StrikeJudge test against the target's world-space center.
            float z = transform.position.z;
            float distance = z - judge.hitZoneFarZ;
            if (distance <= 0f && z >= judge.hitZoneNearZ)
            {
                ApplyTimingCue(0.45f, 1f);
                return;
            }

            if (distance > 0f && distance <= approachDistance)
            {
                float progress = 1f - distance / approachDistance;
                ApplyTimingCue(Mathf.SmoothStep(0.10f, 0.32f, progress), Mathf.Lerp(1.35f, 1f, progress));
                return;
            }

            ApplyTimingCue(0f, 0f);
        }

        private void ApplyTimingCue(float tint, float outlineSize)
        {
            if (targetRenderer != null && properties != null && !Mathf.Approximately(tint, appliedTint))
            {
                targetRenderer.GetPropertyBlock(properties);
                Color highlight = Color.white;
                highlight.a = baseTint.a;
                properties.SetColor(BaseColor, Color.Lerp(baseTint, highlight, tint));
                targetRenderer.SetPropertyBlock(properties);
                appliedTint = tint;
            }

            if (timingOutline == null)
                return;
            bool show = outlineSize > 0f;
            if (show)
                timingOutline.localScale = outlineScale * outlineSize;
            if (timingOutline.gameObject.activeSelf != show)
                timingOutline.gameObject.SetActive(show);
        }

        private void OnDisable()
        {
            target.Completed -= OnTargetCompleted;
            ApplyTimingCue(0f, 0f);
        }

        private void OnTargetCompleted(StrikeResult result)
        {
            var prefab = result == StrikeResult.Hit ? hitEffect : missEffect;
            if (prefab == null)
                return;

            // Target calls this before Destroy. The independent emitter survives the cube.
            var effect = Instantiate(prefab, transform.position, transform.rotation);
            var settings = effect.main;
            settings.loop = false;
            settings.stopAction = ParticleSystemStopAction.Destroy;
            if (result == StrikeResult.Hit && spawner != null)
                settings.startColor = spawner.ColorFor(target.Kind);
            effect.Play();
        }
    }
}
