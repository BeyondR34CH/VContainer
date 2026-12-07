using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;

namespace VContainer.Internal
{
    class BuilderCallbackDisposable : IDisposable
    {
        public event Action<IObjectResolver> Disposing;
        readonly IObjectResolver container;

        [Inject]
        public BuilderCallbackDisposable(IObjectResolver container)
        {
            this.container = container;
        }

        public void Dispose()
        {
            var callbacks = Disposing;
            Disposing = null;
            if (callbacks == null)
            {
                return;
            }

            List<Exception> exceptions = null;
            foreach (Action<IObjectResolver> callback in callbacks.GetInvocationList())
            {
                try
                {
                    callback(container);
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
    }
}
