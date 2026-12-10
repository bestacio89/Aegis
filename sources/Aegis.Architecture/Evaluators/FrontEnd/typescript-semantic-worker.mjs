import crypto from "node:crypto";
import fs from "node:fs";
import path from "node:path";
import process from "node:process";
import ts from "typescript";

const input = await readInput();
const root = fs.realpathSync.native(path.resolve(input.projectPath));
const workspaceRoot = fs.realpathSync.native(path.resolve(input.workspaceRoot));
const language = input.language;
const startedAtUtc = new Date().toISOString();
const isJavaScript = language === "JavaScript";
const sourceExtensions = new Set([".ts", ".tsx", ".mts", ".cts", ".js", ".jsx", ".mjs", ".cjs"]);
const languageExtensions = isJavaScript
    ? new Set([".js", ".jsx", ".mjs", ".cjs"])
    : new Set([".ts", ".tsx", ".mts", ".cts"]);

function isWithin(candidate, parent) {
    const relative = path.relative(parent, candidate);
    return relative === "" || (!path.isAbsolute(relative)
        && relative !== ".." && !relative.startsWith(".." + path.sep));
}
const typeScriptLibraryRoot = path.dirname(ts.getDefaultLibFilePath({}));
const maximumProjectFiles = 50_000;
const configEnumeratedPaths = new Set();
let configEnumerationLimitExceeded = false;
function isAllowedCompilerPath(candidate) {
    const absolute = path.resolve(candidate);
    if (!isWithin(absolute, workspaceRoot) && !isWithin(absolute, typeScriptLibraryRoot))
        return false;
    try {
        const real = fs.realpathSync.native(absolute);
        return isWithin(real, workspaceRoot) || isWithin(real, typeScriptLibraryRoot);
    } catch { return true; }
}
const safeConfigHost = {
    useCaseSensitiveFileNames: ts.sys.useCaseSensitiveFileNames,
    fileExists: file => isAllowedCompilerPath(file) && ts.sys.fileExists(file),
    readFile: file => isAllowedCompilerPath(file) ? ts.sys.readFile(file) : undefined,
    directoryExists: directory => isAllowedCompilerPath(directory) && ts.sys.directoryExists(directory),
    getCurrentDirectory: () => root,
    readDirectory: (directory, extensions, excludes, includes, depth) => {
        if (!isAllowedCompilerPath(directory)) return [];
        const discovered = ts.sys.readDirectory(directory, extensions, excludes, includes, depth)
            .filter(isAllowedCompilerPath);
        const accepted = [];
        for (const file of discovered) {
            const normalized = path.resolve(file);
            if (configEnumeratedPaths.has(normalized)) continue;
            if (configEnumeratedPaths.size >= maximumProjectFiles) {
                configEnumerationLimitExceeded = true;
                break;
            }
            configEnumeratedPaths.add(normalized);
            accepted.push(file);
        }
        return accepted;
    },
    realpath: file => isAllowedCompilerPath(file) ? ts.sys.realpath(file) : path.resolve(file)
};

if (!["TypeScript", "JavaScript"].includes(language)
    || !isWithin(root, workspaceRoot)
    || !Array.isArray(input.sourceFiles)
    || input.sourceFiles.length === 0) {
    throw new Error("Invalid semantic analysis request.");
}

const sourceFiles = [...new Set(input.sourceFiles.map(file => path.resolve(file)))];
if (sourceFiles.some(file => !isWithin(file, root) || !sourceExtensions.has(path.extname(file).toLowerCase())))
    throw new Error("A source file is outside the module or has an unsupported language extension.");

const sourceKey = file => {
    const normalized = path.resolve(file);
    return ts.sys.useCaseSensitiveFileNames ? normalized : normalized.toLowerCase();
};
// The host manifest is the authoritative module-ownership boundary. Compiler
// configuration globs must not expand a module run into nested workspace modules.
const hostOwnedSourceFiles = new Set(sourceFiles.map(sourceKey));

const configPath = input.providerOptions?.["typescript.configPath"] || "";
let parsedConfig;
let configDiagnostics = [];
if (configPath) {
    const normalizedConfig = path.resolve(configPath);
    if (!isWithin(normalizedConfig, root) || !["tsconfig.json", "jsconfig.json"].includes(path.basename(normalizedConfig).toLowerCase()))
        throw new Error("Compiler configuration path is outside the module or is not a supported config file.");

    if (!isAllowedCompilerPath(normalizedConfig)) throw new Error("Compiler configuration resolves outside the workspace boundary.");
    const read = ts.readConfigFile(normalizedConfig, safeConfigHost.readFile);
    if (read.error) {
        configDiagnostics.push(read.error);
        parsedConfig = { fileNames: sourceFiles, options: {} };
    } else {
        parsedConfig = ts.parseJsonConfigFileContent(
            read.config,
            safeConfigHost,
            path.dirname(normalizedConfig),
            undefined,
            normalizedConfig);
        configDiagnostics.push(...(parsedConfig.errors ?? []));
    }
    if (configEnumerationLimitExceeded) {
        configDiagnostics.push({
            code: 90006,
            category: ts.DiagnosticCategory.Error,
            messageText: "The compiler configuration exceeds the 50,000-file static semantic analysis limit."
        });
    }
} else {
    parsedConfig = {
        fileNames: sourceFiles,
        options: {
            allowJs: isJavaScript,
            checkJs: false,
            noEmit: true,
            target: ts.ScriptTarget.Latest,
            moduleResolution: ts.ModuleResolutionKind.Node10,
            skipLibCheck: true
        }
    };
}

const configuredSourcePaths = [...new Set((parsedConfig.fileNames ?? []).map(file => path.resolve(file)))];
const configFilesOutsideModule = configuredSourcePaths.filter(file => !isWithin(file, root));
if (configFilesOutsideModule.length > 0) {
    configDiagnostics.push({
        code: 90005,
        category: ts.DiagnosticCategory.Error,
        messageText: "The compiler configuration selects source files outside the discovered module boundary. Those files were not attributed to this module."
    });
}
const configuredFilesOutsideOwnedScope = configuredSourcePaths.filter(file =>
    isWithin(file, root)
    && sourceExtensions.has(path.extname(file).toLowerCase())
    && !hostOwnedSourceFiles.has(sourceKey(file)));
if (configuredFilesOutsideOwnedScope.length > 0) {
    configDiagnostics.push({
        code: 90007,
        category: ts.DiagnosticCategory.Error,
        messageText: "The compiler configuration selects source files outside the host-discovered module ownership scope. Nested modules and undiscovered files were not promoted into this module's semantic evidence."
    });
}
const configuredFiles = configuredSourcePaths.filter(file =>
    isWithin(file, root)
    && hostOwnedSourceFiles.has(sourceKey(file))
    && sourceExtensions.has(path.extname(file).toLowerCase()));
async function writeResultAndExit(result) {
    await new Promise((resolve, reject) => {
        process.stdout.write(JSON.stringify(result), error => error ? reject(error) : resolve());
    });
    process.exit(0);
}

if (isJavaScript && configPath && parsedConfig.options.allowJs !== true) {
    const now = new Date().toISOString();
    await writeResultAndExit({
        runId: crypto.randomUUID().replaceAll("-", ""), language, engineId: "typescript-compiler-api",
        engineVersion: ts.version, projectPath: root, targetName: input.targetName ?? null,
        sourceSetNames: input.sourceSetNames ?? [], status: 1, startedAtUtc: now, completedAtUtc: now,
        analyzedFileCount: 0, skippedFileCount: sourceFiles.length, capabilities: [], symbols: [],
        relationships: [], serverApiEndpoints: [], apiClientRequests: [], messageIntegrations: [],
        diagnostics: [{ code: "TypeScriptJavaScriptNotEnabled", component: "typescript-compiler-api",
            language, engineId: "typescript-compiler-api", severity: "Error", message: "The declared compiler configuration does not enable allowJs; JavaScript files were not included in this program.", target: configPath, affectsCoverage: true }]
    });
}
if (configPath && configuredFiles.length === 0) {
    const now = new Date().toISOString();
    await writeResultAndExit({
        runId: crypto.randomUUID().replaceAll("-", ""), language, engineId: "typescript-compiler-api",
        engineVersion: ts.version, projectPath: root, targetName: input.targetName ?? null,
        sourceSetNames: input.sourceSetNames ?? [], status: 1, startedAtUtc: now, completedAtUtc: now,
        analyzedFileCount: 0, skippedFileCount: sourceFiles.length, capabilities: [],
        symbols: [], relationships: [], serverApiEndpoints: [], apiClientRequests: [], messageIntegrations: [],
        diagnostics: [{ code: "TypeScriptConfigurationHasNoSourceFiles", component: "typescript-compiler-api",
            language, engineId: "typescript-compiler-api", severity: "Error",
            message: "The declared compiler configuration did not select any module-owned source files.",
            target: configPath, affectsCoverage: true }]
    });
}
const rootNames = configPath ? configuredFiles : sourceFiles;
const options = {
    ...parsedConfig.options,
    noEmit: true,
    incremental: false,
    composite: false,
    allowJs: isJavaScript || parsedConfig.options.allowJs === true,
    checkJs: parsedConfig.options.checkJs === true,
    noResolve: false
};
const host = ts.createCompilerHost(options, true);
const originalFileExists = host.fileExists.bind(host);
const originalReadFile = host.readFile.bind(host);
const originalGetSourceFile = host.getSourceFile.bind(host);
const originalDirectoryExists = host.directoryExists.bind(host);
const originalGetDirectories = host.getDirectories.bind(host);
host.fileExists = file => isAllowedCompilerPath(file) && originalFileExists(file);
host.readFile = file => isAllowedCompilerPath(file) ? originalReadFile(file) : undefined;
host.getSourceFile = (fileName, languageVersionOrOptions, onError, shouldCreateNewSourceFile) =>
    isAllowedCompilerPath(fileName)
        ? originalGetSourceFile(fileName, languageVersionOrOptions, onError, shouldCreateNewSourceFile)
        : undefined;
host.directoryExists = directory => isAllowedCompilerPath(directory) && originalDirectoryExists(directory);
host.getDirectories = directory => isAllowedCompilerPath(directory)
    ? originalGetDirectories(directory).filter(isAllowedCompilerPath)
    : [];
host.readDirectory = safeConfigHost.readDirectory;
host.getCurrentDirectory = () => root;
host.realpath = file => isAllowedCompilerPath(file) ? ts.sys.realpath(file) : path.resolve(file);
const projectReferences = [];
for (const reference of parsedConfig.projectReferences ?? []) {
    const referencePath = path.isAbsolute(reference.path)
        ? path.resolve(reference.path)
        : path.resolve(path.dirname(configPath), reference.path);
    if (!isAllowedCompilerPath(referencePath)) {
        configDiagnostics.push({
            code: 90009,
            category: ts.DiagnosticCategory.Error,
            messageText: "A referenced project resolves outside the workspace boundary and was not loaded."
        });
        continue;
    }
    projectReferences.push({ ...reference, path: referencePath });
}
const program = ts.createProgram({ rootNames, options, host, projectReferences });
const checker = program.getTypeChecker();
const includeGeneratedCode = input.includeGeneratedCode === true;
const includeTestCode = input.includeTestCode === true;
const generatedDirectoryNames = new Set([
    "generated", "__generated__", "codegen", "dist", "build", "coverage",
    ".next", ".nuxt", ".angular", ".turbo", ".cache", "out"
]);
function isTestSource(file) {
    return /(^|[/\\])(test|tests|__tests__)([/\\]|$)|\.(spec|test)\.[cm]?[jt]sx?$/i.test(file);
}
function isGeneratedSource(file) {
    const relative = path.relative(root, path.resolve(file));
    return relative.split(path.sep).some(segment => generatedDirectoryNames.has(segment.toLowerCase()))
        || /\.(generated|gen|g)\.[cm]?[jt]sx?$/i.test(path.basename(file));
}
const sourceScope = input.providerOptions?.["typescript.sourceScope"] ?? "all";
if (!["all", "production", "test"].includes(sourceScope))
    throw new Error("The requested TypeScript source scope is unsupported.");

function isExcludedByAnalysisOptions(file) {
    const testSource = isTestSource(file);
    const outsideRequestedScope = sourceScope === "production" && testSource
        || sourceScope === "test" && !testSource;
    return isWithin(path.resolve(file), root)
        && ((!includeTestCode && testSource)
            || (!includeGeneratedCode && isGeneratedSource(file))
            || outsideRequestedScope);
}
const sourceRootSet = new Set(rootNames
    .filter(file => !isExcludedByAnalysisOptions(file))
    .map(sourceKey));
const eligibleRootNames = rootNames.filter(file =>
    sourceRootSet.has(sourceKey(file))
    && languageExtensions.has(path.extname(file).toLowerCase()));
const diagnostics = [
    ...configDiagnostics,
    ...program.getOptionsDiagnostics(),
    ...program.getGlobalDiagnostics(),
    ...program.getSyntacticDiagnostics(),
    ...program.getSemanticDiagnostics()
].filter(diagnostic =>
    !diagnostic.file || !isExcludedByAnalysisOptions(diagnostic.file.fileName));
if ((parsedConfig.projectReferences ?? []).length > 0) {
    diagnostics.push({
        code: 90003,
        category: ts.DiagnosticCategory.Error,
        messageText: "The declared compiler configuration contains project references. Referenced projects are not built, restored, or freshness-validated during static discovery; existing compiler outputs may participate in binding, but project-reference coverage remains incomplete."
    });
}
const packageManifest = path.join(root, "package.json");
if (fs.existsSync(packageManifest) && isAllowedCompilerPath(packageManifest)) {
    try {
        const packageJson = JSON.parse(fs.readFileSync(packageManifest, "utf8"));
        const declaredDependencies = ["dependencies", "devDependencies", "peerDependencies", "optionalDependencies"]
            .flatMap(section => Object.keys(packageJson[section] ?? {}));
        let current = root;
        let hasNodeModules = false;
        while (isWithin(current, workspaceRoot)) {
            const candidate = path.join(current, "node_modules");
            if (fs.existsSync(candidate) && isAllowedCompilerPath(candidate)) {
                hasNodeModules = true;
                break;
            }
            if (current === workspaceRoot) break;
            current = path.dirname(current);
        }
        if (declaredDependencies.length > 0 && !hasNodeModules) {
            diagnostics.push({
                code: 90001,
                category: ts.DiagnosticCategory.Error,
                messageText: "The module declares npm dependencies but no workspace-local node_modules directory is available. External type resolution is incomplete."
            });
        }
    } catch (error) {
        diagnostics.push({
            code: 90002,
            category: ts.DiagnosticCategory.Error,
            messageText: "The package manifest could not be read for dependency coverage validation: " + error.message
        });
    }
} else if (fs.existsSync(packageManifest)) {
    diagnostics.push({
        code: 90004,
        category: ts.DiagnosticCategory.Error,
        messageText: "The package manifest resolves outside the workspace boundary and was not read."
    });
}
const symbols = [];
const documentationEvidence = [];
const relationships = [];
const symbolIds = new Map();
const moduleSymbolIds = new Map();
const emittedSymbols = new Set();
const emittedDocumentationEvidence = new Set();
const capabilities = ["symbols", "relationships", "compiler-diagnostics", "documentation-evidence"];
const started = Date.now();

function isProjectOwned(file) {
    const normalized = path.resolve(file);
    const segments = path.relative(root, normalized).split(path.sep);
    return hostOwnedSourceFiles.has(sourceKey(normalized))
        && !segments.some(segment => [".git", ".hg", ".svn", "node_modules"].includes(segment.toLowerCase()));
}
function normalizeFile(file) {
    return path.resolve(file).split(path.sep).join("/");
}
function symbolKind(declaration) {
    if (ts.isModuleDeclaration(declaration)) return 2;
    if (ts.isClassDeclaration(declaration) || ts.isClassExpression(declaration)) return 4;
    if (ts.isInterfaceDeclaration(declaration)) return 5;
    if (ts.isEnumDeclaration(declaration)) return 7;
    if (ts.isTypeAliasDeclaration(declaration)) return 14;
    if (ts.isConstructorDeclaration(declaration)) return 10;
    if (ts.isMethodDeclaration(declaration) || ts.isFunctionDeclaration(declaration)
        || ts.isMethodSignature(declaration) || ts.isFunctionExpression(declaration)
        || ts.isArrowFunction(declaration) || ts.isGetAccessor(declaration)
        || ts.isSetAccessor(declaration)) return 9;
    if (ts.isPropertyDeclaration(declaration) || ts.isPropertySignature(declaration)) return 12;
    if (ts.isParameter(declaration)) return 13;
    if (ts.isEnumMember(declaration)) return 11;
    if (ts.isVariableDeclaration(declaration) || ts.isPropertyAssignment(declaration)) return 11;
    return 0;
}
function isClassMemberDeclaration(declaration) {
    return ts.isMethodDeclaration(declaration) || ts.isConstructorDeclaration(declaration)
        || ts.isPropertyDeclaration(declaration) || ts.isGetAccessor(declaration)
        || ts.isSetAccessor(declaration) || ts.isMethodSignature(declaration)
        || ts.isPropertySignature(declaration);
}
function isFunctionLocalDeclaration(declaration) {
    for (let parent = declaration.parent; parent; parent = parent.parent) {
        if (ts.isFunctionDeclaration(parent) || ts.isMethodDeclaration(parent)
            || ts.isConstructorDeclaration(parent) || ts.isFunctionExpression(parent)
            || ts.isArrowFunction(parent)) return true;
        if (ts.isSourceFile(parent)) return false;
    }
    return false;
}
function declarationRole(declaration) {
    if (ts.isModuleDeclaration(declaration)) return 10;
    if (ts.isClassDeclaration(declaration) || ts.isClassExpression(declaration)) return 2;
    if (ts.isInterfaceDeclaration(declaration)) return 3;
    if (ts.isEnumDeclaration(declaration)) return 5;
    if (ts.isTypeAliasDeclaration(declaration)) return 23;
    if (ts.isConstructorDeclaration(declaration)) return 13;
    if (ts.isGetAccessor(declaration) || ts.isSetAccessor(declaration)) return 14;
    if (ts.isMethodDeclaration(declaration) || ts.isMethodSignature(declaration)) return 12;
    if (ts.isFunctionDeclaration(declaration) || ts.isFunctionExpression(declaration)
        || ts.isArrowFunction(declaration)) return 11;
    if (ts.isPropertyDeclaration(declaration) || ts.isPropertySignature(declaration)
        || ts.isPropertyAssignment(declaration)) return 17;
    if (ts.isParameter(declaration)) return 18;
    if (ts.isEnumMember(declaration)) return 22;
    if (ts.isVariableDeclaration(declaration)) {
        const isFunctionLocal = isFunctionLocalDeclaration(declaration);
        if (isFunctionLocal) return 20;
        return 25;
    }
    return 25;
}
function effectiveAccessibility(declaration, modifiers, isClassMember, isPrivateIdentifier) {
    if (modifiers.includes("PrivateKeyword") || isPrivateIdentifier) return 7;
    if (modifiers.includes("ProtectedKeyword")) return 2;
    if (modifiers.includes("PublicKeyword")) return 1;
    if (ts.isEnumMember(declaration)) return 1;
    if (ts.isParameter(declaration) || ts.isPropertyAssignment(declaration)
        || isFunctionLocalDeclaration(declaration)) return 9;
    if (isClassMember) return 1;
    if (modifiers.includes("ExportKeyword") || modifiers.includes("DefaultKeyword")) return 1;
    const sourceFile = declaration.getSourceFile();
    if (sourceFile.externalModuleIndicator) return 5;
    return 1;
}
function declarationMutability(declaration, modifiers) {
    if (ts.isEnumMember(declaration)) return 4;
    if (ts.isPropertyDeclaration(declaration) || ts.isPropertySignature(declaration)
        || ts.isParameter(declaration)) {
        return modifiers.includes("ReadonlyKeyword") ? 3 : 1;
    }
    if (ts.isVariableDeclaration(declaration)) {
        const list = declaration.parent;
        return list && ts.isVariableDeclarationList(list)
            && (list.flags & ts.NodeFlags.Const) !== 0 ? 3 : 1;
    }
    if (ts.isPropertyAssignment(declaration)) return 1;
    return 5;
}
function declarationName(declaration) {
    if (declaration.name && ts.isIdentifier(declaration.name)) return declaration.name.text;
    if (declaration.name && ts.isPrivateIdentifier(declaration.name)) return declaration.name.getText();
    if (declaration.name && (ts.isStringLiteral(declaration.name) || ts.isNumericLiteral(declaration.name)))
        return declaration.name.text;
    const parent = declaration.parent;
    if ((ts.isArrowFunction(declaration) || ts.isFunctionExpression(declaration)
            || ts.isClassExpression(declaration))
        && (ts.isVariableDeclaration(parent) || ts.isPropertyAssignment(parent))
        && ts.isIdentifier(parent.name)) return parent.name.text;
    return "<anonymous>";
}
function qualifiedName(symbol) {
    try { return checker.getFullyQualifiedName(symbol).replace(/^"|"$/g, ""); }
    catch { return symbol.getName(); }
}
function combine(prefix, suffix) {
    let route = [prefix, suffix].filter(Boolean).join("/");
    while (route.includes("//")) route = route.replaceAll("//", "/");
    return route;
}
function getObjectProperty(expression, propertyName) {
    if (!expression || !ts.isObjectLiteralExpression(expression)) return null;
    const property = expression.properties.find(item =>
        ts.isPropertyAssignment(item)
        && ((ts.isIdentifier(item.name) && item.name.text === propertyName)
            || (ts.isStringLiteral(item.name) && item.name.text === propertyName)));
    return property?.initializer ?? null;
}
function sourceProvenance(sourceFile, node) {
    const pos = sourceFile.getLineAndCharacterOfPosition(node.getStart(sourceFile));
    return {
        analyzerId: "typescript-compiler-api",
        source: 2,
        filePath: normalizeFile(sourceFile.fileName),
        startLine: pos.line + 1,
        startColumn: pos.character + 1,
        confidence: 1
    };
}
function declarationSymbol(node) {
    if (node.name) return checker.getSymbolAtLocation(node.name) ?? null;
    if (ts.isArrowFunction(node) || ts.isFunctionExpression(node) || ts.isClassExpression(node)) {
        const parent = node.parent;
        if (ts.isVariableDeclaration(parent) || ts.isPropertyAssignment(parent))
            return checker.getSymbolAtLocation(parent.name) ?? null;
    }
    return checker.getSymbolAtLocation(node) ?? null;
}
function documentationOwner(declaration) {
    if (ts.isVariableDeclaration(declaration)
        && ts.isVariableDeclarationList(declaration.parent)
        && ts.isVariableStatement(declaration.parent.parent))
        return declaration.parent.parent;
    if (ts.isArrowFunction(declaration) || ts.isFunctionExpression(declaration) || ts.isClassExpression(declaration)) {
        const parent = declaration.parent;
        if (ts.isVariableDeclaration(parent) && ts.isVariableDeclarationList(parent.parent)
            && ts.isVariableStatement(parent.parent.parent)) return parent.parent.parent;
        if (ts.isPropertyAssignment(parent)) return parent;
    }
    return declaration;
}
function hasJSDoc(declaration) {
    return ts.getJSDocCommentsAndTags(documentationOwner(declaration)).length > 0;
}
function emitSymbol(symbol, declaration, registerSymbolId = true) {
    const kind = symbolKind(declaration);
    if (kind === 0) return null;
    const sourceFile = declaration.getSourceFile();
    const isProjectSource = isProjectOwned(sourceFile.fileName);
    const qname = qualifiedName(symbol);
    const symbolLanguage = [".js", ".jsx", ".mjs", ".cjs"].includes(path.extname(sourceFile.fileName).toLowerCase())
        ? "JavaScript" : "TypeScript";
    let containingSymbol = null;
    let containingDeclaration = null;
    for (let parent = declaration.parent; parent; parent = parent.parent) {
        if (parent.name && symbolKind(parent) !== 0) {
            const parentSymbol = declarationSymbol(parent);
            if (parentSymbol) {
                containingSymbol = parentSymbol;
                containingDeclaration = parent;
                break;
            }
        }
    }
    const containingSymbolId = containingSymbol
        ? getOrEmitSymbol(containingSymbol, containingDeclaration)
        : null;
    const relativeModulePath = normalizeFile(path.relative(root, sourceFile.fileName));
    const moduleExtension = path.extname(sourceFile.fileName);
    const containerName = containingSymbol
        ? qualifiedName(containingSymbol)
        : relativeModulePath.slice(0, relativeModulePath.length - moduleExtension.length);
    const containerKind = containingDeclaration
        ? ts.SyntaxKind[containingDeclaration.kind]
        : "Module";
    const externalSourceIdentity = isWithin(path.resolve(sourceFile.fileName), workspaceRoot)
        ? "workspace-external/" + normalizeFile(path.relative(workspaceRoot, sourceFile.fileName))
        : "typescript-library/" + normalizeFile(path.relative(typeScriptLibraryRoot, sourceFile.fileName));
    const identity = symbolLanguage + "|" + (isProjectSource ? relativeModulePath : externalSourceIdentity)
        + "|" + kind + "|" + qname;
    const id = crypto.createHash("sha256").update(identity).digest("hex").toUpperCase();
    if (!emittedSymbols.has(id)) {
        emittedSymbols.add(id);
        const pos = sourceFile.getLineAndCharacterOfPosition(declaration.getStart(sourceFile));
        const directModifiers = ts.getModifiers(declaration) ?? [];
        const variableStatementModifiers = ts.isVariableDeclaration(declaration)
            && ts.isVariableDeclarationList(declaration.parent)
            && ts.isVariableStatement(declaration.parent.parent)
                ? ts.getModifiers(declaration.parent.parent) ?? []
                : [];
        const modifiers = [...new Set([...directModifiers, ...variableStatementModifiers]
            .map(modifier => ts.SyntaxKind[modifier.kind]))];
        const isClassMember = isClassMemberDeclaration(declaration);
        const isExported = modifiers.includes("ExportKeyword") || modifiers.includes("DefaultKeyword");
        const isPrivateIdentifier = declaration.name && ts.isPrivateIdentifier(declaration.name);
        const visibility = modifiers.includes("PrivateKeyword") || isPrivateIdentifier ? "Private"
            : modifiers.includes("ProtectedKeyword") ? "Protected"
                : modifiers.includes("PublicKeyword") || isClassMember ? "Public"
                    : isExported ? "Public" : "Unknown";
        symbols.push({
            id, kind, name: declarationName(declaration), qualifiedName: qname,
            containerName, containerKind, language: symbolLanguage, projectPath: root,
            owningProjectPath: isProjectSource ? root : null,
            filePath: isProjectSource ? normalizeFile(sourceFile.fileName) : null,
            startLine: pos.line + 1, startColumn: pos.character + 1,
            containingSymbolId,
            origin: isProjectSource ? (isGeneratedSource(sourceFile.fileName) ? 2 : 1) : 3,
            isTestCode: isTestSource(sourceFile.fileName),
            isPublic: visibility === "Public", declarationKind: ts.SyntaxKind[declaration.kind],
            visibility, modifiers,
            declarationRole: declarationRole(declaration),
            effectiveAccessibility: effectiveAccessibility(declaration, modifiers, isClassMember, isPrivateIdentifier),
            mutability: declarationMutability(declaration, modifiers),
            evidenceResolutionStatus: 3,
            provenance: [sourceProvenance(sourceFile, declaration)]
        });
    }
    if (isProjectSource) {
        const documentationKey = id + "|" + normalizeFile(sourceFile.fileName)
            + "|" + declaration.pos + "|" + declaration.end;
        if (!emittedDocumentationEvidence.has(documentationKey)) {
            emittedDocumentationEvidence.add(documentationKey);
            const location = sourceFile.getLineAndCharacterOfPosition(declaration.getStart(sourceFile));
            documentationEvidence.push({
                symbolId: id,
                filePath: normalizeFile(sourceFile.fileName),
                startLine: location.line + 1,
                startColumn: location.character + 1,
                associationStatus: hasJSDoc(declaration) ? 1 : 2,
                syntaxKind: "JSDoc"
            });
        }
    }
    if (registerSymbolId || !symbolIds.has(symbol)) symbolIds.set(symbol, id);
    return id;
}
function getOrEmitSymbol(symbol, fallbackDeclaration) {
    if (!symbol) return null;
    if ((symbol.flags & ts.SymbolFlags.Alias) !== 0) {
        try { symbol = checker.getAliasedSymbol(symbol); } catch { return null; }
    }
    if (symbolIds.has(symbol)) return symbolIds.get(symbol);
    const declaration = symbol.valueDeclaration ?? symbol.declarations?.[0] ?? fallbackDeclaration;
    if (!declaration) return null;
    return emitSymbol(symbol, declaration);
}

function moduleSymbolFor(sourceFile) {
    const file = path.resolve(sourceFile.fileName);
    if (moduleSymbolIds.has(file)) return moduleSymbolIds.get(file);
    const owned = isProjectOwned(file);
    const normalized = normalizeFile(file);
    const symbolLanguage = [".js", ".jsx", ".mjs", ".cjs"].includes(path.extname(file).toLowerCase())
        ? "JavaScript" : "TypeScript";
    const externalIdentity = isWithin(file, workspaceRoot)
        ? "workspace-external/" + normalizeFile(path.relative(workspaceRoot, file))
        : "typescript-library/" + normalizeFile(path.relative(typeScriptLibraryRoot, file));
    const identity = symbolLanguage + "|module|" + (owned
        ? normalizeFile(path.relative(root, file)) : externalIdentity);
    const id = crypto.createHash("sha256").update(identity).digest("hex").toUpperCase();
    const relativePath = isWithin(file, root) ? normalizeFile(path.relative(root, file)) : normalized;
    if (!emittedSymbols.has(id)) {
        emittedSymbols.add(id);
        symbols.push({
            id, kind: 3, name: path.basename(file, path.extname(file)),
            qualifiedName: "module:" + normalized, containerName: relativePath,
            containerKind: "Module", language: symbolLanguage, projectPath: root,
            owningProjectPath: owned ? root : null, filePath: owned ? normalized : null,
            startLine: 1, startColumn: 1, containingSymbolId: null,
            origin: owned ? (isGeneratedSource(file) ? 2 : 1) : 3,
            isTestCode: isTestSource(file), isPublic: false,
            declarationKind: "SourceFile", visibility: "Unknown", modifiers: [],
            declarationRole: 10, effectiveAccessibility: 9, mutability: 5,
            evidenceResolutionStatus: 1,
            provenance: [{
                analyzerId: "typescript-compiler-api", source: 2, filePath: normalized,
                startLine: 1, startColumn: 1, confidence: 1
            }]
        });
    }
    moduleSymbolIds.set(file, id);
    return id;
}
function resolveModuleSourceFile(specifier) {
    const resolved = ts.resolveModuleName(
        specifier.text,
        specifier.getSourceFile().fileName,
        options,
        host).resolvedModule;
    if (!resolved) return null;
    const resolvedKey = sourceKey(path.resolve(resolved.resolvedFileName));
    return program.getSourceFiles().find(sourceFile => sourceKey(sourceFile.fileName) === resolvedKey) ?? null;
}
function addModuleRelationship(sourceFile, targetSourceFile, kind, node, unresolvedName) {
    const sourceId = moduleSymbolFor(sourceFile);
    const targetId = targetSourceFile ? moduleSymbolFor(targetSourceFile) : null;
    const pos = sourceFile.getLineAndCharacterOfPosition(node.getStart(sourceFile));
    const identity = sourceId + "|" + (targetId ?? unresolvedName) + "|" + kind
        + "|" + normalizeFile(sourceFile.fileName) + "|" + node.getStart(sourceFile);
    relationships.push({
        id: crypto.createHash("sha256").update(identity).digest("hex").toUpperCase(),
        sourceSymbolId: sourceId, targetSymbolId: targetId,
        unresolvedTarget: targetId ? null : unresolvedName, kind,
        resolutionStatus: targetId ? 1 : 3, isTestCode: isTestSource(sourceFile.fileName),
        provenance: [{
            analyzerId: "typescript-compiler-api", source: 2,
            filePath: normalizeFile(sourceFile.fileName),
            startLine: pos.line + 1, startColumn: pos.character + 1, confidence: 1
        }]
    });
}
function addModuleSymbolRelationship(sourceFile, targetSymbol, node, unresolvedName) {
    const sourceId = moduleSymbolFor(sourceFile);
    const targetId = targetSymbol ? getOrEmitSymbol(targetSymbol, node) : null;
    const pos = sourceFile.getLineAndCharacterOfPosition(node.getStart(sourceFile));
    const identity = sourceId + "|" + (targetId ?? unresolvedName) + "|13|"
        + normalizeFile(sourceFile.fileName) + "|" + node.getStart(sourceFile);
    relationships.push({
        id: crypto.createHash("sha256").update(identity).digest("hex").toUpperCase(),
        sourceSymbolId: sourceId, targetSymbolId: targetId,
        unresolvedTarget: targetId ? null : unresolvedName, kind: 13,
        resolutionStatus: targetId ? 1 : 3, isTestCode: isTestSource(sourceFile.fileName),
        provenance: [{
            analyzerId: "typescript-compiler-api", source: 2,
            filePath: normalizeFile(sourceFile.fileName),
            startLine: pos.line + 1, startColumn: pos.character + 1, confidence: 1
        }]
    });
}
function hasExportModifier(node) {
    const modifiers = ts.canHaveModifiers(node) ? ts.getModifiers(node) ?? [] : [];
    return modifiers.some(item => item.kind === ts.SyntaxKind.ExportKeyword
        || item.kind === ts.SyntaxKind.DefaultKeyword);
}
function addModuleImportExportRelationships(sourceFile) {
    moduleSymbolFor(sourceFile);
    for (const statement of sourceFile.statements) {
        if (ts.isImportDeclaration(statement) && ts.isStringLiteral(statement.moduleSpecifier)) {
            addModuleRelationship(sourceFile, resolveModuleSourceFile(statement.moduleSpecifier),
                12, statement, statement.moduleSpecifier.text);
        } else if (ts.isImportEqualsDeclaration(statement)
            && ts.isExternalModuleReference(statement.moduleReference)
            && statement.moduleReference.expression
            && ts.isStringLiteral(statement.moduleReference.expression)) {
            const specifier = statement.moduleReference.expression;
            addModuleRelationship(sourceFile, resolveModuleSourceFile(specifier), 12, statement, specifier.text);
        } else if (ts.isExportDeclaration(statement)) {
            if (statement.moduleSpecifier && ts.isStringLiteral(statement.moduleSpecifier)) {
                addModuleRelationship(sourceFile, resolveModuleSourceFile(statement.moduleSpecifier),
                    13, statement, statement.moduleSpecifier.text);
            } else if (statement.exportClause && ts.isNamedExports(statement.exportClause)) {
                for (const element of statement.exportClause.elements) {
                    const localName = element.propertyName ?? element.name;
                    addModuleSymbolRelationship(sourceFile, checker.getSymbolAtLocation(localName),
                        element, localName.getText(sourceFile));
                }
            }
        } else if (ts.isExportAssignment(statement)) {
            addModuleSymbolRelationship(sourceFile,
                checker.getSymbolAtLocation(statement.expression), statement,
                statement.expression.getText(sourceFile));
        } else if (ts.isVariableStatement(statement) && hasExportModifier(statement)) {
            for (const declaration of statement.declarationList.declarations) {
                if (declaration.name)
                    addModuleSymbolRelationship(sourceFile, checker.getSymbolAtLocation(declaration.name),
                        declaration, declaration.name.getText(sourceFile));
            }
        } else if (hasExportModifier(statement) && statement.name) {
            addModuleSymbolRelationship(sourceFile, checker.getSymbolAtLocation(statement.name),
                statement, statement.name.getText(sourceFile));
        }
    }
    function isNodeGlobal(node) {
        const symbol = checker.getSymbolAtLocation(node);
        return (symbol?.declarations ?? []).some(declaration =>
            normalizeFile(declaration.getSourceFile().fileName)
                .toLowerCase().includes("/node_modules/@types/node/"));
    }
    function isCommonJsExportTarget(expression) {
        if (!ts.isPropertyAccessExpression(expression)) return false;
        if (ts.isIdentifier(expression.expression) && expression.expression.text === "exports")
            return isNodeGlobal(expression.expression);
        if (ts.isIdentifier(expression.expression) && expression.expression.text === "module"
            && expression.name.text === "exports")
            return isNodeGlobal(expression.expression);
        if (ts.isPropertyAccessExpression(expression.expression)
            && ts.isIdentifier(expression.expression.expression)
            && expression.expression.expression.text === "module"
            && expression.expression.name.text === "exports")
            return isNodeGlobal(expression.expression.expression);
        return false;
    }
    function visitModuleExpressions(node) {
        if (ts.isImportTypeNode(node) && ts.isLiteralTypeNode(node.argument)
            && ts.isStringLiteral(node.argument.literal)) {
            const specifier = node.argument.literal;
            addModuleRelationship(sourceFile, resolveModuleSourceFile(specifier), 12, node, specifier.text);
        }
        if (ts.isCallExpression(node)) {
            if (node.expression.kind === ts.SyntaxKind.ImportKeyword
                && node.arguments.length === 1 && ts.isStringLiteral(node.arguments[0])) {
                const specifier = node.arguments[0];
                addModuleRelationship(sourceFile, resolveModuleSourceFile(specifier), 10, node, specifier.text);
            } else if (ts.isIdentifier(node.expression) && node.expression.text === "require"
                && node.arguments.length === 1 && ts.isStringLiteral(node.arguments[0])
                && isNodeGlobal(node.expression)) {
                const specifier = node.arguments[0];
                addModuleRelationship(sourceFile, resolveModuleSourceFile(specifier), 12, node, specifier.text);
            }
        }
        if (ts.isBinaryExpression(node)
            && node.operatorToken.kind === ts.SyntaxKind.EqualsToken
            && isCommonJsExportTarget(node.left)) {
            const target = checker.getSymbolAtLocation(node.right);
            if (target)
                addModuleSymbolRelationship(sourceFile, target, node, node.right.getText(sourceFile));
        }
        ts.forEachChild(node, visitModuleExpressions);
    }
    visitModuleExpressions(sourceFile);
}

function receiverTypeSymbolId(node) {
    if (!ts.isCallExpression(node)
        || (!ts.isPropertyAccessExpression(node.expression)
            && !ts.isElementAccessExpression(node.expression))) return null;

    const receiverExpression = node.expression.expression;
    const receiverType = checker.getTypeAtLocation(receiverExpression);
    const unsupportedFlags = ts.TypeFlags.Any | ts.TypeFlags.Unknown | ts.TypeFlags.Never
        | ts.TypeFlags.TypeParameter | ts.TypeFlags.StringLike | ts.TypeFlags.NumberLike
        | ts.TypeFlags.BooleanLike | ts.TypeFlags.ESSymbolLike | ts.TypeFlags.BigIntLike
        | ts.TypeFlags.Null | ts.TypeFlags.Undefined | ts.TypeFlags.Void
        | ts.TypeFlags.Union | ts.TypeFlags.Intersection;
    if ((receiverType.flags & unsupportedFlags) !== 0) return null;

    const receiverSymbol = receiverType.aliasSymbol ?? receiverType.getSymbol();
    if (!receiverSymbol) return null;
    const declaration = receiverSymbol.valueDeclaration ?? receiverSymbol.declarations?.[0];
    if (!declaration || ![
        ts.SyntaxKind.ClassDeclaration,
        ts.SyntaxKind.ClassExpression,
        ts.SyntaxKind.InterfaceDeclaration,
        ts.SyntaxKind.TypeAliasDeclaration,
        ts.SyntaxKind.EnumDeclaration
    ].includes(declaration.kind)) return null;

    return getOrEmitSymbol(receiverSymbol, declaration);
}

function unavailableTypeIdentity() {
    return {
        kind: 0,
        genericArity: 0,
        typeArguments: [],
        arrayRank: 0,
        resolutionStatus: 0
    };
}
function semanticTypeIdentity(type, activeTypes = new Set()) {
    if (!type || activeTypes.has(type)) return unavailableTypeIdentity();
    const active = new Set(activeTypes);
    active.add(type);

    if ((type.flags & ts.TypeFlags.TypeParameter) !== 0) {
        const parameterSymbol = type.symbol;
        const declaration = parameterSymbol?.declarations?.find(ts.isTypeParameterDeclaration);
        if (!declaration) return unavailableTypeIdentity();
        const owner = declaration.parent;
        const ownerName = "name" in owner ? owner.name : undefined;
        const ownerSymbol = ownerName ? checker.getSymbolAtLocation(ownerName) : null;
        const ownerIdentity = ownerSymbol
            ? qualifiedName(ownerSymbol)
            : normalizeFile(declaration.getSourceFile().fileName) + ":" + owner.pos;
        const parameters = "typeParameters" in owner ? owner.typeParameters ?? [] : [];
        const parameterIndex = parameters.indexOf(declaration);
        if (parameterIndex < 0) return unavailableTypeIdentity();
        return {
            kind: 2,
            definitionName: parameterSymbol.getName(),
            genericArity: 0,
            typeArguments: [],
            symbolIdentity: ownerIdentity + "#type-parameter:" + parameterIndex,
            arrayRank: 0,
            resolutionStatus: 3
        };
    }

    const baseType = checker.getBaseTypeOfLiteralType(type);
    if ((baseType.flags & ts.TypeFlags.StringLike) !== 0
        || (baseType.flags & ts.TypeFlags.NumberLike) !== 0
        || (baseType.flags & ts.TypeFlags.BooleanLike) !== 0
        || (baseType.flags & ts.TypeFlags.BigIntLike) !== 0
        || (baseType.flags & ts.TypeFlags.ESSymbolLike) !== 0) {
        const intrinsicName = (baseType.flags & ts.TypeFlags.StringLike) !== 0 ? "string"
            : (baseType.flags & ts.TypeFlags.NumberLike) !== 0 ? "number"
            : (baseType.flags & ts.TypeFlags.BooleanLike) !== 0 ? "boolean"
            : (baseType.flags & ts.TypeFlags.BigIntLike) !== 0 ? "bigint" : "symbol";
        return {
            kind: 1,
            definitionName: "typescript." + intrinsicName,
            genericArity: 0,
            typeArguments: [],
            arrayRank: 0,
            resolutionStatus: 3
        };
    }

    const unsupportedFlags = ts.TypeFlags.Any | ts.TypeFlags.Unknown | ts.TypeFlags.Never
        | ts.TypeFlags.Null | ts.TypeFlags.Undefined | ts.TypeFlags.Void
        | ts.TypeFlags.Union | ts.TypeFlags.Intersection | ts.TypeFlags.ESSymbol
        | ts.TypeFlags.NonPrimitive;
    if ((type.flags & unsupportedFlags) !== 0) return unavailableTypeIdentity();

    const isArray = checker.isArrayType(type);
    const isReference = (type.objectFlags & ts.ObjectFlags.Reference) !== 0;
    const referenceType = isReference ? type : null;
    const aliasSymbol = type.aliasSymbol ?? null;
    const referenceSymbol = referenceType?.target?.symbol ?? null;
    const definitionSymbol = aliasSymbol ?? referenceSymbol ?? type.getSymbol();
    if (!definitionSymbol) return unavailableTypeIdentity();

    const declarations = definitionSymbol.declarations ?? [];
    const definitionDeclaration = declarations.find(declaration =>
        ts.isClassDeclaration(declaration)
        || ts.isClassExpression(declaration)
        || ts.isInterfaceDeclaration(declaration)
        || ts.isTypeAliasDeclaration(declaration)
        || ts.isEnumDeclaration(declaration));
    if (!definitionDeclaration) return unavailableTypeIdentity();

    const genericArity = declarations.reduce((maximum, declaration) => {
        if (ts.isClassDeclaration(declaration) || ts.isClassExpression(declaration)
            || ts.isInterfaceDeclaration(declaration) || ts.isTypeAliasDeclaration(declaration)) {
            return Math.max(maximum, declaration.typeParameters?.length ?? 0);
        }
        return maximum;
    }, 0);
    let typeArguments = [];
    if (isReference) {
        // The compiler may expose trailing internal slots on a constructed reference.
        // Only arguments corresponding to declared generic parameters are part of the
        // source-level constructed type identity; preserve missing arguments as incomplete.
        typeArguments = checker.getTypeArguments(referenceType).slice(0, genericArity);
    } else if (aliasSymbol && type.aliasTypeArguments) {
        typeArguments = [...type.aliasTypeArguments];
    }

    const projectedArguments = typeArguments.map(argument => semanticTypeIdentity(argument, active));
    const argumentsResolved = projectedArguments.every(argument => argument.resolutionStatus === 3);
    const arityMatches = projectedArguments.length === genericArity;
    const resolved = argumentsResolved && arityMatches;

    return {
        kind: isArray ? 3 : 1,
        definitionName: qualifiedName(definitionSymbol),
        genericArity,
        typeArguments: projectedArguments,
        arrayRank: isArray ? 1 : 0,
        resolutionStatus: resolved ? 3 : 0
    };
}
function receiverTypeIdentity(node) {
    if (!ts.isCallExpression(node)
        || (!ts.isPropertyAccessExpression(node.expression)
            && !ts.isElementAccessExpression(node.expression))) return null;
    return semanticTypeIdentity(checker.getTypeAtLocation(node.expression.expression));
}
function addRelationship(sourceSymbol, targetSymbol, kind, node, sourceFile, receiverTypeId = null, targetTypeIdentity = null, receiverIdentity = null) {
    const sourceId = getOrEmitSymbol(sourceSymbol, node);
    if (!sourceId) return;
    const targetId = getOrEmitSymbol(targetSymbol, node);
    const pos = sourceFile.getLineAndCharacterOfPosition(node.getStart(sourceFile));
    const targetName = targetSymbol ? qualifiedName(targetSymbol) : node.getText(sourceFile);
    const identity = sourceId + "|" + (targetId ?? targetName) + "|" + kind + "|" + normalizeFile(sourceFile.fileName) + "|" + node.getStart(sourceFile);
    relationships.push({
        id: crypto.createHash("sha256").update(identity).digest("hex").toUpperCase(),
        sourceSymbolId: sourceId,
        targetSymbolId: targetId,
        unresolvedTarget: targetId ? null : targetName,
        kind,
        resolutionStatus: targetId ? 1 : 3,
        receiverTypeSymbolId: receiverTypeId,
        targetTypeIdentity,
        receiverTypeIdentity: receiverIdentity,
        isTestCode: isTestSource(sourceFile.fileName),
        provenance: [{
            analyzerId: "typescript-compiler-api", source: 2,
            filePath: normalizeFile(sourceFile.fileName),
            startLine: pos.line + 1, startColumn: pos.character + 1, confidence: 1
        }]
    });
}
function enclosingSymbol(node) {
    for (let current = node.parent; current; current = current.parent) {
        if ((ts.isClassDeclaration(current) || ts.isInterfaceDeclaration(current)
            || ts.isFunctionDeclaration(current) || ts.isMethodDeclaration(current)
            || ts.isConstructorDeclaration(current) || ts.isPropertyDeclaration(current)
            || ts.isMethodSignature(current)) && current.name) {
            const symbol = declarationSymbol(current);
            if (symbol) return symbol;
        }
    }
    return null;
}
function visit(sourceFile) {
    function collect(node) {
        const expressionDeclaration = ts.isClassExpression(node) || ts.isFunctionExpression(node)
            || ts.isArrowFunction(node) || ts.isPropertyAssignment(node);
        if (symbolKind(node) !== 0 && (node.name || expressionDeclaration)) {
            const symbol = declarationSymbol(node);
            if (symbol) emitSymbol(symbol, node, !expressionDeclaration || !symbolIds.has(symbol));
        }
        ts.forEachChild(node, collect);
    }
    collect(sourceFile);

    function relationshipsVisitor(node) {
        if (ts.isClassDeclaration(node) || ts.isInterfaceDeclaration(node)) {
            const source = declarationSymbol(node);
            if (source && node.heritageClauses) {
                for (const clause of node.heritageClauses) {
                    const kind = clause.token === ts.SyntaxKind.ImplementsKeyword ? 3 : 2;
                    for (const type of clause.types) {
                        const target = checker.getSymbolAtLocation(type.expression);
                        addRelationship(source, target, kind, type, sourceFile, null,
                            semanticTypeIdentity(checker.getTypeAtLocation(type)));
                    }
                }
            }
        }
        if (ts.isCallExpression(node) || ts.isNewExpression(node)) {
            const source = enclosingSymbol(node);
            const signature = checker.getResolvedSignature(node);
            const declaration = signature?.getDeclaration();
            const target = declaration?.name ? checker.getSymbolAtLocation(declaration.name)
                : declaration ? checker.getSymbolAtLocation(declaration) : null;
            if (source) addRelationship(source, target, 4, node, sourceFile,
                receiverTypeSymbolId(node), null, receiverTypeIdentity(node));
        }
        ts.forEachChild(node, relationshipsVisitor);
    }
    relationshipsVisitor(sourceFile);
    addModuleImportExportRelationships(sourceFile);
}
for (const sourceFile of program.getSourceFiles()) {
    const file = path.resolve(sourceFile.fileName);
    if (!isProjectOwned(file) || !sourceRootSet.has(sourceKey(file))
        || !languageExtensions.has(path.extname(file).toLowerCase()))
        continue;
    visit(sourceFile);
}


const serverApiEndpoints = [];
const apiClientRequests = [];
const messageIntegrations = [];
function importsFor(sourceFile) {
    const bindings = new Map();
    for (const statement of sourceFile.statements) {
        if (!ts.isImportDeclaration(statement) || !ts.isStringLiteral(statement.moduleSpecifier)) continue;
        const clause = statement.importClause;
        if (clause?.name) bindings.set(clause.name.text, { imported: "default", moduleName: statement.moduleSpecifier.text });
        if (clause?.namedBindings && ts.isNamedImports(clause.namedBindings)) {
            for (const element of clause.namedBindings.elements)
                bindings.set(element.name.text, { imported: element.propertyName?.text ?? element.name.text, moduleName: statement.moduleSpecifier.text });
        }
        if (clause?.namedBindings && ts.isNamespaceImport(clause.namedBindings))
            bindings.set(clause.namedBindings.name.text, { imported: "*", moduleName: statement.moduleSpecifier.text });
    }
    return bindings;
}
function isBoundImport(sourceFile, localName, modules, importedNames = null) {
    const binding = importsFor(sourceFile).get(localName);
    if (!binding || !modules.includes(binding.moduleName)
        || (importedNames && !importedNames.includes(binding.imported))) return false;
    const local = sourceFile.locals?.get(localName);
    if (!local) return false;
    let resolved = local;
    if ((local.flags & ts.SymbolFlags.Alias) !== 0) {
        try { resolved = checker.getAliasedSymbol(local); } catch { return false; }
    }
    return (resolved.declarations ?? []).some(declaration =>
        isProjectOwned(declaration.getSourceFile().fileName) === false
        && declaration.getSourceFile().fileName.includes("node_modules"));
}
function decoratorsOf(node) {
    return ts.canHaveDecorators(node) ? ts.getDecorators(node) ?? [] : [];
}
function staticExpression(expression) {
    if (!expression) return { value: "", status: 1 };
    if (ts.isStringLiteral(expression) || ts.isNoSubstitutionTemplateLiteral(expression))
        return { value: expression.text, status: 1 };
    if (ts.isTemplateExpression(expression))
        return { value: expression.getText(), status: 2 };
    return { value: expression.getText(), status: 3 };
}
function sourceLocation(sourceFile, node) {
    const pos = sourceFile.getLineAndCharacterOfPosition(node.getStart(sourceFile));
    return { line: pos.line + 1, column: pos.character + 1 };
}
function handlerName(node, sourceFile) {
    for (let current = node.parent; current; current = current.parent) {
        if ((ts.isMethodDeclaration(current) || ts.isFunctionDeclaration(current)) && current.name)
            return current.name.getText(sourceFile);
    }
    return "<anonymous>";
}
function addNestEvidence(sourceFile) {
    const imports = importsFor(sourceFile);
    const nestCommon = new Set(["@nestjs/common"]);
    const nestMicroservices = new Set(["@nestjs/microservices"]);
    function importedDecorator(decorator, expectedModules, names) {
        let expression = decorator.expression;
        if (ts.isCallExpression(expression)) expression = expression.expression;
        if (!ts.isIdentifier(expression)) return null;
        const binding = imports.get(expression.text);
        if (!binding || !expectedModules.has(binding.moduleName) || !names.includes(binding.imported)) return null;
        const symbol = checker.getSymbolAtLocation(expression);
        if (!symbol) return null;
        let resolved = symbol;
        if ((symbol.flags & ts.SymbolFlags.Alias) !== 0) {
            try { resolved = checker.getAliasedSymbol(symbol); } catch { return null; }
        }
        if (!(resolved.declarations ?? []).some(item => item.getSourceFile().fileName.includes("node_modules")))
            return null;
        return binding.imported;
    }
    function visit(node) {
        if (ts.isClassDeclaration(node) && node.name) {
            const controllerDecorator = decoratorsOf(node).find(item =>
                importedDecorator(item, nestCommon, ["Controller"]) === "Controller");
            const prefix = controllerDecorator && ts.isCallExpression(controllerDecorator.expression)
                ? staticExpression(controllerDecorator.expression.arguments[0])
                : { value: "", status: 1 };
            if (!controllerDecorator) { ts.forEachChild(node, visit); return; }
            for (const member of node.members) {
                if (!ts.isMethodDeclaration(member) || !member.name) continue;
                const routeDecorators = decoratorsOf(member).map(item => ({
                    decorator: item,
                    name: importedDecorator(item, nestCommon, ["Get", "Post", "Put", "Patch", "Delete", "Options", "Head", "All"])
                })).filter(item => item.name);
                const messageDecorators = decoratorsOf(member).map(item => ({
                    decorator: item,
                    name: importedDecorator(item, nestMicroservices, ["MessagePattern", "EventPattern"])
                })).filter(item => item.name);
                for (const routeDecorator of routeDecorators) {
                    const route = ts.isCallExpression(routeDecorator.decorator.expression)
                        ? staticExpression(routeDecorator.decorator.expression.arguments[0])
                        : { value: "", status: 1 };
                    const fullRoute = combine(prefix.value, route.value);
                    const status = prefix.status === 3 || route.status === 3 ? 3
                        : prefix.status === 2 || route.status === 2 ? 2 : 1;
                    const location = sourceLocation(sourceFile, member);
                    const handlerIdentity = node.name.getText(sourceFile) + "." + member.name.getText(sourceFile);
                    const identity = normalizeFile(sourceFile.fileName) + "|endpoint|" + member.getStart(sourceFile)
                        + "|" + routeDecorator.name + "|" + fullRoute;
                    serverApiEndpoints.push({
                        evidenceId: crypto.createHash("sha256").update(identity).digest("hex").toUpperCase(),
                        language, framework: "NestJS", providerId: "typescript-semantic-nestjs",
                        modulePath: root, sourceFile: path.resolve(sourceFile.fileName),
                        startLine: location.line, startColumn: location.column, handlerIdentity,
                        httpMethods: [routeDecorator.name === "All" ? "*" : routeDecorator.name.toUpperCase()],
                        routeTemplate: fullRoute, resolutionStatus: status,
                        routeCompositionEvidence: ["NestJS decorator symbols resolved through the compiler TypeChecker."],
                        declarationEvidence: member.getText(sourceFile)
                    });
                }
                for (const messageDecorator of messageDecorators) {
                    const expression = messageDecorator.decorator.expression;
                    const destination = ts.isCallExpression(expression) && expression.arguments[0]
                        ? staticExpression(expression.arguments[0])
                        : { value: "", status: 3 };
                    const location = sourceLocation(sourceFile, member);
                    const identity = normalizeFile(sourceFile.fileName) + "|message|" + member.getStart(sourceFile)
                        + "|" + messageDecorator.name;
                    messageIntegrations.push({
                        evidenceId: crypto.createHash("sha256").update(identity).digest("hex").toUpperCase(),
                        language, framework: "NestJS", providerId: "typescript-semantic-nestjs-messaging",
                        modulePath: root, sourceFile: path.resolve(sourceFile.fileName),
                        startLine: location.line, startColumn: location.column,
                        operation: 1, messageTypeIdentity: null, messageTypeExpression: null,
                        destinationKind: 0, destinationIdentity: destination.status === 1 ? destination.value : null,
                        destinationExpression: destination.value, handlerIdentity: node.name.getText(sourceFile) + "." + member.name.getText(sourceFile),
                        resolutionStatus: destination.status === 1 ? 0 : destination.status === 2 ? 1 : 2,
                        resolutionEvidence: ["NestJS message decorator symbol resolved through the compiler TypeChecker."],
                        declarationEvidence: member.getText(sourceFile)
                    });
                }
            }
        }
        ts.forEachChild(node, visit);
    }
    visit(sourceFile);
}
function fetchMethod(call, expression) {
    if (!expression) {
        let type;
        try { type = checker.getTypeAtLocation(call.arguments[0]); } catch { return { value: null, status: 2 }; }
        const isString = candidate => (candidate.flags & ts.TypeFlags.StringLike) !== 0;
        const definitelyString = isString(type)
            || (type.isUnion?.() === true && type.types.every(isString));
        return definitelyString ? { value: "GET", status: 1 } : { value: null, status: 2 };
    }

    if (!ts.isObjectLiteralExpression(expression))
        return { value: null, status: 2 };

    if (expression.properties.some(property =>
        ts.isSpreadAssignment(property)
        || (property.name && ts.isComputedPropertyName(property.name))))
        return { value: null, status: 2 };

    const methodMember = expression.properties.find(property =>
        property.name
        && (ts.isIdentifier(property.name)
            || ts.isStringLiteral(property.name)
            || ts.isNoSubstitutionTemplateLiteral(property.name))
        && property.name.text === "method");
    if (!methodMember)
        return { value: "GET", status: 1 };
    if (!ts.isPropertyAssignment(methodMember))
        return { value: null, status: 2 };

    const method = staticExpression(methodMember.initializer);
    return method.status === 1
        ? { value: method.value.toUpperCase(), status: 1 }
        : { value: null, status: 2 };
}

function addApiClientEvidence(sourceFile) {
    const imports = importsFor(sourceFile);
    const methods = new Map([["get","GET"],["post","POST"],["put","PUT"],["patch","PATCH"],["delete","DELETE"],["head","HEAD"],["options","OPTIONS"]]);
    function visit(node) {
        if (ts.isCallExpression(node)) {
            let framework = null, providerId = null, method = null, methodStatus = 1, uri = null, bound = false;
            if (ts.isIdentifier(node.expression)) {
                const binding = imports.get(node.expression.text);
                if (binding && ["node-fetch", "undici", "cross-fetch"].includes(binding.moduleName)
                    && binding.imported === "default" && node.arguments.length > 0) {
                    bound = isBoundImport(sourceFile, node.expression.text, [binding.moduleName]);
                    framework = "Fetch API"; providerId = "typescript-semantic-fetch";
                    const resolvedMethod = fetchMethod(node, node.arguments[1]);
                    method = resolvedMethod.value;
                    methodStatus = resolvedMethod.status;
                    uri = node.arguments[0];
                }
            } else if (ts.isPropertyAccessExpression(node.expression)
                && ts.isIdentifier(node.expression.expression)) {
                const receiver = node.expression.expression.text;
                const binding = imports.get(receiver);
                if (binding?.moduleName === "axios" && node.arguments.length > 0
                    && methods.has(node.expression.name.text.toLowerCase())) {
                    bound = isBoundImport(sourceFile, receiver, ["axios"]);
                    framework = "Axios"; providerId = "typescript-semantic-axios";
                    method = methods.get(node.expression.name.text.toLowerCase()); uri = node.arguments[0];
                }
            }
            if (bound && framework && uri) {
                const target = staticExpression(uri);
                const location = sourceLocation(sourceFile, node);
                const identity = normalizeFile(sourceFile.fileName) + "|client|" + node.getStart(sourceFile);
                apiClientRequests.push({
                    evidenceId: crypto.createHash("sha256").update(identity).digest("hex").toUpperCase(),
                    language, framework, providerId, modulePath: root,
                    sourceFile: path.resolve(sourceFile.fileName),
                    startLine: location.line, startColumn: location.column,
                    callerIdentity: handlerName(node, sourceFile),
                    httpMethod: method, requestUriExpression: target.value,
                    baseAddressExpression: null,
                    resolutionStatus: target.status === 3 ? 2
                        : target.status === 2 || methodStatus !== 1 ? 1 : 0,
                    resolutionEvidence: [
                        "HTTP client function/method import resolved through the compiler TypeChecker.",
                        framework === "Fetch API"
                            ? methodStatus === 1 ? "Fetch request method was statically determined." : "Fetch request method could not be statically determined."
                            : "HTTP method is established by the resolved Axios method."
                    ],
                    declarationEvidence: node.getText(sourceFile)
                });
            }
        }
        ts.forEachChild(node, visit);
    }
    visit(sourceFile);
}
function typeComesFromPackage(expression, packageName) {
    try {
        const type = checker.getTypeAtLocation(expression);
        const symbol = type.aliasSymbol ?? type.getSymbol();
        return (symbol?.declarations ?? []).some(declaration =>
            declaration.getSourceFile().fileName.includes("node_modules")
            && declaration.getSourceFile().fileName.includes(packageName));
    } catch { return false; }
}
function addMessagingEvidence(sourceFile) {
    function visit(node) {
        if (ts.isCallExpression(node) && ts.isPropertyAccessExpression(node.expression)) {
            const receiver = node.expression.expression;
            const method = node.expression.name.text;
            let operation = null, destinationKind = 0, destinationExpression = null, framework = null;
            if (typeComesFromPackage(receiver, "kafkajs")) {
                framework = "KafkaJS";
                if (method === "send") { operation = 0; destinationKind = 1; destinationExpression = node.arguments[0] && getObjectProperty(node.arguments[0], "topic"); }
                if (method === "subscribe") { operation = 1; destinationKind = 1; destinationExpression = node.arguments[0] && getObjectProperty(node.arguments[0], "topic"); }
            } else if (typeComesFromPackage(receiver, "amqplib")) {
                framework = "AMQP";
                if (method === "publish") { operation = 0; destinationKind = 3; destinationExpression = node.arguments[0]; }
                if (method === "sendToQueue") { operation = 2; destinationKind = 2; destinationExpression = node.arguments[0]; }
                if (method === "consume") { operation = 1; destinationKind = 2; destinationExpression = node.arguments[0]; }
            }
            if (operation !== null) {
                const destination = destinationExpression
                    ? staticExpression(destinationExpression)
                    : { value: "", status: 3 };
                const location = sourceLocation(sourceFile, node);
                const identity = normalizeFile(sourceFile.fileName) + "|message|" + node.getStart(sourceFile);
                messageIntegrations.push({
                    evidenceId: crypto.createHash("sha256").update(identity).digest("hex").toUpperCase(),
                    language, framework, providerId: "typescript-semantic-" + framework.toLowerCase(),
                    modulePath: root, sourceFile: path.resolve(sourceFile.fileName),
                    startLine: location.line, startColumn: location.column,
                    operation, messageTypeIdentity: null, messageTypeExpression: null,
                    destinationKind, destinationIdentity: destination.status === 1 ? destination.value : null,
                    destinationExpression: destination.value, handlerIdentity: handlerName(node, sourceFile),
                    resolutionStatus: destination.status === 1 ? 0 : destination.status === 2 ? 1 : 2,
                    resolutionEvidence: ["Receiver method type resolved to the declared broker client package through the compiler TypeChecker."],
                    declarationEvidence: node.getText(sourceFile)
                });
            }
        }
        ts.forEachChild(node, visit);
    }
    visit(sourceFile);
}

for (const sourceFile of program.getSourceFiles()) {
    const file = path.resolve(sourceFile.fileName);
    if (!isProjectOwned(file) || !sourceRootSet.has(sourceKey(file))
        || !languageExtensions.has(path.extname(file).toLowerCase())) continue;
    addNestEvidence(sourceFile);
    addApiClientEvidence(sourceFile);
    addMessagingEvidence(sourceFile);
}

function mapDiagnostic(diagnostic) {
    const location = diagnostic.file && diagnostic.start != null
        ? diagnostic.file.getLineAndCharacterOfPosition(diagnostic.start) : null;
    return {
        code: "TS" + diagnostic.code,
        component: "typescript-compiler-api",
        language,
        engineId: "typescript-compiler-api",
        severity: diagnostic.category === ts.DiagnosticCategory.Error ? "Error"
            : diagnostic.category === ts.DiagnosticCategory.Warning ? "Warning" : "Info",
        line: location ? location.line + 1 : null,
        column: location ? location.character + 1 : null,
        message: ts.flattenDiagnosticMessageText(diagnostic.messageText, "\n"),
        target: diagnostic.file?.fileName ?? root,
        affectsCoverage: diagnostic.category === ts.DiagnosticCategory.Error
    };
}
if (eligibleRootNames.length === 0) {
    diagnostics.push({
        code: 90008,
        category: ts.DiagnosticCategory.Warning,
        messageText: "No compiler-selected source files belong to the requested production/test source scope."
    });
}
const mappedDiagnostics = diagnostics.map(mapDiagnostic);
const hasErrors = diagnostics.some(item => item.category === ts.DiagnosticCategory.Error);
const configMissing = !configPath;
const noSelectedSourceScope = eligibleRootNames.length === 0 && !hasErrors;
const elapsed = Date.now() - started;
const result = {
    runId: crypto.randomUUID().replaceAll("-", ""),
    language,
    engineId: "typescript-compiler-api",
    engineVersion: ts.version,
    projectPath: root,
    targetName: input.targetName ?? null,
    sourceSetNames: input.sourceSetNames ?? [],
    status: noSelectedSourceScope ? 0 : hasErrors || configMissing ? 3 : 2,
    startedAtUtc,
    completedAtUtc: new Date().toISOString(),
    analyzedFileCount: eligibleRootNames.length,
    skippedFileCount: Math.max(0, sourceFiles.length - rootNames.length)
        + rootNames.length - eligibleRootNames.length,
    capabilities: noSelectedSourceScope ? [] : [...capabilities, "server-api-endpoints", "api-client-requests", "message-integrations"],
    symbols,
    documentationEvidence,
    relationships,
    serverApiEndpoints,
    apiClientRequests,
    messageIntegrations,
    diagnostics: mappedDiagnostics
};
process.stdout.write(JSON.stringify(result));

async function readInput() {
    const chunks = [];
    let length = 0;
    for await (const chunk of process.stdin) {
        length += chunk.length;
        if (length > 16_777_216) throw new Error("Worker input exceeded its hard limit.");
        chunks.push(chunk);
    }
    return JSON.parse(Buffer.concat(chunks).toString("utf8"));
}