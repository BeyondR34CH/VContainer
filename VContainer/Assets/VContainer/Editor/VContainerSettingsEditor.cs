using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using VContainer.Unity;

namespace VContainer.Editor
{
    [InitializeOnLoad]
    public sealed class VContainerSettingsEditor : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        static VContainerSettingsEditor()
        {
            EditorApplication.playModeStateChanged += state =>
            {
                if (state != PlayModeStateChange.ExitingEditMode)
                {
                    return;
                }
                try
                {
                    ValidateSettings();
                }
                catch (Exception exception)
                {
                    Debug.LogException(exception);
                    EditorApplication.isPlaying = false;
                }
            };
        }

        [MenuItem("Assets/Create/VContainer/VContainer Settings")]
        public static void CreateAsset()
        {
            var candidates = AssetDatabase.FindAssets("t:VContainerSettings")
                .Select(AssetDatabase.GUIDToAssetPath)
                .Select(AssetDatabase.LoadAssetAtPath<VContainerSettings>)
                .ToArray();
            var selected = Selection.activeObject as VContainerSettings;
            if (selected == null)
            {
                if (candidates.Length > 1)
                {
                    throw new InvalidOperationException("Multiple VContainerSettings assets exist. Select the asset to migrate, then run the menu again.");
                }
                selected = candidates.FirstOrDefault();
            }
            var sourcePath = selected != null ? AssetDatabase.GetAssetPath(selected) : null;
            if (selected != null && string.IsNullOrEmpty(sourcePath))
            {
                throw new InvalidOperationException("Select a saved VContainerSettings asset to migrate.");
            }
            var target = AssetDatabase.LoadMainAssetAtPath(VContainerSettings.AssetPath);
            if (target != null && target != selected)
            {
                throw new InvalidOperationException("The fixed VContainerSettings path is already occupied.");
            }
            ValidateResourceKey(sourcePath);
            if (!string.IsNullOrEmpty(sourcePath) && !sourcePath.StartsWith("Assets/", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Select a VContainerSettings asset under Assets to migrate.");
            }
            EnsureFolder("Assets/VContainer");
            EnsureFolder("Assets/VContainer/Resources");
            if (selected == null)
            {
                selected = ScriptableObject.CreateInstance<VContainerSettings>();
                AssetDatabase.CreateAsset(selected, VContainerSettings.AssetPath);
            }
            else if (sourcePath != VContainerSettings.AssetPath)
            {
                var error = AssetDatabase.MoveAsset(sourcePath, VContainerSettings.AssetPath);
                if (!string.IsNullOrEmpty(error))
                {
                    throw new InvalidOperationException(error);
                }
            }
            var preloaded = PlayerSettings.GetPreloadedAssets();
            var retained = preloaded.Where(asset => !(asset is VContainerSettings)).ToArray();
            if (preloaded.Length != retained.Length)
            {
                PlayerSettings.SetPreloadedAssets(retained);
            }
            AssetDatabase.SaveAssets();
            Selection.activeObject = selected;
        }

        public void OnPreprocessBuild(BuildReport report)
            => ValidateSettings();

        static void ValidateSettings()
        {
            ValidateResourceKey(null);
            var target = AssetDatabase.LoadMainAssetAtPath(VContainerSettings.AssetPath);
            if (target != null && !(target is VContainerSettings))
            {
                throw new BuildFailedException("The fixed VContainerSettings path is occupied by another asset type.");
            }
            var settings = AssetDatabase.FindAssets("t:VContainerSettings")
                .Select(AssetDatabase.GUIDToAssetPath).ToArray();
            if (settings.Length > 0 && !settings.Contains(VContainerSettings.AssetPath))
            {
                throw new BuildFailedException("Move VContainerSettings to its fixed Resources path using Assets/Create/VContainer/VContainer Settings.");
            }
            if (PlayerSettings.GetPreloadedAssets().Any(asset => asset is VContainerSettings))
            {
                throw new BuildFailedException("VContainerSettings must no longer be preloaded. Run Assets/Create/VContainer/VContainer Settings to migrate it.");
            }
        }

        static void ValidateResourceKey(string migratingPath)
        {
            foreach (var path in AssetDatabase.GetAllAssetPaths())
            {
                if (AssetDatabase.IsValidFolder(path) || path == migratingPath || path == VContainerSettings.AssetPath)
                {
                    continue;
                }
                var resourceIndex = path.LastIndexOf("/Resources/", StringComparison.OrdinalIgnoreCase);
                if (resourceIndex >= 0 && string.Equals(
                    Path.ChangeExtension(path.Substring(resourceIndex + "/Resources/".Length), null),
                    VContainerSettings.ResourceName, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException("The Resources key VContainerSettings is also used by " + path + ". Move or rename the conflicting asset first.");
                }
            }
        }

        static void EnsureFolder(string path)
        {
            if (!AssetDatabase.IsValidFolder(path))
            {
                AssetDatabase.CreateFolder(Path.GetDirectoryName(path).Replace('\\', '/'), Path.GetFileName(path));
            }
        }
    }
}
