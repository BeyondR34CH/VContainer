using System;
using System.Runtime.CompilerServices;
using NUnit.Framework;

namespace VContainer.Tests
{
    [TestFixture]
    public class KeyedRegistrationTest
    {
        sealed class CollidingKey
        {
            readonly int hash;
            readonly int identity;

            public CollidingKey(Type serviceType, Type collisionType, int identity = 0)
            {
                // Force the keyed registration into the unkeyed query's bucket without
                // relying on string hash randomization or the table's capacity.
                hash = unchecked(RuntimeHelpers.GetHashCode(serviceType) * 397) ^
                       RuntimeHelpers.GetHashCode(collisionType);
                this.identity = identity;
            }

            public override int GetHashCode() => hash;

            public override bool Equals(object obj)
                => obj is CollidingKey other && hash == other.hash && identity == other.identity;
        }

        static ContainerBuilder CreateBuilder(bool differentTypeFirst)
        {
            var builder = new ContainerBuilder();
            if (differentTypeFirst)
            {
                builder.Register<NoDependencyServiceB>(Lifetime.Singleton).Keyed(
                    new CollidingKey(typeof(NoDependencyServiceB), typeof(NoDependencyServiceA)));
            }
            return builder;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CollidingKeyedAndUnkeyedRegistrationsResolveTheirOwnInstances(bool differentTypeFirst)
        {
            var builder = CreateBuilder(differentTypeFirst);
            var key = new CollidingKey(typeof(NoDependencyServiceA), typeof(NoDependencyServiceA));
            builder.Register<NoDependencyServiceA>(Lifetime.Singleton).Keyed(key);
            builder.Register<NoDependencyServiceA>(Lifetime.Singleton);

            using (var container = builder.Build())
            {
                var keyed = container.Resolve<NoDependencyServiceA>(key);
                var unkeyed = container.Resolve<NoDependencyServiceA>();

                Assert.That(unkeyed, Is.Not.SameAs(keyed));
                Assert.That(container.Resolve<NoDependencyServiceA>(), Is.SameAs(unkeyed));
                Assert.That(container.Resolve<NoDependencyServiceA>(key), Is.SameAs(keyed));
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void MissingUnkeyedRegistrationDoesNotMatchCollidingKeyedRegistration(bool differentTypeFirst)
        {
            var builder = CreateBuilder(differentTypeFirst);
            var key = new CollidingKey(typeof(NoDependencyServiceA), typeof(NoDependencyServiceA));
            builder.Register<NoDependencyServiceA>(Lifetime.Singleton).Keyed(key);

            using (var container = builder.Build())
            {
                Assert.That(container.TryResolve<NoDependencyServiceA>(out _), Is.False);
                Assert.Throws<VContainerException>(() => container.Resolve<NoDependencyServiceA>());
                Assert.That(container.Resolve<NoDependencyServiceA>(key), Is.Not.Null);
            }
        }

        [Test]
        public void CollidingObjectKeysUseValueEquality()
        {
            var builder = new ContainerBuilder();
            var firstKey = new CollidingKey(typeof(NoDependencyServiceA), typeof(NoDependencyServiceA), 1);
            var secondKey = new CollidingKey(typeof(NoDependencyServiceA), typeof(NoDependencyServiceA), 2);
            builder.Register<NoDependencyServiceA>(Lifetime.Singleton).Keyed(firstKey);
            builder.Register<NoDependencyServiceA>(Lifetime.Singleton).Keyed(secondKey);

            using (var container = builder.Build())
            {
                var first = container.Resolve<NoDependencyServiceA>(firstKey);
                var second = container.Resolve<NoDependencyServiceA>(secondKey);
                var equalFirstKey = new CollidingKey(typeof(NoDependencyServiceA), typeof(NoDependencyServiceA), 1);

                Assert.That(first, Is.Not.SameAs(second));
                Assert.That(container.Resolve<NoDependencyServiceA>(equalFirstKey), Is.SameAs(first));
            }
        }
    }
}
