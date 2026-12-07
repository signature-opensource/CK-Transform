using CK.Core;
using CK.Transform.Core;
using System;
using System.Collections.Generic;

namespace CK.Xml.Transform;

/// <summary>
/// Strict XML analyzer: the text must be well-formed (an end tag must close the last opened element, an attribute
/// appears once in its element), but it can be a fragment (zero or more elements, text around them).
/// <para>
/// The source text is kept exactly: the white spaces between the markup and the comments (<c>&lt;!-- ... --&gt;</c>) are
/// trivias. The text content is a token from its first to its last non white space character; a CDATA section is text
/// content too. The XML declaration, the processing instructions and the DOCTYPE are opaque tokens. The tokens are
/// described by <see cref="XmlTokenTypeExtensions"/>.
/// </para>
/// <para>
/// The parse produces the tokens only: this analyzer is a <see cref="ISourceSpanBuilder"/>, the <see cref="XmlElementSpan"/>
/// are built from the tokens when the <see cref="SourceCode.Spans"/> are read (and built again after a change of the tokens).
/// </para>
/// </summary>
public sealed class XmlAnalyzer : TargetLanguageAnalyzer, ISourceSpanBuilder
{
    readonly List<string> _openedElements;
    readonly HashSet<string> _attributeNames;
    // True between a "<name" and its ">" or "/>".
    bool _inTag;

    static XmlAnalyzer() => XmlTokenTypeExtensions.EnsureReserved();

    /// <summary>
    /// Initializes a new XmlAnalyzer.
    /// </summary>
    public XmlAnalyzer()
        : base( XmlLanguage._languageName )
    {
        _openedElements = new List<string>();
        _attributeNames = new HashSet<string>( StringComparer.Ordinal );
    }

    /// <summary>
    /// Accepts the XML comments (<c>&lt;!-- ... --&gt;</c>) outside of the tags.
    /// </summary>
    /// <param name="c">The trivia head.</param>
    protected override void ParseTrivia( ref TriviaHead c )
    {
        if( !_inTag && c.Head.StartsWith( "<!--" ) )
        {
            // An unterminated comment is not a trivia: the low level tokenizer doesn't recognize it (an error).
            int i = c.Head.Slice( 4 ).IndexOf( "-->" );
            if( i >= 0 ) c.Accept( TokenTypeExtensions.GetTriviaBlockCommentType( 4, 3 ), i + 7 );
        }
    }

    /// <inheritdoc/>
    protected override LowLevelToken LowLevelTokenize( ReadOnlySpan<char> head )
    {
        return _inTag ? TokenizeInTag( head ) : TokenizeContent( head );
    }

    LowLevelToken TokenizeContent( ReadOnlySpan<char> head )
    {
        if( head[0] != '<' )
        {
            // Text up to the next '<', without its trailing white spaces (trivias).
            int end = head.IndexOf( '<' );
            if( end < 0 ) end = head.Length;
            while( char.IsWhiteSpace( head[end - 1] ) ) --end;
            return new LowLevelToken( (TokenType)XmlTokenType.Text, end );
        }
        if( head.Length < 2 ) return default;
        char c = head[1];
        if( c == '/' )
        {
            int nameLength = ReadName( head.Slice( 2 ) );
            if( nameLength == 0 ) return default;
            int i = 2 + nameLength;
            while( i < head.Length && char.IsWhiteSpace( head[i] ) ) ++i;
            if( i == head.Length || head[i] != '>' ) return default;
            return new LowLevelToken( (TokenType)XmlTokenType.EndTag, i + 1 );
        }
        if( c == '?' )
        {
            int end = head.IndexOf( "?>" );
            return end < 0 ? default : new LowLevelToken( (TokenType)XmlTokenType.ProcessingInstruction, end + 2 );
        }
        if( c == '!' )
        {
            if( head.StartsWith( "<![CDATA[" ) )
            {
                int end = head.IndexOf( "]]>" );
                return end < 0 ? default : new LowLevelToken( (TokenType)XmlTokenType.CData, end + 3 );
            }
            if( head.StartsWith( "<!DOCTYPE" ) )
            {
                // The internal subset [...] can contain '>'.
                bool inSubset = false;
                for( int i = 9; i < head.Length; ++i )
                {
                    char d = head[i];
                    if( d == '[' ) inSubset = true;
                    else if( d == ']' ) inSubset = false;
                    else if( d == '>' && !inSubset ) return new LowLevelToken( (TokenType)XmlTokenType.DocType, i + 1 );
                }
            }
            // An unterminated comment or an unknown declaration.
            return default;
        }
        int n = ReadName( head.Slice( 1 ) );
        if( n == 0 ) return default;
        _inTag = true;
        return new LowLevelToken( (TokenType)XmlTokenType.StartTag, n + 1 );
    }

    LowLevelToken TokenizeInTag( ReadOnlySpan<char> head )
    {
        char c = head[0];
        if( c == '>' )
        {
            _inTag = false;
            return new LowLevelToken( (TokenType)XmlTokenType.StartTagClose, 1 );
        }
        if( c == '/' )
        {
            if( head.Length < 2 || head[1] != '>' ) return default;
            _inTag = false;
            return new LowLevelToken( (TokenType)XmlTokenType.EmptyElementClose, 2 );
        }
        if( c == '=' ) return new LowLevelToken( TokenType.Equals, 1 );
        if( c == '"' || c == '\'' )
        {
            int end = head.Slice( 1 ).IndexOfAny( c, '<' );
            if( end < 0 || head[end + 1] == '<' ) return default;
            return new LowLevelToken( (TokenType)XmlTokenType.AttributeValue, end + 2 );
        }
        int n = ReadName( head );
        return n == 0 ? default : new LowLevelToken( (TokenType)XmlTokenType.AttributeName, n );
    }

    internal static bool IsXmlName( string name ) => name.Length > 0 && ReadName( name ) == name.Length;

    // Reads a XML name:a letter, '_' or ':' then letters, digits, '_', ':', '.', '-' (and the combining characters).
    static int ReadName( ReadOnlySpan<char> head )
    {
        if( head.Length == 0 ) return 0;
        char c = head[0];
        if( !char.IsLetter( c ) && c != '_' && c != ':' ) return 0;
        int i = 1;
        while( i < head.Length )
        {
            c = head[i];
            if( char.IsLetterOrDigit( c ) || c == '_' || c == ':' || c == '.' || c == '-' || c == '·'
                || char.GetUnicodeCategory( c ) is System.Globalization.UnicodeCategory.NonSpacingMark
                                                or System.Globalization.UnicodeCategory.SpacingCombiningMark
                                                or System.Globalization.UnicodeCategory.ConnectorPunctuation )
            {
                ++i;
            }
            else break;
        }
        return i;
    }

    /// <inheritdoc/>
    public override AnalyzerResult Parse( ReadOnlyMemory<char> text )
    {
        _inTag = false;
        _openedElements.Clear();
        return base.Parse( text );
    }

    /// <summary>
    /// Resets the tokenizer state (a pattern starts outside of a tag) before parsing the pattern.
    /// </summary>
    /// <param name="tokenPattern">The pre-parsed token pattern.</param>
    /// <param name="spanSpec">The optional {span specification}.</param>
    /// <returns>The provider or an error string.</returns>
    protected override object ParsePattern( RawString tokenPattern, ITokenFilterOperator? spanSpec )
    {
        _inTag = false;
        var r = base.ParsePattern( tokenPattern, spanSpec );
        _inTag = false;
        return r;
    }

    /// <summary>
    /// Parses a well-formed XML fragment. On the first error, the parse stops.
    /// </summary>
    /// <param name="head">The head.</param>
    protected override void DoParse( ref TokenizerHead head )
    {
        while( head.EndOfInput == null )
        {
            var type = (XmlTokenType)head.LowLevelTokenType;
            switch( type )
            {
                case XmlTokenType.Text:
                case XmlTokenType.CData:
                case XmlTokenType.ProcessingInstruction:
                case XmlTokenType.DocType:
                    head.AcceptLowLevelToken();
                    break;
                case XmlTokenType.StartTag:
                    if( !ParseStartTag( ref head ) ) return;
                    break;
                case XmlTokenType.EndTag:
                    {
                        var name = GetEndTagName( head.LowLevelTokenText );
                        if( _openedElements.Count == 0 )
                        {
                            head.AppendError( $"Unexpected end tag '</{name}>': no element is opened.", head.LowLevelTokenText.Length );
                            return;
                        }
                        var expected = _openedElements[^1];
                        if( !name.SequenceEqual( expected ) )
                        {
                            head.AppendError( $"Expected '</{expected}>', got '</{name}>'.", head.LowLevelTokenText.Length );
                            return;
                        }
                        head.AcceptLowLevelToken();
                        _openedElements.RemoveAt( _openedElements.Count - 1 );
                        break;
                    }
                default:
                    head.AppendError( head.Head.StartsWith( "<!--" )
                                        ? "Unterminated comment."
                                        : "Invalid markup.", 1 );
                    return;
            }
        }
        if( _openedElements.Count > 0 )
        {
            head.AppendMissingToken( $"</{_openedElements[^1]}>" );
        }
    }

    bool ParseStartTag( ref TokenizerHead head )
    {
        var name = head.LowLevelTokenText.Slice( 1 ).ToString();
        head.AcceptLowLevelToken();
        _attributeNames.Clear();
        while( head.LowLevelTokenType == (TokenType)XmlTokenType.AttributeName )
        {
            var attributeName = head.LowLevelTokenText.ToString();
            if( !_attributeNames.Add( attributeName ) )
            {
                head.AppendError( $"Duplicate attribute '{attributeName}' in element '{name}'.", attributeName.Length );
                return false;
            }
            head.AcceptLowLevelToken();
            if( head.MatchToken( TokenType.Equals, "=" ) is TokenError ) return false;
            if( head.MatchToken( (TokenType)XmlTokenType.AttributeValue, "a quoted attribute value" ) is TokenError ) return false;
        }
        if( head.LowLevelTokenType == (TokenType)XmlTokenType.StartTagClose )
        {
            head.AcceptLowLevelToken();
            _openedElements.Add( name );
            return true;
        }
        if( head.LowLevelTokenType == (TokenType)XmlTokenType.EmptyElementClose )
        {
            head.AcceptLowLevelToken();
            return true;
        }
        head.AppendMissingToken( $"an attribute, > or /> (element {name})" );
        return false;
    }

    // "</name   >" => "name".
    internal static ReadOnlySpan<char> GetEndTagName( ReadOnlySpan<char> endTag ) => endTag.Slice( 2, endTag.Length - 3 ).TrimEnd();

    /// <summary>
    /// Builds the <see cref="XmlElementSpan"/> from the tokens. The tokens that are not XML tokens (a raw text inserted
    /// by a statement before a reparse) are content without structure. This is lenient (the tokens may have been
    /// edited): an end tag closes the innermost opened element of the same name and the elements left opened inside it;
    /// an end tag that closes nothing is ignored, an element never closed has no span.
    /// </summary>
    /// <param name="code">The source code.</param>
    /// <param name="collector">The span collector.</param>
    void ISourceSpanBuilder.BuildSpans( SourceCode code, SourceSpanCollector collector )
    {
        var tokens = code.Tokens;
        var opened = new List<int>();
        for( int i = 0; i < tokens.Count; ++i )
        {
            switch( (XmlTokenType)tokens[i].TokenType )
            {
                case XmlTokenType.StartTag:
                    opened.Add( i );
                    break;
                case XmlTokenType.EmptyElementClose:
                    if( opened.Count > 0 )
                    {
                        collector.Add( new XmlElementSpan( code, opened[^1], i + 1 ) );
                        opened.RemoveAt( opened.Count - 1 );
                    }
                    break;
                case XmlTokenType.EndTag:
                    var name = GetEndTagName( tokens[i].Text.Span );
                    for( int o = opened.Count - 1; o >= 0; --o )
                    {
                        if( tokens[opened[o]].Text.Span.Slice( 1 ).SequenceEqual( name ) )
                        {
                            for( int inner = opened.Count - 1; inner > o; --inner )
                            {
                                collector.Add( new XmlElementSpan( code, opened[inner], i ) );
                            }
                            collector.Add( new XmlElementSpan( code, opened[o], i + 1 ) );
                            opened.RemoveRange( o, opened.Count - o );
                            break;
                        }
                    }
                    break;
            }
        }
    }

    /// <summary>
    /// Handles "{element}": the <see cref="XmlElementSpan"/>.
    /// </summary>
    /// <param name="tokenSpec">The span specification to analyze.</param>
    /// <returns>The provider or an error string.</returns>
    protected override object ParseSpanSpec( BalancedString tokenSpec )
    {
        var spanSpec = tokenSpec.InnerText.Trim();
        return spanSpec switch
        {
            "element" => new SpanTypeOperator( "{element}", typeof( XmlElementSpan ) ),
            _ => $"""
                  Invalid span type '{spanSpec}'. Allowed is "element".
                  """
        };
    }

    /// <inheritdoc/>
    protected override Trivia CreateInjectionPointTrivia( InjectionPoint target,
                                                          InjectionPoint.Kind syntax,
                                                          bool inlineIfPossible )
    {
        var marker = $"<!-- {InjectionPoint.GetString( target.Name, syntax )} -->{(inlineIfPossible ? "" : Environment.NewLine)}";
        return new Trivia( TokenTypeExtensions.GetTriviaBlockCommentType( 4, 3 ), marker );
    }
}
