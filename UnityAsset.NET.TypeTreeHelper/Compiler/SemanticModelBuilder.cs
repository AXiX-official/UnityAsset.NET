using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using UnityAsset.NET.TypeTreeHelper.Compiler.IR;
using UnityAsset.NET.TypeTreeHelper.Model;
using UnityAsset.NET.TypeTreeHelper.Schema;

namespace UnityAsset.NET.TypeTreeHelper.Compiler;

public class SemanticModelBuilder
{
    private readonly Dictionary<TypeTreeRepr, IUnityTypeInfo> _cache = new(ReferenceEqualityComparer.Instance);
    public Dictionary<(string Name, int Hash), ClassTypeInfo> DiscoveredTypes { get; } = new();
    
    public ClassTypeInfo? Build(UnityTypeSource source)
    {
        if (!UnityTypeResolver.ShouldGenerateRootClass(source.ClassName))
            return null;

        return BindClass(source.ClassName, source.TypeTree, isRootClass: true);
    }
    
    private ClassTypeInfo BindClass(string name, TypeTreeRepr current, bool isRootClass)
    {
        var (interfaceName, interfaceSchema, isGenericType) = InterfaceResolver.GetInterfaceName(name, current, isRootClass);
        var interfaceMembers = interfaceSchema?.Members.ToDictionary(member => member.Name, StringComparer.Ordinal);
        interfaceMembers?.Remove("ClassName");
        
        var fields = new List<UnityFieldInfo>(current.SubNodes.Length);
        foreach (var node in current.SubNodes)
            fields.Add(BindField(node, interfaceMembers, isGenericType));

        var generatedClassName = CSharpIdentifier.GetGeneratedClassName(name, current.Hash);

        var classTypeInfo = new ClassTypeInfo
        {
            Name = name,
            GeneratedClassName = generatedClassName,
            InterfaceName = interfaceName,
            // INamedObject is the contract of a top-level asset type, so a nested type never declares it.
            DeclaresNamedObject = isRootClass && current.IsNamed,// && interfaceSchema?.DerivesFromNamedObject != true,
            Fields = fields,
            TypeTreeRepr = current
        };

        // Identity is the class name plus the structural hash: two classes that share a tree are still two types.
        DiscoveredTypes.TryAdd((name, current.Hash), classTypeInfo);
        return classTypeInfo;
    }
    
    private UnityFieldInfo BindField(
        TypeTreeRepr node, IReadOnlyDictionary<string, InterfaceMemberSchema>? interfaceMembers, bool isGenericType)
    {
        var fieldName = CSharpIdentifier.SanitizeName(node.Name);
        var fieldTypeInfo = ResolveNode(node);
        var declaredMember = interfaceMembers?.GetValueOrDefault(fieldName);
        var wireType = fieldTypeInfo.ToTypeSyntax();
        var (declaredType, typeSource) = interfaceMembers is null
            ? (wireType, FieldTypeSource.NoInterface)
            : ResolveDeclaredType(declaredMember, isGenericType, wireType);

        return new UnityFieldInfo
        {
            Name = fieldName,
            RequireAlign = node.RequiresAlign,
            NeedsNullGuard = declaredMember?.IsOptional == true &&
                             declaredType is NullableTypeSyntax,
                //(declaredType is NullableTypeSyntax || CanBeNull(fieldTypeInfo)),
            DeclaredTypeSyntax = declaredType,
            TypeInfo = fieldTypeInfo,
            Contract = declaredMember,
            TypeSource = typeSource,
            Conversion = FieldConversion.Classify(wireType, declaredType)
        };
    }

    private IUnityTypeInfo ResolveNode(TypeTreeRepr node)
    {
        if (_cache.TryGetValue(node, out var cachedInfo)) return cachedInfo;

        IUnityTypeInfo typeInfo;
        if (node.IsPrimitive)
        {
            var csharpType = PrimitiveTypeMapping.GetCSharpPrimitiveType(node.Type);
            typeInfo = new PrimitiveTypeInfo
            {
                TypeTreeRepr = node,
                OriginalTypeName = node.TypeName,
                PrimitiveSyntax = SyntaxFactory.ParseTypeName(csharpType)
            };
        }
        else if (node.IsGenericPPtr)
        {
            typeInfo = new GenericPPtrTypeInfo
            {
                TypeTreeRepr = node,
                GenericTypeSyntax = SyntaxFactory.ParseTypeName(PPtrTargetResolver.Resolve(node))
            };
        }
        else if (PredefinedTypeCatalog.IsPredefined(node.TypeName))
        {
            typeInfo = new PredefinedTypeInfo
            {
                TypeTreeRepr = node,
                PredefinedTypeSyntax = SyntaxFactory.ParseTypeName(CSharpIdentifier.SanitizeName(node.TypeName))
            };
        }
        else if (node.IsPair)
        {
            var children = node.SubNodes;
            var item1Node = children[0];
            var item2Node = children[1];
            typeInfo = new PairTypeInfo
            {
                TypeTreeRepr = node,
                Item1Type = ResolveNode(item1Node),
                Item2Type = ResolveNode(item2Node),
                Item1RequireAlign = item1Node.RequiresAlign,
                Item2RequireAlign = item2Node.RequiresAlign
            };
        }
        else if (node.IsMap)
        {
            var pairNode = node.Element;
            if (!pairNode.IsPair)
                throw new InvalidDataException($"Expected a pair element for map {node.Name}.");
            typeInfo = new MapTypeInfo
            {
                TypeTreeRepr = node,
                PairType = (PairTypeInfo)ResolveNode(pairNode),
                PairRequireAlign = pairNode.RequiresAlign
            };
        }
        else if (node.IsSequence)
        {
            var elementNode = node.Element;
            typeInfo = new ArrayTypeInfo
            {
                TypeTreeRepr = node,
                ElementType = ResolveNode(elementNode),
                ElementRequireAlign = elementNode.RequiresAlign
            };
        }
        else // Complex Type
        {
            typeInfo = BindClass(node.ResolvedTypeName, node, isRootClass: false);
        }

        _cache[node] = typeInfo;
        return typeInfo;
    }
    
    private static (TypeSyntax Type, FieldTypeSource Source) ResolveDeclaredType(
        InterfaceMemberSchema? member, bool isGenericType, TypeSyntax wireType)
    {
        if (member is null)
            return (wireType, FieldTypeSource.MissingMember);

        var declared = SyntaxFactory.ParseTypeName(member.DeclaredType);
        // Generic contracts (IKeyframe<T>, IAnimationCurve<T>) are only templates: T has to be
        // closed with the layout's actual type argument. The wire type already carries that
        // closed form, so use it instead of leaving an unbound T in the generated class.
        if (isGenericType && declared.DescendantNodesAndSelf()
                .OfType<IdentifierNameSyntax>().Any(id => id.Identifier.ValueText == "T"))
            return (wireType, FieldTypeSource.GenericLayout);

        return (declared, FieldTypeSource.InterfaceMember);
    }
}