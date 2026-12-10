using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace VContainer.SourceGenerator;

class WorkItem
{
    public TypeDeclarationSyntax? TypeDeclarationSyntax { get; }
    public InvocationExpressionSyntax? InvocationSyntax { get; }

    public WorkItem(TypeDeclarationSyntax typeDeclarationSyntax)
    {
        TypeDeclarationSyntax = typeDeclarationSyntax;
    }

    public WorkItem(InvocationExpressionSyntax invocationSyntax)
    {
        InvocationSyntax = invocationSyntax;
    }
}
