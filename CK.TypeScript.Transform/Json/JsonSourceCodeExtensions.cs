using CK.Core;
using CK.Transform.Core;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CK.TypeScript.Transform;

/// <summary>
/// Navigation in a <see cref="SourceCode"/> parsed by the <see cref="JsonAnalyzer"/>.
/// <para>
/// A path is a list of property names. Its string form separates them with ':' (like the .NET configuration keys):
/// <c>"Builders:App/App.Builder:App:Local"</c>. The empty path is the root object.
/// </para>
/// </summary>
public static class JsonSourceCodeExtensions
{
    /// <summary>
    /// Splits a ':' separated path. The empty string is the empty path.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <returns>The property names.</returns>
    public static IReadOnlyList<string> SplitJsonPath( string path )
    {
        Throw.CheckNotNullArgument( path );
        return path.Length == 0 ? [] : path.Split( ':' );
    }

    /// <summary>
    /// Gets the root object (null if the root value is not an object).
    /// </summary>
    /// <param name="code">This source code.</param>
    /// <returns>The root object or null.</returns>
    public static JsonObjectSpan? GetJsonRootObject( this SourceCode code ) => code.Spans.FirstOrDefault() as JsonObjectSpan;

    /// <summary>
    /// Finds an object by its path.
    /// </summary>
    /// <param name="code">This source code.</param>
    /// <param name="path">The property names.</param>
    /// <param name="comparison">The name comparison.</param>
    /// <returns>The object or null.</returns>
    public static JsonObjectSpan? FindJsonObject( this SourceCode code,
                                              IReadOnlyList<string> path,
                                              StringComparison comparison = StringComparison.Ordinal )
    {
        if( path.Count == 0 ) return code.GetJsonRootObject();
        return FindJsonProperty( code, path, comparison )?.ObjectValue;
    }

    /// <inheritdoc cref="FindJsonObject(SourceCode, IReadOnlyList{string}, StringComparison)"/>
    public static JsonObjectSpan? FindJsonObject( this SourceCode code,
                                              string path,
                                              StringComparison comparison = StringComparison.Ordinal )
        => FindJsonObject( code, SplitJsonPath( path ), comparison );

    /// <summary>
    /// Finds a property by its path.
    /// </summary>
    /// <param name="code">This source code.</param>
    /// <param name="path">The property names (not empty).</param>
    /// <param name="comparison">The name comparison.</param>
    /// <returns>The property or null.</returns>
    public static JsonPropertySpan? FindJsonProperty( this SourceCode code,
                                                  IReadOnlyList<string> path,
                                                  StringComparison comparison = StringComparison.Ordinal )
    {
        Throw.CheckArgument( path.Count > 0 );
        var o = code.GetJsonRootObject();
        JsonPropertySpan? p = null;
        foreach( var name in path )
        {
            if( o == null ) return null;
            p = o.FindProperty( name, comparison );
            if( p == null ) return null;
            o = p.ObjectValue;
        }
        return p;
    }

    /// <inheritdoc cref="FindJsonProperty(SourceCode, IReadOnlyList{string}, StringComparison)"/>
    public static JsonPropertySpan? FindJsonProperty( this SourceCode code,
                                                  string path,
                                                  StringComparison comparison = StringComparison.Ordinal )
        => FindJsonProperty( code, SplitJsonPath( path ), comparison );

    /// <summary>
    /// Gets the source text of the value of a property.
    /// </summary>
    /// <param name="code">This source code.</param>
    /// <param name="property">The property.</param>
    /// <returns>The text of the value, without its leading and trailing trivias.</returns>
    public static string GetJsonValueText( this SourceCode code, JsonPropertySpan property ) => GetJsonText( code, property.ValueSpan );

    /// <summary>
    /// Gets the source text of the value of a property, optionally preceded by the comments on the lines above the
    /// property (or before its name on its line): the text that
    /// <see cref="JsonCodeEditorExtensions.SetJsonValue(SourceCodeEditor, IReadOnlyList{string}, string, StringComparison, bool)"/>
    /// writes back when its <c>withLeadingComments</c> is true.
    /// <para>
    /// With the comments, the text has a zero base indentation: its lines lose the indentation of the property.
    /// </para>
    /// </summary>
    /// <param name="code">This source code.</param>
    /// <param name="property">The property.</param>
    /// <param name="withLeadingComments">
    /// True to start with the comments above the property, with a zero base indentation. False is
    /// <see cref="GetJsonValueText(SourceCode, JsonPropertySpan)"/>.
    /// </param>
    /// <returns>The text.</returns>
    public static string GetJsonValueText( this SourceCode code, JsonPropertySpan property, bool withLeadingComments )
    {
        var value = GetJsonText( code, property.ValueSpan );
        if( !withLeadingComments ) return value;
        var b = new System.Text.StringBuilder();
        var leading = code.Tokens[property.NameIndex].LeadingTrivias;
        var (first, last) = GetCommentRange( leading );
        if( first >= 0 )
        {
            for( int i = first; i <= last; ++i ) b.Append( leading[i].Content );
            if( leading[last].IsBlockComment )
            {
                // The block comment ends its line (or the name follows it on its line).
                var after = last + 1 < leading.Length ? leading[last + 1].Content.ToString() : "";
                int iNL = after.LastIndexOf( '\n' );
                b.Append( iNL >= 0 ? after.Substring( 0, iNL + 1 ) : " " );
            }
        }
        b.Append( value );
        return RemoveIndentation( b.ToString(), new JsonCodeEditorExtensions.Layout( code ).LineIndentation( property.NameIndex ) );
    }

    /// <summary>
    /// Gets the index of the first and the last comment of trivias ((-1,-1) when there is no comment).
    /// </summary>
    internal static (int First, int Last) GetCommentRange( System.Collections.Immutable.ImmutableArray<Trivia> trivias )
    {
        int first = -1, last = -1;
        for( int i = 0; i < trivias.Length; ++i )
        {
            if( trivias[i].IsLineComment || trivias[i].IsBlockComment )
            {
                if( first < 0 ) first = i;
                last = i;
            }
        }
        return (first, last);
    }

    // The lines after the first one lose the indentation (or the part of it that they start with).
    static string RemoveIndentation( string text, string indentation )
    {
        if( indentation.Length == 0 ) return text;
        var lines = text.Split( '\n' );
        for( int i = 1; i < lines.Length; ++i )
        {
            var l = lines[i];
            int n = 0;
            while( n < indentation.Length && n < l.Length && l[n] == indentation[n] ) ++n;
            lines[i] = l.Substring( n );
        }
        return string.Join( '\n', lines );
    }

    /// <summary>
    /// Gets the items of an array: the tokens of each value (a nested object or array is one item).
    /// </summary>
    /// <param name="code">This source code.</param>
    /// <param name="array">The array.</param>
    /// <returns>The token spans of the items, in order.</returns>
    public static IReadOnlyList<TokenSpan> GetJsonArrayItems( this SourceCode code, JsonArraySpan array )
    {
        var tokens = code.Tokens;
        var nested = array.Children.ToDictionary( c => c.Span.Beg );
        var items = new List<TokenSpan>();
        int i = array.Span.Beg + 1;
        int close = array.Span.End - 1;
        while( i < close )
        {
            int beg = i;
            if( nested.TryGetValue( i, out var c ) ) i = c.Span.End;
            else if( tokens[i].TokenType == TokenType.Minus ) i += 2;
            else ++i;
            items.Add( new TokenSpan( beg, i ) );
            if( i < close && tokens[i].TokenType == TokenType.Comma ) ++i;
        }
        return items;
    }

    /// <summary>
    /// Gets the source text of tokens, without the leading trivias of the first one and the trailing trivias of the
    /// last one (the text of a value: see <see cref="GetJsonValueText"/> and <see cref="GetJsonArrayItems"/>).
    /// </summary>
    /// <param name="code">This source code.</param>
    /// <param name="v">The tokens.</param>
    /// <returns>The text.</returns>
    public static string GetJsonText( this SourceCode code, TokenSpan v )
    {
        var b = new System.Text.StringBuilder();
        for( int i = v.Beg; i < v.End; ++i )
        {
            var t = code.Tokens[i];
            if( i > v.Beg ) foreach( var l in t.LeadingTrivias ) b.Append( l.Content );
            b.Append( t.Text );
            if( i < v.End - 1 ) foreach( var l in t.TrailingTrivias ) b.Append( l.Content );
        }
        return b.ToString();
    }
}
