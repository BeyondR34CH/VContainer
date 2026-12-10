using System;
using System.Linq;
using NUnit.Framework;

namespace VContainer.Tests.Unity
{
    public class SourceGeneratorTest
    {
        [Test]
        public void PackagedGeneratorInjectsRegisteredTypes()
        {
            var builder = new ContainerBuilder();
            var dependency = new GeneratedDependency();
            builder.RegisterInstance(dependency);
            builder.Register<GeneratedService>(Lifetime.Singleton);
            using (var container = builder.Build())
            {
                var service = container.Resolve<GeneratedService>();
                Assert.That(service.ConstructorDependency, Is.SameAs(dependency));
                Assert.That(service.FieldDependency, Is.SameAs(dependency));
                Assert.That(service.PropertyDependency, Is.SameAs(dependency));
                Assert.That(service.MethodDependency, Is.SameAs(dependency));
                Assert.That(typeof(GeneratedService).Assembly.GetType(typeof(GeneratedService).FullName + "GeneratedInjector"), Is.Not.Null);
            }
            Assert.That(AppDomain.CurrentDomain.GetAssemblies().Any(assembly => assembly.GetName().Name == "VContainer.SourceGenerator"), Is.False);
        }

        [Test]
        public void PackagedGeneratorCreatesUnregisteredService()
        {
            var builder = new ContainerBuilder();
            var dependency = new GeneratedDependency();
            builder.RegisterInstance(dependency);
            using (var container = builder.Build())
            {
                var service = container.CreateInstance<CreatedService>();
                Assert.That(service.Dependency, Is.SameAs(dependency));
                Assert.That(typeof(CreatedService).Assembly.GetType(typeof(CreatedService).FullName + "GeneratedInjector"), Is.Not.Null);
            }
        }

        [Test]
        public void IgnoredTypesUseReflection()
        {
            var builder = new ContainerBuilder();
            var dependency = new GeneratedDependency();
            builder.RegisterInstance(dependency);
            builder.Register<ReflectionService>(Lifetime.Singleton);
            using (var container = builder.Build())
            {
                Assert.That(container.Resolve<ReflectionService>().Dependency, Is.SameAs(dependency));
                Assert.That(typeof(ReflectionService).Assembly.GetType(typeof(ReflectionService).FullName + "GeneratedInjector"), Is.Null);
            }
        }
    }

    public class GeneratedDependency { }

    public class CreatedService
    {
        public GeneratedDependency Dependency { get; }

        public CreatedService(GeneratedDependency dependency) => Dependency = dependency;
    }

    public class GeneratedService
    {
        public GeneratedDependency ConstructorDependency { get; }
        [Inject] public GeneratedDependency FieldDependency;
        [Inject] public GeneratedDependency PropertyDependency { get; set; }
        public GeneratedDependency MethodDependency { get; private set; }

        public GeneratedService(GeneratedDependency dependency)
        {
            ConstructorDependency = dependency;
        }

        [Inject]
        public void Initialize(GeneratedDependency dependency)
        {
            MethodDependency = dependency;
        }
    }

    [InjectIgnore]
    public class ReflectionService
    {
        [Inject] GeneratedDependency dependency;
        public GeneratedDependency Dependency => dependency;
    }
}
