// 第三方包自带的编辑器脚本放在了 Resources 里而不是 Editor 文件夹，打包时会因为引用 UnityEditor 编译失败，所以只在编辑器里编译。
#if UNITY_EDITOR
using UnityEngine;
using UnityEditor;
using UnityEngine.Rendering;
using System.IO;

namespace CapsuleCharacter.EditorTools
{
    [InitializeOnLoad]
    public class MaterialImporter
    {
        private const string PackagePath = "Assets/Pack_PartyCharacters/Packages";
        private const string ImportTrackerKey = "CharacterPack_MaterialsImported";

        static MaterialImporter()
        {
            if (!SessionState.GetBool(ImportTrackerKey, false))
            {
                EditorApplication.delayCall += () => AutoDetectAndImport(false);
            }
        }

        [MenuItem("Tools/Pack_PartyCharacters/Fix Materials Characters")]
        public static void ForceFixMaterials()
        {
            AutoDetectAndImport(true);
        }

        private static void AutoDetectAndImport(bool force)
        {
            string packageName = "";

#if UNITY_2019_3_OR_NEWER
            var currentRP = GraphicsSettings.currentRenderPipeline;
#else
            var currentRP = GraphicsSettings.renderPipelineAsset;
#endif

            if (currentRP == null)
            {
                packageName = "Built-in_Materials.unitypackage";
            }
            else
            {
                string rpName = currentRP.GetType().Name;
                if (rpName.Contains("Universal"))
                {
                    packageName = "URP_Materials.unitypackage";
                }
                else if (rpName.Contains("HD") || rpName.Contains("HighDefinition"))
                {
                    packageName = "HDRP_Materials.unitypackage";
                }
            }

            if (string.IsNullOrEmpty(packageName))
            {
                Debug.LogWarning("[MaterialImporter] Could not detect a supported Render Pipeline.");
                return;
            }

            string fullPath = Path.Combine(PackagePath, packageName);

            if (File.Exists(fullPath))
            {
                if (!force && EditorPrefs.GetBool(ImportTrackerKey + "_" + packageName, false))
                    return;

                Debug.Log($"[MaterialImporter] Detected Pipeline: {packageName.Replace("_Materials.unitypackage", "")}. Importing assets...");

                AssetDatabase.ImportPackage(fullPath, false);

                EditorPrefs.SetBool(ImportTrackerKey + "_" + packageName, true);
                SessionState.SetBool(ImportTrackerKey, true);
            }
        }
    }
}
#endif
