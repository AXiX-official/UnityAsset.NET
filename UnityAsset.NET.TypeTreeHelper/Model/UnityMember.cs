namespace UnityAsset.NET.TypeTreeHelper.Model;

public sealed record UnityMember(string Name, string UnityTypeName, string ResolvedType, bool RequiresAlign, TypeTreeRepr Node);
