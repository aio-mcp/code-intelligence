namespace AioMcp.Plugins.CodeIntelligence.Sdk.Tokenisation
{
    /// <summary>
    /// Classifies a lexical token produced by the code intelligence tokeniser.
    /// </summary>
    /// <remarks>
    /// The enum uses a <see cref="byte"/> underlying type so token structs stay compact.
    /// Plugins map keywords to the <c>Keyword*</c> values through <c>ISyntaxContributor</c>;
    /// literal, comment, and structural values are emitted by the tokeniser itself.
    /// </remarks>
    /// <example>
    /// <code>
    /// registration.When("function", TokenKind.KeywordFunction);
    /// registration.When("class", TokenKind.KeywordClass);
    /// </code>
    /// </example>
    public enum TokenKind : byte
    {
        /// <summary>No token kind has been assigned.</summary>
        None = 0,

        /// <summary>An identifier that is not a registered keyword.</summary>
        Identifier,

        /// <summary>A keyword registered without a more specific classification.</summary>
        Keyword,

        /// <summary>A numeric literal.</summary>
        Number,

        /// <summary>A string literal, including quoted, template, verbatim, and raw forms.</summary>
        String,

        /// <summary>A single-quoted character or string literal.</summary>
        Character,

        /// <summary>A single-line comment.</summary>
        LineComment,

        /// <summary>A delimited block comment.</summary>
        BlockComment,

        /// <summary>A documentation comment such as <c>///</c>, <c>//!</c>, or <c>/** */</c>.</summary>
        DocumentationComment,

        /// <summary>Structural punctuation such as brackets, braces, commas, and semicolons.</summary>
        Punctuation,

        /// <summary>An operator symbol.</summary>
        Operator,

        /// <summary>Represents the <c>function</c> keyword.</summary>
        KeywordFunction,

        /// <summary>Represents the <c>class</c> keyword.</summary>
        KeywordClass,

        /// <summary>Represents the <c>interface</c> keyword.</summary>
        KeywordInterface,

        /// <summary>Represents the <c>struct</c> keyword.</summary>
        KeywordStruct,

        /// <summary>Represents the <c>enum</c> keyword.</summary>
        KeywordEnum,

        /// <summary>Represents the <c>record</c> keyword.</summary>
        KeywordRecord,

        /// <summary>Represents the <c>namespace</c> keyword.</summary>
        KeywordNamespace,

        /// <summary>Represents the <c>module</c> keyword.</summary>
        KeywordModule,

        /// <summary>Represents the <c>package</c> keyword.</summary>
        KeywordPackage,

        /// <summary>Represents the <c>using</c> keyword.</summary>
        KeywordUsing,

        /// <summary>Represents the <c>import</c> keyword.</summary>
        KeywordImport,

        /// <summary>Represents the <c>export</c> keyword.</summary>
        KeywordExport,

        /// <summary>Represents the <c>include</c> keyword.</summary>
        KeywordInclude,

        /// <summary>Represents the <c>public</c> keyword.</summary>
        KeywordPublic,

        /// <summary>Represents the <c>private</c> keyword.</summary>
        KeywordPrivate,

        /// <summary>Represents the <c>protected</c> keyword.</summary>
        KeywordProtected,

        /// <summary>Represents the <c>internal</c> keyword.</summary>
        KeywordInternal,

        /// <summary>Represents the <c>static</c> keyword.</summary>
        KeywordStatic,

        /// <summary>Represents the <c>abstract</c> keyword.</summary>
        KeywordAbstract,

        /// <summary>Represents the <c>virtual</c> keyword.</summary>
        KeywordVirtual,

        /// <summary>Represents the <c>override</c> keyword.</summary>
        KeywordOverride,

        /// <summary>Represents the <c>sealed</c> keyword.</summary>
        KeywordSealed,

        /// <summary>Represents the <c>readonly</c> keyword.</summary>
        KeywordReadonly,

        /// <summary>Represents the <c>const</c> keyword.</summary>
        KeywordConst,

        /// <summary>Represents the <c>mutable</c> keyword.</summary>
        KeywordMutable,

        /// <summary>Represents the <c>extern</c> keyword.</summary>
        KeywordExtern,

        /// <summary>Represents the <c>partial</c> keyword.</summary>
        KeywordPartial,

        /// <summary>Represents the <c>async</c> keyword.</summary>
        KeywordAsync,

        /// <summary>Represents the <c>await</c> keyword.</summary>
        KeywordAwait,

        /// <summary>Represents the <c>unsafe</c> keyword.</summary>
        KeywordUnsafe,

        /// <summary>Represents the <c>volatile</c> keyword.</summary>
        KeywordVolatile,

        /// <summary>Represents the <c>implicit</c> keyword.</summary>
        KeywordImplicit,

        /// <summary>Represents the <c>explicit</c> keyword.</summary>
        KeywordExplicit,

        /// <summary>Represents the <c>let</c> keyword.</summary>
        KeywordLet,

        /// <summary>Represents the <c>var</c> keyword.</summary>
        KeywordVar,

        /// <summary>Represents the <c>val</c> keyword.</summary>
        KeywordVal,

        /// <summary>Represents the <c>if</c> keyword.</summary>
        KeywordIf,

        /// <summary>Represents the <c>else</c> keyword.</summary>
        KeywordElse,

        /// <summary>Represents the <c>for</c> keyword.</summary>
        KeywordFor,

        /// <summary>Represents the <c>foreach</c> keyword.</summary>
        KeywordForeach,

        /// <summary>Represents the <c>while</c> keyword.</summary>
        KeywordWhile,

        /// <summary>Represents the <c>do</c> keyword.</summary>
        KeywordDo,

        /// <summary>Represents the <c>switch</c> keyword.</summary>
        KeywordSwitch,

        /// <summary>Represents the <c>case</c> keyword.</summary>
        KeywordCase,

        /// <summary>Represents the <c>default</c> keyword.</summary>
        KeywordDefault,

        /// <summary>Represents the <c>break</c> keyword.</summary>
        KeywordBreak,

        /// <summary>Represents the <c>continue</c> keyword.</summary>
        KeywordContinue,

        /// <summary>Represents the <c>return</c> keyword.</summary>
        KeywordReturn,

        /// <summary>Represents the <c>yield</c> keyword.</summary>
        KeywordYield,

        /// <summary>Represents the <c>throw</c> keyword.</summary>
        KeywordThrow,

        /// <summary>Represents the <c>try</c> keyword.</summary>
        KeywordTry,

        /// <summary>Represents the <c>catch</c> keyword.</summary>
        KeywordCatch,

        /// <summary>Represents the <c>finally</c> keyword.</summary>
        KeywordFinally,

        /// <summary>Represents the <c>goto</c> keyword.</summary>
        KeywordGoto,

        /// <summary>Represents the <c>when</c> keyword.</summary>
        KeywordWhen,

        /// <summary>Represents the <c>with</c> keyword.</summary>
        KeywordWith,

        /// <summary>Represents the <c>match</c> keyword.</summary>
        KeywordMatch,

        /// <summary>Represents the <c>new</c> keyword.</summary>
        KeywordNew,

        /// <summary>Represents the <c>this</c> keyword.</summary>
        KeywordThis,

        /// <summary>Represents the <c>super</c> keyword.</summary>
        KeywordSuper,

        /// <summary>Represents the <c>base</c> keyword.</summary>
        KeywordBase,

        /// <summary>Represents the <c>extends</c> keyword.</summary>
        KeywordExtends,

        /// <summary>Represents the <c>implements</c> keyword.</summary>
        KeywordImplements,

        /// <summary>Represents the <c>inherits</c> keyword.</summary>
        KeywordInherits,

        /// <summary>Represents the <c>delegate</c> keyword.</summary>
        KeywordDelegate,

        /// <summary>Represents the <c>event</c> keyword.</summary>
        KeywordEvent,

        /// <summary>Represents the <c>operator</c> keyword.</summary>
        KeywordOperator,

        /// <summary>Represents the <c>get</c> keyword.</summary>
        KeywordGet,

        /// <summary>Represents the <c>set</c> keyword.</summary>
        KeywordSet,

        /// <summary>Represents the <c>init</c> keyword.</summary>
        KeywordInit,

        /// <summary>Represents the <c>void</c> keyword.</summary>
        KeywordVoid,

        /// <summary>Represents the <c>null</c> keyword.</summary>
        KeywordNull,

        /// <summary>Represents the <c>true</c> keyword.</summary>
        KeywordTrue,

        /// <summary>Represents the <c>false</c> keyword.</summary>
        KeywordFalse,

        /// <summary>Represents the <c>type</c> keyword.</summary>
        KeywordType,

        /// <summary>Represents the <c>alias</c> keyword.</summary>
        KeywordAlias,

        /// <summary>Represents the <c>trait</c> keyword.</summary>
        KeywordTrait,

        /// <summary>Represents the <c>where</c> keyword.</summary>
        KeywordWhere,

        /// <summary>Represents the <c>in</c> keyword.</summary>
        KeywordIn,

        /// <summary>Represents the <c>out</c> keyword.</summary>
        KeywordOut,

        /// <summary>Represents the <c>ref</c> keyword.</summary>
        KeywordRef,

        /// <summary>Represents the <c>is</c> keyword.</summary>
        KeywordIs,

        /// <summary>Represents the <c>as</c> keyword.</summary>
        KeywordAs,

        /// <summary>Represents the <c>of</c> keyword.</summary>
        KeywordOf,

        /// <summary>Represents the <c>def</c> keyword.</summary>
        KeywordDef,

        /// <summary>Represents the <c>lambda</c> keyword.</summary>
        KeywordLambda,

        /// <summary>Represents the <c>macro</c> keyword.</summary>
        KeywordMacro,

        /// <summary>Represents the <c>template</c> keyword.</summary>
        KeywordTemplate,

        /// <summary>Represents the <c>typedef</c> keyword.</summary>
        KeywordTypedef
    }
}
