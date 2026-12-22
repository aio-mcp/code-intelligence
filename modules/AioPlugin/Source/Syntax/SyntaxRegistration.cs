using AioMcp.Plugins.CodeIntelligence.Sdk.Syntax;
using AioMcp.Plugins.CodeIntelligence.Sdk.Tokenisation;
using AioMcp.Plugins.CodeIntelligence.Tokenisation;

namespace AioMcp.Plugins.CodeIntelligence.Syntax
{
    /// <summary>
    /// Validates and forwards SDK syntax contributor registrations to the internal tokeniser registry.
    /// </summary>
    /// <remarks>
    /// Plugins implement <see cref="ISyntaxContributor"/> and receive this instance as an
    /// <see cref="ISyntaxRegistration"/>; they never interact with <see cref="Tokenizer"/> or
    /// <see cref="SyntaxRegistry"/> directly.
    /// </remarks>
    /// <example>
    /// <code>
    /// var registration = new SyntaxRegistration();
    /// registration.Register(new DotNetSyntaxContributor());
    ///
    /// var source = "class Foo { function bar() {} }";
    /// var buffer = new Token[32];
    /// var count = Tokenizer.Tokenize(source, buffer);
    /// </code>
    /// </example>
    internal sealed class SyntaxRegistration : ISyntaxRegistration
    {
        /// <summary>
        /// Invokes a contributor's syntax registration using this instance as the registration surface.
        /// </summary>
        /// <param name="contributor">The plugin syntax contributor to register.</param>
        /// <exception cref="ArgumentNullException">
        /// <paramref name="contributor"/> is <see langword="null"/>.
        /// </exception>
        /// <example>
        /// <code>
        /// var registration = new SyntaxRegistration();
        /// registration.Register(plugin);
        /// </code>
        /// </example>
        public void Register(ISyntaxContributor contributor)
        {
            ArgumentNullException.ThrowIfNull(contributor);
            contributor.RegisterTokenKinds(this);
        }

        /// <inheritdoc />
        public void When(string keyword, TokenKind tokenKind)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(keyword);

            if (tokenKind == TokenKind.None)
            {
                throw new ArgumentOutOfRangeException(nameof(tokenKind), "A token kind must be supplied.");
            }

            Tokenizer.RegisterKeyword(keyword, tokenKind);
        }

        /// <inheritdoc />
        public void RegisterStringType(char delimiter)
        {
            if (delimiter == '\0')
            {
                throw new ArgumentOutOfRangeException(nameof(delimiter), "A string delimiter cannot be the null character.");
            }

            Tokenizer.RegisterStringType(delimiter);
        }

        /// <inheritdoc />
        public void AddCustomStringReader(string prefix)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(prefix);
            Tokenizer.RegisterCustomStringReader(prefix, null);
        }

        /// <inheritdoc />
        public void AddCustomStringReader(string prefix, CustomStringReader reader)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(prefix);
            ArgumentNullException.ThrowIfNull(reader);
            Tokenizer.RegisterCustomStringReader(prefix, reader);
        }

        /// <inheritdoc />
        public void RegisterLineComment(string prefix)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(prefix);
            Tokenizer.RegisterLineComment(prefix);
        }

        /// <inheritdoc />
        public void RegisterBlockComment(string open, string close)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(open);
            ArgumentException.ThrowIfNullOrWhiteSpace(close);
            Tokenizer.RegisterBlockComment(open, close);
        }
    }
}
