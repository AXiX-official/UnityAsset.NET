namespace UnityAsset.NET.SourceGenerator.NodeAdapter;

/// <summary>
/// Schema predicates emitted for the C# types of interface members. Scalar aliases are already
/// normalized by TypeTreeRepr, while class names and specific pointer targets retain their identity.
/// </summary>
internal static class UnityTypeNames
{
    private static readonly IReadOnlyDictionary<string, string> ScalarKinds =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["sbyte"] = "s.Kind == NodeKind.SInt8",
            ["byte"] = "s.Kind is NodeKind.UInt8 or NodeKind.Char",
            ["short"] = "s.Kind == NodeKind.Int16",
            ["ushort"] = "s.Kind == NodeKind.UInt16",
            ["int"] = "s.Kind == NodeKind.Int32",
            ["uint"] = "s.Kind == NodeKind.UInt32",
            ["long"] = "s.Kind == NodeKind.Int64",
            ["ulong"] = "s.Kind == NodeKind.UInt64",
            ["float"] = "s.Kind == NodeKind.Single",
            ["double"] = "s.Kind == NodeKind.Double",
            ["bool"] = "s.Kind == NodeKind.Boolean",
            ["string"] = "s.Kind == NodeKind.String",
            ["TypelessData"] = "s.Kind == NodeKind.TypelessData",
        };

    // Interface schemas may unify signed and unsigned members of the same width.
    public static readonly IReadOnlyDictionary<string, string> Signedness =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["byte"] = "sbyte", ["sbyte"] = "byte",
            ["short"] = "ushort", ["ushort"] = "short",
            ["int"] = "uint", ["uint"] = "int",
            ["long"] = "ulong", ["ulong"] = "long",
        };

    public static string Matches(string type, string unityName) =>
        ScalarKinds.TryGetValue(type, out var predicate) ? predicate : Exact(unityName.Split('<')[0]);

    public const string AnyPointer = "s.Kind == NodeKind.PPtr";

    /// <summary>
    /// The value types among <see cref="Concrete"/>: a vector of one of these is kept as one flat run of the scalars the
    /// structure is made of, so an adapter reinterprets the array instead of building a node per element.
    /// <para>
    /// Has to agree with <c>PreDefinedTypeTable</c> the same way as <see cref="Concrete"/>: a name here that is not a
    /// value type there makes the generated reinterpretation throw on the first read.
    /// </para>
    /// </summary>
    public static readonly HashSet<string> ConcreteStructs = new(StringComparer.Ordinal)
    {
        "ChannelInfo",
        "GUID",
        "Quaternionf",
        "Rectf",
        "Vector2f",
        "Vector3f",
        "Vector4f",
    };

    /// <summary>
    /// Types the node tree keeps as the value itself, because the catalog builds them from the reader directly. Their
    /// adapter case is a cast in one direction and the value in the other - no encoding step.
    /// <para>
    /// This list has to agree with <c>PreDefinedTypeTable</c> in the library: a name here that the table does not know
    /// makes the adapter cast a tree it never holds, which fails loudly on the first read.
    /// </para>
    /// </summary>
    public static readonly HashSet<string> Concrete = new(StringComparer.Ordinal)
    {
        "BoneWeights4",
        "ChannelInfo",
        "GUID",
        "Quaternionf",
        "Rectf",
        "SecondarySpriteTexture",
        "SpriteAtlasData",
        "StreamingInfo",
        "TypelessData",
        "Vector2f",
        "Vector3f",
        "Vector4f",
    };

    /// <summary>
    /// Whether a vector of this element type is kept as one typed array rather than as a node per element. It has to
    /// agree with <c>NodeData.IsRun</c>: those are the values the node tree reads and writes as a run.
    /// </summary>
    public static bool IsRunElement(string elementType) => elementType is
        "sbyte" or "byte" or "short" or "ushort" or "int" or "uint" or "long" or "ulong" or "float" or "double"
        or "string";

    /// <summary>Matches one exact schema name.</summary>
    public static string Exact(string unityName) => $"s.TypeName == \"{unityName}\"";

}
