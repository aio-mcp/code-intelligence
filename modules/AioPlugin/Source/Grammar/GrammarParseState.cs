using System.Buffers;
using AioMcp.Plugins.CodeIntelligence.Sdk.Grammar;
using AioMcp.Plugins.CodeIntelligence.Tokenisation;
using Token = AioMcp.Plugins.CodeIntelligence.Tokenisation.Token;

namespace AioMcp.Plugins.CodeIntelligence.Grammar
{
    /// <summary>One aliased capture recorded on the parse arena stack.</summary>
    internal readonly struct CaptureEntry
    {
        internal CaptureEntry(string alias, AstNode node)
        {
            Alias = alias;
            Node = node;
        }

        internal string Alias { get; }

        internal AstNode Node { get; }
    }

    /// <summary>
    /// Stack-only parse state backed by pooled arena arrays for captures and child nodes.
    /// </summary>
    internal ref struct GrammarParseState
    {
        private readonly Token[] _tokens;
        private readonly int _tokenCount;
        private readonly ReadOnlySpan<char> _source;
        private CaptureEntry[] _captures;
        private AstNode?[] _nodes;
        private bool _disposed;

        internal GrammarParseState(Token[] tokens, int tokenCount, ReadOnlySpan<char> source)
        {
            _tokens = tokens;
            _tokenCount = tokenCount;
            _source = source;
            _captures = ArrayPool<CaptureEntry>.Shared.Rent(System.Math.Max(16, tokenCount));
            _nodes = ArrayPool<AstNode?>.Shared.Rent(System.Math.Max(16, tokenCount));
            Position = 0;
            CaptureCount = 0;
            NodeCount = 0;
            Depth = 0;
            _disposed = false;
        }

        internal ReadOnlySpan<char> Source => _source;

        internal int TokenCount => _tokenCount;

        internal int Position;

        internal int CaptureCount;

        internal int NodeCount;

        internal int Depth;

        internal Token GetToken(int index) => _tokens[index];

        internal CaptureEntry GetCapture(int index) => _captures[index];

        internal AstNode? GetNode(int index) => _nodes[index];

        internal void PushCapture(string alias, AstNode node)
        {
            if (CaptureCount == _captures.Length)
            {
                var next = ArrayPool<CaptureEntry>.Shared.Rent(_captures.Length * 2);
                System.Array.Copy(_captures, next, _captures.Length);
                ArrayPool<CaptureEntry>.Shared.Return(_captures);
                _captures = next;
            }

            _captures[CaptureCount++] = new CaptureEntry(alias, node);
        }

        internal void PushNode(AstNode node)
        {
            if (NodeCount == _nodes.Length)
            {
                var next = ArrayPool<AstNode?>.Shared.Rent(_nodes.Length * 2);
                System.Array.Copy(_nodes, next, _nodes.Length);
                ArrayPool<AstNode?>.Shared.Return(_nodes);
                _nodes = next;
            }

            _nodes[NodeCount++] = node;
        }

        internal void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            ArrayPool<CaptureEntry>.Shared.Return(_captures);
            ArrayPool<AstNode?>.Shared.Return(_nodes);
        }
    }
}
