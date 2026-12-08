using System;
using System.Collections.Generic;
using VContainer.Internal;

namespace VContainer
{
    public readonly struct ScopeReplacementResult<TScope>
    {
        public TScope NewScope { get; }
        public IReadOnlyList<Exception> CleanupErrors { get; }

        internal ScopeReplacementResult(TScope newScope, IReadOnlyList<Exception> cleanupErrors)
        {
            NewScope = newScope;
            CleanupErrors = cleanupErrors;
        }
    }

    public static class ScopeReplacementExtensions
    {
        public static ScopeReplacementResult<IObjectResolver> ReplaceScope(this IObjectResolver source,
            IReadOnlyList<object> instances, Action<IContainerBuilder> installation = null)
        {
#if UNITY_2018_4_OR_NEWER
            if (source?.ApplicationOrigin is Unity.LifetimeScope owner && ReferenceEquals(owner.Container, source))
            {
                throw new InvalidOperationException("Use LifetimeScope.Replace to replace a Unity scope.");
            }
#endif
            return ScopeReplacement.Replace(source, instances, installation);
        }
    }

    static class ScopeReplacement
    {
        internal static ScopedContainer GetScope(IObjectResolver container)
        {
            if (container is Container root)
            {
                return root.ReplacementScope;
            }
            if (container is ScopedContainer scope)
            {
                return scope;
            }
            throw new ArgumentException("Replacement requires a VContainer container.", nameof(container));
        }

        internal static ScopeReplacementResult<IObjectResolver> Replace(IObjectResolver source,
            IReadOnlyList<object> instances, Action<IContainerBuilder> installation,
            Action<IObjectResolver> committed = null, Action<IObjectResolver> validate = null)
        {
            if (instances == null)
            {
                throw new ArgumentNullException(nameof(instances));
            }
            var scope = GetScope(source);
            var guards = scope.BeginReplacement();
            ScopedContainer replacementScope = null;
            try
            {
                var owned = scope.SelectInstances(instances);
                var transfers = scope.CollectTransfers(owned);
                var builder = scope.Parent == null
                    ? new ContainerBuilder()
                    : new ScopedContainerBuilder(scope.Root, scope.Parent);
                builder.ApplicationOrigin = source.ApplicationOrigin;
                installation?.Invoke(builder);
                var replacement = builder.BuildReplacement(scope.Parent as ScopedContainer, transfers, owned, validate);
                replacementScope = GetScope(replacement);

                // All validation and user callbacks precede this ownership change.
                scope.CommitReplacement(replacementScope, owned);
                committed?.Invoke(replacement);
                scope.EndReplacement();
                replacementScope.ProtectReplacement();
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
                return new ScopeReplacementResult<IObjectResolver>(replacement, errors.AsReadOnly());
            }
            finally
            {
                replacementScope?.EndReplacement();
                foreach (var guard in guards)
                {
                    guard.EndReplacement();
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
        internal IObjectResolver BuildReplacement(ScopedContainer parent,
            IReadOnlyList<Registration> transfers, IReadOnlyList<IDisposable> borrowed, Action<IObjectResolver> validate)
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
    }

    public sealed partial class Container
    {
        internal ScopedContainer ReplacementScope => rootScope;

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
        bool replacing;

        internal void ThrowIfReplacing()
        {
            if (replacing)
            {
                throw new InvalidOperationException("The scope is participating in a replacement.");
            }
        }

        internal List<ScopedContainer> BeginReplacement()
        {
            var guards = new List<ScopedContainer>();
            for (var scope = this; scope != null; scope = scope.Parent as ScopedContainer)
            {
                scope.ThrowIfInactive();
                scope.ThrowIfReplacing();
                guards.Add(scope);
            }
            foreach (var scope in guards)
            {
                scope.replacing = true;
            }
            return guards;
        }

        internal void ProtectReplacement() => replacing = true;
        internal void EndReplacement() => replacing = false;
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

        internal void CommitReplacement(ScopedContainer replacement, IReadOnlyList<IDisposable> instances)
        {
            disposables.TransferTo(replacement.disposables, instances);
            if (parentNode != null)
            {
                replacement.parentNode = parentNode;
                parentNode.Value = replacement;
                parentNode = null;
            }
        }
    }
}
