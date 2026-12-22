using System;

namespace AioMcp.Plugins.CodeIntelligence.Sdk.Syntax
{
    /// <summary>
    /// Reads a custom prefixed string literal starting at a known content offset.
    /// </summary>
    /// <param name="source">The full source span being tokenised.</param>
    /// <param name="contentStart">The index immediately after the matched string prefix.</param>
    /// <returns>
    /// The exclusive end index of the literal, or <c>-1</c> to fall back to default scanning.
    /// </returns>
    /// <remarks>
    /// The delegate is invoked only when its registered prefix matches at the current position.
    /// It must not allocate or mutate the source. Returning an index outside
    /// <c>[contentStart, source.Length]</c> is treated as a fallback request.
    /// </remarks>
    /// <example>
    /// <code>
    /// static int ReadSingleQuoted(ReadOnlySpan&lt;char&gt; source, int contentStart)
    /// {
    ///     var index = contentStart;
    ///     while (index &lt; source.Length &amp;&amp; source[index] != '\'')
    ///     {
    ///         index++;
    ///     }
    ///
    ///     return index &lt; source.Length ? index + 1 : index;
    /// }
    /// </code>
    /// </example>
    public delegate int CustomStringReader(ReadOnlySpan<char> source, int contentStart);
}
