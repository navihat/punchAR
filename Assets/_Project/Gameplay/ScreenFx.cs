using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// Game feel on the camera: a short shake on every hit (stronger for BLOCK), a red vignette flash on
// a miss or wrong strike, and stronger bloom plus a little chromatic aberration during FEVER.
// The shake is an offset added on top of the camera pose and removed again next frame, so anything
// else that moves the camera still works. Visual only.
public class ScreenFx : MonoBehaviour
{
    public StrikeJudge judge;
    public FeverMode fever;
    public Volume volume;

    [Header("Shake (metres / degrees at full trauma)")]
    public float hitTrauma = 0.35f;
    public float blockTrauma = 0.6f;
    public float missTrauma = 0.45f;
    public float maxOffset = 0.06f;
    public float maxRoll = 1.2f;
    public float traumaDecay = 2.5f;     // per second
    public float frequency = 22f;

    [Header("Post-processing")]
    public Color missColor = new Color(1f, 0.1f, 0.15f);
    public float missVignette = 0.22f;
    public float missFadeSpeed = 3f;
    public float feverBloomBoost = 0.8f;   // multiplier added at full fever
    public float feverAberration = 0.35f;

    float trauma, missFlash;
    Vector3 appliedPos;
    Quaternion appliedRot = Quaternion.identity;

    Bloom bloom;
    Vignette vignette;
    ChromaticAberration aberration;
    float baseBloom, baseVignette;
    Color baseVignetteColor;

    void OnEnable()
    {
        if (judge != null) judge.Judged += OnJudged;
    }

    void OnDisable()
    {
        if (judge != null) judge.Judged -= OnJudged;
        RemoveShake();
    }

    void Start()
    {
        if (volume == null) return;
        var profile = volume.profile;   // runtime copy, the asset is not changed
        if (profile.TryGet(out bloom)) baseBloom = bloom.intensity.value;
        if (profile.TryGet(out vignette))
        {
            baseVignette = vignette.intensity.value;
            baseVignetteColor = vignette.color.value;
        }
        profile.TryGet(out aberration);
    }

    void OnJudged(StrikeResult r, string hand, string kind)
    {
        switch (r)
        {
            case StrikeResult.Hit:
                AddTrauma(kind == StrikeKinds.Block ? blockTrauma : hitTrauma);
                break;
            case StrikeResult.Miss:
            case StrikeResult.WrongKind:
            case StrikeResult.WrongHand:
                AddTrauma(missTrauma);
                missFlash = 1f;
                break;
        }
    }

    public void AddTrauma(float amount) => trauma = Mathf.Clamp01(trauma + amount);

    void LateUpdate()
    {
        float dt = Time.unscaledDeltaTime;
        RemoveShake();

        trauma = Mathf.Max(0f, trauma - traumaDecay * dt);
        float s = trauma * trauma;   // squared: small hits stay subtle, big ones kick
        if (s > 0f)
        {
            float t = Time.unscaledTime * frequency;
            appliedPos = new Vector3(Mathf.PerlinNoise(t, 0.1f) - 0.5f, Mathf.PerlinNoise(0.3f, t) - 0.5f, 0f) * (2f * maxOffset * s);
            appliedRot = Quaternion.Euler(0f, 0f, (Mathf.PerlinNoise(t, 7.7f) - 0.5f) * 2f * maxRoll * s);
            transform.localPosition += appliedPos;
            transform.localRotation *= appliedRot;
        }

        missFlash = Mathf.MoveTowards(missFlash, 0f, missFadeSpeed * dt);
        float feverLevel = fever != null ? fever.Level : 0f;
        if (vignette != null)
        {
            vignette.intensity.value = baseVignette + missVignette * missFlash;
            vignette.color.value = Color.Lerp(baseVignetteColor, missColor, missFlash);
        }
        if (bloom != null) bloom.intensity.value = baseBloom * (1f + feverBloomBoost * feverLevel);
        if (aberration != null) aberration.intensity.value = feverAberration * feverLevel;
    }

    void RemoveShake()
    {
        if (appliedPos == Vector3.zero && appliedRot == Quaternion.identity) return;
        transform.localPosition -= appliedPos;
        transform.localRotation *= Quaternion.Inverse(appliedRot);
        appliedPos = Vector3.zero;
        appliedRot = Quaternion.identity;
    }
}
