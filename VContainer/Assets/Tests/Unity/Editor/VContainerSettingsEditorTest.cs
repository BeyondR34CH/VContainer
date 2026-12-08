using System;
using System.Collections;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using VContainer.Editor;
using VContainer.Unity;

namespace VContainer.Tests.Editor
{
    public class VContainerSettingsEditorTest
    {
        const string TestFolder = "Assets/VContainerSettingsEditorTests";
        UnityEngine.Object[] preloaded;
        UnityEngine.Object selection;

        [SetUp]
        public void SetUp()
        {
            preloaded = null;
            if (AssetDatabase.FindAssets("t:VContainerSettings").Length != 0 ||
                AssetDatabase.LoadMainAssetAtPath(VContainerSettings.AssetPath) != null ||
                AssetDatabase.IsValidFolder(TestFolder))
            {
                Assert.Ignore("Settings migration tests require a project without existing settings or a migration test folder.");
            }
            preloaded = PlayerSettings.GetPreloadedAssets();
            selection = Selection.activeObject;
            Selection.activeObject = null;
            AssetDatabase.CreateFolder("Assets", "VContainerSettingsEditorTests");
        }

        [TearDown]
        public void TearDown()
        {
            if (preloaded == null)
            {
                return;
            }
            PlayerSettings.SetPreloadedAssets(preloaded);
            Selection.activeObject = selection;
            AssetDatabase.DeleteAsset(VContainerSettings.AssetPath);
            AssetDatabase.DeleteAsset(TestFolder);
            AssetDatabase.Refresh();
        }

        static VContainerSettings CreateSettings(string name)
        {
            var settings = ScriptableObject.CreateInstance<VContainerSettings>();
            AssetDatabase.CreateAsset(settings, TestFolder + "/" + name + ".asset");
            return settings;
        }

        [Test]
        public void CreateUsesTheFixedResourcesPathWithoutPreloading()
        {
            VContainerSettingsEditor.CreateAsset();

            Assert.That(AssetDatabase.LoadAssetAtPath<VContainerSettings>(VContainerSettings.AssetPath), Is.Not.Null);
            Assert.That(Resources.Load<VContainerSettings>(VContainerSettings.ResourceName), Is.SameAs(Selection.activeObject));
            Assert.That(PlayerSettings.GetPreloadedAssets(), Is.EqualTo(preloaded));
        }

        [Test]
        public void MigrationPreservesGuidAndUnrelatedPreloadedAssets()
        {
            var settings = CreateSettings("Legacy");
            var guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(settings));
            var marker = new TextAsset("keep");
            AssetDatabase.CreateAsset(marker, TestFolder + "/Marker.asset");
            PlayerSettings.SetPreloadedAssets(new UnityEngine.Object[] { marker, settings });

            VContainerSettingsEditor.CreateAsset();

            Assert.That(AssetDatabase.AssetPathToGUID(VContainerSettings.AssetPath), Is.EqualTo(guid));
            Assert.That(AssetDatabase.GetAssetPath(settings), Is.EqualTo(VContainerSettings.AssetPath));
            Assert.That(PlayerSettings.GetPreloadedAssets(), Is.EqualTo(new UnityEngine.Object[] { marker }));
        }

        [Test]
        public void MultipleCandidatesRequireAnExplicitSelection()
        {
            var first = CreateSettings("First");
            var second = CreateSettings("Second");
            Assert.Throws<InvalidOperationException>(() => VContainerSettingsEditor.CreateAsset());
            Selection.activeObject = second;

            VContainerSettingsEditor.CreateAsset();

            Assert.That(AssetDatabase.GetAssetPath(second), Is.EqualTo(VContainerSettings.AssetPath));
            Assert.That(AssetDatabase.GetAssetPath(first), Is.EqualTo(TestFolder + "/First.asset"));
        }

        [Test]
        public void AConflictingResourcesKeyCannotBeBypassedBySelection()
        {
            var selected = CreateSettings("Selected");
            AssetDatabase.CreateFolder(TestFolder, "Resources");
            var conflict = new TextAsset("conflict");
            AssetDatabase.CreateAsset(conflict, TestFolder + "/Resources/VContainerSettings.asset");
            Selection.activeObject = selected;

            Assert.Throws<InvalidOperationException>(() => VContainerSettingsEditor.CreateAsset());

            Assert.That(AssetDatabase.GetAssetPath(selected), Is.EqualTo(TestFolder + "/Selected.asset"));
            Assert.Throws<InvalidOperationException>(() => new VContainerSettingsEditor().OnPreprocessBuild(null));
        }

        [Test]
        public void AResourcesSubdirectoryDoesNotConflictWithTheSettingsKey()
        {
            AssetDatabase.CreateFolder(TestFolder, "Resources");
            AssetDatabase.CreateFolder(TestFolder + "/Resources", "VContainerSettings");

            VContainerSettingsEditor.CreateAsset();

            Assert.DoesNotThrow(() => new VContainerSettingsEditor().OnPreprocessBuild(null));
        }

        [Test]
        public void AnOccupiedFixedPathIsNotOverwritten()
        {
            VContainerSettingsEditor.CreateAsset();
            AssetDatabase.DeleteAsset(VContainerSettings.AssetPath);
            var conflict = new TextAsset("keep");
            AssetDatabase.CreateAsset(conflict, VContainerSettings.AssetPath);
            Selection.activeObject = null;

            Assert.Throws<InvalidOperationException>(() => VContainerSettingsEditor.CreateAsset());

            Assert.That(AssetDatabase.LoadMainAssetAtPath(VContainerSettings.AssetPath), Is.SameAs(conflict));
        }

        [Test]
        public void ReimportingSettingsDoesNotClearTheRegisteredRoot()
        {
            VContainerSettingsEditor.CreateAsset();
            var gameObject = new GameObject("Registered root");
            gameObject.SetActive(false);
            var scope = gameObject.AddComponent<LifetimeScope>();
            scope.autoRun = false;
            try
            {
                scope.Build(null);
                VContainerSettings.RootLifetimeScopeInstance = scope;
                AssetDatabase.ImportAsset(VContainerSettings.AssetPath, ImportAssetOptions.ForceUpdate);

                Assert.That(VContainerSettings.RootLifetimeScopeInstance, Is.SameAs(scope));
                Assert.That(VContainerSettings.Instance, Is.Not.Null);
            }
            finally
            {
                scope.DisposeCore();
                UnityEngine.Object.DestroyImmediate(gameObject);
            }
        }

        [Test]
        public void AManualRootDoesNotRequireASettingsAsset()
        {
            Assert.That(VContainerSettings.Instance, Is.Null);
            var parentObject = new GameObject("Root without settings");
            var childObject = new GameObject("Child without settings");
            parentObject.SetActive(false);
            childObject.SetActive(false);
            var parent = parentObject.AddComponent<LifetimeScope>();
            var child = childObject.AddComponent<LifetimeScope>();
            parent.autoRun = false;
            child.autoRun = false;
            try
            {
                parent.Build(null);
                VContainerSettings.RootLifetimeScopeInstance = parent;
                child.Build();

                Assert.That(parent.IsRoot, Is.True);
                Assert.That(child.Parent, Is.SameAs(parent));
            }
            finally
            {
                parent.DisposeCore();
                UnityEngine.Object.DestroyImmediate(parentObject);
                if (childObject != null)
                {
                    UnityEngine.Object.DestroyImmediate(childObject);
                }
            }
        }
    }

    public class VContainerSettingsPlaySessionTest
    {
        const string SavedKey = "VContainer.Tests.SavedPlayModeOptions";
        const string EnabledKey = "VContainer.Tests.PlayModeOptionsEnabled";
        const string OptionsKey = "VContainer.Tests.PlayModeOptions";

        [UnityTest]
        public IEnumerator RootStateDoesNotSurviveSessionsWithDomainReload()
            => VerifySessions(false);

        [UnityTest]
        public IEnumerator RootStateDoesNotSurviveSessionsWithoutDomainReload()
            => VerifySessions(true);

        static IEnumerator VerifySessions(bool disableDomainReload)
        {
            if (!SessionState.GetBool(SavedKey, false))
            {
                SessionState.SetBool(EnabledKey, EditorSettings.enterPlayModeOptionsEnabled);
                SessionState.SetInt(OptionsKey, (int)EditorSettings.enterPlayModeOptions);
                SessionState.SetBool(SavedKey, true);
            }
            EditorSettings.enterPlayModeOptionsEnabled = true;
            EditorSettings.enterPlayModeOptions = disableDomainReload
                ? EnterPlayModeOptions.DisableDomainReload : EnterPlayModeOptions.None;
            // Keep distinct yield states: iterator locals are not restored across domain reload.
            yield return new EnterPlayMode(!disableDomainReload);
            RegisterSessionRoot();
            yield return new ExitPlayMode();
            Assert.That(ReferenceEquals(VContainerSettings.RootLifetimeScopeInstance, null), Is.True);
            yield return new EnterPlayMode(!disableDomainReload);
            RegisterSessionRoot();
            yield return new ExitPlayMode();
            Assert.That(ReferenceEquals(VContainerSettings.RootLifetimeScopeInstance, null), Is.True);
        }

        static void RegisterSessionRoot()
        {
            Assert.That(VContainerSettings.RootLifetimeScopeInstance, Is.Null);
            var gameObject = new GameObject("Session root");
            gameObject.SetActive(false);
            var root = gameObject.AddComponent<LifetimeScope>();
            root.autoRun = false;
            root.Build(null);
            VContainerSettings.RootLifetimeScopeInstance = root;
            gameObject.SetActive(true);
            Assert.That(root.IsRoot, Is.True);
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (EditorApplication.isPlaying)
            {
                yield return new ExitPlayMode();
            }
            if (SessionState.GetBool(SavedKey, false))
            {
                EditorSettings.enterPlayModeOptionsEnabled = SessionState.GetBool(EnabledKey, false);
                EditorSettings.enterPlayModeOptions = (EnterPlayModeOptions)SessionState.GetInt(OptionsKey, 0);
                SessionState.EraseBool(SavedKey);
            }
        }
    }
}
