using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using UnityAsset.NET.TypeTreeHelper.Model;

namespace UnityAsset.NET.TypeTreeHelper.Compiler;

public class UnityTypeCompiler
{
    public CompilationUnitSyntax Generate(IEnumerable<UnityTypeSchema> schemas)
    {
        var usingDirectives = SyntaxFactory.List([
            SyntaxFactory.UsingDirective(SyntaxFactory.ParseName("System")),
            SyntaxFactory.UsingDirective(SyntaxFactory.ParseName("System.Text")),
            SyntaxFactory.UsingDirective(SyntaxFactory.ParseName("System.Collections.Generic")),
            SyntaxFactory.UsingDirective(SyntaxFactory.ParseName("UnityAsset.NET.IO")),
            SyntaxFactory.UsingDirective(SyntaxFactory.ParseName("UnityAsset.NET.Types")),
            SyntaxFactory.UsingDirective(SyntaxFactory.ParseName("UnityAsset.NET.Types.PreDefined")),
            SyntaxFactory.UsingDirective(SyntaxFactory.ParseName("UnityAsset.NET.Types.PreDefined.Types")),
            SyntaxFactory.UsingDirective(SyntaxFactory.ParseName("UnityAsset.NET.Types.PreDefined.Interfaces"))
        ]);

        var namespaceDeclaration = SyntaxFactory.NamespaceDeclaration(SyntaxFactory.ParseName("UnityAsset.NET.RuntimeTypes"));

        var builder = new RoslynTypeBuilder { NamespaceDeclaration = namespaceDeclaration };
        var semanticModel = new SemanticModelBuilder();
    
        foreach (var schema in schemas)
        {
            if (schema.Name == "MonoBehaviour")
                continue;
            semanticModel.Build(schema, true);
        }

        builder.Build(semanticModel.DiscoveredTypes.Values);
        

        // Create the compilation unit (the whole file)
        var compilationUnit = SyntaxFactory.CompilationUnit()
            .WithUsings(usingDirectives)
            .AddMembers(builder.NamespaceDeclaration);

        // The interfaces declare optional members with "?", so the classes that implement them are read in the same
        // nullable context.
        var nullableContext = SyntaxFactory.TriviaList(
            SyntaxFactory.Trivia(SyntaxFactory.NullableDirectiveTrivia(SyntaxFactory.Token(SyntaxKind.EnableKeyword), true)),
            SyntaxFactory.CarriageReturnLineFeed,
            SyntaxFactory.CarriageReturnLineFeed);

        var firstToken = compilationUnit.GetFirstToken(includeZeroWidth: true);
        return compilationUnit.ReplaceToken(firstToken, firstToken.WithLeadingTrivia(nullableContext));
    }
}