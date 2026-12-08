using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using VContainer.Diagnostics;
using VContainer.Internal;
#if VCONTAINER_PARALLEL_CONTAINER_BUILD
using System.Threading.Tasks;
#endif

namespace VContainer
{
    public interface IContainerBuilder
    {
        object ApplicationOrigin { get; set; }
        DiagnosticsCollector Diagnostics { get; set; }
        int Count { get; }
        RegistrationBuilder this[int index] { get; set; }

        T Register<T>(T registrationBuilder) where T : RegistrationBuilder;
        void RegisterBuildCallback(Action<IObjectResolver> container);
        bool Exists(Type type, bool includeInterfaceTypes = false, bool findParentScopes = false);
    }

    public sealed class ScopedContainerBuilder : ContainerBuilder
    {
        readonly IObjectResolver root;
        readonly IScopedObjectResolver parent;

        internal ScopedContainerBuilder(IObjectResolver root, IScopedObjectResolver parent)
        {
            this.root = root;
            this.parent = parent;
        }

        public IScopedObjectResolver BuildScope()
        {
            ThrowIfSuccessorBuilder();
            return BuildContainer((registry, ownedInstances) =>
                new ScopedContainer(registry, root, parent, ApplicationOrigin, ownedInstances: ownedInstances),
                container => container.AttachToParent());
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public override IObjectResolver Build() => BuildScope();

        public override bool Exists(Type type, bool includeInterfaceTypes = false, bool findParentScopes = false)
        {
            if (base.Exists(type, includeInterfaceTypes, findParentScopes))
            {
                return true;
            }

            if (findParentScopes)
            {
                var next = parent;
                while (next != null)
                {
                    if (next.TryGetRegistration(type, out var registration))
                    {
                        if (includeInterfaceTypes || registration.ImplementationType == type)
                        {
                            return true;
                        }
                    }
                    next = next.Parent;
                }
            }
            return false;
        }
    }

    public partial class ContainerBuilder : IContainerBuilder
    {
        public object ApplicationOrigin { get; set; }

        public int Count => registrationBuilders.Count;

        public RegistrationBuilder this[int index]
        {
            get => registrationBuilders[index];
            set => registrationBuilders[index] = value;
        }

        public DiagnosticsCollector Diagnostics
        {
            get => diagnostics;
            set
            {
                diagnostics = value;
                diagnostics?.Clear();
            }
        }

        readonly List<RegistrationBuilder> registrationBuilders = new List<RegistrationBuilder>();
        Action<IObjectResolver> buildCallback;
        DiagnosticsCollector diagnostics;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public T Register<T>(T registrationBuilder) where T : RegistrationBuilder
        {
            registrationBuilders.Add(registrationBuilder);
            Diagnostics?.TraceRegister(new RegisterInfo(registrationBuilder));
            return registrationBuilder;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void RegisterBuildCallback(Action<IObjectResolver> callback)
        {
            buildCallback += callback;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public virtual bool Exists(Type type, bool includeInterfaceTypes = false, bool findParentScopes = false)
        {
            foreach (var registrationBuilder in registrationBuilders)
            {
                if (registrationBuilder.ImplementationType == type ||
                    includeInterfaceTypes && registrationBuilder.InterfaceTypes?.Contains(type) == true)
                {
                    return true;
                }
            }
            return false;
        }

        public virtual IObjectResolver Build()
        {
            ThrowIfSuccessorBuilder();
            return BuildContainer((registry, ownedInstances) => new Container(registry, ApplicationOrigin, ownedInstances));
        }

        internal T BuildContainer<T>(Func<Registry, IReadOnlyList<IDisposable>, T> createContainer, Action<T> onBuilt = null,
            IReadOnlyList<Registration> transfers = null, IReadOnlyList<IDisposable> borrowed = null)
            where T : IObjectResolver, IContainerLifecycle
        {
            var ownedInstances = new List<IDisposable>();
            T container = default;
            try
            {
                TakeOwnership(ownedInstances, borrowed);
                container = createContainer(BuildRegistry(transfers), ownedInstances);
                if (borrowed != null)
                {
                    ScopeSuccessor.GetScope(container).Borrow(borrowed);
                }
                container.Diagnostics = Diagnostics;
                EmitCallbacks(container);
                // A build callback may dispose the candidate, but Build must not publish it.
                container.ThrowIfDisposed();
                onBuilt?.Invoke(container);
                return container;
            }
            catch (Exception buildException)
            {
                try
                {
                    if (container != null)
                    {
                        container.Dispose();
                    }
                    else
                    {
                        var rollback = new CompositeDisposable();
                        foreach (var instance in ownedInstances)
                        {
                            rollback.Add(instance);
                        }
                        rollback.Dispose();
                    }
                }
                catch (Exception cleanupException)
                {
                    throw new AggregateException(buildException, cleanupException);
                }
                finally
                {
                    Diagnostics?.Clear();
                }
                throw;
            }
        }

        void TakeOwnership(List<IDisposable> ownedInstances, IReadOnlyList<IDisposable> borrowed)
        {
            var visited = new HashSet<RegistrationBuilder>();
            List<Exception> exceptions = null;
            foreach (var registration in registrationBuilders)
            {
                if (!(registration is InstanceRegistrationBuilder instanceRegistration) || !visited.Add(registration))
                {
                    continue;
                }

                try
                {
                    if (borrowed != null && instanceRegistration.OwnsInstance)
                    {
                        foreach (var borrowedInstance in borrowed)
                        {
                            if (ReferenceEquals(borrowedInstance, instanceRegistration.Instance))
                            {
                                throw new InvalidOperationException("A transferred instance cannot be registered as owned during successor creation.");
                            }
                        }
                    }
                    var instance = instanceRegistration.TakeOwnership();
                    if (instance != null)
                    {
                        ownedInstances.Add(instance);
                    }
                }
                catch (InvalidOperationException exception)
                {
                    // An invalid reused registration must not leave later fresh instances unowned.
                    if (exceptions == null)
                    {
                        exceptions = new List<Exception>();
                    }
                    exceptions.Add(exception);
                }
            }
            if (exceptions?.Count == 1)
            {
                throw exceptions[0];
            }
            if (exceptions != null)
            {
                throw new AggregateException(exceptions);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected Registry BuildRegistry(IReadOnlyList<Registration> transfers = null)
        {
            var registrations = new Registration[registrationBuilders.Count + 1 + (transfers?.Count ?? 0)];

#if VCONTAINER_PARALLEL_CONTAINER_BUILD
            Parallel.For(0, registrationBuilders.Count, i =>
            {
                var registrationBuilder = registrationBuilders[i];
                var registration = registrationBuilder.Build();
                Diagnostics?.TraceBuild(registrationBuilder, registration);
                registrations[i] = registration;
            });
#else
            for (var i = 0; i < registrationBuilders.Count; i++)
            {
                var registrationBuilder = registrationBuilders[i];
                var registration = registrationBuilder.Build();
                Diagnostics?.TraceBuild(registrationBuilder, registration);
                registrations[i] = registration;
            }
#endif
            registrations[registrationBuilders.Count] = new Registration(
                typeof(IObjectResolver),
                Lifetime.Transient,
                null,
                ContainerInstanceProvider.Default);

            if (transfers != null)
            {
                ScopeSuccessor.ValidateRegistrations(registrations, registrationBuilders.Count + 1, transfers);
                for (var i = 0; i < transfers.Count; i++)
                {
                    registrations[registrationBuilders.Count + 1 + i] = transfers[i];
                }
            }

            var registry = Registry.Build(registrations);
            TypeAnalyzer.CheckCircularDependency(registrations, registry);

            return registry;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected void EmitCallbacks(IObjectResolver container)
        {
            buildCallback?.Invoke(container);
            Diagnostics?.NotifyContainerBuilt(container);
        }
    }
}
