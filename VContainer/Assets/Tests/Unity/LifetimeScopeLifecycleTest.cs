using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using VContainer.Unity;

namespace VContainer.Tests.Unity
{
    public class LifetimeScopeLifecycleTest
    {
        readonly List<LifetimeScope> scopes = new List<LifetimeScope>();

        sealed class Resource : IDisposable
        {
            readonly bool throwOnDispose;
            public int DisposeCount { get; private set; }
            public Resource(bool throwOnDispose = false) => this.throwOnDispose = throwOnDispose;
            public void Dispose()
            {
                DisposeCount++;
                if (throwOnDispose) throw new InvalidOperationException("cleanup");
            }
        }

        LifetimeScope CreateUnbuilt()
        {
            var gameObject = new GameObject("Lifecycle test");
            gameObject.SetActive(false);
            var scope = gameObject.AddComponent<LifetimeScope>();
            scopes.Add(scope);
            scope.autoRun = false;
            gameObject.SetActive(true);
            return scope;
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var scope in scopes)
                if (scope != null) UnityEngine.Object.DestroyImmediate(scope.gameObject);
            scopes.Clear();
        }

        [UnityTest]
        public IEnumerator DisposeFailureStillClearsContainerAndDestroysGameObject()
        {
            var scope = CreateUnbuilt();
            var resource = new Resource(true);
            using (LifetimeScope.Enqueue(builder => builder.RegisterInstance(resource, InstanceOwnership.Container)))
                scope.Build();

            Assert.Throws<InvalidOperationException>(() => scope.Dispose());
            Assert.That(scope.Container, Is.Null);
            Assert.That(resource.DisposeCount, Is.EqualTo(1));
            yield return null;
            Assert.That(scope == null, Is.True);
        }

        [Test]
        public void FailedBuildClearsPublishedContainerAndCanRetry()
        {
            var scope = CreateUnbuilt();
            var resource = new Resource();
            using (LifetimeScope.Enqueue(builder =>
            {
                builder.RegisterInstance(resource, InstanceOwnership.Container);
                builder.RegisterBuildCallback(_ => throw new InvalidOperationException("build"));
            }))
                Assert.Throws<InvalidOperationException>(() => scope.Build());

            Assert.That(scope.Container, Is.Null);
            Assert.That(resource.DisposeCount, Is.EqualTo(1));
            Assert.DoesNotThrow(() => scope.Build());
            Assert.That(scope.Container, Is.Not.Null);
        }

        [Test]
        public void DisposeDuringInstallationDoesNotPublishLateContainer()
        {
            var scope = CreateUnbuilt();
            var resource = new Resource();
            using (LifetimeScope.Enqueue(builder =>
            {
                builder.RegisterInstance(resource, InstanceOwnership.Container);
                scope.DisposeCore();
            }))
                Assert.Throws<ObjectDisposedException>(() => scope.Build());

            Assert.That(scope.Container, Is.Null);
            Assert.That(resource.DisposeCount, Is.EqualTo(1));
        }

        [Test]
        public void DisposeInBuildCallbackDoesNotReturnAReadyScope()
        {
            var scope = CreateUnbuilt();
            using (LifetimeScope.Enqueue(builder => builder.RegisterBuildCallback(_ => scope.DisposeCore())))
                Assert.Throws<ObjectDisposedException>(() => scope.Build());
            Assert.That(scope.Container, Is.Null);
        }

        [Test]
        public void RepeatedBuildDoesNotReplaceOrDisposeLiveContainer()
        {
            var scope = CreateUnbuilt();
            var resource = new Resource();
            using (LifetimeScope.Enqueue(builder => builder.RegisterInstance(resource, InstanceOwnership.Container)))
                scope.Build();
            var container = scope.Container;

            Assert.Throws<InvalidOperationException>(() => scope.Build());

            Assert.That(scope.Container, Is.SameAs(container));
            Assert.That(container.Resolve<Resource>(), Is.SameAs(resource));
            Assert.That(resource.DisposeCount, Is.Zero);
        }
    }
}
