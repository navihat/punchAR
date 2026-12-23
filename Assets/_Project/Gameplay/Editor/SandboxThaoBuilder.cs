using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

// Menu "punchAR > Build Sandbox_Thao Scene": builds Assets/Scenes/Sandbox_Thao.unity from code
// (track, launcher, left/right hit zones, gameplay objects, keyboard + UDP strikes).
// Re-run any time to rebuild the scene from scratch; materials are kept and updated.
public static class SandboxThaoBuilder
{
    const string ScenePath = "Assets/Scenes/Sandbox_Thao.unity";
    const string MatFolder = "Assets/_Project/Gameplay/Materials";
    // In unlock order (GameFlow); each file's unlockScore is the best score needed on the one before.
    static readonly string[] LevelPaths =
    {
        "Assets/_Project/Gameplay/Levels/level00.json",   // practice
        "Assets/_Project/Gameplay/Levels/level01.json",
        "Assets/_Project/Gameplay/Levels/level02.json",
    };
    const string HudPanelPath = "Assets/_Project/UI/HudPanelSettings.asset";
    const string HudUxmlPath = "Assets/_Project/UI/GameHud.uxml";
    const string ModelFolder = "Assets/_Project/Gameplay/Models/Kenney";
    const string PostFxPath = "Assets/_Project/Gameplay/NeonPostFX.asset";

    // Night neon palette
    static readonly Color NeonBlue = new Color(0.25f, 0.6f, 1f);
    static readonly Color NeonRed = new Color(1f, 0.3f, 0.35f);
    static readonly Color NeonPink = new Color(1f, 0.25f, 0.85f);
    static readonly Color NeonAmber = new Color(1f, 0.6f, 0.2f);
    static readonly Color NightFog = new Color(0.035f, 0.02f, 0.08f);

    [MenuItem("punchAR/Build Sandbox_Thao Scene")]
    public static void Build()
    {
        if (System.IO.File.Exists(ScenePath) &&
            !EditorUtility.DisplayDialog("Sandbox_Thao", $"{ScenePath} already exists. Rebuild it from scratch?", "Rebuild", "Cancel"))
            return;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        BuildScene();
    }

    // Without the prompts; replaces the open scene.
    public static void BuildScene()
    {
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
        var matTrack = Mat("Track", new Color(0.03f, 0.035f, 0.06f), smoothness: 0.85f);
        var matZoneLeft = Mat("HitZoneLeft", new Color(0.2f, 0.6f, 1f, 0.35f), transparent: true);
        var matZoneRight = Mat("HitZoneRight", new Color(1f, 0.3f, 0.3f, 0.35f), transparent: true);
        var matTarget = Mat("Target", Color.white);
        var matGround = Mat("Ground", new Color(0.015f, 0.015f, 0.03f), smoothness: 0.6f);
        var matPillar = Mat("Pillar", new Color(0.08f, 0.09f, 0.13f), smoothness: 0.7f, metallic: 0.6f);
        var matBackdrop = Mat("Backdrop", new Color(0.32f, 0.34f, 0.5f), smoothness: 0.3f);   // skyscrapers, with the Kenney colour map
        matBackdrop.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{ModelFolder}/colormap.png"));
        EditorUtility.SetDirty(matBackdrop);
        var matGlow = Mat("Glow", Color.white, unlit: true);   // tinted per object, pulses on the beat
        var matRobotDark = Mat("RobotDark", new Color(0.06f, 0.065f, 0.09f), smoothness: 0.6f, metallic: 0.5f);
        var matRobotMetal = Mat("RobotMetal", new Color(0.42f, 0.45f, 0.55f), smoothness: 0.75f, metallic: 0.85f);
        var matRobotArmor = Mat("RobotArmor", new Color(0.3f, 0.06f, 0.28f), smoothness: 0.8f, metallic: 0.7f);
        // Unlit neon with HDR colours (> 1), so they glow through the bloom
        var neonBlue = Mat("NeonBlue", NeonBlue * 2.4f, unlit: true);
        var neonRed = Mat("NeonRed", NeonRed * 2.4f, unlit: true);
        var neonPink = Mat("NeonPink", NeonPink * 2.6f, unlit: true);
        var gridLine = Mat("GridLine", new Color(0.45f, 0.15f, 0.9f) * 0.9f, unlit: true);
        var sunMat = Mat("Sun", new Color(1f, 0.35f, 0.55f) * 1.6f, unlit: true);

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
        var levels = System.Array.ConvertAll(LevelPaths, p => AssetDatabase.LoadAssetAtPath<TextAsset>(p));
        spawner.levelFile = levels[1];   // GameFlow also starts on the first level that is not practice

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
        cam.farClipPlane = 200f;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = NightFog;
        var camData = cam.GetUniversalAdditionalCameraData();
        camData.renderPostProcessing = true;
        camData.antialiasing = AntialiasingMode.FastApproximateAntialiasing;

        // ---- Night: dark ambient, fog into the distance, dim moonlight, post-processing ----
        RenderSettings.skybox = null;
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.13f, 0.11f, 0.22f);
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Exponential;
        RenderSettings.fogColor = NightFog;
        RenderSettings.fogDensity = 0.018f;
        RenderSettings.reflectionIntensity = 0f;   // no daylight sky in glossy surfaces
        foreach (var l in Object.FindObjectsByType<Light>(FindObjectsInactive.Include))
            if (l.type == LightType.Directional)
            {
                l.intensity = 0.35f;
                l.color = new Color(0.55f, 0.6f, 1f);
            }

        var fever = gameplay.AddComponent<FeverMode>();
        fever.score = score;
        fever.spawner = spawner;

        var volume = new GameObject("PostFX").AddComponent<Volume>();
        volume.isGlobal = true;
        volume.sharedProfile = PostFxProfile();
        var fx = cam.gameObject.AddComponent<ScreenFx>();
        fx.judge = judge;
        fx.fever = fever;
        fx.volume = volume;

        // ---- Game screens (menu / countdown / pause / result) and music ----
        var music = new GameObject("Music").AddComponent<MusicPlayer>();
        var flow = gameplay.AddComponent<GameFlow>();
        flow.spawner = spawner;
        flow.score = score;
        flow.judge = judge;
        flow.music = music;
        flow.levelFiles = levels;
        flow.autoPlayer = auto;
        var signal = gameplay.AddComponent<PlayerSignal>();
        signal.receiver = receiver;
        flow.signal = signal;
        spawner.spawnOnStart = false;   // GameFlow starts the level from the menu

        // ---- Hit rate per finished run, as CSV for the report ----
        var exporter = gameplay.AddComponent<HitRateExporter>();
        exporter.spawner = spawner;
        exporter.judge = judge;
        exporter.score = score;
        exporter.gameManager = gm;
        exporter.autoPlayer = auto;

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
        hud.fever = fever;
        hud.cam = cam;
        hud.signal = signal;
        hud.exporter = exporter;

        var audio = new GameObject("GameAudio").AddComponent<GameAudio>();
        audio.judge = judge;
        audio.spawner = spawner;
        audio.score = score;

        // ---- Environment ----
        var env = new GameObject("Environment").transform;
        float len = spawner.spawnZ + 5f;

        var track = Box("Track", env, new Vector3(0f, -0.05f, len / 2f), new Vector3(2.4f, 0.1f, len), matTrack);
        Glow(Box("CenterLine", env, new Vector3(0f, 0.005f, len / 2f), new Vector3(0.025f, 0.01f, len), neonPink));
        Glow(Box("EdgeLeft", env, new Vector3(-1.2f, 0.005f, len / 2f), new Vector3(0.04f, 0.01f, len), neonBlue));
        Glow(Box("EdgeRight", env, new Vector3(1.2f, 0.005f, len / 2f), new Vector3(0.04f, 0.01f, len), neonRed));

        // Coloured light spills on the glossy track around the hit zones
        PointLight("ZoneLight_Left", env, new Vector3(-1f, 1.6f, 2.4f), NeonBlue, 2.5f, 6f);
        PointLight("ZoneLight_Right", env, new Vector3(1f, 1.6f, 2.4f), NeonRed, 2.5f, 6f);

        // Launcher: a sci-fi twin turret (Kenney Space Kit) on a pedestal, one barrel per lane
        float robotZ = spawner.spawnZ + 0.9f;
        var robot = Model("turret_double", env, new Vector3(0f, 0f, robotZ), 2.4f, 0f, m =>
            m.Contains("metalRed") ? matRobotArmor : m.Contains("metalDark") || m.Contains("dark") ? matRobotDark : matRobotMetal);
        robot.name = "Launcher";
        Box("Pedestal", env, new Vector3(0f, -0.04f, robotZ), new Vector3(2.8f, 0.12f, 2f), matRobotDark);
        Glow(Box("PedestalNeon", env, new Vector3(0f, 0.03f, robotZ - 1.01f), new Vector3(2.8f, 0.03f, 0.03f), neonPink));
        PointLight("LauncherLight", env, new Vector3(0f, 2.6f, spawner.spawnZ - 1.5f), NeonPink, 3f, 7f);
        var launcherAnim = env.gameObject.AddComponent<LauncherAnimator>();
        launcherAnim.spawner = spawner;
        launcherAnim.body = robot.transform;
        foreach (var side in new[] { -1f, 1f })
        {
            // Cylinder is 2 units tall along Y; rotated 90° on X it points down the track.
            var barrel = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            barrel.name = side < 0 ? "Barrel_Left" : "Barrel_Right";
            barrel.transform.SetParent(env, false);
            barrel.transform.SetPositionAndRotation(new Vector3(side * spawner.laneX, spawner.laneY, spawner.spawnZ + 0.2f), Quaternion.Euler(90f, 0f, 0f));
            barrel.transform.localScale = new Vector3(0.4f, 0.3f, 0.4f);
            barrel.GetComponent<Renderer>().sharedMaterial = matRobotMetal;
            // Neon ring at the muzzle (child, so it recoils with the barrel). Local -Y points at the player.
            var ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            ring.name = "MuzzleRing";
            ring.transform.SetParent(barrel.transform, false);
            ring.transform.localPosition = new Vector3(0f, -0.92f, 0f);
            ring.transform.localScale = new Vector3(1.15f, 0.08f, 1.15f);
            Glow(ring).sharedMaterial = side < 0 ? neonBlue : neonRed;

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

        var arena = BuildArena(env, spawner, fever, len, matGround, matPillar, matBackdrop, matGlow, gridLine, sunMat);

        // Neon arena <-> webcam background (AR)
        var background = gameplay.AddComponent<BackgroundMode>();
        background.arena = arena;
        background.track = track.GetComponent<Renderer>();
        background.trackAr = Mat("TrackAR", new Color(0.03f, 0.035f, 0.06f, 0.4f), smoothness: 0.85f, transparent: true);
        hud.background = background;

        // Hit zones: a translucent box per lane between hitZoneNearZ and hitZoneFarZ
        float zoneDepth = judge.hitZoneFarZ - judge.hitZoneNearZ;
        float zoneZ = (judge.hitZoneFarZ + judge.hitZoneNearZ) / 2f;
        var zones = new GameObject("HitZones").transform;
        zones.SetParent(env, false);
        var zoneLeft = Box("HitZone_Left", zones, new Vector3(-spawner.laneX, spawner.laneY, zoneZ), new Vector3(0.8f, 0.8f, zoneDepth), matZoneLeft);
        var zoneRight = Box("HitZone_Right", zones, new Vector3(spawner.laneX, spawner.laneY, zoneZ), new Vector3(0.8f, 0.8f, zoneDepth), matZoneRight);

        // Timing cue: Duy's HitZoneDisplay colours the boxes as a target approaches,
        // HitZoneGlow adds the neon frame and the aim ring that closes at the zone centre.
        var display = new SerializedObject(zones.gameObject.AddComponent<PunchAR.Targets.HitZoneDisplay>());
        display.FindProperty("spawner").objectReferenceValue = spawner;
        display.FindProperty("leftMarker").objectReferenceValue = zoneLeft.GetComponent<MeshRenderer>();
        display.FindProperty("rightMarker").objectReferenceValue = zoneRight.GetComponent<MeshRenderer>();
        display.ApplyModifiedPropertiesWithoutUndo();
        var zoneGlow = zones.gameObject.AddComponent<HitZoneGlow>();
        zoneGlow.spawner = spawner;
        zoneGlow.lineMaterial = matGlow;
        zoneGlow.leftColor = NeonBlue;
        zoneGlow.rightColor = NeonRed;

        foreach (var c in env.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(c);
    }

    // Surroundings: ground, pillars with lane-coloured neon strips, arches over the track and a
    // skyline far behind the launcher. The neon strips pulse on the music beat (BeatPulse).
    static GameObject BuildArena(Transform env, TargetSpawner spawner, FeverMode fever, float len,
                           Material ground, Material pillar, Material backdrop, Material glow,
                           Material gridLine, Material sun)
    {
        var arena = new GameObject("Arena").transform;
        arena.SetParent(env, false);
        var strips = new System.Collections.Generic.List<Renderer>();
        var colors = new System.Collections.Generic.List<Color>();
        Color left = NeonBlue, right = NeonRed, top = NeonAmber;

        Box("Ground", arena, new Vector3(0f, -0.12f, len / 2f), new Vector3(120f, 0.1f, len + 80f), ground);

        // Glowing floor grid on both sides of the track
        var grid = new GameObject("Grid").transform;
        grid.SetParent(arena, false);
        for (float x = 3.5f; x <= 30f; x += 3f)
            foreach (var side in new[] { -1f, 1f })
                Glow(Box("GridZ", grid, new Vector3(side * x, -0.065f, len / 2f + 10f), new Vector3(0.04f, 0.01f, len + 40f), gridLine));
        for (float z = 4f; z <= len + 30f; z += 3f)
            foreach (var side in new[] { -1f, 1f })
                Glow(Box("GridX", grid, new Vector3(side * 16.5f, -0.065f, z), new Vector3(27f, 0.01f, 0.04f), gridLine));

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

        // Night city skyline behind the launcher (Kenney City Kit skyscrapers, fixed seed so every
        // rebuild looks the same), each with a neon band near the roof.
        var rng = new System.Random(7);
        string[] towers = { "a", "b", "c", "d", "e" };
        for (int i = 0; i < 18; i++)
        {
            float x = -30f + i * 3.6f + (float)rng.NextDouble() * 1.5f;
            if (Mathf.Abs(x) < 3.2f) continue;   // keep the launcher view clear
            float z = spawner.spawnZ + 9f + (float)rng.NextDouble() * 16f;
            float scale = 2.6f + (float)rng.NextDouble() * 2.6f;
            var tower = Model("building-skyscraper-" + towers[rng.Next(towers.Length)], arena,
                              new Vector3(x, -0.1f, z), scale, 90f * rng.Next(4), _ => backdrop);
            var b = Bounds(tower);
            strips.Add(Glow(Box("TowerNeon", arena, new Vector3(x, b.max.y - 0.6f, b.min.z - 0.03f), new Vector3(b.size.x * 0.85f, 0.15f, 0.02f), glow)));
            colors.Add(i % 3 == 0 ? NeonPink : x < 0 ? left : right);
        }

        // Robot's visor and the side dishes
        float robotZ = spawner.spawnZ + 0.9f;
        strips.Add(Glow(Box("Visor", arena, new Vector3(0f, 1.6f, spawner.spawnZ + 0.15f), new Vector3(1.1f, 0.05f, 0.02f), glow)));
        colors.Add(NeonPink);
        foreach (var side in new[] { -1f, 1f })
            Model("satelliteDish_large", arena, new Vector3(side * 4.2f, -0.1f, robotZ + 1.5f), 2.6f, side * 150f, _ => pillar);

        // Ships flying across the skyline
        string[] ships = { "craft_speederA", "craft_racer", "craft_cargoA", "craft_speederA" };
        for (int i = 0; i < ships.Length; i++)
        {
            float dir = i % 2 == 0 ? 1f : -1f;
            var ship = Model(ships[i], arena, new Vector3(-30f + i * 17f, 7f + i * 1.6f, spawner.spawnZ + 10f + i * 4f), 1.6f, dir > 0 ? 90f : -90f, _ => pillar);
            var fly = ship.AddComponent<FlyBy>();
            fly.speed = dir * (2.5f + i * 0.7f);
            // Tail light
            var tail = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            tail.name = "TailLight";
            tail.transform.SetParent(ship.transform, false);
            tail.transform.localScale = Vector3.one * 0.25f;
            strips.Add(Glow(tail));
            colors.Add(i % 2 == 0 ? NeonPink : NeonBlue);
        }

        // Big synthwave sun low on the horizon, softened by the fog
        var sunGo = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        sunGo.name = "Sun";
        sunGo.transform.SetParent(arena, false);
        sunGo.transform.position = new Vector3(0f, 9f, spawner.spawnZ + 70f);
        sunGo.transform.localScale = Vector3.one * 34f;
        Glow(sunGo).sharedMaterial = sun;

        var pulse = arena.gameObject.AddComponent<BeatPulse>();
        pulse.spawner = spawner;
        pulse.strips = strips.ToArray();
        pulse.colors = colors.ToArray();
        pulse.fever = fever;
        return arena.gameObject;
    }

    // Instantiates a model from ModelFolder (an .obj with its bottom at y = 0) and swaps each
    // imported material for one of ours, chosen by the imported material's name.
    static GameObject Model(string name, Transform parent, Vector3 pos, float scale, float yaw,
                            System.Func<string, Material> material)
    {
        var src = AssetDatabase.LoadAssetAtPath<GameObject>($"{ModelFolder}/{name}.obj");
        if (src == null)
        {
            Debug.LogWarning($"[SandboxThaoBuilder] Missing model {ModelFolder}/{name}.obj");
            var stub = new GameObject(name);
            stub.transform.SetParent(parent, false);
            return stub;
        }
        var go = (GameObject)PrefabUtility.InstantiatePrefab(src);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
        go.transform.localScale = Vector3.one * scale;
        foreach (var r in go.GetComponentsInChildren<Renderer>())
        {
            var mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++) mats[i] = material(mats[i] != null ? mats[i].name : "");
            r.sharedMaterials = mats;
        }
        return go;
    }

    static Bounds Bounds(GameObject go)
    {
        var rs = go.GetComponentsInChildren<Renderer>();
        if (rs.Length == 0) return new Bounds(go.transform.position, Vector3.one);
        var b = rs[0].bounds;
        foreach (var r in rs) b.Encapsulate(r.bounds);
        return b;
    }

    static void PointLight(string name, Transform parent, Vector3 pos, Color color, float intensity, float range)
    {
        var l = new GameObject(name).AddComponent<Light>();
        l.transform.SetParent(parent, false);
        l.transform.position = pos;
        l.type = LightType.Point;
        l.color = color;
        l.intensity = intensity;
        l.range = range;
        l.shadows = LightShadows.None;
    }

    // Bloom + tonemapping + vignette + colour grading for the neon look. Created once, then
    // updated in place on every rebuild. ScreenFx drives it at runtime (miss flash, fever).
    static VolumeProfile PostFxProfile()
    {
        var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(PostFxPath);
        if (profile == null)
        {
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, PostFxPath);
        }
        var bloom = Override<Bloom>(profile);
        bloom.threshold.Override(0.95f);
        bloom.intensity.Override(1.3f);
        bloom.scatter.Override(0.7f);
        var tone = Override<Tonemapping>(profile);
        tone.mode.Override(TonemappingMode.Neutral);
        var vignette = Override<Vignette>(profile);
        vignette.intensity.Override(0.32f);
        vignette.smoothness.Override(0.45f);
        vignette.color.Override(Color.black);
        var grading = Override<ColorAdjustments>(profile);
        grading.contrast.Override(12f);
        grading.saturation.Override(18f);
        var aberration = Override<ChromaticAberration>(profile);
        aberration.intensity.Override(0f);
        EditorUtility.SetDirty(profile);
        AssetDatabase.SaveAssets();
        return profile;
    }

    static T Override<T>(VolumeProfile profile) where T : VolumeComponent
    {
        if (profile.TryGet(out T c)) return c;
        c = profile.Add<T>(true);
        c.name = typeof(T).Name;
        AssetDatabase.AddObjectToAsset(c, profile);
        return c;
    }

    static Renderer Glow(GameObject go)
    {
        var r = go.GetComponent<Renderer>();
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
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
    static Material Mat(string name, Color color, bool transparent = false, bool unlit = false,
                        float smoothness = 0.5f, float metallic = 0f)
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
        if (!unlit)
        {
            mat.SetFloat("_Smoothness", smoothness);
            mat.SetFloat("_Metallic", metallic);
        }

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
