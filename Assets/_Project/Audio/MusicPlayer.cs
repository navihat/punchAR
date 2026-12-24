using System.Threading.Tasks;
using UnityEngine;

// Background music, in time with the level: the music's beat 0 starts when the level clock
// (TargetSpawner.ClockMs) reaches 0, so targets arriving at t = k × 500 ms land on the beat
// at 120 BPM. Assign a real track to `clip` (its first beat at the start of the file, same BPM
// as the level); empty = an original loop synthesized at startup on a background thread.
[RequireComponent(typeof(AudioSource))]
public class MusicPlayer : MonoBehaviour
{
    [Tooltip("Real music track. Empty = synthesized loop.")]
    public AudioClip clip;
    [Range(0f, 1f)] public float volume = 0.45f;
    [Tooltip("Shift the music against the level clock (ms). Positive = music starts later.")]
    public int offsetMs = 0;
    public float fadeOutSeconds = 1.5f;

    [Header("Synthesized loop")]
    public float bpm = 120f;
    public int bars = 16;   // 16 bars at 120 BPM = 32 s loop

    AudioSource src;
    Task<float[]> rendering;
    const int Rate = 44100;

    [Tooltip("Re-seek the music when it drifts this far from the level clock (frame hitches clamp " +
             "Time.deltaTime, so the level clock can fall behind the audio).")]
    public int resyncThresholdMs = 80;

    TargetSpawner waitingFor;   // start when its clock reaches offsetMs
    TargetSpawner following;    // keep the music on its clock while it runs
    float fadeFrom = -1f, fadeT;

    void Awake()
    {
        src = GetComponent<AudioSource>();
        src.playOnAwake = false;
        src.loop = true;
        src.spatialBlend = 0f;
        if (clip == null)
        {
            float b = bpm; int n = bars;
            rendering = Task.Run(() => SynthLoop.Render(Rate, b, n));
        }
    }

    // Called when the countdown ends; music starts when the level clock reaches beat 0.
    public void PlayForLevel(TargetSpawner spawner)
    {
        Stop();
        waitingFor = spawner;
        if (spawner == null) StartNow();
    }

    public void Stop()
    {
        waitingFor = null;
        following = null;
        fadeFrom = -1f;
        if (src != null) src.Stop();
    }

    public void FadeOut()
    {
        waitingFor = null;
        following = null;
        if (src.isPlaying) { fadeFrom = src.volume; fadeT = 0f; }
    }

    void Update()
    {
        if (waitingFor != null && waitingFor.ClockMs >= offsetMs)
        {
            following = waitingFor;
            StartNow();
        }
        else if (following != null && following.Running && src.isPlaying && src.clip != null)
        {
            Resync(following.ClockMs);
        }

        if (fadeFrom < 0f && src.isPlaying) src.volume = volume * GameSettings.MusicVolume;   // follows the slider
        if (fadeFrom >= 0f)
        {
            fadeT += Time.unscaledDeltaTime;
            src.volume = Mathf.Lerp(fadeFrom, 0f, fadeT / fadeOutSeconds);
            if (fadeT >= fadeOutSeconds) Stop();
        }
    }

    void Resync(float clockMs)
    {
        float len = src.clip.length;
        float want = Mathf.Repeat((clockMs - offsetMs) / 1000f, len);
        float diff = Mathf.Abs(src.time - want);
        diff = Mathf.Min(diff, len - diff);   // across the loop point
        if (diff * 1000f > resyncThresholdMs) src.time = want;
    }

    void StartNow()
    {
        waitingFor = null;
        if (clip == null && rendering != null)
        {
            if (!rendering.IsCompleted) rendering.Wait();   // normally done during the menu
            var data = rendering.Result;
            clip = AudioClip.Create("synth_music_loop", data.Length, 1, Rate, false);
            clip.SetData(data, 0);
            rendering = null;
        }
        if (clip == null) return;
        src.clip = clip;
        src.volume = volume * GameSettings.MusicVolume;
        src.time = 0f;
        src.Play();
    }

    // Original electronic loop: kick on every beat, clap on 2 & 4, off-beat hats, eighth-note bass,
    // pad chords (Am - F - C - G, two bars each); the second half adds an arpeggio.
    static class SynthLoop
    {
        static readonly int[][] Chords =
        {
            new[] { 57, 60, 64 },   // Am
            new[] { 53, 57, 60 },   // F
            new[] { 48, 52, 55 },   // C
            new[] { 55, 59, 62 },   // G
        };

        public static float[] Render(int rate, float bpm, int bars)
        {
            float beat = 60f / bpm;
            int n = (int)(bars * 4 * beat * rate);
            var buf = new float[n];
            var rng = new System.Random(3);

            for (int bar = 0; bar < bars; bar++)
            {
                var chord = Chords[(bar / 2) % Chords.Length];
                float barT = bar * 4 * beat;
                bool second = bar >= bars / 2;

                for (int b = 0; b < 4; b++)
                {
                    float t0 = barT + b * beat;
                    Kick(buf, rate, t0);
                    if (b == 1 || b == 3) Clap(buf, rate, t0, rng);
                    Hat(buf, rate, t0 + beat / 2f, rng, 0.14f);
                    if (second) Hat(buf, rate, t0, rng, 0.06f);
                }

                for (int e = 0; e < 8; e++)
                {
                    int note = chord[0] - 24 + (e % 4 == 3 ? 12 : 0);
                    Bass(buf, rate, barT + e * beat / 2f, beat / 2f, Freq(note));
                    if (second) Pluck(buf, rate, barT + e * beat / 2f, Freq(chord[e % 3] + 12 + (e >= 4 ? 12 : 0)));
                }

                foreach (var m in chord) Pad(buf, rate, barT, 4 * beat, Freq(m));
            }

            float peak = 0f;
            foreach (var s in buf) peak = Mathf.Max(peak, Mathf.Abs(s));
            if (peak > 0f) for (int i = 0; i < n; i++) buf[i] *= 0.85f / peak;
            return buf;
        }

        static float Freq(int midi) => 440f * Mathf.Pow(2f, (midi - 69) / 12f);

        static void Add(float[] buf, int rate, float t0, float dur, System.Func<float, float> f)
        {
            int start = (int)(t0 * rate);
            int len = (int)(dur * rate);
            for (int i = 0; i < len; i++)
            {
                int j = (start + i) % buf.Length;   // wrap tails into the loop start
                buf[j] += f(i / (float)rate);
            }
        }

        static void Kick(float[] buf, int rate, float t0)
        {
            float phase = 0f;
            Add(buf, rate, t0, 0.35f, t =>
            {
                float f = 45f + 105f * Mathf.Exp(-t * 30f);
                phase += 2f * Mathf.PI * f / rate;
                return 0.9f * Mathf.Sin(phase) * Mathf.Exp(-t / 0.16f);
            });
        }

        static void Clap(float[] buf, int rate, float t0, System.Random rng) =>
            Add(buf, rate, t0, 0.25f, t =>
                0.32f * ((float)rng.NextDouble() * 2f - 1f) * Mathf.Exp(-t / 0.06f)
                + 0.18f * Mathf.Sin(2f * Mathf.PI * 190f * t) * Mathf.Exp(-t / 0.04f));

        static void Hat(float[] buf, int rate, float t0, System.Random rng, float amp)
        {
            float lp = 0f;
            Add(buf, rate, t0, 0.08f, t =>
            {
                float x = (float)rng.NextDouble() * 2f - 1f;
                lp += 0.35f * (x - lp);
                return amp * (x - lp) * Mathf.Exp(-t / 0.022f);
            });
        }

        static void Bass(float[] buf, int rate, float t0, float dur, float f)
        {
            float lp = 0f;
            Add(buf, rate, t0, dur, t =>
            {
                float saw = 2f * (f * t - Mathf.Floor(f * t + 0.5f));
                lp += 0.09f * (saw - lp);
                float env = Mathf.Min(1f, t / 0.005f) * Mathf.Lerp(1f, 0.6f, t / dur) * Mathf.Min(1f, (dur - t) / 0.02f);
                return 0.32f * lp * env;
            });
        }

        static void Pluck(float[] buf, int rate, float t0, float f) =>
            Add(buf, rate, t0, 0.3f, t =>
            {
                float ph = f * t - Mathf.Floor(f * t);
                float tri = 4f * Mathf.Abs(ph - 0.5f) - 1f;
                return 0.07f * tri * Mathf.Min(1f, t / 0.003f) * Mathf.Exp(-t / 0.1f);
            });

        static void Pad(float[] buf, int rate, float t0, float dur, float f) =>
            Add(buf, rate, t0, dur, t =>
            {
                float env = Mathf.Min(1f, t / 0.35f) * Mathf.Min(1f, (dur - t) / 0.25f);
                float s = Mathf.Sin(2f * Mathf.PI * f * t) + 0.6f * Mathf.Sin(2f * Mathf.PI * f * 1.003f * t);
                return 0.045f * s * env;
            });
    }
}
