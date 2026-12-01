package org.aegis.worker

import com.google.gson.JsonParser
import org.jetbrains.kotlin.cli.common.ExitCode
import org.jetbrains.kotlin.cli.common.messages.MessageRenderer
import org.jetbrains.kotlin.cli.common.messages.PrintingMessageCollector
import org.jetbrains.kotlin.cli.jvm.K2JVMCompiler
import org.jetbrains.kotlin.cli.common.arguments.K2JVMCompilerArguments
import org.jetbrains.kotlin.config.Services
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test
import java.nio.file.Files
import java.nio.file.Path
import javax.tools.ToolProvider

class KotlinCompilerIntegrationTests {
    @Test
    fun `K2 extraction preserves declarations calls properties extensions overloads and Java interop`() {
        val workspace = Files.createTempDirectory("aegis-kotlin-k2-")
        val source = workspace.resolve("Application.kt")
        val javaSourceRoot = workspace.resolve("java")
        val javaSource = javaSourceRoot.resolve("interop/JavaRepository.java")
        val destination = workspace.resolve("classes")
        val evidence = workspace.resolve("semantic.json")
        Files.createDirectories(destination)
        Files.createDirectories(javaSource.parent)
        Files.writeString(
            javaSource,
            """
            package interop;

            public final class JavaRepository {
                public String label;

                public String load() {
                    return "loaded";
                }

                public String getDisplayName() {
                    return "display";
                }
            }
            """.trimIndent()
        )
        Files.writeString(
            javaSourceRoot.resolve("interop/JavaContract.java"),
            """
            package interop;

            public interface JavaContract {
                void verify();
            }
            """.trimIndent()
        )
        Files.writeString(
            source,
            """
            package sample

            import interop.JavaContract
            import interop.JavaRepository

            interface Executable {
                fun execute()
            }

            interface DerivedExecutable : Executable

            annotation class Audited

            typealias UserIdentifier = String

            data class User(var id: UserIdentifier)

            class Service(private val repository: JavaRepository) : Executable, JavaContract {
                override fun execute() {
                    repository.load()
                }

                override fun verify() {
                    repository.load()
                }
            }

            @Audited
            class AuditedService

            fun User.label(prefix: String): String = prefix + id

            val User.label: String
                get() = id

            val String.label: String
                get() = this

            @get:JvmName("getUserLabels")
            val List<User>.labels: String
                get() = joinToString()

            @get:JvmName("getStringLabels")
            val List<String>.labels: String
                get() = joinToString()

            @JvmName("selectUsers")
            fun List<User>.select(): User = first()

            @JvmName("selectStrings")
            fun List<String>.select(): String = first()

            fun readId(user: User): String = user.id

            fun writeId(user: User, value: String) {
                user.id = value
            }

            fun firstLocalScope() {
                class Local
                fun localCall(): Local = Local()
                localCall()
            }

            fun secondLocalScope() {
                class Local
                fun localCall(): Local = Local()
                localCall()
            }

            fun overload(value: String): String = value

            fun overload(value: Int): String = value.toString()

            fun exercise(user: User, service: Service) {
                service.execute()
                service.execute()
                user.label("user")
                overload("text")
                overload(42)
                readId(user)
            }

            fun invokeWithLambda(service: Service) {
                listOf(1).forEach { service.execute() }
            }

            fun readJavaField(repository: JavaRepository): String = repository.label

            fun readJavaBeanProperty(repository: JavaRepository): String = repository.displayName

            class ReferenceTarget() {
                @JvmField var directField: String = ""
                var property: String = ""

                fun transform(): String = property

                constructor(value: String) : this() {
                    property = value
                }
            }

            enum class Direction {
                NORTH
            }

            object SharedRegistry

            class ReferenceConsumer {
                fun inspect(target: ReferenceTarget) {
                    val callableReference = target::transform
                    val propertyReference = target::property
                    val classReference = ReferenceTarget::class
                    val constructorReference: () -> ReferenceTarget = ::ReferenceTarget
                    val singleton = SharedRegistry
                    val fieldValue = target.directField
                    target.directField = fieldValue
                    val direction = Direction.NORTH
                }
            }
            """.trimIndent()
        )

        val pluginPath = Path.of(
            KotlinWorkerPluginRegistrar::class.java.protectionDomain.codeSource.location.toURI()
        ).toString()
        val stdlibPath = Path.of(
            Unit::class.java.protectionDomain.codeSource.location.toURI()
        ).toString()
        val arguments = K2JVMCompilerArguments().apply {
            this.destination = destination.toString()
            this.classpath = stdlibPath
            this.noStdlib = true
            this.noReflect = true
            this.jvmTarget = "21"
            this.languageVersion = "2.4"
            this.apiVersion = "2.4"
            this.pluginClasspaths = arrayOf(pluginPath)
            this.javaSourceRoots = arrayOf(javaSourceRoot.toString())
            this.freeArgs = listOf(source.toString())
        }

        val previousOutput = System.getProperty("aegis.kotlin.semantic.output")
        val previousProject = System.getProperty("aegis.kotlin.semantic.project")
        try {
            System.setProperty("aegis.kotlin.semantic.output", evidence.toString())
            System.setProperty("aegis.kotlin.semantic.project", workspace.toString())

            val messages = PrintingMessageCollector(
                System.err,
                MessageRenderer.PLAIN_RELATIVE_PATHS,
                false
            )
            val exitCode = K2JVMCompiler().exec(messages, Services.EMPTY, arguments)

            assertEquals(ExitCode.OK, exitCode)
            assertTrue(Files.exists(evidence), "The IR extension must emit semantic evidence.")

            val result = JsonParser.parseString(Files.readString(evidence)).asJsonObject
            val symbols = result.getAsJsonArray("symbols").map { it.asJsonObject }
            val relationships = result.getAsJsonArray("relationships").map { it.asJsonObject }

            assertTrue(symbols.any { it.get("qualifiedName").asString == "sample.Service" })
            assertTrue(symbols.any { it.get("qualifiedName").asString == "sample.User" })
            val userSymbol = symbols.single { it.get("qualifiedName").asString == "sample.User" }
            assertEquals("DataClass", userSymbol.get("declarationKind").asString)
            assertTrue(userSymbol.getAsJsonArray("modifiers").any { it.asString == "data" })
            assertTrue(symbols.any {
                it.get("kind").asInt == 8 &&
                    it.get("qualifiedName").asString == "sample.Audited"
            }, "Kotlin annotation classes must retain the normalized annotation symbol kind.")
            val typeAliasSymbols = symbols.filter { it.get("kind").asInt == 14 }
            assertTrue(
                typeAliasSymbols.any {
                    it.get("qualifiedName").asString == "sample.UserIdentifier" &&
                        it.get("declarationKind").asString == "TypeAlias" &&
                        it.get("expandedType").asString == "kotlin.String"
                },
                "Kotlin type aliases must remain explicit source declarations after IR generation. Found: " +
                    typeAliasSymbols.joinToString { it.toString() }
            )
            assertTrue(symbols.any {
                it.get("kind").asInt == 12 &&
                    it.get("qualifiedName").asString == "sample.User.id"
            })
            val extensionPropertyIds = symbols
                .filter { it.get("kind").asInt == 12 && it.get("qualifiedName").asString == "sample.label" }
                .map { it.get("id").asString }
                .distinct()
            assertEquals(2, extensionPropertyIds.size, "Extension property identity must include the receiver type.")
            val extensionPropertyReceivers = symbols
                .filter { it.get("kind").asInt == 12 && it.get("qualifiedName").asString == "sample.label" }
                .map { it.get("receiverType").asString }
                .toSet()
            assertEquals(setOf("sample.User", "kotlin.String"), extensionPropertyReceivers)

            val genericExtensionPropertyIds = symbols
                .filter { it.get("kind").asInt == 12 && it.get("qualifiedName").asString == "sample.labels" }
                .map { it.get("id").asString }
                .distinct()
            assertEquals(
                2,
                genericExtensionPropertyIds.size,
                "Generic receiver arguments must participate in extension-property identity."
            )

            val genericExtensionFunctionIds = symbols
                .filter { it.get("kind").asInt == 9 && it.get("qualifiedName").asString == "sample.select" }
                .map { it.get("id").asString }
                .distinct()
            assertEquals(
                2,
                genericExtensionFunctionIds.size,
                "Generic receiver arguments must participate in extension-function identity."
            )

            val localClassIds = symbols
                .filter { it.get("kind").asInt == 4 && it.get("name").asString == "Local" }
                .map { it.get("id").asString }
                .distinct()
            assertEquals(2, localClassIds.size, "Local classes must be scoped to their declaring functions.")

            val localFunctionIds = symbols
                .filter { it.get("kind").asInt == 9 && it.get("name").asString == "localCall" }
                .map { it.get("id").asString }
                .distinct()
            assertEquals(2, localFunctionIds.size, "Local functions must be scoped to their declaring functions.")

            assertTrue(symbols.any {
                it.get("kind").asInt == 9 &&
                    it.get("qualifiedName").asString == "sample.label" &&
                    it.get("declarationKind").asString == "ExtensionFunction" &&
                    it.get("receiverType").asString == "sample.User"
            })
            assertFalse(
                symbols.any {
                    it.get("qualifiedName").asString.startsWith("sample.User.")
                        && it.get("name").asString in setOf("copy", "component1", "equals", "hashCode", "toString")
                },
                "Compiler-generated data-class members must not be reported as source declarations."
            )
            assertFalse(
                symbols.any { it.get("name").asString == "getId" },
                "Compiler-generated property accessors must not become duplicate source symbols."
            )

            assertTrue(relationships.any {
                it.get("kind").asInt == 3 &&
                    it.get("sourceSymbolId").asString == "kotlin:type:sample.Service" &&
                    it.get("targetSymbolId").asString == "kotlin:type:interop.JavaContract"
            }, "A class implementing an external Java interface must be classified as Implements.")
            assertTrue(relationships.any {
                it.get("kind").asInt == 2 &&
                    it.get("sourceSymbolId").asString == "kotlin:type:sample.DerivedExecutable" &&
                    it.get("targetSymbolId").asString == "kotlin:type:sample.Executable"
            }, "An interface extending another interface must be classified as Inherits.")
            assertTrue(relationships.any {
                it.get("kind").asInt == 7 &&
                    it.get("sourceSymbolId").asString == "kotlin:type:sample.AuditedService" &&
                    it.get("targetSymbolId").asString == "kotlin:type:sample.Audited"
            }, "Annotation use must remain distinct from ordinary constructor calls.")
            val repeatedCalls = relationships.filter {
                it.get("kind").asInt == 4
                    && it.get("sourceSymbolId").asString == "kotlin:function:sample.exercise(sample.User,sample.Service)"
                    && it.get("targetSymbolId").asString == "kotlin:function:sample.Service.execute()"
            }
            assertEquals(2, repeatedCalls.size, "Each resolved call site must remain a distinct relationship.")
            assertTrue(
                repeatedCalls.all { it.getAsJsonArray("provenance").size() == 1 },
                "Each call-site relationship must retain only its own source provenance."
            )
            assertEquals(
                2,
                repeatedCalls.map { it.getAsJsonArray("provenance").single().toString() }.distinct().size,
                "Repeated calls must retain distinct source locations."
            )
            val repeatedCallIdPrefix =
                "kotlin:function:sample.exercise(sample.User,sample.Service)|4|kotlin:function:sample.Service.execute()|"
            assertTrue(
                repeatedCalls.all { it.get("id").asString.startsWith(repeatedCallIdPrefix) },
                "Call relationship identity must retain the source, relationship kind, and target prefix."
            )
            assertEquals(2, repeatedCalls.map { it.get("id").asString }.distinct().size)
            assertTrue(relationships.any {
                it.get("kind").asInt == 4 &&
                    it.get("sourceSymbolId").asString == "kotlin:function:sample.invokeWithLambda(sample.Service)" &&
                    it.get("targetSymbolId").asString == "kotlin:function:sample.Service.execute()"
            }, "Calls inside Kotlin lambdas must be attributed to their enclosing source declaration.")
            assertTrue(relationships.any {
                it.get("kind").asInt == 5 &&
                    it.get("targetSymbolId").asString == "kotlin:property:sample.User.id"
            }, "A Kotlin property read must resolve to the property declaration.")
            assertTrue(relationships.any {
                it.get("kind").asInt == 5 &&
                    it.get("sourceSymbolId").asString == "kotlin:function:sample.writeId(sample.User,kotlin.String)" &&
                    it.get("targetSymbolId").asString == "kotlin:property:sample.User.id"
            }, "A Kotlin property write must retain a reference to the property declaration.")
            assertFalse(
                symbols.any {
                    it.get("kind").asInt == 9 &&
                        it.get("qualifiedName").asString == "sample.User.id"
                },
                "Property accessors must not be emitted as duplicate function symbols."
            )
            assertTrue(relationships.any {
                it.get("kind").asInt == 4 &&
                    it.get("targetSymbolId").asString.contains("sample.label")
            }, "An extension call must resolve to its extension declaration.")

            val referenceConsumerId = symbols.single {
                it.get("qualifiedName").asString == "sample.ReferenceConsumer.inspect"
            }.get("id").asString
            val referenceTargets = relationships
                .filter {
                    it.get("sourceSymbolId").asString == referenceConsumerId &&
                        it.get("kind").asInt == 5
                }
                .map { it.get("targetSymbolId").asString }
                .toSet()
            assertTrue(
                "kotlin:function:sample.ReferenceTarget.transform()" in referenceTargets,
                "Callable references must be represented as References relationships."
            )
            assertTrue(
                "kotlin:property:sample.ReferenceTarget.property" in referenceTargets,
                "Property references must resolve to the property declaration."
            )
            assertTrue(
                "kotlin:type:sample.ReferenceTarget" in referenceTargets,
                "Class references must resolve to the class declaration."
            )
            assertTrue(
                "kotlin:type:sample.SharedRegistry" in referenceTargets,
                "Object singleton access must resolve to the object declaration."
            )
            assertTrue(
                referenceTargets.any { it.startsWith("kotlin:constructor:sample.ReferenceTarget") },
                "Constructor references must resolve to constructor symbols."
            )
            assertTrue(
                "kotlin:property:sample.ReferenceTarget.directField" in referenceTargets,
                "@JvmField reads and writes must resolve to their source property."
            )
            val externalJavaSymbols = symbols
                .filter { it.get("language").asString == "Java" }
                .map { it.get("kind").asInt.toString() + ":" + it.get("qualifiedName").asString }
            assertTrue(
                symbols.any {
                    it.get("kind").asInt == 11 &&
                        it.get("qualifiedName").asString == "interop.JavaRepository.label" &&
                        it.get("language").asString == "Java"
                },
                "External Java field references must create a normalized external field symbol. Actual Java symbols: " +
                    externalJavaSymbols.joinToString()
            )
            assertTrue(
                relationships.any {
                    it.get("kind").asInt == 5 &&
                        it.get("sourceSymbolId").asString.startsWith("kotlin:function:sample.readJavaField(") &&
                        it.get("targetSymbolId").asString == "kotlin:field:interop.JavaRepository.label"
                },
                "Java field reads from Kotlin must remain explicit references."
            )

            val externalJavaBeanGetter = symbols.single {
                it.get("kind").asInt == 9 &&
                    it.get("qualifiedName").asString == "interop.JavaRepository.getDisplayName" &&
                    it.get("language").asString == "Java"
            }
            assertEquals("Function", externalJavaBeanGetter.get("declarationKind").asString)
            assertTrue(
                relationships.any {
                    it.get("kind").asInt == 4 &&
                        it.get("sourceSymbolId").asString.startsWith("kotlin:function:sample.readJavaBeanProperty(") &&
                        it.get("targetSymbolId").asString == "kotlin:function:interop.JavaRepository.getDisplayName()"
                },
                "Kotlin synthetic property syntax must retain the underlying JavaBean getter method identity."
            )
            assertTrue(
                symbols.any {
                    it.get("kind").asInt == 11 &&
                        it.get("qualifiedName").asString == "sample.Direction.NORTH" &&
                        it.get("declarationKind").asString == "EnumEntry"
                },
                "Enum entries must remain explicit source symbols."
            )
            assertTrue(
                referenceTargets.any { it == "kotlin:field:sample.Direction.NORTH" },
                "Enum entry reads must produce a reference to the enum entry."
            )
            assertTrue(
                relationships.any {
                    it.get("kind").asInt == 4 &&
                        it.get("sourceSymbolId").asString.startsWith("kotlin:constructor:sample.ReferenceTarget") &&
                        it.get("targetSymbolId").asString.startsWith("kotlin:constructor:sample.ReferenceTarget")
                },
                "Secondary constructor delegation must remain a constructor relationship."
            )

            val overloadIds = symbols
                .filter { it.get("qualifiedName").asString.contains("sample.overload") }
                .map { it.get("id").asString }
                .distinct()
            assertEquals(2, overloadIds.size, "Overloaded functions need distinct deterministic identities.")

            val externalJavaLoad = symbols.single {
                it.get("language").asString == "Java" &&
                    it.get("qualifiedName").asString == "interop.JavaRepository.load"
            }
            assertEquals("interop", externalJavaLoad.get("containerName").asString)
            assertEquals("Package", externalJavaLoad.get("containerKind").asString)
            assertEquals(
                "kotlin:type:interop.JavaRepository",
                externalJavaLoad.get("containingSymbolId").asString
            )
            assertTrue(symbols.any {
                it.get("id").asString == externalJavaLoad.get("containingSymbolId").asString
            }, "External callable owners must be represented as normalized type symbols.")

            verifyJavaCanConsumeKotlinOutput(workspace, destination, stdlibPath)
        } finally {
            if (previousOutput == null) System.clearProperty("aegis.kotlin.semantic.output")
            else System.setProperty("aegis.kotlin.semantic.output", previousOutput)
            if (previousProject == null) System.clearProperty("aegis.kotlin.semantic.project")
            else System.setProperty("aegis.kotlin.semantic.project", previousProject)
            workspace.toFile().deleteRecursively()
        }
    }

    @Test
    fun `K2 JVM target compiles expect actual declarations and emits their relationship`() {
        val workspace = Files.createTempDirectory("aegis-kotlin-kmp-expect-actual-")
        val commonSourceRoot = workspace.resolve("src/commonMain/kotlin")
        val sharedSourceRoot = workspace.resolve("src/sharedMain/kotlin")
        val jvmSourceRoot = workspace.resolve("src/jvmMain/kotlin")
        val commonRoot = commonSourceRoot.resolve("sample")
        val sharedRoot = sharedSourceRoot.resolve("sample")
        val jvmRoot = jvmSourceRoot.resolve("sample")
        val commonSource = commonRoot.resolve("Platform.kt")
        val sharedSource = sharedRoot.resolve("SharedPlatform.kt")
        val jvmSource = jvmRoot.resolve("Platform.jvm.kt")
        val destination = workspace.resolve("classes")
        val evidence = workspace.resolve("semantic.json")
        Files.createDirectories(commonRoot)
        Files.createDirectories(sharedRoot)
        Files.createDirectories(jvmRoot)
        Files.createDirectories(destination)
        Files.writeString(commonSource, """
            package sample
            expect fun platformName(): String
        """.trimIndent())
        Files.writeString(sharedSource, """
            package sample
            expect fun sharedPlatformName(): String
        """.trimIndent())
        Files.writeString(jvmSource, """
            package sample
            actual fun platformName(): String = "jvm"
            actual fun sharedPlatformName(): String = "shared-jvm"
        """.trimIndent())

        val pluginPath = Path.of(
            KotlinWorkerPluginRegistrar::class.java.protectionDomain.codeSource.location.toURI()
        ).toString()
        val stdlibPath = Path.of(
            Unit::class.java.protectionDomain.codeSource.location.toURI()
        ).toString()
        val arguments = K2JVMCompilerArguments().apply {
            this.destination = destination.toString()
            this.classpath = stdlibPath
            this.noStdlib = true
            this.noReflect = true
            this.jvmTarget = "21"
            this.languageVersion = "2.4"
            this.apiVersion = "2.4"
            this.moduleName = "kmp-jvm-fixture"
            this.multiPlatform = true
            this.commonSources = arrayOf(commonSource.toString(), sharedSource.toString())
            this.pluginClasspaths = arrayOf(pluginPath)
            this.freeArgs = listOf(commonSource.toString(), sharedSource.toString(), jvmSource.toString())
        }

        val previousOutput = System.getProperty("aegis.kotlin.semantic.output")
        val previousProject = System.getProperty("aegis.kotlin.semantic.project")
        try {
            System.setProperty("aegis.kotlin.semantic.output", evidence.toString())
            System.setProperty("aegis.kotlin.semantic.project", workspace.toString())
            val messages = PrintingMessageCollector(System.err, MessageRenderer.PLAIN_RELATIVE_PATHS, false)
            val exitCode = K2JVMCompiler().exec(messages, Services.EMPTY, arguments)

            assertEquals(ExitCode.OK, exitCode)
            val compilerEvidence = JsonParser.parseString(Files.readString(evidence)).asJsonObject
            val result = KotlinExpectActualSourceCollector().reconcile(
                compilerEvidence,
                listOf(commonSource, sharedSource, jvmSource),
                listOf(commonSourceRoot, sharedSourceRoot),
                "jvm",
                false
            )
            val symbols = result.getAsJsonArray("symbols").map { it.asJsonObject }
            val expectId = "kotlin:function:sample.platformName()"
            val actualId = "$expectId#actual:jvmMain"
            assertTrue(symbols.any {
                it.get("id").asString == expectId
                    && it.getAsJsonArray("modifiers").any { modifier -> modifier.asString == "expect" }
            }, "Expected declaration evidence was not emitted: ${symbols.map { it.get("id").asString to it.getAsJsonArray("modifiers") }}")
            assertTrue(symbols.any {
                it.get("id").asString == actualId
                    && it.getAsJsonArray("modifiers").any { modifier -> modifier.asString == "actual" }
            })
            assertTrue(result.getAsJsonArray("relationships").any {
                it.asJsonObject.get("kind").asInt == 11
                    && it.asJsonObject.get("sourceSymbolId").asString == actualId
                    && it.asJsonObject.get("targetSymbolId").asString == expectId
            }, "KMP actual declarations must retain an explicit Actualizes relationship.")

            val sharedExpectId = "kotlin:function:sample.sharedPlatformName()"
            val sharedActualId = "$sharedExpectId#actual:jvmMain"
            assertTrue(symbols.any {
                it.get("id").asString == sharedExpectId
                    && it.getAsJsonArray("modifiers").any { modifier -> modifier.asString == "expect" }
            }, "Expect declarations in custom intermediate source sets must be retained.")
            assertTrue(symbols.any {
                it.get("id").asString == sharedActualId
                    && it.getAsJsonArray("modifiers").any { modifier -> modifier.asString == "actual" }
            }, "Actual declarations must be reconciled from custom intermediate source sets.")
            assertEquals(2, result.get("expectActualRelationshipCount").asInt)
        } finally {
            if (previousOutput == null) System.clearProperty("aegis.kotlin.semantic.output")
            else System.setProperty("aegis.kotlin.semantic.output", previousOutput)
            if (previousProject == null) System.clearProperty("aegis.kotlin.semantic.project")
            else System.setProperty("aegis.kotlin.semantic.project", previousProject)
            workspace.toFile().deleteRecursively()
        }
    }

    @Test
    fun springMvcAnnotationsProduceComposedServerEndpointEvidence() {
        val workspace = Files.createTempDirectory("aegis-kotlin-spring-endpoints-")
        val application = workspace.resolve("OrdersController.kt")
        val annotations = workspace.resolve("SpringAnnotations.kt")
        val destination = workspace.resolve("classes")
        val evidence = workspace.resolve("semantic.json")
        Files.createDirectories(destination)
        Files.writeString(
            annotations,
            """
            package org.springframework.web.bind.annotation

            enum class RequestMethod { GET, POST, PUT, DELETE, PATCH, HEAD, OPTIONS }

            @Target(AnnotationTarget.CLASS, AnnotationTarget.FUNCTION)
            annotation class RequestMapping(
                val value: String = "",
                val path: String = "",
                val method: Array<RequestMethod> = []
            )

            @Target(AnnotationTarget.FUNCTION)
            annotation class GetMapping(val value: String = "")

            @Target(AnnotationTarget.FUNCTION)
            annotation class PostMapping(val value: String = "")
            """.trimIndent()
        )
        val applicationSource = """
            package sample.api

            import org.springframework.web.bind.annotation.GetMapping
            import org.springframework.web.bind.annotation.PostMapping
            import org.springframework.web.bind.annotation.RequestMapping
            import org.springframework.web.bind.annotation.RequestMethod

            const val CONSTANT_ROUTE = "/constant"

            @RequestMapping("/api/orders")
            class OrdersController {
                @GetMapping("/{id}")
                fun getOrder(id: String): String = id

                @RequestMapping("/search", method = [RequestMethod.GET, RequestMethod.POST])
                fun search(): String = "search"

                @PostMapping(CONSTANT_ROUTE)
                fun create(): String = "created"

                @GetMapping("ROUTE_DOLLAR{orders.route}")
                fun dynamic(): String = "dynamic"
            }
            """.trimIndent().replace("ROUTE_DOLLAR", "\\" + '$')
        Files.writeString(application, applicationSource)

        val pluginPath = Path.of(
            KotlinWorkerPluginRegistrar::class.java.protectionDomain.codeSource.location.toURI()
        ).toString()
        val stdlibPath = Path.of(
            Unit::class.java.protectionDomain.codeSource.location.toURI()
        ).toString()
        val arguments = K2JVMCompilerArguments().apply {
            this.destination = destination.toString()
            this.classpath = stdlibPath
            this.noStdlib = true
            this.noReflect = true
            this.jvmTarget = "21"
            this.languageVersion = "2.4"
            this.apiVersion = "2.4"
            this.moduleName = "spring-endpoint-fixture"
            this.pluginClasspaths = arrayOf(pluginPath)
            this.freeArgs = listOf(application.toString(), annotations.toString())
        }

        val previousOutput = System.getProperty("aegis.kotlin.semantic.output")
        val previousProject = System.getProperty("aegis.kotlin.semantic.project")
        try {
            System.setProperty("aegis.kotlin.semantic.output", evidence.toString())
            System.setProperty("aegis.kotlin.semantic.project", workspace.toString())
            val messages = PrintingMessageCollector(System.err, MessageRenderer.PLAIN_RELATIVE_PATHS, false)
            val exitCode = K2JVMCompiler().exec(messages, Services.EMPTY, arguments)

            assertEquals(ExitCode.OK, exitCode)
            val result = JsonParser.parseString(Files.readString(evidence)).asJsonObject
            val endpoints = result.getAsJsonArray("serverApiEndpoints").map { it.asJsonObject }
            assertEquals(4, endpoints.size)

            val getOrder = endpoints.single { it.get("handlerIdentity").asString.contains("getOrder") }
            assertEquals("/api/orders/{id}", getOrder.get("routeTemplate").asString)
            assertEquals(listOf("GET"), getOrder.getAsJsonArray("httpMethods").map { it.asString })
            assertEquals(1, getOrder.get("resolutionStatus").asInt)

            val search = endpoints.single { it.get("handlerIdentity").asString.contains("search") }
            assertEquals("/api/orders/search", search.get("routeTemplate").asString)
            assertEquals(setOf("GET", "POST"), search.getAsJsonArray("httpMethods").map { it.asString }.toSet())

            val create = endpoints.single { it.get("handlerIdentity").asString.contains("create") }
            assertEquals("/api/orders/constant", create.get("routeTemplate").asString)
            assertEquals(1, create.get("resolutionStatus").asInt)

            val dynamic = endpoints.single { it.get("handlerIdentity").asString.contains("dynamic") }
            assertEquals("/api/orders/" + '$' + "{orders.route}", dynamic.get("routeTemplate").asString)
            assertEquals(3, dynamic.get("resolutionStatus").asInt)

            assertTrue(endpoints.all { it.get("language").asString == "Kotlin" })
            assertTrue(endpoints.all { it.get("framework").asString == "Spring MVC/WebFlux" })
            assertTrue(endpoints.all { it.get("modulePath").asString == workspace.toString() })
            assertTrue(endpoints.all { it.get("declarationEvidence").asString.contains("fun ") })
            assertTrue(endpoints.all { it.getAsJsonArray("routeCompositionEvidence").size() == 2 })
        } finally {
            if (previousOutput == null) System.clearProperty("aegis.kotlin.semantic.output")
            else System.setProperty("aegis.kotlin.semantic.output", previousOutput)
            if (previousProject == null) System.clearProperty("aegis.kotlin.semantic.project")
            else System.setProperty("aegis.kotlin.semantic.project", previousProject)
            workspace.toFile().deleteRecursively()
        }
    }

    @Test
    fun ktorRoutingDslProducesNestedServerEndpointEvidence() {
        val workspace = Files.createTempDirectory("aegis-kotlin-ktor-endpoints-")
        val application = workspace.resolve("KtorApplication.kt")
        val routing = workspace.resolve("KtorRouting.kt")
        val destination = workspace.resolve("classes")
        val evidence = workspace.resolve("semantic.json")
        Files.createDirectories(destination)
        Files.writeString(
            routing,
            """
            package io.ktor.server.routing

            class Route

            fun Route.route(path: String, build: Route.() -> Unit) {
                build()
            }

            fun Route.get(path: String, body: Route.() -> Unit) {
                body()
            }

            fun Route.post(path: String, body: Route.() -> Unit) {
                body()
            }

            fun routing(build: Route.() -> Unit): Route {
                val route = Route()
                route.build()
                return route
            }
            """.trimIndent()
        )
        Files.writeString(
            application,
            """
            package sample.ktor

            import io.ktor.server.routing.get
            import io.ktor.server.routing.post
            import io.ktor.server.routing.route
            import io.ktor.server.routing.routing

            fun module() {
                routing {
                    route("/api") {
                        route("/v1") {
                            get("/orders") {}
                            post("/orders") {}
                        }
                        get(dynamicRoute()) {}
                    }
                }
            }

            private fun dynamicRoute(): String = "/dynamic"
            """.trimIndent()
        )

        val pluginPath = Path.of(
            KotlinWorkerPluginRegistrar::class.java.protectionDomain.codeSource.location.toURI()
        ).toString()
        val stdlibPath = Path.of(
            Unit::class.java.protectionDomain.codeSource.location.toURI()
        ).toString()
        val arguments = K2JVMCompilerArguments().apply {
            this.destination = destination.toString()
            this.classpath = stdlibPath
            this.noStdlib = true
            this.noReflect = true
            this.jvmTarget = "21"
            this.languageVersion = "2.4"
            this.apiVersion = "2.4"
            this.moduleName = "ktor-endpoint-fixture"
            this.pluginClasspaths = arrayOf(pluginPath)
            this.freeArgs = listOf(application.toString(), routing.toString())
        }

        val previousOutput = System.getProperty("aegis.kotlin.semantic.output")
        val previousProject = System.getProperty("aegis.kotlin.semantic.project")
        try {
            System.setProperty("aegis.kotlin.semantic.output", evidence.toString())
            System.setProperty("aegis.kotlin.semantic.project", workspace.toString())
            val messages = PrintingMessageCollector(System.err, MessageRenderer.PLAIN_RELATIVE_PATHS, false)
            val exitCode = K2JVMCompiler().exec(messages, Services.EMPTY, arguments)

            assertEquals(ExitCode.OK, exitCode)
            val result = JsonParser.parseString(Files.readString(evidence)).asJsonObject
            val endpoints = result.getAsJsonArray("serverApiEndpoints").map { it.asJsonObject }
            val endpointSummary = endpoints.joinToString(" | ") { endpoint ->
                val methods = endpoint.getAsJsonArray("httpMethods").joinToString(",") { it.asString }
                methods + " " + endpoint.get("routeTemplate").asString +
                    " status=" + endpoint.get("resolutionStatus").asInt +
                    " evidence=" + endpoint.getAsJsonArray("routeCompositionEvidence").toString()
            }
            assertEquals(3, endpoints.size, endpointSummary)

            val getOrder = endpoints.singleOrNull {
                it.getAsJsonArray("httpMethods").single().asString == "GET"
                    && it.get("routeTemplate").asString == "/api/v1/orders"
            } ?: error("Missing nested Ktor GET route. Observed: " + endpointSummary)
            assertEquals(1, getOrder.get("resolutionStatus").asInt)
            assertEquals(3, getOrder.getAsJsonArray("routeCompositionEvidence").size())

            val postOrder = endpoints.singleOrNull {
                it.getAsJsonArray("httpMethods").single().asString == "POST"
            } ?: error("Missing Ktor POST route. Observed: " + endpointSummary)
            assertEquals("/api/v1/orders", postOrder.get("routeTemplate").asString)
            assertEquals(1, postOrder.get("resolutionStatus").asInt)

            val dynamic = endpoints.singleOrNull { it.get("resolutionStatus").asInt == 3 }
                ?: error("Missing dynamic Ktor route. Observed: " + endpointSummary)
            assertTrue(dynamic.get("routeTemplate").asString.startsWith("/api/"))
            assertTrue(dynamic.get("routeTemplate").asString.contains("dynamicRoute"))
            assertEquals(listOf("GET"), dynamic.getAsJsonArray("httpMethods").map { it.asString })

            assertTrue(endpoints.all { it.get("language").asString == "Kotlin" })
            assertTrue(endpoints.all { it.get("framework").asString == "Ktor" })
            assertTrue(endpoints.all { it.get("providerId").asString == "kotlin-k2-ktor" })
            assertTrue(endpoints.all { it.get("modulePath").asString == workspace.toString() })
            assertTrue(endpoints.all { Path.of(it.get("sourceFile").asString).toAbsolutePath().normalize() == application.toAbsolutePath().normalize() })
            assertTrue(endpoints.all { it.get("declarationEvidence").asString.contains("get(") || it.get("declarationEvidence").asString.contains("post(") })
        } finally {
            if (previousOutput == null) System.clearProperty("aegis.kotlin.semantic.output")
            else System.setProperty("aegis.kotlin.semantic.output", previousOutput)
            if (previousProject == null) System.clearProperty("aegis.kotlin.semantic.project")
            else System.setProperty("aegis.kotlin.semantic.project", previousProject)
            workspace.toFile().deleteRecursively()
        }
    }

    @Test
    fun `local declaration identities remain stable when source line offsets change`() {
        val workspace = Files.createTempDirectory("aegis-kotlin-local-identities-")
        val source = workspace.resolve("LocalDeclarations.kt")
        val firstOutput = workspace.resolve("first-semantic.json")
        val secondOutput = workspace.resolve("second-semantic.json")
        val firstClasses = workspace.resolve("first-classes")
        val secondClasses = workspace.resolve("second-classes")
        val sourceText = """
            package sample

            fun outer() {
                class LocalType
                fun localFunction(value: String): LocalType = LocalType()
                localFunction("value")
                listOf(1).forEach {
                    class LambdaLocal
                    LambdaLocal()
                }
            }
        """.trimIndent()

        try {
            Files.writeString(source, sourceText)
            val first = compileLocalDeclarationFixture(workspace, source, firstOutput, firstClasses)
            val firstIds = first.getAsJsonArray("symbols")
                .map { it.asJsonObject }
                .filter { it.get("name").asString in setOf("LocalType", "localFunction", "LambdaLocal") }
                .map { it.get("id").asString }
                .sorted()

            Files.writeString(source, "\n\n\n" + sourceText)
            val second = compileLocalDeclarationFixture(workspace, source, secondOutput, secondClasses)
            val secondIds = second.getAsJsonArray("symbols")
                .map { it.asJsonObject }
                .filter { it.get("name").asString in setOf("LocalType", "localFunction", "LambdaLocal") }
                .map { it.get("id").asString }
                .sorted()

            assertEquals(3, firstIds.size)
            assertEquals(3, firstIds.distinct().size)
            assertEquals(firstIds, secondIds)
        } finally {
            workspace.toFile().deleteRecursively()
        }
    }

    private fun compileLocalDeclarationFixture(
        workspace: Path,
        source: Path,
        evidence: Path,
        destination: Path
    ): com.google.gson.JsonObject {
        Files.createDirectories(destination)
        val pluginPath = Path.of(
            KotlinWorkerPluginRegistrar::class.java.protectionDomain.codeSource.location.toURI()
        ).toString()
        val stdlibPath = Path.of(
            Unit::class.java.protectionDomain.codeSource.location.toURI()
        ).toString()
        val arguments = K2JVMCompilerArguments().apply {
            this.destination = destination.toString()
            this.classpath = stdlibPath
            this.noStdlib = true
            this.noReflect = true
            this.jvmTarget = "21"
            this.languageVersion = "2.4"
            this.apiVersion = "2.4"
            this.moduleName = "local-identity-fixture"
            this.pluginClasspaths = arrayOf(pluginPath)
            this.freeArgs = listOf(source.toString())
        }

        val previousOutput = System.getProperty("aegis.kotlin.semantic.output")
        val previousProject = System.getProperty("aegis.kotlin.semantic.project")
        try {
            System.setProperty("aegis.kotlin.semantic.output", evidence.toString())
            System.setProperty("aegis.kotlin.semantic.project", workspace.toString())
            val messages = PrintingMessageCollector(
                System.err,
                MessageRenderer.PLAIN_RELATIVE_PATHS,
                false
            )
            val exitCode = K2JVMCompiler().exec(messages, Services.EMPTY, arguments)
            assertEquals(ExitCode.OK, exitCode)
            return JsonParser.parseString(Files.readString(evidence)).asJsonObject
        } finally {
            if (previousOutput == null) System.clearProperty("aegis.kotlin.semantic.output")
            else System.setProperty("aegis.kotlin.semantic.output", previousOutput)
            if (previousProject == null) System.clearProperty("aegis.kotlin.semantic.project")
            else System.setProperty("aegis.kotlin.semantic.project", previousProject)
        }
    }

    private fun verifyJavaCanConsumeKotlinOutput(
        workspace: Path,
        kotlinOutput: Path,
        stdlibPath: String
    ) {
        val javaCompiler = ToolProvider.getSystemJavaCompiler()
            ?: error("A JDK compiler is required for Java/Kotlin interoperability validation.")
        val javaSource = workspace.resolve("java-caller/interop/JavaCaller.java")
        val javaOutput = workspace.resolve("java-caller-classes")
        Files.createDirectories(javaSource.parent)
        Files.createDirectories(javaOutput)
        Files.writeString(
            javaSource,
            """
            package interop;

            public final class JavaCaller {
                public String call(sample.Service service, sample.User user) {
                    service.execute();
                    service.verify();
                    return sample.ApplicationKt.label(user, "id") + user.getId();
                }
            }
            """.trimIndent()
        )

        val fileManager = javaCompiler.getStandardFileManager(null, null, null)
        try {
            val compilationUnits = fileManager.getJavaFileObjectsFromPaths(
                listOf(
                    javaSource,
                    workspace.resolve("java/interop/JavaRepository.java"),
                    workspace.resolve("java/interop/JavaContract.java")
                )
            )
            val options = listOf(
                "-classpath",
                listOf(kotlinOutput.toString(), stdlibPath).joinToString(System.getProperty("path.separator")),
                "-d",
                javaOutput.toString()
            )
            val task = javaCompiler.getTask(null, fileManager, null, options, null, compilationUnits)
            assertTrue(task.call(), "Java source must resolve Kotlin classes, top-level functions and properties.")
        } finally {
            fileManager.close()
        }
    }
}
