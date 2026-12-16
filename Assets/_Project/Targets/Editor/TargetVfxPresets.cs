using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace PunchAR.Targets
{
    public static class TargetVfxPresets
    {
        private const string Menu = "punchAR/Apply Hit and Miss VFX Settings";
        private const string Folder = "Assets/_Project/Targets";
        private const string MaterialPath = Folder + "/M_TargetParticles.mat";

        [MenuItem(Menu, true)]
        private static bool CanApply() => !EditorApplication.isPlayingOrWillChangePlaymode;

        [MenuItem(Menu)]
        private static void Apply()
        {
            var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (shader == null)
            {
                Debug.LogError("[Target VFX] URP Particles/Unlit shader is missing.");
                return;
            }

            Material material = PrepareMaterial(shader);
            GameObject hit = SaveEffect("PF_VFX_TargetHit", material, isHit: true);
            GameObject miss = SaveEffect("PF_VFX_TargetMiss", material, isHit: false);
            Selection.objects = new Object[] { hit, miss };
            Debug.Log("[Target VFX] Applied settings to PF_VFX_TargetHit and PF_VFX_TargetMiss.");
        }

        private static Material PrepareMaterial(Shader shader)
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            bool create = material == null;
            if (create)
                material = new Material(shader);
            else
                Undo.RecordObject(material, "Apply target particle material settings");

            material.shader = shader;
            material.SetFloat("_Surface", 1f); // Transparent
            material.SetFloat("_Blend", 0f);   // Alpha
            material.SetFloat("_ColorMode", 0f); // Multiply
            material.SetFloat("_AlphaClip", 0f);
            material.SetFloat("_SoftParticlesEnabled", 0f);
            material.SetFloat("_CameraFadingEnabled", 0f);
            material.SetTexture("_BaseMap", null);
            material.SetColor("_BaseColor", Color.white);

            // Let URP set the blend factors, keywords, and render queue for this shader.
            var editor = (MaterialEditor)UnityEditor.Editor.CreateEditor(material);
            try
            {
                editor.customShaderGUI.ValidateMaterial(material);
            }
            finally
            {
                Object.DestroyImmediate(editor);
            }

            if (create)
                AssetDatabase.CreateAsset(material, MaterialPath);
            else
            {
                EditorUtility.SetDirty(material);
                AssetDatabase.SaveAssetIfDirty(material);
            }

            return material;
        }

        private static GameObject SaveEffect(string name, Material material, bool isHit)
        {
            string path = $"{Folder}/{name}.prefab";
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) != null)
            {
                // Edit the prefab in isolation so open scenes and their instances are untouched.
                var root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    return ConfigureAndSave(root, path, material, isHit);
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(root);
                }
            }

            GameObject source = FindSceneEffect(name);
            var copy = source != null ? Object.Instantiate(source) : new GameObject(name, typeof(ParticleSystem));
            try
            {
                // Save a configured copy and leave the artist's preview object in the scene.
                copy.name = name;
                copy.SetActive(true);
                copy.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                copy.transform.localScale = Vector3.one;
                return ConfigureAndSave(copy, path, material, isHit);
            }
            finally
            {
                Object.DestroyImmediate(copy);
            }
        }

        private static GameObject FindSceneEffect(string name)
        {
            Scene scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded)
                return null;

            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root.name == name && root.TryGetComponent<ParticleSystem>(out _) &&
                    !PrefabUtility.IsPartOfPrefabInstance(root))
                    return root;
            }

            return null;
        }

        private static GameObject ConfigureAndSave(GameObject root, string path, Material material, bool isHit)
        {
            if (!root.TryGetComponent(out ParticleSystem particles))
                throw new InvalidOperationException($"[Target VFX] Expected a Particle System at the root of {path}.");

            particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = particles.main;
            main.duration = isHit ? 0.35f : 0.25f;
            main.loop = false;
            main.prewarm = false;
            main.playOnAwake = false;
            main.startDelay = 0f;
            main.startLifetime = isHit ? new(0.22f, 0.32f) : new(0.14f, 0.20f);
            main.startSpeed = isHit ? new(1.4f, 2.2f) : new(0f);
            main.startSize3D = false;
            main.startSize = isHit ? new(0.035f, 0.070f) : new(0.035f, 0.055f);
            main.startRotation3D = false;
            main.startRotation = isHit ? new(-Mathf.PI, Mathf.PI) : new(0f);
            main.startColor = isHit ? Color.white : (Color)new Color32(184, 195, 204, 255);
            main.gravityModifier = isHit ? 0.12f : 0f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.simulationSpeed = 1f;
            main.scalingMode = ParticleSystemScalingMode.Local;
            main.useUnscaledTime = false;
            main.maxParticles = isHit ? 16 : 8;
            main.stopAction = ParticleSystemStopAction.None;
            main.cullingMode = ParticleSystemCullingMode.Automatic;
            main.ringBufferMode = ParticleSystemRingBufferMode.Disabled;

            var emission = particles.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;
            emission.rateOverDistance = 0f;
            short count = isHit ? (short)10 : (short)4;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, count, 1, 0.01f) { probability = 1f } });

            var shape = particles.shape;
            shape.enabled = true;
            shape.shapeType = isHit ? ParticleSystemShapeType.Sphere : ParticleSystemShapeType.Box;
            shape.position = Vector3.zero;
            shape.rotation = Vector3.zero;
            shape.scale = isHit ? Vector3.one : new Vector3(0.10f, 0.05f, 0.10f);
            shape.radius = 0.08f;
            shape.radiusThickness = 1f;

            var velocity = particles.velocityOverLifetime;
            velocity.enabled = !isHit;
            velocity.space = ParticleSystemSimulationSpace.World;
            velocity.x = 0f;
            velocity.y = -0.65f;
            velocity.z = -2.5f;
            velocity.speedModifier = 1f;

            var fade = particles.colorOverLifetime;
            fade.enabled = true;
            var gradient = new Gradient();
            var opaque = new GradientAlphaKey(1f, 0f);
            var clear = new GradientAlphaKey(0f, 1f);
            gradient.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                isHit ? new[] { opaque, new GradientAlphaKey(1f, 0.25f), clear }
                      : new[] { new GradientAlphaKey(0.7f, 0f), clear });
            fade.color = gradient;

            var collision = particles.collision;
            collision.enabled = false;
            var trails = particles.trails;
            trails.enabled = false;
            var lights = particles.lights;
            lights.enabled = false;
            var subEmitters = particles.subEmitters;
            subEmitters.enabled = false;

            var renderer = particles.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = material;
            renderer.renderMode = isHit ? ParticleSystemRenderMode.Billboard : ParticleSystemRenderMode.Stretch;
            renderer.cameraVelocityScale = 0f;
            renderer.velocityScale = 0.2f;
            renderer.lengthScale = 2f;
            renderer.freeformStretching = !isHit;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;

            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, path, out bool success);
            if (!success)
                throw new InvalidOperationException($"[Target VFX] Could not save {path}.");
            return saved;
        }
    }
}
