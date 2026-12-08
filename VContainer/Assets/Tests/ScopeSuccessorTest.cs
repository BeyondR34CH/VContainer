using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace VContainer.Tests
{
    public class ScopeSuccessorTest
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

            var result = old.CreateSuccessor(b =>
            {
                b.TransferInstance(first);
                b.TransferInstance(second);
                b.TransferInstance(first);
            });

            Assert.That(result.CleanupErrors, Is.Empty);
            Assert.That(first.DisposeCount, Is.Zero);
            Assert.That(second.DisposeCount, Is.Zero);
            Assert.That(result.Successor.Resolve<IAlias>(), Is.SameAs(first));
            Assert.That(result.Successor.Resolve<Resource>("first"), Is.SameAs(first));
            Assert.That(result.Successor.Resolve<IService>("second"), Is.SameAs(second));
            Assert.That(result.Successor.Resolve<IEnumerable<IService>>(), Is.EqualTo(new[] { first, second }));
            Assert.Throws<ObjectDisposedException>(() => old.Resolve<IService>());
            result.Successor.Dispose();
            Assert.That(first.DisposeCount, Is.EqualTo(1));
            Assert.That(second.DisposeCount, Is.EqualTo(1));
        }

        [Test]
        public void SuccessorKeepsTheParentAndSiblingPositionAndDisposesOldDescendants()
        {
            var order = new List<string>();
            var root = new ContainerBuilder().Build();
            var old = root.CreateScope(b => b.RegisterDisposeCallback(_ => order.Add("old")));
            old.CreateScope(b => b.RegisterDisposeCallback(_ => order.Add("descendant")));
            root.CreateScope(b => b.RegisterDisposeCallback(_ => order.Add("sibling")));

            var result = old.CreateSuccessor(b => b.RegisterDisposeCallback(_ => order.Add("successor")));

            Assert.That(((IScopedObjectResolver)result.Successor).Parent, Is.SameAs(old.Parent));
            Assert.That(order, Is.EqualTo(new[] { "descendant", "old" }));
            root.Dispose();
            Assert.That(order, Is.EqualTo(new[] { "descendant", "old", "sibling", "successor" }));
        }

        [Test]
        public void FailedBuildKeepsTransferredObjectsAndCleansCandidateResources()
        {
            var transferred = new Resource();
            var created = new Resource();
            var builder = new ContainerBuilder();
            builder.RegisterInstance(transferred, InstanceOwnership.Container).As<IService>();
            var old = builder.Build();
            Assert.Throws<InvalidOperationException>(() => old.CreateSuccessor(b =>
            {
                b.TransferInstance(transferred);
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
            Assert.Throws<InvalidOperationException>(() => old.CreateSuccessor(b =>
            {
                b.TransferInstance(transferred);
                b.RegisterBuildCallback(candidate =>
                {
                    var child = candidate.CreateScope(cb => cb.Register(_ => transferred, Lifetime.Scoped));
                    child.Resolve<Resource>();
                    throw new InvalidOperationException("build");
                });
            }));

            Assert.That(transferred.DisposeCount, Is.Zero);
            old.Dispose();
            Assert.That(transferred.DisposeCount, Is.EqualTo(1));
        }

        [Test]
        public void CleanupFailureReturnsTheCommittedSuccessor()
        {
            var moved = new Resource();
            var builder = new ContainerBuilder();
            builder.RegisterInstance(moved, InstanceOwnership.Container);
            builder.RegisterDisposeCallback(_ => throw new InvalidOperationException("cleanup"));
            var old = builder.Build();

            var result = old.CreateSuccessor(b => b.TransferInstance(moved));

            Assert.That(result.CleanupErrors.Count, Is.EqualTo(1));
            Assert.That(result.CleanupErrors[0].Message, Is.EqualTo("cleanup"));
            Assert.That(result.Successor.Resolve<Resource>(), Is.SameAs(moved));
            result.Successor.Dispose();
            Assert.That(moved.DisposeCount, Is.EqualTo(1));
        }

        [Test]
        public void ConflictingMappingsAndOwningRegistrationsCannotClaimTransferredInstances()
        {
            var moved = new Resource();
            var builder = new ContainerBuilder();
            builder.RegisterInstance(moved, InstanceOwnership.Container).As<IService>();
            var old = builder.Build();
            Assert.Throws<VContainerException>(() => old.CreateSuccessor(b =>
            {
                b.TransferInstance(moved);
                b.Register<IService, Resource>(Lifetime.Scoped);
            }));
            Assert.Throws<InvalidOperationException>(() => old.CreateSuccessor(b =>
            {
                b.TransferInstance(moved);
                b.RegisterInstance(moved, InstanceOwnership.Container).As<IAlias>();
            }));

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

            Assert.Throws<ArgumentException>(() => old.CreateSuccessor(b => b.TransferInstance(borrowed)));
            Assert.Throws<ArgumentException>(() => old.CreateSuccessor(b => b.TransferInstance(parentOwned)));
            Assert.That(calls, Is.Zero);
            root.Dispose();
            Assert.That(borrowed.DisposeCount, Is.Zero);
            Assert.That(parentOwned.DisposeCount, Is.EqualTo(1));
        }

        [Test]
        public void InheritedScopedInstanceStaysTheSameInSuccessorChildrenAndCollections()
        {
            var calls = 0;
            var builder = new ContainerBuilder();
            builder.Register<IService>(_ => { calls++; return new Resource(); }, Lifetime.Scoped);
            var root = builder.Build();
            var old = root.CreateScope();
            var moved = (Resource)old.Resolve<IService>();

            var successor = old.CreateSuccessor(b => b.TransferInstance(moved)).Successor;
            var child = successor.CreateScope();

            Assert.That(successor.Resolve<IService>(), Is.SameAs(moved));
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

            var successor = old.CreateSuccessor(b =>
            {
                b.TransferInstance(second);
                b.TransferInstance(first);
            }).Successor;

            Assert.That(successor.Resolve<IEnumerable<IService>>(), Is.EqualTo(new[] { first, second }));
            successor.Dispose();
            Assert.That(first.DisposeCount, Is.EqualTo(1));
            Assert.That(second.DisposeCount, Is.EqualTo(1));
        }

        [Test]
        public void ReentrantDisposalAndSuccessorAreRejectedWithoutChangingTheSource()
        {
            var root = new ContainerBuilder().Build();
            var old = root.CreateScope();
            Assert.Throws<InvalidOperationException>(() => old.CreateSuccessor(b =>
                b.RegisterBuildCallback(_ => root.Dispose())));
            Assert.Throws<InvalidOperationException>(() => old.CreateSuccessor(b =>
                b.RegisterBuildCallback(_ => old.Dispose())));
            Assert.Throws<InvalidOperationException>(() => old.CreateSuccessor(b =>
                b.RegisterBuildCallback(_ => old.CreateSuccessor())));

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

            var successor = old.CreateSuccessor(b => b.TransferInstance(moved)).Successor;

            Assert.That(successor.Resolve<GenericResource<int>>(), Is.SameAs(moved));
            Assert.Throws<VContainerException>(() => successor.Resolve<GenericResource<string>>());
            successor.Dispose();
            Assert.That(moved.DisposeCount, Is.EqualTo(1));
        }

        [Test]
        public void BuildAndRollbackFailuresAreBothReportedWhileSourceRemainsUsable()
        {
            var old = new ContainerBuilder().Build();
            var error = Assert.Throws<AggregateException>(() => old.CreateSuccessor(b =>
            {
                b.RegisterDisposeCallback(_ => throw new ArgumentException("rollback"));
                b.RegisterBuildCallback(_ => throw new InvalidOperationException("build"));
            }));

            Assert.That(error.Flatten().InnerExceptions.Select(e => e.Message), Is.EquivalentTo(new[] { "build", "rollback" }));
            Assert.That(old.Resolve<IObjectResolver>(), Is.SameAs(old));
            old.Dispose();
        }

        [Test]
        public void RepeatedSuccessorKeepsInheritedCollectionsFixedToTheTransferredInstance()
        {
            var calls = 0;
            var builder = new ContainerBuilder();
            builder.Register<IService>(_ => { calls++; return new Resource(); }, Lifetime.Scoped);
            var root = builder.Build();
            var old = root.CreateScope();
            var moved = (Resource)old.Resolve<IService>();

            var first = old.CreateSuccessor(b => b.TransferInstance(moved)).Successor;
            var second = first.CreateSuccessor(b => b.TransferInstance(moved)).Successor;

            Assert.That(second.CreateScope().Resolve<IEnumerable<IService>>(), Is.EqualTo(new[] { moved }));
            Assert.That(calls, Is.EqualTo(1));
            root.Dispose();
            Assert.That(moved.DisposeCount, Is.EqualTo(1));
        }

        [Test]
        public void OldCleanupCannotDisposeTheSuccessorOrItsParent()
        {
            var parent = new ContainerBuilder().Build();
            IObjectResolver candidate = null;
            var old = parent.CreateScope(b =>
            {
                b.RegisterDisposeCallback(_ => parent.Dispose());
                b.RegisterDisposeCallback(_ => candidate.Dispose());
            });

            var result = old.CreateSuccessor(b => b.RegisterBuildCallback(c => candidate = c));

            Assert.That(result.CleanupErrors.Count, Is.EqualTo(2));
            Assert.That(result.Successor.Resolve<IObjectResolver>(), Is.SameAs(candidate));
            Assert.That(parent.Resolve<IObjectResolver>(), Is.SameAs(parent));
            parent.Dispose();
            Assert.Throws<ObjectDisposedException>(() => candidate.Resolve<IObjectResolver>());
        }

        [Test]
        public void ParentBorrowedMappingsAreNotCopiedIntoTheSuccessor()
        {
            var moved = new Resource();
            var builder = new ContainerBuilder();
            builder.RegisterInstance(moved).As<IService>().Keyed("parent");
            var parent = builder.Build();
            var old = parent.CreateScope(b => b.RegisterInstance(moved, InstanceOwnership.Container).Keyed("child"));

            var successor = old.CreateSuccessor(b => b.TransferInstance(moved)).Successor;

            Assert.That(successor.TryGetRegistration(typeof(IService), out _, "parent"), Is.False);
            Assert.That(successor.Resolve<IService>("parent"), Is.SameAs(moved));
            Assert.That(successor.Resolve<Resource>("child"), Is.SameAs(moved));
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

            var successor = old.CreateSuccessor(b =>
            {
                b.TransferInstance(moved);
                b.RegisterInstance(moved).As<IAlias>().Keyed("alias");
            }).Successor;

            Assert.That(successor.Resolve<IAlias>("alias"), Is.SameAs(moved));
            successor.Dispose();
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

            var successor = old.CreateSuccessor(b =>
            {
                b.TransferInstance(moved);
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
            }).Successor;

            successor.Dispose();

            Assert.That(order, Is.EqualTo(new[] { "dependent", "state" }));
        }

        [Test]
        public void OrdinaryBuildersCannotSelectInstancesForTransfer()
        {
            var resource = new Resource();
            var builder = new ContainerBuilder();
            builder.RegisterInstance(resource, InstanceOwnership.Container);

            Assert.Throws<InvalidOperationException>(() => builder.TransferInstance(resource));

            var container = builder.Build();
            Assert.That(container.Resolve<Resource>(), Is.SameAs(resource));
            container.Dispose();
            Assert.That(resource.DisposeCount, Is.EqualTo(1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SuccessorBuildersCannotBeBuiltEarlyOrReused(bool childScope)
        {
            var moved = new Resource();
            var rootBuilder = new ContainerBuilder();
            if (!childScope)
            {
                rootBuilder.RegisterInstance(moved, InstanceOwnership.Container);
            }
            var root = rootBuilder.Build();
            var old = childScope
                ? root.CreateScope(b => b.RegisterInstance(moved, InstanceOwnership.Container)) : root;
            ContainerBuilder captured = null;

            var result = old.CreateSuccessor(builder =>
            {
                captured = (ContainerBuilder)builder;
                builder.TransferInstance(moved);
                Assert.Throws<InvalidOperationException>(() => captured.Build());
                if (captured is ScopedContainerBuilder scoped)
                {
                    Assert.Throws<InvalidOperationException>(() => scoped.BuildScope());
                }
                builder.RegisterBuildCallback(_ =>
                {
                    Assert.Throws<InvalidOperationException>(() => captured.Build());
                    Assert.Throws<InvalidOperationException>(() => captured.TransferInstance(moved));
                });
            });

            Assert.Throws<InvalidOperationException>(() => captured.TransferInstance(moved));
            Assert.Throws<InvalidOperationException>(() => captured.Build());
            Assert.That(result.Successor.Resolve<Resource>(), Is.SameAs(moved));
            result.Successor.Dispose();
            root.Dispose();
            Assert.That(moved.DisposeCount, Is.EqualTo(1));
        }

        [Test]
        public void ConfigurationFailureLeavesTheSourceUsableAndClosesTransferSelection()
        {
            var moved = new Resource();
            var builder = new ContainerBuilder();
            builder.RegisterInstance(moved, InstanceOwnership.Container);
            var old = builder.Build();
            ContainerBuilder captured = null;

            Assert.Throws<InvalidOperationException>(() => old.CreateSuccessor(b =>
            {
                captured = (ContainerBuilder)b;
                b.TransferInstance(moved);
                throw new InvalidOperationException("configuration");
            }));

            Assert.Throws<InvalidOperationException>(() => captured.TransferInstance(moved));
            Assert.Throws<InvalidOperationException>(() => captured.Build());
            Assert.That(old.Resolve<Resource>(), Is.SameAs(moved));
            Assert.That(moved.DisposeCount, Is.Zero);
            var successor = old.CreateSuccessor(b => b.TransferInstance(moved)).Successor;
            successor.Dispose();
            Assert.That(moved.DisposeCount, Is.EqualTo(1));
        }
    }
}
