using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using VContainer.Unity;

namespace VContainer.Editor
{
    public static class VContainerSettingsEditor
    {
        [MenuItem("Assets/Create/VContainer/VContainer Settings")]
        public static void CreateAsset()
        {
            var settings = AssetDatabase.LoadMainAssetAtPath(VContainerSettings.AssetPath);
            if (settings != null && !(settings is VContainerSettings))
            {
                throw new InvalidOperationException("The fixed VContainerSettings path is already occupied.");
            }
            if (settings == null)
            {
                EnsureFolder("Assets/VContainer");
                EnsureFolder("Assets/VContainer/Resources");
                settings = ScriptableObject.CreateInstance<VContainerSettings>();
                AssetDatabase.CreateAsset(settings, VContainerSettings.AssetPath);
                AssetDatabase.SaveAssets();
            }
            Selection.activeObject = settings;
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
