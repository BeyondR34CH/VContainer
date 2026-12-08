using UnityEngine;
using UnityEngine.TestTools;
using VContainer.Unity;

namespace VContainer.Tests.Unity
{
    public class VContainerSettingsTestSetup : IPrebuildSetup, IPostBuildCleanup
    {
        const string CreatedKey = "VContainer.Tests.CreatedSettings";

        public void Setup()
        {
#if UNITY_EDITOR
            if (UnityEditor.AssetDatabase.LoadMainAssetAtPath(VContainerSettings.AssetPath) != null)
            {
                return;
            }
            if (!UnityEditor.AssetDatabase.IsValidFolder("Assets/VContainer"))
            {
                UnityEditor.AssetDatabase.CreateFolder("Assets", "VContainer");
            }
            if (!UnityEditor.AssetDatabase.IsValidFolder("Assets/VContainer/Resources"))
            {
                UnityEditor.AssetDatabase.CreateFolder("Assets/VContainer", "Resources");
            }
            var settings = ScriptableObject.CreateInstance<VContainerSettings>();
            UnityEditor.AssetDatabase.CreateAsset(settings, VContainerSettings.AssetPath);
            UnityEditor.AssetDatabase.SaveAssets();
            UnityEditor.SessionState.SetBool(CreatedKey, true);
#endif
        }

        public void Cleanup()
        {
#if UNITY_EDITOR
            if (UnityEditor.SessionState.GetBool(CreatedKey, false))
            {
                UnityEditor.AssetDatabase.DeleteAsset(VContainerSettings.AssetPath);
                UnityEditor.SessionState.SetBool(CreatedKey, false);
            }
#endif
        }
    }
}
