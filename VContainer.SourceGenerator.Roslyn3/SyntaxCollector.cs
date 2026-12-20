using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace VContainer.SourceGenerator;

class SyntaxCollector : ISyntaxReceiver
{
    public List<string> Log { get; } = new();
    public List<WorkItem> WorkItems { get; } = new();

    public void OnVisitSyntaxNode(SyntaxNode syntaxNode)
    {
        if (Analyzer.IsTypeDeclarationCandidate(syntaxNode))
        {
            WorkItems.Add(new WorkItem((TypeDeclarationSyntax)syntaxNode));
        }
        else if (syntaxNode.IsKind(SyntaxKind.InvocationExpression))
        {
            if (Analyzer.IsInvocationCandidate(syntaxNode))
            {
                WorkItems.Add(new WorkItem((InvocationExpressionSyntax)syntaxNode));
            }
        }
    }
}
