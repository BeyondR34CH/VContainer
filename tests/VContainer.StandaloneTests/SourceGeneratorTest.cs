using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NUnit.Framework;
using VContainer.SourceGenerator;

namespace VContainer.Tests
{
    public class SourceGeneratorTest
    {
        static readonly MetadataReference[] References = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
            .Split(Path.PathSeparator)
            .Append(typeof(ContainerBuilder).Assembly.Location)
            .Distinct()
            .Select(path => MetadataReference.CreateFromFile(path))
            .ToArray();

        static CSharpCompilation Compile(string source)
            => CSharpCompilation.Create("InjectorConsumer", new[] { CSharpSyntaxTree.ParseText(source, path: "Consumer.cs") }, References,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        static GeneratorDriver CreateDriver()
            => CSharpGeneratorDriver.Create(new[] { new VContainerIncrementalSourceGenerator().AsSourceGenerator() },
                driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

        [Test]
        public void RegisteredAndAttributedTypeGeneratesOneCompilableInjector()
        {
            var compilation = Compile(@"
using VContainer;
public class Service { [Inject] public Service() {} }
public class Registrations { public void Configure(IContainerBuilder builder) { builder.Register<Service>(Lifetime.Singleton); builder.Register<Service>(Lifetime.Transient); } }");
            var driver = CreateDriver().RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
            Assert.That(diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error), Is.Empty);
            Assert.That(output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error), Is.Empty);
            Assert.That(driver.GetRunResult().GeneratedTrees.Count(), Is.EqualTo(1));
        }

        [TestCase("scope.CreateInstance<Service>()")]
        [TestCase("scope.CreateInstance(ownership: Ownership.Container, type: typeof(Service))")]
        [TestCase("((Container)scope).CreateInstance(typeof(Service))")]
        [TestCase("scope.CreateScope()?.CreateInstance<Service>()")]
        [TestCase("IObjectResolverExtensions.CreateInstance<Service>(scope)")]
        [TestCase("scope.TryCreateInstance<Service>(out _)")]
        [TestCase("scope.TryCreateInstance(out Service instance)")]
        [TestCase("scope.TryCreateInstance(out Service? instance)")]
        [TestCase("scope.TryCreateInstance(typeof(Service), out _)")]
        [TestCase("scope.CreateInstanceOrDefault<Service>()")]
        public void CreateInstanceCallGeneratesInjector(string expression)
        {
            var compilation = Compile(@"
using VContainer;
public class Service { public Service(int value) {} }
public class Consumer { public object Create(IObjectResolver scope) => " + expression + "; }");
            var driver = CreateDriver().RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);
            Assert.That(output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error), Is.Empty);
            Assert.That(driver.GetRunResult().GeneratedTrees.Single().ToString(), Does.Contain("class ServiceGeneratedInjector"));
        }

        [Test]
        public void UnrelatedCreateInstanceCallDoesNotGenerateInjector()
        {
            var driver = CreateDriver().RunGenerators(Compile(@"
using VContainer;
public class Service {}
public class Consumer { public object Create() => System.Activator.CreateInstance<Service>(); }"));
            Assert.That(driver.GetRunResult().GeneratedTrees, Is.Empty);
        }

        [Test]
        public void InvalidConstructorReportsDiagnosticAtSource()
        {
            var driver = CreateDriver().RunGenerators(Compile(@"
using VContainer;
public class Service { [Inject] public Service() {} [Inject] public Service(int value) {} }
"));
            var diagnostic = driver.GetRunResult().Diagnostics.Single(d => d.Id == "VCON0003");
            Assert.That(diagnostic.Severity, Is.EqualTo(DiagnosticSeverity.Error));
            Assert.That(diagnostic.Location.GetLineSpan().Path, Is.EqualTo("Consumer.cs"));
            Assert.That(driver.GetRunResult().GeneratedTrees, Is.Empty);
        }

        internal sealed class Factory
        {
            internal Factory(IObjectResolver scope) => Scope = scope;
            public IObjectResolver Scope { get; }
        }

        [Test]
        public void NestedFactoryUsesGeneratedInjectorInCurrentScope()
        {
            using var root = new ContainerBuilder().Build();
            using var child = root.CreateScope();
            var factory = child.CreateInstance<Factory>();
            Assert.That(factory.Scope, Is.SameAs(child));
            Assert.That(Internal.InjectorCache.GetOrBuild(typeof(Factory)).GetType().Assembly,
                Is.SameAs(typeof(Factory).Assembly));
        }

        internal readonly struct ValueFactory
        {
            public readonly IObjectResolver Scope;
            public ValueFactory(IObjectResolver scope) => Scope = scope;
        }

        [Test]
        public void GenericFactoryCreationDoesNotBoxResults()
        {
            using var root = new ContainerBuilder().Build();
            using var child = root.CreateScope();
            for (var pass = 0; pass < 2; pass++)
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                for (var i = 0; i < 10000; i++)
                {
                    if (root.CreateInstance<ValueFactory>().Scope != root ||
                        !child.TryCreateInstance<ValueFactory>(out var value) || value.Scope != child ||
                        child.CreateInstanceOrDefault<ValueFactory>().Scope != child)
                        Assert.Fail("Wrong factory scope");
                }
                var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                if (pass != 0)
                    Assert.That(allocated, Is.Zero);
            }
        }

        [Test]
        public void RegisteredDelegateDoesNotGenerateConstructor()
        {
            var compilation = Compile(@"
using VContainer;
public delegate void OnDisposed();
public class Consumer { public void Configure(IContainerBuilder builder) { builder.RegisterInstance<OnDisposed>(() => {}); } }");
            var driver = CreateDriver().RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);
            Assert.That(output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error), Is.Empty);
            Assert.That(driver.GetRunResult().GeneratedTrees, Is.Empty);
        }

        [Test]
        public void AttributedReadonlyStructGeneratesWithoutCallSite()
        {
            var compilation = Compile("using VContainer; public readonly struct Factory { [Inject] public Factory(int value) {} }");
            var driver = CreateDriver().RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);
            Assert.That(output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error), Is.Empty);
            Assert.That(driver.GetRunResult().GeneratedTrees.Single().ToString(), Does.Contain("IInjector<Factory>"));
        }

        [Test]
        public void NestedNamesRemainDistinctAndCompile()
        {
            var compilation = Compile(@"
using VContainer;
public class A_B { public class C { [Inject] public C() {} } }
public class A { public class B_C { [Inject] public int Value; } public class B { internal class C {} } }
public class A_B_C { [Inject] public A_B_C() {} }
public class Consumer { public void Configure(IContainerBuilder builder) { builder.Register<A.B.C>(Lifetime.Singleton); } }");
            var driver = CreateDriver().RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
            Assert.That(diagnostics, Is.Empty);
            Assert.That(output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error), Is.Empty);
            Assert.That(driver.GetRunResult().GeneratedTrees.Count(), Is.EqualTo(4));
        }

        [TestCase("class Outer { private class Inner { [Inject] public Inner() {} } }", "VCON0005")]
        [TestCase("class Outer { private class Hidden { public class Inner { [Inject] public Inner() {} } } }", "VCON0005")]
        [TestCase("class Outer<T> { public class Inner { [Inject] public Inner() {} } }", "VCON0005")]
        [TestCase("class Outer { public class Inner { [Inject] private Inner() {} } }", "VCON0006")]
        [TestCase("[InjectIgnore] public class Service { [Inject] public Service() {} }", null)]
        [TestCase("public struct Factory { [Inject] public Factory(int value) {} }", null)]
        [TestCase("public readonly ref struct Factory { [Inject] public Factory(int value) {} }", null)]
        [TestCase("public readonly struct Factory { [Inject] public Factory(ref int value) {} }", null)]
        [TestCase("public readonly struct Factory<T> { [Inject] public Factory(T value) {} }", null)]
        [TestCase("public readonly struct Factory { [Inject] public Factory(int value) {} [Inject] public void Start() {} }", null)]
        [TestCase("[InjectIgnore] public readonly struct Factory { [Inject] public Factory(int value) {} }", null)]
        [TestCase("public class Service { [Inject] private int value; }", "VCON0007")]
        public void UnsupportedTypeRetainsReflectionFallback(string declaration, string diagnosticId)
        {
            var driver = CreateDriver().RunGeneratorsAndUpdateCompilation(Compile("using VContainer; " + declaration), out var output, out var diagnostics);
            Assert.That(driver.GetRunResult().GeneratedTrees, Is.Empty);
            Assert.That(output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error), Is.Empty);
            if (diagnosticId != null)
            {
                Assert.That(diagnostics.Select(d => d.Id), Does.Contain(diagnosticId));
            }
        }

        [Test]
        public void ChangingClassToReadonlyStructRegeneratesTypedInjector()
        {
            const string source = "using VContainer; public class Service { [Inject] public Service(int value) {} }";
            var compilation = Compile(source);
            var driver = CreateDriver().RunGenerators(compilation);
            var updated = CSharpSyntaxTree.ParseText(source.Replace("class", "readonly struct"));
            compilation = compilation.ReplaceSyntaxTree(compilation.SyntaxTrees.Single(), updated);
            driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);
            Assert.That(output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error), Is.Empty);
            Assert.That(driver.GetRunResult().GeneratedTrees.Single().ToString(), Does.Contain("IInjector<Service>"));
        }

        [Test]
        public void UnrelatedEditKeepsGeneratedSourceAndDependencyEditUpdatesIt()
        {
            const string source = "using VContainer; public class Service { [Inject] public Service(int value) {} public int Read() => 1; }";
            var compilation = Compile(source);
            var driver = CreateDriver().RunGenerators(compilation);
            var original = driver.GetRunResult().GeneratedTrees.Single().ToString();

            compilation = compilation.ReplaceSyntaxTree(compilation.SyntaxTrees.Single(), CSharpSyntaxTree.ParseText(source.Replace("=> 1", "=> 2")));
            driver = driver.RunGenerators(compilation);
            Assert.That(driver.GetRunResult().GeneratedTrees.Single().ToString(), Is.EqualTo(original));
            var reasons = driver.GetRunResult().Results.Single().TrackedSteps["VContainerInjectorEmit"]
                .SelectMany(step => step.Outputs).Select(output => output.Reason).ToArray();
            Assert.That(reasons, Has.Some.EqualTo(IncrementalStepRunReason.Cached));

            compilation = compilation.ReplaceSyntaxTree(compilation.SyntaxTrees.Single(), CSharpSyntaxTree.ParseText(source.Replace("int value", "string value")));
            driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);
            Assert.That(driver.GetRunResult().GeneratedTrees.Single().ToString(), Is.Not.EqualTo(original));
            Assert.That(output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error), Is.Empty);
        }
    }
}
