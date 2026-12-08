using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using VContainer.Unity;

namespace VContainer.Tests.Unity
{
    public class ConfiguredRootTestScope : LifetimeScope
    {
        public static Action<IContainerBuilder> Installation;
        protected override void Configure(IContainerBuilder builder) => Installation?.Invoke(builder);
    }

    [PrebuildSetup(typeof(VContainerSettingsTestSetup))]
    [PostBuildCleanup(typeof(VContainerSettingsTestSetup))]
    public class VContainerSettingsTest
    {
        readonly List<LifetimeScope> scopes = new List<LifetimeScope>();
        VContainerSettings settings;
        LifetimeScope previousRoot;
        LifetimeScope previousPrefab;

        [SetUp]
        public void SetUp()
        {
            settings = VContainerSettings.Instance;
            Assert.That(settings, Is.Not.Null);
            previousRoot = VContainerSettings.RootLifetimeScopeInstance;
            previousPrefab = settings.RootLifetimeScope;
            VContainerSettings.RootLifetimeScopeInstance = null;
            settings.RootLifetimeScope = null;
        }

        [TearDown]
        public void TearDown()
        {
            ConfiguredRootTestScope.Installation = null;
            VContainerSettings.RootLifetimeScopeInstance = null;
            foreach (var scope in scopes)
            {
                if (scope != null)
                {
                    UnityEngine.Object.DestroyImmediate(scope.gameObject);
                }
            }
            scopes.Clear();
            settings.RootLifetimeScope = previousPrefab;
            if (previousRoot != null && previousRoot.Container != null)
            {
                VContainerSettings.RootLifetimeScopeInstance = previousRoot;
            }
        }

        LifetimeScope CreateUnbuilt(bool active = true)
        {
            var gameObject = new GameObject("Settings test");
            gameObject.SetActive(false);
            var scope = gameObject.AddComponent<LifetimeScope>();
            scope.autoRun = false;
            gameObject.SetActive(active);
            scopes.Add(scope);
            return scope;
        }

        ConfiguredRootTestScope CreatePrefab()
        {
            var gameObject = new GameObject("Root template");
            gameObject.SetActive(false);
            var scope = gameObject.AddComponent<ConfiguredRootTestScope>();
            scope.autoRun = false;
            scopes.Add(scope);
            settings.RootLifetimeScope = scope;
            return scope;
        }

        [Test]
        public void ResourcesAssetIsUsedInsteadOfArbitraryEnabledSettings()
        {
            var root = CreateUnbuilt();
            root.Build(null);
            VContainerSettings.RootLifetimeScopeInstance = root;
            var unrelated = ScriptableObject.CreateInstance<VContainerSettings>();
            try
            {
                Assert.That(VContainerSettings.Instance, Is.SameAs(Resources.Load<VContainerSettings>(VContainerSettings.ResourceName)));
                Assert.That(VContainerSettings.Instance, Is.SameAs(settings));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(unrelated);
            }
            Assert.That(VContainerSettings.RootLifetimeScopeInstance, Is.SameAs(root));
            Assert.That(VContainerSettings.Instance, Is.SameAs(settings));
        }

        [Test]
        public void RuntimeRootWithoutPrefabBecomesTheDefaultParent()
        {
            var root = CreateUnbuilt();
            root.Build(null);
            var scene = root.gameObject.scene;
            VContainerSettings.RootLifetimeScopeInstance = root;
            VContainerSettings.RootLifetimeScopeInstance = root;
            var child = CreateUnbuilt();
            child.Build();

            Assert.That(root.IsRoot, Is.True);
            Assert.That(root.gameObject.scene, Is.EqualTo(scene));
            Assert.That(child.Parent, Is.SameAs(root));
            Assert.That(settings.GetOrCreateRootLifetimeScopeInstance(), Is.SameAs(root));
        }

        [UnityTest]
        public IEnumerator ExplicitParentlessBuildAndOldDestructionDoNotDisturbTheNewRoot()
        {
            var old = CreateUnbuilt();
            old.Build(null);
            VContainerSettings.RootLifetimeScopeInstance = old;
            var next = CreateUnbuilt();
            using (LifetimeScope.EnqueueParent(old))
            {
                next.Build(null);
            }
            Assert.That(next.Parent, Is.Null);
            VContainerSettings.RootLifetimeScopeInstance = next;
            Assert.That(old.Container.Resolve<LifetimeScope>(), Is.SameAs(old));
            old.Dispose();
            yield return null;

            Assert.That(VContainerSettings.RootLifetimeScopeInstance, Is.SameAs(next));
            var unrelated = CreateUnbuilt();
            unrelated.Build();
            Assert.That(unrelated.Parent, Is.SameAs(next));
        }

        [Test]
        public void UnbuiltChildAndBuildingScopesCannotReplaceTheRegisteredRoot()
        {
            var root = CreateUnbuilt();
            root.Build(null);
            VContainerSettings.RootLifetimeScopeInstance = root;
            var unbuilt = CreateUnbuilt();
            Assert.Throws<InvalidOperationException>(() => VContainerSettings.RootLifetimeScopeInstance = unbuilt);
            var child = root.CreateChild();
            scopes.Add(child);
            Assert.Throws<InvalidOperationException>(() => VContainerSettings.RootLifetimeScopeInstance = child);
            using (LifetimeScope.Enqueue(b => b.RegisterBuildCallback(_ =>
                Assert.Throws<InvalidOperationException>(() => VContainerSettings.RootLifetimeScopeInstance = unbuilt))))
            {
                unbuilt.Build(null);
            }
            Assert.That(VContainerSettings.RootLifetimeScopeInstance, Is.SameAs(root));
        }

        [Test]
        public void DisposedAndDestroyedScopesCannotBeRegistered()
        {
            var disposed = CreateUnbuilt();
            disposed.Build(null);
            disposed.DisposeCore();
            Assert.Throws<InvalidOperationException>(() => VContainerSettings.RootLifetimeScopeInstance = disposed);
            var destroyed = CreateUnbuilt();
            UnityEngine.Object.DestroyImmediate(destroyed.gameObject);
            Assert.Throws<ArgumentException>(() => VContainerSettings.RootLifetimeScopeInstance = destroyed);
        }

        [Test]
        public void ExplicitParentMustBeLiveAndBuilt()
        {
            var parent = CreateUnbuilt();
            var child = CreateUnbuilt();
            Assert.Throws<InvalidOperationException>(() => child.Build(parent));
            Assert.That(child.Container, Is.Null);
            UnityEngine.Object.DestroyImmediate(parent.gameObject);
            Assert.Throws<ArgumentException>(() => child.Build(parent));
            Assert.That(child.Container, Is.Null);

            child.Build(null);

            Assert.That(child.Parent, Is.Null);
            Assert.That(child.Container, Is.Not.Null);
        }

        [UnityTest]
        public IEnumerator DirectContainerDisposalClearsTheRuntimeRoot()
        {
            var root = CreateUnbuilt(false);
            root.Build(null);
            VContainerSettings.RootLifetimeScopeInstance = root;
            root.Container.Dispose();

            Assert.That(VContainerSettings.RootLifetimeScopeInstance, Is.Null);
            yield return null;
            Assert.That(root == null, Is.True);
        }

        [Test]
        public void ReadingADestroyedInactiveRootDoesNotRunResourceCleanup()
        {
            var root = CreateUnbuilt(false);
            var resource = new Resource();
            using (LifetimeScope.Enqueue(builder => builder.RegisterInstance(resource, InstanceOwnership.Container)))
            {
                root.Build(null);
            }
            VContainerSettings.RootLifetimeScopeInstance = root;
            UnityEngine.Object.DestroyImmediate(root.gameObject);
            try
            {
                Assert.That(ReferenceEquals(VContainerSettings.RootLifetimeScopeInstance, null), Is.True);
                Assert.That(resource.DisposeCount, Is.Zero);
            }
            finally
            {
                root.DisposeCore();
            }
            Assert.That(resource.DisposeCount, Is.EqualTo(1));
        }

        [Test]
        public void PrefabRootIsBuiltBeforeItIsPublished()
        {
            var prefab = CreatePrefab();
            ConfiguredRootTestScope.Installation = builder => builder.RegisterBuildCallback(container =>
            {
                Assert.That(VContainerSettings.RootLifetimeScopeInstance, Is.Null);
                Assert.That(container.Resolve<LifetimeScope>().Parent, Is.Null);
            });

            var root = settings.GetOrCreateRootLifetimeScopeInstance();
            scopes.Add(root);

            Assert.That(root.Container, Is.Not.Null);
            Assert.That(root.IsRoot, Is.True);
            Assert.That(prefab.IsRoot, Is.False);
            Assert.That(prefab.gameObject.activeSelf, Is.False);
            Assert.That(settings.GetOrCreateRootLifetimeScopeInstance(), Is.SameAs(root));
        }

        [Test]
        public void PrefabFailureRestoresTheTemplateAndAllowsRetry()
        {
            var prefab = CreatePrefab();
            prefab.gameObject.SetActive(true);
            ConfiguredRootTestScope.Installation = _ => throw new InvalidOperationException("build");
            Assert.Throws<InvalidOperationException>(() => settings.GetOrCreateRootLifetimeScopeInstance());
            Assert.That(VContainerSettings.RootLifetimeScopeInstance, Is.Null);
            Assert.That(prefab.gameObject.activeSelf, Is.True);
            ConfiguredRootTestScope.Installation = null;

            var root = settings.GetOrCreateRootLifetimeScopeInstance();
            scopes.Add(root);
            Assert.That(root.Container, Is.Not.Null);
        }

        [Test]
        public void RecursivePrefabCreationFailsWithoutPublishingAPartialRoot()
        {
            CreatePrefab();
            ConfiguredRootTestScope.Installation = _ => settings.GetOrCreateRootLifetimeScopeInstance();
            Assert.Throws<InvalidOperationException>(() => settings.GetOrCreateRootLifetimeScopeInstance());
            Assert.That(VContainerSettings.RootLifetimeScopeInstance, Is.Null);
        }

        [Test]
        public void DestroyedPrefabCandidateStillReleasesItsOwnedResources()
        {
            var prefab = CreatePrefab();
            prefab.gameObject.SetActive(true);
            var resource = new Resource();
            ConfiguredRootTestScope.Installation = builder =>
            {
                builder.RegisterInstance(resource, InstanceOwnership.Container);
                builder.RegisterBuildCallback(container =>
                    UnityEngine.Object.DestroyImmediate(container.Resolve<LifetimeScope>().gameObject));
            };

            Assert.Throws<ObjectDisposedException>(() => settings.GetOrCreateRootLifetimeScopeInstance());

            Assert.That(resource.DisposeCount, Is.EqualTo(1));
            Assert.That(VContainerSettings.RootLifetimeScopeInstance, Is.Null);
            Assert.That(prefab.gameObject.activeSelf, Is.True);
        }

        sealed class Resource : IDisposable
        {
            public int DisposeCount { get; private set; }
            public void Dispose() => DisposeCount++;
        }
    }
}
