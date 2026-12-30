using System.Text;
using Microsoft.CodeAnalysis.CSharp;

namespace UnityAsset.NET.TypeTreeHelper.Model;

public static class CSharpIdentifier
{
    public static string GetGeneratedClassName(string className, int layoutHash) =>
        SanitizeName($"{className}_{layoutHash}");

    public static string SanitizeName(string name)
    {
        if (string.IsNullOrEmpty(name))
            throw new ArgumentException("A generated identifier cannot be empty.", nameof(name));

        var sanitized = new StringBuilder(name.Length);
        if (char.IsDigit(name[0]))
            sanitized.Append('_');

        foreach (var c in name)
            sanitized.Append(char.IsLetterOrDigit(c) || c == '_' ? c : '_');

        var identifier = sanitized.ToString();
        return SyntaxFacts.IsReservedKeyword(SyntaxFacts.GetKeywordKind(identifier)) ? "@" + identifier : identifier;
    }
}
