using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

public enum FlowState { Menu, Countdown, Playing, Paused, Result }

// Game screens: Menu -> Countdown -> Playing (<-> Paused) -> Result -> Countdown / Menu.
// The player in front of the webcam needs no keyboard: an OPEN_PALM strike (either hand)
// starts the level from the menu and replays it from the result screen.
// A PUNCH_STRAIGHT in the menu selects the previous (left hand) or next (right hand) level; on the
// result screen the right hand goes on to the next level once it is unlocked.
// Keyboard: Enter/Space = start/replay, 1..9 = select level, T = practice level, N = next level, Esc = pause/resume,
// M = back to menu (paused/result).
// Levels unlock in order: a level opens when the best score of the one before it reaches its
// unlockScore (level JSON). Derived from the saved best scores, so nothing extra is stored.
// Every finished run goes into the local Leaderboard (top 10 per level, JSON file), except the
// practice level and runs played by AutoPlayer.
// When the webcam signal is lost during a level the game pauses; an OPEN_PALM strike resumes it.
// The old PlayerPrefs best score (Sprint 4) is still read and written, so it is not lost.
public class GameFlow : MonoBehaviour
{
    public TargetSpawner spawner;
    public ScoreKeeper score;
    public StrikeJudge judge;
    public MusicPlayer music;
    [Tooltip("Optional. Pauses the level when the webcam signal is lost.")]
    public PlayerSignal signal;
    [Tooltip("Optional. Runs it took part in are not saved.")]
    public AutoPlayer autoPlayer;
    [Tooltip("Level JSON files in order. Empty = only the spawner's own level.")]
    public TextAsset[] levelFiles = new TextAsset[0];

    [Tooltip("Open in the menu. Off = start the level straight away (old behaviour).")]
    public bool startInMenu = true;
    public int countdownMs = 3000;
    [Tooltip("Strike kind that starts / replays the level from the menu and result screens.")]
    public string startGesture = StrikeKinds.OpenPalm;
    [Tooltip("Strike kind that switches level: left hand = previous, right hand = next.")]
    public string selectGesture = StrikeKinds.PunchStraight;
    [Tooltip("Ignore start gestures for this long after entering a screen, so the last strike of a level does not restart it.")]
    public int gestureLockMs = 1500;
    [Tooltip("Pause the level after this long without a message from Python (ms). 0 = never.")]
    public int signalLostMs = 2000;

    public FlowState State { get; private set; } = FlowState.Menu;
    public float CountdownLeftMs { get; private set; }
    public bool NewBest { get; private set; }
    public int LastRank { get; private set; }   // rank of the last finished run, 0 = off the board
    public bool AutoPlayed { get; private set; }     // AutoPlayer was on during this run
    public bool PausedBySignal { get; private set; } // paused because the webcam signal was lost
    public bool IsPractice => spawner != null && spawner.Level != null && spawner.Level.practice;
    public bool JustUnlockedNext { get; private set; }   // the last finished run opened the next level
    public int BestScore => BestOf(LevelKey);
    public IReadOnlyList<Leaderboard.Entry> TopRuns => Board.Top(LevelKey);
    public Leaderboard Board => board ??= new Leaderboard();

    public event Action<FlowState> StateChanged;
    public event Action LevelSelected;
    public event Action<int> LevelLocked;   // tried to select this locked level

    float stateEnteredAt;
    Leaderboard board;
    // NonSerialized: a script reload in the Editor would otherwise restore null as an empty list.
    [NonSerialized] List<LevelData> levels;

    // Loaded on first use, because the HUD may ask before this Awake has run.
    public IReadOnlyList<LevelData> Levels
    {
        get
        {
            if (levels != null) return levels;
            levels = new List<LevelData>();
            foreach (var f in levelFiles)
                if (f != null) levels.Add(LevelData.FromAsset(f));
            if (levels.Count == 0 && spawner != null && spawner.levelFile != null)
                levels.Add(LevelData.FromAsset(spawner.levelFile));
            return levels;
        }
    }

    public int Selected { get; private set; }
    public bool HasNext => Selected + 1 < Levels.Count;
    public bool NextUnlocked => HasNext && IsUnlocked(Selected + 1);

    public bool IsUnlocked(int i) =>
        i == 0 || (IsUnlocked(i - 1) && BestOf(Levels[i - 1].name) >= Levels[i].unlockScore);

    public int BestOf(string levelName) =>
        Mathf.Max(PlayerPrefs.GetInt(BestPrefix + levelName, 0), Board.Best(levelName));

    public string LevelKey => spawner != null && spawner.Level != null ? spawner.Level.name : "practice";
    const string BestPrefix = "punchAR.best.";

    void Awake()
    {
        // GameFlow decides when the level starts.
        if (spawner != null) spawner.spawnOnStart = false;
        // Keep running while another window (e.g. the Python console) has the focus.
        Application.runInBackground = true;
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
        Selected = Mathf.Max(0, Array.FindIndex(ToArray(Levels), l => !l.practice));
        if (spawner != null && Levels.Count > 0) spawner.SetLevel(Levels[Selected]);
        if (startInMenu) Enter(FlowState.Menu);
        else StartCountdown();
    }

    // Menu only. False when the level is locked or does not exist.
    public bool Select(int i)
    {
        if (State != FlowState.Menu || i < 0 || i >= Levels.Count) return false;
        return SetSelected(i);
    }

    // Result screen: straight on to the next level.
    public void PlayNext()
    {
        if (State != FlowState.Result || !HasNext || !SetSelected(Selected + 1)) return;
        StartCountdown();
    }

    bool SetSelected(int i)
    {
        if (!IsUnlocked(i))
        {
            LevelLocked?.Invoke(i);
            return false;
        }
        Selected = i;
        if (spawner != null) spawner.SetLevel(Levels[i]);
        LevelSelected?.Invoke();
        return true;
    }

    public void StartCountdown()
    {
        if (spawner != null) spawner.StopLevel();
        if (score != null) score.ResetAll();
        if (judge != null) judge.ResetGrades();
        if (music != null) music.Stop();
        NewBest = false;
        AutoPlayed = false;
        JustUnlockedNext = false;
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

    // The player walked off, or Python / the webcam stopped: do not let the level run on.
    void PauseWhenSignalLost()
    {
        if (signal == null || signalLostMs <= 0 || !signal.Seen || signal.SilentSeconds * 1000f < signalLostMs) return;
        signal.Forget();   // resuming with the keyboard must not pause again at once
        PausedBySignal = true;
        Pause();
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
        else if (State == FlowState.Playing)
        {
            if (autoPlayer != null && autoPlayer.active) AutoPlayed = true;
            PauseWhenSignalLost();
        }
        ReadKeyboard();
    }

    // Keys 1..9 = numbered levels, T = practice level.
    void ReadLevelKeys(Keyboard kb)
    {
        int number = 0;
        for (int i = 0; i < Levels.Count && number < 9; i++)
        {
            bool pressed = Levels[i].practice
                ? kb.tKey.wasPressedThisFrame
                : kb[Key.Digit1 + number].wasPressedThisFrame || kb[Key.Numpad1 + number].wasPressedThisFrame;
            if (!Levels[i].practice) number++;
            if (pressed) Select(i);
        }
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
                else if (State == FlowState.Result && kb.nKey.wasPressedThisFrame) PlayNext();
                else if (State == FlowState.Menu) ReadLevelKeys(kb);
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
        bool signalPause = State == FlowState.Paused && PausedBySignal;
        if (State != FlowState.Menu && State != FlowState.Result && !signalPause) return;
        if ((Time.unscaledTime - stateEnteredAt) * 1000f < gestureLockMs) return;
        if (signalPause)
        {
            if (kind == startGesture) Resume();
        }
        else if (kind == startGesture) StartCountdown();
        else if (kind == selectGesture)
        {
            bool next = hand == StrikeKinds.Right;
            if (State == FlowState.Menu) Select(Selected + (next ? 1 : -1));
            else if (next) PlayNext();
        }
    }

    void OnLevelFinished()
    {
        if (score != null && !AutoPlayed && !IsPractice)
        {
            int previousBest = BestScore;
            bool nextWasOpen = NextUnlocked;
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
                PlayerPrefs.SetInt(BestPrefix + LevelKey, score.Score);
                PlayerPrefs.Save();
                NewBest = true;
            }
            JustUnlockedNext = !nextWasOpen && NextUnlocked;
        }
        if (music != null) music.FadeOut();
        Enter(FlowState.Result);
    }

    void SetPaused(bool paused)
    {
        Time.timeScale = paused ? 0f : 1f;
        AudioListener.pause = paused;
        if (judge != null) judge.Paused = paused;
        if (!paused) PausedBySignal = false;
    }

    static LevelData[] ToArray(IReadOnlyList<LevelData> list) => new List<LevelData>(list).ToArray();

    void Enter(FlowState s)
    {
        State = s;
        stateEnteredAt = Time.unscaledTime;
        StateChanged?.Invoke(s);
    }
}
