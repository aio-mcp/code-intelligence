namespace AioMcp.Plugins.CodeIntelligence.Sdk.Grammar
{
    /// <summary>
    /// Semantic classification for AST nodes produced by grammar rules.
    /// </summary>
    /// <remarks>
    /// Grammar builders assign a node type with <c>.Node(AstNodeType.Function, ...)</c>. Symbol
    /// search and full-symbol retrieval use these types to find declarations across languages.
    /// </remarks>
    /// <example>
    /// <code>
    /// var function = Sequence(
    ///         Token.Text("function"),
    ///         Token.Exact(TokenKind.Identifier).As("name"),
    ///         Scope().As("body"))
    ///     .Node(AstNodeType.Function, "FunctionDeclaration", (context, fields) => new AstNode(
    ///         "FunctionDeclaration",
    ///         context.Start,
    ///         context.End,
    ///         children: [fields["name"], fields["body"]],
    ///         nodeType: AstNodeType.Function));
    /// </code>
    /// </example>
    public enum AstNodeType : ushort
    {
        /// <summary>No semantic node type has been assigned.</summary>
        Unknown = 0,

        /// <summary>A document or source-file root node.</summary>
        Document,

        /// <summary>A namespace declaration.</summary>
        Namespace,

        /// <summary>A module declaration.</summary>
        Module,

        /// <summary>A package declaration.</summary>
        Package,

        /// <summary>A class declaration.</summary>
        Class,

        /// <summary>An interface declaration.</summary>
        Interface,

        /// <summary>A struct declaration.</summary>
        Struct,

        /// <summary>An enum declaration.</summary>
        Enum,

        /// <summary>A record declaration.</summary>
        Record,

        /// <summary>A trait declaration.</summary>
        Trait,

        /// <summary>A free function declaration.</summary>
        Function,

        /// <summary>A method declaration belonging to a type.</summary>
        Method,

        /// <summary>A procedure or subroutine declaration.</summary>
        Procedure,

        /// <summary>A constructor declaration.</summary>
        Constructor,

        /// <summary>A destructor or finalizer declaration.</summary>
        Destructor,

        /// <summary>A property declaration.</summary>
        Property,

        /// <summary>A field declaration.</summary>
        Field,

        /// <summary>A variable declaration.</summary>
        Variable,

        /// <summary>A constant declaration.</summary>
        Constant,

        /// <summary>A parameter declaration.</summary>
        Parameter,

        /// <summary>A delegate or function-type declaration.</summary>
        Delegate,

        /// <summary>An event declaration.</summary>
        Event,

        /// <summary>A macro declaration.</summary>
        Macro,

        /// <summary>A lambda or anonymous function expression.</summary>
        Lambda,

        /// <summary>A type alias declaration.</summary>
        TypeAlias,

        /// <summary>A scoped block of statements.</summary>
        Block,

        /// <summary>A statement node.</summary>
        Statement,

        /// <summary>An expression node.</summary>
        Expression,

        /// <summary>An identifier node.</summary>
        Identifier,

        /// <summary>A literal value node.</summary>
        Literal
    }
}
