using System;
using System.Collections.Generic;
using VContainer.Internal;

namespace VContainer
{
    public readonly struct SuccessorResult<TScope>
    {
        public TScope Successor { get; }
        public IReadOnlyList<Exception> CleanupErrors { get; }

        internal SuccessorResult(TScope successor, IReadOnlyList<Exception> cleanupErrors)
        {
            Successor = successor;
            CleanupErrors = cleanupErrors;
        }
    }

    static class ScopeSuccessor
    {
        internal static ScopedContainer GetScope(IObjectResolver container)
        {
            if (container is Container root)
            {
                return root.SuccessorSource;
            }
            if (container is ScopedContainer scope)
            {
                return scope;
            }
            throw new ArgumentException("Successor creation requires a VContainer container.", nameof(container));
        }

        internal static SuccessorResult<IObjectResolver> Create(IObjectResolver source,
            Action<IContainerBuilder> installation,
            Action<IObjectResolver> committed = null, Action<IObjectResolver> validate = null)
        {
            var scope = GetScope(source);
            var guards = scope.BeginSuccessor();
            ScopedContainer successorScope = null;
            try
            {
                var builder = scope.Parent == null
                    ? new ContainerBuilder()
                    : new ScopedContainerBuilder(scope.Root, scope.Parent);
                builder.ApplicationOrigin = source.ApplicationOrigin;
                var instances = builder.ConfigureSuccessor(installation);
                var owned = scope.SelectInstances(instances);
                var transfers = scope.CollectTransfers(owned);
                var successor = builder.BuildSuccessor(scope.Parent as ScopedContainer, transfers, owned, validate);
                successorScope = GetScope(successor);

                // All validation and user callbacks precede this ownership change.
                scope.CommitSuccessor(successorScope, owned);
                committed?.Invoke(successor);
                scope.EndSuccessor();
                successorScope.ProtectSuccessor();
                var errors = new List<Exception>();
                try
                {
                    source.Dispose();
                }
                catch (AggregateException exception)
                {
                    errors.AddRange(exception.Flatten().InnerExceptions);
                }
                catch (Exception exception)
                {
                    errors.Add(exception);
                }
                return new SuccessorResult<IObjectResolver>(successor, errors.AsReadOnly());
            }
            finally
            {
                successorScope?.EndSuccessor();
                foreach (var guard in guards)
                {
                    guard.EndSuccessor();
                }
            }
        }

        internal static void ValidateRegistrations(Registration[] registrations, int count,
            IReadOnlyList<Registration> transfers)
        {
            var transferredServices = new HashSet<(Type, object)>();
            var transferredCollections = new HashSet<Type>();
            foreach (var transfer in transfers)
            {
                foreach (var service in Services(transfer))
                {
                    transferredServices.Add((service, transfer.Key));
                    transferredCollections.Add(typeof(IEnumerable<>).MakeGenericType(service));
                    transferredCollections.Add(typeof(IReadOnlyList<>).MakeGenericType(service));
                }
            }
            for (var i = 0; i < count; i++)
            {
                foreach (var service in Services(registrations[i]))
                {
                    if (transferredServices.Contains((service, registrations[i].Key)) ||
                        transferredCollections.Contains(service))
                    {
                        throw new VContainerException(service, "A new registration conflicts with a transferred service.");
                    }
                }
            }
        }

        static IEnumerable<Type> Services(Registration registration)
            => registration.InterfaceTypes ?? (IReadOnlyList<Type>)new[] { registration.ImplementationType };
    }

    public partial class ContainerBuilder
    {
        enum SuccessorBuildState
        {
            None,
            Configuring,
            Configured,
            Building,
            Complete
        }

        SuccessorBuildState successorBuildState;
        List<object> successorInstances;

        internal IReadOnlyList<object> ConfigureSuccessor(Action<IContainerBuilder> installation)
        {
            successorBuildState = SuccessorBuildState.Configuring;
            var instances = new List<object>();
            successorInstances = instances;
            try
            {
                installation?.Invoke(this);
                return instances;
            }
            finally
            {
                successorInstances = null;
                successorBuildState = SuccessorBuildState.Configured;
            }
        }

        internal void AddSuccessorInstance(object instance)
        {
            if (successorBuildState != SuccessorBuildState.Configuring)
            {
                throw new InvalidOperationException("Instances can only be selected while configuring a successor.");
            }
            if (instance == null)
            {
                throw new ArgumentNullException(nameof(instance));
            }
            successorInstances.Add(instance);
        }

        internal void ThrowIfSuccessorBuilder()
        {
            if (successorBuildState != SuccessorBuildState.None)
            {
                throw new InvalidOperationException("A successor builder is built only by CreateSuccessor.");
            }
        }

        internal IObjectResolver BuildSuccessor(ScopedContainer parent,
            IReadOnlyList<Registration> transfers, IReadOnlyList<IDisposable> borrowed, Action<IObjectResolver> validate)
        {
            if (successorBuildState != SuccessorBuildState.Configured)
            {
                throw new InvalidOperationException("The successor configuration has not completed.");
            }
            successorBuildState = SuccessorBuildState.Building;
            try
            {
                if (parent == null)
                {
                    return BuildContainer((registry, owned) => new Container(registry, ApplicationOrigin, owned),
                        container => validate?.Invoke(container), transfers, borrowed);
                }
                return BuildContainer((registry, owned) =>
                    new ScopedContainer(registry, parent.Root, parent, ApplicationOrigin, ownedInstances: owned),
                    container => validate?.Invoke(container), transfers, borrowed);
            }
            finally
            {
                successorBuildState = SuccessorBuildState.Complete;
            }
        }
    }

    public sealed partial class Container
    {
        internal ScopedContainer SuccessorSource => rootScope;

        internal bool TryGetExisting(Registration registration, out object instance)
        {
            if (sharedInstances.TryGetValue(registration, out var lazy) && lazy.IsValueCreated)
            {
                instance = lazy.Value;
                return true;
            }
            instance = null;
            return false;
        }

        internal IEnumerable<Registration> CreatedRegistrations => sharedInstances.Keys;
    }

    public sealed partial class ScopedContainer
    {
        bool creatingSuccessor;

        internal void ThrowIfCreatingSuccessor()
        {
            if (creatingSuccessor)
            {
                throw new InvalidOperationException("The scope is participating in successor creation.");
            }
        }

        internal List<ScopedContainer> BeginSuccessor()
        {
            var guards = new List<ScopedContainer>();
            for (var scope = this; scope != null; scope = scope.Parent as ScopedContainer)
            {
                scope.ThrowIfInactive();
                scope.ThrowIfCreatingSuccessor();
                guards.Add(scope);
            }
            foreach (var scope in guards)
            {
                scope.creatingSuccessor = true;
            }
            return guards;
        }

        internal void ProtectSuccessor() => creatingSuccessor = true;
        internal void EndSuccessor() => creatingSuccessor = false;
        internal void Borrow(IReadOnlyList<IDisposable> instances) => disposables.Borrow(instances);

        internal List<IDisposable> SelectInstances(IReadOnlyList<object> instances)
        {
            var selected = new List<IDisposable>();
            foreach (var instance in instances)
            {
                if (!(instance is IDisposable disposable) || !disposables.Contains(disposable))
                {
                    throw new ArgumentException("Only disposable instances directly owned by the source can be transferred.", nameof(instances));
                }
                var duplicate = false;
                foreach (var existing in selected)
                {
                    duplicate |= ReferenceEquals(existing, disposable);
                }
                if (!duplicate)
                {
                    selected.Add(disposable);
                }
            }
            return selected;
        }

        internal List<Registration> CollectTransfers(IReadOnlyList<IDisposable> instances)
        {
            var transfers = new List<Registration>();
            var visited = new HashSet<Registration>();
            var found = new bool[instances.Count];
            void Collect(Registration registration, bool local = false)
            {
                if (!visited.Add(registration))
                {
                    return;
                }
                object instance;
                if (registration.Provider is ExistingInstanceProvider existing)
                {
                    if (!local)
                    {
                        return;
                    }
                    instance = existing.SpawnInstance(null);
                }
                else if (sharedInstances.TryGetValue(registration, out var lazy) && lazy.IsValueCreated)
                {
                    instance = lazy.Value;
                }
                else
                {
                    if (!sharesRootDisposables || !((Container)Root).TryGetExisting(registration, out instance))
                    {
                        return;
                    }
                }
                for (var i = 0; i < instances.Count; i++)
                {
                    if (!ReferenceEquals(instance, instances[i]))
                    {
                        continue;
                    }
                    found[i] = true;
                    var services = registration.InterfaceTypes == null
                        ? null : new List<Type>(registration.InterfaceTypes);
                    transfers.Add(new Registration(registration.ImplementationType, Lifetime.Singleton,
                        services, new ExistingInstanceProvider(instance,
                            (registration.Provider as ExistingInstanceProvider)?.Origin ?? registration.GetIdentity()), registration.Key));
                    break;
                }
            }
            for (var scope = this; scope != null; scope = scope.Parent as ScopedContainer)
            {
                foreach (var registration in scope.registry.Registrations)
                {
                    Collect(registration, ReferenceEquals(scope, this));
                }
            }
            foreach (var registration in sharedInstances.Keys)
            {
                Collect(registration);
            }
            if (sharesRootDisposables)
            {
                foreach (var registration in ((Container)Root).CreatedRegistrations)
                {
                    Collect(registration);
                }
            }
            foreach (var mapped in found)
            {
                if (!mapped)
                {
                    throw new ArgumentException("An owned instance has no transferable registration.", nameof(instances));
                }
            }
            return transfers;
        }

        internal void CommitSuccessor(ScopedContainer successor, IReadOnlyList<IDisposable> instances)
        {
            disposables.TransferTo(successor.disposables, instances);
            if (parentNode != null)
            {
                successor.parentNode = parentNode;
                parentNode.Value = successor;
                parentNode = null;
            }
        }
    }
}
