#if UNITY_EDITOR
using System.IO;
using System.Linq;
using UnityEditor;
#endif
using UnityEngine;
using UnityEngine.TestTools;
using VContainer.Unity;

namespace VContainer.Tests.Unity
{
    public class VContainerSettingsTestSetup : IPrebuildSetup, IPostBuildCleanup
    {
#if UNITY_EDITOR
        const string CreatedKey = "VContainer.Tests.CreatedSettings";
        const string FolderKey = "VContainer.Tests.CreatedResourcesFolder";
        const string ResourcesPath = "Assets/VContainer/Resources";
#endif

        public void Setup()
        {
#if UNITY_EDITOR
            if (AssetDatabase.LoadMainAssetAtPath(VContainerSettings.AssetPath) != null)
            {
                return;
            }
            if (!AssetDatabase.IsValidFolder("Assets/VContainer"))
            {
                AssetDatabase.CreateFolder("Assets", "VContainer");
            }
            if (!AssetDatabase.IsValidFolder(ResourcesPath))
            {
                SessionState.SetString(FolderKey, AssetDatabase.CreateFolder("Assets/VContainer", "Resources"));
            }
            try
            {
                var settings = ScriptableObject.CreateInstance<VContainerSettings>();
                AssetDatabase.CreateAsset(settings, VContainerSettings.AssetPath);
                SessionState.SetString(CreatedKey, AssetDatabase.AssetPathToGUID(VContainerSettings.AssetPath));
                AssetDatabase.SaveAssets();
            }
            catch
            {
                Cleanup();
                throw;
            }
#endif
        }

        public void Cleanup()
        {
#if UNITY_EDITOR
            var settings = SessionState.GetString(CreatedKey, "");
            var folder = SessionState.GetString(FolderKey, "");
            SessionState.EraseString(CreatedKey);
            SessionState.EraseString(FolderKey);
            if (settings.Length != 0 && AssetDatabase.GUIDToAssetPath(settings) == VContainerSettings.AssetPath)
            {
                AssetDatabase.DeleteAsset(VContainerSettings.AssetPath);
            }
            if (folder.Length != 0 && AssetDatabase.GUIDToAssetPath(folder) == ResourcesPath &&
                Directory.Exists(ResourcesPath) && !Directory.EnumerateFileSystemEntries(ResourcesPath).Any())
            {
                AssetDatabase.DeleteAsset(ResourcesPath);
            }
#endif
        }
    }
}
