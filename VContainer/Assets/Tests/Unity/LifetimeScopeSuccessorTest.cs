using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using VContainer.Unity;

namespace VContainer.Tests.Unity
{
    public class SuccessorConfiguredScope : LifetimeScope
    {
        public static object Instance;

        protected override void Configure(IContainerBuilder builder) => builder.TransferInstance(Instance);
    }

    public class LifetimeScopeSuccessorTest
    {
        readonly List<LifetimeScope> scopes = new List<LifetimeScope>();

        sealed class Resource : IDisposable
        {
            public int DisposeCount { get; private set; }
            public void Dispose() => DisposeCount++;
        }

        LifetimeScope CreateUnbuilt()
        {
            var gameObject = new GameObject("Successor test");
            gameObject.SetActive(false);
            var scope = gameObject.AddComponent<LifetimeScope>();
            scope.autoRun = false;
            gameObject.SetActive(true);
            scopes.Add(scope);
            return scope;
        }

        [TearDown]
        public void TearDown()
        {
            SuccessorConfiguredScope.Instance = null;
            foreach (var scope in scopes)
            {
                if (scope != null)
                {
                    UnityEngine.Object.DestroyImmediate(scope.gameObject);
                }
            }
            scopes.Clear();
        }

        [UnityTest]
        public IEnumerator SuccessorKeepsItsParentAndDestroysTheOldTree()
        {
            var parent = CreateUnbuilt();
            parent.Build();
            var moved = new Resource();
            var old = parent.CreateChild(b => b.RegisterInstance(moved, InstanceOwnership.Container));
            scopes.Add(old);
            var grandchild = old.CreateChild();
            scopes.Add(grandchild);
            grandchild.transform.SetParent(null);

            var result = old.CreateSuccessor(b => b.TransferInstance(moved));
            scopes.Add(result.Successor);

            Assert.That(result.CleanupErrors, Is.Empty);
            Assert.That(result.Successor.Parent, Is.SameAs(parent));
            Assert.That(result.Successor.Container.Resolve<Resource>(), Is.SameAs(moved));
            Assert.That(old.Container, Is.Null);
            Assert.That(grandchild.Container, Is.Null);
            Assert.That(moved.DisposeCount, Is.Zero);
            yield return null;
            Assert.That(old == null, Is.True);
            Assert.That(grandchild == null, Is.True);
            Assert.That(result.Successor.Container, Is.Not.Null);
            parent.Dispose();
            Assert.That(moved.DisposeCount, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator FailedSuccessorPreservesOldScopeAndDestroysCandidate()
        {
            var old = CreateUnbuilt();
            var moved = new Resource();
            using (LifetimeScope.Enqueue(b => b.RegisterInstance(moved, InstanceOwnership.Container)))
            {
                old.Build();
            }
            LifetimeScope candidate = null;
            Assert.Throws<InvalidOperationException>(() => old.CreateSuccessor(b =>
            {
                b.TransferInstance(moved);
                b.RegisterBuildCallback(c =>
                {
                    candidate = c.Resolve<LifetimeScope>();
                    Assert.That(c.Resolve<Resource>(), Is.SameAs(moved));
                    throw new InvalidOperationException("build");
                });
            }));

            Assert.That(old.Container.Resolve<Resource>(), Is.SameAs(moved));
            Assert.That(moved.DisposeCount, Is.Zero);
            yield return null;
            Assert.That(candidate == null, Is.True);
            Assert.That(old != null, Is.True);
        }

        [UnityTest]
        public IEnumerator RejectedReentrantDisposeDoesNotLeaveUnityScopeDisposing()
        {
            var parent = CreateUnbuilt();
            parent.Build();
            var old = parent.CreateChild();
            scopes.Add(old);
            Assert.Throws<InvalidOperationException>(() => old.CreateSuccessor(b =>
                b.RegisterBuildCallback(_ => parent.Dispose())));
            Assert.Throws<InvalidOperationException>(() => old.CreateSuccessor(b =>
                b.RegisterBuildCallback(_ => old.DisposeCore())));

            Assert.That(old.Container, Is.Not.Null);
            Assert.That(parent.Container, Is.Not.Null);
            yield return null;
            Assert.That(old != null, Is.True);
            Assert.That(parent != null, Is.True);
            parent.Dispose();
            Assert.That(old.Container, Is.Null);
            Assert.That(parent.Container, Is.Null);
        }

        [Test]
        public void ContainerExtensionRejectsUnityOwnedScopes()
        {
            var old = CreateUnbuilt();
            old.Build();

            Assert.Throws<InvalidOperationException>(() => old.Container.CreateSuccessor());

            Assert.That(old.Container.Resolve<LifetimeScope>(), Is.SameAs(old));
        }

        [UnityTest]
        public IEnumerator CleanupFailureStillReturnsTheNewUnityScope()
        {
            var old = CreateUnbuilt();
            using (LifetimeScope.Enqueue(b => b.RegisterDisposeCallback(_ => throw new InvalidOperationException("cleanup"))))
            {
                old.Build();
            }

            var result = old.CreateSuccessor();
            scopes.Add(result.Successor);

            Assert.That(result.CleanupErrors.Count, Is.EqualTo(1));
            Assert.That(result.Successor.Container.Resolve<LifetimeScope>(), Is.SameAs(result.Successor));
            yield return null;
            Assert.That(old == null, Is.True);
            Assert.That(result.Successor != null, Is.True);
        }

        [UnityTest]
        public IEnumerator RegisteredRootSuccessorKeepsRootIdentityAndSurvivesSceneUnload()
        {
            var settings = VContainerSettings.Instance;
            var ownsSettings = settings == null;
            if (ownsSettings)
            {
                settings = ScriptableObject.CreateInstance<VContainerSettings>();
            }
            var originalPrefab = settings.RootLifetimeScope;
            var previousScene = SceneManager.GetActiveScene();
            var scene = SceneManager.CreateScene("Successor " + Guid.NewGuid());
            try
            {
                SceneManager.SetActiveScene(scene);
                var prefab = CreateUnbuilt();
                prefab.gameObject.SetActive(false);
                settings.RootLifetimeScope = prefab;
                var old = settings.GetOrCreateRootLifetimeScopeInstance();
                scopes.Add(old);
                old.Build();

                var result = old.CreateSuccessor();
                scopes.Add(result.Successor);

                Assert.That(result.Successor.IsRoot, Is.True);
                Assert.That(result.Successor.Parent, Is.Null);
                Assert.That(settings.GetOrCreateRootLifetimeScopeInstance(), Is.SameAs(result.Successor));
                var unrelated = CreateUnbuilt();
                unrelated.Build();
                Assert.That(unrelated.Parent, Is.SameAs(result.Successor));
                SceneManager.SetActiveScene(previousScene);
                yield return SceneManager.UnloadSceneAsync(scene);
                Assert.That(result.Successor != null, Is.True);
                Assert.That(result.Successor.Container, Is.Not.Null);
            }
            finally
            {
                settings.RootLifetimeScope = originalPrefab;
                SceneManager.SetActiveScene(previousScene);
                if (scene.isLoaded)
                {
                    SceneManager.UnloadSceneAsync(scene);
                }
                if (ownsSettings)
                {
                    UnityEngine.Object.DestroyImmediate(settings);
                }
            }
        }

        [UnityTest]
        public IEnumerator SceneScopeSuccessorStaysInItsOriginalScene()
        {
            var scene = SceneManager.CreateScene("Successor scene " + Guid.NewGuid());
            try
            {
                var old = CreateUnbuilt();
                SceneManager.MoveGameObjectToScene(old.gameObject, scene);
                old.Build();

                var successor = old.CreateSuccessor().Successor;
                scopes.Add(successor);

                Assert.That(successor.gameObject.scene, Is.EqualTo(scene));
                yield return SceneManager.UnloadSceneAsync(scene);
                Assert.That(successor == null, Is.True);
            }
            finally
            {
                if (scene.isLoaded)
                {
                    SceneManager.UnloadSceneAsync(scene);
                }
            }
        }

        [Test]
        public void DestroyedCandidateCannotCommitTransferredOwnership()
        {
            var old = CreateUnbuilt();
            var moved = new Resource();
            using (LifetimeScope.Enqueue(b => b.RegisterInstance(moved, InstanceOwnership.Container)))
            {
                old.Build();
            }

            Assert.Throws<ObjectDisposedException>(() => old.CreateSuccessor(b =>
            {
                b.TransferInstance(moved);
                b.RegisterBuildCallback(c => UnityEngine.Object.DestroyImmediate(c.Resolve<LifetimeScope>().gameObject));
            }));

            Assert.That(moved.DisposeCount, Is.Zero);
            Assert.That(old.Container.Resolve<Resource>(), Is.SameAs(moved));
            old.DisposeCore();
            Assert.That(moved.DisposeCount, Is.EqualTo(1));
        }

        [Test]
        public void PureContainerChildrenCanCreateSuccessorsWithoutReplacingTheirUnityOwner()
        {
            var owner = CreateUnbuilt();
            owner.Build();
            var old = owner.Container.CreateScope();

            var result = old.CreateSuccessor();

            Assert.That(((IScopedObjectResolver)result.Successor).Parent, Is.SameAs(old.Parent));
            Assert.That(owner.Container.Resolve<LifetimeScope>(), Is.SameAs(owner));
            Assert.That(result.Successor.Resolve<LifetimeScope>(), Is.SameAs(owner));
            Assert.Throws<ObjectDisposedException>(() => old.Resolve<IObjectResolver>());
            owner.DisposeCore();
            Assert.Throws<ObjectDisposedException>(() => result.Successor.Resolve<IObjectResolver>());
        }

        [Test]
        public void TypedScopeCanSelectTransfersInConfigure()
        {
            var old = CreateUnbuilt();
            var moved = new Resource();
            using (LifetimeScope.Enqueue(b => b.RegisterInstance(moved, InstanceOwnership.Container)))
            {
                old.Build();
            }
            SuccessorConfiguredScope.Instance = moved;

            var result = old.CreateSuccessor<SuccessorConfiguredScope>();
            scopes.Add(result.Successor);

            Assert.That(result.Successor.Container.Resolve<Resource>(), Is.SameAs(moved));
            Assert.That(moved.DisposeCount, Is.Zero);
            result.Successor.DisposeCore();
            Assert.That(moved.DisposeCount, Is.EqualTo(1));
        }

        [Test]
        public void OrdinaryScopeConfigureCannotSelectTransfers()
        {
            var gameObject = new GameObject("Ordinary scope");
            gameObject.SetActive(false);
            var scope = gameObject.AddComponent<SuccessorConfiguredScope>();
            scope.autoRun = false;
            scopes.Add(scope);
            var resource = new Resource();
            SuccessorConfiguredScope.Instance = resource;

            Assert.Throws<InvalidOperationException>(() => scope.Build());

            Assert.That(scope.Container, Is.Null);
            Assert.That(resource.DisposeCount, Is.Zero);
        }
    }
}
