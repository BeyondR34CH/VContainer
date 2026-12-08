using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace VContainer.Internal
{
    sealed class CompositeDisposable : IDisposable
    {
        readonly Stack<IDisposable> disposables = new Stack<IDisposable>();
        readonly HashSet<IDisposable> tracked = new HashSet<IDisposable>(new ReferenceComparer());
        HashSet<IDisposable> borrowed;
        int state;

        public void ThrowIfDisposed()
        {
            if (Volatile.Read(ref state) == 2)
            {
                throw new ObjectDisposedException(nameof(IObjectResolver));
            }
        }

        public void Dispose() => Dispose(null);

        public void Dispose(Action onDisposed)
        {
            lock (disposables)
            {
                if (state != 0)
                {
                    return;
                }
                state = 1;
            }

            List<Exception> exceptions = null;
            try
            {
                while (true)
                {
                    IDisposable disposable;
                    lock (disposables)
                    {
                        if (disposables.Count == 0)
                        {
                            state = 2;
                            tracked.Clear();
                            borrowed = null;
                            break;
                        }
                        disposable = disposables.Pop();
                        if (!tracked.Contains(disposable))
                        {
                            continue;
                        }
                    }
                    try
                    {
                        disposable.Dispose();
                    }
                    catch (Exception exception)
                    {
                        if (exceptions == null)
                        {
                            exceptions = new List<Exception>();
                        }
                        exceptions.Add(exception);
                    }
                }
            }
            finally
            {
                try
                {
                    onDisposed?.Invoke();
                }
                catch (Exception exception)
                {
                    if (exceptions == null)
                    {
                        exceptions = new List<Exception>();
                    }
                    exceptions.Add(exception);
                }
            }

            if (exceptions?.Count == 1)
            {
                ExceptionDispatchInfo.Capture(exceptions[0]).Throw();
            }
            if (exceptions != null)
            {
                throw new AggregateException(exceptions);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Add(IDisposable disposable)
        {
            lock (disposables)
            {
                if (state != 2)
                {
                    if (borrowed?.Contains(disposable) == true)
                    {
                        return;
                    }
                    if (tracked.Add(disposable))
                    {
                        disposables.Push(disposable);
                    }
                    return;
                }
            }
            // A creation already in flight must not leak after disposal completes.
            disposable.Dispose();
            throw new ObjectDisposedException(nameof(IObjectResolver));
        }

        public bool Contains(IDisposable instance) => tracked.Contains(instance);

        public void Borrow(IReadOnlyList<IDisposable> instances)
        {
            borrowed = new HashSet<IDisposable>(instances, new ReferenceComparer());
        }

        public void BorrowFrom(CompositeDisposable source) => borrowed = source.borrowed;

        public void TransferTo(CompositeDisposable destination, IReadOnlyList<IDisposable> instances)
        {
            var existing = destination.disposables.ToArray();
            borrowed = borrowed ?? new HashSet<IDisposable>(new ReferenceComparer());
            destination.borrowed = null;
            destination.disposables.Clear();
            foreach (var instance in instances)
            {
                tracked.Remove(instance);
                borrowed.Add(instance);
                destination.Add(instance);
            }
            // These objects existed before construction, so new dependents are released first.
            for (var i = existing.Length - 1; i >= 0; i--)
            {
                destination.disposables.Push(existing[i]);
            }
        }

        sealed class ReferenceComparer : IEqualityComparer<IDisposable>
        {
            public bool Equals(IDisposable x, IDisposable y) => ReferenceEquals(x, y);
            public int GetHashCode(IDisposable value) => RuntimeHelpers.GetHashCode(value);
        }
    }
}
