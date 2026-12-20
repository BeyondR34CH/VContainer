using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace VContainer.SourceGenerator;

class TypeMeta
{
    public INamedTypeSymbol Symbol { get; }
    public string TypeName { get; }
    public string FullTypeName { get; }
    public bool ExplicitInjectable { get; }

    public IReadOnlyList<IMethodSymbol> ExplicitConstructors { get; }
    public IReadOnlyList<IMethodSymbol> ExplicitInjectConstructors { get; }
    public IReadOnlyList<IFieldSymbol> InjectFields { get; }
    public IReadOnlyList<IPropertySymbol> InjectProperties { get; }
    public IReadOnlyList<IMethodSymbol> InjectMethods { get; }

    public bool IsGenerics => Symbol.Arity > 0;

    readonly ReferenceSymbols references;
    readonly TypeDeclarationSyntax? syntax;

    public TypeMeta(INamedTypeSymbol symbol, ReferenceSymbols references, TypeDeclarationSyntax? syntax = null)
    {
        Symbol = symbol;
        this.references = references;
        this.syntax = syntax;

        TypeName = symbol.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
        FullTypeName = symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

        ExplicitConstructors = GetConstructors();
        ExplicitInjectConstructors = GetExplicitInjectConstructors();
        InjectFields = GetInjectFields();
        InjectProperties = GetInjectProperties();
        InjectMethods = GetInjectMethods();

        ExplicitInjectable = ExplicitInjectConstructors.Count > 0 ||
                             InjectFields.Count > 0 ||
                             InjectProperties.Count > 0 ||
                             InjectMethods.Count > 0;
    }

    public Location GetLocation()
    {
        return syntax?.Identifier.GetLocation() ??
               Symbol.Locations.FirstOrDefault() ??
               Location.None;
    }

    public bool InheritsFrom(INamedTypeSymbol baseSymbol)
    {
        var baseName = baseSymbol.ToString();
        var symbol = Symbol;
        while (true)
        {
            if (symbol.ToString() == baseName)
            {
                return true;
            }
            if (symbol.BaseType != null)
            {
                symbol = symbol.BaseType;
                continue;
            }
            break;
        }
        return false;
    }

    IReadOnlyList<IMethodSymbol> GetExplicitInjectConstructors()
    {
        return ExplicitConstructors.Where(ctor =>
        {
            return ctor.GetAttributes().Any(attr =>
                SymbolEqualityComparer.Default.Equals(attr.AttributeClass, references.VContainerInjectAttribute));
        }).ToArray();
    }

    IReadOnlyList<IMethodSymbol> GetConstructors()
    {
        return Symbol.InstanceConstructors
            .Where(x => !x.IsImplicitlyDeclared) // remove empty ctor(struct always generate it), record's clone ctor
            .ToArray();
    }

    IReadOnlyList<IFieldSymbol> GetInjectFields()
    {
        return Symbol.GetAllMembers()
            .OfType<IFieldSymbol>()
            .Where(x => x.ContainsAttribute(references.VContainerInjectAttribute))
            .DistinctBy(x => x.Name)
            .ToArray();
    }

    IReadOnlyList<IPropertySymbol> GetInjectProperties()
    {
        return Symbol.GetAllMembers()
            .OfType<IPropertySymbol>()
            .Where(x => x.ContainsAttribute(references.VContainerInjectAttribute))
            .DistinctBy(x => x.Name)
            .ToArray();
    }

    IReadOnlyList<IMethodSymbol> GetInjectMethods()
    {
        return Symbol.GetAllMembers()
            .OfType<IMethodSymbol>()
            .Where(x => x.MethodKind == MethodKind.Ordinary &&
                        x.ContainsAttribute(references.VContainerInjectAttribute))
            .ToArray();
    }

    public bool CanGenerateValueInjector()
    {
        // Inject(object) would mutate a boxed copy. Only construct values with explicit constructors.
        if (ExplicitConstructors.Count == 0 || InjectFields.Count != 0 ||
            InjectProperties.Count != 0 || InjectMethods.Count != 0 ||
            (syntax != null && !ExplicitInjectable))
            return false;

        return IsAccessibleNonGenericType() && !ExplicitConstructors.Any(ctor =>
            ctor.Parameters.Any(p => p.RefKind is RefKind.Ref or RefKind.Out ||
                                     p.Type.IsRefLikeType || p.Type.TypeKind is TypeKind.Pointer or TypeKind.FunctionPointer));
    }

    public bool IsAccessibleNonGenericType()
    {
        for (var type = Symbol; type != null; type = type.ContainingType)
        {
            if (type.Arity != 0 || !type.CanBeCallFromInternal() || type.MetadataName != type.Name)
                return false;

            // Roslyn 3.x does not expose IsFileLocal.
            if (type.DeclaringSyntaxReferences.Any(reference =>
                    reference.GetSyntax() is TypeDeclarationSyntax declaration &&
                    declaration.Modifiers.Any(token => token.Text == "file")))
                return false;
        }
        return true;
    }

    public string GetInjectorName()
    {
        if (Symbol.ContainingType == null)
            return Symbol.Name + "GeneratedInjector";

        var names = new Stack<string>();
        for (var type = Symbol; type != null; type = type.ContainingType)
            names.Push(type.Name);
        return global::VContainer.Internal.InjectorName.ForNestedType(string.Join("+", names));
    }
}
