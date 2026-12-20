using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using VContainer.Diagnostics;
using VContainer.Internal;

namespace VContainer
{
    public interface IObjectResolver : IDisposable
    {
        object ApplicationOrigin { get; }
        DiagnosticsCollector Diagnostics { get; set; }

        /// <summary>
        /// Resolve from type with or without key
        /// </summary>
        /// <remarks>
        /// This version of resolve looks for all of scopes
        /// </remarks>
        object Resolve(Type type, object key = null);

        /// <summary>
        /// Create a new instance of a concrete type and inject its dependencies from this scope.
        /// The caller owns the instance by default. Use Ownership.Container to dispose it with this scope.
        /// </summary>
        object CreateInstance(Type type, Ownership ownership = Ownership.External);

        /// <summary>
        /// Try resolve from type with or without key
        /// </summary>
        /// <remarks>
        /// This version of resolve looks for all of scopes
        /// </remarks>
        /// <returns>Successfully resolved</returns>
        bool TryResolve(Type type, out object resolved, object key = null);

        /// <summary>
        /// Resolve from meta with registration
        /// </summary>
        /// <remarks>
        /// This version of resolve will look for instances from only the registration information already founds.
        /// </remarks>
        object Resolve(Registration registration);

        IScopedObjectResolver CreateScope(Action<IContainerBuilder> installation = null);

        void Inject(object instance);
        bool TryGetRegistration(Type type, out Registration registration, object key = null);
    }

    public interface IScopedObjectResolver : IObjectResolver
    {
        IObjectResolver Root { get; }
        IScopedObjectResolver Parent { get; }
    }

    public enum Lifetime
    {
        Transient,
        Singleton,
        Scoped
    }

    interface IContainerLifecycle
    {
        void ThrowIfDisposed();
        void RegisterDisposedCallback(Action callback);
    }

    public sealed class ScopedContainer : IScopedObjectResolver, IContainerLifecycle
    {
        public IObjectResolver Root { get; }
        public IScopedObjectResolver Parent { get; }
        public object ApplicationOrigin { get; }
        public DiagnosticsCollector Diagnostics { get; set; }

        readonly Registry registry;
        readonly ConcurrentDictionary<Registration, Lazy<object>> sharedInstances = new ConcurrentDictionary<Registration, Lazy<object>>();
        readonly CompositeDisposable disposables;
        readonly bool sharesRootDisposables;
        readonly Func<Registration, Lazy<object>> createInstance;
        readonly LinkedList<ScopedContainer> children = new LinkedList<ScopedContainer>();
        LinkedListNode<ScopedContainer> parentNode;
        bool disposing;
        Action clearRoot;
        Action onDisposed;
        Action resumeParentDispose;
        List<Exception> disposalExceptions;

        internal ScopedContainer(
            Registry registry,
            IObjectResolver root,
            IScopedObjectResolver parent = null,
            object applicationOrigin = null,
            CompositeDisposable disposables = null,
            IReadOnlyList<IDisposable> ownedInstances = null)
        {
            Root = root;
            Parent = parent;
            ApplicationOrigin = applicationOrigin;
            this.registry = registry;
            sharesRootDisposables = disposables != null;
            this.disposables = disposables ?? new CompositeDisposable();
            if (ownedInstances != null)
            {
                foreach (var instance in ownedInstances)
                {
                    this.disposables.Add(instance);
                }
            }
            createInstance = registration =>
            {
                return new Lazy<object>(() =>
                {
                    var instance = registration.SpawnInstance(this);
                    if (instance is IDisposable disposable && !(registration.Provider is ExistingInstanceProvider))
                    {
                        this.disposables.Add(disposable);
                    }
                    return instance;
                });
            };
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public object Resolve(Type type, object key = null)
        {
            disposables.ThrowIfDisposed();
            if (TryFindRegistration(type, key, out var registration))
            {
                return Resolve(registration);
            }
            throw new VContainerException(type, $"No such registration of type: {type}{(key == null ? string.Empty : $" with Key: {key}")}");
        }

        public object CreateInstance(Type type, Ownership ownership = Ownership.External)
            => CreateInstanceCore<object>(type, ownership, this);

        internal T CreateInstanceCore<T>(Type type, Ownership ownership, IObjectResolver resolver)
        {
            disposables.ThrowIfDisposed();
            if (type.IsInterface || type.IsAbstract || type.ContainsGenericParameters)
            {
                throw new VContainerException(type, $"Cannot create an instance of type: {type}");
            }
            var injector = InjectorCache.GetOrBuild(type);
            if (typeof(T).IsValueType && injector is IInjector<T> typed &&
                (ownership != Ownership.Container || !typeof(IDisposable).IsAssignableFrom(type)))
            {
                return typed.CreateInstanceTyped(resolver, null);
            }

            var instance = injector.CreateInstance(resolver, null);
            if (ownership == Ownership.Container && instance is IDisposable disposable)
            {
                disposables.Add(disposable);
            }
            return (T)instance;
        }

        public bool TryResolve(Type type, out object resolved, object key = null)
        {
            disposables.ThrowIfDisposed();
            if (TryFindRegistration(type, key, out var registration))
            {
                resolved = Resolve(registration);
                return true;
            }

            resolved = default;
            return false;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public object Resolve(Registration registration)
        {
            disposables.ThrowIfDisposed();
            if (Diagnostics != null)
            {
                return Diagnostics.TraceResolve(registration, ResolveCore);
            }
            return ResolveCore(registration);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public IScopedObjectResolver CreateScope(Action<IContainerBuilder> installation = null)
        {
            ThrowIfInactive();
            var containerBuilder = new ScopedContainerBuilder(Root, this)
            {
                ApplicationOrigin = ApplicationOrigin
            };
            installation?.Invoke(containerBuilder);
            return containerBuilder.BuildScope();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Inject(object instance)
        {
            disposables.ThrowIfDisposed();
            var injector = InjectorCache.GetOrBuild(instance.GetType());
            injector.Inject(instance, this, null);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryGetRegistration(Type type, out Registration registration, object key = null)
        {
            disposables.ThrowIfDisposed();
            return registry.TryGet(type, key, out registration);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Dispose()
        {
            if (sharesRootDisposables)
            {
                Root.Dispose();
            }
            else
            {
                DisposeCore();
            }
        }

        internal void AttachToParent()
        {
            ThrowIfInactive();
            var parent = (ScopedContainer)Parent;
            parent.ThrowIfInactive();
            // Child builds may finish concurrently; disposal is coordinated by the caller.
            lock (parent.children)
            {
                parentNode = parent.children.AddLast(this);
            }
        }

        internal void ThrowIfInactive()
        {
            if (disposing)
            {
                throw new ObjectDisposedException(nameof(IObjectResolver));
            }
        }

        internal void DisposeCore(Action clearRoot = null)
        {
            if (disposing)
            {
                return;
            }
            disposing = true;
            this.clearRoot = clearRoot;
            DisposeChildren();
        }

        void DisposeChildren()
        {
            while (children.Last != null)
            {
                var child = children.Last.Value;
                if (child.disposing)
                {
                    // A child callback can dispose its parent. Finish that child first.
                    child.resumeParentDispose = DisposeChildren;
                    return;
                }
                try
                {
                    child.Dispose();
                }
                catch (Exception exception)
                {
                    AddDisposalException(exception);
                }
            }

            try
            {
                disposables.Dispose(FinishDispose);
            }
            catch (Exception exception)
            {
                AddDisposalException(exception);
            }

            var exceptions = disposalExceptions;
            disposalExceptions = null;
            if (exceptions?.Count == 1)
            {
                ExceptionDispatchInfo.Capture(exceptions[0]).Throw();
            }
            if (exceptions != null)
            {
                throw new AggregateException(exceptions);
            }
        }

        void FinishDispose()
        {
            sharedInstances.Clear();
            Diagnostics?.Clear();
            clearRoot?.Invoke();
            clearRoot = null;
            if (parentNode != null)
            {
                parentNode.List.Remove(parentNode);
                parentNode = null;
            }
            try
            {
                onDisposed?.Invoke();
            }
            finally
            {
                onDisposed = null;
                var continuation = resumeParentDispose;
                resumeParentDispose = null;
                continuation?.Invoke();
            }
        }

        void AddDisposalException(Exception exception)
        {
            if (disposalExceptions == null)
            {
                disposalExceptions = new List<Exception>();
            }
            disposalExceptions.Add(exception);
        }

        void IContainerLifecycle.ThrowIfDisposed() => ThrowIfInactive();

        void IContainerLifecycle.RegisterDisposedCallback(Action callback) => onDisposed += callback;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        object ResolveCore(Registration registration)
        {
            switch (registration.Lifetime)
            {
                case Lifetime.Singleton:
                    if (Parent is null)
                        return Root.Resolve(registration);

                    if (!registry.Exists(registration.ImplementationType, registration.Key))
                        return Parent.Resolve(registration);

                    return CreateTrackedInstance(registration);

                case Lifetime.Scoped:
                    return CreateTrackedInstance(registration);

                default:
                    return registration.SpawnInstance(this);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        object CreateTrackedInstance(Registration registration)
        {
            var lazy = sharedInstances.GetOrAdd(registration, createInstance);
            return lazy.Value;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal bool TryFindRegistration(Type type, object key, out Registration registration)
        {
            IScopedObjectResolver scope = this;
            while (scope != null)
            {
                if (scope.TryGetRegistration(type, out registration, key))
                {
                    return true;
                }
                scope = scope.Parent;
            }

            registration = default;
            return false;
        }
    }

    public sealed class Container : IObjectResolver, IContainerLifecycle
    {
        public object ApplicationOrigin { get; }
        public DiagnosticsCollector Diagnostics { get; set; }

        readonly Registry registry;
        readonly ScopedContainer rootScope;
        readonly ConcurrentDictionary<Registration, Lazy<object>> sharedInstances = new ConcurrentDictionary<Registration, Lazy<object>>();
        readonly CompositeDisposable disposables = new CompositeDisposable();
        readonly Func<Registration, Lazy<object>> createInstance;

        internal Container(Registry registry, object applicationOrigin = null, IReadOnlyList<IDisposable> ownedInstances = null)
        {
            this.registry = registry;
            // Scoped and singleton registrations in the root have one disposal owner.
            rootScope = new ScopedContainer(registry, this, applicationOrigin: applicationOrigin, disposables: disposables);
            if (ownedInstances != null)
            {
                foreach (var instance in ownedInstances)
                {
                    disposables.Add(instance);
                }
            }

            createInstance = registration =>
            {
                return new Lazy<object>(() =>
                {
                    var instance = registration.SpawnInstance(this);
                    if (instance is IDisposable disposable && !(registration.Provider is ExistingInstanceProvider))
                    {
                        disposables.Add(disposable);
                    }
                    return instance;
                });
            };

            ApplicationOrigin = applicationOrigin;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public object Resolve(Type type, object key = null)
        {
            disposables.ThrowIfDisposed();
            if (TryGetRegistration(type, out var registration, key))
            {
                return Resolve(registration);
            }
            throw new VContainerException(type, $"No such registration of type: {type}{(key == null ? string.Empty : $" with Key: {key}")}");
        }

        public object CreateInstance(Type type, Ownership ownership = Ownership.External)
            => rootScope.CreateInstanceCore<object>(type, ownership, this);

        internal T CreateValue<T>(Ownership ownership)
            => rootScope.CreateInstanceCore<T>(typeof(T), ownership, this);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryResolve(Type type, out object resolved, object key = null)
        {
            disposables.ThrowIfDisposed();
            if (TryGetRegistration(type, out var registration, key))
            {
                resolved = Resolve(registration);
                return true;
            }

            resolved = default;
            return false;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public object Resolve(Registration registration)
        {
            disposables.ThrowIfDisposed();
            if (Diagnostics != null)
            {
                return Diagnostics.TraceResolve(registration, ResolveCore);
            }
            return ResolveCore(registration);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public IScopedObjectResolver CreateScope(Action<IContainerBuilder> installation = null)
            => rootScope.CreateScope(installation);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Inject(object instance)
        {
            disposables.ThrowIfDisposed();
            var injector = InjectorCache.GetOrBuild(instance.GetType());
            injector.Inject(instance, this, null);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryGetRegistration(Type type, out Registration registration, object key = null)
        {
            disposables.ThrowIfDisposed();
            return registry.TryGet(type, key, out registration);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Dispose()
        {
            rootScope.DisposeCore(() =>
            {
                sharedInstances.Clear();
                Diagnostics?.Clear();
            });
        }

        void IContainerLifecycle.ThrowIfDisposed() => rootScope.ThrowIfInactive();

        void IContainerLifecycle.RegisterDisposedCallback(Action callback)
            => ((IContainerLifecycle)rootScope).RegisterDisposedCallback(callback);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        object ResolveCore(Registration registration)
        {
            switch (registration.Lifetime)
            {
                case Lifetime.Singleton:
                    var singleton = sharedInstances.GetOrAdd(registration, createInstance);
                    return singleton.Value;

                case Lifetime.Scoped:
                    return rootScope.Resolve(registration);

                default:
                    return registration.SpawnInstance(this);
            }
        }
    }
}

