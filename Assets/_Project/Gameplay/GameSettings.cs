using UnityEngine;

// Player settings, kept between sessions (PlayerPrefs). Volumes are 0..1 and multiply the mix set
// in MusicPlayer / GameAudio.
public static class GameSettings
{
    const string MusicKey = "punchAR.volume.music";
    const string SfxKey = "punchAR.volume.sfx";
    const string ArKey = "punchAR.background.ar";

    public static float MusicVolume
    {
        get => PlayerPrefs.GetFloat(MusicKey, 1f);
        set => PlayerPrefs.SetFloat(MusicKey, Mathf.Clamp01(value));
    }

    public static float SfxVolume
    {
        get => PlayerPrefs.GetFloat(SfxKey, 1f);
        set => PlayerPrefs.SetFloat(SfxKey, Mathf.Clamp01(value));
    }

    public static bool ArBackground
    {
        get => PlayerPrefs.GetInt(ArKey, 0) == 1;
        set => PlayerPrefs.SetInt(ArKey, value ? 1 : 0);
    }
}
