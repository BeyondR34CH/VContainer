using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NUnit.Framework;

namespace VContainer.Tests
{
    public class ScopeOwnershipTest
    {
        sealed class Resource : IDisposable
        {
            readonly Action onDispose;
            public int DisposeCount { get; private set; }

            public Resource(Action onDispose = null) => this.onDispose = onDispose;

            public void Dispose()
            {
                DisposeCount++;
                onDispose?.Invoke();
            }
        }

        [Test]
        public void ParentDisposesDescendantsBeforeItsResourcesInReverseCreationOrder()
        {
            var order = new List<string>();
            var builder = new ContainerBuilder();
            builder.RegisterDisposeCallback(_ => order.Add("root"));
            var root = builder.Build();
            var first = root.CreateScope(b => b.RegisterDisposeCallback(_ => order.Add("first")));
            var second = root.CreateScope(b => b.RegisterDisposeCallback(_ => order.Add("second")));
            var grandchild = first.CreateScope(b => b.RegisterDisposeCallback(_ => order.Add("grandchild")));

            root.Dispose();
            root.Dispose();
            first.Dispose();
            second.Dispose();
            grandchild.Dispose();

            Assert.That(order, Is.EqualTo(new[] { "second", "grandchild", "first", "root" }));
            Assert.Throws<ObjectDisposedException>(() => grandchild.Resolve<IObjectResolver>());
        }

        [Test]
        public void EarlyChildDisposalLeavesParentAndSiblingUsable()
        {
            var resource = new Resource();
            var root = new ContainerBuilder().Build();
            var first = root.CreateScope(b => b.RegisterInstance(resource, InstanceOwnership.Container));
            var second = root.CreateScope();

            first.Dispose();

            Assert.That(root.Resolve<IObjectResolver>(), Is.SameAs(root));
            Assert.That(second.Resolve<IObjectResolver>(), Is.SameAs(second));
            root.Dispose();
            Assert.That(resource.DisposeCount, Is.EqualTo(1));
            Assert.Throws<ObjectDisposedException>(() => second.Resolve<IObjectResolver>());
        }

        [Test]
        public void CleanupFailuresDoNotSkipSiblingsOrParent()
        {
            var order = new List<string>();
            var builder = new ContainerBuilder();
            builder.RegisterDisposeCallback(_ => order.Add("root"));
            var root = builder.Build();
            root.CreateScope(b => b.RegisterDisposeCallback(_ => order.Add("first")));
            root.CreateScope(b => b.RegisterDisposeCallback(_ =>
            {
                order.Add("second");
                throw new InvalidOperationException("second");
            }));
            root.CreateScope(b => b.RegisterDisposeCallback(_ =>
            {
                order.Add("third");
                throw new ArgumentException("third");
            }));

            var exception = Assert.Throws<AggregateException>(() => root.Dispose());

            Assert.That(exception.Flatten().InnerExceptions.Count, Is.EqualTo(2));
            Assert.That(order, Is.EqualTo(new[] { "third", "second", "first", "root" }));
            Assert.DoesNotThrow(() => root.Dispose());
        }

        [Test]
        public void ChildCleanupCanResolveParentButCannotCreateNewScopes()
        {
            var resource = new Resource();
            var builder = new ContainerBuilder();
            builder.Register(_ => resource, Lifetime.Singleton);
            var root = builder.Build();
            root.CreateScope(b => b.RegisterDisposeCallback(child =>
            {
                Assert.That(child.Resolve<Resource>(), Is.SameAs(resource));
                Assert.That(resource.DisposeCount, Is.Zero);
                Assert.Throws<ObjectDisposedException>(() => root.CreateScope());
                Assert.Throws<ObjectDisposedException>(() => child.CreateScope());
            }));

            root.Dispose();

            Assert.That(resource.DisposeCount, Is.EqualTo(1));
        }

        [Test]
        public void ReentrantParentDisposalWaitsForTheCurrentChildResources()
        {
            var order = new List<string>();
            var builder = new ContainerBuilder();
            builder.RegisterDisposeCallback(_ => order.Add("root"));
            var root = builder.Build();
            root.CreateScope(b => b.RegisterDisposeCallback(_ => order.Add("sibling")));
            var child = root.CreateScope(b =>
            {
                b.RegisterInstance(new Resource(() => order.Add("child resource")), InstanceOwnership.Container);
                b.RegisterDisposeCallback(_ =>
                {
                    order.Add("child callback");
                    root.Dispose();
                    Assert.That(order, Does.Not.Contain("root"));
                    Assert.Throws<ObjectDisposedException>(() => root.CreateScope());
                });
            });

            child.Dispose();

            Assert.That(order, Is.EqualTo(new[] { "child callback", "child resource", "sibling", "root" }));
            Assert.Throws<ObjectDisposedException>(() => root.Resolve<IObjectResolver>());
        }

        [Test]
        public void ParentDisposedDuringChildBuildCannotPublishAnOrphan()
        {
            var resource = new Resource();
            var root = new ContainerBuilder().Build();
            IObjectResolver candidate = null;

            Assert.Throws<ObjectDisposedException>(() => root.CreateScope(b =>
            {
                b.RegisterInstance(resource, InstanceOwnership.Container);
                b.RegisterBuildCallback(container =>
                {
                    candidate = container;
                    root.Dispose();
                });
            }));

            Assert.That(resource.DisposeCount, Is.EqualTo(1));
            Assert.Throws<ObjectDisposedException>(() => candidate.Resolve<IObjectResolver>());
        }

        [Test]
        public void FailedChildBuildCleansItsDescendantsAndLeavesParentUsable()
        {
            var resource = new Resource();
            var root = new ContainerBuilder().Build();
            Assert.Throws<InvalidOperationException>(() => root.CreateScope(b => b.RegisterBuildCallback(child =>
            {
                child.CreateScope(grandchild => grandchild.RegisterInstance(resource, InstanceOwnership.Container));
                throw new InvalidOperationException("build");
            })));

            Assert.That(resource.DisposeCount, Is.EqualTo(1));
            Assert.That(root.Resolve<IObjectResolver>(), Is.SameAs(root));
            root.Dispose();
            Assert.That(resource.DisposeCount, Is.EqualTo(1));
        }

        [Test]
        public void ReentrantParentAndChildFailuresAreReportedAfterAllCleanup()
        {
            var order = new List<string>();
            var builder = new ContainerBuilder();
            builder.RegisterDisposeCallback(_ =>
            {
                order.Add("root");
                throw new InvalidOperationException("root");
            });
            var root = builder.Build();
            root.CreateScope(b => b.RegisterDisposeCallback(_ =>
            {
                order.Add("sibling");
                throw new InvalidOperationException("sibling");
            }));
            var resource = new Resource(() => order.Add("child resource"));
            var child = root.CreateScope(b =>
            {
                b.RegisterInstance(resource, InstanceOwnership.Container);
                b.RegisterDisposeCallback(_ =>
                {
                    order.Add("child callback");
                    root.Dispose();
                    throw new InvalidOperationException("child");
                });
            });

            var exception = Assert.Throws<AggregateException>(() => child.Dispose());

            Assert.That(exception.Flatten().InnerExceptions.Count, Is.EqualTo(3));
            Assert.That(order, Is.EqualTo(new[] { "child callback", "child resource", "sibling", "root" }));
            Assert.That(resource.DisposeCount, Is.EqualTo(1));
            Assert.DoesNotThrow(() => root.Dispose());
            Assert.DoesNotThrow(() => child.Dispose());
        }

        [Test]
        public void CapturedScopedBuilderCannotBuildAfterParentDisposal()
        {
            var root = new ContainerBuilder().Build();
            ScopedContainerBuilder capturedBuilder = null;
            root.CreateScope(builder => capturedBuilder = (ScopedContainerBuilder)builder);
            root.Dispose();
            var resource = new Resource();
            capturedBuilder.RegisterInstance(resource, InstanceOwnership.Container);

            Assert.Throws<ObjectDisposedException>(() => capturedBuilder.Build());

            Assert.That(resource.DisposeCount, Is.EqualTo(1));
        }

        [Test]
        public void ConcurrentChildBuildsAreAllOwnedByParent()
        {
            var root = new ContainerBuilder().Build();
            var resources = new Resource[64];
            Parallel.For(0, resources.Length, i =>
            {
                resources[i] = new Resource();
                root.CreateScope(b => b.RegisterInstance(resources[i], InstanceOwnership.Container));
            });

            root.Dispose();

            foreach (var resource in resources)
            {
                Assert.That(resource.DisposeCount, Is.EqualTo(1));
            }
        }
    }
}
