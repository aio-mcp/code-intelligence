using AioMcp.Plugins.CodeIntelligence.Sdk.Grammar;

namespace AioMcp.Plugins.CodeIntelligence.Grammar
{
    /// <summary>
    /// Process-wide grammar engine facade used by the plugin and by language grammar contributors.
    /// </summary>
    /// <remarks>
    /// Language contributors implement <see cref="IGrammarContributor"/> and register rules through the
    /// engine. The underlying engine compiles rules lazily and is thread-safe for concurrent parses.
    /// </remarks>
    internal static class GrammarRuntime
    {
        private static readonly object Gate = new();
        private static GrammarEngine s_engine = new();

        /// <summary>Gets the current grammar engine instance.</summary>
        internal static GrammarEngine Engine => Volatile.Read(ref s_engine);

        /// <summary>
        /// Invokes a contributor and registers all grammar rules it contributes.
        /// </summary>
        /// <param name="contributor">The language grammar contributor to register.</param>
        internal static void Register(IGrammarContributor contributor)
        {
            ArgumentNullException.ThrowIfNull(contributor);
            contributor.RegisterGrammar(Engine);
        }

        /// <summary>
        /// Replaces the current engine with a fresh empty one. Intended for isolated tests.
        /// </summary>
        internal static void Reset()
        {
            lock (Gate)
            {
                Volatile.Write(ref s_engine, new GrammarEngine());
            }
        }
    }
}
