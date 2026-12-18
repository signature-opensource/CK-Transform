using CK.Core;
using CK.Transform.Core;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace CK.Xml.Transform;

/// <summary>
/// Edits of a XML source code: the edited tokens change, the rest of the text (the comments, the layout) is kept byte
/// for byte. The code is not reparsed: the new tokens are XML tokens and the spans are built again on demand.
/// <para>
/// The <see cref="XmlElementSpan"/> given to these methods must be current (read after the last edit) and belong to
/// the edited code: they are invalid after an edit, and the methods that add an element return the new one (read
/// from the new spans). On failure (an invalid XML fragment, a text in an element that has child elements), an error is
/// logged in the editor's monitor.
/// </para>
/// </summary>
public static class XmlCodeEditorExtensions
{
    static readonly ImmutableArray<Trivia> _none = ImmutableArray<Trivia>.Empty;

    /// <summary>
    /// Adds an element (or several, with their comments) in a parent element, after one of its child elements or after
    /// its last one. It is written on its own line with the indentation of its siblings when they are on their own line
    /// (inline otherwise). A parent without child elements (<c>&lt;X /&gt;</c>, <c>&lt;X&gt;&lt;/X&gt;</c>) becomes a
    /// multi-line one when it starts a line, indented by the indentation unit of the document. When blank lines are above
    /// and below the anchor (the siblings are separated by blank lines), the fragment comes after the blank line below and
    /// is followed by one when a sibling follows it.
    /// </summary>
    /// <param name="editor">This editor.</param>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="parent">The parent element.</param>
    /// <param name="xml">
    /// The XML fragment. A multi-line fragment is indented at the level of the new element (write it with a zero base
    /// indentation).
    /// </param>
    /// <param name="after">The child element of the parent after which the fragment is inserted. Defaults to the last one.</param>
    /// <returns>The first element of the fragment in the edited code, or null on error.</returns>
    public static XmlElementSpan? AddXmlElement( this SourceCodeEditor editor,
                                                 IActivityMonitor monitor,
                                                 XmlElementSpan parent,
                                                 string xml,
                                                 XmlElementSpan? after = null )
    {
        CheckElement( editor, parent );
        Throw.CheckNotNullArgument( xml );
        if( after != null )
        {
            CheckElement( editor, after );
            Throw.CheckArgument( "The 'after' element must be a child of the parent.", after.Parent == parent );
        }
        var code = editor.Code;
        var tokens = code.Tokens;
        var layout = new Layout( code );
        var anchor = after ?? parent.Elements.LastOrDefault();
        bool parentStartsLine = layout.IsLineStart( parent.StartTagIndex );
        string parentIndentation = layout.LineIndentation( parent.StartTagIndex );
        int insertIndex;
        int firstElement;
        if( anchor != null )
        {
            int last = anchor.Span.End - 1;
            var lastToken = tokens[last];
            bool multiLine = layout.IsLineStart( anchor.StartTagIndex );
            var indentation = multiLine ? layout.LineIndentation( anchor.StartTagIndex ) : "";
            var fragment = ParseFragment( monitor, layout, xml, indentation, out firstElement, out var fragmentEnd );
            if( fragment == null ) return null;
            Token? next = null;
            if( multiLine )
            {
                if( EndsLine( lastToken.TrailingTrivias ) )
                {
                    int anchorStart = anchor.StartTagIndex;
                    if( anchorStart > 0
                        && EndsLine( tokens[anchorStart - 1].TrailingTrivias )
                        && SplitBlankLines( tokens[anchorStart].LeadingTrivias, out _, out _ )
                        && SplitBlankLines( tokens[last + 1].LeadingTrivias, out var blank, out var rest ) )
                    {
                        // Blank lines are above and below the anchor (the siblings are separated by blank lines): the
                        // new element comes after the blank line below, and is followed by one when a sibling follows it.
                        SetFragmentLayout( fragment, fragmentEnd, blank.AddRange( Whitespace( indentation ) ), Whitespace( layout.NewLine ) );
                        var t = tokens[last + 1];
                        next = WithLeading( t, t.TokenType.IsXmlEndTag() ? rest : blank.AddRange( rest ) );
                    }
                    else
                    {
                        SetFragmentLayout( fragment, fragmentEnd, Whitespace( indentation ), Whitespace( layout.NewLine ) );
                    }
                }
                else
                {
                    // A comment after the anchor on its line: the line break is in the leading trivias of the next token.
                    SetFragmentLayout( fragment, fragmentEnd, Whitespace( layout.NewLine + indentation ), _none );
                }
            }
            else
            {
                SetFragmentLayout( fragment, fragmentEnd, _none, lastToken.TrailingTrivias );
            }
            insertIndex = last + 1;
            using( var e = editor.OpenGlobalEditor() )
            {
                if( next != null ) e.Replace( insertIndex, next );
                e.InsertAt( insertIndex, fragment.ToArray() );
            }
        }
        else if( parent.IsEmptyElementTag )
        {
            // <X /> becomes <X> fragment </X>.
            int close = parent.Span.End - 1;
            var closeToken = tokens[close];
            var beforeClose = tokens[close - 1];
            var childIndentation = parentStartsLine ? parentIndentation + layout.IndentUnit : "";
            var fragment = ParseFragment( monitor, layout, xml, childIndentation, out firstElement, out var fragmentEnd );
            if( fragment == null ) return null;
            if( parentStartsLine ) SetFragmentLayout( fragment, fragmentEnd, Whitespace( childIndentation ), Whitespace( layout.NewLine ) );
            else SetFragmentLayout( fragment, fragmentEnd, _none, _none );
            var open = new Token( (TokenType)XmlTokenType.StartTagClose,
                                  closeToken.LeadingTrivias,
                                  ">",
                                  parentStartsLine ? Whitespace( layout.NewLine ) : _none );
            var end = new Token( (TokenType)XmlTokenType.EndTag,
                                 parentStartsLine ? Whitespace( parentIndentation ) : _none,
                                 $"</{parent.Name}>",
                                 closeToken.TrailingTrivias );
            fragment.Insert( 0, open );
            fragment.Add( end );
            ++firstElement;
            insertIndex = close;
            using( var e = editor.OpenGlobalEditor() )
            {
                e.Replace( close, 1, fragment.ToArray() );
                if( IsInlineWhitespace( beforeClose.TrailingTrivias ) )
                {
                    e.Replace( close - 1, WithTrailing( beforeClose, _none ) );
                }
            }
        }
        else
        {
            int startClose = parent.StartTagCloseIndex;
            int endTag = parent.EndTagIndex;
            var startCloseToken = tokens[startClose];
            var endToken = tokens[endTag];
            bool hasContent = endTag > startClose + 1;
            insertIndex = endTag;
            if( !parentStartsLine || hasContent )
            {
                // Inline, or after a text: no layout.
                var fragment = ParseFragment( monitor, layout, xml, "", out firstElement, out var fragmentEnd );
                if( fragment == null ) return null;
                SetFragmentLayout( fragment, fragmentEnd, _none, _none );
                using( var e = editor.OpenGlobalEditor() )
                {
                    e.InsertAt( insertIndex, fragment.ToArray() );
                }
            }
            else
            {
                var childIndentation = parentIndentation + layout.IndentUnit;
                var fragment = ParseFragment( monitor, layout, xml, childIndentation, out firstElement, out var fragmentEnd );
                if( fragment == null ) return null;
                // The comments in the empty element stay before the new one.
                SplitAtLastNewLine( endToken.LeadingTrivias, out var linesAbove, out _ );
                var newStartClose = startCloseToken;
                if( !EndsLine( startCloseToken.TrailingTrivias ) && linesAbove.IsEmpty )
                {
                    newStartClose = WithTrailing( startCloseToken,
                                                  IsInlineWhitespace( startCloseToken.TrailingTrivias )
                                                    ? Whitespace( layout.NewLine )
                                                    : startCloseToken.TrailingTrivias.AddRange( Whitespace( layout.NewLine ) ) );
                }
                SetFragmentLayout( fragment, fragmentEnd, linesAbove.AddRange( Whitespace( childIndentation ) ), Whitespace( layout.NewLine ) );
                using( var e = editor.OpenGlobalEditor() )
                {
                    e.Replace( endTag, WithLeading( endToken, Whitespace( parentIndentation ) ) );
                    e.InsertAt( endTag, fragment.ToArray() );
                    if( newStartClose != startCloseToken ) e.Replace( startClose, newStartClose );
                }
            }
        }
        return code.GetXmlElementAt( insertIndex + firstElement );
    }

    /// <summary>
    /// Removes an element. When it starts a line, its line is removed with the comments on the lines right above it (up
    /// to a blank line) and the comment after it on its line; the blank line above goes too when a blank line or the end
    /// tag of the parent follows. A parent left without child elements is not removed (see
    /// <see cref="XmlElementSpan.HasElements"/>).
    /// </summary>
    /// <param name="editor">This editor.</param>
    /// <param name="element">The element to remove.</param>
    public static void RemoveXmlElement( this SourceCodeEditor editor, XmlElementSpan element )
    {
        CheckElement( editor, element );
        RemoveTokens( editor, new Layout( editor.Code ), element.Span.Beg, element.Span.End );
    }

    /// <summary>
    /// Removes elements like <see cref="RemoveXmlElement(SourceCodeEditor, XmlElementSpan)"/> does (an element inside
    /// another removed one is ignored).
    /// </summary>
    /// <param name="editor">This editor.</param>
    /// <param name="elements">The elements to remove (read before any edit).</param>
    /// <returns>The number of removed elements.</returns>
    public static int RemoveXmlElements( this SourceCodeEditor editor, IEnumerable<XmlElementSpan> elements )
    {
        var all = elements.ToList();
        foreach( var e in all ) CheckElement( editor, e );
        var removed = all.Where( e => !all.Any( o => o != e && o.Span.Contains( e.Span ) ) )
                         .Select( e => e.Span )
                         .Distinct()
                         .OrderByDescending( s => s.Beg )
                         .ToList();
        // From the last one: the indexes of the previous ones don't change.
        var layout = new Layout( editor.Code );
        foreach( var s in removed )
        {
            RemoveTokens( editor, layout, s.Beg, s.End );
        }
        return removed.Count;
    }

    /// <summary>
    /// Sets the value of an attribute: its value token is replaced (with the same quote), or the attribute is added after
    /// the last one.
    /// </summary>
    /// <param name="editor">This editor.</param>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="element">The element.</param>
    /// <param name="name">The attribute name.</param>
    /// <param name="value">The value (escaped by this method).</param>
    /// <param name="comparison">The name comparison.</param>
    /// <returns>True on success, false if the name is not a valid XML name.</returns>
    public static bool SetXmlAttribute( this SourceCodeEditor editor,
                                        IActivityMonitor monitor,
                                        XmlElementSpan element,
                                        string name,
                                        string value,
                                        StringComparison comparison = StringComparison.Ordinal )
    {
        CheckElement( editor, element );
        Throw.CheckNotNullArgument( value );
        if( !XmlAnalyzer.IsXmlName( name ) )
        {
            monitor.Error( $"Invalid XML attribute name '{name}'." );
            return false;
        }
        var tokens = editor.Code.Tokens;
        var a = element.FindAttribute( name, comparison );
        if( a.HasValue )
        {
            int idx = a.Value.ValueIndex;
            var v = tokens[idx];
            using( var e = editor.OpenGlobalEditor() )
            {
                e.Replace( idx, new Token( (TokenType)XmlTokenType.AttributeValue,
                                           v.LeadingTrivias,
                                           XmlEncoding.QuoteAttributeValue( value, a.Value.Quote ),
                                           v.TrailingTrivias ) );
            }
            return true;
        }
        int close = element.StartTagCloseIndex;
        var before = tokens[close - 1];
        using( var e = editor.OpenGlobalEditor() )
        {
            e.InsertAt( close,
                        new Token( (TokenType)XmlTokenType.AttributeName, _none, name, _none ),
                        new Token( TokenType.Equals, _none, "=", _none ),
                        new Token( (TokenType)XmlTokenType.AttributeValue, _none, XmlEncoding.QuoteAttributeValue( value ), before.TrailingTrivias ) );
            e.Replace( close - 1, WithTrailing( before, Whitespace( " " ) ) );
        }
        return true;
    }

    /// <summary>
    /// Removes an attribute (with the white space before it).
    /// </summary>
    /// <param name="editor">This editor.</param>
    /// <param name="element">The element.</param>
    /// <param name="name">The attribute name.</param>
    /// <param name="comparison">The name comparison.</param>
    /// <returns>True if the attribute has been removed, false if it doesn't exist.</returns>
    public static bool RemoveXmlAttribute( this SourceCodeEditor editor,
                                           XmlElementSpan element,
                                           string name,
                                           StringComparison comparison = StringComparison.Ordinal )
    {
        CheckElement( editor, element );
        var a = element.FindAttribute( name, comparison );
        if( !a.HasValue ) return false;
        var tokens = editor.Code.Tokens;
        int n = a.Value.NameIndex;
        var before = tokens[n - 1];
        var value = tokens[n + 2];
        using( var e = editor.OpenGlobalEditor() )
        {
            e.RemoveRange( n, 3 );
            e.Replace( n - 1, WithTrailing( before, value.TrailingTrivias ) );
        }
        return true;
    }

    /// <summary>
    /// Sets the text of an element that has no child element: its text tokens are replaced by one (the trivias around
    /// them are kept). An empty element tag <c>&lt;X /&gt;</c> becomes <c>&lt;X&gt;text&lt;/X&gt;</c>, an element with
    /// only white spaces becomes <c>&lt;X&gt;text&lt;/X&gt;</c>. An empty text removes the text tokens.
    /// </summary>
    /// <param name="editor">This editor.</param>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="element">The element.</param>
    /// <param name="text">The text (escaped by this method).</param>
    /// <returns>True on success, false if the element has child elements.</returns>
    public static bool SetXmlText( this SourceCodeEditor editor, IActivityMonitor monitor, XmlElementSpan element, string text )
    {
        CheckElement( editor, element );
        Throw.CheckNotNullArgument( text );
        if( element.HasElements )
        {
            monitor.Error( $"Element '{element.Name}' has child elements: its text cannot be set." );
            return false;
        }
        var tokens = editor.Code.Tokens;
        if( element.IsEmptyElementTag )
        {
            if( text.Length == 0 ) return true;
            int close = element.Span.End - 1;
            var closeToken = tokens[close];
            var beforeClose = tokens[close - 1];
            var name = element.Name;
            using( var e = editor.OpenGlobalEditor() )
            {
                e.Replace( close, 1,
                           new Token( (TokenType)XmlTokenType.StartTagClose, closeToken.LeadingTrivias, ">", _none ),
                           new Token( (TokenType)XmlTokenType.Text, _none, XmlEncoding.EscapeText( text ), _none ),
                           new Token( (TokenType)XmlTokenType.EndTag, _none, $"</{name}>", closeToken.TrailingTrivias ) );
                if( IsInlineWhitespace( beforeClose.TrailingTrivias ) )
                {
                    e.Replace( close - 1, WithTrailing( beforeClose, _none ) );
                }
            }
            return true;
        }
        int cs = element.ContentStart;
        int ce = element.ContentEnd;
        int first = -1;
        int last = -1;
        for( int i = cs; i < ce; ++i )
        {
            var t = tokens[i].TokenType;
            if( t.IsXmlText() || t.IsXmlCData() )
            {
                if( first < 0 ) first = i;
                last = i;
            }
        }
        var startClose = tokens[cs - 1];
        var endTag = tokens[ce];
        bool onlyText = first == cs && last == ce - 1;
        bool noContent = cs == ce;
        bool whitespaceAround = IsWhitespaceOnly( startClose.TrailingTrivias ) && IsWhitespaceOnly( endTag.LeadingTrivias );
        using( var e = editor.OpenGlobalEditor() )
        {
            if( text.Length == 0 )
            {
                if( first < 0 ) return true;
                if( onlyText
                    && IsWhitespaceOnly( tokens[first].LeadingTrivias )
                    && IsWhitespaceOnly( tokens[last].TrailingTrivias )
                    && whitespaceAround )
                {
                    // <X> text </X> => <X></X>
                    e.Replace( ce, WithLeading( endTag, _none ) );
                    e.RemoveRange( first, last - first + 1 );
                    e.Replace( cs - 1, WithTrailing( startClose, _none ) );
                }
                else
                {
                    e.RemoveRange( first, last - first + 1 );
                }
                return true;
            }
            var escaped = XmlEncoding.EscapeText( text );
            if( first >= 0 )
            {
                e.Replace( first, last - first + 1,
                           new Token( (TokenType)XmlTokenType.Text, tokens[first].LeadingTrivias, escaped, tokens[last].TrailingTrivias ) );
            }
            else if( noContent && whitespaceAround )
            {
                // <X>  </X> => <X>text</X>
                e.Replace( ce, WithLeading( endTag, _none ) );
                e.InsertAt( ce, new Token( (TokenType)XmlTokenType.Text, _none, escaped, _none ) );
                e.Replace( cs - 1, WithTrailing( startClose, _none ) );
            }
            else
            {
                e.InsertAt( ce, new Token( (TokenType)XmlTokenType.Text, _none, escaped, _none ) );
            }
        }
        return true;
    }

    static void CheckElement( SourceCodeEditor editor, XmlElementSpan element )
    {
        Throw.CheckNotNullArgument( element );
        Throw.CheckArgument( "The element must belong to the edited code.", element.Code == editor.Code );
        Throw.CheckArgument( "The element is outdated: the code has changed, the spans must be read again.", element.IsCurrent );
    }

    static void RemoveTokens( SourceCodeEditor editor, Layout layout, int beg, int end )
    {
        var tokens = editor.Code.Tokens;
        var start = tokens[beg];
        var lastToken = tokens[end - 1];
        bool hasNext = end < tokens.Count;
        var nextLeading = hasNext ? tokens[end].LeadingTrivias : _none;
        ImmutableArray<Trivia> kept;
        if( layout.IsLineStart( beg ) )
        {
            bool leadingStartsLine = beg == 0 || EndsLine( tokens[beg - 1].TrailingTrivias );
            kept = KeptAbove( start.LeadingTrivias, leadingStartsLine );
            if( !EndsLine( lastToken.TrailingTrivias ) ) nextLeading = RemoveFirstLineBreak( nextLeading );
            // A blank line above the removed lines goes with them when a blank line or the end tag of the parent follows
            // them: no blank line is doubled nor left before an end tag.
            if( hasNext
                && (SplitBlankLines( nextLeading, out _, out _ )
                    || (tokens[end].TokenType.IsXmlEndTag() && IsWhitespaceOnly( nextLeading ))) )
            {
                kept = RemoveLastBlankLine( kept, kept.Length == 1 && leadingStartsLine );
            }
        }
        else
        {
            kept = start.LeadingTrivias;
        }
        using( var e = editor.OpenGlobalEditor() )
        {
            if( hasNext )
            {
                e.Replace( end, WithLeading( tokens[end], kept.AddRange( nextLeading ) ) );
            }
            else if( beg > 0 && kept.Length > 0 )
            {
                var prev = tokens[beg - 1];
                e.Replace( beg - 1, WithTrailing( prev, prev.TrailingTrivias.AddRange( kept ) ) );
            }
            e.RemoveRange( beg, end - beg );
        }
    }

    // The leading trivias of a removed element that starts a line: the ones that are kept are before its line and
    // before the comments on the lines right above it (a blank line stops them). When the leading trivias start a line,
    // a first white space with a new line is a blank line.
    static ImmutableArray<Trivia> KeptAbove( ImmutableArray<Trivia> leading, bool leadingStartsLine )
    {
        int k = LastWhitespaceWithNewLine( leading, leading.Length );
        if( k < 0 ) return _none;
        int cutTrivia = k;
        for(; ; )
        {
            var ws = leading[k].Content.Span;
            int nl = ws.LastIndexOf( '\n' );
            // A blank line above: stop.
            if( ws.Slice( 0, nl ).Contains( '\n' ) || (k == 0 && leadingStartsLine) ) break;
            // The trivia before is a comment on the line above: go to the start of its line.
            int m = k - 1;
            if( m < 0 || !leading[m].IsBlockComment && !leading[m].IsLineComment ) break;
            int above = LastWhitespaceWithNewLine( leading, m );
            if( above < 0 )
            {
                return _none;
            }
            k = above;
            cutTrivia = k;
        }
        var cutWs = leading[cutTrivia].Content.Span;
        var b = ImmutableArray.CreateBuilder<Trivia>( cutTrivia + 1 );
        for( int i = 0; i < cutTrivia; ++i ) b.Add( leading[i] );
        b.Add( new Trivia( TokenType.Whitespace, cutWs.Slice( 0, cutWs.LastIndexOf( '\n' ) + 1 ).ToString() ) );
        return b.ToImmutable();

        static int LastWhitespaceWithNewLine( ImmutableArray<Trivia> trivias, int before )
        {
            for( int i = before - 1; i >= 0; --i )
            {
                if( trivias[i].IsWhitespace && trivias[i].Content.Span.Contains( '\n' ) ) return i;
                // A comment that is not on the line of the element is preceded by a white space with a new line:
                // keep looking only through the comments and white spaces of the same line.
            }
            return -1;
        }
    }

    // The leading trivias of a token on a new line (the previous token ends its line) start with blank lines when they
    // start with a white space with a new line: they are split after its last new line.
    static bool SplitBlankLines( ImmutableArray<Trivia> leading, out ImmutableArray<Trivia> blank, out ImmutableArray<Trivia> rest )
    {
        blank = _none;
        rest = leading;
        if( leading.IsEmpty || !leading[0].IsWhitespace ) return false;
        var ws = leading[0].Content.Span;
        int nl = ws.LastIndexOf( '\n' );
        if( nl < 0 ) return false;
        blank = Whitespace( ws.Slice( 0, nl + 1 ).ToString() );
        rest = leading.RemoveAt( 0 );
        if( nl + 1 < ws.Length ) rest = rest.Insert( 0, new Trivia( TokenType.Whitespace, ws.Slice( nl + 1 ).ToString() ) );
        return true;
    }

    // Removes the last blank line of kept leading trivias (that end with a new line). The first new line of their last
    // white space ends a blank line only when this white space is preceded by a line end.
    static ImmutableArray<Trivia> RemoveLastBlankLine( ImmutableArray<Trivia> kept, bool precededByLineEnd )
    {
        if( kept.IsEmpty || !kept[^1].IsWhitespace ) return kept;
        var ws = kept[^1].Content.Span;
        int nl = ws.LastIndexOf( '\n' );
        if( nl < 0 ) return kept;
        int previous = ws.Slice( 0, nl ).LastIndexOf( '\n' );
        if( previous < 0 && !precededByLineEnd ) return kept;
        var content = ws.Slice( 0, previous + 1 );
        return content.Length == 0
                ? kept.RemoveAt( kept.Length - 1 )
                : kept.SetItem( kept.Length - 1, new Trivia( TokenType.Whitespace, content.ToString() ) );
    }

    static ImmutableArray<Trivia> RemoveFirstLineBreak( ImmutableArray<Trivia> leading )
    {
        if( leading.IsEmpty || !leading[0].IsWhitespace ) return leading;
        var ws = leading[0].Content.Span;
        int nl = ws.IndexOf( '\n' );
        if( nl < 0 ) return leading;
        var rest = ws.Slice( nl + 1 );
        return rest.Length == 0
                ? leading.RemoveAt( 0 )
                : leading.SetItem( 0, new Trivia( TokenType.Whitespace, rest.ToString() ) );
    }

    static void SplitAtLastNewLine( ImmutableArray<Trivia> trivias, out ImmutableArray<Trivia> before, out ImmutableArray<Trivia> after )
    {
        for( int i = trivias.Length - 1; i >= 0; --i )
        {
            var t = trivias[i];
            if( t.IsWhitespace )
            {
                var ws = t.Content.Span;
                int nl = ws.LastIndexOf( '\n' );
                if( nl >= 0 )
                {
                    var b = trivias.Take( i ).ToImmutableArray().Add( new Trivia( TokenType.Whitespace, ws.Slice( 0, nl + 1 ).ToString() ) );
                    var a = trivias.Skip( i + 1 ).ToImmutableArray();
                    if( nl + 1 < ws.Length ) a = a.Insert( 0, new Trivia( TokenType.Whitespace, ws.Slice( nl + 1 ).ToString() ) );
                    before = b;
                    after = a;
                    return;
                }
            }
        }
        before = _none;
        after = trivias;
    }

    static List<Token>? ParseFragment( IActivityMonitor monitor,
                                       Layout layout,
                                       string xml,
                                       string indentation,
                                       out int firstElement,
                                       out ImmutableArray<Trivia> fragmentEnd )
    {
        firstElement = -1;
        fragmentEnd = _none;
        var lines = xml.Trim().ReplaceLineEndings( "\n" ).Split( '\n' );
        for( int i = 1; i < lines.Length; ++i )
        {
            if( lines[i].Length > 0 ) lines[i] = indentation + lines[i];
        }
        var text = string.Join( layout.NewLine, lines );
        var r = new XmlAnalyzer().TryParse( monitor, text );
        if( r == null ) return null;
        var fragment = r.SourceCode.Tokens.ToList();
        firstElement = fragment.FindIndex( t => t.TokenType.IsXmlStartTag() );
        if( firstElement < 0 )
        {
            monitor.Error( $"No XML element in:{Environment.NewLine}{xml}" );
            return null;
        }
        // The comments after the last token are the leading trivias of the end of input.
        if( r.EndOfInput != null ) fragmentEnd = r.EndOfInput.LeadingTrivias;
        return fragment;
    }

    // Sets the leading trivias before the fragment and the trailing ones after it.
    static void SetFragmentLayout( List<Token> fragment, ImmutableArray<Trivia> fragmentEnd, ImmutableArray<Trivia> leading, ImmutableArray<Trivia> trailing )
    {
        fragment[0] = WithLeading( fragment[0], leading.AddRange( fragment[0].LeadingTrivias ) );
        var last = fragment[^1];
        fragment[^1] = WithTrailing( last, last.TrailingTrivias.AddRange( fragmentEnd ).AddRange( trailing ) );
    }

    static bool EndsLine( ImmutableArray<Trivia> trailing ) => !trailing.IsEmpty
                                                              && trailing[^1].IsWhitespace
                                                              && trailing[^1].Content.Span.Contains( '\n' );

    static bool IsWhitespaceOnly( ImmutableArray<Trivia> trivias ) => trivias.All( t => t.IsWhitespace );

    static bool IsInlineWhitespace( ImmutableArray<Trivia> trivias ) => trivias.All( t => t.IsWhitespace && !t.Content.Span.Contains( '\n' ) );

    static ImmutableArray<Trivia> Whitespace( string s ) => s.Length == 0 ? _none : [new Trivia( TokenType.Whitespace, s )];

    static Token WithLeading( Token t, ImmutableArray<Trivia> leading ) => new Token( t.TokenType, leading, t.Text, t.TrailingTrivias );

    static Token WithTrailing( Token t, ImmutableArray<Trivia> trailing ) => new Token( t.TokenType, t.LeadingTrivias, t.Text, trailing );

    sealed class Layout
    {
        readonly SourceCode _code;
        string? _indentUnit;

        public Layout( SourceCode code )
        {
            _code = code;
            var text = code.ToString();
            int nl = text.IndexOf( '\n' );
            NewLine = nl < 0 ? Environment.NewLine : (nl > 0 && text[nl - 1] == '\r' ? "\r\n" : "\n");
        }

        public string NewLine { get; }

        // The indentation unit: the first indentation difference between an element and its parent, both on their own
        // line. Defaults to 2 spaces.
        public string IndentUnit
        {
            get
            {
                if( _indentUnit == null )
                {
                    foreach( var e in _code.GetAllXmlElements() )
                    {
                        var p = e.ParentElement;
                        if( p == null || !IsLineStart( e.StartTagIndex ) || !IsLineStart( p.StartTagIndex ) ) continue;
                        var ie = LineIndentation( e.StartTagIndex );
                        var ip = LineIndentation( p.StartTagIndex );
                        if( ie.Length > ip.Length && ie.StartsWith( ip, StringComparison.Ordinal ) )
                        {
                            _indentUnit = ie.Substring( ip.Length );
                            break;
                        }
                    }
                    _indentUnit ??= "  ";
                }
                return _indentUnit;
            }
        }

        public bool IsLineStart( int index ) => string.IsNullOrWhiteSpace( GetLinePrefix( index ) );

        public string LineIndentation( int index )
        {
            var p = GetLinePrefix( index );
            int i = 0;
            while( i < p.Length && char.IsWhiteSpace( p[i] ) ) ++i;
            return p.Substring( 0, i );
        }

        // The text from the start of the line of a token to its text (the tokens are read live: they may have been edited).
        string GetLinePrefix( int index )
        {
            var tokens = _code.Tokens;
            var parts = new List<ReadOnlyMemory<char>>();
            bool found = AddReversed( tokens[index].LeadingTrivias, parts );
            for( int j = index - 1; !found && j >= 0; --j )
            {
                var t = tokens[j];
                found = AddReversed( t.TrailingTrivias, parts )
                        || Add( t.Text, parts )
                        || AddReversed( t.LeadingTrivias, parts );
            }
            parts.Reverse();
            return string.Concat( parts.Select( p => p.ToString() ) );

            static bool AddReversed( ImmutableArray<Trivia> trivias, List<ReadOnlyMemory<char>> parts )
            {
                for( int i = trivias.Length - 1; i >= 0; --i )
                {
                    if( Add( trivias[i].Content, parts ) ) return true;
                }
                return false;
            }

            static bool Add( ReadOnlyMemory<char> text, List<ReadOnlyMemory<char>> parts )
            {
                int nl = text.Span.LastIndexOf( '\n' );
                if( nl >= 0 )
                {
                    parts.Add( text.Slice( nl + 1 ) );
                    return true;
                }
                parts.Add( text );
                return false;
            }
        }
    }
}
