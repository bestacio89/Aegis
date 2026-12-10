package org.aegis.worker

import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test
import java.nio.file.Files
import java.nio.file.Path

class KotlinDocumentationSyntaxAdapterTests {
    @Test
    fun `associates KDoc with declarations across annotations`(@org.junit.jupiter.api.io.TempDir temporaryDirectory: Path) {
        val sourceFile = temporaryDirectory.resolve("DocumentationFixture.kt")
        val source = """
            /** Service API documentation. */
            @Deprecated("Use replacement")
            public class DocumentationFixture {
                /** Operation documentation. */
                @Deprecated("Use replacement")
                public fun documentedOperation() {}

                public fun undocumentedOperation() {}
            }
        """.trimIndent()
        Files.writeString(sourceFile, source)

        KotlinDocumentationSyntaxAdapter().use { adapter ->
            assertTrue(adapter.prepare(sourceFile.toString()))
            assertEquals(1, adapter.associationStatus(
                sourceFile.toString(), source.indexOf("class DocumentationFixture"), "DocumentationFixture"))
            assertEquals(1, adapter.associationStatus(
                sourceFile.toString(), source.indexOf("fun documentedOperation"), "documentedOperation"))
            assertEquals(2, adapter.associationStatus(
                sourceFile.toString(), source.indexOf("fun undocumentedOperation"), "undocumentedOperation"))
        }
    }
}
