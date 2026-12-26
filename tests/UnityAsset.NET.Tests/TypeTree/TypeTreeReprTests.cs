using UnityAsset.NET.TypeTreeHelper;
using Xunit;

namespace UnityAsset.NET.Tests;

public sealed class TypeTreeReprTests
{
    [Theory]
    [InlineData("m_Name", "string", true)]
    [InlineData("m_Name", "int", false)]
    [InlineData("m_name", "string", false)]
    public void IsNamed_RequiresExactNameAndStringType(string name, string type, bool expected)
    {
        var field = TypeTreeRepr.Create(name, type, [], false);
        var root = TypeTreeRepr.Create("Base", "Root", [field], false);

        Assert.Equal(expected, root.IsNamed);
    }

    [Fact]
    public void IsNamed_IgnoresNamesInsideNestedObjects()
    {
        var name = TypeTreeRepr.Create("m_Name", "string", [], false);
        var child = TypeTreeRepr.Create("child", "Child", [name], false);
        var root = TypeTreeRepr.Create("Base", "Root", [child], false);

        Assert.False(root.IsNamed);
    }
}
