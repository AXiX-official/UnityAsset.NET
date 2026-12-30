namespace UnityAsset.NET.TypeTreeHelper;

public enum UnityTypeSourceKind
{
    Embedded,
    Extracted,
    Tpk,
}

/// <summary>A resolved Unity class. Its release tree may start with a base class name.</summary>
public sealed record UnityTypeSource(
    int ClassId,
    string ClassName,
    string UnityVersion,
    TypeTreeRepr TypeTree,
    UnityTypeSourceKind SourceKind);
