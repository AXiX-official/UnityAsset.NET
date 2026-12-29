using AssetRipper.Primitives;
using AssetRipper.Tpk.TypeTrees;
using UnityAsset.NET.TypeTreeHelper;
using Xunit;

namespace UnityAsset.NET.Tests;

public sealed class TpkTypeTreeCatalogTests
{
    private static TpkTypeTreeCatalog CreateCatalog()
    {
        var blob = new TpkTypeTreeBlob();
        var name = blob.StringBuffer.AddString("Example");
        var info = new TpkClassInformation(1);
        blob.ClassInformation.Add(info);

        TpkUnityClass Release(short layout) => new()
        {
            Name = name,
            Flags = TpkUnityClassFlags.HasReleaseRootNode,
            ReleaseRootNode = blob.NodeBuffer.AddNode(new TpkUnityNode
            {
                TypeName = name, Name = blob.StringBuffer.AddString("Base"), Version = layout
            })
        };

        info.Classes.Add(new(UnityVersion.Parse("2020.1.0f1"), Release(1)));
        info.Classes.Add(new(UnityVersion.Parse("2021.1.0f1"), null));
        info.Classes.Add(new(UnityVersion.Parse("2022.1.0f1"), new TpkUnityClass { Name = name }));
        info.Classes.Add(new(UnityVersion.Parse("2023.1.0f1"), Release(2)));
        return new TpkTypeTreeCatalog(blob);
    }

    [Fact]
    public void Snapshot_StopsAtMissingOrEditorOnlyRecords()
    {
        var catalog = CreateCatalog();
        Assert.Empty(catalog.GetRootTypes("2019.4.0f1"));
        Assert.Equal(1, catalog.GetRootTypes("2020.1.0f1")[1].TypeTree.Version);
        Assert.Empty(catalog.GetRootTypes("2021.1.0f1"));
        Assert.Empty(catalog.GetRootTypes("2022.3.0f1"));
        Assert.Equal(2, catalog.GetRootTypes("2023.1.0f1")[1].TypeTree.Version);
        Assert.Equal(2, catalog.GetRootTypes("6000.0.0f1")[1].TypeTree.Version);
    }

    [Fact]
    public void History_KeepsActiveLayoutWithOriginalStartAndLaterReleases()
    {
        var catalog = CreateCatalog();
        var history = catalog.GetRootTypeHistory("2020.3.0f1")["Example"];
        Assert.Equal(2, history.Count);
        Assert.Equal(UnityVersion.Parse("2020.1.0f1"), history[0].Version);
        Assert.Same(catalog.GetRootTypes("2020.3.0f1")[1].TypeTree, history[0].Node);
        Assert.Equal(UnityVersion.Parse("2023.1.0f1"), history[1].Version);
        Assert.Equal(history[1], Assert.Single(catalog.GetRootTypeHistory("2021.2.0f1")["Example"]));
        Assert.Equal(history, catalog.GetRootTypeHistory("2019.4.0f1")["Example"]);
    }

    [Fact]
    public void Lookup_UsesVersionedClassNameEvenForUnknownIdsSharingARoot()
    {
        var blob = new TpkTypeTreeBlob();
        var root = blob.NodeBuffer.AddNode(new TpkUnityNode
        {
            TypeName = blob.StringBuffer.AddString("Component"),
            Name = blob.StringBuffer.AddString("Base")
        });
        TpkUnityClass Entry(string name) => new()
        {
            Name = blob.StringBuffer.AddString(name),
            Flags = TpkUnityClassFlags.HasReleaseRootNode,
            ReleaseRootNode = root
        };
        var material = new TpkClassInformation(134);
        material.Classes.Add(new(UnityVersion.Parse("2017.1.0f1"), Entry("PhysicMaterial")));
        material.Classes.Add(new(UnityVersion.Parse("2023.3.0a10"), Entry("PhysicsMaterial")));
        var other = new TpkClassInformation(327);
        other.Classes.Add(new(UnityVersion.Parse("2017.1.0f1"), Entry("VideoClip")));
        blob.ClassInformation.AddRange([material, other]);

        var catalog = new TpkTypeTreeCatalog(blob);
        Assert.True(catalog.TryGetRootType("2022.3.0f1", 134, out var old));
        Assert.True(catalog.TryGetRootType("2023.3.0a10", 134, out var current));
        Assert.Equal("PhysicMaterial", old.ClassName);
        Assert.Equal("PhysicsMaterial", current.ClassName);
        Assert.True(catalog.TryGetRootType("2022.3.0f1", 327, out var video));
        Assert.Equal("VideoClip", video.ClassName);
        Assert.Equal("Component", video.TypeTree.TypeName);
        Assert.Same(old.TypeTree, video.TypeTree);
        Assert.False(catalog.TryGetRootType("2022.3.0f1", 999, out _));
    }

    [Fact]
    public void InvalidVersion_DoesNotSelectAnArbitraryLayout()
    {
        var catalog = CreateCatalog();
        Assert.Throws<FormatException>(() => catalog.GetRootTypes("invalid"));
        Assert.Throws<FormatException>(() => catalog.GetRootTypeHistory("invalid"));
    }
}
