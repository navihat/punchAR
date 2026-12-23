using UnityEditor;
using UnityEngine;

namespace PunchAR.Hand3D
{
    internal static class TechGloveMaterials
    {
        private const string Folder = "Assets/_Project/Hands/Materials/";
        private const string Menu = "punchAR/Hands/Apply Tech Gloves";

        [MenuItem(Menu, true)]
        private static bool CanApply() => !EditorApplication.isPlayingOrWillChangePlaymode;

        [MenuItem(Menu)]
        private static void Apply()
        {
            // Các material do LeftHand.fbx và RightHand.fbx tham chiếu trực tiếp.
            var left = AssetDatabase.LoadAssetAtPath<Material>(Folder + "Material.004 1.mat");
            var right = AssetDatabase.LoadAssetAtPath<Material>(Folder + "Material.004.mat");
            var blue = AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "TechGloveLeft.png");
            var red = AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "TechGloveRight.png");
            var mask = AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "TechGloveEmission.png");
            if (!left || !right || !blue || !red || !mask ||
                left.shader.name != "Universal Render Pipeline/Lit" ||
                right.shader.name != "Universal Render Pipeline/Lit")
            {
                Debug.LogError("Cần đủ hai material URP/Lit và ba texture TechGlove trong " + Folder);
                return;
            }

            Undo.RecordObjects(new Object[] { left, right }, "Apply Tech Gloves");
            SetGlove(left, blue, mask, new Color(0.02f, 0.56f, 1f));
            SetGlove(right, red, mask, new Color(1f, 0.08f, 0.035f));
            Debug.Log("Đã áp dụng găng cho hai tay. Ctrl+Z để hoàn tác, Ctrl+S để lưu.");
        }

        private static void SetGlove(Material material, Texture2D albedo, Texture2D mask, Color light)
        {
            material.SetTexture("_BaseMap", albedo);
            material.SetColor("_BaseColor", Color.white);
            material.SetFloat("_Metallic", 0.16f);
            material.SetFloat("_Smoothness", 0.48f);
            material.SetTexture("_EmissionMap", mask);
            material.SetColor("_EmissionColor", light);
            material.EnableKeyword("_EMISSION");
            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            EditorUtility.SetDirty(material);
        }
    }
}
