using AssetRipper.Primitives;
using AssetRipper.Tpk;
using AssetRipper.Tpk.TypeTrees;
using UnityAsset.NET.Diagnostics;
using UnityAsset.NET.Enums;
using UnityAsset.NET.Files.SerializedFiles;
using UnityAsset.NET.IO;
using UnityAsset.NET.IO.Reader;
using UnityAsset.NET.Types;
using UnityAsset.NET.TypeTreeHelper;
using Xunit;

namespace UnityAsset.NET.Tests;

public sealed class SessionTypeCatalogTests
{
    private static SerializedType Declare(int id, TypeTreeNode[]? nodes = null, Hash128? hash = null) =>
        new(id, false, -1, null, hash ?? new Hash128(Guid.NewGuid().ToByteArray()), false,
            nodes ?? [], null, null, null, [], null);

    private static TypeTreeNode Root(string name) =>
        new(1, 0, 0, 0, 0, 0, 0, 0) { TypeName = name, Name = "Base" };

    private static SerializedFile FileWith(bool enabled, params SerializedType[] types)
    {
        var infos = types.Select((type, i) => new AssetFileInfo(i + 1, 0, 0, i, type)).ToArray();
        var header = new SerializedFileHeader(0, 0, SerializedFileFormatVersion.LargeFilesSupport, 0, Endianness.LittleEndian, []);
        var metadata = new SerializedFileMetadata("2021.3.0f1", default, enabled, types, infos, [], [], null, "", []);
        var file = new SerializedFile(header, metadata, [], new MemoryReaderProvider(new byte[1]), null);
        foreach (var info in infos)
            file.Assets.Add(new Asset(file, info));
        return file;
    }

    [Fact]
    public void Session_BindsStrippedClassByIdAndDetachesWithoutChangingFile()
    {
        var blob = new TpkTypeTreeBlob();
        var info = new TpkClassInformation(94);
        blob.ClassInformation.Add(info);
        info.Classes.Add(new(UnityVersion.Parse("2021.1.0a2"), new TpkUnityClass
        {
            Name = blob.StringBuffer.AddString("ShaderNameRegistry"),
            Flags = TpkUnityClassFlags.HasReleaseRootNode,
            ReleaseRootNode = blob.NodeBuffer.AddNode(new TpkUnityNode
            {
                TypeName = blob.StringBuffer.AddString("Component"),
                Name = blob.StringBuffer.AddString("Base")
            })
        }));

        var path = Path.GetTempFileName();
        try
        {
            TpkFile.FromBlob(blob, TpkCompressionType.None).WriteToFile(path);
            using var session = new AssetManager(options: new UnitySessionOptions { TpkFilePath = path });
            var type = Declare(94);
            var file = FileWith(false, type);
            var asset = file.Assets.Single();
            var fallback = type.ToTypeName();
            session.Adopt(file, "test.assets");

            var source = session.LoadedTypes[type.TypeHash];
            Assert.Same(source, asset.ResolvedType);
            Assert.Equal(94, source.ClassId);
            Assert.Equal(UnityTypeSourceKind.Tpk, source.SourceKind);
            Assert.Equal("Component", source.TypeTree.TypeName);
            Assert.Equal("ShaderNameRegistry", asset.TypeName);
            Assert.Equal(asset.TypeName, asset.Value.ClassName);
            Assert.Equal(fallback, type.ToTypeName());

            session.Clear();
            Assert.Null(asset.ResolvedType);
            Assert.Throws<InvalidOperationException>(() => asset.Value);
            Assert.Equal(fallback, asset.TypeName);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void FileTrees_WinRegardlessOfFileOrderAndKeepTheirOrigin()
    {
        var embedded = Declare(94, [Root("FromFile")]);
        var stripped = Declare(94, hash: embedded.TypeHash);
        var extracted = Declare(109);
        extracted.Nodes = [Root("FromExternalBlob")];
        var catalog = SessionTypeCatalog.Collect([FileWith(false, stripped), FileWith(true, embedded, extracted)],
            () => throw new InvalidOperationException("Unexpected TPK lookup"), ErrorPolicy.Throw, new());

        Assert.Same(catalog.ByDeclaration[embedded], catalog.ByDeclaration[stripped]);
        Assert.Empty(stripped.Nodes);
        Assert.Equal("FromFile", catalog.ByHash[embedded.TypeHash].ClassName);
        Assert.Equal(UnityTypeSourceKind.Embedded, catalog.ByHash[embedded.TypeHash].SourceKind);
        Assert.Equal(UnityTypeSourceKind.Extracted, catalog.ByHash[extracted.TypeHash].SourceKind);
        Assert.Equal("FromExternalBlob", catalog.ByHash[extracted.TypeHash].ClassName);
    }

    [Fact]
    public void EmptyDeclarationCannotBorrowATreeFromAnotherSession()
    {
        var embedded = Declare(94, [Root("FromOtherFile")]);
        var missing = Declare(94, hash: embedded.TypeHash);
        Assert.Empty(missing.Nodes);

        var catalog = SessionTypeCatalog.Collect([FileWith(true, missing)],
            () => new TpkTypeTreeCatalog(new TpkTypeTreeBlob()), ErrorPolicy.SkipAndReport, new());
        Assert.Contains(missing, catalog.Missing.Keys);
        Assert.Empty(catalog.ByHash);
    }

    [Fact]
    public void MissingType_RecordsEveryHashButReportsOncePerClassAndVersion()
    {
        var file = FileWith(false, Declare(327), Declare(327));
        var diagnostics = new LoadDiagnosticBag();
        var empty = new TpkTypeTreeCatalog(new TpkTypeTreeBlob());
        var catalog = SessionTypeCatalog.Collect([file], () => empty, ErrorPolicy.SkipAndReport, diagnostics);
        Assert.Empty(catalog.ByHash);
        Assert.Single(diagnostics.Diagnostics);
        Assert.All(file.Metadata.Types, type => Assert.Contains(type, catalog.Missing.Keys));
        Assert.Throws<NotSupportedException>(() =>
            SessionTypeCatalog.Collect([file], () => empty, ErrorPolicy.Throw, diagnostics));
    }

    [Fact]
    public void MissingVersion_DoesNotInvalidateAResolvedDeclarationWithTheSameHash()
    {
        var available = Declare(94, [Root("FromFile")]);
        var missing = Declare(94, hash: available.TypeHash);
        var old = FileWith(false, missing);
        old.Metadata.UnityVersion = "2019.4.0f1";
        var catalog = SessionTypeCatalog.Collect([old, FileWith(true, available)],
            () => new TpkTypeTreeCatalog(new TpkTypeTreeBlob()), ErrorPolicy.SkipAndReport, new());
        Assert.Contains(available, catalog.ByDeclaration.Keys);
        Assert.Equal(missing, Assert.Single(catalog.Missing).Key);
    }

    [Fact]
    public void IncompatibleClassIds_CannotShareACompiledType()
    {
        var first = Declare(94, [Root("Example")]);
        var other = Declare(109, [Root("Example")], first.TypeHash);
        Assert.Throws<InvalidDataException>(() => SessionTypeCatalog.Collect(
            [FileWith(true, first, other)], () => throw new InvalidOperationException(), ErrorPolicy.Throw, new()));
    }
}
