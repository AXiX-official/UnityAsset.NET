using Microsoft.CodeAnalysis.CSharp.Syntax;
using UnityAsset.NET.TypeTreeHelper.Schema;

namespace UnityAsset.NET.TypeTreeHelper.Compiler.IR;

internal enum FieldTypeSource
{
    NoInterface,
    MissingMember,
    GenericLayout,
    InterfaceMember
}

public readonly struct UnityFieldInfo
{
    public string Name { get; init; }
    public bool RequireAlign { get; init; }
    public bool NeedsNullGuard { get; init; }
    public TypeSyntax DeclaredTypeSyntax { get; init; }
    public IUnityTypeInfo TypeInfo { get; init; }

    internal InterfaceMemberSchema? Contract { get; init; }
    internal FieldTypeSource TypeSource { get; init; }
    internal FieldConversion Conversion { get; init; }
}