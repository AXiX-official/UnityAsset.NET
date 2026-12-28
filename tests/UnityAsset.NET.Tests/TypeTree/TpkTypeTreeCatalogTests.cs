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
        Assert.Empty(catalog.GetRootTypeNodes("2019.4.0f1"));
        Assert.Equal(1, catalog.GetRootTypeNodes("2020.1.0f1")["Example"].Version);
        Assert.Empty(catalog.GetRootTypeNodes("2021.1.0f1"));
        Assert.Empty(catalog.GetRootTypeNodes("2022.3.0f1"));
        Assert.Equal(2, catalog.GetRootTypeNodes("2023.1.0f1")["Example"].Version);
        Assert.Equal(2, catalog.GetRootTypeNodes("6000.0.0f1")["Example"].Version);
    }

    [Fact]
    public void History_KeepsActiveLayoutWithOriginalStartAndLaterReleases()
    {
        var catalog = CreateCatalog();
        var history = catalog.GetRootTypeHistory("2020.3.0f1")["Example"];
        Assert.Equal(2, history.Count);
        Assert.Equal(UnityVersion.Parse("2020.1.0f1"), history[0].Version);
        Assert.Same(catalog.GetRootTypeNodes("2020.3.0f1")["Example"], history[0].Node);
        Assert.Equal(UnityVersion.Parse("2023.1.0f1"), history[1].Version);
        Assert.Equal(history[1], Assert.Single(catalog.GetRootTypeHistory("2021.2.0f1")["Example"]));
        Assert.Equal(history, catalog.GetRootTypeHistory("2019.4.0f1")["Example"]);
    }

    [Fact]
    public void InvalidVersion_DoesNotSelectAnArbitraryLayout()
    {
        var catalog = CreateCatalog();
        Assert.Throws<FormatException>(() => catalog.GetRootTypeNodes("invalid"));
        Assert.Throws<FormatException>(() => catalog.GetRootTypeHistory("invalid"));
    }
}
