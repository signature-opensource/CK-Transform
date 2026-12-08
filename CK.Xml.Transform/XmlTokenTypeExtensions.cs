using CK.Transform.Core;

namespace CK.Xml.Transform;

/// <summary>
/// Reserves the TokenType class n°21 for "Xml" and provides the XML token types as predicates.
/// The <c>=</c> between an attribute name and its value is a <see cref="TokenType.Equals"/>.
/// </summary>
public static class XmlTokenTypeExtensions
{
    static XmlTokenTypeExtensions()
    {
        TokenTypeExtensions.ReserveTokenClass( (int)XmlTokenType.XmlClassNumber, "Xml" );
    }

    internal static void EnsureReserved() { }

    /// <summary>
    /// Gets whether this token type is a XML token type, possibly on error
    /// (<see cref="TokenType.ClassMaskAllowError"/> is used).
    /// </summary>
    /// <param name="type">This token type.</param>
    /// <returns>True if this token is a XML token.</returns>
    public static bool IsXmlTokenType( this TokenType type ) => (type & TokenType.ClassMaskAllowError) == (TokenType)XmlTokenType.XmlClassBit;

    /// <summary>
    /// Gets whether this token is text content: from its first to its last non white space character (the white spaces
    /// around it are trivias). Its entity and character references are not decoded.
    /// </summary>
    /// <param name="type">This token type.</param>
    /// <returns>True if this token is text content.</returns>
    public static bool IsXmlText( this TokenType type ) => type == (TokenType)XmlTokenType.Text;

    /// <summary>
    /// Gets whether this token is a <c>&lt;![CDATA[...]]&gt;</c> section (text content).
    /// </summary>
    /// <param name="type">This token type.</param>
    /// <returns>True if this token is a CDATA section.</returns>
    public static bool IsXmlCData( this TokenType type ) => type == (TokenType)XmlTokenType.CData;

    /// <summary>
    /// Gets whether this token is <c>&lt;name</c>: the start of a start tag (or of an empty element tag). The attributes
    /// follow (<see cref="IsXmlAttributeName"/>, <see cref="TokenType.Equals"/>, <see cref="IsXmlAttributeValue"/>), then
    /// <see cref="IsXmlStartTagClose"/> or <see cref="IsXmlEmptyElementClose"/>.
    /// </summary>
    /// <param name="type">This token type.</param>
    /// <returns>True if this token starts a tag.</returns>
    public static bool IsXmlStartTag( this TokenType type ) => type == (TokenType)XmlTokenType.StartTag;

    /// <summary>
    /// Gets whether this token is the <c>&gt;</c> that ends a start tag.
    /// </summary>
    /// <param name="type">This token type.</param>
    /// <returns>True if this token ends a start tag.</returns>
    public static bool IsXmlStartTagClose( this TokenType type ) => type == (TokenType)XmlTokenType.StartTagClose;

    /// <summary>
    /// Gets whether this token is the <c>/&gt;</c> that ends an empty element tag.
    /// </summary>
    /// <param name="type">This token type.</param>
    /// <returns>True if this token ends an empty element.</returns>
    public static bool IsXmlEmptyElementClose( this TokenType type ) => type == (TokenType)XmlTokenType.EmptyElementClose;

    /// <summary>
    /// Gets whether this token is an end tag <c>&lt;/name&gt;</c> (white spaces may appear before the <c>&gt;</c>).
    /// </summary>
    /// <param name="type">This token type.</param>
    /// <returns>True if this token is an end tag.</returns>
    public static bool IsXmlEndTag( this TokenType type ) => type == (TokenType)XmlTokenType.EndTag;

    /// <summary>
    /// Gets whether this token is an attribute name.
    /// </summary>
    /// <param name="type">This token type.</param>
    /// <returns>True if this token is an attribute name.</returns>
    public static bool IsXmlAttributeName( this TokenType type ) => type == (TokenType)XmlTokenType.AttributeName;

    /// <summary>
    /// Gets whether this token is a quoted attribute value (its references are not decoded).
    /// </summary>
    /// <param name="type">This token type.</param>
    /// <returns>True if this token is an attribute value.</returns>
    public static bool IsXmlAttributeValue( this TokenType type ) => type == (TokenType)XmlTokenType.AttributeValue;

    /// <summary>
    /// Gets whether this token is a processing instruction <c>&lt;?...?&gt;</c> (the XML declaration among them).
    /// </summary>
    /// <param name="type">This token type.</param>
    /// <returns>True if this token is a processing instruction.</returns>
    public static bool IsXmlProcessingInstruction( this TokenType type ) => type == (TokenType)XmlTokenType.ProcessingInstruction;

    /// <summary>
    /// Gets whether this token is a <c>&lt;!DOCTYPE ...&gt;</c> declaration.
    /// </summary>
    /// <param name="type">This token type.</param>
    /// <returns>True if this token is a DOCTYPE declaration.</returns>
    public static bool IsXmlDocType( this TokenType type ) => type == (TokenType)XmlTokenType.DocType;
}
