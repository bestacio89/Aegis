package org.aegis.worker

import org.jetbrains.kotlin.lexer.KotlinLexer
import org.jetbrains.kotlin.lexer.KtTokens
import java.nio.file.Files
import java.nio.file.Path

/**
 * Associates KDoc with K2 IR declarations using the Kotlin compiler's native lexer.
 * It recognizes only a KDoc comment followed by a declaration prefix consisting of
 * whitespace, annotations and modifiers; uncertain associations are never promoted
 * to undocumented or documented compliance.
 */
internal class KotlinDocumentationSyntaxAdapter : AutoCloseable {
    private val files = HashMap<String, List<LexicalToken>>()

    fun prepare(filePath: String): Boolean {
        val normalizedPath = normalizePath(filePath)
        if (files.containsKey(normalizedPath)) return true
        return try {
            val path = Path.of(normalizedPath)
            if (!Files.isRegularFile(path)) return false
            files[normalizedPath] = tokenize(Files.readString(path))
            true
        } catch (_: Exception) {
            false
        }
    }

    fun associationStatus(filePath: String, sourceOffset: Int, declarationName: String): Int {
        val tokens = files[normalizePath(filePath)] ?: return 0
        if (sourceOffset < 0 || declarationName.isBlank()) return 0

        val documentationIndex = tokens.indexOfLast { token ->
            token.isDocumentationComment && token.end <= sourceOffset
        }
        if (documentationIndex < 0) return 2

        val documentation = tokens[documentationIndex]
        val prefix = tokens.subList(documentationIndex + 1, tokens.indexOfFirstAfter(sourceOffset))
            .filter { it.start >= documentation.end && it.end <= sourceOffset }

        return when (classifyDeclarationPrefix(prefix, declarationName)) {
            PrefixStatus.Valid -> 1
            PrefixStatus.Separated -> 2
            PrefixStatus.Uncertain -> 0
        }
    }

    override fun close() {
        files.clear()
    }

    private fun tokenize(source: String): List<LexicalToken> {
        val lexer = KotlinLexer()
        lexer.start(source)
        val tokens = ArrayList<LexicalToken>()
        while (lexer.tokenType != null) {
            val tokenType = lexer.tokenType
            val start = lexer.tokenStart
            val end = lexer.tokenEnd
            tokens.add(
                LexicalToken(
                    source.substring(start, end),
                    start,
                    end,
                    tokenType == KtTokens.DOC_COMMENT,
                    tokenType == KtTokens.BLOCK_COMMENT || tokenType == KtTokens.EOL_COMMENT,
                    source.substring(start, end).all(Char::isWhitespace)
                )
            )
            lexer.advance()
        }
        return tokens
    }

    private fun classifyDeclarationPrefix(
        tokens: List<LexicalToken>,
        declarationName: String
    ): PrefixStatus {
        var insideAnnotation = false
        var annotationParenthesisDepth = 0
        var declarationStarted = false

        for (token in tokens) {
            if (token.isWhitespace) continue
            if (token.isComment || token.isDocumentationComment) return PrefixStatus.Separated

            val value = token.text
            if (value.startsWith("@")) {
                if (annotationParenthesisDepth != 0) continue
                insideAnnotation = true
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
                    value == "." || value == ":" || value == "*" || value.firstOrNull()?.isLetter() == true || value.startsWith("_") ->
                        continue
                    else -> insideAnnotation = false
                }
            }

            if (value in DeclarationModifiers)
                continue

            if (value in DeclarationKeywords || value == declarationName) {
                declarationStarted = true
                continue
            }

            if (value == "}" || value == "{" || value == ";" || value == "=" || declarationStarted)
                return PrefixStatus.Separated

            return PrefixStatus.Uncertain
        }

        return PrefixStatus.Valid
    }

    private fun List<LexicalToken>.indexOfFirstAfter(offset: Int): Int {
        val index = indexOfFirst { it.start >= offset }
        return if (index < 0) size else index
    }

    private fun normalizePath(path: String): String =
        Path.of(path).toAbsolutePath().normalize().toString()

    private data class LexicalToken(
        val text: String,
        val start: Int,
        val end: Int,
        val isDocumentationComment: Boolean,
        val isComment: Boolean,
        val isWhitespace: Boolean
    )

    private enum class PrefixStatus {
        Valid,
        Separated,
        Uncertain
    }

    private companion object {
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
