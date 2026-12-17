using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

// Menu "punchAR > Build Sandbox_Thao Scene": builds Assets/Scenes/Sandbox_Thao.unity from code
// (track, launcher, left/right hit zones, gameplay objects, keyboard + UDP strikes).
// Re-run any time to rebuild the scene from scratch; materials are kept and updated.
public static class SandboxThaoBuilder
{
    const string ScenePath = "Assets/Scenes/Sandbox_Thao.unity";
    const string MatFolder = "Assets/_Project/Gameplay/Materials";
    const string LevelPath = "Assets/_Project/Gameplay/Levels/level01.json";
    const string HudPanelPath = "Assets/_Project/UI/HudPanelSettings.asset";
    const string HudUxmlPath = "Assets/_Project/UI/GameHud.uxml";

    [MenuItem("punchAR/Build Sandbox_Thao Scene")]
    public static void Build()
    {
        if (System.IO.File.Exists(ScenePath) &&
            !EditorUtility.DisplayDialog("Sandbox_Thao", $"{ScenePath} already exists. Rebuild it from scratch?", "Rebuild", "Cancel"))
            return;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
        BuildGameplay();

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, ScenePath);
        AssetDatabase.SaveAssets();
        Debug.Log($"[SandboxThaoBuilder] Built {ScenePath}. Press Play, then F/J when a cube is inside a hit zone (P = auto-play).");
    }

    // Adds the gameplay, HUD, audio and environment to the open scene. Also used by MainSceneBuilder.
    public static void BuildGameplay()
    {
        // ---- Materials ----
        var matTrack = Mat("Track", new Color(0.18f, 0.18f, 0.2f));
        var matLine = Mat("LaneLine", new Color(0.9f, 0.9f, 0.9f));
        var matLauncher = Mat("Launcher", new Color(0.35f, 0.35f, 0.4f));
        var matZoneLeft = Mat("HitZoneLeft", new Color(0.2f, 0.6f, 1f, 0.35f), transparent: true);
        var matZoneRight = Mat("HitZoneRight", new Color(1f, 0.3f, 0.3f, 0.35f), transparent: true);
        var matTarget = Mat("Target", Color.white);
        var matGround = Mat("Ground", new Color(0.62f, 0.64f, 0.7f));
        var matPillar = Mat("Pillar", new Color(0.86f, 0.87f, 0.9f));
        var matBackdrop = Mat("Backdrop", new Color(0.72f, 0.74f, 0.8f));
        var matGlow = Mat("Glow", Color.white, unlit: true);   // tinted per object, pulses on the beat

        // ---- Gameplay components first, layout reads their numbers ----
        var gameplay = new GameObject("Gameplay");
        var score = gameplay.AddComponent<ScoreKeeper>();
        var judge = gameplay.AddComponent<StrikeJudge>();
        judge.score = score;
        var debugHud = gameplay.AddComponent<GameplayDebugHud>();
        debugHud.score = score;
        debugHud.judge = judge;
        debugHud.enabled = false;   // replaced by GameHud; kept for quick debugging

        var spawnerGo = new GameObject("TargetSpawner");
        spawnerGo.transform.SetParent(gameplay.transform, false);
        var spawner = spawnerGo.AddComponent<TargetSpawner>();
        spawner.judge = judge;
        spawner.targetMaterial = matTarget;
        spawner.levelFile = AssetDatabase.LoadAssetAtPath<TextAsset>(LevelPath);

        var receiverGo = new GameObject("UdpReceiver");
        var receiver = receiverGo.AddComponent<UdpReceiver>();

        var gm = new GameObject("GameManager").AddComponent<GameManager>();
        gm.receiver = receiver;
        gm.judge = judge;
        var auto = gm.gameObject.AddComponent<AutoPlayer>();
        auto.gameManager = gm;
        auto.judge = judge;

        // ---- Camera: player's eyes at the origin, looking down the track (+Z) ----
        var cam = Camera.main;
        cam.transform.SetPositionAndRotation(new Vector3(0f, 1.4f, 0f), Quaternion.Euler(8f, 0f, 0f));
        cam.fieldOfView = 60f;
        cam.nearClipPlane = 0.1f;

        // ---- Game screens (menu / countdown / pause / result) and music ----
        var music = new GameObject("Music").AddComponent<MusicPlayer>();
        var flow = gameplay.AddComponent<GameFlow>();
        flow.spawner = spawner;
        flow.score = score;
        flow.judge = judge;
        flow.music = music;
        spawner.spawnOnStart = false;   // GameFlow starts the level from the menu

        // ---- HUD (UI Toolkit) and sounds ----
        var hudGo = new GameObject("HUD");
        var doc = hudGo.AddComponent<UIDocument>();
        doc.panelSettings = AssetDatabase.LoadAssetAtPath<PanelSettings>(HudPanelPath);
        doc.visualTreeAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(HudUxmlPath);
        var hud = hudGo.AddComponent<GameHud>();
        hud.score = score;
        hud.judge = judge;
        hud.spawner = spawner;
        hud.flow = flow;
        hud.cam = cam;

        var audio = new GameObject("GameAudio").AddComponent<GameAudio>();
        audio.judge = judge;
        audio.spawner = spawner;
        audio.score = score;

        // ---- Environment ----
        var env = new GameObject("Environment").transform;
        float len = spawner.spawnZ + 5f;

        Box("Track", env, new Vector3(0f, -0.05f, len / 2f), new Vector3(2.4f, 0.1f, len), matTrack);
        Box("CenterLine", env, new Vector3(0f, 0.005f, len / 2f), new Vector3(0.03f, 0.01f, len), matLine);
        Box("EdgeLeft", env, new Vector3(-1.2f, 0.005f, len / 2f), new Vector3(0.03f, 0.01f, len), matLine);
        Box("EdgeRight", env, new Vector3(1.2f, 0.005f, len / 2f), new Vector3(0.03f, 0.01f, len), matLine);

        // Launcher at the far end, one barrel per lane
        var launcherBody = Box("Launcher", env, new Vector3(0f, spawner.laneY, spawner.spawnZ + 0.9f), new Vector3(1.8f, 1.2f, 1f), matLauncher);
        var launcherAnim = env.gameObject.AddComponent<LauncherAnimator>();
        launcherAnim.spawner = spawner;
        launcherAnim.body = launcherBody.transform;
        foreach (var side in new[] { -1f, 1f })
        {
            // Cylinder is 2 units tall along Y; rotated 90° on X it points down the track.
            var barrel = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            barrel.name = side < 0 ? "Barrel_Left" : "Barrel_Right";
            barrel.transform.SetParent(env, false);
            barrel.transform.SetPositionAndRotation(new Vector3(side * spawner.laneX, spawner.laneY, spawner.spawnZ + 0.2f), Quaternion.Euler(90f, 0f, 0f));
            barrel.transform.localScale = new Vector3(0.4f, 0.3f, 0.4f);
            barrel.GetComponent<Renderer>().sharedMaterial = matLine;

            // Muzzle flash, hidden until a launch
            var flash = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            flash.name = side < 0 ? "MuzzleFlash_Left" : "MuzzleFlash_Right";
            flash.transform.SetParent(env, false);
            flash.transform.position = new Vector3(side * spawner.laneX, spawner.laneY, spawner.spawnZ - 0.15f);
            flash.transform.localScale = Vector3.one * 0.01f;
            var flashR = flash.GetComponent<Renderer>();
            flashR.sharedMaterial = matGlow;
            flashR.shadowCastingMode = ShadowCastingMode.Off;
            if (side < 0) { launcherAnim.barrelLeft = barrel.transform; launcherAnim.flashLeft = flashR; }
            else { launcherAnim.barrelRight = barrel.transform; launcherAnim.flashRight = flashR; }
        }

        BuildArena(env, spawner, len, matGround, matPillar, matBackdrop, matGlow);

        // Hit zones: a translucent box per lane between hitZoneNearZ and hitZoneFarZ
        float zoneDepth = judge.hitZoneFarZ - judge.hitZoneNearZ;
        float zoneZ = (judge.hitZoneFarZ + judge.hitZoneNearZ) / 2f;
        var zones = new GameObject("HitZones").transform;
        zones.SetParent(env, false);
        Box("HitZone_Left", zones, new Vector3(-spawner.laneX, spawner.laneY, zoneZ), new Vector3(0.8f, 0.8f, zoneDepth), matZoneLeft);
        Box("HitZone_Right", zones, new Vector3(spawner.laneX, spawner.laneY, zoneZ), new Vector3(0.8f, 0.8f, zoneDepth), matZoneRight);

        foreach (var c in env.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(c);
    }

    // Surroundings: ground, pillars with lane-coloured neon strips, arches over the track and a
    // skyline far behind the launcher. The neon strips pulse on the music beat (BeatPulse).
    static void BuildArena(Transform env, TargetSpawner spawner, float len,
                           Material ground, Material pillar, Material backdrop, Material glow)
    {
        var arena = new GameObject("Arena").transform;
        arena.SetParent(env, false);
        var strips = new System.Collections.Generic.List<Renderer>();
        var colors = new System.Collections.Generic.List<Color>();
        Color left = new Color(0.25f, 0.6f, 1f), right = new Color(1f, 0.35f, 0.35f), top = new Color(1f, 0.6f, 0.2f);

        Box("Ground", arena, new Vector3(0f, -0.12f, len / 2f), new Vector3(40f, 0.1f, len + 30f), ground);

        const float pillarX = 2.3f, pillarH = 3.2f, step = 4f;
        // Start past the hit zones, so the nearest pillars do not crowd the player's view.
        for (float z = 8f; z <= spawner.spawnZ; z += step)
        {
            foreach (var side in new[] { -1f, 1f })
            {
                var c = side < 0 ? left : right;
                Box(side < 0 ? "Pillar_L" : "Pillar_R", arena, new Vector3(side * pillarX, pillarH / 2f, z), new Vector3(0.3f, pillarH, 0.3f), pillar);
                // Neon strip on the face toward the track
                strips.Add(Glow(Box("Neon", arena, new Vector3(side * (pillarX - 0.16f), pillarH / 2f, z), new Vector3(0.04f, pillarH - 0.4f, 0.1f), glow)));
                colors.Add(c);
                // Floor light where the pillar meets the track edge
                strips.Add(Glow(Box("FloorLight", arena, new Vector3(side * 1.35f, 0.01f, z), new Vector3(0.25f, 0.02f, 0.6f), glow)));
                colors.Add(c);
            }
            // Arch over the track every second pillar pair
            if (Mathf.RoundToInt(z / step) % 2 == 0)
            {
                Box("Arch", arena, new Vector3(0f, pillarH + 0.15f, z), new Vector3(pillarX * 2f + 0.3f, 0.3f, 0.3f), pillar);
                strips.Add(Glow(Box("ArchNeon", arena, new Vector3(0f, pillarH - 0.02f, z), new Vector3(pillarX * 2f - 0.3f, 0.04f, 0.1f), glow)));
                colors.Add(top);
            }
        }

        // Skyline behind the launcher (fixed seed, so every rebuild looks the same)
        var rng = new System.Random(7);
        for (int i = 0; i < 18; i++)
        {
            float x = -26f + i * 3f + (float)rng.NextDouble() * 1.5f;
            if (Mathf.Abs(x) < 2.6f) continue;   // keep the launcher view clear
            float h = 4f + (float)rng.NextDouble() * 12f;
            float z = spawner.spawnZ + 8f + (float)rng.NextDouble() * 14f;
            float w = 2f + (float)rng.NextDouble() * 2.5f;
            Box("Tower", arena, new Vector3(x, h / 2f - 0.1f, z), new Vector3(w, h, w), backdrop);
            strips.Add(Glow(Box("TowerNeon", arena, new Vector3(x, h - 0.4f, z - w / 2f - 0.01f), new Vector3(w * 0.8f, 0.12f, 0.02f), glow)));
            colors.Add(x < 0 ? left : right);
        }

        var pulse = arena.gameObject.AddComponent<BeatPulse>();
        pulse.spawner = spawner;
        pulse.strips = strips.ToArray();
        pulse.colors = colors.ToArray();
    }

    static Renderer Glow(GameObject go)
    {
        var r = go.GetComponent<Renderer>();
        r.shadowCastingMode = ShadowCastingMode.Off;
        return r;
    }

    static GameObject Box(string name, Transform parent, Vector3 pos, Vector3 scale, Material mat)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.position = pos;
        go.transform.localScale = scale;
        go.GetComponent<Renderer>().sharedMaterial = mat;
        return go;
    }

    // Creates or updates a URP Lit material asset in MatFolder.
    static Material Mat(string name, Color color, bool transparent = false, bool unlit = false)
    {
        if (!AssetDatabase.IsValidFolder(MatFolder))
            AssetDatabase.CreateFolder("Assets/_Project/Gameplay", "Materials");

        string path = $"{MatFolder}/{name}.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(Shader.Find(unlit ? "Universal Render Pipeline/Unlit" : "Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(mat, path);
        }
        mat.SetColor("_BaseColor", color);

        if (transparent)
        {
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", 0f);
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
            mat.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_ZWrite", 0f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)RenderQueue.Transparent;
        }
        EditorUtility.SetDirty(mat);
        return mat;
    }
}
