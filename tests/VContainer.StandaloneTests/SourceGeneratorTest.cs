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

        [TestCase("[InjectIgnore] public class Service { [Inject] public Service() {} }", null)]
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
