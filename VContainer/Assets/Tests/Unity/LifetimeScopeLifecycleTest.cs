using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using VContainer.Diagnostics;
using VContainer.Unity;

namespace VContainer.Tests.Unity
{
    public class ScopeApiTestScope : LifetimeScope
    {
        public int ConfigureCount { get; private set; }

        protected override void Configure(IContainerBuilder builder)
        {
            ConfigureCount++;
            builder.RegisterInstance("configured");
        }
    }

    [PrebuildSetup(typeof(VContainerSettingsTestSetup))]
    [PostBuildCleanup(typeof(VContainerSettingsTestSetup))]
    public class LifetimeScopeLifecycleTest
    {
        readonly List<LifetimeScope> scopes = new List<LifetimeScope>();

        sealed class Resource : IDisposable
        {
            readonly bool throwOnDispose;
            readonly Action onDispose;
            public int DisposeCount { get; private set; }
            public Resource(bool throwOnDispose = false) => this.throwOnDispose = throwOnDispose;
            public Resource(Action onDispose) => this.onDispose = onDispose;
            public void Dispose()
            {
                DisposeCount++;
                onDispose?.Invoke();
                if (throwOnDispose) throw new InvalidOperationException("cleanup");
            }
        }

        LifetimeScope CreateUnbuilt(bool active = true)
        {
            var gameObject = new GameObject("Lifecycle test");
            gameObject.SetActive(false);
            var scope = gameObject.AddComponent<LifetimeScope>();
            scopes.Add(scope);
            scope.autoRun = false;
            gameObject.SetActive(active);
            return scope;
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var scope in scopes)
                if (scope != null) UnityEngine.Object.DestroyImmediate(scope.gameObject);
            scopes.Clear();
        }

        [TestCase(false)]
        [TestCase(true)]
        public void GenericCreationCombinesScopeAndExternalConfiguration(bool useAction)
        {
            var instance = new object();
            Action<IContainerBuilder> configuration = builder => builder.RegisterInstance(instance);
            var scope = useAction
                ? LifetimeScope.Create<ScopeApiTestScope>(configuration)
                : LifetimeScope.Create<ScopeApiTestScope>(new ActionInstaller(configuration));
            scopes.Add(scope);

            Assert.That(scope.name, Is.EqualTo(nameof(ScopeApiTestScope)));
            Assert.That(scope.ConfigureCount, Is.EqualTo(1));
            Assert.That(scope.Container.Resolve<string>(), Is.EqualTo("configured"));
            Assert.That(scope.Container.Resolve<object>(), Is.SameAs(instance));
        }

        [Test]
        public void TypedChildrenUseTypeNamesUnlessANameIsSupplied()
        {
            var parent = LifetimeScope.Create<ScopeApiTestScope>("Named parent");
            scopes.Add(parent);
            var untypedRoot = LifetimeScope.Create("Untyped root");
            scopes.Add(untypedRoot);
            var child = parent.CreateChild<ScopeApiTestScope>();
            var named = parent.CreateChild<ScopeApiTestScope>("Named child");
            var untyped = parent.CreateChild("Untyped child");
            var defaultUntyped = parent.CreateChild();

            Assert.That(parent.name, Is.EqualTo("Named parent"));
            Assert.That(untypedRoot.name, Is.EqualTo("Untyped root"));
            Assert.That(untypedRoot.Container.Resolve<LifetimeScope>(), Is.SameAs(untypedRoot));
            Assert.That(child.name, Is.EqualTo(nameof(ScopeApiTestScope)));
            Assert.That(named.name, Is.EqualTo("Named child"));
            Assert.That(untyped.name, Is.EqualTo("Untyped child"));
            Assert.That(defaultUntyped.name, Is.EqualTo("LifetimeScope (Child)"));
            Assert.That(child.Parent, Is.SameAs(parent));
            Assert.That(named.Container.Resolve<string>(), Is.EqualTo("configured"));
            Assert.That(untyped.Container.Resolve<string>(), Is.EqualTo("configured"));
        }

        [Test]
        public void GenericCreationUsesCurrentParentWithoutChangingIt()
        {
            var parent = CreateUnbuilt();
            parent.Build(null);
            using (LifetimeScope.EnqueueParent(parent))
            {
                var typed = LifetimeScope.Create<ScopeApiTestScope>();
                var child = typed.CreateChild<ScopeApiTestScope>();
                var following = LifetimeScope.Create();

                Assert.That(typed.Parent, Is.SameAs(parent));
                Assert.That(child.Parent, Is.SameAs(typed));
                Assert.That(following.Parent, Is.SameAs(parent));
            }
        }

        [Test]
        public void GenericCreationFailureDoesNotKeepAnOwnedInstance()
        {
            var resource = new Resource();
            LogAssert.Expect(LogType.Exception, new System.Text.RegularExpressions.Regex("InvalidOperationException: typed build"));
            var scope = LifetimeScope.Create<ScopeApiTestScope>(builder =>
            {
                builder.RegisterInstance(resource, Ownership.Container);
                builder.RegisterBuildCallback(_ => throw new InvalidOperationException("typed build"));
            });
            scopes.Add(scope);

            Assert.That(scope.Container, Is.Null);
            Assert.That(resource.DisposeCount, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator DisposeFailureStillClearsContainerAndDestroysGameObject()
        {
            var scope = CreateUnbuilt();
            var resource = new Resource(true);
            using (LifetimeScope.Enqueue(builder => builder.RegisterInstance(resource, Ownership.Container)))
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
                builder.RegisterInstance(resource, Ownership.Container);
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
                builder.RegisterInstance(resource, Ownership.Container);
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
            using (LifetimeScope.Enqueue(builder => builder.RegisterInstance(resource, Ownership.Container)))
                scope.Build();
            var container = scope.Container;

            Assert.Throws<InvalidOperationException>(() => scope.Build());

            Assert.That(scope.Container, Is.SameAs(container));
            Assert.That(container.Resolve<Resource>(), Is.SameAs(resource));
            Assert.That(resource.DisposeCount, Is.Zero);
        }

        [UnityTest]
        public IEnumerator ParentDisposesSceneChildrenWithoutTransformParenting()
        {
            var order = new List<string>();
            var parent = CreateUnbuilt();
            using (LifetimeScope.Enqueue(b => b.RegisterDisposeCallback(_ => order.Add("parent"))))
            {
                parent.Build();
            }
            var child = CreateUnbuilt();
            child.parentReference.Object = parent;
            using (LifetimeScope.Enqueue(b => b.RegisterDisposeCallback(_ => order.Add("child"))))
            {
                child.Build();
            }
            var grandchild = child.CreateChild(b => b.RegisterDisposeCallback(_ => order.Add("grandchild")));
            scopes.Add(grandchild);
            grandchild.transform.SetParent(null);

            parent.DisposeCore();

            Assert.That(order, Is.EqualTo(new[] { "grandchild", "child", "parent" }));
            Assert.That(parent.Container, Is.Null);
            Assert.That(child.Container, Is.Null);
            Assert.That(grandchild.Container, Is.Null);
            yield return null;
            Assert.That(parent != null, Is.True);
            Assert.That(child == null, Is.True);
            Assert.That(grandchild == null, Is.True);
            Assert.DoesNotThrow(() => parent.Build());
        }

        [UnityTest]
        public IEnumerator DirectContainerDisposalClearsScopesAndGameObjects()
        {
            var parent = CreateUnbuilt();
            parent.Build();
            var resource = new Resource();
            var child = parent.CreateChild(b => b.RegisterInstance(resource, Ownership.Container));
            scopes.Add(child);
            child.transform.SetParent(null);
            var container = parent.Container;

            container.Dispose();

            Assert.That(parent.Container, Is.Null);
            Assert.That(child.Container, Is.Null);
            Assert.That(resource.DisposeCount, Is.EqualTo(1));
            container.Dispose();
            yield return null;
            Assert.That(parent == null, Is.True);
            Assert.That(child == null, Is.True);
            Assert.That(resource.DisposeCount, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator DestroyingParentDisposesDetachedChild()
        {
            var parent = CreateUnbuilt();
            parent.Build();
            var resource = new Resource();
            var child = parent.CreateChild(b => b.RegisterInstance(resource, Ownership.Container));
            scopes.Add(child);
            child.transform.SetParent(null);

            UnityEngine.Object.DestroyImmediate(parent.gameObject);

            Assert.That(child.Container, Is.Null);
            Assert.That(resource.DisposeCount, Is.EqualTo(1));
            yield return null;
            Assert.That(child == null, Is.True);
        }

        [Test]
        public void DestroyingChildEarlyDoesNotDisposeParentOrDisposeChildTwice()
        {
            var parent = CreateUnbuilt();
            parent.Build();
            var resource = new Resource();
            var child = parent.CreateChild(b => b.RegisterInstance(resource, Ownership.Container));
            scopes.Add(child);

            UnityEngine.Object.DestroyImmediate(child.gameObject);

            Assert.That(resource.DisposeCount, Is.EqualTo(1));
            Assert.That(parent.Container.Resolve<LifetimeScope>(), Is.SameAs(parent));
            parent.DisposeCore();
            Assert.That(resource.DisposeCount, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator ChildCleanupFailureStillClearsSiblingAndParentScopes()
        {
            var parent = CreateUnbuilt();
            parent.Build();
            var firstResource = new Resource();
            var first = parent.CreateChild(b => b.RegisterInstance(firstResource, Ownership.Container));
            var secondResource = new Resource(true);
            var second = parent.CreateChild(b => b.RegisterInstance(secondResource, Ownership.Container));
            scopes.Add(first);
            scopes.Add(second);
            first.transform.SetParent(null);
            second.transform.SetParent(null);

            Assert.Throws<InvalidOperationException>(() => parent.DisposeCore());

            Assert.That(parent.Container, Is.Null);
            Assert.That(first.Container, Is.Null);
            Assert.That(second.Container, Is.Null);
            Assert.That(firstResource.DisposeCount, Is.EqualTo(1));
            Assert.That(secondResource.DisposeCount, Is.EqualTo(1));
            yield return null;
            Assert.That(first == null, Is.True);
            Assert.That(second == null, Is.True);
        }

        [Test]
        public void CreatingChildDoesNotChangeUnrelatedScopeParent()
        {
            var parent = CreateUnbuilt();
            parent.Build();
            var child = parent.CreateChild();
            scopes.Add(child);
            var unrelated = CreateUnbuilt();
            unrelated.Build();

            Assert.That(child.Parent, Is.SameAs(parent));
            Assert.That(unrelated.Parent, Is.SameAs(parent.Parent));
            parent.DisposeCore();
            Assert.That(unrelated.Container.Resolve<LifetimeScope>(), Is.SameAs(unrelated));
        }

        [Test]
        public void ParentDisposedDuringChildBuildClearsCandidateAndAllowsRetry()
        {
            var parent = CreateUnbuilt();
            parent.Build();
            var child = CreateUnbuilt();
            child.parentReference.Object = parent;
            var resource = new Resource();
            using (LifetimeScope.Enqueue(b =>
            {
                b.RegisterInstance(resource, Ownership.Container);
                b.RegisterBuildCallback(_ => parent.DisposeCore());
            }))
            {
                Assert.Throws<ObjectDisposedException>(() => child.Build());
            }

            Assert.That(parent.Container, Is.Null);
            Assert.That(child.Container, Is.Null);
            Assert.That(resource.DisposeCount, Is.EqualTo(1));
            parent.Build();
            Assert.DoesNotThrow(() => child.Build());
        }

        [Test]
        public void ReentrantParentDisposeCoreRetainsContainerUntilChildCleanupFinishes()
        {
            var order = new List<string>();
            var parent = CreateUnbuilt();
            using (LifetimeScope.Enqueue(b => b.RegisterDisposeCallback(_ => order.Add("parent"))))
            {
                parent.Build();
            }
            var child = parent.CreateChild(b => b.RegisterDisposeCallback(_ =>
            {
                parent.DisposeCore();
                Assert.That(parent.Container.Resolve<LifetimeScope>(), Is.SameAs(parent));
                order.Add("child");
            }));
            scopes.Add(child);

            child.DisposeCore();

            Assert.That(order, Is.EqualTo(new[] { "child", "parent" }));
            Assert.That(parent.Container, Is.Null);
            Assert.That(child.Container, Is.Null);
        }

        [Test]
        public void InactiveScopesInitializeAndRemoveTheirDiagnosticsOnExplicitBuild()
        {
            var settings = VContainerSettings.Instance;
            Assert.That(settings, Is.Not.Null);
            var diagnosticsEnabled = settings.EnableDiagnostics;
            settings.EnableDiagnostics = true;
            try
            {
                var parent = CreateUnbuilt(false);
                parent.Build();
                var child = CreateUnbuilt(false);
                child.parentReference.Object = parent;
                child.Build();
                var collector = child.Container.Diagnostics;
                Assert.That(collector.ScopeName, Is.Not.Null.And.Not.Empty);
                Assert.That(collector.GetDiagnosticsInfos(), Is.Not.Empty);

                settings.EnableDiagnostics = false;
                parent.DisposeCore();

                Assert.That(child.Container, Is.Null);
                Assert.That(collector.GetDiagnosticsInfos(), Is.Empty);
                Assert.That(DiagnositcsContext.GetDiagnosticsInfos().Any(info => info.ScopeName == collector.ScopeName), Is.False);
                var replacement = DiagnositcsContext.GetCollector(collector.ScopeName);
                Assert.That(replacement, Is.Not.SameAs(collector));
                DiagnositcsContext.RemoveCollector(collector.ScopeName);
            }
            finally
            {
                settings.EnableDiagnostics = diagnosticsEnabled;
            }
        }

        [Test]
        public void ReentrantParentDisposeKeepsGameObjectUntilResourcesAreReleased()
        {
            var order = new List<string>();
            var parent = CreateUnbuilt();
            using (LifetimeScope.Enqueue(b => b.RegisterDisposeCallback(_ =>
            {
                Assert.That(parent != null, Is.True);
                Assert.That(parent.gameObject, Is.Not.Null);
                order.Add("parent resource");
            })))
            {
                parent.Build();
            }
            var resource = new Resource(() =>
            {
                Assert.That(parent != null, Is.True);
                Assert.That(parent.gameObject, Is.Not.Null);
                order.Add("child resource");
            });
            var child = parent.CreateChild(b =>
            {
                b.RegisterInstance(resource, Ownership.Container);
                b.RegisterDisposeCallback(_ => parent.Dispose());
            });
            scopes.Add(child);
            if (child.Container == null)
            {
                child.Build();
            }

            child.DisposeCore();

            Assert.That(order, Is.EqualTo(new[] { "child resource", "parent resource" }));
            Assert.That(resource.DisposeCount, Is.EqualTo(1));
            if (Application.isPlaying)
            {
                Assert.That(parent.Container, Is.Null);
            }
            else
            {
                Assert.That(parent == null, Is.True);
            }
        }
    }
}
