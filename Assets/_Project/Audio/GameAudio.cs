using UnityEngine;

// Hit / miss / wrong / combo-milestone / level-complete sounds, driven by StrikeJudge and
// TargetSpawner events. Assign real clips in the Inspector; any empty slot falls back to a
// short tone synthesized at startup, so the game always has feedback sounds.
[RequireComponent(typeof(AudioSource))]
public class GameAudio : MonoBehaviour
{
    public StrikeJudge judge;
    public TargetSpawner spawner;
    public ScoreKeeper score;

    [Header("Clips (empty = synthesized)")]
    public AudioClip hit;
    public AudioClip miss;
    public AudioClip wrong;
    public AudioClip comboMilestone;
    public AudioClip levelComplete;

    [Header("Mix")]
    [Range(0f, 1f)] public float volume = 0.8f;
    public int comboMilestoneEvery = 10;
    [Tooltip("Random pitch spread on hits so repeated hits sound less mechanical.")]
    public float hitPitchJitter = 0.06f;

    AudioSource src;
    float shownSfx, previewAt;

    float Volume => volume * GameSettings.SfxVolume;

    void Awake()
    {
        src = GetComponent<AudioSource>();
        src.ignoreListenerPause = true;   // the volume preview also works on the pause screen
        shownSfx = GameSettings.SfxVolume;
        src.playOnAwake = false;
        src.spatialBlend = 0f;
        if (hit == null) hit = Synth.Hit();
        if (miss == null) miss = Synth.Miss();
        if (wrong == null) wrong = Synth.Wrong();
        if (comboMilestone == null) comboMilestone = Synth.Chime();
        if (levelComplete == null) levelComplete = Synth.Fanfare();
    }

    void OnEnable()
    {
        if (judge != null) judge.Judged += OnJudged;
        if (spawner != null) spawner.LevelFinished += OnFinished;
    }

    void OnDisable()
    {
        if (judge != null) judge.Judged -= OnJudged;
        if (spawner != null) spawner.LevelFinished -= OnFinished;
    }

    void OnJudged(StrikeResult r, string hand, string kind)
    {
        switch (r)
        {
            case StrikeResult.Hit:
                src.pitch = 1f + Random.Range(-hitPitchJitter, hitPitchJitter);
                src.PlayOneShot(hit, Volume);
                src.pitch = 1f;
                if (score != null && comboMilestoneEvery > 0 && score.Combo > 0 && score.Combo % comboMilestoneEvery == 0)
                    src.PlayOneShot(comboMilestone, Volume * 0.7f);
                break;
            case StrikeResult.Miss:
                src.PlayOneShot(miss, Volume * 0.8f);
                break;
            case StrikeResult.WrongKind:
            case StrikeResult.WrongHand:
                src.PlayOneShot(wrong, Volume * 0.7f);
                break;
        }
    }

    // Play a hit while the volume slider moves, so the player hears the new level.
    void Update()
    {
        if (Mathf.Approximately(shownSfx, GameSettings.SfxVolume) || Time.unscaledTime < previewAt) return;
        shownSfx = GameSettings.SfxVolume;
        previewAt = Time.unscaledTime + 0.15f;
        src.PlayOneShot(hit, Volume);
    }

    void OnFinished() => src.PlayOneShot(levelComplete, Volume);

    // Tiny synth for fallback clips.
    static class Synth
    {
        const int Rate = 44100;

        static AudioClip Make(string name, float seconds, System.Func<float, float> f)
        {
            int n = (int)(seconds * Rate);
            var data = new float[n];
            for (int i = 0; i < n; i++) data[i] = Mathf.Clamp(f(i / (float)Rate), -1f, 1f);
            var clip = AudioClip.Create(name, n, 1, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        static float Env(float t, float attack, float decay) =>
            t < attack ? t / attack : Mathf.Exp(-(t - attack) / decay);

        // Punchy thump + noise snap.
        public static AudioClip Hit()
        {
            var rng = new System.Random(1);
            return Make("synth_hit", 0.22f, t =>
            {
                float freq = Mathf.Lerp(180f, 60f, Mathf.Clamp01(t / 0.12f));
                float body = Mathf.Sin(2f * Mathf.PI * freq * t) * Env(t, 0.002f, 0.07f);
                float snap = ((float)rng.NextDouble() * 2f - 1f) * Env(t, 0.001f, 0.018f);
                return 0.9f * body + 0.5f * snap;
            });
        }

        // Low falling tone.
        public static AudioClip Miss() => Make("synth_miss", 0.35f, t =>
            0.5f * Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(320f, 140f, t / 0.35f) * t) * Env(t, 0.01f, 0.12f));

        // Short buzz.
        public static AudioClip Wrong() => Make("synth_wrong", 0.18f, t =>
            0.35f * Mathf.Sign(Mathf.Sin(2f * Mathf.PI * 110f * t)) * Env(t, 0.005f, 0.07f));

        // Two rising notes.
        public static AudioClip Chime() => Make("synth_chime", 0.45f, t =>
        {
            float f = t < 0.12f ? 880f : 1318.5f;
            return 0.4f * Mathf.Sin(2f * Mathf.PI * f * t) * Env(t < 0.12f ? t : t - 0.12f, 0.005f, 0.15f);
        });

        // Major arpeggio.
        public static AudioClip Fanfare() => Make("synth_fanfare", 1.1f, t =>
        {
            float[] notes = { 523.25f, 659.25f, 783.99f, 1046.5f };
            int i = Mathf.Min((int)(t / 0.15f), notes.Length - 1);
            float local = t - i * 0.15f;
            float decay = i == notes.Length - 1 ? 0.4f : 0.12f;
            return 0.4f * Mathf.Sin(2f * Mathf.PI * notes[i] * t) * Env(local, 0.005f, decay);
        });
    }
}
