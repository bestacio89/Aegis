using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Aegis.Architecture.Analysis.Semantics;

/// <summary>
/// Produces language-neutral symbols and relationships from one C# compilation.
/// Compilation inputs are supplied by the request; this adapter never evaluates
/// project files, invokes MSBuild, or restores packages.
/// </summary>
public sealed class CSharpSemanticAnalysisAdapter : ISemanticAnalysisAdapter
{
    private static readonly IReadOnlyCollection<string> Capabilities =
        Array.AsReadOnly(new[] { "symbols", "relationships", "compiler-diagnostics", "documentation-evidence", "registrations" });

    private static readonly SymbolDisplayFormat TypeDefinitionDisplayFormat = new(
        globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Omitted,
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.None,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers);

    public string AdapterId => "roslyn-csharp";

    public string Language => "C#";

    public IReadOnlyCollection<string> SupportedCapabilities => Capabilities;

    public bool CanAnalyze(SemanticAnalysisRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.Language.Equals(Language, StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(request.ProjectPath)
            && request.SourceFiles.Count > 0
            && request.SourceRoots.Count > 0;
    }

    public ValueTask<SemanticAnalysisRun> AnalyzeAsync(
        SemanticAnalysisRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (!CanAnalyze(request))
            throw new ArgumentException("The request does not describe an analyzable C# source scope.", nameof(request));

        var startedAt = DateTimeOffset.UtcNow;
        var diagnostics = request.InputDiagnostics.ToList();
        var parseOptions = CreateParseOptions(request, diagnostics);
        var trees = new List<SyntaxTree>();
        var skippedFiles = 0;

        foreach (var sourceFile in request.SourceFiles
                     .Where(path => !string.IsNullOrWhiteSpace(path))
                     .Distinct(PathComparer)
                     .OrderBy(path => path, PathComparer))
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                if (!File.Exists(sourceFile))
                {
                    skippedFiles++;
                    diagnostics.Add(CreateDiagnostic(
                        "CSharpSourceFileMissing",
                        $"The requested C# source file '{sourceFile}' no longer exists.",
                        sourceFile,
                        affectsCoverage: true));
                    continue;
                }

                var text = File.ReadAllText(sourceFile);
                trees.Add(CSharpSyntaxTree.ParseText(
                    text,
                    parseOptions,
                    Path.GetFullPath(sourceFile),
                    cancellationToken: cancellationToken));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                skippedFiles++;
                diagnostics.Add(CreateDiagnostic(
                    "CSharpSourceFileUnreadable",
                    $"The requested C# source file '{sourceFile}' could not be read.",
                    sourceFile,
                    affectsCoverage: true,
                    exception.GetType().FullName));
            }
        }

        if (trees.Count == 0)
        {
            return new ValueTask<SemanticAnalysisRun>(CreateUnavailableRun(
                request,
                SemanticAnalysisStatus.Unsupported,
                "CSharpNoReadableSourceFiles",
                "No requested C# source file could be read."));
        }

        var references = ResolveMetadataReferences(request, diagnostics);
        if (references.Count == 0)
        {
            diagnostics.Add(CreateDiagnostic(
                "CSharpCompilationHasNoMetadataReferences",
                "No target-compatible metadata references were resolved. Source declarations are still analyzed, but compiler binding is incomplete.",
                request.ProjectPath,
                affectsCoverage: true));
        }

        var assemblyName = "Aegis.CSharp." + CreateStableId(Path.GetFullPath(request.ProjectPath));
        var compilation = CSharpCompilation.Create(
            assemblyName,
            trees,
            references,
            new CSharpCompilationOptions(
                GetOutputKind(request, diagnostics),
                deterministic: true,
                nullableContextOptions: GetNullableContextOptions(request, diagnostics)));
        var compilationContext = new CSharpCompilationContext(compilation, request.TargetName);

        var sourceTreeSet = trees.ToHashSet();
        var symbols = new Dictionary<string, SemanticSymbol>(StringComparer.Ordinal);
        var relationships = new Dictionary<string, SemanticRelationship>(StringComparer.Ordinal);
        var documentationEvidence = new List<SemanticDocumentationEvidence>();
        var registrations = new List<SemanticRegistrationEvidence>();
        var declaredSymbols = new Dictionary<SyntaxNode, ISymbol>();

        foreach (var tree in trees)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var root = tree.GetRoot(cancellationToken);
            var semanticModel = compilationContext.GetSemanticModel(tree);

            foreach (var node in root.DescendantNodesAndSelf())
            {
                if (!IsDeclarationNode(node))
                    continue;

                var symbol = semanticModel.GetDeclaredSymbol(node, cancellationToken);
                if (symbol is null || !TryMapSymbolKind(symbol, out _))
                    continue;

                declaredSymbols[node] = symbol;
                AddSymbol(symbol, request, sourceTreeSet, symbols);
                documentationEvidence.Add(CreateDocumentationEvidence(symbol, node));
            }
        }

        foreach (var tree in trees)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var root = tree.GetRoot(cancellationToken);
            var semanticModel = compilationContext.GetSemanticModel(tree);

            foreach (var declaration in root.DescendantNodesAndSelf().OfType<BaseTypeDeclarationSyntax>())
            {
                if (semanticModel.GetDeclaredSymbol(declaration, cancellationToken) is not INamedTypeSymbol source)
                    continue;

                if (source.BaseType is { SpecialType: not SpecialType.System_Object } baseType)
                    AddTypeRelationship(source, baseType, SemanticRelationshipKind.Inherits, declaration, request, sourceTreeSet, symbols, relationships);

                foreach (var interfaceType in source.Interfaces)
                {
                    AddTypeRelationship(source, interfaceType, SemanticRelationshipKind.Implements, declaration, request, sourceTreeSet, symbols, relationships);

                    foreach (var interfaceMember in interfaceType.GetMembers().OfType<IMethodSymbol>())
                    {
                        if (source.FindImplementationForInterfaceMember(interfaceMember) is not IMethodSymbol implementation
                            || SymbolEqualityComparer.Default.Equals(implementation, interfaceMember)
                            || implementation.MethodKind is MethodKind.PropertyGet
                                or MethodKind.PropertySet
                                or MethodKind.EventAdd
                                or MethodKind.EventRemove
                                or MethodKind.EventRaise)
                        {
                            continue;
                        }

                        AddMethodImplementationRelationship(
                            implementation,
                            interfaceMember,
                            declaration,
                            request,
                            sourceTreeSet,
                            symbols,
                            relationships);
                    }
                }
            }

            foreach (var invocation in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                var source = ResolveContainingMethod(invocation, semanticModel, cancellationToken);
                if (source is null)
                    continue;

                var symbolInfo = semanticModel.GetSymbolInfo(invocation, cancellationToken);
                var target = symbolInfo.Symbol as IMethodSymbol;
                AddCallRelationship(source, symbolInfo, invocation, semanticModel, request, sourceTreeSet, symbols, relationships);
                if (target is not null && TryCreateRegistrationEvidence(target, source, invocation, request, out var registration))
                    registrations.Add(registration);
            }

            foreach (var creation in root.DescendantNodes().OfType<ObjectCreationExpressionSyntax>())
            {
                var source = ResolveContainingMethod(creation, semanticModel, cancellationToken);
                if (source is null)
                    continue;

                var symbolInfo = semanticModel.GetSymbolInfo(creation, cancellationToken);
                AddCallRelationship(source, symbolInfo, creation, semanticModel, request, sourceTreeSet, symbols, relationships);
            }
            foreach (var creation in root.DescendantNodes().OfType<ImplicitObjectCreationExpressionSyntax>())
            {
                var source = ResolveContainingMethod(creation, semanticModel, cancellationToken);
                if (source is null)
                    continue;

                var symbolInfo = semanticModel.GetSymbolInfo(creation, cancellationToken);
                AddCallRelationship(source, symbolInfo, creation, semanticModel, request, sourceTreeSet, symbols, relationships);
            }
        }

        foreach (var diagnostic in compilation.GetDiagnostics(cancellationToken))
        {
            if (diagnostic.Severity == DiagnosticSeverity.Hidden)
                continue;

            LinePosition? line = diagnostic.Location.IsInSource
                ? diagnostic.Location.GetLineSpan().StartLinePosition
                : null;

            diagnostics.Add(new AnalysisDiagnostic
            {
                Code = "Roslyn." + diagnostic.Id,
                Component = nameof(CSharpSemanticAnalysisAdapter),
                Source = "SemanticAnalysis",
                Language = Language,
                EngineId = AdapterId,
                ProjectPath = request.ProjectPath,
                Severity = diagnostic.Severity.ToString(),
                Line = line?.Line + 1,
                Column = line?.Character + 1,
                Message = diagnostic.GetMessage(),
                Target = diagnostic.Location.SourceTree?.FilePath ?? request.ProjectPath,
                AffectsCoverage = diagnostic.Severity == DiagnosticSeverity.Error
            });
        }

        var incomplete = diagnostics.Any(diagnostic => diagnostic.AffectsCoverage)
            || (request.HasDeclaredDependencies && !request.ClasspathResolutionComplete);
        var run = new SemanticAnalysisRun
        {
            RunId = Guid.NewGuid().ToString("N"),
            Language = Language,
            EngineId = AdapterId,
            EngineVersion = typeof(CSharpCompilation).Assembly.GetName().Version?.ToString(),
            ProjectPath = Path.GetFullPath(request.ProjectPath),
            TargetName = request.TargetName,
            SourceSetNames = request.SourceSetNames.ToList(),
            Status = incomplete
                ? SemanticAnalysisStatus.PartiallyCompleted
                : SemanticAnalysisStatus.Completed,
            StartedAtUtc = startedAt,
            CompletedAtUtc = DateTimeOffset.UtcNow,
            AnalyzedFileCount = trees.Count,
            SkippedFileCount = skippedFiles,
            Capabilities = ["symbols", "relationships", "compiler-diagnostics", "documentation-evidence", "registrations"],
            Symbols = symbols.Values.OrderBy(symbol => symbol.Id, StringComparer.Ordinal).ToList(),
            DocumentationEvidence = documentationEvidence,
            Relationships = relationships.Values.OrderBy(relationship => relationship.Id, StringComparer.Ordinal).ToList(),
            Registrations = registrations.OrderBy(registration => registration.EvidenceId, StringComparer.Ordinal).ToList(),
            Diagnostics = diagnostics
        };

        if (request.HasDeclaredDependencies && !request.ClasspathResolutionComplete)
        {
            run.Diagnostics.Add(CreateDiagnostic(
                "CSharpCompilationReferencesIncomplete",
                "One or more declared project or package dependencies were not supplied as resolved compilation references. Resolved relationships are limited to the available compilation inputs.",
                request.ProjectPath,
                affectsCoverage: true));
        }

        return new ValueTask<SemanticAnalysisRun>(run);
    }

    private static CSharpParseOptions CreateParseOptions(
        SemanticAnalysisRequest request,
        ICollection<AnalysisDiagnostic> diagnostics)
    {
        var languageVersion = LanguageVersion.Default;
        if (request.ProviderOptions.TryGetValue("csharp.languageVersion", out var configuredLanguageVersion))
        {
            if (!LanguageVersionFacts.TryParse(configuredLanguageVersion, out languageVersion))
            {
                languageVersion = LanguageVersion.Default;
                diagnostics.Add(CreateDiagnostic(
                    "CSharpCompilerOptionInvalid",
                    $"The declared C# language version '{configuredLanguageVersion}' is not recognized. The Roslyn default is used as a conservative fallback.",
                    request.ProjectPath,
                    affectsCoverage: true));
            }
        }

        var preprocessorSymbols = new List<string>();
        if (request.ProviderOptions.TryGetValue("csharp.defineConstants", out var configuredConstants))
        {
            foreach (var symbol in configuredConstants.Split(
                         ';',
                         StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (SyntaxFacts.IsValidIdentifier(symbol))
                    preprocessorSymbols.Add(symbol);
                else
                    diagnostics.Add(CreateDiagnostic(
                        "CSharpCompilerOptionInvalid",
                        $"The declared preprocessor symbol '{symbol}' is not a valid C# identifier and was excluded.",
                        request.ProjectPath,
                        affectsCoverage: true));
            }
        }

        return CSharpParseOptions.Default
            .WithLanguageVersion(languageVersion)
            .WithPreprocessorSymbols(preprocessorSymbols);
    }

    private static NullableContextOptions GetNullableContextOptions(
        SemanticAnalysisRequest request,
        ICollection<AnalysisDiagnostic> diagnostics)
    {
        if (!request.ProviderOptions.TryGetValue("csharp.nullable", out var configuredNullable))
            return NullableContextOptions.Disable;

        return configuredNullable.Trim().ToLowerInvariant() switch
        {
            "enable" => NullableContextOptions.Enable,
            "disable" => NullableContextOptions.Disable,
            "warnings" => NullableContextOptions.Warnings,
            "annotations" => NullableContextOptions.Annotations,
            _ => InvalidNullableContext(configuredNullable, request, diagnostics)
        };
    }

    private static NullableContextOptions InvalidNullableContext(
        string configuredNullable,
        SemanticAnalysisRequest request,
        ICollection<AnalysisDiagnostic> diagnostics)
    {
        diagnostics.Add(CreateDiagnostic(
            "CSharpCompilerOptionInvalid",
            $"The declared Nullable value '{configuredNullable}' is not supported. Nullable analysis remains disabled as a conservative fallback.",
            request.ProjectPath,
            affectsCoverage: true));
        return NullableContextOptions.Disable;
    }

    private static OutputKind GetOutputKind(
        SemanticAnalysisRequest request,
        ICollection<AnalysisDiagnostic> diagnostics)
    {
        if (!request.ProviderOptions.TryGetValue("csharp.outputType", out var configuredOutputType))
            return OutputKind.DynamicallyLinkedLibrary;

        return configuredOutputType.Trim().ToLowerInvariant() switch
        {
            "library" => OutputKind.DynamicallyLinkedLibrary,
            "exe" => OutputKind.ConsoleApplication,
            "winexe" => OutputKind.WindowsApplication,
            "module" => OutputKind.NetModule,
            "appcontainerexe" => OutputKind.WindowsRuntimeApplication,
            "winmdobj" => OutputKind.WindowsRuntimeMetadata,
            _ => InvalidOutputKind(configuredOutputType, request, diagnostics)
        };
    }

    private static OutputKind InvalidOutputKind(
        string configuredOutputType,
        SemanticAnalysisRequest request,
        ICollection<AnalysisDiagnostic> diagnostics)
    {
        diagnostics.Add(CreateDiagnostic(
            "CSharpCompilerOptionInvalid",
            $"The declared OutputType value '{configuredOutputType}' is not supported. A library compilation is used as a conservative fallback.",
            request.ProjectPath,
            affectsCoverage: true));
        return OutputKind.DynamicallyLinkedLibrary;
    }

    private static IReadOnlyList<MetadataReference> ResolveMetadataReferences(
        SemanticAnalysisRequest request,
        ICollection<AnalysisDiagnostic> diagnostics)
    {
        var paths = new HashSet<string>(PathComparer);
        var mayUseHostReferences = (request.TargetName is null
                || StringComparer.Ordinal.Equals(request.TargetName, "static-inferred"))
            && !request.HasDeclaredDependencies;
        if (mayUseHostReferences)
        {
            var trustedAssemblies = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string;
            if (!string.IsNullOrWhiteSpace(trustedAssemblies))
            {
                foreach (var path in trustedAssemblies.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
                    paths.Add(path);
            }
        }

        foreach (var path in request.ClasspathEntries)
        {
            if (File.Exists(path) && Path.GetExtension(path).Equals(".dll", StringComparison.OrdinalIgnoreCase))
                paths.Add(Path.GetFullPath(path));
            else
                diagnostics.Add(CreateDiagnostic(
                    "CSharpCompilationReferenceUnavailable",
                    "A supplied compilation reference is missing or is not a DLL and was excluded.",
                    path,
                    affectsCoverage: true));
        }

        var references = new List<MetadataReference>(paths.Count);
        foreach (var path in paths.OrderBy(value => value, PathComparer))
        {
            try
            {
                references.Add(MetadataReference.CreateFromFile(path));
            }
            catch (Exception exception) when (exception is IOException or BadImageFormatException or UnauthorizedAccessException)
            {
                diagnostics.Add(CreateDiagnostic(
                    "CSharpCompilationReferenceInvalid",
                    "A compilation reference could not be loaded and was excluded.",
                    path,
                    affectsCoverage: true,
                    exception.GetType().FullName));
            }
        }

        return references;
    }

    private static SemanticDocumentationEvidence CreateDocumentationEvidence(
        ISymbol symbol,
        SyntaxNode declaration)
    {
        var documentationOwner = declaration is VariableDeclaratorSyntax variable
            ? variable.Parent?.Parent ?? declaration
            : declaration;
        var leadingTrivia = documentationOwner.GetLeadingTrivia()
            .Concat(documentationOwner.ChildNodes()
                .OfType<AttributeListSyntax>()
                .SelectMany(attributeList => attributeList.GetLeadingTrivia()));
        var isDocumented = leadingTrivia.Any(trivia =>
            trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
            || trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia));
        var location = declaration.GetLocation();
        var lineSpan = location.GetLineSpan();
        var identity = symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        return new SemanticDocumentationEvidence
        {
            SymbolId = CreateStableId(LanguageIdentity(symbol, identity)),
            FilePath = declaration.SyntaxTree.FilePath,
            StartLine = lineSpan.StartLinePosition.Line + 1,
            StartColumn = lineSpan.StartLinePosition.Character + 1,
            AssociationStatus = isDocumented
                ? SemanticDocumentationAssociationStatus.Documented
                : SemanticDocumentationAssociationStatus.Undocumented,
            SyntaxKind = "XmlDocumentation"
        };
    }

    private static bool IsDeclarationNode(SyntaxNode node) =>
        node is BaseNamespaceDeclarationSyntax
            or BaseTypeDeclarationSyntax
            or DelegateDeclarationSyntax
            or BaseMethodDeclarationSyntax
            or LocalFunctionStatementSyntax
            or PropertyDeclarationSyntax
            or IndexerDeclarationSyntax
            or EventDeclarationSyntax
            or ParameterSyntax
        || node is VariableDeclaratorSyntax variable
            && variable.Parent?.Parent is FieldDeclarationSyntax or EventFieldDeclarationSyntax;

    private static bool TryMapSymbolKind(ISymbol symbol, out SemanticSymbolKind kind)
    {
        kind = symbol switch
        {
            INamespaceSymbol => SemanticSymbolKind.Namespace,
            INamedTypeSymbol { TypeKind: TypeKind.Interface } => SemanticSymbolKind.Interface,
            INamedTypeSymbol { TypeKind: TypeKind.Enum } => SemanticSymbolKind.Enum,
            INamedTypeSymbol { IsRecord: true } => SemanticSymbolKind.Record,
            INamedTypeSymbol => SemanticSymbolKind.Class,
            IMethodSymbol { MethodKind: MethodKind.Constructor or MethodKind.StaticConstructor } => SemanticSymbolKind.Constructor,
            IMethodSymbol => SemanticSymbolKind.Method,
            IPropertySymbol => SemanticSymbolKind.Property,
            IFieldSymbol => SemanticSymbolKind.Field,
            IEventSymbol => SemanticSymbolKind.Property,
            IParameterSymbol => SemanticSymbolKind.Parameter,
            _ => SemanticSymbolKind.Unknown
        };

        return kind != SemanticSymbolKind.Unknown;
    }

    private static void AddSymbol(
        ISymbol symbol,
        SemanticAnalysisRequest request,
        IReadOnlySet<SyntaxTree> sourceTrees,
        IDictionary<string, SemanticSymbol> symbols)
    {
        if (!TryMapSymbolKind(symbol, out var kind))
            return;

        var identity = symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        var id = CreateStableId(LanguageIdentity(symbol, identity));
        var sourceLocation = symbol.Locations.FirstOrDefault(location =>
            location.IsInSource && location.SourceTree is not null && sourceTrees.Contains(location.SourceTree));
        var isSource = sourceLocation is not null;
        var lineSpan = sourceLocation?.GetLineSpan();
        var accessibility = symbol.DeclaredAccessibility;
        var provenance = new SemanticEvidenceProvenance
        {
            AnalyzerId = "roslyn-csharp",
            Source = SemanticEvidenceSource.Compiler,
            FilePath = sourceLocation?.SourceTree?.FilePath,
            StartLine = lineSpan?.StartLinePosition.Line + 1,
            StartColumn = lineSpan?.StartLinePosition.Character + 1,
            Confidence = 1.0
        };

        if (symbols.TryGetValue(id, out var existing))
        {
            if (sourceLocation is not null && !existing.Provenance.Any(item =>
                    PathEquals(item.FilePath, provenance.FilePath) && item.StartLine == provenance.StartLine))            {
                symbols[id] = new SemanticSymbol
                {
                    Id = existing.Id,
                    Kind = existing.Kind,
                    Name = existing.Name,
                    QualifiedName = existing.QualifiedName,
                    ContainerName = existing.ContainerName,
                    ContainerKind = existing.ContainerKind,
                    Language = existing.Language,
                    ProjectPath = existing.ProjectPath,
                    OwningProjectPath = existing.OwningProjectPath,
                    FilePath = existing.FilePath,
                    StartLine = existing.StartLine,
                    StartColumn = existing.StartColumn,
                    ContainingSymbolId = existing.ContainingSymbolId,
                    Origin = existing.Origin,
                    IsTestCode = existing.IsTestCode,
                    IsPublic = existing.IsPublic,
                    DeclarationKind = existing.DeclarationKind,
                    Visibility = existing.Visibility,
                    Modifiers = existing.Modifiers,
                    DeclarationRole = existing.DeclarationRole,
                    EffectiveAccessibility = existing.EffectiveAccessibility,
                    Mutability = existing.Mutability,
                    EvidenceResolutionStatus = existing.EvidenceResolutionStatus,
                    SemanticAnnotations = existing.SemanticAnnotations,
                    Provenance = existing.Provenance.Append(provenance).ToList()
                };
            }
            return;
        }

        var containingType = symbol.ContainingType;
        var modifiers = new List<string>();
        if (symbol.IsStatic) modifiers.Add("Static");
        if (symbol.IsAbstract) modifiers.Add("Abstract");
        if (symbol.IsSealed) modifiers.Add("Sealed");

        symbols[id] = new SemanticSymbol
        {
            Id = id,
            Kind = kind,
            Name = symbol.Name,
            QualifiedName = identity,
            ContainerName = symbol.ContainingNamespace is { IsGlobalNamespace: false } ns ? ns.ToDisplayString() : null,
            ContainerKind = symbol.ContainingNamespace is { IsGlobalNamespace: false } ? "Namespace" : null,
            Language = "C#",
            ProjectPath = Path.GetFullPath(request.ProjectPath),
            OwningProjectPath = isSource ? Path.GetFullPath(request.ProjectPath) : null,
            FilePath = sourceLocation?.SourceTree?.FilePath,
            StartLine = lineSpan?.StartLinePosition.Line + 1,
            StartColumn = lineSpan?.StartLinePosition.Character + 1,
            ContainingSymbolId = containingType is null ? null : CreateStableId(LanguageIdentity(containingType,
                containingType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat))),
            Origin = isSource ? SemanticSymbolOrigin.Source : SemanticSymbolOrigin.External,
            IsTestCode = request.IncludeTestCode,
            IsPublic = accessibility is Accessibility.Public or Accessibility.Protected or Accessibility.ProtectedOrInternal,
            DeclarationKind = symbol.Kind.ToString(),
            Visibility = accessibility.ToString(),
            Modifiers = modifiers,
            DeclarationRole = GetDeclarationRole(symbol),
            EffectiveAccessibility = MapAccessibility(symbol, accessibility),
            Mutability = GetMutability(symbol),
            EvidenceResolutionStatus = HasErrorType(symbol)
                ? SemanticEvidenceResolutionStatus.Unavailable
                : SemanticEvidenceResolutionStatus.Resolved,
            Provenance = [provenance]
        };
    }

    private static SemanticDeclarationRole GetDeclarationRole(ISymbol symbol) => symbol switch
    {
        INamespaceSymbol => SemanticDeclarationRole.Namespace,
        INamedTypeSymbol { TypeKind: TypeKind.Interface } => SemanticDeclarationRole.Interface,
        INamedTypeSymbol { TypeKind: TypeKind.Enum } => SemanticDeclarationRole.Enum,
        INamedTypeSymbol { TypeKind: TypeKind.Delegate } => SemanticDeclarationRole.Delegate,
        INamedTypeSymbol { IsRecord: true } => SemanticDeclarationRole.Record,
        INamedTypeSymbol { TypeKind: TypeKind.Struct } => SemanticDeclarationRole.Type,
        INamedTypeSymbol => SemanticDeclarationRole.Class,
        IMethodSymbol { MethodKind: MethodKind.Constructor or MethodKind.StaticConstructor } => SemanticDeclarationRole.Constructor,
        IMethodSymbol { MethodKind: MethodKind.PropertyGet or MethodKind.PropertySet or MethodKind.EventAdd or MethodKind.EventRemove or MethodKind.EventRaise } => SemanticDeclarationRole.Accessor,
        IMethodSymbol => SemanticDeclarationRole.Method,
        IEventSymbol => SemanticDeclarationRole.Event,
        IPropertySymbol => SemanticDeclarationRole.Property,
        IFieldSymbol { ContainingType.TypeKind: TypeKind.Enum } => SemanticDeclarationRole.EnumMember,
        IFieldSymbol { IsConst: true } => SemanticDeclarationRole.Constant,
        IFieldSymbol => SemanticDeclarationRole.Field,
        IParameterSymbol => SemanticDeclarationRole.Parameter,
        _ => SemanticDeclarationRole.Other
    };

    private static SemanticAccessibility MapAccessibility(ISymbol symbol, Accessibility accessibility)
    {
        if (symbol.DeclaringSyntaxReferences.Any(reference =>
                reference.GetSyntax() is BaseTypeDeclarationSyntax declaration
                && declaration.Modifiers.Any(modifier => modifier.IsKind(SyntaxKind.FileKeyword))))
            return SemanticAccessibility.File;

        return accessibility switch
        {
            Accessibility.Public => SemanticAccessibility.Public,
            Accessibility.Protected => SemanticAccessibility.Protected,
            Accessibility.Internal => SemanticAccessibility.Internal,
            Accessibility.Private => SemanticAccessibility.Private,
            Accessibility.ProtectedAndInternal or Accessibility.ProtectedOrInternal => SemanticAccessibility.Restricted,
            Accessibility.NotApplicable => SemanticAccessibility.NotApplicable,
            _ => SemanticAccessibility.Unknown
        };
    }

    private static SemanticMutability GetMutability(ISymbol symbol) => symbol switch
    {
        IFieldSymbol { IsConst: true } => SemanticMutability.Constant,
        IFieldSymbol { IsReadOnly: true } => SemanticMutability.ReadOnly,
        IFieldSymbol => SemanticMutability.Mutable,
        IPropertySymbol { SetMethod: null } => SemanticMutability.ReadOnly,
        IPropertySymbol { SetMethod.IsInitOnly: true } => SemanticMutability.ReadOnly,
        IPropertySymbol => SemanticMutability.Mutable,
        IParameterSymbol { RefKind: RefKind.In or RefKind.RefReadOnlyParameter } => SemanticMutability.ReadOnly,
        IParameterSymbol => SemanticMutability.Mutable,
        _ => SemanticMutability.NotApplicable
    };

    private static void AddTypeRelationship(
        INamedTypeSymbol source,
        INamedTypeSymbol target,
        SemanticRelationshipKind kind,
        SyntaxNode declaration,
        SemanticAnalysisRequest request,
        IReadOnlySet<SyntaxTree> sourceTrees,
        IDictionary<string, SemanticSymbol> symbols,
        IDictionary<string, SemanticRelationship> relationships)
    {
        var sourceDefinition = source.OriginalDefinition;
        var sourceId = CreateStableId(LanguageIdentity(
            sourceDefinition,
            sourceDefinition.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)));
        AddSymbol(sourceDefinition, request, sourceTrees, symbols);

        var targetTypeIdentity = CreateTypeIdentity(target);
        if (target.TypeKind == TypeKind.Error)
        {
            AddRelationship(
                sourceId,
                null,
                target.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                null,
                kind,
                declaration,
                request,
                relationships,
                targetTypeIdentity: targetTypeIdentity,
                resolutionStatus: SemanticResolutionStatus.Unresolved);
            return;
        }

        var targetDefinition = target.OriginalDefinition;
        var targetId = CreateStableId(LanguageIdentity(
            targetDefinition,
            targetDefinition.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)));
        AddSymbol(targetDefinition, request, sourceTrees, symbols);
        AddRelationship(
            sourceId,
            targetId,
            null,
            null,
            kind,
            declaration,
            request,
            relationships,
            targetTypeIdentity: targetTypeIdentity,
            resolutionStatus: targetTypeIdentity.ResolutionStatus == SemanticEvidenceResolutionStatus.Resolved
                ? SemanticResolutionStatus.Resolved
                : SemanticResolutionStatus.PartiallyResolved);
    }

    private static void AddMethodImplementationRelationship(
        IMethodSymbol implementation,
        IMethodSymbol contractMember,
        SyntaxNode declaration,
        SemanticAnalysisRequest request,
        IReadOnlySet<SyntaxTree> sourceTrees,
        IDictionary<string, SemanticSymbol> symbols,
        IDictionary<string, SemanticRelationship> relationships)
    {
        var implementationId = CreateStableId(LanguageIdentity(
            implementation,
            implementation.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)));
        var contractMemberId = CreateStableId(LanguageIdentity(
            contractMember,
            contractMember.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)));

        AddSymbol(implementation, request, sourceTrees, symbols);
        if (implementation.ContainingType is { } implementationType)
            AddSymbol(implementationType, request, sourceTrees, symbols);

        AddSymbol(contractMember, request, sourceTrees, symbols);
        if (contractMember.ContainingType is { } contractType)
            AddSymbol(contractType, request, sourceTrees, symbols);

        var implementationDeclaration = implementation.DeclaringSyntaxReferences
            .Select(reference => reference.GetSyntax())
            .FirstOrDefault(node => sourceTrees.Contains(node.SyntaxTree))
            ?? declaration;

        AddRelationship(
            implementationId,
            contractMemberId,
            null,
            null,
            SemanticRelationshipKind.ImplementsMember,
            implementationDeclaration,
            request,
            relationships,
            targetTypeIdentity: contractMember.ContainingType is { } contractMemberType
                ? CreateTypeIdentity(contractMemberType)
                : null,
            resolutionStatus: HasErrorType(implementation) || HasErrorType(contractMember)
                ? SemanticResolutionStatus.PartiallyResolved
                : SemanticResolutionStatus.Resolved);
    }

    private static void AddCallRelationship(
        IMethodSymbol source,
        SymbolInfo symbolInfo,
        SyntaxNode declaration,
        SemanticModel semanticModel,
        SemanticAnalysisRequest request,
        IReadOnlySet<SyntaxTree> sourceTrees,
        IDictionary<string, SemanticSymbol> symbols,
        IDictionary<string, SemanticRelationship> relationships)
    {
        var target = symbolInfo.Symbol as IMethodSymbol;
        var sourceId = CreateStableId(LanguageIdentity(source, source.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)));
        AddSymbol(source, request, sourceTrees, symbols);

        var targetId = target is null
            ? null
            : CreateStableId(LanguageIdentity(target, target.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)));
        if (target is not null)
        {
            AddSymbol(target, request, sourceTrees, symbols);
            if (target.ContainingType is not null)
                AddSymbol(target.ContainingType, request, sourceTrees, symbols);
        }

        var candidateMethods = symbolInfo.CandidateSymbols.OfType<IMethodSymbol>().ToArray();
        var candidateIds = candidateMethods
            .Select(candidate => CreateStableId(LanguageIdentity(
                candidate,
                candidate.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat))))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(candidateId => candidateId, StringComparer.Ordinal)
            .ToArray();

        foreach (var candidate in candidateMethods)
        {
            AddSymbol(candidate, request, sourceTrees, symbols);
            if (candidate.ContainingType is not null)
                AddSymbol(candidate.ContainingType, request, sourceTrees, symbols);
        }

        var receiverType = declaration is InvocationExpressionSyntax invocation
            ? ResolveInvocationReceiverType(invocation, semanticModel)
            : null;
        var receiverTypeId = receiverType is null
            ? null
            : CreateStableId(LanguageIdentity(
                receiverType,
                receiverType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)));
        if (receiverType is not null)
            AddSymbol(receiverType, request, sourceTrees, symbols);

        var resolutionStatus = target is not null
            ? HasErrorType(target)
                ? SemanticResolutionStatus.PartiallyResolved
                : SemanticResolutionStatus.Resolved
            : candidateIds.Length == 0
                ? SemanticResolutionStatus.Unresolved
                : symbolInfo.CandidateReason == CandidateReason.Ambiguous
                    || symbolInfo.CandidateReason == CandidateReason.OverloadResolutionFailure
                        && semanticModel.GetDiagnostics(declaration.Span).Any(diagnostic => diagnostic.Id == "CS0121")
                    ? SemanticResolutionStatus.Ambiguous
                    : SemanticResolutionStatus.PartiallyResolved;

        AddRelationship(
            sourceId,
            targetId,
            target?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) ?? declaration.ToString(),
            receiverTypeId,
            SemanticRelationshipKind.Calls,
            declaration,
            request,
            relationships,
            targetTypeIdentity: target?.ContainingType is { } targetContainingType
                ? CreateTypeIdentity(targetContainingType)
                : null,
            receiverTypeIdentity: receiverType is null ? null : CreateTypeIdentity(receiverType),
            resolutionStatus: resolutionStatus,
            candidateTargetSymbolIds: candidateIds);
    }

    private static SemanticTypeIdentity CreateTypeIdentity(ITypeSymbol type)
    {
        if (type.TypeKind == TypeKind.Error)
        {
            return new SemanticTypeIdentity
            {
                Kind = SemanticTypeIdentityKind.Unknown,
                ResolutionStatus = SemanticEvidenceResolutionStatus.Unavailable
            };
        }

        return type switch
        {
            ITypeParameterSymbol parameter => new SemanticTypeIdentity
            {
                Kind = SemanticTypeIdentityKind.TypeParameter,
                DefinitionName = parameter.Name,
                SymbolIdentity = CreateStableId(LanguageIdentity(
                    parameter,
                    parameter.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat))),
                ResolutionStatus = SemanticEvidenceResolutionStatus.Resolved
            },
            IArrayTypeSymbol array => CreateArrayTypeIdentity(array),
            IPointerTypeSymbol pointer => CreatePointerTypeIdentity(pointer),
            IDynamicTypeSymbol => new SemanticTypeIdentity
            {
                Kind = SemanticTypeIdentityKind.Dynamic,
                ResolutionStatus = SemanticEvidenceResolutionStatus.Resolved
            },
            INamedTypeSymbol named => CreateNamedTypeIdentity(named),
            _ => new SemanticTypeIdentity
            {
                Kind = SemanticTypeIdentityKind.Unknown,
                ResolutionStatus = SemanticEvidenceResolutionStatus.Unavailable
            }
        };
    }

    private static SemanticTypeIdentity CreateArrayTypeIdentity(IArrayTypeSymbol array)
    {
        var elementIdentity = CreateTypeIdentity(array.ElementType);
        return new SemanticTypeIdentity
        {
            Kind = SemanticTypeIdentityKind.Array,
            ArrayRank = array.Rank,
            TypeArguments = [elementIdentity],
            ResolutionStatus = elementIdentity.ResolutionStatus
        };
    }

    private static SemanticTypeIdentity CreatePointerTypeIdentity(IPointerTypeSymbol pointer)
    {
        var pointedAtIdentity = CreateTypeIdentity(pointer.PointedAtType);
        return new SemanticTypeIdentity
        {
            Kind = SemanticTypeIdentityKind.Pointer,
            TypeArguments = [pointedAtIdentity],
            ResolutionStatus = pointedAtIdentity.ResolutionStatus
        };
    }

    private static SemanticTypeIdentity CreateNamedTypeIdentity(INamedTypeSymbol named)
    {
        var originalDefinition = named.OriginalDefinition;
        var arguments = named.TypeArguments
            .Select(CreateTypeIdentity)
            .ToArray();
        var resolutionStatus = arguments.Any(argument =>
                argument.ResolutionStatus != SemanticEvidenceResolutionStatus.Resolved)
            ? SemanticEvidenceResolutionStatus.Unavailable
            : SemanticEvidenceResolutionStatus.Resolved;

        return new SemanticTypeIdentity
        {
            Kind = SemanticTypeIdentityKind.NamedType,
            DefinitionName = originalDefinition.ToDisplayString(TypeDefinitionDisplayFormat),
            GenericArity = originalDefinition.Arity,
            TypeArguments = Array.AsReadOnly(arguments),
            ResolutionStatus = resolutionStatus
        };
    }

    private static INamedTypeSymbol? ResolveInvocationReceiverType(
        InvocationExpressionSyntax invocation,
        SemanticModel semanticModel)
    {
        ExpressionSyntax? receiverExpression = invocation.Expression switch
        {
            MemberAccessExpressionSyntax memberAccess => memberAccess.Expression,
            MemberBindingExpressionSyntax => invocation.Ancestors()
                .OfType<ConditionalAccessExpressionSyntax>()
                .FirstOrDefault()?.Expression,
            _ => null
        };

        if (receiverExpression is null)
            return null;

        return semanticModel.GetTypeInfo(receiverExpression).Type as INamedTypeSymbol
            ?? semanticModel.GetSymbolInfo(receiverExpression).Symbol as INamedTypeSymbol;
    }

    private static void AddRelationship(
        string sourceId,
        string? targetId,
        string? unresolvedTarget,
        string? receiverTypeSymbolId,
        SemanticRelationshipKind kind,
        SyntaxNode declaration,
        SemanticAnalysisRequest request,
        IDictionary<string, SemanticRelationship> relationships,
        SemanticTypeIdentity? targetTypeIdentity = null,
        SemanticTypeIdentity? receiverTypeIdentity = null,
        SemanticResolutionStatus? resolutionStatus = null,
        IReadOnlyList<string>? candidateTargetSymbolIds = null)
    {
        var location = declaration.GetLocation();
        var span = location.GetLineSpan();
        var identity = receiverTypeSymbolId is null
            ? $"{sourceId}|{targetId}|{kind}|{location.SourceTree?.FilePath}|{declaration.SpanStart}|{declaration.Span.Length}"
            : $"{sourceId}|{targetId}|{receiverTypeSymbolId}|{kind}|{location.SourceTree?.FilePath}|{declaration.SpanStart}|{declaration.Span.Length}";
        var id = CreateStableId(identity);
        relationships[id] = new SemanticRelationship
        {
            Id = id,
            SourceSymbolId = sourceId,
            TargetSymbolId = targetId,
            CandidateTargetSymbolIds = candidateTargetSymbolIds?
                .Distinct(StringComparer.Ordinal)
                .OrderBy(candidateId => candidateId, StringComparer.Ordinal)
                .ToList() ?? [],
            ReceiverTypeSymbolId = receiverTypeSymbolId,
            TargetTypeIdentity = targetTypeIdentity,
            ReceiverTypeIdentity = receiverTypeIdentity,
            UnresolvedTarget = targetId is null ? unresolvedTarget : null,
            Kind = kind,
            ResolutionStatus = resolutionStatus
                ?? (targetId is null
                    ? SemanticResolutionStatus.Unresolved
                    : targetTypeIdentity is { ResolutionStatus: not SemanticEvidenceResolutionStatus.Resolved }
                        || receiverTypeIdentity is { ResolutionStatus: not SemanticEvidenceResolutionStatus.Resolved }
                            ? SemanticResolutionStatus.PartiallyResolved
                            : SemanticResolutionStatus.Resolved),
            IsTestCode = request.IncludeTestCode,
            Provenance =
            [
                new SemanticEvidenceProvenance
                {
                    AnalyzerId = "roslyn-csharp",
                    Source = SemanticEvidenceSource.Compiler,
                    FilePath = location.SourceTree?.FilePath,
                    StartLine = span.StartLinePosition.Line + 1,
                    StartColumn = span.StartLinePosition.Character + 1,
                    Confidence = 1.0
                }
            ]
        };
    }

    private static bool TryCreateRegistrationEvidence(
        IMethodSymbol method,
        IMethodSymbol registrationOwner,
        InvocationExpressionSyntax invocation,
        SemanticAnalysisRequest request,
        out SemanticRegistrationEvidence evidence)
    {
        evidence = null!;

        var registrationMethod = method.ReducedFrom is null ? method : method;
        var containingType = registrationMethod.ContainingType;
        if (containingType is null
            || !StringComparer.Ordinal.Equals(
                containingType.ToDisplayString(),
                "Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions")
            || !StringComparer.Ordinal.Equals(
                containingType.ContainingAssembly.Identity.Name,
                "Microsoft.Extensions.DependencyInjection.Abstractions")
            || method.ReducedFrom is null
            || method.Parameters.Length != 0
            || method.Name is not ("AddTransient" or "AddScoped" or "AddSingleton"))
        {
            return false;
        }

        var typeArguments = method.TypeArguments;
        if (method.Arity is not (1 or 2) || typeArguments.Length != method.Arity)
            return false;

        if (typeArguments.Any(ContainsErrorType))
            return false;

        var serviceType = typeArguments[0];
        var implementationType = typeArguments.Length == 2 ? typeArguments[1] : serviceType;
        var mechanism = typeArguments.Length == 2
            ? SemanticRegistrationMechanism.ExplicitTypeMapping
            : SemanticRegistrationMechanism.SelfRegistration;

        var location = invocation.GetLocation();
        var lineSpan = location.GetLineSpan();
        var filePath = location.SourceTree?.FilePath;
        var callSiteIdentity = string.Join(
            "|",
            filePath ?? string.Empty,
            invocation.SpanStart,
            invocation.Span.Length,
            method.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat));
        var callSiteId = CreateStableId("CSharpRegistrationCallSite|" + callSiteIdentity);
        var ownerIdentity = registrationOwner.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        var ownerId = CreateStableId(LanguageIdentity(registrationOwner, ownerIdentity));
        var isTestCode = IsWithinAnyRoot(filePath, request.TestSourceRoots);

        evidence = new SemanticRegistrationEvidence
        {
            EvidenceId = CreateStableId("CSharpRegistrationEvidence|" + callSiteId),
            RegistrationCallSiteId = callSiteId,
            RegistrationOwnerSymbolId = ownerId,
            RegisteredServiceTypeIdentity = serviceType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            ImplementationTypeIdentity = implementationType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),            Mechanism = mechanism,
            ResolutionStatus = SemanticResolutionStatus.Resolved,
            IsTestCode = isTestCode,
            Provenance =
            [
                new SemanticEvidenceProvenance
                {
                    AnalyzerId = "roslyn-csharp",
                    Source = SemanticEvidenceSource.Compiler,
                    FilePath = filePath,
                    StartLine = lineSpan.StartLinePosition.Line + 1,
                    StartColumn = lineSpan.StartLinePosition.Character + 1,
                    Confidence = 1.0
                }
            ]
        };

        return true;
    }

    private static bool HasErrorType(ISymbol symbol) => symbol switch
    {
        ITypeSymbol type => ContainsErrorType(type),
        IMethodSymbol method => ContainsErrorType(method.ReturnType)
            || method.Parameters.Any(parameter => ContainsErrorType(parameter.Type))
            || method.TypeArguments.Any(ContainsErrorType)
            || method.ContainingType is { } containingType && ContainsErrorType(containingType),
        IPropertySymbol property => ContainsErrorType(property.Type),
        IFieldSymbol field => ContainsErrorType(field.Type),
        IEventSymbol @event => ContainsErrorType(@event.Type),
        IParameterSymbol parameter => ContainsErrorType(parameter.Type),
        _ => false
    };

    private static bool ContainsErrorType(ITypeSymbol type)
    {
        if (type.TypeKind == TypeKind.Error)
            return true;

        return type switch
        {
            IArrayTypeSymbol arrayType => ContainsErrorType(arrayType.ElementType),
            IPointerTypeSymbol pointerType => ContainsErrorType(pointerType.PointedAtType),
            INamedTypeSymbol namedType => namedType.TypeArguments.Any(ContainsErrorType),
            _ => false
        };
    }

    private static bool IsWithinAnyRoot(string? filePath, IReadOnlyList<string> roots)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return false;

        var fullFilePath = Path.GetFullPath(filePath);
        foreach (var root in roots.Where(root => !string.IsNullOrWhiteSpace(root)))
        {
            var fullRoot = Path.GetFullPath(root)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (PathComparer.Equals(fullFilePath, fullRoot)
                || fullFilePath.StartsWith(
                    fullRoot + Path.DirectorySeparatorChar,
                    OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static IMethodSymbol? ResolveContainingMethod(
        SyntaxNode node,
        SemanticModel semanticModel,
        CancellationToken cancellationToken)
    {
        var declaration = node.Ancestors().FirstOrDefault(candidate =>
            candidate is BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax);
        return declaration is null
            ? null
            : semanticModel.GetDeclaredSymbol(declaration, cancellationToken) as IMethodSymbol;
    }

    private static string LanguageIdentity(ISymbol symbol, string identity)
    {
        if (symbol is not IMethodSymbol method)
            return $"CSharp|{symbol.Kind}|{identity}";

        var definition = method.OriginalDefinition;
        var containingIdentity = definition.ContainingSymbol?.ToDisplayString(
            SymbolDisplayFormat.FullyQualifiedFormat) ?? string.Empty;
        var parameterIdentity = string.Join(
            ",",
            definition.Parameters.Select(parameter =>
                $"{parameter.RefKind}:{parameter.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}"));
        var returnTypeIdentity = definition.ReturnType.ToDisplayString(
            SymbolDisplayFormat.FullyQualifiedFormat);

        return string.Join(
            "|",
            "CSharp",
            "Method",
            containingIdentity,
            definition.MetadataName,
            definition.MethodKind,
            definition.Arity.ToString(CultureInfo.InvariantCulture),
            $"({parameterIdentity})->{returnTypeIdentity}");
    }

    private static string CreateStableId(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static AnalysisDiagnostic CreateDiagnostic(
        string code,
        string message,
        string target,
        bool affectsCoverage,
        string? exceptionType = null) =>
        new()
        {
            Code = code,
            Component = nameof(CSharpSemanticAnalysisAdapter),
            Source = "SemanticAnalysis",
            Language = "C#",
            EngineId = "roslyn-csharp",
            ProjectPath = target,
            Message = message,
            Target = target,
            ExceptionType = exceptionType,
            AffectsCoverage = affectsCoverage
        };

    private SemanticAnalysisRun CreateUnavailableRun(
        SemanticAnalysisRequest request,
        SemanticAnalysisStatus status,
        string code,
        string message)
    {
        var now = DateTimeOffset.UtcNow;
        return new SemanticAnalysisRun
        {
            RunId = Guid.NewGuid().ToString("N"),
            Language = Language,
            EngineId = AdapterId,
            ProjectPath = request.ProjectPath,
            TargetName = request.TargetName,
            SourceSetNames = request.SourceSetNames.ToList(),
            Status = status,
            StartedAtUtc = now,
            CompletedAtUtc = now,
            Diagnostics =
            [
                CreateDiagnostic(code, message, request.ProjectPath, affectsCoverage: true)
            ]
        };
    }

    private static bool PathEquals(string? left, string? right) =>
        left is not null && right is not null && PathComparer.Equals(left, right);

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
}