using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace VContainer.SourceGenerator;

static class Analyzer
{
    public static bool IsTypeDeclarationCandidate(SyntaxNode node)
    {
        if (node is StructDeclarationSyntax value)
            return value.Modifiers.Any(SyntaxKind.ReadOnlyKeyword);

        return node is ClassDeclarationSyntax type &&
               !type.Modifiers.Any(SyntaxKind.AbstractKeyword) &&
               !type.Modifiers.Any(SyntaxKind.StaticKeyword);
    }

    public static bool IsInvocationCandidate(SyntaxNode syntax)
    {
        if (syntax is not InvocationExpressionSyntax invocation)
            return false;

        var name = invocation.Expression switch
        {
            MemberAccessExpressionSyntax member => member.Name,
            MemberBindingExpressionSyntax binding => binding.Name,
            SimpleNameSyntax simple => simple,
            _ => null,
        };
        if (IsCreateInstanceMethod(name?.Identifier.ValueText))
            return true;

        return invocation.Expression is MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax } access &&
               (access.Name.Identifier.Text.StartsWith("Register") ||
                access.Name is GenericNameSyntax && access.Name.Identifier.Text == "Add" &&
                invocation.ArgumentList.Arguments.Count == 0);
    }

    public static bool IsCreateInstanceMethod(string? name)
        => name is "CreateInstance" or "TryCreateInstance" or "CreateInstanceOrDefault";

    public static TypeMeta? AnalyzeTypeSymbol(
        ITypeSymbol symbol,
        ReferenceSymbols referenceSymbols,
        TypeDeclarationSyntax? syntax = null,
        CancellationToken cancellation = default)
    {
        if (symbol is not INamedTypeSymbol typeSymbol)
        {
            return null;
        }
        if (typeSymbol.TypeKind is not (TypeKind.Class or TypeKind.Struct))
        {
            return null;
        }
        if (typeSymbol.TypeKind == TypeKind.Struct &&
            (!typeSymbol.IsReadOnly || typeSymbol.IsRefLikeType || typeSymbol.IsGenericType ||
             typeSymbol.AllInterfaces.Any(i => i.SpecialType == SpecialType.System_IDisposable)))
        {
            return null;
        }
        if (typeSymbol.IsAbstract || typeSymbol.IsStatic || typeSymbol.SpecialType != SpecialType.None)
        {
            return null;
        }

        // InjectorCache looks in the target assembly.
        if ((typeSymbol.ContainingType != null || typeSymbol.IsValueType) &&
            !typeSymbol.Locations.Any(location => location.IsInSource))
            return null;

        var moduleName = typeSymbol.ContainingModule.Name;
        if (moduleName is "VContainer" or "VContainer.Standalone" ||
            moduleName.StartsWith("Unity.") ||
            moduleName.StartsWith("UnityEngine.") ||
            moduleName.StartsWith("System."))
        {
            return null;
        }

        foreach (var baseTypeSymbol in typeSymbol.GetAllBaseTypes())
        {
            if (SymbolEqualityComparer.Default.Equals(baseTypeSymbol, referenceSymbols.AttributeBase))
            {
                return null;
            }
        }

        foreach (var attributeData in typeSymbol.GetAttributes())
        {
            if (attributeData.AttributeClass != null)
            {
                // Ignore
                if (SymbolEqualityComparer.Default.Equals(
                        attributeData.AttributeClass,
                        referenceSymbols.VContainerInjectIgnoreAttribute))
                {
                    return null;
                }
            }

        }
        var meta = new TypeMeta(typeSymbol, referenceSymbols, syntax);
        if (typeSymbol.TypeKind == TypeKind.Struct && !meta.CanGenerateValueInjector())
            return null;
        return meta;
    }
}

readonly record struct TypeDeclarationCandidate(TypeDeclarationSyntax Syntax, SemanticModel SemanticModel)
{
    public TypeMeta? Analyze(ReferenceSymbols referenceSymbols, CancellationToken cancellation = default)
    {
        var symbol = SemanticModel.GetDeclaredSymbol(Syntax);
        if (symbol is ITypeSymbol typeSymbol)
            return Analyzer.AnalyzeTypeSymbol(typeSymbol, referenceSymbols, Syntax);
        return null;
    }
}

readonly record struct InjectorInvocationCandidate(InvocationExpressionSyntax Syntax, SemanticModel SemanticModel)
{
    public IEnumerable<TypeMeta> Analyze(ReferenceSymbols referenceSymbols, CancellationToken cancellation = default)
    {
        var symbol = SemanticModel.GetSymbolInfo(Syntax).Symbol;
        if (symbol is IMethodSymbol methodSymbol)
        {
            if (Analyzer.IsCreateInstanceMethod(methodSymbol.Name))
            {
                var target = GetCreateInstanceType(methodSymbol, cancellation)?.WithNullableAnnotation(NullableAnnotation.None);
                // Runtime injector lookup starts in the target's assembly.
                if (target is { TypeKind: TypeKind.Class or TypeKind.Struct } &&
                    SymbolEqualityComparer.Default.Equals(target.ContainingAssembly, SemanticModel.Compilation.Assembly) &&
                    Analyzer.AnalyzeTypeSymbol(target, referenceSymbols, cancellation: cancellation) is { } typeMeta)
                {
                    yield return typeMeta;
                }
                yield break;
            }

            var typeSymbol = methodSymbol.ReceiverType;
            if (SymbolEqualityComparer.Default.Equals(typeSymbol, referenceSymbols.ContainerBuilderInterface))
            {
                if (methodSymbol.Arity > 0)
                {
                    foreach (var typeArgument in methodSymbol.TypeArguments)
                    {
                        var typeMeta = Analyzer.AnalyzeTypeSymbol(typeArgument, referenceSymbols, cancellation: cancellation);
                        if (typeMeta != null)
                        {
                            yield return typeMeta;
                        }
                    }
                }
                else
                {
                    foreach (var p in methodSymbol.Parameters)
                    {
                        var typeMeta = Analyzer.AnalyzeTypeSymbol(p.Type, referenceSymbols, cancellation: cancellation);
                        if (typeMeta != null)
                        {
                            yield return typeMeta;
                        }
                    }
                }
            }
            else if (SymbolEqualityComparer.Default.Equals(typeSymbol, referenceSymbols.EntryPointsBuilderType))
            {
                if (methodSymbol.Arity > 0)
                {
                    foreach (var typeArgument in methodSymbol.TypeArguments)
                    {
                        var typeMeta = Analyzer.AnalyzeTypeSymbol(typeArgument, referenceSymbols, cancellation: cancellation);
                        if (typeMeta != null)
                        {
                            yield return typeMeta;
                        }
                    }
                }
            }
        }
    }

    ITypeSymbol? GetCreateInstanceType(IMethodSymbol method, CancellationToken cancellation)
    {
        var compilation = SemanticModel.Compilation;
        if (SymbolEqualityComparer.Default.Equals(method.ContainingType,
                compilation.GetTypeByMetadataName("VContainer.IObjectResolverExtensions")))
        {
            if (method.Arity == 1)
                return method.TypeArguments[0];
        }
        else
        {
            var resolver = compilation.GetTypeByMetadataName("VContainer.IObjectResolver");
            var members = resolver?.GetMembers("CreateInstance");
            if (members is not { Length: 1 })
                return null;
            var member = members.Value[0];
            if (!SymbolEqualityComparer.Default.Equals(method, member) &&
                !SymbolEqualityComparer.Default.Equals(method, method.ContainingType.FindImplementationForInterfaceMember(member)))
                return null;
        }

        if (SemanticModel.GetOperation(Syntax, cancellation) is IInvocationOperation invocation)
        {
            foreach (var argument in invocation.Arguments)
            {
                if (argument.Value is ITypeOfOperation typeOf)
                    return typeOf.TypeOperand;
            }
        }
        return null;
    }
}
