using AioMcp.Plugins.CodeIntelligence.Sdk.Syntax;
using AioMcp.Plugins.CodeIntelligence.Sdk.Tokenisation;
using AioMcp.Plugins.CodeIntelligence.Tokenisation;

namespace AioMcp.Plugins.CodeIntelligence.Syntax
{
    /// <summary>
    /// Bridges SDK syntax contributors to the internal tokeniser keyword registry.
    /// </summary>
    /// <remarks>
    /// Plugins implement <see cref="ISyntaxContributor"/> and receive a registration callback; they never
    /// interact with <see cref="Tokenizer"/> or <see cref="KeywordRegistry"/> directly.
    /// </remarks>
    /// <example>
    /// <code>
    /// var mediator = new SyntaxMediator();
    /// mediator.Register(new JavaScriptSyntaxContributor());
    ///
    /// var source = "class Foo { function bar() {} }";
    /// var buffer = new Token[32];
    /// var count = Tokenizer.Tokenize(source, buffer);
    /// </code>
    /// </example>
    internal sealed class SyntaxMediator
    {
        /// <summary>
        /// Invokes a contributor's keyword registration using this mediator's registration callback.
        /// </summary>
        /// <param name="contributor">The plugin syntax contributor to register.</param>
        /// <exception cref="ArgumentNullException">
        /// <paramref name="contributor"/> is <see langword="null"/>.
        /// </exception>
        /// <example>
        /// <code>
        /// var mediator = new SyntaxMediator();
        /// mediator.Register(plugin);
        /// </code>
        /// </example>
        public void Register(ISyntaxContributor contributor)
        {
            ArgumentNullException.ThrowIfNull(contributor);
            contributor.RegisterTokenKinds(On);
        }

        /// <summary>
        /// Validates and forwards a keyword mapping to the tokeniser.
        /// </summary>
        /// <param name="keyword">The exact, case-sensitive keyword text to register.</param>
        /// <param name="tokenKind">The token kind emitted for the keyword; must not be <see cref="TokenKind.None"/>.</param>
        /// <exception cref="ArgumentException">
        /// <paramref name="keyword"/> is <see langword="null"/>, empty, or whitespace.
        /// </exception>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="tokenKind"/> is <see cref="TokenKind.None"/>.
        /// </exception>
        /// <example>
        /// <code>
        /// mediator.On("function", TokenKind.KeywordFunction);
        /// </code>
        /// </example>
        public void On(string keyword, TokenKind tokenKind)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(keyword);

            if (tokenKind == TokenKind.None)
            {
                throw new ArgumentOutOfRangeException(nameof(tokenKind), "A token kind must be supplied.");
            }

            Tokenizer.RegisterKeyword(keyword, tokenKind);
        }
    }
}
