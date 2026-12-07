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
                            break;
                        }
                        disposable = disposables.Pop();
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

        sealed class ReferenceComparer : IEqualityComparer<IDisposable>
        {
            public bool Equals(IDisposable x, IDisposable y) => ReferenceEquals(x, y);
            public int GetHashCode(IDisposable value) => RuntimeHelpers.GetHashCode(value);
        }
    }
}
