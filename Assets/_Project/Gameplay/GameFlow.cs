using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

public enum FlowState { Menu, Countdown, Playing, Paused, Result }

// Game screens: Menu -> Countdown -> Playing (<-> Paused) -> Result -> Countdown / Menu.
// The player in front of the webcam needs no keyboard: an OPEN_PALM strike (either hand)
// starts the level from the menu and replays it from the result screen.
// Keyboard: Enter/Space = start/replay, Esc = pause/resume, M = back to menu (paused/result).
// Every finished run goes into the local Leaderboard (top 10 per level, JSON file).
// The old PlayerPrefs best score (Sprint 4) is still read and written, so it is not lost.
public class GameFlow : MonoBehaviour
{
    public TargetSpawner spawner;
    public ScoreKeeper score;
    public StrikeJudge judge;
    public MusicPlayer music;

    [Tooltip("Open in the menu. Off = start the level straight away (old behaviour).")]
    public bool startInMenu = true;
    public int countdownMs = 3000;
    [Tooltip("Strike kind that starts / replays the level from the menu and result screens.")]
    public string startGesture = StrikeKinds.OpenPalm;
    [Tooltip("Ignore start gestures for this long after entering a screen, so the last strike of a level does not restart it.")]
    public int gestureLockMs = 1500;

    public FlowState State { get; private set; } = FlowState.Menu;
    public float CountdownLeftMs { get; private set; }
    public bool NewBest { get; private set; }
    public int LastRank { get; private set; }   // rank of the last finished run, 0 = off the board
    public int BestScore => Mathf.Max(PlayerPrefs.GetInt(BestKey, 0), Board.Best(LevelKey));
    public IReadOnlyList<Leaderboard.Entry> TopRuns => Board.Top(LevelKey);
    public Leaderboard Board => board ??= new Leaderboard();

    public event Action<FlowState> StateChanged;

    float stateEnteredAt;
    Leaderboard board;

    public string LevelKey => spawner != null && spawner.Level != null ? spawner.Level.name : "practice";
    string BestKey => "punchAR.best." + LevelKey;

    void Awake()
    {
        // GameFlow decides when the level starts.
        if (spawner != null) spawner.spawnOnStart = false;
    }

    void OnEnable()
    {
        if (judge != null) judge.Judged += OnJudged;
        if (spawner != null) spawner.LevelFinished += OnLevelFinished;
    }

    void OnDisable()
    {
        if (judge != null) judge.Judged -= OnJudged;
        if (spawner != null) spawner.LevelFinished -= OnLevelFinished;
        Time.timeScale = 1f;
        AudioListener.pause = false;
    }

    void Start()
    {
        if (startInMenu) Enter(FlowState.Menu);
        else StartCountdown();
    }

    public void StartCountdown()
    {
        if (spawner != null) spawner.StopLevel();
        if (score != null) score.ResetAll();
        if (judge != null) judge.ResetGrades();
        if (music != null) music.Stop();
        NewBest = false;
        LastRank = 0;
        CountdownLeftMs = countdownMs;
        SetPaused(false);
        Enter(FlowState.Countdown);
    }

    public void Pause()
    {
        if (State != FlowState.Playing) return;
        SetPaused(true);
        Enter(FlowState.Paused);
    }

    public void Resume()
    {
        if (State != FlowState.Paused) return;
        SetPaused(false);
        Enter(FlowState.Playing);
    }

    public void BackToMenu()
    {
        SetPaused(false);
        if (spawner != null) spawner.StopLevel();
        if (music != null) music.Stop();
        Enter(FlowState.Menu);
    }

    public void Quit()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    void Update()
    {
        if (State == FlowState.Countdown)
        {
            CountdownLeftMs -= Time.unscaledDeltaTime * 1000f;
            if (CountdownLeftMs <= 0f)
            {
                CountdownLeftMs = 0f;
                if (spawner != null) spawner.StartLevel();
                if (music != null) music.PlayForLevel(spawner);
                Enter(FlowState.Playing);
            }
        }
        ReadKeyboard();
    }

    void ReadKeyboard()
    {
        var kb = Keyboard.current;
        if (kb == null) return;
        bool confirm = kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame;
        switch (State)
        {
            case FlowState.Menu:
            case FlowState.Result:
                if (confirm) StartCountdown();
                else if (State == FlowState.Result && kb.mKey.wasPressedThisFrame) BackToMenu();
                break;
            case FlowState.Playing:
                if (kb.escapeKey.wasPressedThisFrame) Pause();
                break;
            case FlowState.Paused:
                if (kb.escapeKey.wasPressedThisFrame || confirm) Resume();
                else if (kb.mKey.wasPressedThisFrame) BackToMenu();
                break;
        }
    }

    void OnJudged(StrikeResult r, string hand, string kind)
    {
        if (State != FlowState.Menu && State != FlowState.Result) return;
        if (kind != startGesture) return;
        if ((Time.unscaledTime - stateEnteredAt) * 1000f < gestureLockMs) return;
        StartCountdown();
    }

    void OnLevelFinished()
    {
        if (score != null)
        {
            int previousBest = BestScore;
            LastRank = Board.Add(LevelKey, new Leaderboard.Entry
            {
                score = score.Score,
                bestCombo = score.BestCombo,
                hits = score.Hits,
                misses = score.Misses,
                hitRate = score.HitRate,
            });
            if (score.Score > previousBest)
            {
                PlayerPrefs.SetInt(BestKey, score.Score);
                PlayerPrefs.Save();
                NewBest = true;
            }
        }
        if (music != null) music.FadeOut();
        Enter(FlowState.Result);
    }

    void SetPaused(bool paused)
    {
        Time.timeScale = paused ? 0f : 1f;
        AudioListener.pause = paused;
    }

    void Enter(FlowState s)
    {
        State = s;
        stateEnteredAt = Time.unscaledTime;
        StateChanged?.Invoke(s);
    }
}
