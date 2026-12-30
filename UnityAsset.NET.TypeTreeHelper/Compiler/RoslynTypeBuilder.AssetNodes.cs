using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using UnityAsset.NET.TypeTreeHelper.Compiler.IR;
using UnityAsset.NET.TypeTreeHelper.Model;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace UnityAsset.NET.TypeTreeHelper.Compiler;

public partial class RoslynTypeBuilder
{
    private static MethodDeclarationSyntax BuildToAssetNodeMethod(ClassTypeInfo type)
    {
        var names = new LocalNames();
        names.Reserve("root");
        names.Reserve("name");
        var statements = new List<StatementSyntax>
        {
            Local("root", NewNode(IdentifierName("name"), type.TypeTreeRepr.TypeName)),
        };
        foreach (var field in type.Fields)
        {
            var children = ProjectValue(field.TypeInfo, WireValue(field), LocalPath.Root(field.Name), "root", names);
            // Optional reference members and nullable structs can be cleared after decoding.
            if (field.NeedsNullGuard)
            {
                var present = BinaryExpression(SyntaxKind.NotEqualsExpression, Member(ThisExpression(), field.Name),
                    LiteralExpression(SyntaxKind.NullLiteralExpression));
                statements.Add(IfStatement(present, Block(children)));
            }
            else
                statements.AddRange(children);
        }

        statements.Add(ReturnStatement(IdentifierName("root")));
        return MethodDeclaration(ParseTypeName("AssetNode?"), "ToAssetNode")
            .AddModifiers(Token(SyntaxKind.PublicKeyword))
            .AddParameterListParameters(Parameter(Identifier("name")).WithType(ParseTypeName("string"))
                .WithDefault(EqualsValueClause(Text("Base"))))
            .WithBody(Block(statements));
    }

    private static IEnumerable<StatementSyntax> ProjectValue(IUnityTypeInfo type, ExpressionSyntax value,
        LocalPath path, string parent, LocalNames names)
    {
        var node = type.TypeTreeRepr;
        switch (type)
        {
            case PrimitiveTypeInfo:
                // Keep the original Unity spelling on scalars, e.g. SInt32 rather than int.
                yield return AddChild(parent, NewNode(Text(node.Name), node.TypeName, value));
                break;
            case ArrayTypeInfo or MapTypeInfo:
                // Both containers display one child per element. A map's elements are ordered pair nodes.
                var map = type is MapTypeInfo;
                var element = type is ArrayTypeInfo a ? a.ElementType : ((MapTypeInfo)type).PairType;
                var container = names.Declare(map ? path.MapNode : path.VectorNode);
                var elementPath = map ? path.Pair : path.Item;
                var item = names.Declare(elementPath);
                yield return Local(container, NewNode(Text(node.Name), map ? "map" : "vector"));
                yield return ForEachStatement(IdentifierName("var"), item, value,
                    Block(ProjectValue(element, IdentifierName(item), elementPath, container, names)));
                yield return AddChild(parent, IdentifierName(container));
                break;
            case PairTypeInfo pair:
                var pairName = names.Declare(path.PairNode);
                yield return Local(pairName, NewNode(Text(node.Name), "pair"));
                foreach (var child in ProjectValue(pair.Item1Type, Member(value, "Item1"), path.Item1, pairName, names))
                    yield return child;
                foreach (var child in ProjectValue(pair.Item2Type, Member(value, "Item2"), path.Item2, pairName, names))
                    yield return child;
                yield return AddChild(parent, IdentifierName(pairName));
                break;
            default:
                // Pointers, predefined types and nested classes describe their own children.
                var childName = names.Declare(path.ChildNode);
                yield return Local(childName, Call(value, IdentifierName("ToAssetNode"), Text(node.Name)));
                yield return IfStatement(BinaryExpression(SyntaxKind.NotEqualsExpression, IdentifierName(childName),
                    LiteralExpression(SyntaxKind.NullLiteralExpression)), AddChild(parent, IdentifierName(childName)));
                break;
        }
    }

    private static LocalDeclarationStatementSyntax Local(string name, ExpressionSyntax value) =>
        LocalDeclarationStatement(VariableDeclaration(IdentifierName("var"))
            .AddVariables(VariableDeclarator(name).WithInitializer(EqualsValueClause(value))));

    private static ExpressionStatementSyntax AddChild(string parent, ExpressionSyntax child) =>
        ExpressionStatement(Call(Member(IdentifierName(parent), "Children"), IdentifierName("Add"), child));

    private static ObjectCreationExpressionSyntax NewNode(ExpressionSyntax name, string type, ExpressionSyntax? value = null)
    {
        var initializer = InitializerExpression(SyntaxKind.ObjectInitializerExpression).AddExpressions(
            AssignmentExpression(SyntaxKind.SimpleAssignmentExpression, IdentifierName("Name"), name),
            AssignmentExpression(SyntaxKind.SimpleAssignmentExpression, IdentifierName("TypeName"), Text(type)));
        if (value != null)
            initializer = initializer.AddExpressions(AssignmentExpression(SyntaxKind.SimpleAssignmentExpression, IdentifierName("Value"), value));
        return ObjectCreationExpression(IdentifierName("AssetNode")).WithInitializer(initializer);
    }
}