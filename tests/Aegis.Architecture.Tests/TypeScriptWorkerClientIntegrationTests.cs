using Aegis.Architecture.Analysis.Semantics;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class TypeScriptWorkerClientIntegrationTests
{
    [Fact]
    public async Task Compiler_worker_resolves_symbols_calls_api_and_messaging_evidence()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var sourceRoot = Path.Combine(root, "src");
        Directory.CreateDirectory(sourceRoot);
        WritePackage(root, "@nestjs/common", """
            export declare function Controller(path?: string): ClassDecorator;
            export declare function Get(path?: string): MethodDecorator;
            export declare function Post(path?: string): MethodDecorator;
            """);
        WritePackage(root, "@nestjs/microservices", """
            export declare function MessagePattern(pattern: string): MethodDecorator;
            """);
        WritePackage(root, "axios", """
            declare const axios: { get(url: string): Promise<unknown> };
            export default axios;
            """);
        WritePackage(root, "kafkajs", """
            export interface Producer { send(input: { topic: string; messages: unknown[] }): Promise<void>; }
            export interface Consumer { subscribe(input: { topic: string }): Promise<void>; }
            export class Kafka {
                producer(): Producer;
                consumer(): Consumer;
            }
            """);
        WritePackage(root, "node-fetch", """
            declare function fetch(url: string, init?: { method?: string }): Promise<unknown>;
            export default fetch;
            """);
        WritePackage(root, "amqplib", """
            export interface Channel {
                publish(exchange: string, routingKey: string, content: unknown): boolean;
                sendToQueue(queue: string, content: unknown): boolean;
                consume(queue: string, callback: (message: unknown) => void): unknown;
            }
            """);
        WritePackage(root, "@types/node", """
            declare function require(id: string): any;
            declare var exports: any;
            declare var module: { exports: any };
            """);

        var configPath = Path.Combine(root, "tsconfig.json");
        var packagePath = Path.Combine(root, "package.json");
        var sourcePath = Path.Combine(sourceRoot, "heroes.controller.ts");
        var contractsPath = Path.Combine(sourceRoot, "contracts.ts");
        var reexportsPath = Path.Combine(sourceRoot, "contracts-reexport.ts");
        var generatedSourcePath = Path.Combine(sourceRoot, "heroes.generated.ts");
        var generatedDirectory = Path.Combine(sourceRoot, "generated");
        Directory.CreateDirectory(generatedDirectory);
        var generatedDirectorySourcePath = Path.Combine(generatedDirectory, "automatic.ts");
        var testSourcePath = Path.Combine(sourceRoot, "heroes.test.ts");
        await File.WriteAllTextAsync(generatedSourcePath, "export class GeneratedHeroMapper {}");
        await File.WriteAllTextAsync(generatedDirectorySourcePath, "export class GeneratedDirectoryMapper {}");
        await File.WriteAllTextAsync(testSourcePath, "export class HeroTestFixture {}");
        await File.WriteAllTextAsync(contractsPath, """
            export interface SharedHero { id: string; }
            export const createSharedHero = (): SharedHero => ({ id: "shared" });
            export const SharedHeroModel = class { id = "shared"; };
            """);
        await File.WriteAllTextAsync(reexportsPath, """
            export { SharedHero } from "./contracts";
            """);
        await File.WriteAllTextAsync(packagePath, """
            {
              "name": "semantic-fixture",
              "dependencies": {
                "@nestjs/common": "1.0.0",
                "@nestjs/microservices": "1.0.0",
                "axios": "1.0.0",
                "kafkajs": "1.0.0",
                "node-fetch": "1.0.0",
                "amqplib": "1.0.0",
                "@types/node": "1.0.0"
              }
            }
            """);
        await File.WriteAllTextAsync(configPath, """
            {
              "compilerOptions": {
                "strict": true,
                "experimentalDecorators": true,
                "target": "ES2022",
                "module": "commonjs",
                "moduleResolution": "node",
                "typeRoots": ["./node_modules/@types"],
                "types": ["node"],
                "skipLibCheck": true
              },
              "include": ["src/**/*.ts"]
            }
            """);
        await File.WriteAllTextAsync(sourcePath, """
            import { Controller, Get, Post } from "@nestjs/common";
            import { MessagePattern } from "@nestjs/microservices";
            import axios from "axios";
            import { Kafka } from "kafkajs";
            import fetch from "node-fetch";
            import type { SharedHero } from "./contracts";
            import contracts = require("./contracts");
            import { Channel } from "amqplib";

            interface HeroContract {
                run(): void;
            }

            interface HeroRepository {
                findById(id: string): void;
            }

            export function loadHero(repository: HeroRepository): void {
                repository.findById("hero");
                repository.findById("hero-2");
            }

            /** Public controller API documentation. */
            @Controller("/heroes")
            export class HeroesController implements HeroContract {
                /** Handles the public request operation. */
                @Get(":id")
                @Post("create")
                @MessagePattern("heroes.created")
                run(): void {
                    this.helper();
                }

                private helper(): void {}
            }

            namespace InternalNamespace {
                export function HiddenApi(): void {}
            }

            export namespace PublicNamespace {
                export function PublicApi(): void {}
            }

            export const sharedHero: SharedHero | null = null;
            export const sharedHeroFromImportEquals: contracts.SharedHero | null = null;
            const commonJsContracts = require("./contracts");
            export const commonJsHero = commonJsContracts.createSharedHero();
            exports.commonJsHero = commonJsHero;
            module.exports = commonJsHero;

            export async function loadContracts(): Promise<unknown> {
                return import("./contracts");
            }

            export async function browseHeroes(): Promise<unknown> {
                return axios.get("/heroes");
            }

            const kafka = new Kafka();
            const producer = kafka.producer();
            producer.send({ topic: "heroes", messages: [] });
            const consumer = kafka.consumer();
            consumer.subscribe({ topic: "heroes" });
            fetch("/heroes", { method: "POST" });
            const dynamicMethod: string = "PATCH";
            fetch("/heroes/dynamic", { method: dynamicMethod });
            const channel: Channel = {} as Channel;
            channel.publish("events", "hero.created", {});
            channel.sendToQueue("jobs", {});
            channel.consume("jobs", () => {});
            """);

        try
        {
            var workerPath = Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory,
                "..", "..", "..", "..", "..",
                "sources", "Aegis.Architecture", "Evaluators", "FrontEnd",
                "typescript-semantic-worker.mjs"));
            var options = new TypeScriptWorkerOptions
            {
                NodeExecutablePath = Environment.GetEnvironmentVariable("AEGIS_NODE_EXECUTABLE") ?? "node",
                WorkerPath = workerPath,
                RequestTimeout = TimeSpan.FromSeconds(60),
                MaxRequestBytes = 1_048_576,
                MaxResponseBytes = 16_777_216
            };
            var client = new TypeScriptWorkerClient(
                new StaticOptionsMonitor<TypeScriptWorkerOptions>(options),
                NullLogger<TypeScriptWorkerClient>.Instance);
            client.IsConfigured.Should().BeTrue();

            var request = new SemanticAnalysisRequest
            {
                Language = "TypeScript",
                ProjectPath = root,
                WorkspaceRoot = root,
                ModuleName = "semantic-fixture",
                SourceFiles = [sourcePath, contractsPath, reexportsPath, generatedSourcePath, generatedDirectorySourcePath, testSourcePath],
                SourceRoots = [root],
                IncludeGeneratedCode = false,
                IncludeTestCode = false,
                TargetName = "tsconfig.json",
                SourceSetNames = ["project"],
                ProviderOptions = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["typescript.configPath"] = configPath
                }
            };

            var run = await client.AnalyzeAsync(request);

            run.Status.Should().Be(SemanticAnalysisStatus.Completed,
                because: string.Join(Environment.NewLine, run.Diagnostics.Select(item => item.Message)));
            run.Capabilities.Should().Contain(
                ["symbols", "relationships", "compiler-diagnostics", "server-api-endpoints",
                    "api-client-requests", "message-integrations", "documentation-evidence"]);
            run.AnalyzedFileCount.Should().Be(3);
            run.SkippedFileCount.Should().Be(3);
            var controllerSymbol = run.Symbols.Should().ContainSingle(symbol =>
                symbol.Name == "HeroesController").Which;
            controllerSymbol.DeclarationRole.Should().Be(SemanticDeclarationRole.Class);
            controllerSymbol.EffectiveAccessibility.Should().Be(SemanticAccessibility.Public);
            controllerSymbol.Mutability.Should().Be(SemanticMutability.NotApplicable);
            controllerSymbol.EvidenceResolutionStatus.Should().Be(SemanticEvidenceResolutionStatus.Resolved);
            var internalNamespace = run.Symbols.Should().ContainSingle(symbol =>
                symbol.Name == "InternalNamespace").Which;
            internalNamespace.DeclarationRole.Should().Be(SemanticDeclarationRole.Module);
            internalNamespace.EffectiveAccessibility.Should().Be(SemanticAccessibility.Module);
            var hiddenApi = run.Symbols.Should().ContainSingle(symbol => symbol.Name == "HiddenApi").Which;
            hiddenApi.ContainingSymbolId.Should().Be(internalNamespace.Id);
            var publicNamespace = run.Symbols.Should().ContainSingle(symbol =>
                symbol.Name == "PublicNamespace").Which;
            publicNamespace.EffectiveAccessibility.Should().Be(SemanticAccessibility.Public);
            var publicApi = run.Symbols.Should().ContainSingle(symbol => symbol.Name == "PublicApi").Which;
            publicApi.ContainingSymbolId.Should().Be(publicNamespace.Id);
            run.DocumentationEvidence.Should().ContainSingle(evidence =>
                evidence.SymbolId == controllerSymbol.Id
                && evidence.AssociationStatus == SemanticDocumentationAssociationStatus.Documented
                && evidence.SyntaxKind == "JSDoc");
            var runMethodSymbol = run.Symbols.Should().ContainSingle(symbol =>
                symbol.Name == "run"
                && symbol.ContainingSymbolId == controllerSymbol.Id).Which;
            run.DocumentationEvidence.Should().ContainSingle(evidence =>
                evidence.SymbolId == runMethodSymbol.Id
                && evidence.AssociationStatus == SemanticDocumentationAssociationStatus.Documented);
            var helperSymbol = run.Symbols.Should().ContainSingle(symbol =>
                symbol.Name == "helper").Which;
            helperSymbol.DeclarationRole.Should().Be(SemanticDeclarationRole.Method);
            var heroRepositorySymbol = run.Symbols.Should().ContainSingle(symbol =>
                symbol.Name == "HeroRepository").Which;
            var loadHeroSymbol = run.Symbols.Should().ContainSingle(symbol =>
                symbol.Name == "loadHero").Which;
            var findByIdSymbol = run.Symbols.Should().ContainSingle(symbol =>
                symbol.Name == "findById").Which;
            var repositoryCalls = run.Relationships
                .Where(relationship =>
                    relationship.Kind == SemanticRelationshipKind.Calls
                    && relationship.SourceSymbolId == loadHeroSymbol.Id
                    && relationship.TargetSymbolId == findByIdSymbol.Id)
                .ToArray();
            repositoryCalls.Should().HaveCount(2);
            repositoryCalls.Should().OnlyContain(relationship =>
                relationship.ReceiverTypeSymbolId == heroRepositorySymbol.Id);
            repositoryCalls.SelectMany(relationship => relationship.Provenance)
                .Select(provenance => (provenance.StartLine, provenance.StartColumn))
                .Distinct()
                .Should().HaveCount(2);
            helperSymbol.EffectiveAccessibility.Should().Be(SemanticAccessibility.Private);
            helperSymbol.Mutability.Should().Be(SemanticMutability.NotApplicable);
            var sharedHeroDeclaration = run.Symbols.Should().ContainSingle(symbol =>
                symbol.Name == "sharedHero").Which;
            sharedHeroDeclaration.DeclarationRole.Should().Be(SemanticDeclarationRole.Other);
            sharedHeroDeclaration.EffectiveAccessibility.Should().Be(SemanticAccessibility.Public);
            sharedHeroDeclaration.Mutability.Should().Be(SemanticMutability.ReadOnly);
            sharedHeroDeclaration.EvidenceResolutionStatus.Should().Be(SemanticEvidenceResolutionStatus.Resolved);
            run.Symbols.Should().Contain(symbol =>
                symbol.Name == "HeroContract"
                && symbol.DeclarationRole == SemanticDeclarationRole.Interface
                && symbol.EffectiveAccessibility == SemanticAccessibility.Module
                && symbol.EvidenceResolutionStatus == SemanticEvidenceResolutionStatus.Resolved);
            run.Symbols.Should().Contain(symbol =>
                symbol.Name == "createSharedHero" && symbol.Kind == SemanticSymbolKind.Method);
            run.Symbols.Should().Contain(symbol =>
                symbol.Name == "SharedHeroModel" && symbol.Kind == SemanticSymbolKind.Class);
            var controllerModule = run.Symbols.Should().ContainSingle(symbol =>
                symbol.Kind == SemanticSymbolKind.Module && symbol.Name == "heroes.controller").Which;
            var contractsModule = run.Symbols.Should().ContainSingle(symbol =>
                symbol.Kind == SemanticSymbolKind.Module && symbol.Name == "contracts").Which;
            var reexportsModule = run.Symbols.Should().ContainSingle(symbol =>
                symbol.Kind == SemanticSymbolKind.Module && symbol.Name == "contracts-reexport").Which;
            var sharedHeroSymbol = run.Symbols.Should().ContainSingle(symbol =>
                symbol.Name == "SharedHero" && symbol.Kind == SemanticSymbolKind.Interface).Which;
            run.Relationships.Should().Contain(relationship =>
                relationship.Kind == SemanticRelationshipKind.Imports
                && relationship.SourceSymbolId == controllerModule.Id
                && relationship.TargetSymbolId == contractsModule.Id
                && relationship.ResolutionStatus == SemanticResolutionStatus.Resolved);
            run.Relationships.Should().Contain(relationship =>
                relationship.Kind == SemanticRelationshipKind.Exports
                && relationship.SourceSymbolId == contractsModule.Id
                && relationship.TargetSymbolId == sharedHeroSymbol.Id
                && relationship.ResolutionStatus == SemanticResolutionStatus.Resolved);
            run.Relationships.Should().Contain(relationship =>
                relationship.Kind == SemanticRelationshipKind.Exports
                && relationship.SourceSymbolId == reexportsModule.Id
                && relationship.TargetSymbolId == contractsModule.Id
                && relationship.ResolutionStatus == SemanticResolutionStatus.Resolved);
            run.Relationships.Where(relationship =>
                    relationship.Kind == SemanticRelationshipKind.Imports
                    && relationship.SourceSymbolId == controllerModule.Id
                    && relationship.TargetSymbolId == contractsModule.Id)
                .Should().HaveCountGreaterThanOrEqualTo(3);
            var commonJsHeroSymbol = run.Symbols.Should().ContainSingle(symbol =>
                symbol.Name == "commonJsHero" && symbol.Kind == SemanticSymbolKind.Field).Which;
            run.Relationships.Should().Contain(relationship =>
                relationship.Kind == SemanticRelationshipKind.Exports
                && relationship.SourceSymbolId == controllerModule.Id
                && relationship.TargetSymbolId == commonJsHeroSymbol.Id);
            run.Relationships.Should().Contain(relationship =>
                relationship.Kind == SemanticRelationshipKind.LoadsDynamically
                && relationship.SourceSymbolId == controllerModule.Id
                && relationship.TargetSymbolId == contractsModule.Id
                && relationship.ResolutionStatus == SemanticResolutionStatus.Resolved);
            run.Symbols.Should().NotContain(symbol =>
                symbol.Name == "GeneratedHeroMapper"
                || symbol.Name == "GeneratedDirectoryMapper"
                || symbol.Name == "HeroTestFixture");
            run.Relationships.Should().Contain(relationship =>
                relationship.Kind == SemanticRelationshipKind.Implements
                && relationship.ResolutionStatus == SemanticResolutionStatus.Resolved);
            run.Relationships.Should().Contain(relationship =>
                relationship.Kind == SemanticRelationshipKind.Calls
                && relationship.ResolutionStatus == SemanticResolutionStatus.Resolved);
            run.ServerApiEndpoints.Should().HaveCount(2);
            run.ServerApiEndpoints.Should().Contain(endpoint =>
                endpoint.Framework == "NestJS" && endpoint.RouteTemplate == "/heroes/:id");
            run.ServerApiEndpoints.Should().Contain(endpoint =>
                endpoint.Framework == "NestJS" && endpoint.RouteTemplate == "/heroes/create");
            run.ApiClientRequests.Should().ContainSingle(requestEvidence =>
                requestEvidence.Framework == "Axios" && requestEvidence.RequestUriExpression == "/heroes");
            run.ApiClientRequests.Should().Contain(requestEvidence =>
                requestEvidence.Framework == "Fetch API"
                && requestEvidence.HttpMethod == "POST"
                && requestEvidence.RequestUriExpression == "/heroes"
                && requestEvidence.ResolutionStatus == ApiClientRequestResolutionStatus.Resolved);
            run.ApiClientRequests.Should().Contain(requestEvidence =>
                requestEvidence.Framework == "Fetch API"
                && requestEvidence.HttpMethod == null
                && requestEvidence.RequestUriExpression == "/heroes/dynamic"
                && requestEvidence.ResolutionStatus == ApiClientRequestResolutionStatus.PartiallyResolved);
            run.MessageIntegrations.Should().HaveCount(6);
            run.MessageIntegrations.Should().Contain(evidence =>
                evidence.Framework == "NestJS" && evidence.DestinationExpression == "heroes.created");
            run.MessageIntegrations.Should().Contain(evidence =>
                evidence.Framework == "KafkaJS"
                && evidence.Operation == MessageIntegrationOperation.Publish
                && evidence.DestinationIdentity == "heroes");
            run.MessageIntegrations.Should().Contain(evidence =>
                evidence.Framework == "KafkaJS"
                && evidence.Operation == MessageIntegrationOperation.Consume
                && evidence.DestinationIdentity == "heroes");
            run.MessageIntegrations.Should().Contain(evidence =>
                evidence.Framework == "AMQP"
                && evidence.Operation == MessageIntegrationOperation.Publish
                && evidence.DestinationKind == MessageDestinationKind.Exchange
                && evidence.DestinationIdentity == "events");
            run.MessageIntegrations.Should().Contain(evidence =>
                evidence.Framework == "AMQP"
                && evidence.Operation == MessageIntegrationOperation.Send
                && evidence.DestinationKind == MessageDestinationKind.Queue
                && evidence.DestinationIdentity == "jobs");
            run.MessageIntegrations.Should().Contain(evidence =>
                evidence.Framework == "AMQP"
                && evidence.Operation == MessageIntegrationOperation.Consume
                && evidence.DestinationKind == MessageDestinationKind.Queue
                && evidence.DestinationIdentity == "jobs");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }


    [Fact]
    public async Task Compiler_worker_separates_test_source_evidence_from_production_dependencies()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var sourceRoot = Path.Combine(root, "src");
        var testRoot = Path.Combine(root, "tests");
        Directory.CreateDirectory(sourceRoot);
        Directory.CreateDirectory(testRoot);
        var configPath = Path.Combine(root, "tsconfig.json");
        var productionPath = Path.Combine(sourceRoot, "service.ts");
        var testPath = Path.Combine(testRoot, "service.test.ts");
        await File.WriteAllTextAsync(configPath, """
            {
              "compilerOptions": {
                "strict": true,
                "target": "ES2022",
                "module": "commonjs",
                "skipLibCheck": true
              },
              "include": ["src/**/*.ts", "tests/**/*.ts"]
            }
            """);
        await File.WriteAllTextAsync(productionPath, "export class ProductionService {}");
        await File.WriteAllTextAsync(testPath, """
            import { ProductionService } from "../src/service";
            export class ProductionServiceTests extends ProductionService {}
            """);

        try
        {
            var workerPath = Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory, "..", "..", "..", "..", "..",
                "sources", "Aegis.Architecture", "Evaluators", "FrontEnd",
                "typescript-semantic-worker.mjs"));
            var options = new TypeScriptWorkerOptions
            {
                NodeExecutablePath = Environment.GetEnvironmentVariable("AEGIS_NODE_EXECUTABLE") ?? "node",
                WorkerPath = workerPath,
                RequestTimeout = TimeSpan.FromSeconds(60),
                MaxRequestBytes = 1_048_576,
                MaxResponseBytes = 16_777_216
            };
            var client = new TypeScriptWorkerClient(
                new StaticOptionsMonitor<TypeScriptWorkerOptions>(options),
                NullLogger<TypeScriptWorkerClient>.Instance);
            var request = new SemanticAnalysisRequest
            {
                Language = "TypeScript",
                ProjectPath = root,
                WorkspaceRoot = root,
                ModuleName = "source-scope-fixture",
                SourceFiles = [productionPath, testPath],
                SourceRoots = [root],
                TargetName = "tsconfig.json",
                SourceSetNames = ["test"],
                IncludeTestCode = true,
                ProviderOptions = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["typescript.configPath"] = configPath,
                    ["typescript.sourceScope"] = "test"
                }
            };

            var run = await client.AnalyzeAsync(request);

            run.Status.Should().Be(SemanticAnalysisStatus.Completed,
                because: string.Join(Environment.NewLine, run.Diagnostics.Select(item => item.Message)));
            run.AnalyzedFileCount.Should().Be(1);
            run.SkippedFileCount.Should().Be(1);
            run.SourceSetNames.Should().ContainSingle().Which.Should().Be("test");
            var testSymbol = run.Symbols.Should().ContainSingle(symbol =>
                symbol.Name == "ProductionServiceTests").Which;
            testSymbol.IsTestCode.Should().BeTrue();
            var productionSymbol = run.Symbols.Should().ContainSingle(symbol =>
                symbol.Name == "ProductionService").Which;
            productionSymbol.IsTestCode.Should().BeFalse();
            run.Relationships.Should().Contain(relationship =>
                relationship.TargetSymbolId == productionSymbol.Id
                && relationship.ResolutionStatus == SemanticResolutionStatus.Resolved);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task JavaScript_worker_uses_the_declared_allowJs_program_and_preserves_language_identity()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var sourceRoot = Path.Combine(root, "src");
        Directory.CreateDirectory(sourceRoot);
        var configPath = Path.Combine(root, "jsconfig.json");
        var packagePath = Path.Combine(root, "package.json");
        var sourcePath = Path.Combine(sourceRoot, "service.js");
        var helperPath = Path.Combine(sourceRoot, "helper.js");
        await File.WriteAllTextAsync(packagePath, """{"name":"javascript-fixture"}""");
        await File.WriteAllTextAsync(configPath, """
            {
              "compilerOptions": {
                "allowJs": true,
                "checkJs": true,
                "noEmit": true,
                "target": "ES2022",
                "module": "commonjs"
              },
              "include": ["src/**/*.js"]
            }
            """);
        await File.WriteAllTextAsync(sourcePath, """
            import { helper } from "./helper.js";
            export class Service {
                run() { helper(); }
                async load() { return import("./helper.js"); }
            }
            """);
        await File.WriteAllTextAsync(helperPath, """
            export function helper() { return "ok"; }
            """);

        try
        {
            var workerPath = Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory, "..", "..", "..", "..", "..",
                "sources", "Aegis.Architecture", "Evaluators", "FrontEnd",
                "typescript-semantic-worker.mjs"));
            var options = new TypeScriptWorkerOptions
            {
                NodeExecutablePath = Environment.GetEnvironmentVariable("AEGIS_NODE_EXECUTABLE") ?? "node",
                WorkerPath = workerPath,
                RequestTimeout = TimeSpan.FromSeconds(60),
                MaxRequestBytes = 1_048_576,
                MaxResponseBytes = 16_777_216
            };
            var client = new TypeScriptWorkerClient(
                new StaticOptionsMonitor<TypeScriptWorkerOptions>(options),
                NullLogger<TypeScriptWorkerClient>.Instance);
            var request = new SemanticAnalysisRequest
            {
                Language = "JavaScript",
                ProjectPath = root,
                WorkspaceRoot = root,
                ModuleName = "javascript-fixture",
                SourceFiles = [sourcePath, helperPath],
                SourceRoots = [root],
                TargetName = "jsconfig.json",
                SourceSetNames = ["project"],
                ProviderOptions = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["typescript.configPath"] = configPath
                }
            };

            var run = await client.AnalyzeAsync(request);

            run.Status.Should().Be(SemanticAnalysisStatus.Completed,
                because: string.Join(Environment.NewLine, run.Diagnostics.Select(item => item.Message)));
            run.Language.Should().Be("JavaScript");
            run.Symbols.Should().Contain(symbol =>
                symbol.Language == "JavaScript" && symbol.Name == "Service");
            var serviceModule = run.Symbols.Should().ContainSingle(symbol =>
                symbol.Kind == SemanticSymbolKind.Module && symbol.Name == "service").Which;
            var helperModule = run.Symbols.Should().ContainSingle(symbol =>
                symbol.Kind == SemanticSymbolKind.Module && symbol.Name == "helper").Which;
            var helperSymbol = run.Symbols.Should().ContainSingle(symbol =>
                symbol.Name == "helper" && symbol.Kind == SemanticSymbolKind.Method).Which;
            run.Relationships.Should().Contain(relationship =>
                relationship.Kind == SemanticRelationshipKind.Imports
                && relationship.SourceSymbolId == serviceModule.Id
                && relationship.TargetSymbolId == helperModule.Id
                && relationship.ResolutionStatus == SemanticResolutionStatus.Resolved);
            run.Relationships.Should().Contain(relationship =>
                relationship.Kind == SemanticRelationshipKind.Exports
                && relationship.SourceSymbolId == helperModule.Id
                && relationship.TargetSymbolId == helperSymbol.Id
                && relationship.ResolutionStatus == SemanticResolutionStatus.Resolved);
            run.Relationships.Should().Contain(relationship =>
                relationship.Kind == SemanticRelationshipKind.LoadsDynamically
                && relationship.SourceSymbolId == serviceModule.Id
                && relationship.TargetSymbolId == helperModule.Id
                && relationship.ResolutionStatus == SemanticResolutionStatus.Resolved);
            run.Relationships.Should().Contain(relationship =>
                relationship.Kind == SemanticRelationshipKind.Calls
                && relationship.ResolutionStatus == SemanticResolutionStatus.Resolved);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }


    [Fact]
    public async Task JavaScript_worker_returns_a_valid_unsupported_run_when_allowJs_is_disabled()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var sourceRoot = Path.Combine(root, "src");
        Directory.CreateDirectory(sourceRoot);
        var configPath = Path.Combine(root, "jsconfig.json");
        var sourcePath = Path.Combine(sourceRoot, "service.js");
        await File.WriteAllTextAsync(configPath, """{"compilerOptions":{"allowJs":false},"include":["src/**/*.js"]}""");
        await File.WriteAllTextAsync(sourcePath, "export const value = 42;");

        try
        {
            var workerPath = Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory, "..", "..", "..", "..", "..",
                "sources", "Aegis.Architecture", "Evaluators", "FrontEnd",
                "typescript-semantic-worker.mjs"));
            var options = new TypeScriptWorkerOptions
            {
                NodeExecutablePath = Environment.GetEnvironmentVariable("AEGIS_NODE_EXECUTABLE") ?? "node",
                WorkerPath = workerPath,
                RequestTimeout = TimeSpan.FromSeconds(60),
                MaxRequestBytes = 1_048_576,
                MaxResponseBytes = 16_777_216
            };
            var client = new TypeScriptWorkerClient(
                new StaticOptionsMonitor<TypeScriptWorkerOptions>(options),
                NullLogger<TypeScriptWorkerClient>.Instance);
            var request = new SemanticAnalysisRequest
            {
                Language = "JavaScript",
                ProjectPath = root,
                WorkspaceRoot = root,
                ModuleName = "javascript-fixture",
                SourceFiles = [sourcePath],
                SourceRoots = [root],
                TargetName = "jsconfig.json",
                ProviderOptions = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["typescript.configPath"] = configPath
                }
            };

            var run = await client.AnalyzeAsync(request);

            run.Status.Should().Be(SemanticAnalysisStatus.Unsupported);
            run.Diagnostics.Should().ContainSingle(diagnostic =>
                diagnostic.Code == "TypeScriptJavaScriptNotEnabled" && diagnostic.AffectsCoverage);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Compiler_configuration_cannot_expand_semantic_ownership_into_nested_modules()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var sourceRoot = Path.Combine(root, "src");
        var nestedRoot = Path.Combine(root, "packages", "nested");
        Directory.CreateDirectory(sourceRoot);
        Directory.CreateDirectory(nestedRoot);
        var configPath = Path.Combine(root, "tsconfig.json");
        var sourcePath = Path.Combine(sourceRoot, "entry.ts");
        var nestedSourcePath = Path.Combine(nestedRoot, "nested.ts");
        await File.WriteAllTextAsync(configPath, """
            {
              "compilerOptions": {
                "strict": true,
                "target": "ES2022",
                "module": "commonjs",
                "skipLibCheck": true
              },
              "include": ["**/*.ts"]
            }
            """);
        await File.WriteAllTextAsync(sourcePath, """
            import { NestedEntity } from "../packages/nested/nested";
            export class RootEntity extends NestedEntity {}
            """);
        await File.WriteAllTextAsync(nestedSourcePath, "export class NestedEntity {}");

        try
        {
            var workerPath = Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory, "..", "..", "..", "..", "..",
                "sources", "Aegis.Architecture", "Evaluators", "FrontEnd",
                "typescript-semantic-worker.mjs"));
            var options = new TypeScriptWorkerOptions
            {
                NodeExecutablePath = Environment.GetEnvironmentVariable("AEGIS_NODE_EXECUTABLE") ?? "node",
                WorkerPath = workerPath,
                RequestTimeout = TimeSpan.FromSeconds(60),
                MaxRequestBytes = 1_048_576,
                MaxResponseBytes = 16_777_216
            };
            var client = new TypeScriptWorkerClient(
                new StaticOptionsMonitor<TypeScriptWorkerOptions>(options),
                NullLogger<TypeScriptWorkerClient>.Instance);
            var request = new SemanticAnalysisRequest
            {
                Language = "TypeScript",
                ProjectPath = root,
                WorkspaceRoot = root,
                ModuleName = "root-module",
                SourceFiles = [sourcePath],
                SourceRoots = [root],
                TargetName = "tsconfig.json",
                ProviderOptions = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["typescript.configPath"] = configPath
                }
            };

            var run = await client.AnalyzeAsync(request);

            run.Status.Should().Be(SemanticAnalysisStatus.PartiallyCompleted);
            run.Diagnostics.Should().Contain(diagnostic =>
                diagnostic.Code == "TS90007" && diagnostic.AffectsCoverage);
            run.Symbols.Should().ContainSingle(symbol => symbol.Name == "RootEntity")
                .Which.OwningProjectPath.Should().Be(root);
            var nestedSymbol = run.Symbols.Should().ContainSingle(symbol =>
                symbol.Name == "NestedEntity").Which;
            nestedSymbol.Origin.Should().Be(SemanticSymbolOrigin.External);
            nestedSymbol.FilePath.Should().BeNull();
            nestedSymbol.OwningProjectPath.Should().BeNull();
            run.Relationships.Should().Contain(relationship =>
                relationship.TargetSymbolId == nestedSymbol.Id
                && relationship.ResolutionStatus == SemanticResolutionStatus.Resolved);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }


    [Fact]
    public async Task Compiler_worker_preserves_unresolved_module_imports_as_unresolved_evidence()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var sourceRoot = Path.Combine(root, "src");
        Directory.CreateDirectory(sourceRoot);
        var configPath = Path.Combine(root, "tsconfig.json");
        var sourcePath = Path.Combine(sourceRoot, "entry.ts");
        await File.WriteAllTextAsync(configPath, """
            {
              "compilerOptions": {
                "strict": true, "noEmit": true, "target": "ES2022",
                "module": "commonjs", "skipLibCheck": true
              },
              "include": ["src/**/*.ts"]
            }
            """);
        await File.WriteAllTextAsync(sourcePath, """
            import { MissingContract } from "./missing-contract";
            export const value = MissingContract;
            """);

        try
        {
            var workerPath = Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory, "..", "..", "..", "..", "..",
                "sources", "Aegis.Architecture", "Evaluators", "FrontEnd",
                "typescript-semantic-worker.mjs"));
            var options = new TypeScriptWorkerOptions
            {
                NodeExecutablePath = Environment.GetEnvironmentVariable("AEGIS_NODE_EXECUTABLE") ?? "node",
                WorkerPath = workerPath,
                RequestTimeout = TimeSpan.FromSeconds(60),
                MaxRequestBytes = 1_048_576,
                MaxResponseBytes = 16_777_216
            };
            var client = new TypeScriptWorkerClient(
                new StaticOptionsMonitor<TypeScriptWorkerOptions>(options),
                NullLogger<TypeScriptWorkerClient>.Instance);
            var request = new SemanticAnalysisRequest
            {
                Language = "TypeScript", ProjectPath = root, WorkspaceRoot = root,
                ModuleName = "unresolved-import-fixture", SourceFiles = [sourcePath],
                SourceRoots = [root], TargetName = "tsconfig.json",
                ProviderOptions = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["typescript.configPath"] = configPath
                }
            };

            var run = await client.AnalyzeAsync(request);

            run.Status.Should().Be(SemanticAnalysisStatus.PartiallyCompleted);
            run.Diagnostics.Should().Contain(diagnostic =>
                diagnostic.Code == "TS2307" && diagnostic.AffectsCoverage);
            var sourceModule = run.Symbols.Should().ContainSingle(symbol =>
                symbol.Kind == SemanticSymbolKind.Module && symbol.Name == "entry").Which;
            run.Relationships.Should().Contain(relationship =>
                relationship.Kind == SemanticRelationshipKind.Imports
                && relationship.SourceSymbolId == sourceModule.Id
                && relationship.TargetSymbolId == null
                && relationship.UnresolvedTarget == "./missing-contract"
                && relationship.ResolutionStatus == SemanticResolutionStatus.Unresolved);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }


    [Fact]
    public async Task Compiler_worker_resolves_prebuilt_project_reference_outputs_without_building_referenced_projects()
    {
        var workspaceRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var appRoot = Path.Combine(workspaceRoot, "app");
        var contractRoot = Path.Combine(workspaceRoot, "contracts");
        var appSourceRoot = Path.Combine(appRoot, "src");
        var contractSourceRoot = Path.Combine(contractRoot, "src");
        var contractOutputRoot = Path.Combine(contractRoot, "dist");
        Directory.CreateDirectory(appSourceRoot);
        Directory.CreateDirectory(contractSourceRoot);
        Directory.CreateDirectory(contractOutputRoot);

        var appConfigPath = Path.Combine(appRoot, "tsconfig.json");
        var contractConfigPath = Path.Combine(contractRoot, "tsconfig.json");
        var appSourcePath = Path.Combine(appSourceRoot, "entry.ts");
        var contractSourcePath = Path.Combine(contractSourceRoot, "index.ts");
        var contractDeclarationPath = Path.Combine(contractOutputRoot, "index.d.ts");

        await File.WriteAllTextAsync(appConfigPath, """
            {
              "compilerOptions": {
                "strict": true,
                "noEmit": true,
                "target": "ES2022",
                "module": "commonjs",
                "moduleResolution": "node",
                "baseUrl": ".",
                "paths": {
                  "@sample/contracts": ["../contracts/dist/index.d.ts"]
                },
                "skipLibCheck": true
              },
              "references": [{ "path": "../contracts" }],
              "include": ["src/**/*.ts"]
            }
            """);
        await File.WriteAllTextAsync(contractConfigPath, """
            {
              "compilerOptions": {
                "composite": true,
                "declaration": true,
                "declarationDir": "dist",
                "rootDir": "src",
                "target": "ES2022",
                "module": "commonjs",
                "skipLibCheck": true
              },
              "include": ["src/**/*.ts"]
            }
            """);
        await File.WriteAllTextAsync(appSourcePath, """
            import { SharedContract } from "@sample/contracts";
            export const value: SharedContract = { id: "resolved" };
            """);
        await File.WriteAllTextAsync(contractSourcePath, """
            export interface SharedContract { id: string; }
            """);
        await File.WriteAllTextAsync(contractDeclarationPath, """
            export interface SharedContract { id: string; }
            """);

        try
        {
            var workerPath = Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory, "..", "..", "..", "..", "..",
                "sources", "Aegis.Architecture", "Evaluators", "FrontEnd",
                "typescript-semantic-worker.mjs"));
            var options = new TypeScriptWorkerOptions
            {
                NodeExecutablePath = Environment.GetEnvironmentVariable("AEGIS_NODE_EXECUTABLE") ?? "node",
                WorkerPath = workerPath,
                RequestTimeout = TimeSpan.FromSeconds(60),
                MaxRequestBytes = 1_048_576,
                MaxResponseBytes = 16_777_216
            };
            var client = new TypeScriptWorkerClient(
                new StaticOptionsMonitor<TypeScriptWorkerOptions>(options),
                NullLogger<TypeScriptWorkerClient>.Instance);
            var request = new SemanticAnalysisRequest
            {
                Language = "TypeScript",
                ProjectPath = appRoot,
                WorkspaceRoot = workspaceRoot,
                ModuleName = "project-reference-app",
                SourceFiles = [appSourcePath],
                SourceRoots = [appRoot],
                TargetName = "tsconfig.json",
                ProviderOptions = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["typescript.configPath"] = appConfigPath
                }
            };

            var run = await client.AnalyzeAsync(request);

            run.Status.Should().Be(SemanticAnalysisStatus.PartiallyCompleted);
            run.Diagnostics.Should().Contain(diagnostic => diagnostic.Code == "TS90003");
            var appModule = run.Symbols.Should().ContainSingle(symbol =>
                symbol.Kind == SemanticSymbolKind.Module && symbol.Name == "entry").Which;
            var importRelationship = run.Relationships.Should().ContainSingle(relationship =>
                relationship.Kind == SemanticRelationshipKind.Imports
                && relationship.SourceSymbolId == appModule.Id
                && relationship.TargetSymbolId != null
                && relationship.ResolutionStatus == SemanticResolutionStatus.Resolved).Which;
            var referencedModule = run.Symbols.Should().ContainSingle(symbol =>
                symbol.Id == importRelationship.TargetSymbolId).Which;
            referencedModule.OwningProjectPath.Should().BeNull();
            referencedModule.FilePath.Should().BeNull();
            Directory.GetFiles(contractRoot, "*.tsbuildinfo", SearchOption.AllDirectories)
                .Should().BeEmpty();
        }
        finally
        {
            Directory.Delete(workspaceRoot, recursive: true);
        }
    }

    [Fact]
    public async Task JavaScript_worker_preserves_module_scope_and_binding_mutability()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var sourcePath = Path.Combine(root, "entry.js");
        var configPath = Path.Combine(root, "tsconfig.json");
        await File.WriteAllTextAsync(sourcePath, """
            /** Exported constant documentation. */
            export const constant = 1;
            export let mutable = 0;
            /** Exported class documentation. */
            export class Sample {
                #secret = 0;
                /** Reads the public value property. */
                get value() {
                    return this.#secret;
                }
                /**
                 * Updates the public value property.
                 * @param {number} next
                 */
                set value(next) {
                    this.#secret = next;
                }
                run() {
                    const local = this.#secret;
                    this.#secret = local + 1;
                }
            }
            """);
        await File.WriteAllTextAsync(configPath, """
            {
              "compilerOptions": {
                "allowJs": true,
                "checkJs": true,
                "strict": true,
                "target": "ES2022",
                "module": "commonjs",
                "moduleResolution": "node",
                "skipLibCheck": true
              },
              "include": ["entry.js"]
            }
            """);

        try
        {
            var workerPath = Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory,
                "..", "..", "..", "..", "..",
                "sources", "Aegis.Architecture", "Evaluators", "FrontEnd",
                "typescript-semantic-worker.mjs"));
            var options = new TypeScriptWorkerOptions
            {
                NodeExecutablePath = Environment.GetEnvironmentVariable("AEGIS_NODE_EXECUTABLE") ?? "node",
                WorkerPath = workerPath,
                RequestTimeout = TimeSpan.FromSeconds(60),
                MaxRequestBytes = 1_048_576,
                MaxResponseBytes = 16_777_216
            };
            var client = new TypeScriptWorkerClient(
                new StaticOptionsMonitor<TypeScriptWorkerOptions>(options),
                NullLogger<TypeScriptWorkerClient>.Instance);
            var request = new SemanticAnalysisRequest
            {
                Language = "JavaScript",
                ProjectPath = root,
                WorkspaceRoot = root,
                ModuleName = "javascript-evidence",
                SourceFiles = [sourcePath],
                SourceRoots = [root],
                TargetName = "tsconfig.json",
                ProviderOptions = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["typescript.configPath"] = configPath
                }
            };

            var run = await client.AnalyzeAsync(request);

            run.Status.Should().Be(SemanticAnalysisStatus.Completed,
                because: string.Join(Environment.NewLine, run.Diagnostics.Select(item => item.Message)));
            var constant = run.Symbols.Should().ContainSingle(symbol => symbol.Name == "constant").Which;
            constant.Language.Should().Be("JavaScript");
            run.DocumentationEvidence.Should().ContainSingle(evidence =>
                evidence.SymbolId == constant.Id
                && evidence.AssociationStatus == SemanticDocumentationAssociationStatus.Documented);
            var sample = run.Symbols.Should().ContainSingle(symbol => symbol.Name == "Sample").Which;
            run.DocumentationEvidence.Should().ContainSingle(evidence =>
                evidence.SymbolId == sample.Id
                && evidence.AssociationStatus == SemanticDocumentationAssociationStatus.Documented);
            constant.DeclarationRole.Should().Be(SemanticDeclarationRole.Other);
            constant.EffectiveAccessibility.Should().Be(SemanticAccessibility.Public);
            constant.Mutability.Should().Be(SemanticMutability.ReadOnly);
            var mutable = run.Symbols.Should().ContainSingle(symbol => symbol.Name == "mutable").Which;
            mutable.Mutability.Should().Be(SemanticMutability.Mutable);
            var valueProperties = run.Symbols.Where(symbol => symbol.Name == "value").ToArray();
            valueProperties.Should().NotBeEmpty();
            valueProperties.Should().OnlyContain(symbol =>
                symbol.DeclarationRole == SemanticDeclarationRole.Accessor
                && symbol.EffectiveAccessibility == SemanticAccessibility.Public);
            foreach (var valueProperty in valueProperties)
            {
                run.DocumentationEvidence.Should().Contain(evidence =>
                    evidence.SymbolId == valueProperty.Id
                    && evidence.AssociationStatus == SemanticDocumentationAssociationStatus.Documented);
            }
            var privateField = run.Symbols.Should().ContainSingle(symbol =>
                symbol.Name.Contains("secret", StringComparison.Ordinal)).Which;
            privateField.EffectiveAccessibility.Should().Be(SemanticAccessibility.Private);
            privateField.Mutability.Should().Be(SemanticMutability.Mutable);
            var local = run.Symbols.Should().ContainSingle(symbol => symbol.Name == "local").Which;
            local.DeclarationRole.Should().Be(SemanticDeclarationRole.LocalVariable);
            local.Mutability.Should().Be(SemanticMutability.ReadOnly);
            local.EffectiveAccessibility.Should().Be(SemanticAccessibility.NotApplicable);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Compiler_worker_projects_constructed_generic_type_identity_from_checker_evidence()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var sourceRoot = Path.Combine(root, "src");
        Directory.CreateDirectory(sourceRoot);
        var configPath = Path.Combine(root, "tsconfig.json");
        var contractsPath = Path.Combine(sourceRoot, "contracts.ts");
        var sourcePath = Path.Combine(sourceRoot, "fixture.ts");
        await File.WriteAllTextAsync(configPath, """
            {
              "compilerOptions": {
                "strict": true,
                "noEmit": true,
                "target": "ES2022",
                "module": "commonjs",
                "moduleResolution": "node",
                "skipLibCheck": true
              },
              "include": ["src/**/*.ts"]
            }
            """);
        await File.WriteAllTextAsync(contractsPath, """
            export interface Repository<T> {
                get(): T;
            }

            export interface Box<T> {
                value: T;
            }

            export class Order {
                id = "order";
            }
            """);
        await File.WriteAllTextAsync(sourcePath, """
            import { Box, Order, Repository } from "./contracts";

            export class OrderRepositoryService<T> {
                constructor(
                    private readonly orderRepository: Repository<Order>,
                    private readonly stringRepository: Repository<string>,
                    private readonly genericRepository: Repository<T>
                ) {}

                readOrder(): Order {
                    return this.orderRepository.get();
                }

                readString(): string {
                    return this.stringRepository.get();
                }

                readGeneric(): T {
                    return this.genericRepository.get();
                }
            }

            export class NestedRepository implements Repository<Box<Order>> {
                get(): Box<Order> {
                    return { value: new Order() };
                }
            }

            export class AnyRepository implements Repository<any> {
                get(): any {
                    return {};
                }
            }
            """);

        try
        {
            var workerPath = Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory,
                "..", "..", "..", "..", "..",
                "sources", "Aegis.Architecture", "Evaluators", "FrontEnd",
                "typescript-semantic-worker.mjs"));
            var options = new TypeScriptWorkerOptions
            {
                NodeExecutablePath = Environment.GetEnvironmentVariable("AEGIS_NODE_EXECUTABLE") ?? "node",
                WorkerPath = workerPath,
                RequestTimeout = TimeSpan.FromSeconds(60),
                MaxRequestBytes = 1_048_576,
                MaxResponseBytes = 16_777_216
            };
            var client = new TypeScriptWorkerClient(
                new StaticOptionsMonitor<TypeScriptWorkerOptions>(options),
                NullLogger<TypeScriptWorkerClient>.Instance);
            var request = new SemanticAnalysisRequest
            {
                Language = "TypeScript",
                ProjectPath = root,
                WorkspaceRoot = root,
                ModuleName = "constructed-type-fixture",
                SourceFiles = [sourcePath, contractsPath],
                SourceRoots = [root],
                TargetName = "tsconfig.json",
                ProviderOptions = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["typescript.configPath"] = configPath
                }
            };

            var run = await client.AnalyzeAsync(request);

            run.Status.Should().Be(SemanticAnalysisStatus.Completed,
                because: string.Join(Environment.NewLine, run.Diagnostics.Select(item => item.Message)));

            var getSymbol = run.Symbols.Should().ContainSingle(symbol =>
                symbol.Name == "get" && symbol.QualifiedName.EndsWith(".Repository.get", StringComparison.Ordinal))
                .Which;
            var orderMethod = run.Symbols.Should().ContainSingle(symbol => symbol.Name == "readOrder").Which;
            var stringMethod = run.Symbols.Should().ContainSingle(symbol => symbol.Name == "readString").Which;
            var genericMethod = run.Symbols.Should().ContainSingle(symbol => symbol.Name == "readGeneric").Which;

            var orderCall = run.Relationships.Should().ContainSingle(relationship =>
                relationship.Kind == SemanticRelationshipKind.Calls
                && relationship.SourceSymbolId == orderMethod.Id
                && relationship.TargetSymbolId == getSymbol.Id).Which;
            orderCall.ReceiverTypeIdentity.Should().NotBeNull();
            var orderReceiver = orderCall.ReceiverTypeIdentity!;
            orderReceiver!.Kind.Should().Be(SemanticTypeIdentityKind.NamedType);
            orderReceiver.DefinitionName.Should().EndWith(".Repository");
            orderReceiver.GenericArity.Should().Be(1);
            var orderArgument = orderReceiver.TypeArguments.Should().ContainSingle().Which;
            orderArgument.DefinitionName.Should().EndWith(".Order");
            orderArgument.ResolutionStatus.Should().Be(SemanticEvidenceResolutionStatus.Resolved);
            orderReceiver.ResolutionStatus.Should().Be(SemanticEvidenceResolutionStatus.Resolved);

            var stringCall = run.Relationships.Should().ContainSingle(relationship =>
                relationship.Kind == SemanticRelationshipKind.Calls
                && relationship.SourceSymbolId == stringMethod.Id
                && relationship.TargetSymbolId == getSymbol.Id).Which;
            stringCall.ReceiverTypeIdentity.Should().NotBeNull();
            var stringReceiver = stringCall.ReceiverTypeIdentity!;
            stringReceiver!.DefinitionName.Should().EndWith(".Repository");
            stringReceiver.GenericArity.Should().Be(1);
            stringReceiver.TypeArguments.Should().ContainSingle().Which.DefinitionName.Should().Be("typescript.string");
            stringReceiver.ResolutionStatus.Should().Be(SemanticEvidenceResolutionStatus.Resolved);

            var genericCall = run.Relationships.Should().ContainSingle(relationship =>
                relationship.Kind == SemanticRelationshipKind.Calls
                && relationship.SourceSymbolId == genericMethod.Id
                && relationship.TargetSymbolId == getSymbol.Id).Which;
            genericCall.ReceiverTypeIdentity.Should().NotBeNull();
            var genericReceiver = genericCall.ReceiverTypeIdentity!;
            var typeParameter = genericReceiver!.TypeArguments.Should().ContainSingle().Which;
            typeParameter.Kind.Should().Be(SemanticTypeIdentityKind.TypeParameter);
            typeParameter.ResolutionStatus.Should().Be(SemanticEvidenceResolutionStatus.Resolved);
            typeParameter.SymbolIdentity.Should().NotBeNullOrWhiteSpace();
            genericReceiver.ResolutionStatus.Should().Be(SemanticEvidenceResolutionStatus.Resolved);

            var nestedRepository = run.Symbols.Should().ContainSingle(symbol =>
                symbol.Name == "NestedRepository").Which;
            var repositoryType = run.Symbols.Should().ContainSingle(symbol =>
                symbol.Name == "Repository" && symbol.Kind == SemanticSymbolKind.Interface).Which;
            var nestedImplementation = run.Relationships.Should().ContainSingle(relationship =>
                relationship.Kind == SemanticRelationshipKind.Implements
                && relationship.SourceSymbolId == nestedRepository.Id
                && relationship.TargetSymbolId == repositoryType.Id).Which;
            nestedImplementation.TargetTypeIdentity.Should().NotBeNull();
            var nestedTarget = nestedImplementation.TargetTypeIdentity!;
            nestedTarget!.DefinitionName.Should().EndWith(".Repository");
            var boxArgument = nestedTarget.TypeArguments.Should().ContainSingle().Which;
            boxArgument.DefinitionName.Should().EndWith(".Box");
            boxArgument.GenericArity.Should().Be(1);
            boxArgument.ResolutionStatus.Should().Be(SemanticEvidenceResolutionStatus.Resolved);
            boxArgument.TypeArguments.Should().ContainSingle().Which.DefinitionName.Should().EndWith(".Order");
            nestedTarget.ResolutionStatus.Should().Be(SemanticEvidenceResolutionStatus.Resolved);

            var anyRepository = run.Symbols.Should().ContainSingle(symbol =>
                symbol.Name == "AnyRepository").Which;
            var incompleteImplementation = run.Relationships.Should().ContainSingle(relationship =>
                relationship.Kind == SemanticRelationshipKind.Implements
                && relationship.SourceSymbolId == anyRepository.Id
                && relationship.TargetSymbolId == repositoryType.Id).Which;
            incompleteImplementation.TargetTypeIdentity.Should().NotBeNull();
            var incompleteTarget = incompleteImplementation.TargetTypeIdentity!;
            incompleteTarget!.ResolutionStatus.Should().Be(SemanticEvidenceResolutionStatus.Unavailable);
            incompleteTarget.TypeArguments.Should().ContainSingle().Which.Kind.Should().Be(SemanticTypeIdentityKind.Unknown);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static void WritePackage(string root, string packageName, string declaration)
    {
        var packageDirectory = Path.Combine(root, "node_modules",
            packageName.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(packageDirectory);
        File.WriteAllText(Path.Combine(packageDirectory, "package.json"),
            System.Text.Json.JsonSerializer.Serialize(new { name = packageName, types = "index.d.ts" }));
        File.WriteAllText(Path.Combine(packageDirectory, "index.d.ts"), declaration);
    }

    private sealed class StaticOptionsMonitor<TOptions>(TOptions value) : IOptionsMonitor<TOptions>
        where TOptions : class
    {
        public TOptions CurrentValue => value;
        public TOptions Get(string? name) => value;
        public IDisposable? OnChange(Action<TOptions, string?> listener) => null;
    }
}
