namespace CK.Xml.Transform;

/// <summary>
/// Defines the token class n°21 for the XML tokens.
/// This is internal: <see cref="XmlTokenTypeExtensions"/> exposes them as predicates.
/// </summary>
enum XmlTokenType
{
    None = 0,

    /// <summary>
    /// Xml class token is n°21. 9 bits (512 values) are available.
    /// </summary>
    XmlClassNumber = 21,

    /// <summary>
    /// Xml class bit.
    /// </summary>
    XmlClassBit = 1 << (31 - XmlClassNumber),

    /// <summary>
    /// Text content, from its first to its last non white space character (the white spaces around are trivias).
    /// Its entity and character references are not decoded.
    /// </summary>
    Text = XmlClassBit | 1,

    /// <summary>
    /// A <c>&lt;![CDATA[...]]&gt;</c> section: text content.
    /// </summary>
    CData = XmlClassBit | 2,

    /// <summary>
    /// <c>&lt;name</c>: the start of a start tag.
    /// </summary>
    StartTag = XmlClassBit | 3,

    /// <summary>
    /// <c>&gt;</c>: the end of a start tag.
    /// </summary>
    StartTagClose = XmlClassBit | 4,

    /// <summary>
    /// <c>/&gt;</c>: the end of an empty element tag.
    /// </summary>
    EmptyElementClose = XmlClassBit | 5,

    /// <summary>
    /// <c>&lt;/name&gt;</c> (white spaces are allowed before the <c>&gt;</c>): an end tag.
    /// </summary>
    EndTag = XmlClassBit | 6,

    /// <summary>
    /// An attribute name.
    /// </summary>
    AttributeName = XmlClassBit | 7,

    /// <summary>
    /// A quoted attribute value (its entity and character references are not decoded).
    /// </summary>
    AttributeValue = XmlClassBit | 8,

    /// <summary>
    /// A processing instruction <c>&lt;?...?&gt;</c>, the XML declaration among them.
    /// </summary>
    ProcessingInstruction = XmlClassBit | 9,

    /// <summary>
    /// A <c>&lt;!DOCTYPE ...&gt;</c> declaration.
    /// </summary>
    DocType = XmlClassBit | 10,
}
