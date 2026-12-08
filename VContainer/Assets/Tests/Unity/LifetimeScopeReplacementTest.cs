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
    public class LifetimeScopeReplacementTest
    {
        readonly List<LifetimeScope> scopes = new List<LifetimeScope>();

        sealed class Resource : IDisposable
        {
            public int DisposeCount { get; private set; }
            public void Dispose() => DisposeCount++;
        }

        LifetimeScope CreateUnbuilt()
        {
            var gameObject = new GameObject("Replacement test");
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
        public IEnumerator ReplacingChildKeepsItsParentAndDestroysTheOldTree()
        {
            var parent = CreateUnbuilt();
            parent.Build();
            var moved = new Resource();
            var old = parent.CreateChild(b => b.RegisterInstance(moved, InstanceOwnership.Container));
            scopes.Add(old);
            var grandchild = old.CreateChild();
            scopes.Add(grandchild);
            grandchild.transform.SetParent(null);

            var result = old.Replace(new object[] { moved });
            scopes.Add(result.NewScope);

            Assert.That(result.CleanupErrors, Is.Empty);
            Assert.That(result.NewScope.Parent, Is.SameAs(parent));
            Assert.That(result.NewScope.Container.Resolve<Resource>(), Is.SameAs(moved));
            Assert.That(old.Container, Is.Null);
            Assert.That(grandchild.Container, Is.Null);
            Assert.That(moved.DisposeCount, Is.Zero);
            yield return null;
            Assert.That(old == null, Is.True);
            Assert.That(grandchild == null, Is.True);
            Assert.That(result.NewScope.Container, Is.Not.Null);
            parent.Dispose();
            Assert.That(moved.DisposeCount, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator FailedReplacementPreservesOldScopeAndDestroysCandidate()
        {
            var old = CreateUnbuilt();
            var moved = new Resource();
            using (LifetimeScope.Enqueue(b => b.RegisterInstance(moved, InstanceOwnership.Container)))
            {
                old.Build();
            }
            LifetimeScope candidate = null;
            Assert.Throws<InvalidOperationException>(() => old.Replace(new object[] { moved }, b =>
                b.RegisterBuildCallback(c =>
                {
                    candidate = c.Resolve<LifetimeScope>();
                    Assert.That(c.Resolve<Resource>(), Is.SameAs(moved));
                    throw new InvalidOperationException("build");
                })));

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
            Assert.Throws<InvalidOperationException>(() => old.Replace(Array.Empty<object>(), b =>
                b.RegisterBuildCallback(_ => parent.Dispose())));
            Assert.Throws<InvalidOperationException>(() => old.Replace(Array.Empty<object>(), b =>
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

            Assert.Throws<InvalidOperationException>(() => old.Container.ReplaceScope(Array.Empty<object>()));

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

            var result = old.Replace(Array.Empty<object>());
            scopes.Add(result.NewScope);

            Assert.That(result.CleanupErrors.Count, Is.EqualTo(1));
            Assert.That(result.NewScope.Container.Resolve<LifetimeScope>(), Is.SameAs(result.NewScope));
            yield return null;
            Assert.That(old == null, Is.True);
            Assert.That(result.NewScope != null, Is.True);
        }

        [UnityTest]
        public IEnumerator RegisteredRootReplacementKeepsRootIdentityAndSurvivesSceneUnload()
        {
            var settings = VContainerSettings.Instance;
            var ownsSettings = settings == null;
            if (ownsSettings)
            {
                settings = ScriptableObject.CreateInstance<VContainerSettings>();
            }
            var originalPrefab = settings.RootLifetimeScope;
            var previousScene = SceneManager.GetActiveScene();
            var scene = SceneManager.CreateScene("Replacement " + Guid.NewGuid());
            try
            {
                SceneManager.SetActiveScene(scene);
                var prefab = CreateUnbuilt();
                prefab.gameObject.SetActive(false);
                settings.RootLifetimeScope = prefab;
                var old = settings.GetOrCreateRootLifetimeScopeInstance();
                scopes.Add(old);
                old.Build();

                var result = old.Replace(Array.Empty<object>());
                scopes.Add(result.NewScope);

                Assert.That(result.NewScope.IsRoot, Is.True);
                Assert.That(result.NewScope.Parent, Is.Null);
                Assert.That(settings.GetOrCreateRootLifetimeScopeInstance(), Is.SameAs(result.NewScope));
                var unrelated = CreateUnbuilt();
                unrelated.Build();
                Assert.That(unrelated.Parent, Is.SameAs(result.NewScope));
                SceneManager.SetActiveScene(previousScene);
                yield return SceneManager.UnloadSceneAsync(scene);
                Assert.That(result.NewScope != null, Is.True);
                Assert.That(result.NewScope.Container, Is.Not.Null);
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
        public IEnumerator SceneScopeReplacementStaysInItsOriginalScene()
        {
            var scene = SceneManager.CreateScene("Replacement scene " + Guid.NewGuid());
            try
            {
                var old = CreateUnbuilt();
                SceneManager.MoveGameObjectToScene(old.gameObject, scene);
                old.Build();

                var replacement = old.Replace(Array.Empty<object>()).NewScope;
                scopes.Add(replacement);

                Assert.That(replacement.gameObject.scene, Is.EqualTo(scene));
                yield return SceneManager.UnloadSceneAsync(scene);
                Assert.That(replacement == null, Is.True);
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

            Assert.Throws<ObjectDisposedException>(() => old.Replace(new object[] { moved }, b =>
                b.RegisterBuildCallback(c => UnityEngine.Object.DestroyImmediate(c.Resolve<LifetimeScope>().gameObject))));

            Assert.That(moved.DisposeCount, Is.Zero);
            Assert.That(old.Container.Resolve<Resource>(), Is.SameAs(moved));
            old.DisposeCore();
            Assert.That(moved.DisposeCount, Is.EqualTo(1));
        }

        [Test]
        public void PureContainerChildrenCanBeReplacedWithoutReplacingTheirUnityOwner()
        {
            var owner = CreateUnbuilt();
            owner.Build();
            var old = owner.Container.CreateScope();

            var result = old.ReplaceScope(Array.Empty<object>());

            Assert.That(((IScopedObjectResolver)result.NewScope).Parent, Is.SameAs(old.Parent));
            Assert.That(owner.Container.Resolve<LifetimeScope>(), Is.SameAs(owner));
            Assert.That(result.NewScope.Resolve<LifetimeScope>(), Is.SameAs(owner));
            Assert.Throws<ObjectDisposedException>(() => old.Resolve<IObjectResolver>());
            owner.DisposeCore();
            Assert.Throws<ObjectDisposedException>(() => result.NewScope.Resolve<IObjectResolver>());
        }
    }
}
