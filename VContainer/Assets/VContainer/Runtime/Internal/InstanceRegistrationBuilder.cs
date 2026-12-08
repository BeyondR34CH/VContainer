using System;
using System.Runtime.CompilerServices;
using System.Threading;

namespace VContainer.Internal
{
    sealed class InstanceRegistrationBuilder : RegistrationBuilder
    {
        readonly object implementationInstance;
        internal object Instance => implementationInstance;
        internal bool OwnsInstance => ownership == InstanceOwnership.Container;
        readonly InstanceOwnership ownership;
        int ownershipTaken;

        public InstanceRegistrationBuilder(object implementationInstance, InstanceOwnership ownership = InstanceOwnership.External)
            : base(implementationInstance.GetType(), Lifetime.Singleton)
        {
            if (ownership != InstanceOwnership.External && ownership != InstanceOwnership.Container)
            {
                throw new ArgumentOutOfRangeException(nameof(ownership));
            }
            if (ownership == InstanceOwnership.Container && !(implementationInstance is IDisposable))
            {
                throw new ArgumentException("An owned instance must implement IDisposable.", nameof(implementationInstance));
            }
            this.implementationInstance = implementationInstance;
            this.ownership = ownership;
        }

        public IDisposable TakeOwnership()
        {
            if (ownership == InstanceOwnership.External)
            {
                return null;
            }
            if (Interlocked.Exchange(ref ownershipTaken, 1) != 0)
            {
                throw new InvalidOperationException("An owning instance registration can only be built once.");
            }
            return (IDisposable)implementationInstance;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public override Registration Build()
        {
            var spawner = new ExistingInstanceProvider(implementationInstance);
            return new Registration(ImplementationType, Lifetime, InterfaceTypes, spawner, Key);
        }
    }
}
