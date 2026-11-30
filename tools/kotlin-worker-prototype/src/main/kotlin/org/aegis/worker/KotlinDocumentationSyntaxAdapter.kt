package org.aegis.worker

import org.jetbrains.kotlin.lexer.KotlinLexer
import org.jetbrains.kotlin.lexer.KtTokens
import java.nio.file.Files
import java.nio.file.Path

/**
 * Associates KDoc with K2 IR declarations using the Kotlin compiler's native lexer.
 * Only one source file is retained at a time; token storage is compact and bounded.
 * Uncertain associations are never promoted to documented or undocumented evidence.
 */
internal class KotlinDocumentationSyntaxAdapter : AutoCloseable {
    private var currentPath: String? = null
    private var currentFile: LexedFile? = null

    fun prepare(filePath: String): Boolean {
        val normalizedPath = normalizePath(filePath)
        if (normalizedPath == currentPath && currentFile != null) return true
        releaseCurrentFile()

        return try {
            val path = Path.of(normalizedPath)
            if (!Files.isRegularFile(path)) return false
            val source = Files.readString(path)
            val lexed = tokenize(source) ?: return false
            currentPath = normalizedPath
            currentFile = lexed
            true
        } catch (_: Exception) {
            false
        }
    }

    fun associationStatus(filePath: String, sourceOffset: Int, declarationName: String): Int {
        val normalizedPath = normalizePath(filePath)
        val file = currentFile?.takeIf { normalizedPath == currentPath } ?: return 0
        if (sourceOffset < 0 || declarationName.isBlank()) return 0

        var documentationIndex = -1
        for (index in 0 until file.tokenCount) {
            if (file.ends[index] <= sourceOffset
                && file.hasFlag(index, DocumentationCommentFlag)) {
                documentationIndex = index
            }
        }
        if (documentationIndex < 0) return 2

        return classifyDeclarationPrefix(file, documentationIndex, sourceOffset, declarationName)
    }

    fun release(filePath: String) {
        if (normalizePath(filePath) == currentPath) releaseCurrentFile()
    }

    override fun close() {
        releaseCurrentFile()
    }

    private fun classifyDeclarationPrefix(
        file: LexedFile,
        documentationIndex: Int,
        sourceOffset: Int,
        declarationName: String
    ): Int {
        var insideAnnotation = false
        var annotationParenthesisDepth = 0
        var declarationStarted = false

        for (index in documentationIndex + 1 until file.tokenCount) {
            val start = file.starts[index]
            val end = file.ends[index]
            if (start >= sourceOffset) break
            if (end > sourceOffset) continue
            if (file.hasFlag(index, WhitespaceFlag)) continue
            if (file.hasFlag(index, CommentFlag)
                || file.hasFlag(index, DocumentationCommentFlag)) return 2

            val value = file.source.substring(start, end)
            if (value.startsWith("@")) {
                if (annotationParenthesisDepth == 0) insideAnnotation = true
                continue
            }

            if (insideAnnotation) {
                when {
                    value == "(" -> {
                        annotationParenthesisDepth++
                        continue
                    }
                    value == ")" && annotationParenthesisDepth > 0 -> {
                        annotationParenthesisDepth--
                        if (annotationParenthesisDepth == 0) insideAnnotation = false
                        continue
                    }
                    annotationParenthesisDepth > 0 -> continue
                    value in DeclarationModifiers || value in DeclarationKeywords -> insideAnnotation = false
                    value == "." || value == ":" || value == "*" ||
                        value.firstOrNull()?.isLetter() == true || value.startsWith("_") -> continue
                    else -> insideAnnotation = false
                }
            }

            if (value in DeclarationModifiers) continue
            if (value in DeclarationKeywords || value == declarationName) {
                declarationStarted = true
                continue
            }

            if (value == "}" || value == "{" || value == ";" || value == "=" || declarationStarted)
                return 2

            return 0
        }

        return 1
    }

    private fun tokenize(source: String): LexedFile? {
        var starts = IntArray(4096)
        var ends = IntArray(4096)
        var flags = ByteArray(4096)
        var count = 0
        val lexer = KotlinLexer()
        lexer.start(source)

        while (lexer.tokenType != null) {
            if (count == MaximumTokensPerFile) return null
            if (count == starts.size) {
                val newSize = (starts.size * 2).coerceAtMost(MaximumTokensPerFile)
                starts = starts.copyOf(newSize)
                ends = ends.copyOf(newSize)
                flags = flags.copyOf(newSize)
            }

            val tokenType = lexer.tokenType
            val start = lexer.tokenStart
            val end = lexer.tokenEnd
            val tokenText = source.substring(start, end)
            var tokenFlags: Byte = 0
            if (tokenType == KtTokens.DOC_COMMENT)
                tokenFlags = (tokenFlags.toInt() or DocumentationCommentFlag.toInt()).toByte()
            if (tokenType == KtTokens.BLOCK_COMMENT || tokenType == KtTokens.EOL_COMMENT)
                tokenFlags = (tokenFlags.toInt() or CommentFlag.toInt()).toByte()
            if (tokenText.all { it.isWhitespace() })
                tokenFlags = (tokenFlags.toInt() or WhitespaceFlag.toInt()).toByte()

            starts[count] = start
            ends[count] = end
            flags[count] = tokenFlags
            count++
            lexer.advance()
        }

        return LexedFile(source, starts.copyOf(count), ends.copyOf(count), flags.copyOf(count))
    }

    private fun releaseCurrentFile() {
        currentPath = null
        currentFile = null
    }

    private fun normalizePath(path: String): String =
        Path.of(path).toAbsolutePath().normalize().toString()

    private class LexedFile(
        val source: String,
        val starts: IntArray,
        val ends: IntArray,
        private val flags: ByteArray
    ) {
        val tokenCount: Int
            get() = starts.size

        fun hasFlag(index: Int, flag: Byte): Boolean =
            flags[index].toInt() and flag.toInt() != 0
    }

    private companion object {
        const val MaximumTokensPerFile = 1_000_000
        const val DocumentationCommentFlag: Byte = 1
        const val CommentFlag: Byte = 2
        const val WhitespaceFlag: Byte = 4

        val DeclarationModifiers = setOf(
            "public", "private", "protected", "internal",
            "expect", "actual", "open", "final", "abstract",
            "sealed", "data", "annotation", "enum", "value",
            "inner", "override", "suspend", "inline", "operator",
            "infix", "tailrec", "external", "const", "lateinit",
            "crossinline", "noinline", "reified"
        )

        val DeclarationKeywords = setOf(
            "class", "interface", "object", "fun", "val", "var",
            "typealias", "constructor"
        )
    }
}
