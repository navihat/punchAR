using UnityEngine;

// Launcher animation: each launch kicks that lane's barrel back and flashes its muzzle in the
// colour of the gesture the target needs; the body shakes a little. While no level runs the
// launcher "breathes" slowly so the menu does not look frozen. Visual only, reads spawner events.
public class LauncherAnimator : MonoBehaviour
{
    public TargetSpawner spawner;
    public Transform body;
    public Transform barrelLeft, barrelRight;
    public Renderer flashLeft, flashRight;

    [Header("Launch")]
    public float recoilDistance = 0.45f;   // barrel moves back (away from the player)
    public float recoilDecay = 9f;         // 1/s, higher = faster return
    public float flashScale = 0.75f;       // muzzle flash size at full kick
    public float bodyShake = 0.04f;

    [Header("Idle")]
    public float breatheAmount = 0.025f;
    public float breatheSpeed = 1.6f;      // rad/s

    Vector3 bodyPos, bodyScale, barrelPosL, barrelPosR;
    float kickL, kickR;
    MaterialPropertyBlock mpb;
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

    void Awake()
    {
        mpb = new MaterialPropertyBlock();
        if (body != null) { bodyPos = body.localPosition; bodyScale = body.localScale; }
        if (barrelLeft != null) barrelPosL = barrelLeft.localPosition;
        if (barrelRight != null) barrelPosR = barrelRight.localPosition;
        SetFlash(flashLeft, 0f, Color.white);
        SetFlash(flashRight, 0f, Color.white);
    }

    void OnEnable() { if (spawner != null) spawner.Spawned += OnSpawned; }
    void OnDisable() { if (spawner != null) spawner.Spawned -= OnSpawned; }

    void OnSpawned(Target t)
    {
        Color c = spawner.ColorFor(t.Kind);
        if (t.Hand == StrikeKinds.Left) { kickL = 1f; Tint(flashLeft, c); }
        else { kickR = 1f; Tint(flashRight, c); }
    }

    void Update()
    {
        float dt = Time.deltaTime;
        float k = Mathf.Exp(-recoilDecay * dt);
        kickL *= k;
        kickR *= k;

        // Recoil curve: snap back fast, ease forward (kick is already an exponential decay).
        if (barrelLeft != null) barrelLeft.localPosition = barrelPosL + Vector3.forward * (recoilDistance * kickL);
        if (barrelRight != null) barrelRight.localPosition = barrelPosR + Vector3.forward * (recoilDistance * kickR);
        SetFlash(flashLeft, kickL, null);
        SetFlash(flashRight, kickR, null);

        if (body != null)
        {
            float kick = Mathf.Max(kickL, kickR);
            bool idle = spawner == null || !spawner.Running;
            float breathe = idle ? Mathf.Sin(Time.unscaledTime * breatheSpeed) * breatheAmount : 0f;
            body.localScale = bodyScale * (1f + breathe);
            body.localPosition = bodyPos + Vector3.forward * (bodyShake * kick)
                                 + Vector3.up * (bodyShake * 0.5f * kick * Mathf.Sin(Time.time * 90f));
        }
    }

    void Tint(Renderer r, Color c)
    {
        if (r == null) return;
        r.GetPropertyBlock(mpb);
        mpb.SetColor(BaseColorId, Color.Lerp(c, Color.white, 0.35f));
        r.SetPropertyBlock(mpb);
    }

    void SetFlash(Renderer r, float kick, Color? c)
    {
        if (r == null) return;
        bool on = kick > 0.03f;
        if (r.enabled != on) r.enabled = on;
        if (on) r.transform.localScale = Vector3.one * (flashScale * Mathf.Sqrt(kick));
        if (c.HasValue) Tint(r, c.Value);
    }
}
