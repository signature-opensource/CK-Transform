using System;
using System.Globalization;
using System.Text;

namespace CK.Xml.Transform;

/// <summary>
/// Decodes and escapes the XML texts and attribute values.
/// </summary>
public static class XmlEncoding
{
    /// <summary>
    /// Decodes the predefined entity references (<c>&amp;lt;</c>, <c>&amp;gt;</c>, <c>&amp;amp;</c>, <c>&amp;quot;</c>,
    /// <c>&amp;apos;</c>) and the character references (<c>&amp;#65;</c>, <c>&amp;#x41;</c>). Any other reference is kept as is.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The decoded text.</returns>
    public static string Decode( ReadOnlySpan<char> text )
    {
        int amp = text.IndexOf( '&' );
        if( amp < 0 ) return text.ToString();
        var b = new StringBuilder( text.Length );
        while( amp >= 0 )
        {
            b.Append( text.Slice( 0, amp ) );
            text = text.Slice( amp );
            int semi = text.IndexOf( ';' );
            string? decoded = semi > 1 ? DecodeReference( text.Slice( 1, semi - 1 ) ) : null;
            if( decoded != null )
            {
                b.Append( decoded );
                text = text.Slice( semi + 1 );
            }
            else
            {
                b.Append( '&' );
                text = text.Slice( 1 );
            }
            amp = text.IndexOf( '&' );
        }
        return b.Append( text ).ToString();

        static string? DecodeReference( ReadOnlySpan<char> name )
        {
            switch( name )
            {
                case "lt": return "<";
                case "gt": return ">";
                case "amp": return "&";
                case "quot": return "\"";
                case "apos": return "'";
            }
            if( name[0] != '#' ) return null;
            bool ok = name.Length > 2 && (name[1] == 'x' || name[1] == 'X')
                        ? int.TryParse( name.Slice( 2 ), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code )
                        : int.TryParse( name.Slice( 1 ), NumberStyles.None, CultureInfo.InvariantCulture, out code );
            return ok && code >= 0 && code <= 0x10FFFF && (code < 0xD800 || code > 0xDFFF) ? char.ConvertFromUtf32( code ) : null;
        }
    }

    /// <summary>
    /// Escapes a text content: <c>&amp;</c>, <c>&lt;</c> and <c>&gt;</c>.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The escaped text.</returns>
    public static string EscapeText( string text )
    {
        if( text.AsSpan().IndexOfAny( "&<>" ) < 0 ) return text;
        return text.Replace( "&", "&amp;" ).Replace( "<", "&lt;" ).Replace( ">", "&gt;" );
    }

    /// <summary>
    /// Escapes and quotes an attribute value: <c>&amp;</c>, <c>&lt;</c>, <c>&gt;</c> and the quote.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <param name="quote">The quote: <c>"</c> or <c>'</c>.</param>
    /// <returns>The quoted value.</returns>
    public static string QuoteAttributeValue( string value, char quote = '"' )
    {
        var escaped = EscapeText( value );
        escaped = quote == '"' ? escaped.Replace( "\"", "&quot;" ) : escaped.Replace( "'", "&apos;" );
        return string.Concat( quote.ToString(), escaped, quote.ToString() );
    }
}
