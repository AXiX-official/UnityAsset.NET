using UnityAsset.NET.TypeTreeHelper.Schema;

namespace UnityAsset.NET.TypeTreeHelper.Model;

public static class InterfaceResolver
{
    public static string GetName(string className) => $"I{className}";
    
    // dont have an Interface like ITypeName, every class will impl IUnityAsset or IUnityObject
    public static bool NoSpecificInterface(string typeName) =>
        typeName == "Object" ||
        (PredefinedTypeCatalog.TryGet(typeName, out var definition) && !definition.GenerateInterface);
    
    // ICollider describes the nested value in Avatar, so the root asset cannot claim its contract.
    public static bool IsInterfaceReservedForNestedType(string className) => className == "Collider";
    
    // Keyframe is Generic and AnimationCurve<T> contains Keyframe<T>
    internal static bool IsGeneric(string className) => className is "Keyframe" or "AnimationCurve";
    
    internal static string GetSchemaKey(string className) =>
        IsGeneric(className) ? $"{GetName(className)}`1" : GetName(className);
    
    private static string GetGenericTypeName(string className, TypeTreeRepr node)
    {
        return className switch
        {
            "Keyframe" => node.SubNodes[1].TypeName,
            "AnimationCurve" => GetGenericTypeName(node.SubNodes[0].Element.TypeName, node.SubNodes[0].Element),
            _ => string.Empty
        };
    }

    public static (string Name, InterfaceSchema? Schema, bool isGenericType) 
        GetInterfaceName(string className, TypeTreeRepr node, bool isRootClass)
    {
        var fallback = isRootClass ? "IUnityAsset" : "IUnityObject";
        
        if (NoSpecificInterface(className) ||
            (isRootClass && IsInterfaceReservedForNestedType(className)))
            return (fallback, null, false);
        
        var key = GetSchemaKey(className);
        if (!InterfaceSchemaTable.Entries.TryGetValue(key, out var schema))
            return (fallback, null, false);
        
        var name = GetName(className);

        var genericTypeName = GetGenericTypeName(className, node);
        var isGenericType = !String.IsNullOrEmpty(genericTypeName);
        
        return (isGenericType 
            ? $"{name}<{genericTypeName}>" 
            : name, 
            schema, 
            isGenericType);
    }
}