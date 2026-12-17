using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

// In-game HUD (UI Toolkit, GameHud.uxml / GameHud.uss): score panel, progress bar,
// big combo counter, floating "+points" / "MISS" labels, and the screens driven by GameFlow
// (menu, countdown, pause, result). Only reads gameplay state and listens to events.
// Without a GameFlow the HUD works as before: result card at the end, R to replay.
[RequireComponent(typeof(UIDocument))]
public class GameHud : MonoBehaviour
{
    public ScoreKeeper score;
    public StrikeJudge judge;
    public TargetSpawner spawner;
    public GameFlow flow;
    public FeverMode fever;
    public Camera cam;

    [Header("Floating labels")]
    public float floatRisePx = 90f;
    public float floatDurationS = 0.8f;

    [Header("Result stars (hit rate needed for 1, 2, 3 stars)")]
    public float oneStar = 0.5f;
    public float twoStars = 0.75f;
    public float threeStars = 0.9f;

    [Header("Combo banner")]
    [Tooltip("Big combo counter shows from this combo up.")]
    public int comboBannerFrom = 3;

    VisualElement root, progressFill, comboBanner, floatLayer, result, menu, countdown, pause, resultButtons;
    VisualElement board, boardRows, resultStars;
    Label levelName, scoreL, comboL, multL, ratingL, infoTitle, infoDiff, hitRate, hitMiss;
    Label comboBig, comboRating, resultLevel, resultScore, resultCombo, resultRate, resultBest, resultHint;
    Label menuLevel, menuLevelSub, menuBest, countdownNum, resultRank, boardLevel, boardEmpty;

    int shownCombo = -1;
    int shownCount = -1;
    FlowState prevState = FlowState.Menu;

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
        menu = root.Q("menu");
        countdown = root.Q("countdown");
        pause = root.Q("pause");
        resultButtons = root.Q("result-buttons");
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
        resultBest = root.Q<Label>("result-best");
        resultHint = root.Q<Label>("result-hint");
        menuLevel = root.Q<Label>("menu-level");
        menuLevelSub = root.Q<Label>("menu-level-sub");
        menuBest = root.Q<Label>("menu-best");
        countdownNum = root.Q<Label>("countdown-num");
        resultRank = root.Q<Label>("result-rank");
        board = root.Q("board");
        boardRows = root.Q("board-rows");
        boardLevel = root.Q<Label>("board-level");
        boardEmpty = root.Q<Label>("board-empty");
        resultStars = root.Q("result-stars");

        if (judge != null)
        {
            judge.Scored += OnScored;
            judge.Judged += OnJudged;
            judge.Graded += OnGraded;
        }
        if (fever != null) fever.Changed += OnFever;
        if (spawner != null)
        {
            spawner.LevelStarted += OnLevelStarted;
            spawner.LevelFinished += OnLevelFinished;
            Paint("swatch-punch", spawner.punchColor);
            Paint("swatch-block", spawner.blockColor);
            Paint("swatch-palm", spawner.openPalmColor);
            Paint("menu-swatch-punch", spawner.punchColor);
            Paint("menu-swatch-block", spawner.blockColor);
            Paint("menu-swatch-palm", spawner.openPalmColor);
        }
        if (flow != null)
        {
            flow.StateChanged += ApplyState;
            Click("btn-start", flow.StartCountdown);
            Click("btn-quit", flow.Quit);
            Click("btn-resume", flow.Resume);
            Click("btn-pause-menu", flow.BackToMenu);
            Click("btn-replay", flow.StartCountdown);
            Click("btn-result-menu", flow.BackToMenu);
            resultHint.text = "Xoè tay hoặc Enter để chơi lại · M về menu";
        }
        else
        {
            resultButtons.AddToClassList("hidden");
        }
    }

    void OnDisable()
    {
        if (judge != null)
        {
            judge.Scored -= OnScored;
            judge.Judged -= OnJudged;
            judge.Graded -= OnGraded;
        }
        if (fever != null) fever.Changed -= OnFever;
        if (spawner != null)
        {
            spawner.LevelStarted -= OnLevelStarted;
            spawner.LevelFinished -= OnLevelFinished;
        }
        if (flow != null) flow.StateChanged -= ApplyState;
    }

    void Start()
    {
        OnLevelStarted();
        if (flow != null) ApplyState(flow.State);
    }

    void Paint(string name, Color c)
    {
        var e = root.Q(name);
        if (e != null) e.style.backgroundColor = c;
    }

    void Click(string name, System.Action action)
    {
        var b = root.Q<Button>(name);
        if (b != null) b.clicked += action;
    }

    // ---------- screens ----------

    void ApplyState(FlowState s)
    {
        bool go = s == FlowState.Playing && prevState == FlowState.Countdown;
        prevState = s;
        root.EnableInClassList("in-menu", s == FlowState.Menu);
        root.EnableInClassList("in-result", s == FlowState.Result);
        board.EnableInClassList("hidden", flow == null || (s != FlowState.Menu && s != FlowState.Result));
        menu.EnableInClassList("hidden", s != FlowState.Menu);
        countdown.EnableInClassList("hidden", s != FlowState.Countdown && !go);
        countdown.Q<Label>(className: "countdown-hint").EnableInClassList("hidden", go);
        if (go)
        {
            countdownNum.text = "GO!";
            countdown.schedule.Execute(() =>
            {
                if (flow.State != FlowState.Countdown) countdown.AddToClassList("hidden");
            }).StartingIn(600);
        }
        pause.EnableInClassList("hidden", s != FlowState.Paused);
        result.EnableInClassList("hidden", s != FlowState.Result);

        switch (s)
        {
            case FlowState.Menu:
                FillMenu();
                FillBoard(0);
                ClearFloaters();
                break;
            case FlowState.Countdown:
                OnLevelStarted();
                ClearFloaters();
                shownCount = -1;
                comboBanner.AddToClassList("faded");
                if (spawner != null) progressFill.style.width = Length.Percent(0f);
                break;
            case FlowState.Result:
                FillResult();
                FillBoard(flow.LastRank);
                comboBanner.AddToClassList("faded");
                break;
        }
    }

    void FillMenu()
    {
        var level = spawner != null ? spawner.Level : null;
        menuLevel.text = level != null ? level.name : "Luyện tập";
        menuLevelSub.text = level != null
            ? $"{level.difficulty} · {level.notes.Length} hình · {level.DurationMs / 1000} giây"
            : "Ngẫu nhiên, không giới hạn";
        menuBest.text = flow != null && flow.BestScore > 0 ? flow.BestScore.ToString("N0") : "-";
    }

    void FillResult()
    {
        resultLevel.text = spawner != null && spawner.Level != null ? spawner.Level.name : "";
        resultScore.text = score.Score.ToString("N0");
        resultCombo.text = score.BestCombo.ToString();
        resultRate.text = Pct(score.HitRate);
        if (flow == null) resultBest.text = "";
        else resultBest.text = flow.NewBest ? "KỶ LỤC MỚI!" : $"Kỷ lục: {flow.BestScore:N0}";
        resultRank.text = flow == null ? ""
            : flow.LastRank > 0 ? $"Hạng #{flow.LastRank} trên bảng xếp hạng"
            : $"Chưa vào top {Leaderboard.MaxEntries}";
        if (judge != null && judge.Perfects > 0) resultRank.text += $" · {judge.Perfects} PERFECT";
        ShowStars(Stars(score.HitRate));
    }

    public int Stars(float hitRate) =>
        hitRate >= threeStars ? 3 : hitRate >= twoStars ? 2 : hitRate >= oneStar ? 1 : 0;

    // Three stars pop in one after another; earned ones are gold, the rest stay as dim outlines.
    void ShowStars(int earned)
    {
        if (resultStars == null) return;
        resultStars.Clear();
        for (int i = 0; i < 3; i++)
        {
            bool on = i < earned;
            var star = new VisualElement { pickingMode = PickingMode.Ignore };
            star.AddToClassList("star");
            star.generateVisualContent += ctx => DrawStar(ctx, on);
            resultStars.Add(star);
            star.schedule.Execute(() => star.AddToClassList("shown")).StartingIn(350 + 280 * i);
        }
    }

    static readonly Color StarGold = new Color(1f, 0.84f, 0.25f);
    static readonly Color StarGlow = new Color(1f, 0.3f, 0.85f);
    static readonly Color StarDim = new Color(1f, 1f, 1f, 0.18f);

    static void DrawStar(MeshGenerationContext ctx, bool on)
    {
        var r = ctx.visualElement.contentRect;
        var c = r.center;
        float outer = Mathf.Min(r.width, r.height) * 0.48f, inner = outer * 0.45f;
        var p = ctx.painter2D;
        p.BeginPath();
        for (int k = 0; k < 10; k++)
        {
            float a = Mathf.PI / 2f + k * Mathf.PI / 5f;
            float rad = k % 2 == 0 ? outer : inner;
            var pt = new Vector2(c.x + Mathf.Cos(a) * rad, c.y - Mathf.Sin(a) * rad);
            if (k == 0) p.MoveTo(pt); else p.LineTo(pt);
        }
        p.ClosePath();
        if (on)
        {
            p.fillColor = StarGold;
            p.Fill();
        }
        p.lineWidth = on ? 3f : 2f;
        p.strokeColor = on ? StarGlow : StarDim;
        p.Stroke();
    }

    // Top runs of this level; `current` (1-based rank) is highlighted, 0 = none.
    void FillBoard(int current)
    {
        if (flow == null) return;
        boardLevel.text = flow.LevelKey;
        boardRows.Clear();
        var top = flow.TopRuns;
        boardEmpty.EnableInClassList("hidden", top.Count > 0);
        for (int i = 0; i < top.Count; i++)
        {
            var e = top[i];
            var row = new VisualElement();
            row.AddToClassList("board-row");
            if (i + 1 == current) row.AddToClassList("current");
            row.Add(BoardLabel($"#{i + 1}", "board-rank"));
            row.Add(BoardLabel(e.score.ToString("N0"), "board-score"));
            row.Add(BoardLabel($"combo {e.bestCombo} · {Pct(e.hitRate)}", "board-detail"));
            var when = e.LocalTime;
            row.Add(BoardLabel(when == System.DateTime.MinValue ? "" : when.ToString("dd/MM HH:mm"), "board-date"));
            boardRows.Add(row);
        }
    }

    static Label BoardLabel(string text, string cls)
    {
        var l = new Label(text);
        l.AddToClassList(cls);
        l.pickingMode = PickingMode.Ignore;
        return l;
    }

    void OnLevelStarted()
    {
        var level = spawner != null ? spawner.Level : null;
        string name = level != null ? level.name : "PRACTICE";
        levelName.text = name.ToUpperInvariant();
        infoTitle.text = name;
        infoDiff.text = level != null ? $"{level.difficulty} · {level.notes.Length} lượt" : "Ngẫu nhiên, không giới hạn";
        if (flow == null) result.AddToClassList("hidden");
        shownCombo = -1;
    }

    void OnLevelFinished()
    {
        if (flow != null) return;   // GameFlow shows the result screen
        FillResult();
        result.RemoveFromClassList("hidden");
        comboBanner.AddToClassList("faded");
    }

    // ---------- floating labels ----------

    void OnScored(Vector3 worldPos, int points) => AddFloater($"+{points}", "float-points", worldPos);

    void OnGraded(Vector3 worldPos, HitGrade grade)
    {
        string cls = grade == HitGrade.Perfect ? "grade-perfect" : grade == HitGrade.Great ? "grade-great" : "grade-good";
        AddFloater(grade.ToString().ToUpperInvariant(), "float-grade " + cls, worldPos, -46f);
    }

    void OnFever(bool on)
    {
        root.EnableInClassList("fever", on);
    }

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

    // cls may hold several classes separated by spaces; dy shifts the label up (negative) or down in px.
    void AddFloater(string text, string cls, Vector3 worldPos, float dy = 0f)
    {
        if (cam == null || root.panel == null) return;
        var label = new Label(text);
        label.AddToClassList("float-label");
        foreach (var c in cls.Split(' ')) label.AddToClassList(c);
        label.pickingMode = PickingMode.Ignore;
        floatLayer.Add(label);
        Vector2 p = RuntimePanelUtils.CameraTransformWorldToPanel(root.panel, worldPos, cam);
        p.y += dy;
        floaters.Add(new Floater { label = label, t0 = Time.time, pos = p });
        Place(label, p, 0f);
    }

    void ClearFloaters()
    {
        foreach (var f in floaters) f.label.RemoveFromHierarchy();
        floaters.Clear();
    }

    static void Place(Label l, Vector2 p, float rise)
    {
        l.style.left = p.x;
        l.style.top = p.y - rise;
    }

    // ---------- per frame ----------

    void Update()
    {
        if (score != null) UpdateStats();
        if (spawner != null && spawner.Running) progressFill.style.width = Length.Percent(spawner.Progress * 100f);
        if (flow != null && flow.State == FlowState.Countdown) UpdateCountdown();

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

        // Without GameFlow: R replays after the level.
        var kb = Keyboard.current;
        if (flow == null && kb != null && kb.rKey.wasPressedThisFrame && spawner != null && spawner.Finished)
        {
            score.ResetAll();
            spawner.StartLevel();
        }
        else if (flow != null && kb != null && kb.rKey.wasPressedThisFrame && flow.State == FlowState.Result)
        {
            flow.StartCountdown();
        }
    }

    void UpdateCountdown()
    {
        int n = Mathf.CeilToInt(flow.CountdownLeftMs / 1000f);
        if (n == shownCount) return;
        shownCount = n;
        countdownNum.text = n > 0 ? n.ToString() : "GO!";
        countdownNum.AddToClassList("pop");
        countdownNum.schedule.Execute(() => countdownNum.RemoveFromClassList("pop")).StartingIn(60);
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

        bool playing = flow == null || flow.State == FlowState.Playing;
        if (shownCombo >= comboBannerFrom && playing)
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
