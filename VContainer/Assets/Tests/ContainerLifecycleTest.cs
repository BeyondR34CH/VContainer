using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace VContainer.Tests
{
    [TestFixture]
    public class ContainerLifecycleTest
    {
        interface IResource { }

        sealed class Resource : IResource, IDisposable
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

        [TestCase(false)]
        [TestCase(true)]
        public void FailedBuildReleasesCreatedResources(bool child)
        {
            var resource = new Resource();
            var failure = new InvalidOperationException("build");
            var parent = new ContainerBuilder().Build();
            void Install(IContainerBuilder builder)
            {
                builder.Register(_ => resource, Lifetime.Singleton);
                builder.RegisterBuildCallback(resolver =>
                {
                    resolver.Resolve<Resource>();
                    throw failure;
                });
            }

            try
            {
                var error = Assert.Throws<InvalidOperationException>(() =>
                {
                    if (child) parent.CreateScope(Install);
                    else
                    {
                        var builder = new ContainerBuilder();
                        Install(builder);
                        builder.Build();
                    }
                });
                Assert.That(error, Is.SameAs(failure));
                Assert.That(resource.DisposeCount, Is.EqualTo(1));
            }
            finally { parent.Dispose(); }
        }

        [Test]
        public void DisposeContinuesAllCallbacksAndResourcesAfterFailures()
        {
            var failure = new InvalidOperationException("callback");
            var resource = new Resource(() => throw new ArgumentException("resource"));
            var callbacks = new List<int>();
            var builder = new ContainerBuilder();
            builder.Register(_ => resource, Lifetime.Singleton);
            builder.RegisterDisposeCallback(_ => { callbacks.Add(1); throw failure; });
            builder.RegisterDisposeCallback(_ => callbacks.Add(2));
            var container = builder.Build();
            container.Resolve<Resource>();

            var error = Assert.Throws<AggregateException>(() => container.Dispose());
            Assert.That(error.Flatten().InnerExceptions, Has.Count.EqualTo(2));
            Assert.That(callbacks, Is.EqualTo(new[] { 1, 2 }));
            Assert.That(resource.DisposeCount, Is.EqualTo(1));
            Assert.DoesNotThrow(() => container.Dispose());
            Assert.Throws<ObjectDisposedException>(() => container.Resolve<Resource>());
        }

        [Test]
        public void CreatedInstancesAreReleasedByTheirOwner()
        {
            var builder = new ContainerBuilder();
            builder.RegisterInstance(new Action(() => { }), typeof(Action));
            using (var root = builder.Build())
            {
                var parentOwned = root.CreateInstance<Resource>(Ownership.Container);
                var child = root.CreateScope();
                Assert.That(child.TryCreateInstance(typeof(Resource), out var instance, Ownership.Container), Is.True);
                var childOwned = (Resource)instance;
                var other = child.CreateInstanceOrDefault<Resource>(ownership: Ownership.Container);
                using (var callerOwned = child.CreateInstance<Resource>())
                {
                    child.Dispose();
                    child.Dispose();
                    Assert.That(childOwned.DisposeCount, Is.EqualTo(1));
                    Assert.That(other, Is.Not.SameAs(childOwned));
                    Assert.That(other.DisposeCount, Is.EqualTo(1));
                    Assert.That(callerOwned.DisposeCount, Is.Zero);
                    Assert.That(parentOwned.DisposeCount, Is.Zero);
                    root.Dispose();
                    Assert.That(parentOwned.DisposeCount, Is.EqualTo(1));
                }
            }
        }

        [Test]
        public void ResourceCreatedInDisposeCallbackIsReleased()
        {
            var resource = new Resource();
            var builder = new ContainerBuilder();
            builder.Register(_ => resource, Lifetime.Scoped);
            builder.RegisterDisposeCallback(resolver => resolver.Resolve<Resource>());
            var container = builder.Build();

            container.Dispose();

            Assert.That(resource.DisposeCount, Is.EqualTo(1));
            Assert.Throws<ObjectDisposedException>(() => container.Resolve<Resource>());
        }

        [Test]
        public void ReentrantDisposeDoesNotInvalidateRemainingCallbacks()
        {
            var resource = new Resource();
            var builder = new ContainerBuilder();
            builder.Register(_ => resource, Lifetime.Scoped);
            builder.RegisterDisposeCallback(resolver => resolver.Dispose());
            builder.RegisterDisposeCallback(resolver => resolver.Resolve<Resource>());
            var container = builder.Build();

            container.Dispose();

            Assert.That(resource.DisposeCount, Is.EqualTo(1));
        }

        [Test]
        public void BuildCallbackCannotReturnDisposedContainer()
        {
            var builder = new ContainerBuilder();
            builder.RegisterBuildCallback(resolver => resolver.Dispose());

            Assert.Throws<ObjectDisposedException>(() => builder.Build());
        }

        [TestCase(false)]
        [TestCase(true)]
        public void UnresolvedOwnedInstanceIsReleasedByItsContainer(bool child)
        {
            var resource = new Resource();
            var parent = new ContainerBuilder().Build();
            var builder = new ContainerBuilder();
            builder.RegisterInstance(resource, Ownership.Container);
            var container = child
                ? parent.CreateScope(scope => scope.RegisterInstance(resource, Ownership.Container))
                : builder.Build();

            Assert.That(resource.DisposeCount, Is.Zero);
            container.Dispose();
            container.Dispose();
            Assert.That(resource.DisposeCount, Is.EqualTo(1));
            parent.Dispose();
        }

        [Test]
        public void TrackedResourceIsOwnedWithoutRegistration()
        {
            var resource = new Resource();
            var builder = new ContainerBuilder();
            builder.TrackDisposable(resource);
            builder.TrackDisposable(resource);
            Assert.That(builder.Count, Is.Zero);
            Assert.That(builder.Exists(typeof(Resource)), Is.False);
            using (var root = builder.Build())
            {
                Assert.That(root.TryResolve<Resource>(out _), Is.False);
                Assert.That(root.TryResolve<IDisposable>(out _), Is.False);
                Assert.That(resource.DisposeCount, Is.Zero);
            }
            Assert.That(resource.DisposeCount, Is.EqualTo(1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TrackedChildResourcesFollowReverseDeclarationOrder(bool disposeChild)
        {
            var order = new List<int>();
            var shared = new Resource(() => order.Add(2));
            var root = new ContainerBuilder().Build();
            var child = root.CreateScope(builder =>
            {
                builder.TrackDisposable(new Resource(() => order.Add(1)));
                builder.RegisterInstance(shared, Ownership.Container);
                builder.TrackDisposable(new Resource(() => order.Add(3)));
                builder.TrackDisposable(shared);
            });
            if (disposeChild) child.Dispose();
            root.Dispose();
            child.Dispose();
            Assert.That(order, Is.EqualTo(new[] { 3, 2, 1 }));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TrackedResourcesRollBackOnBuildFailure(bool failInCallback)
        {
            var resource = new Resource();
            var builder = new ContainerBuilder();
            if (failInCallback)
                builder.RegisterBuildCallback(_ => throw new InvalidOperationException("callback"));
            else
                builder.Register(new FailingRegistration());
            builder.TrackDisposable(resource);

            Assert.Throws<InvalidOperationException>(() => builder.Build());
            Assert.Throws<InvalidOperationException>(() => builder.Build());
            Assert.That(resource.DisposeCount, Is.EqualTo(1));
        }

        [Test]
        public void TrackingRequiresAResourceBeforeBuildStarts()
        {
            var builder = new ContainerBuilder();
            var resource = new Resource();
            Assert.Throws<ArgumentNullException>(() => builder.TrackDisposable(null));
            builder.RegisterBuildCallback(_ => builder.TrackDisposable(resource));
            Assert.Throws<InvalidOperationException>(() => builder.Build());
            Assert.That(resource.DisposeCount, Is.Zero);
            resource.Dispose();
        }

        [Test]
        public void RebuildingDoesNotTakeTrackedResourcesFromTheFirstOwner()
        {
            var builder = new ContainerBuilder();
            var tracked = new Resource();
            var fresh = new Resource();
            builder.TrackDisposable(tracked);
            using (builder.Build())
            {
                builder.RegisterInstance(fresh, Ownership.Container);
                Assert.Throws<InvalidOperationException>(() => builder.Build());
                Assert.That(fresh.DisposeCount, Is.EqualTo(1));
                Assert.That(tracked.DisposeCount, Is.Zero);
            }
            Assert.That(tracked.DisposeCount, Is.EqualTo(1));
        }

        [Test]
        public void RegistrationWithoutBuildDoesNotTakeOwnership()
        {
            var resource = new Resource();
            var builder = new ContainerBuilder();
            builder.RegisterInstance(resource, Ownership.Container);

            Assert.That(resource.DisposeCount, Is.Zero);
            resource.Dispose();
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ContainerOwnershipAcceptsInstancesWithoutDisposal(bool explicitType)
        {
            var instance = new object();
            var builder = new ContainerBuilder();
            if (explicitType) builder.RegisterInstance(instance, typeof(object), Ownership.Container);
            else builder.RegisterInstance(instance, Ownership.Container);

            var container = builder.Build();
            Assert.That(container.Resolve<object>(), Is.SameAs(instance));
            Assert.DoesNotThrow(() => container.Dispose());
        }

        [Test]
        public void OwnedInstanceUsesItsRuntimeDisposalCapability()
        {
            var resource = new Resource();
            var builder = new ContainerBuilder();
            builder.RegisterInstance<IResource>(resource, Ownership.Container);

            builder.Build().Dispose();

            Assert.That(resource.DisposeCount, Is.EqualTo(1));
        }

        [Test]
        public void NonDisposableOwnedInstanceDoesNotPreventBuildRollback()
        {
            var resource = new Resource();
            var failure = new InvalidOperationException("build");
            var builder = new ContainerBuilder();
            builder.RegisterInstance(new object(), Ownership.Container);
            builder.RegisterInstance(resource, Ownership.Container);
            builder.RegisterBuildCallback(_ => throw failure);

            Assert.That(Assert.Throws<InvalidOperationException>(() => builder.Build()), Is.SameAs(failure));
            Assert.That(resource.DisposeCount, Is.EqualTo(1));
        }

        [Test]
        public void BorrowedInstanceAndUnusedFactoryAreNotDisposedOrCreated()
        {
            var borrowed = new Resource();
            var calls = 0;
            var builder = new ContainerBuilder();
            builder.RegisterInstance(borrowed);
            builder.Register(_ => { calls++; return new Resource(); }, Lifetime.Singleton).Keyed("factory");
            var container = builder.Build();
            Assert.That(container.Resolve<Resource>(), Is.SameAs(borrowed));

            container.Dispose();

            Assert.That(borrowed.DisposeCount, Is.Zero);
            Assert.That(calls, Is.Zero);
            borrowed.Dispose();
        }

        [Test]
        public void RegistryFailureReleasesUnresolvedOwnedInstances()
        {
            var resource = new Resource();
            var builder = new ContainerBuilder();
            builder.RegisterInstance(resource, Ownership.Container);
            builder.Register(new FailingRegistration());

            Assert.Throws<InvalidOperationException>(() => builder.Build());

            Assert.That(resource.DisposeCount, Is.EqualTo(1));
        }

        sealed class FailingRegistration : RegistrationBuilder
        {
            public FailingRegistration() : base(typeof(object), Lifetime.Transient) { }
            public override Registration Build() => throw new InvalidOperationException("registration");
        }

        [Test]
        public void BuildAndCleanupFailuresAreBothReported()
        {
            var cleanup = new ArgumentException("cleanup");
            var build = new InvalidOperationException("build");
            var resource = new Resource(() => throw cleanup);
            var builder = new ContainerBuilder();
            builder.RegisterInstance(resource, Ownership.Container);
            builder.RegisterBuildCallback(_ => throw build);

            var error = Assert.Throws<AggregateException>(() => builder.Build());

            Assert.That(error.Flatten().InnerExceptions, Is.EqualTo(new Exception[] { build, cleanup }));
            Assert.That(resource.DisposeCount, Is.EqualTo(1));
        }

        [Test]
        public void OwningRegistrationCannotBeConsumedByAnotherBuild()
        {
            var resource = new Resource();
            var builder = new ContainerBuilder();
            var registration = builder.RegisterInstance(resource, Ownership.Container);
            var container = builder.Build();
            var other = new ContainerBuilder();
            other.Register(registration);

            Assert.Throws<InvalidOperationException>(() => builder.Build());
            Assert.Throws<InvalidOperationException>(() => other.Build());
            Assert.That(resource.DisposeCount, Is.Zero);
            Assert.That(container.Resolve<Resource>(), Is.SameAs(resource));
            container.Dispose();
            Assert.That(resource.DisposeCount, Is.EqualTo(1));
        }

        [Test]
        public void AliasesAndScopedFactoryShareOneRootDisposalOwner()
        {
            var resource = new Resource();
            var builder = new ContainerBuilder();
            builder.RegisterInstance(resource, Ownership.Container).As<IDisposable>().AsSelf();
            builder.RegisterInstance(resource, typeof(Resource), Ownership.Container).Keyed("alias");
            builder.Register(_ => resource, Lifetime.Scoped).Keyed("scoped");
            var container = builder.Build();

            Assert.That(container.Resolve<IDisposable>(), Is.SameAs(resource));
            Assert.That(container.Resolve<Resource>("alias"), Is.SameAs(resource));
            Assert.That(container.Resolve<Resource>("scoped"), Is.SameAs(resource));
            container.Dispose();

            Assert.That(resource.DisposeCount, Is.EqualTo(1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void InvalidReusedRegistrationStillCleansFreshOwnedInstances(bool reusedFirst)
        {
            var previous = new Resource();
            var fresh = new Resource();
            var original = new ContainerBuilder();
            var reused = original.RegisterInstance(previous, Ownership.Container);
            var owner = original.Build();
            var builder = new ContainerBuilder();
            if (reusedFirst) builder.Register(reused);
            builder.RegisterInstance(fresh, Ownership.Container);
            if (!reusedFirst) builder.Register(reused);

            Assert.Throws<InvalidOperationException>(() => builder.Build());

            Assert.That(fresh.DisposeCount, Is.EqualTo(1));
            Assert.That(previous.DisposeCount, Is.Zero);
            owner.Dispose();
            Assert.That(previous.DisposeCount, Is.EqualTo(1));
        }

        [TestCase(Lifetime.Singleton)]
        [TestCase(Lifetime.Scoped)]
        public void ConcurrentFirstResolutionRegistersDisposalOnce(Lifetime lifetime)
        {
            var created = 0;
            var resource = new Resource();
            var builder = new ContainerBuilder();
            builder.Register(_ =>
            {
                Interlocked.Increment(ref created);
                Thread.Sleep(10);
                return resource;
            }, lifetime);
            var container = builder.Build();
            var resolved = new Resource[32];

            Parallel.For(0, resolved.Length, i => resolved[i] = container.Resolve<Resource>());
            container.Dispose();

            Assert.That(created, Is.EqualTo(1));
            Assert.That(resolved, Is.All.SameAs(resource));
            Assert.That(resource.DisposeCount, Is.EqualTo(1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void DisposedContainerRejectsPublicOperations(bool child)
        {
            var builder = new ContainerBuilder();
            builder.Register<Resource>(Lifetime.Singleton);
            var root = builder.Build();
            var container = child ? root.CreateScope() : root;
            container.TryGetRegistration(typeof(Resource), out var registration);
            if (registration == null) root.TryGetRegistration(typeof(Resource), out registration);
            container.Dispose();

            Assert.Throws<ObjectDisposedException>(() => container.Resolve<Resource>());
            Assert.Throws<ObjectDisposedException>(() => container.TryResolve<Resource>(out _));
            Assert.Throws<ObjectDisposedException>(() => container.CreateInstance<Resource>());
            Assert.Throws<ObjectDisposedException>(() => container.TryCreateInstance<Resource>(out _));
            Assert.Throws<ObjectDisposedException>(() => container.Resolve(registration));
            Assert.Throws<ObjectDisposedException>(() => container.TryGetRegistration(typeof(Resource), out _));
            Assert.Throws<ObjectDisposedException>(() => container.Inject(new Resource()));
            Assert.Throws<ObjectDisposedException>(() => container.CreateScope());
            root.Dispose();
        }
    }
}
