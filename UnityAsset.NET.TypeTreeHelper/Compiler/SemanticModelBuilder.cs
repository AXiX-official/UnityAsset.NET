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
        if (source.ClassName == "MonoBehaviour" || Helper.PreDefinedTypes.Contains(source.ClassName))
            return null;

        return BindClass(source.ClassName, source.TypeTree, isRootClass: true);
    }

    private static (string Name, InterfaceSchema? Schema, bool IsGeneric) ResolveInterface(
        string name, TypeTreeRepr current, bool isRootClass)
    {
        var fallback = isRootClass ? "IUnityAsset" : "IUnityObject";
        // ICollider describes Avatar's nested value. Its member types must never leak into the root asset.
        if (Helper.NoInterfaceTypes.Contains(name) ||
            (isRootClass && Helper.ClassInterfacesTakenByNestedTypes.Contains(name)))
            return (fallback, null, false);

        var isGeneric = name is "Keyframe" or "AnimationCurve";
        var key = isGeneric ? $"I{name}`1" : $"I{name}";
        if (!InterfaceSchemaTable.Entries.TryGetValue(key, out var schema))
            return (fallback, null, false);

        var interfaceName = isGeneric ? $"I{name}<{UnityTypeResolver.GetGenericTypeName(current)}>" : key;
        return (interfaceName, schema, isGeneric);
    }

    private ClassTypeInfo BindClass(string name, TypeTreeRepr current, bool isRootClass)
    {
        var (interfaceName, interfaceSchema, isGenericType) = ResolveInterface(name, current, isRootClass);
        var interfaceMembers = interfaceSchema?.Members.ToDictionary(member => member.Name, StringComparer.Ordinal);
        interfaceMembers?.Remove("ClassName");
        
        var fields = new List<UnityFieldInfo>(current.SubNodes.Length);
        foreach (var node in current.SubNodes)
        {
            var fieldName = Helper.SanitizeName(node.Name);
            var fieldTypeInfo = ResolveNode(node);
            var declaredMember = interfaceMembers?.GetValueOrDefault(fieldName);
            var declaredType = ResolveDeclaredType(declaredMember, isGenericType, fieldTypeInfo);

            fields.Add(new UnityFieldInfo
            {
                Name = fieldName,
                RequireAlign = node.RequiresAlign,
                NeedsNullGuard = declaredMember?.IsOptional == true &&
                    (declaredType is NullableTypeSyntax || CanBeNull(fieldTypeInfo)),
                DeclaredTypeSyntax = declaredType,
                TypeInfo = fieldTypeInfo
            });
        }

        var generatedClassName = Helper.SanitizeName($"{name}_{current.Hash}");

        var classTypeInfo = new ClassTypeInfo
        {
            Name = name,
            GeneratedClassName = generatedClassName,
            InterfaceName = interfaceName,
            // INamedObject is the contract of a top-level asset type, so a nested type never declares it.
            DeclaresNamedObject = isRootClass && current.IsNamed && interfaceSchema?.DerivesFromNamedObject != true,
            Fields = fields,
            TypeTreeRepr = current
        };

        // Identity is the class name plus the structural hash: two classes that share a tree are still two types.
        DiscoveredTypes.TryAdd((name, current.Hash), classTypeInfo);
        return classTypeInfo;
    }
    
    private static TypeSyntax ResolveDeclaredType(
        InterfaceMemberSchema? member, bool isGenericType, IUnityTypeInfo typeInfo)
    {
        if (member is null)
            return typeInfo.ToTypeSyntax();

        var declared = SyntaxFactory.ParseTypeName(member.DeclaredType);
        // T, T? and IKeyframe<T>[] already have closed layout types. For a value-type T
        // constrained by notnull, T? remains T. Fixed members such as int? weightedMode keep their contract.
        if (isGenericType && declared.DescendantNodesAndSelf()
                .OfType<IdentifierNameSyntax>().Any(id => id.Identifier.ValueText == "T"))
            return typeInfo.ToTypeSyntax();

        return declared;
    }

    private static bool CanBeNull(IUnityTypeInfo typeInfo)
        => typeInfo switch
        {
            PrimitiveTypeInfo primitive => primitive.TypeTreeRepr.Type == NodeType.String,
            ClassTypeInfo => true,
            GenericPPtrTypeInfo => true,
            VectorTypeInfo or MapTypeInfo => true, // declared as arrays
            _ => false,
        };

    private IUnityTypeInfo ResolveNode(TypeTreeRepr node)
    {
        if (_cache.TryGetValue(node, out var cachedInfo)) return cachedInfo;

        IUnityTypeInfo typeInfo;
        if (node.IsPrimitive)
        {
            var csharpType = Helper.GetCSharpPrimitiveType(node.Type);
            typeInfo = new PrimitiveTypeInfo
            {
                TypeTreeRepr = node,
                OriginalTypeName = node.TypeName,
                PrimitiveSyntax = SyntaxFactory.ParseTypeName(csharpType)
            };
        }
        else if (node.IsGenericPPtr)
        {
            var genericTypeName = node.TypeName[5..^1];
            typeInfo = new GenericPPtrTypeInfo
            {
                TypeTreeRepr = node,
                GenericTypeSyntax = SyntaxFactory.ParseTypeName(Helper.GetGenericPPtrInterfaceName(genericTypeName))
            };
        }
        else if (Helper.PreDefinedTypes.Contains(node.TypeName))
        {
            typeInfo = new PredefinedTypeInfo
            {
                TypeTreeRepr = node,
                PredefinedTypeSyntax = SyntaxFactory.ParseTypeName(Helper.SanitizeName(node.TypeName))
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
            // Keeping maps distinct lets the emitter bind key/value readers and apply pair padding.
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
            typeInfo = new VectorTypeInfo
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
}