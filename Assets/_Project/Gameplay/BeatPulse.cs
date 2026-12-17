using UnityEngine;

// Neon strips of the arena pulse on the music beat. Beat 0 is level clock 0 (same as MusicPlayer),
// so the lights flash exactly when targets reach the hit zone. The pulse runs down the track
// toward the player. Between levels the lights breathe slowly. Visual only.
public class BeatPulse : MonoBehaviour
{
    public TargetSpawner spawner;
    public Renderer[] strips;
    [Tooltip("Colour of each strip (same order as strips). Missing = the material colour.")]
    public Color[] colors;
    public float bpm = 120f;
    [Range(0f, 1f)] public float minBrightness = 0.35f;
    public float decay = 5f;              // how fast a flash fades within one beat
    [Tooltip("Pulse travel time per metre toward the player (ms). 0 = all strips flash together.")]
    public float travelMsPerMetre = 12f;
    [Tooltip("HDR multiplier: values above 1 make the strips glow through the bloom.")]
    public float glowIntensity = 2.2f;

    [Header("FEVER")]
    public FeverMode fever;
    [Tooltip("During FEVER strips alternate between these colours.")]
    public Color feverColorA = new Color(1f, 0.25f, 0.85f);
    public Color feverColorB = new Color(1f, 0.85f, 0.2f);
    public float feverIntensityBoost = 1.6f;

    Color[] baseColors;
    float[] delays;
    MaterialPropertyBlock mpb;
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

    void Awake()
    {
        mpb = new MaterialPropertyBlock();
        baseColors = new Color[strips.Length];
        delays = new float[strips.Length];
        var judge = spawner != null ? spawner.judge : null;
        float zoneZ = judge != null ? (judge.hitZoneNearZ + judge.hitZoneFarZ) / 2f : 0f;
        for (int i = 0; i < strips.Length; i++)
        {
            if (strips[i] == null) continue;
            baseColors[i] = colors != null && i < colors.Length ? colors[i]
                          : strips[i].sharedMaterial.GetColor(BaseColorId);
            // Far strips flash earlier, so the light runs toward the player and reaches the
            // hit zone exactly on the beat.
            delays[i] = (strips[i].transform.position.z - zoneZ) * travelMsPerMetre;
        }
    }

    void Update()
    {
        bool playing = spawner != null && spawner.Running && spawner.ClockMs >= 0f;
        float beatMs = 60000f / bpm;
        for (int i = 0; i < strips.Length; i++)
        {
            if (strips[i] == null) continue;
            float b;
            if (playing)
            {
                float phase = Mathf.Repeat((spawner.ClockMs + delays[i]) / beatMs, 1f);
                b = Mathf.Lerp(minBrightness, 1f, Mathf.Exp(-decay * phase));
            }
            else
            {
                b = Mathf.Lerp(minBrightness, 0.75f, 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 1.2f + i * 0.35f));
            }
            float f = fever != null ? fever.Level : 0f;
            var tint = Color.Lerp(baseColors[i], i % 2 == 0 ? feverColorA : feverColorB, f);
            var c = tint * (b * glowIntensity * Mathf.Lerp(1f, feverIntensityBoost, f));
            c.a = 1f;
            mpb.SetColor(BaseColorId, c);
            strips[i].SetPropertyBlock(mpb);
        }
    }
}
