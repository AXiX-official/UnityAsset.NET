using Microsoft.CodeAnalysis.CSharp;
using System.Reflection;
using System.Text;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace UnityAsset.NET.TypeTreeHelper.Compiler;

public static class Helper
{
    // Container pseudo-types
    public static readonly HashSet<string> ExcludedBasicTypes =
    [
        "vector",
        "staticvector",
        "set",
        "map",
        "Array",
        "pair",
        "fixed_bitset",
    ];
    
    // Classes generation handles specially instead of as an ordinary interface.
    public static readonly HashSet<string> ExcludedTypes =
    [
        // workaround for generic type issues
        "Keyframe", // Keyframe should use generic type
        "AnimationCurve", // contains Keyframe
        "GameObject",
        "MonoBehaviour",
    ];

    // Classes that get a root interface of their own; the application's needs, not the format's.
    public static readonly HashSet<string> IncludedTypes =
    [
        "Animation",
        "Animator",
        "AssetBundle",
        "Shader",
        "Sprite",
        "TextAsset",
        "Texture2D",
        "MeshFilter",
        "SkinnedMeshRenderer",
        "ResourceManager"
    ];


    // Avatar's human description carries a nested "Collider" structure whose nine members have nothing to do with the
    // Collider class, whose own tree is the single member m_GameObject. 
    public static readonly HashSet<string> ClassInterfacesTakenByNestedTypes =
    [
        "Collider",
    ];
    
    // Unity classes a hand-written C# type stands in for.
    public static readonly HashSet<string> PreDefinedTypes =
    [
        "Object",
        "PPtr",
        "StreamingInfo",
        "TypelessData",
        "GameObject",
        "GUID",
        "SpriteAtlas",
        "SpriteAtlasData",
        "Vector2f",
        "Vector3f",
        "Vector4f",
        "Quaternionf",
        "Rectf",
        "SecondarySpriteTexture",
        "BoneWeights4",
        "ChannelInfo",
    ];
    
    public static readonly HashSet<string> PreDefinedStructs =
    [
        "ChannelInfo",
        "GUID",
        "Quaternionf",
        "Rectf",
        "Vector2f",
        "Vector3f",
        "Vector4f",
    ];
    
    // A nested position uses the hand-written C# type for these instead of a generated interface.
    public static readonly HashSet<string> NoInterfaceTypes =
    [
        "Object",
        "SpriteAtlas",
        "StreamingInfo",
        "TypelessData",
        "GameObject",
        "GUID",
        "EditorSettings", // workaround
        "SpriteAtlasData",
        "Vector2f",
        "Vector3f",
        "Vector4f",
        "Quaternionf", // workaround
        "Rectf",
        "BoneWeights4",
        "ChannelInfo",
    ];

    // PPtr targets that get an interface of their own rather than collapsing to IUnityObject.
    public static readonly HashSet<string> IncludedPPTrGenricTypes =
    [
        "GameObject",
        "Transform",
        "RenderTexture",
        "Shader",
        "Material",
        "Mesh",
        "OcclusionCullingData",
        "Renderer",
        "OcclusionPortal",
        "ShaderVariantCollection",
        "MonoBehaviour",
        "Object",
        //"Texture",
        "PhysicMaterial",
        "PhysicsMaterial",
        "Rigidbody",
        "ArticulationBody",
        //"urv",
        "AudioMixerGroup",
        "AudioClip",
        "AudioResource",
        "Texture2D",
        "Font",
        "Cubemap",
        "Light",
        "Flare",
        "AnimationClip",
        "MonoScript",
        "Sprite",
        "VulkanDeviceFilterLists",
        "D3D12DeviceFilterLists",
        "Component",
        "TerrainData",
        "LightProbes",
        "LightingSettings",
        "SceneAsset",
        "CapsuleCollider",
        "SphereCollider",
        "ProceduralTexture",
        "SubstanceArchive",
        "ProceduralMaterial",
        "SpeedTreeWindAsset",
        "Prefab",
        "Avatar",
        "NavMeshData",
        "RuntimeAnimatorController",
        "AnimatorStateMachine",
        "AnimatorState",
        "AnimatorStateTransition",
        //"Motion",
        "AnimatorTransition",
        "PhysicsMaterial2D",
        "Rigidbody2D",
        "Camera",
        "BillboardAsset",
        "AudioMixerSnapshot",
        "AudioMixer",
        "AudioMixerEffectController",
        "VideoClip",
        "AudioSource",
        "ComputeShader",
        "VisualEffectAsset",
        "BrokenPrefabAsset",
        "AudioContainerElement",
        "BlobObject",
        "SortingGroup",
        "BlockShaderContainer",
        //"eyfram",
        "TerrainLayer",
        "AvatarMask",
        "MeshRenderer",
        "SkinnedMeshRenderer",
        "SpriteRenderer",
        "ParticleSystemForceField",
        "ParticleSystem",
        "Collider2D",
        "Preset",
        "Texture3D",
        "NamedObject"
    ];
    
    public static string GetGenericPPtrInterfaceName(string typeName)
    {
        if (typeName.StartsWith('$'))
            typeName = typeName.Substring(1);
        
        if (typeName == "Object")
            return "IUnityObject";
        
        if (NoInterfaceTypes.Contains(typeName))
            return typeName;
        
        if (IncludedPPTrGenricTypes.Contains(typeName))
            return $"I{typeName}";
        
        return "IUnityObject";
    }
    
    public static bool IsNamedAsset(TypeTreeRepr current) 
        => current.SubNodes.Any(sb => sb is { Kind: NodeKind.String, Name: "m_Name" });
    
    # region IdentifierSanitizer Logic
    
    public static string SanitizeName(string name)
    {
        if (string.IsNullOrEmpty(name))
            throw new Exception("Unexpected null or empty name for type generate.");
        
        var sanitized = new StringBuilder(name.Length);

        if (char.IsDigit(name[0]))
        {
            sanitized.Append('_');
        }

        foreach (char c in name)
        {
            if (char.IsLetterOrDigit(c) || c == '_')
            {
                sanitized.Append(c);
            }
            else
            {
                sanitized.Append('_');
            }
        }
        var fixedName = sanitized.ToString();
        
        return SyntaxFacts.IsReservedKeyword(SyntaxFacts.GetKeywordKind(fixedName)) ? "@" + fixedName : fixedName;
    }

    # endregion

    # region Type Helper Logic
    
    internal static string GetCSharpPrimitiveType(NodeKind kind) => Primitive(kind).Type;
    internal static string GetReaderMethodName(NodeKind kind) => "Read" + Primitive(kind).Method;
    internal static string GetWriterMethodName(NodeKind kind) => "Write" + Primitive(kind).Method;
    
    // C# storage and both IO methods must describe the same wire width. Unity char occupies one byte.
    private static (string Type, string Method) Primitive(NodeKind kind) => kind switch
    {
        NodeKind.SInt8 => ("sbyte", "SByte"),
        NodeKind.Char or NodeKind.UInt8 => ("byte", "Byte"),
        NodeKind.Int16 => ("short", "Int16"),
        NodeKind.UInt16 => ("ushort", "UInt16"),
        NodeKind.Int32 => ("int", "Int32"),
        NodeKind.UInt32 => ("uint", "UInt32"),
        NodeKind.Int64 => ("long", "Int64"),
        NodeKind.UInt64 => ("ulong", "UInt64"),
        NodeKind.Single => ("float", "Single"),
        NodeKind.Double => ("double", "Double"),
        NodeKind.Boolean => ("bool", "Boolean"),
        NodeKind.String => ("string", "SizedString"),
        _ => throw new NotSupportedException($"No primitive IO mapping for {kind}."),
    };

    public static bool IsPrimitive(TypeTreeRepr current) => current.Kind <= NodeKind.String;
    public static bool IsVector(TypeTreeRepr current) => current.Kind == NodeKind.Array;
    public static bool IsGenericPPtr(TypeTreeRepr current) => current.Kind == NodeKind.PPtr;
    public static bool IsPreDefinedType(TypeTreeRepr current) => PreDefinedTypes.Contains(current.TypeName);
    public static bool IsMap(TypeTreeRepr current) => current.Kind == NodeKind.Map;
    public static bool IsPair(TypeTreeRepr current) => current.Kind == NodeKind.Pair;
    
    # endregion
}