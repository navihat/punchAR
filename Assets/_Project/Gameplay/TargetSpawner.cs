using System;
using System.Collections.Generic;
using UnityEngine;

// The launcher. Two modes:
//   - levelFile set: launches targets on the schedule in the level JSON (see LevelData).
//   - levelFile empty: one note every spawnIntervalMs (endless practice).
public class TargetSpawner : MonoBehaviour
{
    [Header("Refs")]
    public StrikeJudge judge;
    [Tooltip("Target prefab (Duy, Assets/_Project/Targets/). Empty = use a plain cube.")]
    public GameObject targetPrefab;
    [Tooltip("Material for the fallback cube; tinted per kind.")]
    public Material targetMaterial;

    [Header("Level")]
    [Tooltip("Level JSON (Assets/_Project/Gameplay/Levels/). Empty = random endless mode.")]
    public TextAsset levelFile;
    public bool spawnOnStart = true;

    [Header("Random mode")]
    public int spawnIntervalMs = 1000;
    public float speed = 5f;            // world units per second
    public string[] kinds = { StrikeKinds.PunchStraight };

    [Header("Lanes (world space)")]
    public float spawnZ = 25f;
    public float laneX = 0.45f;         // left lane at -laneX, right lane at +laneX
    public float laneY = 1.3f;
    public float targetSize = 0.35f;

    [Header("Colors per kind")]
    public Color punchColor = new Color(1f, 0.55f, 0.1f);
    public Color blockColor = new Color(0.2f, 0.5f, 1f);
    public Color openPalmColor = new Color(0.2f, 0.85f, 0.35f);

    public LevelData Level { get; private set; }
    public bool Running { get; private set; }
    public bool Finished { get; private set; }
    public float ClockMs { get; private set; }      // level time; negative during lead-in

    // 0..1 through the level (random mode: always 0).
    public float Progress => Level == null || Level.DurationMs <= 0 ? 0f : Mathf.Clamp01(ClockMs / Level.DurationMs);

    public event Action LevelStarted;
    public event Action LevelFinished;
    public event Action<Target> Spawned;   // every launched target (both halves of a BLOCK pair)

    readonly List<(float spawnMs, LevelNote note)> queue = new List<(float, LevelNote)>();
    int nextNote;
    float nextRandomSpawn;
    MaterialPropertyBlock block;
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

    // Load in Awake so the HUD / GameFlow see the level in their Start (Start order is not fixed).
    void Awake()
    {
        if (levelFile != null) Level = LevelData.FromAsset(levelFile);
    }

    void Start()
    {
        if (spawnOnStart) StartLevel();
    }

    // Stops launching and removes flying targets (no hits / misses counted).
    public void StopLevel()
    {
        foreach (var t in Target.Active.ToArray()) t.Discard();
        Running = false;
        Finished = false;
        ClockMs = 0f;
    }

    // Switches to another level (GameFlow's level select); StartLevel launches it.
    public void SetLevel(LevelData level)
    {
        StopLevel();
        Level = level;
    }

    public void StartLevel()
    {
        foreach (var t in Target.Active.ToArray()) t.Discard();
        Finished = false;
        Running = true;
        nextNote = 0;
        queue.Clear();

        if (Level != null)
        {
            float zoneZ = judge != null ? (judge.hitZoneNearZ + judge.hitZoneFarZ) / 2f : 0f;
            float minSpawn = 0f;
            foreach (var n in Level.notes)
            {
                float travelMs = (spawnZ - zoneZ) / n.speed * 1000f;
                float s = n.t - travelMs;
                queue.Add((s, n));
                minSpawn = Mathf.Min(minSpawn, s);
            }
            queue.Sort((a, b) => a.spawnMs.CompareTo(b.spawnMs));
            ClockMs = minSpawn;   // lead-in so the first target can arrive on time
        }
        else
        {
            ClockMs = 0f;
            nextRandomSpawn = spawnIntervalMs;
        }
        LevelStarted?.Invoke();
    }

    void Update()
    {
        if (!Running) return;
        ClockMs += Time.deltaTime * 1000f;

        if (Level == null)
        {
            if (ClockMs < nextRandomSpawn) return;
            nextRandomSpawn += spawnIntervalMs;
            Spawn(UnityEngine.Random.value < 0.5f ? StrikeKinds.Left : StrikeKinds.Right,
                  kinds.Length > 0 ? kinds[UnityEngine.Random.Range(0, kinds.Length)] : StrikeKinds.PunchStraight,
                  speed);
            return;
        }

        while (nextNote < queue.Count && ClockMs >= queue[nextNote].spawnMs)
        {
            var n = queue[nextNote].note;
            Spawn(n.hand, n.kind, n.speed);
            nextNote++;
        }

        if (nextNote >= queue.Count && Target.Active.Count == 0 && ClockMs >= Level.DurationMs)
        {
            Running = false;
            Finished = true;
            LevelFinished?.Invoke();
        }
    }

    public Target Spawn(string hand, string kind, float speed)
    {
        if (kind != StrikeKinds.Block)
            return SpawnSingle(hand, kind, speed);

        Target left = SpawnSingle(StrikeKinds.Left, kind, speed);
        Target right = SpawnSingle(StrikeKinds.Right, kind, speed);
        left.BlockPartner = right;
        right.BlockPartner = left;
        return hand == StrikeKinds.Right ? right : left;
    }

    Target SpawnSingle(string hand, string kind, float speed)
    {
        float x = hand == StrikeKinds.Left ? -laneX : laneX;
        var pos = new Vector3(x, laneY, spawnZ);

        GameObject go;
        if (targetPrefab != null)
        {
            go = Instantiate(targetPrefab, pos, Quaternion.identity, transform);
        }
        else
        {
            go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(go.GetComponent<Collider>());   // hit check does not use physics
            go.transform.SetParent(transform, false);
            go.transform.position = pos;
            go.transform.localScale = Vector3.one * targetSize;
            var r = go.GetComponent<Renderer>();
            if (targetMaterial != null) r.sharedMaterial = targetMaterial;
            block ??= new MaterialPropertyBlock();
            block.SetColor(BaseColorId, ColorFor(kind));
            r.SetPropertyBlock(block);
        }
        go.name = $"Target_{hand}_{kind}";

        if (!go.TryGetComponent(out Target t)) t = go.AddComponent<Target>();
        t.Init(hand, kind, speed, judge != null ? judge.MissZFor(speed) : 0f, judge);
        Spawned?.Invoke(t);
        return t;
    }

    public Color ColorFor(string kind) => kind switch
    {
        StrikeKinds.Block => blockColor,
        StrikeKinds.OpenPalm => openPalmColor,
        _ => punchColor,
    };
}
