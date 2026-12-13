using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

// In-game HUD (UI Toolkit, GameHud.uxml / GameHud.uss): score panel, progress bar,
// big combo counter, floating "+points" / "MISS" labels, end-of-level result card.
// Only reads gameplay state and listens to StrikeJudge / TargetSpawner events.
[RequireComponent(typeof(UIDocument))]
public class GameHud : MonoBehaviour
{
    public ScoreKeeper score;
    public StrikeJudge judge;
    public TargetSpawner spawner;
    public Camera cam;

    [Header("Floating labels")]
    public float floatRisePx = 90f;
    public float floatDurationS = 0.8f;

    [Header("Combo banner")]
    [Tooltip("Big combo counter shows from this combo up.")]
    public int comboBannerFrom = 3;

    VisualElement root, progressFill, comboBanner, floatLayer, result;
    Label levelName, scoreL, comboL, multL, ratingL, infoTitle, infoDiff, hitRate, hitMiss;
    Label comboBig, comboRating, resultLevel, resultScore, resultCombo, resultRate;

    int shownCombo = -1;

    struct Floater { public Label label; public float t0; public Vector2 pos; }
    readonly List<Floater> floaters = new List<Floater>();

    void OnEnable()
    {
        if (cam == null) cam = Camera.main;
        root = GetComponent<UIDocument>().rootVisualElement;

        progressFill = root.Q("progress-fill");
        comboBanner = root.Q("combo-banner");
        floatLayer = root.Q("float-layer");
        result = root.Q("result");
        levelName = root.Q<Label>("level-name");
        scoreL = root.Q<Label>("score");
        comboL = root.Q<Label>("combo");
        multL = root.Q<Label>("multiplier");
        ratingL = root.Q<Label>("rating");
        infoTitle = root.Q<Label>("info-title");
        infoDiff = root.Q<Label>("info-difficulty");
        hitRate = root.Q<Label>("hit-rate");
        hitMiss = root.Q<Label>("hit-miss");
        comboBig = root.Q<Label>("combo-big");
        comboRating = root.Q<Label>("combo-rating");
        resultLevel = root.Q<Label>("result-level");
        resultScore = root.Q<Label>("result-score");
        resultCombo = root.Q<Label>("result-combo");
        resultRate = root.Q<Label>("result-rate");

        if (judge != null)
        {
            judge.Scored += OnScored;
            judge.Judged += OnJudged;
        }
        if (spawner != null)
        {
            spawner.LevelStarted += OnLevelStarted;
            spawner.LevelFinished += OnLevelFinished;
            root.Q("swatch-punch").style.backgroundColor = spawner.punchColor;
            root.Q("swatch-block").style.backgroundColor = spawner.blockColor;
            root.Q("swatch-palm").style.backgroundColor = spawner.openPalmColor;
        }
    }

    void OnDisable()
    {
        if (judge != null)
        {
            judge.Scored -= OnScored;
            judge.Judged -= OnJudged;
        }
        if (spawner != null)
        {
            spawner.LevelStarted -= OnLevelStarted;
            spawner.LevelFinished -= OnLevelFinished;
        }
    }

    void Start() => OnLevelStarted();

    void OnLevelStarted()
    {
        var level = spawner != null ? spawner.Level : null;
        string name = level != null ? level.name : "PRACTICE";
        levelName.text = name.ToUpperInvariant();
        infoTitle.text = name;
        infoDiff.text = level != null ? $"{level.difficulty} · {level.notes.Length} lượt" : "Ngẫu nhiên, không giới hạn";
        result.AddToClassList("hidden");
        shownCombo = -1;
    }

    void OnLevelFinished()
    {
        resultLevel.text = spawner.Level != null ? spawner.Level.name : "";
        resultScore.text = score.Score.ToString("N0");
        resultCombo.text = score.BestCombo.ToString();
        resultRate.text = Pct(score.HitRate);
        result.RemoveFromClassList("hidden");
        comboBanner.AddToClassList("faded");
    }

    void OnScored(Vector3 worldPos, int points) => AddFloater($"+{points}", "float-points", worldPos);

    void OnJudged(StrikeResult r, string hand, string kind)
    {
        if (r == StrikeResult.Hit || r == StrikeResult.Ignored || spawner == null || judge == null) return;
        // Place paired results between the lanes.
        float x = hand switch
        {
            StrikeKinds.Both => 0f,
            StrikeKinds.Left => -spawner.laneX,
            _ => spawner.laneX,
        };
        var pos = new Vector3(x, spawner.laneY, judge.hitZoneNearZ + 0.3f);
        AddFloater(r == StrikeResult.Miss ? "MISS" : "SAI", "float-miss", pos);
    }

    void AddFloater(string text, string cls, Vector3 worldPos)
    {
        if (cam == null || root.panel == null) return;
        var label = new Label(text);
        label.AddToClassList("float-label");
        label.AddToClassList(cls);
        label.pickingMode = PickingMode.Ignore;
        floatLayer.Add(label);
        Vector2 p = RuntimePanelUtils.CameraTransformWorldToPanel(root.panel, worldPos, cam);
        floaters.Add(new Floater { label = label, t0 = Time.time, pos = p });
        Place(label, p, 0f);
    }

    static void Place(Label l, Vector2 p, float rise)
    {
        l.style.left = p.x;
        l.style.top = p.y - rise;
    }

    void Update()
    {
        if (score != null) UpdateStats();
        if (spawner != null) progressFill.style.width = Length.Percent(spawner.Progress * 100f);

        for (int i = floaters.Count - 1; i >= 0; i--)
        {
            var f = floaters[i];
            float k = (Time.time - f.t0) / floatDurationS;
            if (k >= 1f)
            {
                f.label.RemoveFromHierarchy();
                floaters.RemoveAt(i);
                continue;
            }
            Place(f.label, f.pos, floatRisePx * (1f - (1f - k) * (1f - k)));   // ease-out rise
            f.label.style.opacity = k < 0.6f ? 1f : 1f - (k - 0.6f) / 0.4f;
        }

        var kb = Keyboard.current;
        if (kb != null && kb.rKey.wasPressedThisFrame && spawner != null && spawner.Finished)
        {
            score.ResetAll();
            spawner.StartLevel();
        }
    }

    void UpdateStats()
    {
        scoreL.text = score.Score.ToString("N0");
        comboL.text = score.Combo.ToString();
        multL.text = $"x{score.Multiplier}";
        ratingL.text = Rating(score.Combo);
        hitRate.text = score.Hits + score.Misses == 0 ? "-" : Pct(score.HitRate);
        hitMiss.text = $"{score.Hits} trúng · {score.Misses} trượt";

        if (score.Combo == shownCombo) return;
        bool up = score.Combo > shownCombo;
        shownCombo = score.Combo;
        comboBig.text = shownCombo.ToString();
        comboRating.text = Rating(shownCombo);

        if (shownCombo >= comboBannerFrom)
        {
            comboBanner.RemoveFromClassList("faded");
            if (up)
            {
                comboBanner.AddToClassList("pop");
                comboBanner.schedule.Execute(() => comboBanner.RemoveFromClassList("pop")).StartingIn(90);
            }
        }
        else comboBanner.AddToClassList("faded");
    }

    static string Rating(int combo) =>
        combo >= 40 ? "UNSTOPPABLE!" :
        combo >= 25 ? "EXCELLENT!" :
        combo >= 15 ? "GREAT!" :
        combo >= 5 ? "NICE!" : "";

    static string Pct(float rate) => $"{Mathf.RoundToInt(rate * 100f)}%";
}
