using System.Text;
using System.Text.RegularExpressions;
using AssetRipper.Primitives;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using UnityAsset.NET.TypeTreeHelper;
using UnityAsset.NET.TypeTreeHelper.Model;
using UnityAsset.NET.TypeTreeHelper.Schema;
using UnityAsset.NET.UnityTypeGen.Model;

namespace UnityAsset.NET.UnityTypeGen;

public class InterfaceGenerator
{
    public static string RootClassFolderName { get; set; } = "Classes";
    public static string SubClassFolderName { get; set; } = "Interfaces";

    /// <summary>
    /// Where to write the interface schema table for the runtime generator; null generates no table.
    /// </summary>
    public static string? SchemaTablePath { get; set; }
    
    private readonly Dictionary<string, HashSet<string>> _referencedInterfaces = new();
    private readonly HashSet<string> _generatedInterfaces = new();

    public void GenerateInterfaces(string outputDirectory, IReadOnlyDictionary<string, IReadOnlyList<(UnityVersion, TypeTreeRepr)>> rootTypeNodesMap)
    {
        ValidateNamedFields(rootTypeNodesMap);
        _referencedInterfaces.Clear();
        _generatedInterfaces.Clear();

        if (!Directory.Exists(outputDirectory))
            Directory.CreateDirectory(outputDirectory);
        var rootClassDir = Path.Combine(outputDirectory, RootClassFolderName);
        var subClassDir = Path.Combine(outputDirectory, SubClassFolderName);

        var includedRootTypes = rootTypeNodesMap
            .Where(pair => InterfaceGenerationPolicy.ShouldGenerateRootInterface(pair.Key))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        var excludedRootTypes = rootTypeNodesMap
            .Where(pair => !includedRootTypes.ContainsKey(pair.Key))
            .Select(pair => pair.Value);

        var subNodes = new Dictionary<string, Dictionary<TypeTreeRepr, UnityVersion>>(StringComparer.Ordinal);
        DiscoverNestedTypes(includedRootTypes.Values, subNodes, includeNewTypes: true);
        DiscoverNestedTypes(excludedRootTypes, subNodes, includeNewTypes: false);

        var schemas = new Dictionary<string, UnityTypeSchema>(StringComparer.Ordinal);
        foreach (var (className, rootNodes) in includedRootTypes)
            schemas[InterfaceResolver.GetName(className)] = UnitySchemaBuilder.Build(className, rootNodes);
        foreach (var (className, layouts) in subNodes)
            schemas[InterfaceResolver.GetName(className)] = UnitySchemaBuilder.Build(className,
                layouts.Select(pair => (pair.Value, pair.Key)).ToList());

        var schemaEntries = new Dictionary<string, (string BaseInterface, UnityTypeSchema Schema)>(StringComparer.Ordinal);

        // Everything is generated and checked before anything on disk is touched, so a run that reports a problem
        // leaves the working tree exactly as it found it.
        var pending = new List<(string InterfaceName, string Source, bool IsRoot)>();

        foreach (var (className, _) in includedRootTypes)
        {
            var interfaceName = InterfaceResolver.GetName(className);
            var schema = schemas[interfaceName];
            var compilationUnit = GenerateClassInterface(schema, true, InheritedMembers(interfaceName, schemas), out var baseInterface);
            schemaEntries[interfaceName] = (baseInterface, schema);

            pending.Add((interfaceName, compilationUnit.NormalizeWhitespace(elasticTrivia: true).ToFullString(), true));
            _generatedInterfaces.Add(interfaceName);
        }

        foreach (var (className, _) in subNodes)
        {
            var interfaceName = InterfaceResolver.GetName(className);
            var schema = schemas[interfaceName];
            var subCompilationUnit = GenerateClassInterface(schema, false, InheritedMembers(interfaceName, schemas), out var baseInterface);
            schemaEntries[interfaceName] = (baseInterface, schema);

            pending.Add((interfaceName, subCompilationUnit.NormalizeWhitespace(elasticTrivia: true).ToFullString(), false));
            _generatedInterfaces.Add(interfaceName);
        }

        ValidateSchemas(schemas);
        ValidateReferencedInterfaces();
        _diagnostics.ThrowIfAny();

        // Only now are the old interfaces removed and the new ones written.
        if (Directory.Exists(outputDirectory))
        {
            foreach (var file in new DirectoryInfo(outputDirectory).GetFiles())
                file.Delete();
            foreach (var dir in new DirectoryInfo(outputDirectory).GetDirectories())
                dir.Delete(true);
        }

        Directory.CreateDirectory(rootClassDir);
        Directory.CreateDirectory(subClassDir);

        foreach (var (interfaceName, source, isRoot) in pending)
            File.WriteAllText(Path.Combine(isRoot ? rootClassDir : subClassDir, $"{interfaceName}.g.cs"), source);

        if (SchemaTablePath is { } schemaTablePath)
            WriteSchemaTable(schemaEntries, schemaTablePath);
    }

    /// <summary>
    /// Checks the properties the emitted interfaces promise, so a run that breaks one fails generation instead of a
    /// test run that reads a table: one entry per member name, the declared set is the union over versions, and a
    /// member is version-optional exactly when some version lacks it. The data these rules are about lives in the
    /// semantic model; a generated table describing it had no consumer and doubled the generated output.
    /// </summary>
    private static void ValidateSchemas(Dictionary<string, UnityTypeSchema> schemas)
    {
        foreach (var (interfaceName, schema) in schemas.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (schema.Versions.Count == 0)
            {
                _diagnostics.Report(
                    DiagnosticCodes.EmptySchema,
                    $"{interfaceName} has no version to project from.",
                    new DiagnosticLocation(interfaceName));
                continue;
            }

            var isNamedAsset = schema.IsNamedAsset;
            var declared = schema.Members();
            var declaredNames = new HashSet<string>(StringComparer.Ordinal);
            var spellings = new Dictionary<string, string>(StringComparer.Ordinal);

            foreach (var member in declared)
            {
                declaredNames.Add(member.Name);

                var name = CSharpIdentifier.SanitizeName(member.Name);
                if (spellings.TryGetValue(name, out var other))
                    _diagnostics.Report(
                        DiagnosticCodes.MemberNameCollision,
                        $"{interfaceName}: '{other}' and '{member.Name}' both become '{name}'.",
                        new DiagnosticLocation(interfaceName, MemberPath: member.Name));
                else
                    spellings[name] = member.Name;
            }

            var union = new HashSet<string>(StringComparer.Ordinal);
            foreach (var version in schema.Versions)
            {
                var inVersion = new HashSet<string>(StringComparer.Ordinal);
                foreach (var member in version.Members)
                {
                    if (isNamedAsset && member.Name == "m_Name")
                        continue;

                    if (!inVersion.Add(member.Name))
                        _diagnostics.Report(
                            DiagnosticCodes.MemberRepeatedInVersion,
                            $"{interfaceName}: {version.UnityVersion} carries '{member.Name}' more than once.",
                            new DiagnosticLocation(interfaceName, version.UnityVersion, member.Name));

                    union.Add(member.Name);
                }
            }

            if (!union.SetEquals(declaredNames))
            {
                var missing = union.Except(declaredNames).OrderBy(name => name, StringComparer.Ordinal).ToList();
                var unexpected = declaredNames.Except(union).OrderBy(name => name, StringComparer.Ordinal).ToList();

                _diagnostics.Report(
                    DiagnosticCodes.MemberUnionMismatch,
                    $"{interfaceName}: declared members are not the union over its versions"
                    + (missing.Count > 0 ? $"; missing {string.Join(", ", missing)}" : string.Empty)
                    + (unexpected.Count > 0 ? $"; unexpected {string.Join(", ", unexpected)}" : string.Empty) + ".",
                    new DiagnosticLocation(interfaceName));
            }

            foreach (var member in declared)
            {
                var presentIn = schema.Versions.Count(version =>
                    version.Members.Any(candidate => candidate.Name == member.Name));
                var expectedOptional = presentIn != schema.Versions.Count;

                if (member.IsVersionOptional == expectedOptional)
                    continue;

                _diagnostics.Report(
                    DiagnosticCodes.OptionalityMismatch,
                    $"{interfaceName}.{member.Name}: declared "
                    + $"{(member.IsVersionOptional ? "optional" : "required")} but present in "
                    + $"{presentIn} of {schema.Versions.Count} versions.",
                    new DiagnosticLocation(interfaceName, MemberPath: member.Name));
            }
        }
    }

    /// <summary>
    /// Writes what the emitted interfaces say, for the runtime generator to read instead of reflecting over them. The
    /// declared types are copied verbatim, so a version-optional member keeps the "?" the interface declares it with.
    /// </summary>
    private static void WriteSchemaTable(
        Dictionary<string, (string BaseInterface, UnityTypeSchema Schema)> entries,
        string path)
    {
        var derivesFromNamedObject = new Dictionary<string, bool>(StringComparer.Ordinal);

        bool DerivesFromNamedObject(string interfaceName)
        {
            if (derivesFromNamedObject.TryGetValue(interfaceName, out var known))
                return known;

            var result = false;
            if (entries.TryGetValue(interfaceName, out var entry))
            {
                var baseInterface = entry.BaseInterface;
                result = baseInterface == "INamedObject"
                         || (entries.ContainsKey(baseInterface) && DerivesFromNamedObject(baseInterface))
                         || (HandWrittenInterfaceSchema.Entries.TryGetValue(baseInterface, out var handWritten)
                             && handWritten.DerivesFromNamedObject);
            }

            derivesFromNamedObject[interfaceName] = result;
            return result;
        }

        var builder = new StringBuilder();
        builder.AppendLine("// <auto-generated>");
        builder.AppendLine("// Warning: This file is auto-generated. Do not edit manually.");
        builder.AppendLine("// </auto-generated>");
        builder.AppendLine();
        builder.AppendLine("using System;");
        builder.AppendLine("using System.Collections.Generic;");
        builder.AppendLine();
        builder.AppendLine("namespace UnityAsset.NET.TypeTreeHelper.Schema;");
        builder.AppendLine();
        builder.AppendLine("/// <summary>");
        builder.AppendLine("/// What the interfaces generation emitted say, keyed by interface name. The generator writes this file; run the");
        builder.AppendLine("/// UnityTypeGen project to regenerate it.");
        builder.AppendLine("/// </summary>");
        builder.AppendLine("internal static class GeneratedInterfaceSchemaTable");
        builder.AppendLine("{");
        builder.AppendLine("    public static readonly IReadOnlyDictionary<string, InterfaceSchema> Entries =");
        builder.AppendLine("        new Dictionary<string, InterfaceSchema>(StringComparer.Ordinal)");
        builder.AppendLine("    {");

        foreach (var (interfaceName, entry) in entries.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            builder.AppendLine($"        [\"{interfaceName}\"] = new InterfaceSchema(\"{interfaceName}\", "
                + $"{(DerivesFromNamedObject(interfaceName) ? "true" : "false")}, new InterfaceMemberSchema[]");
            builder.AppendLine("        {");

            // The runtime looks a member up by the name the interface spells it with, so the table records that name,
            // and it keeps the declared type verbatim: a version-optional member keeps its "?".
            foreach (var member in entry.Schema.Members()
                         .OrderBy(member => CSharpIdentifier.SanitizeName(member.Name), StringComparer.Ordinal))
            {
                var name = CSharpIdentifier.SanitizeName(member.Name);
                var declaredType = member.IsVersionOptional ? $"{member.ResolvedType}?" : member.ResolvedType;
                builder.AppendLine($"            new(\"{name}\", \"{declaredType}\", "
                    + $"{(member.IsVersionOptional ? "true" : "false")}),");
            }

            builder.AppendLine("        }),");
        }

        builder.AppendLine("    };");
        builder.AppendLine("}");

        File.WriteAllText(path, builder.ToString());
    }

    private static readonly DiagnosticBag _diagnostics = new();

    private void RecordReferences(string interfaceName, string typeName)
    {
        foreach (Match match in Regex.Matches(typeName, @"\bI[A-Za-z_][A-Za-z0-9_]*\b"))
        {
            if (!_referencedInterfaces.TryGetValue(match.Value, out var owners))
                _referencedInterfaces[match.Value] = owners = new HashSet<string>();
            owners.Add(interfaceName);
        }
    }

    private void ValidateReferencedInterfaces()
    {
        foreach (var (referenced, owners) in _referencedInterfaces)
        {
            if (_generatedInterfaces.Contains(referenced) || InterfaceGenerationPolicy.IsHandWritten(referenced))
                continue;

            _diagnostics.Report(
                DiagnosticCodes.InterfaceNotGenerated,
                $"{referenced} is referenced but generation did not emit it and it is not hand-written.",
                new DiagnosticLocation(
                    string.Join(", ", owners.OrderBy(owner => owner, StringComparer.Ordinal)),
                    MemberPath: referenced));
        }
    }
    
    private static void DiscoverNestedTypes(
        IEnumerable<IEnumerable<(UnityVersion, TypeTreeRepr)>> roots,
        Dictionary<string, Dictionary<TypeTreeRepr, UnityVersion>> types,
        bool includeNewTypes)
    {
        foreach (var history in roots)
        foreach (var (version, root) in history)
            Visit(root, version, includeNewTypes);

        void Visit(TypeTreeRepr parent, UnityVersion version, bool includeNew)
        {
            foreach (var node in parent.SubNodes)
            {
                if (node.IsPrimitive)
                    continue;

                if (InterfaceGenerationPolicy.GetNestedInterfaceType(node) is { } name)
                {
                    if (types.TryGetValue(name, out var layouts))
                    {
                        // The second pass starts collecting dependencies here, including later siblings.
                        includeNew = true;
                    }
                    else if (includeNew)
                    {
                        types[name] = layouts = new();
                    }

                    if (layouts != null && (!layouts.TryGetValue(node, out var first) || version < first))
                        layouts[node] = version;
                }

                Visit(node, version, includeNew);
            }
        }
    }

    private static void ValidateNamedFields(IReadOnlyDictionary<string, IReadOnlyList<(UnityVersion, TypeTreeRepr)>> rootTypeNodesMap)
    {
        foreach (var (className, nodes) in rootTypeNodesMap)
        foreach (var (version, node) in nodes)
            ValidateNamedFields(className, version, node);
    }

    private static void ValidateNamedFields(string className, UnityVersion version, TypeTreeRepr node)
    {
        foreach (var child in node.SubNodes)
        {
            if (child.Name == "m_Name" && child.Type != NodeType.String)
                _diagnostics.Report(
                    DiagnosticCodes.NamedMemberIsNotString,
                    $"{node.TypeName}.{child.Name} is {child.ResolvedTypeName}, not a string, so the class cannot carry a name.",
                    new DiagnosticLocation(className, version.ToString(), $"{node.TypeName}.{child.Name}"));

            ValidateNamedFields(className, version, child);
        }
    }

    /// <summary>The member names an interface inherits, so a declaration that hides one can say so.</summary>
    private static HashSet<string> InheritedMembers(string interfaceName, Dictionary<string, UnityTypeSchema> schemas)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);

        foreach (var baseInterface in InterfaceGenerationPolicy.GetAdditionalBases(interfaceName))
            Add(baseInterface, names);

        return names;

        void Add(string name, HashSet<string> into)
        {
            if (schemas.TryGetValue(name, out var baseSchema))
                foreach (var member in baseSchema.Members())
                    into.Add(CSharpIdentifier.SanitizeName(member.Name));
            else if (HandWrittenInterfaceSchema.Entries.TryGetValue(name, out var handWritten))
                foreach (var member in handWritten.Members)
                    into.Add(member.Name);

            foreach (var baseInterface in InterfaceGenerationPolicy.GetAdditionalBases(name))
                Add(baseInterface, into);
        }
    }

    private CompilationUnitSyntax GenerateClassInterface(UnityTypeSchema schema, bool isRootClass, HashSet<string> inheritedMembers, out string baseInterface)
    {
        var interfaceName = InterfaceResolver.GetName(schema.Name);

        var usingDirectives = SyntaxFactory.List([
            SyntaxFactory.UsingDirective(SyntaxFactory.ParseName("UnityAsset.NET.Types.PreDefined.Types"))
        ]);
        
        var namespaceDeclaration = SyntaxFactory.NamespaceDeclaration(
            SyntaxFactory.ParseName("UnityAsset.NET.Types.PreDefined.Interfaces")
            );
        
        baseInterface = isRootClass ? (schema.IsNamedAsset ? "INamedObject" : "IUnityAsset") : "IPreDefinedInterface";

        var baseInterfaces = new List<string> { baseInterface };
        baseInterfaces.AddRange(InterfaceGenerationPolicy.GetAdditionalBases(interfaceName));

        foreach (var name in baseInterfaces)
            RecordReferences(interfaceName, name);

        var interfaceDeclaration = SyntaxFactory.InterfaceDeclaration(interfaceName)
            .AddModifiers(
                SyntaxFactory.Token(SyntaxKind.PublicKeyword),
                SyntaxFactory.Token(SyntaxKind.PartialKeyword))
            .AddBaseListTypes(baseInterfaces
                .Select(name => (BaseTypeSyntax)SyntaxFactory.SimpleBaseType(SyntaxFactory.ParseTypeName(name)))
                .ToArray());
        
        var members = new List<MemberDeclarationSyntax>();

        // The members and their types come from the model: the rules that resolve a type tree to a C# type live there
        // and nowhere else.
        foreach (var member in schema.Members())
        {
            var memberName = CSharpIdentifier.SanitizeName(member.Name);
            var typeName = member.IsVersionOptional ? $"{member.ResolvedType}?" : member.ResolvedType;
            RecordReferences(interfaceName, member.ResolvedType);

            var modifiers = new List<SyntaxToken> { SyntaxFactory.Token(SyntaxKind.PublicKeyword) };
            if (inheritedMembers.Contains(memberName))
                modifiers.Add(SyntaxFactory.Token(SyntaxKind.NewKeyword));

            var propertyDeclaration = SyntaxFactory.PropertyDeclaration(
                    SyntaxFactory.ParseTypeName(typeName), memberName)
                .AddModifiers(modifiers.ToArray());
            
            if (member.IsVersionOptional)
            {
                var getterWithBody = SyntaxFactory.AccessorDeclaration(SyntaxKind.GetAccessorDeclaration)
                    .WithBody(SyntaxFactory.Block(
                        SyntaxFactory.ReturnStatement(
                            SyntaxFactory.LiteralExpression(SyntaxKind.NullLiteralExpression))));
                propertyDeclaration = propertyDeclaration.AddAccessorListAccessors(getterWithBody);

                // A member only some versions carry still needs a setter: the classes that do carry it declare their
                // own, and the ones that do not inherit this no-op instead of having to invent a place to store it.
                var setterWithBody = SyntaxFactory.AccessorDeclaration(SyntaxKind.SetAccessorDeclaration)
                    .WithBody(SyntaxFactory.Block());
                propertyDeclaration = propertyDeclaration.AddAccessorListAccessors(setterWithBody);
            }
            else
            {
                var abstractGetter = SyntaxFactory.AccessorDeclaration(SyntaxKind.GetAccessorDeclaration)
                    .WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken));
                var abstractSetter = SyntaxFactory.AccessorDeclaration(SyntaxKind.SetAccessorDeclaration)
                    .WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken));
                propertyDeclaration = propertyDeclaration.AddAccessorListAccessors(abstractGetter, abstractSetter);
            }
            
            members.Add(propertyDeclaration);
        }
        
        interfaceDeclaration = interfaceDeclaration.AddMembers(members.ToArray());
        
        var leadingTrivia = SyntaxFactory.TriviaList(
            SyntaxFactory.Comment("// <auto-generated>"),
            SyntaxFactory.CarriageReturnLineFeed,
            SyntaxFactory.Comment("// Warning: This file is auto-generated. Do not edit manually."),
            SyntaxFactory.CarriageReturnLineFeed,
            SyntaxFactory.Comment("// </auto-generated>"),
            SyntaxFactory.CarriageReturnLineFeed,
            SyntaxFactory.CarriageReturnLineFeed,
    
            SyntaxFactory.Trivia(SyntaxFactory.NullableDirectiveTrivia(SyntaxFactory.Token(SyntaxKind.EnableKeyword), true)),
            SyntaxFactory.CarriageReturnLineFeed,
            SyntaxFactory.CarriageReturnLineFeed
        );
        
        return SyntaxFactory.CompilationUnit()
            .WithUsings(usingDirectives)
            .AddMembers(namespaceDeclaration.AddMembers(interfaceDeclaration))
            .WithLeadingTrivia(leadingTrivia);
    }
}