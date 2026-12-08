using CK.Core;
using CK.Transform.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace CK.Xml.Transform;

/// <summary>
/// A XML element: from its start tag <c>&lt;name</c> to its end tag <c>&lt;/name&gt;</c> or its <c>/&gt;</c>.
/// Its children are its child elements.
/// <para>
/// It is built on demand (see <see cref="XmlAnalyzer"/>) and holds token indexes only: its name, its attributes and its
/// text are read from the tokens. It is valid until the next change of the tokens of its <see cref="Code"/>
/// (<see cref="IsCurrent"/>): its members throw an <see cref="InvalidOperationException"/> once the code has changed.
/// The spans must be read again after an edit.
/// </para>
/// </summary>
public sealed class XmlElementSpan : SourceSpan
{
    readonly SourceCode _code;
    readonly int _version;

    internal XmlElementSpan( SourceCode code, int beg, int end )
        : base( beg, end )
    {
        _code = code;
        _version = code.Version;
    }

    /// <summary>
    /// Gets the source code of this element.
    /// </summary>
    public SourceCode Code => _code;

    /// <summary>
    /// Gets whether this element is still valid: the tokens of its <see cref="Code"/> have not changed since it has been built.
    /// </summary>
    public bool IsCurrent => _code.Version == _version && !IsDetached;

    IReadOnlyList<Token> Tokens
    {
        get
        {
            Throw.CheckState( "The code has changed: the spans must be read again.", IsCurrent );
            return _code.Tokens;
        }
    }

    /// <summary>
    /// Gets the element name.
    /// </summary>
    public string Name => Tokens[Span.Beg].Text.Span.Slice( 1 ).ToString();

    /// <summary>
    /// Gets whether this element has the given name.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="comparison">
    /// The name comparison. XML names are case sensitive, the MSBuild ones are not (use <see cref="StringComparison.OrdinalIgnoreCase"/>).
    /// </param>
    /// <returns>True if this element has the name.</returns>
    public bool HasName( string name, StringComparison comparison = StringComparison.Ordinal )
        => Tokens[Span.Beg].Text.Span.Slice( 1 ).Equals( name, comparison );

    /// <summary>
    /// Gets the index of the <c>&lt;name</c> token.
    /// </summary>
    public int StartTagIndex => Span.Beg;

    /// <summary>
    /// Gets the index of the <c>&gt;</c> (or the <c>/&gt;</c>) token that ends the start tag.
    /// </summary>
    public int StartTagCloseIndex
    {
        get
        {
            var tokens = Tokens;
            int i = Span.Beg + 1;
            while( !tokens[i].TokenType.IsXmlStartTagClose() && !tokens[i].TokenType.IsXmlEmptyElementClose() ) ++i;
            return i;
        }
    }

    /// <summary>
    /// Gets whether this element is an empty element tag <c>&lt;name /&gt;</c>.
    /// </summary>
    public bool IsEmptyElementTag => Tokens[Span.End - 1].TokenType.IsXmlEmptyElementClose();

    /// <summary>
    /// Gets the index of the end tag token, or -1 when <see cref="IsEmptyElementTag"/> is true.
    /// </summary>
    public int EndTagIndex => IsEmptyElementTag ? -1 : Span.End - 1;

    /// <summary>
    /// Gets the index of the first token of the content (after the start tag). When <see cref="IsEmptyElementTag"/> is
    /// true, this is <see cref="SourceSpan.Span"/>.End.
    /// </summary>
    public int ContentStart => IsEmptyElementTag ? Span.End : StartTagCloseIndex + 1;

    /// <summary>
    /// Gets the index after the last token of the content: the end tag (<see cref="SourceSpan.Span"/>.End when
    /// <see cref="IsEmptyElementTag"/> is true).
    /// </summary>
    public int ContentEnd => IsEmptyElementTag ? Span.End : Span.End - 1;

    /// <summary>
    /// Gets the attributes.
    /// </summary>
    public IReadOnlyList<XmlAttribute> Attributes
    {
        get
        {
            var tokens = Tokens;
            var result = new List<XmlAttribute>();
            int i = Span.Beg + 1;
            while( tokens[i].TokenType.IsXmlAttributeName() )
            {
                result.Add( new XmlAttribute( tokens, i ) );
                i += 3;
            }
            return result;
        }
    }

    /// <summary>
    /// Finds an attribute.
    /// </summary>
    /// <param name="name">The attribute name.</param>
    /// <param name="comparison">The name comparison.</param>
    /// <returns>The attribute or null.</returns>
    public XmlAttribute? FindAttribute( string name, StringComparison comparison = StringComparison.Ordinal )
    {
        var tokens = Tokens;
        int i = Span.Beg + 1;
        while( tokens[i].TokenType.IsXmlAttributeName() )
        {
            if( tokens[i].Text.Span.Equals( name, comparison ) ) return new XmlAttribute( tokens, i );
            i += 3;
        }
        return null;
    }

    /// <summary>
    /// Gets the (decoded) value of an attribute.
    /// </summary>
    /// <param name="name">The attribute name.</param>
    /// <param name="comparison">The name comparison.</param>
    /// <returns>The value or null if the attribute doesn't exist.</returns>
    public string? GetAttribute( string name, StringComparison comparison = StringComparison.Ordinal ) => FindAttribute( name, comparison )?.Value;

    /// <summary>
    /// Gets the parent element (null for a top level element).
    /// </summary>
    public XmlElementSpan? ParentElement => Parent as XmlElementSpan;

    /// <summary>
    /// Gets the child elements.
    /// </summary>
    public IEnumerable<XmlElementSpan> Elements => Children.OfType<XmlElementSpan>();

    /// <summary>
    /// Gets the child elements with a name.
    /// </summary>
    /// <param name="name">The element name.</param>
    /// <param name="comparison">The name comparison.</param>
    /// <returns>The child elements with the name.</returns>
    public IEnumerable<XmlElementSpan> ElementsNamed( string name, StringComparison comparison = StringComparison.Ordinal )
        => Elements.Where( e => e.HasName( name, comparison ) );

    /// <summary>
    /// Finds the first child element with a name.
    /// </summary>
    /// <param name="name">The element name.</param>
    /// <param name="comparison">The name comparison.</param>
    /// <returns>The element or null.</returns>
    public XmlElementSpan? FindElement( string name, StringComparison comparison = StringComparison.Ordinal )
        => ElementsNamed( name, comparison ).FirstOrDefault();

    /// <summary>
    /// Gets all the elements below this one (depth first).
    /// </summary>
    public IEnumerable<XmlElementSpan> Descendants => AllSpans.OfType<XmlElementSpan>();

    /// <summary>
    /// Gets the elements below this one with a name (depth first).
    /// </summary>
    /// <param name="name">The element name.</param>
    /// <param name="comparison">The name comparison.</param>
    /// <returns>The elements with the name.</returns>
    public IEnumerable<XmlElementSpan> DescendantsNamed( string name, StringComparison comparison = StringComparison.Ordinal )
        => Descendants.Where( e => e.HasName( name, comparison ) );

    /// <summary>
    /// Gets whether this element has child elements.
    /// </summary>
    public bool HasElements => Elements.Any();

    /// <summary>
    /// Gets the (decoded) text of this element: its text tokens and CDATA sections that are not in a child element.
    /// A text token doesn't contain the white spaces around it: the text is trimmed.
    /// </summary>
    public string Text
    {
        get
        {
            var tokens = Tokens;
            StringBuilder? b = null;
            string? single = null;
            for( int i = ContentStart; i < ContentEnd; ++i )
            {
                var t = tokens[i];
                string? s = null;
                if( t.TokenType.IsXmlText() ) s = XmlEncoding.Decode( t.Text.Span );
                else if( t.TokenType.IsXmlCData() ) s = t.Text.Span.Slice( 9, t.Text.Length - 12 ).ToString();
                else if( t.TokenType.IsXmlStartTag() )
                {
                    // Skips the child element.
                    var child = (XmlElementSpan?)Children.FirstOrDefault( c => c.Span.Beg == i );
                    if( child != null ) i = child.Span.End - 1;
                }
                if( s == null ) continue;
                if( single == null ) single = s;
                else (b ??= new StringBuilder( single )).Append( s );
            }
            return b?.ToString() ?? single ?? string.Empty;
        }
    }

    /// <inheritdoc/>
    public override string ToString() => IsCurrent ? $"<{Name}> {Span}" : $"(outdated) {Span}";
}

/// <summary>
/// An attribute of a <see cref="XmlElementSpan"/>: its name, <c>=</c> and its value tokens.
/// </summary>
public readonly struct XmlAttribute
{
    readonly IReadOnlyList<Token> _tokens;

    internal XmlAttribute( IReadOnlyList<Token> tokens, int nameIndex )
    {
        _tokens = tokens;
        NameIndex = nameIndex;
    }

    /// <summary>
    /// Gets the index of the name token. The value token is at <c>NameIndex + 2</c>.
    /// </summary>
    public int NameIndex { get; }

    /// <summary>
    /// Gets the index of the value token.
    /// </summary>
    public int ValueIndex => NameIndex + 2;

    /// <summary>
    /// Gets the attribute name.
    /// </summary>
    public string Name => _tokens[NameIndex].Text.ToString();

    /// <summary>
    /// Gets the quote character of the value.
    /// </summary>
    public char Quote => _tokens[ValueIndex].Text.Span[0];

    /// <summary>
    /// Gets the decoded value.
    /// </summary>
    public string Value
    {
        get
        {
            var v = _tokens[ValueIndex].Text.Span;
            return XmlEncoding.Decode( v.Slice( 1, v.Length - 2 ) );
        }
    }

    /// <inheritdoc/>
    public override string ToString() => $"{Name}={_tokens[ValueIndex].Text}";
}
