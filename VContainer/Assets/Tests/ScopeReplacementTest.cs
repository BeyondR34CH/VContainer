using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace VContainer.Tests
{
    public class ScopeReplacementTest
    {
        interface IService { }
        interface IAlias { }

        sealed class Resource : IService, IAlias, IDisposable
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

        sealed class GenericResource<T> : IDisposable
        {
            public int DisposeCount { get; private set; }
            public void Dispose() => DisposeCount++;
        }

        [Test]
        public void UnresolvedOwnedInstancesAndAllTheirMappingsMoveTogether()
        {
            var first = new Resource();
            var second = new Resource();
            var builder = new ContainerBuilder();
            builder.RegisterInstance(first, InstanceOwnership.Container).As<IService>().As<IAlias>();
            builder.RegisterInstance(first).AsSelf().Keyed("first");
            builder.RegisterInstance(second, InstanceOwnership.Container).As<IService>().Keyed("second");
            var old = builder.Build();

            var result = old.ReplaceScope(new object[] { first, second, first });

            Assert.That(result.CleanupErrors, Is.Empty);
            Assert.That(first.DisposeCount, Is.Zero);
            Assert.That(second.DisposeCount, Is.Zero);
            Assert.That(result.NewScope.Resolve<IAlias>(), Is.SameAs(first));
            Assert.That(result.NewScope.Resolve<Resource>("first"), Is.SameAs(first));
            Assert.That(result.NewScope.Resolve<IService>("second"), Is.SameAs(second));
            Assert.That(result.NewScope.Resolve<IEnumerable<IService>>(), Is.EqualTo(new[] { first, second }));
            Assert.Throws<ObjectDisposedException>(() => old.Resolve<IService>());
            result.NewScope.Dispose();
            Assert.That(first.DisposeCount, Is.EqualTo(1));
            Assert.That(second.DisposeCount, Is.EqualTo(1));
        }

        [Test]
        public void ReplacementKeepsTheParentAndSiblingPositionAndDisposesOldDescendants()
        {
            var order = new List<string>();
            var root = new ContainerBuilder().Build();
            var old = root.CreateScope(b => b.RegisterDisposeCallback(_ => order.Add("old")));
            old.CreateScope(b => b.RegisterDisposeCallback(_ => order.Add("descendant")));
            root.CreateScope(b => b.RegisterDisposeCallback(_ => order.Add("sibling")));

            var result = old.ReplaceScope(Array.Empty<object>(),
                b => b.RegisterDisposeCallback(_ => order.Add("replacement")));

            Assert.That(((IScopedObjectResolver)result.NewScope).Parent, Is.SameAs(old.Parent));
            Assert.That(order, Is.EqualTo(new[] { "descendant", "old" }));
            root.Dispose();
            Assert.That(order, Is.EqualTo(new[] { "descendant", "old", "sibling", "replacement" }));
        }

        [Test]
        public void FailedBuildKeepsTransferredObjectsAndCleansCandidateResources()
        {
            var transferred = new Resource();
            var created = new Resource();
            var builder = new ContainerBuilder();
            builder.RegisterInstance(transferred, InstanceOwnership.Container).As<IService>();
            var old = builder.Build();
            Assert.Throws<InvalidOperationException>(() => old.ReplaceScope(new object[] { transferred }, b =>
            {
                b.RegisterInstance(created, InstanceOwnership.Container).As<IAlias>().Keyed("fresh");
                b.RegisterBuildCallback(candidate =>
                {
                    Assert.That(candidate.Resolve<IService>(), Is.SameAs(transferred));
                    throw new InvalidOperationException("build");
                });
            }));

            Assert.That(created.DisposeCount, Is.EqualTo(1));
            Assert.That(transferred.DisposeCount, Is.Zero);
            Assert.That(old.Resolve<IService>(), Is.SameAs(transferred));
            old.Dispose();
            Assert.That(transferred.DisposeCount, Is.EqualTo(1));
        }

        [Test]
        public void FailedBuildDoesNotReleaseTransferredInstancesReturnedByDescendantFactories()
        {
            var transferred = new Resource();
            var builder = new ContainerBuilder();
            builder.RegisterInstance(transferred, InstanceOwnership.Container).As<IService>();
            var old = builder.Build();
            Assert.Throws<InvalidOperationException>(() => old.ReplaceScope(new object[] { transferred }, b =>
                b.RegisterBuildCallback(candidate =>
                {
                    var child = candidate.CreateScope(cb => cb.Register(_ => transferred, Lifetime.Scoped));
                    child.Resolve<Resource>();
                    throw new InvalidOperationException("build");
                })));

            Assert.That(transferred.DisposeCount, Is.Zero);
            old.Dispose();
            Assert.That(transferred.DisposeCount, Is.EqualTo(1));
        }

        [Test]
        public void CleanupFailureReturnsTheCommittedReplacement()
        {
            var moved = new Resource();
            var builder = new ContainerBuilder();
            builder.RegisterInstance(moved, InstanceOwnership.Container);
            builder.RegisterDisposeCallback(_ => throw new InvalidOperationException("cleanup"));
            var old = builder.Build();

            var result = old.ReplaceScope(new object[] { moved });

            Assert.That(result.CleanupErrors.Count, Is.EqualTo(1));
            Assert.That(result.CleanupErrors[0].Message, Is.EqualTo("cleanup"));
            Assert.That(result.NewScope.Resolve<Resource>(), Is.SameAs(moved));
            result.NewScope.Dispose();
            Assert.That(moved.DisposeCount, Is.EqualTo(1));
        }

        [Test]
        public void ConflictingMappingsAndOwningRegistrationsCannotClaimTransferredInstances()
        {
            var moved = new Resource();
            var builder = new ContainerBuilder();
            builder.RegisterInstance(moved, InstanceOwnership.Container).As<IService>();
            var old = builder.Build();
            Assert.Throws<VContainerException>(() => old.ReplaceScope(new object[] { moved },
                b => b.Register<IService, Resource>(Lifetime.Scoped)));
            Assert.Throws<InvalidOperationException>(() => old.ReplaceScope(new object[] { moved },
                b => b.RegisterInstance(moved, InstanceOwnership.Container).As<IAlias>()));

            Assert.That(moved.DisposeCount, Is.Zero);
            old.Dispose();
            Assert.That(moved.DisposeCount, Is.EqualTo(1));
        }

        [Test]
        public void BorrowedAndParentOwnedInstancesAreRejectedWithoutExecutingLazyFactories()
        {
            var borrowed = new Resource();
            var parentOwned = new Resource();
            var calls = 0;
            var builder = new ContainerBuilder();
            builder.RegisterInstance(parentOwned, InstanceOwnership.Container).As<IService>();
            var root = builder.Build();
            var old = root.CreateScope(b =>
            {
                b.RegisterInstance(borrowed);
                b.Register<IAlias>(_ => { calls++; return new Resource(); }, Lifetime.Singleton);
            });

            Assert.Throws<ArgumentException>(() => old.ReplaceScope(new object[] { borrowed }));
            Assert.Throws<ArgumentException>(() => old.ReplaceScope(new object[] { parentOwned }));
            Assert.That(calls, Is.Zero);
            root.Dispose();
            Assert.That(borrowed.DisposeCount, Is.Zero);
            Assert.That(parentOwned.DisposeCount, Is.EqualTo(1));
        }

        [Test]
        public void InheritedScopedInstanceStaysTheSameInReplacementChildrenAndCollections()
        {
            var calls = 0;
            var builder = new ContainerBuilder();
            builder.Register<IService>(_ => { calls++; return new Resource(); }, Lifetime.Scoped);
            var root = builder.Build();
            var old = root.CreateScope();
            var moved = (Resource)old.Resolve<IService>();

            var replacement = old.ReplaceScope(new object[] { moved }).NewScope;
            var child = replacement.CreateScope();

            Assert.That(replacement.Resolve<IService>(), Is.SameAs(moved));
            Assert.That(child.Resolve<IService>(), Is.SameAs(moved));
            Assert.That(child.Resolve<IEnumerable<IService>>(), Is.EqualTo(new[] { moved }));
            Assert.That(calls, Is.EqualTo(1));
            root.Dispose();
            Assert.That(moved.DisposeCount, Is.EqualTo(1));
        }

        [Test]
        public void MultipleScopedInstancesOfTheSameTypeKeepTheirCollectionOrder()
        {
            var first = new Resource();
            var second = new Resource();
            var builder = new ContainerBuilder();
            builder.Register(_ => first, Lifetime.Scoped).As<IService>();
            builder.Register(_ => second, Lifetime.Scoped).As<IService>();
            var old = builder.Build();
            old.Resolve<IEnumerable<IService>>().ToArray();

            var replacement = old.ReplaceScope(new object[] { second, first }).NewScope;

            Assert.That(replacement.Resolve<IEnumerable<IService>>(), Is.EqualTo(new[] { first, second }));
            replacement.Dispose();
            Assert.That(first.DisposeCount, Is.EqualTo(1));
            Assert.That(second.DisposeCount, Is.EqualTo(1));
        }

        [Test]
        public void ReentrantDisposalAndReplacementAreRejectedWithoutChangingTheSource()
        {
            var root = new ContainerBuilder().Build();
            var old = root.CreateScope();
            Assert.Throws<InvalidOperationException>(() => old.ReplaceScope(Array.Empty<object>(), b =>
                b.RegisterBuildCallback(_ => root.Dispose())));
            Assert.Throws<InvalidOperationException>(() => old.ReplaceScope(Array.Empty<object>(), b =>
                b.RegisterBuildCallback(_ => old.Dispose())));
            Assert.Throws<InvalidOperationException>(() => old.ReplaceScope(Array.Empty<object>(), b =>
                b.RegisterBuildCallback(_ => old.ReplaceScope(Array.Empty<object>()))));

            Assert.That(old.Resolve<IObjectResolver>(), Is.SameAs(old));
            root.Dispose();
            Assert.Throws<ObjectDisposedException>(() => old.Resolve<IObjectResolver>());
        }

        [Test]
        public void ClosedGenericTransferDoesNotCarryTheOpenGenericFactory()
        {
            var builder = new ContainerBuilder();
            builder.Register(typeof(GenericResource<>), Lifetime.Scoped);
            var old = builder.Build();
            var moved = old.Resolve<GenericResource<int>>();

            var replacement = old.ReplaceScope(new object[] { moved }).NewScope;

            Assert.That(replacement.Resolve<GenericResource<int>>(), Is.SameAs(moved));
            Assert.Throws<VContainerException>(() => replacement.Resolve<GenericResource<string>>());
            replacement.Dispose();
            Assert.That(moved.DisposeCount, Is.EqualTo(1));
        }

        [Test]
        public void BuildAndRollbackFailuresAreBothReportedWhileSourceRemainsUsable()
        {
            var old = new ContainerBuilder().Build();
            var error = Assert.Throws<AggregateException>(() => old.ReplaceScope(Array.Empty<object>(), b =>
            {
                b.RegisterDisposeCallback(_ => throw new ArgumentException("rollback"));
                b.RegisterBuildCallback(_ => throw new InvalidOperationException("build"));
            }));

            Assert.That(error.Flatten().InnerExceptions.Select(e => e.Message), Is.EquivalentTo(new[] { "build", "rollback" }));
            Assert.That(old.Resolve<IObjectResolver>(), Is.SameAs(old));
            old.Dispose();
        }

        [Test]
        public void RepeatedReplacementKeepsInheritedCollectionsFixedToTheTransferredInstance()
        {
            var calls = 0;
            var builder = new ContainerBuilder();
            builder.Register<IService>(_ => { calls++; return new Resource(); }, Lifetime.Scoped);
            var root = builder.Build();
            var old = root.CreateScope();
            var moved = (Resource)old.Resolve<IService>();

            var first = old.ReplaceScope(new object[] { moved }).NewScope;
            var second = first.ReplaceScope(new object[] { moved }).NewScope;

            Assert.That(second.CreateScope().Resolve<IEnumerable<IService>>(), Is.EqualTo(new[] { moved }));
            Assert.That(calls, Is.EqualTo(1));
            root.Dispose();
            Assert.That(moved.DisposeCount, Is.EqualTo(1));
        }

        [Test]
        public void OldCleanupCannotDisposeTheReplacementOrItsParent()
        {
            var parent = new ContainerBuilder().Build();
            IObjectResolver candidate = null;
            var old = parent.CreateScope(b =>
            {
                b.RegisterDisposeCallback(_ => parent.Dispose());
                b.RegisterDisposeCallback(_ => candidate.Dispose());
            });

            var result = old.ReplaceScope(Array.Empty<object>(), b => b.RegisterBuildCallback(c => candidate = c));

            Assert.That(result.CleanupErrors.Count, Is.EqualTo(2));
            Assert.That(result.NewScope.Resolve<IObjectResolver>(), Is.SameAs(candidate));
            Assert.That(parent.Resolve<IObjectResolver>(), Is.SameAs(parent));
            parent.Dispose();
            Assert.Throws<ObjectDisposedException>(() => candidate.Resolve<IObjectResolver>());
        }

        [Test]
        public void ParentBorrowedMappingsAreNotCopiedIntoTheReplacement()
        {
            var moved = new Resource();
            var builder = new ContainerBuilder();
            builder.RegisterInstance(moved).As<IService>().Keyed("parent");
            var parent = builder.Build();
            var old = parent.CreateScope(b => b.RegisterInstance(moved, InstanceOwnership.Container).Keyed("child"));

            var replacement = old.ReplaceScope(new object[] { moved }).NewScope;

            Assert.That(replacement.TryGetRegistration(typeof(IService), out _, "parent"), Is.False);
            Assert.That(replacement.Resolve<IService>("parent"), Is.SameAs(moved));
            Assert.That(replacement.Resolve<Resource>("child"), Is.SameAs(moved));
            parent.Dispose();
            Assert.That(moved.DisposeCount, Is.EqualTo(1));
        }

        [Test]
        public void NewBorrowedAliasMayReferToATransferredInstance()
        {
            var moved = new Resource();
            var builder = new ContainerBuilder();
            builder.RegisterInstance(moved, InstanceOwnership.Container);
            var old = builder.Build();

            var replacement = old.ReplaceScope(new object[] { moved },
                b => b.RegisterInstance(moved).As<IAlias>().Keyed("alias")).NewScope;

            Assert.That(replacement.Resolve<IAlias>("alias"), Is.SameAs(moved));
            replacement.Dispose();
            Assert.That(moved.DisposeCount, Is.EqualTo(1));
        }

        [Test]
        public void NewDependentsAreReleasedBeforeTheTransferredInstancesTheyUse()
        {
            var order = new List<string>();
            var moved = new Resource(() => order.Add("state"));
            var builder = new ContainerBuilder();
            builder.RegisterInstance(moved, InstanceOwnership.Container);
            var old = builder.Build();

            var replacement = old.ReplaceScope(new object[] { moved }, b =>
            {
                b.Register<IAlias>(c =>
                {
                    var state = c.Resolve<Resource>();
                    return new Resource(() =>
                    {
                        Assert.That(state.DisposeCount, Is.Zero);
                        order.Add("dependent");
                    });
                }, Lifetime.Singleton);
                b.RegisterBuildCallback(c => c.Resolve<IAlias>());
            }).NewScope;

            replacement.Dispose();

            Assert.That(order, Is.EqualTo(new[] { "dependent", "state" }));
        }
    }
}
