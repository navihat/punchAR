using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

// Exports the in-game hit rate for the report (Thai: real-time metrics, Duy: gesture accuracy).
// Every finished run writes to Application.persistentDataPath/results
// (Windows: %USERPROFILE%\AppData\LocalLow\<company>\<product>\results):
//   run_<run_id>.csv  one row per judged strike or miss
//   summary.csv       one row per run, appended
// Plain ASCII, '.' decimals, rates 0..1; a rate is empty when the run had no such note.
//   t_unix_ms   wall clock (Unix epoch ms) when Unity judged it, same clock as "t" in the UDP
//               messages, so rows can be matched with the Python logs.
//   latency_ms  camera -> game: judged time minus the strike message's t, the capture time of the
//               frame that confirmed the gesture. Empty for keyboard, auto-play and misses. Display
//               delay and the time the gesture itself takes are not included.
//   offset_ms   hits only: when the player moved, against the zone centre (> 0 = late), after the
//               StrikeJudge.latencyCompMs correction. A summary median far from 0 means that
//               setting does not fit this machine.
//   result      Hit | WrongKind | WrongHand | Ignored | Miss (see StrikeResult). For Hit and Miss,
//               hand / kind are the note's; otherwise they are what the player did.
//   Ignored     a strike while no target was in reach (early, late or a false trigger).
//   source      python   = strikes came over UDP (webcam pipeline or mock sender)
//               keyboard = no UDP strike in the run
//               auto     = AutoPlayer was on: test data, leave it out of the statistics
// The two targets of a BLOCK count as one note and belong to neither hand.
// level00 is the practice level. Runs abandoned before the end are not written.
public class HitRateExporter : MonoBehaviour
{
    public TargetSpawner spawner;
    public StrikeJudge judge;
    public ScoreKeeper score;
    public GameManager gameManager;
    public AutoPlayer autoPlayer;

    public static string Folder => Path.Combine(Application.persistentDataPath, "results");
    public string LastRunPath { get; private set; }

    struct Row { public long unixMs; public float levelMs; public StrikeResult result; public string hand, kind, grade; public float? latencyMs, offsetMs; }

    readonly List<Row> rows = new List<Row>();
    // Summary rows not on disk yet: kept when summary.csv is locked (open in Excel), retried after the next run.
    readonly List<string> pendingSummary = new List<string>();
    long startMs;
    bool recording, sawAuto, sawUdp;
    HitGrade lastGrade;

    const string RunHeader = "t_unix_ms,level_ms,result,hand,kind,grade,latency_ms,offset_ms";
    const string SummaryHeader =
        "run_id,start_unix_ms,end_unix_ms,source,level,score,best_combo," +
        "notes,hits,misses,hit_rate,wrong_strikes,ignored_strikes,perfect,great,good," +
        "punch_hits,punch_notes,punch_rate,block_hits,block_notes,block_rate,palm_hits,palm_notes,palm_rate," +
        "left_hits,left_notes,left_rate,right_hits,right_notes,right_rate," +
        "latency_p50_ms,latency_p95_ms,latency_p99_ms,offset_p50_ms";

    static long NowMs => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    void OnEnable()
    {
        if (spawner != null)
        {
            spawner.LevelStarted += OnLevelStarted;
            spawner.LevelFinished += OnLevelFinished;
        }
        if (judge != null)
        {
            judge.Graded += OnGraded;
            judge.Judged += OnJudged;
        }
    }

    void OnDisable()
    {
        if (spawner != null)
        {
            spawner.LevelStarted -= OnLevelStarted;
            spawner.LevelFinished -= OnLevelFinished;
        }
        if (judge != null)
        {
            judge.Graded -= OnGraded;
            judge.Judged -= OnJudged;
        }
    }

    void OnLevelStarted()
    {
        rows.Clear();
        startMs = NowMs;
        sawAuto = sawUdp = false;
        recording = spawner.Level != null;   // endless practice never finishes
    }

    // StrikeJudge raises Graded just before Judged for the same hit.
    void OnGraded(Vector3 pos, HitGrade grade) => lastGrade = grade;

    void OnJudged(StrikeResult result, string hand, string kind)
    {
        if (!recording || !spawner.Running || judge.Paused) return;
        long capturedAt = result != StrikeResult.Miss && gameManager != null ? gameManager.CurrentStrikeT : 0;
        if (capturedAt > 0) sawUdp = true;
        if (autoPlayer != null && autoPlayer.active) sawAuto = true;
        long now = NowMs;
        rows.Add(new Row
        {
            unixMs = now,
            levelMs = spawner.ClockMs,
            result = result,
            hand = hand,
            kind = kind,
            grade = result == StrikeResult.Hit ? lastGrade.ToString() : "",
            latencyMs = capturedAt > 0 ? now - capturedAt : (float?)null,
            offsetMs = result == StrikeResult.Hit ? judge.LastOffsetMs : (float?)null,
        });
    }

    void OnLevelFinished()
    {
        if (!recording) return;
        recording = false;
        string level = spawner.Level.id;
        string runId = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + "_" + level;
        pendingSummary.Add(SummaryRow(runId, level));
        try
        {
            Directory.CreateDirectory(Folder);
            string path = Path.Combine(Folder, $"run_{runId}.csv");
            File.WriteAllText(path, RunCsv());
            LastRunPath = path;

            string summary = Path.Combine(Folder, "summary.csv");
            string text = File.Exists(summary) ? "" : SummaryHeader + "\n";
            File.AppendAllText(summary, text + string.Join("\n", pendingSummary) + "\n");
            pendingSummary.Clear();
            Debug.Log($"[HitRateExporter] Saved {path}");
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[HitRateExporter] Could not write to {Folder}: {ex.Message}. " +
                             "The summary row is kept and written after the next run; close the file if it is open in Excel.");
        }
    }

    string RunCsv()
    {
        var sb = new StringBuilder(RunHeader).Append('\n');
        foreach (var r in rows)
            sb.Append(Csv(r.unixMs, Mathf.RoundToInt(r.levelMs), r.result, r.hand, r.kind, r.grade, Ms(r.latencyMs), Ms(r.offsetMs))).Append('\n');
        return sb.ToString();
    }

    string SummaryRow(string runId, string level)
    {
        string source = sawAuto ? "auto" : sawUdp ? "python" : "keyboard";
        var all = Rate(r => true);
        var punch = Rate(r => r.kind == StrikeKinds.PunchStraight);
        var block = Rate(r => r.kind == StrikeKinds.Block);
        var palm = Rate(r => r.kind == StrikeKinds.OpenPalm);
        var left = Rate(r => r.hand == StrikeKinds.Left);
        var right = Rate(r => r.hand == StrikeKinds.Right);
        return Csv(runId, startMs, NowMs, source, level, score.Score, score.BestCombo,
                   all.notes, all.hits, all.notes - all.hits, all.rate,
                   Count(r => r.result == StrikeResult.WrongKind || r.result == StrikeResult.WrongHand),
                   Count(r => r.result == StrikeResult.Ignored),
                   Count(r => r.grade == "Perfect"), Count(r => r.grade == "Great"), Count(r => r.grade == "Good"),
                   punch.hits, punch.notes, punch.rate, block.hits, block.notes, block.rate, palm.hits, palm.notes, palm.rate,
                   left.hits, left.notes, left.rate, right.hits, right.notes, right.rate,
                   Ms(Latency(0.5f)), Ms(Latency(0.95f)), Ms(Latency(0.99f)), Ms(Percentile(r => r.offsetMs, 0.5f)));
    }

    // Camera -> game latency of the current / last run (nearest-rank percentile), null = no UDP strike.
    public float? Latency(float p) => Percentile(r => r.latencyMs, p);

    float? Percentile(Func<Row, float?> value, float p)
    {
        var v = new List<float>();
        foreach (var r in rows) { var x = value(r); if (x.HasValue) v.Add(x.Value); }
        if (v.Count == 0) return null;
        v.Sort();
        return v[Mathf.Clamp(Mathf.CeilToInt(p * v.Count) - 1, 0, v.Count - 1)];
    }

    static string Ms(float? v) => v.HasValue ? v.Value.ToString("0", CultureInfo.InvariantCulture) : "";

    int Count(Predicate<Row> match) => rows.FindAll(match).Count;

    // Notes that match and were either hit or missed.
    (int hits, int notes, string rate) Rate(Predicate<Row> match)
    {
        int hits = Count(r => r.result == StrikeResult.Hit && match(r));
        int notes = hits + Count(r => r.result == StrikeResult.Miss && match(r));
        return (hits, notes, notes == 0 ? "" : ((float)hits / notes).ToString("0.0000", CultureInfo.InvariantCulture));
    }

    static string Csv(params object[] values) =>
        string.Join(",", Array.ConvertAll(values, v => Convert.ToString(v, CultureInfo.InvariantCulture)));
}
