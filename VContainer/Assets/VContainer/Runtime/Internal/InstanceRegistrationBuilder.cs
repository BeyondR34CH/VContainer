using System;
using System.Runtime.CompilerServices;
using System.Threading;

namespace VContainer.Internal
{
    sealed class InstanceRegistrationBuilder : RegistrationBuilder
    {
        readonly object implementationInstance;
        readonly Ownership ownership;
        int ownershipTaken;

        public InstanceRegistrationBuilder(object implementationInstance, Ownership ownership = Ownership.External)
            : base(implementationInstance.GetType(), Lifetime.Singleton)
        {
            if (ownership != Ownership.External && ownership != Ownership.Container)
            {
                throw new ArgumentOutOfRangeException(nameof(ownership));
            }
            this.implementationInstance = implementationInstance;
            this.ownership = ownership;
        }

        public IDisposable TakeOwnership()
        {
            if (ownership == Ownership.External)
            {
                return null;
            }
            if (Interlocked.Exchange(ref ownershipTaken, 1) != 0)
            {
                throw new InvalidOperationException("An owning instance registration can only be built once.");
            }
            return implementationInstance as IDisposable;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public override Registration Build()
        {
            var spawner = new ExistingInstanceProvider(implementationInstance);
            return new Registration(ImplementationType, Lifetime, InterfaceTypes, spawner, Key);
        }
    }
}
