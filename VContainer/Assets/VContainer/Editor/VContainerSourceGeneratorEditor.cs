using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace VContainer.Editor
{
    [InitializeOnLoad]
    public sealed class VContainerSourceGeneratorEditor : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        static VContainerSourceGeneratorEditor()
        {
            EditorApplication.delayCall += () =>
            {
                try
                {
                    Validate();
                }
                catch (InvalidOperationException exception)
                {
                    Debug.LogWarning(exception.Message);
                }
            };
        }

        [MenuItem("Tools/VContainer/Validate Source Generator")]
        public static void Validate()
        {
            var paths = AssetDatabase.GetAllAssetPaths()
                .Where(path => string.Equals(Path.GetFileName(path), "VContainer.SourceGenerator.dll", StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(Path.GetFileName(path), "VContainer.SourceGenerator.Roslyn3.dll", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            if (paths.Length != 1 || Path.GetFileName(paths[0]) != "VContainer.SourceGenerator.dll")
            {
                throw new InvalidOperationException("VContainer includes its source generator. Remove manually installed copies, including the Roslyn3 generator, and keep the package DLL only. Found: " + string.Join(", ", paths));
            }
            var importer = AssetImporter.GetAtPath(paths[0]) as PluginImporter;
            if (importer == null || importer.GetCompatibleWithAnyPlatform() || importer.GetCompatibleWithEditor() ||
                Enum.GetValues(typeof(BuildTarget)).Cast<BuildTarget>().Any(target => target != BuildTarget.NoTarget && importer.GetCompatibleWithPlatform(target)) ||
                !AssetDatabase.GetLabels(AssetDatabase.LoadMainAssetAtPath(paths[0])).Contains("RoslynAnalyzer"))
            {
                throw new InvalidOperationException("Restore the packaged VContainer source generator metadata: RoslynAnalyzer label enabled, all plugin platforms disabled. Asset: " + paths[0]);
            }
        }

        public void OnPreprocessBuild(BuildReport report)
            => Validate();
    }
}
