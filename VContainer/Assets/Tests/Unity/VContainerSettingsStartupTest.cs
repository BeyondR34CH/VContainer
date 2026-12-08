using System;
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using VContainer.Unity;

namespace VContainer.Tests.Unity
{
    [UnityPlatform(RuntimePlatform.WindowsPlayer)]
    public class VContainerSettingsStartupTest : IPrebuildSetup, IPostBuildCleanup
    {
        const string PrefabPath = "Assets/VContainer/Resources/VContainerSettingsStartup.prefab";
        const string CreatedKey = "VContainer.Tests.CreatedStartupPrefab";

        public void Setup()
        {
#if UNITY_EDITOR
            if (UnityEditor.AssetDatabase.LoadMainAssetAtPath(VContainerSettings.AssetPath) != null ||
                UnityEditor.AssetDatabase.LoadMainAssetAtPath(PrefabPath) != null)
            {
                throw new InvalidOperationException("Run the startup fixture in an isolated project without an existing settings asset.");
            }
            var setup = new VContainerSettingsTestSetup();
            setup.Setup();
            var template = new GameObject("Configured startup root");
            template.SetActive(false);
            try
            {
                template.AddComponent<LifetimeScope>();
                var prefab = UnityEditor.PrefabUtility.SaveAsPrefabAsset(template, PrefabPath);
                UnityEditor.SessionState.SetBool(CreatedKey, true);
                var settings = UnityEditor.AssetDatabase.LoadAssetAtPath<VContainerSettings>(VContainerSettings.AssetPath);
                settings.RootLifetimeScope = prefab.GetComponent<LifetimeScope>();
                settings.EnableDiagnostics = true;
                UnityEditor.EditorUtility.SetDirty(settings);
                UnityEditor.AssetDatabase.SaveAssets();
            }
            catch
            {
                Cleanup();
                throw;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(template);
            }
#endif
        }

        public void Cleanup()
        {
#if UNITY_EDITOR
            if (UnityEditor.SessionState.GetBool(CreatedKey, false))
            {
                UnityEditor.AssetDatabase.DeleteAsset(PrefabPath);
                UnityEditor.SessionState.SetBool(CreatedKey, false);
            }
            new VContainerSettingsTestSetup().Cleanup();
#endif
        }

        [Test]
        public void ResourcesRootIsBuiltBeforeTheFirstTestWithoutPreloadedSettings()
        {
            var settings = VContainerSettings.Instance;
            var root = VContainerSettings.RootLifetimeScopeInstance;

            Assert.That(settings, Is.Not.Null);
            Assert.That(settings.EnableDiagnostics, Is.True);
            Assert.That(settings.RootLifetimeScope, Is.Not.Null);
            Assert.That(root, Is.Not.Null);
            Assert.That(root.Container, Is.Not.Null);
            Assert.That(root.Container.Diagnostics, Is.Not.Null);
            Assert.That(root.IsRoot, Is.True);
            Assert.That(root.Parent, Is.Null);
            Assert.That(root.Container.Resolve<LifetimeScope>(), Is.SameAs(root));
        }

        [UnityTest]
        public IEnumerator AutomaticallyCreatedRootSurvivesSceneUnloading()
        {
            var root = VContainerSettings.RootLifetimeScopeInstance;
            Assert.That(root, Is.Not.Null);
            var scene = SceneManager.CreateScene("Startup verification");
            var gameObject = new GameObject("Scene scope");
            gameObject.SetActive(false);
            SceneManager.MoveGameObjectToScene(gameObject, scene);
            var child = gameObject.AddComponent<LifetimeScope>();
            child.autoRun = false;
            child.Build();
            gameObject.SetActive(true);

            Assert.That(child.Parent, Is.SameAs(root));
            yield return SceneManager.UnloadSceneAsync(scene);
            Assert.That(child == null, Is.True);
            Assert.That(root != null, Is.True);
            Assert.That(VContainerSettings.RootLifetimeScopeInstance, Is.SameAs(root));
            Assert.That(root.Container, Is.Not.Null);
        }

        [OneTimeTearDown]
        public void TearDown()
        {
            var root = VContainerSettings.RootLifetimeScopeInstance;
            if (root != null)
            {
                root.Dispose();
            }
        }
    }
}
