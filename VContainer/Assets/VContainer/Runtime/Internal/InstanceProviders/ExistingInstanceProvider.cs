using System.Runtime.CompilerServices;

namespace VContainer.Internal
{
    sealed class ExistingInstanceProvider : IInstanceProvider
    {
        readonly object implementationInstance;
        internal object Origin { get; }
        internal bool IsTransferred => Origin != null;

        public ExistingInstanceProvider(object implementationInstance, object origin = null)
        {
            this.implementationInstance = implementationInstance;
            Origin = origin;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public object SpawnInstance(IObjectResolver resolver) => implementationInstance;
    }
}
