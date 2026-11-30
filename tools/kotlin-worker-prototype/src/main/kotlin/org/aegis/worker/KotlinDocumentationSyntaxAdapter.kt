package org.aegis.worker

import org.jetbrains.kotlin.CoreEnvironmentDeprecation
import org.jetbrains.kotlin.cli.jvm.compiler.EnvironmentConfigFiles
import org.jetbrains.kotlin.cli.jvm.compiler.KotlinCoreEnvironment
import org.jetbrains.kotlin.com.intellij.openapi.util.Disposer
import org.jetbrains.kotlin.com.intellij.psi.util.PsiTreeUtil
import org.jetbrains.kotlin.config.CompilerConfiguration
import org.jetbrains.kotlin.psi.KtClassOrObject
import org.jetbrains.kotlin.psi.KtDeclaration
import org.jetbrains.kotlin.psi.KtFile
import org.jetbrains.kotlin.psi.KtNamedDeclaration
import org.jetbrains.kotlin.psi.KtPsiFactory
import java.nio.file.Files
import java.nio.file.Path

/**
 * Associates KDoc with K2 IR declarations through Kotlin PSI source syntax.
 * The parser environment is owned by one semantic worker invocation and is
 * disposed after the module result has been serialized.
 */
@OptIn(CoreEnvironmentDeprecation::class, CompilerConfiguration.Internals::class)
internal class KotlinDocumentationSyntaxAdapter : AutoCloseable {
    private val disposable = Disposer.newDisposable()
    private val environment = KotlinCoreEnvironment.createForProduction(
        disposable,
        CompilerConfiguration(),
        EnvironmentConfigFiles.JVM_CONFIG_FILES
    )
    private val psiFactory = KtPsiFactory(environment.project, false)
    private val parsedFiles = HashMap<String, KtFile>()

    fun prepare(filePath: String): Boolean {
        val normalizedPath = normalizePath(filePath)
        if (parsedFiles.containsKey(normalizedPath)) return true
        return try {
            val path = Path.of(normalizedPath)
            if (!Files.isRegularFile(path)) return false
            parsedFiles[normalizedPath] = psiFactory.createFile(path.fileName.toString(), Files.readString(path))
            true
        } catch (_: Exception) {
            false
        }
    }

    fun associationStatus(filePath: String, sourceOffset: Int, declarationName: String): Int {
        val file = parsedFiles[normalizePath(filePath)] ?: return 0
        if (sourceOffset < 0) return 0

        if (declarationName == "<init>") {
            val containingClass = PsiTreeUtil.findChildrenOfType(file, KtClassOrObject::class.java)
                .filter { it.textRange.containsOffset(sourceOffset) }
                .minByOrNull { it.textRange.length }
                ?: return 0
            return if (containingClass.docComment != null) 1 else 2
        }

        if (declarationName.isBlank()) return 0
        val candidates = PsiTreeUtil.findChildrenOfType(file, KtDeclaration::class.java)
            .filter { declaration ->
                (declaration as? KtNamedDeclaration)?.name == declarationName
                    && (declaration.textRange.startOffset == sourceOffset
                        || declaration.textRange.containsOffset(sourceOffset))
            }
            .sortedBy { it.textRange.length }
        if (candidates.isEmpty()) return 0
        if (candidates.size > 1 && candidates[0].textRange.length == candidates[1].textRange.length) return 3
        val declaration = candidates.first()
        if (declaration.docComment != null) return 1
        val parentClass = declaration.parent as? KtClassOrObject
        return if (parentClass?.docComment != null) 1 else 2
    }

    override fun close() {
        parsedFiles.clear()
        Disposer.dispose(disposable)
    }

    private fun normalizePath(path: String): String =
        Path.of(path).toAbsolutePath().normalize().toString()
}
