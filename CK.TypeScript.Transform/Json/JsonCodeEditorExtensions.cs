using CK.Core;
using CK.Transform.Core;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace CK.TypeScript.Transform;

/// <summary>
/// Edits of a JSON(C) source code by path: the edited tokens change, the rest of the text (the comments, the layout) is
/// kept byte for byte. These are the building blocks of the JSON transform statements.
/// <para>
/// The <see cref="SourceCodeEditor"/> must be bound to a <see cref="JsonAnalyzer"/> (or to the <see cref="JsonLanguage"/>):
/// the code is reparsed after each edit. On failure, an error is logged in the editor's monitor and false is returned.
/// </para>
/// </summary>
public static class JsonCodeEditorExtensions
{
    static readonly JsonSerializerOptions _nameOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// Replaces the value of an existing property. The comments around the value are kept.
    /// </summary>
    /// <param name="editor">This editor.</param>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="path">The path of the property.</param>
    /// <param name="jsonValue">
    /// The new value (JSON). A multi-line value is indented at the level of the property (write it with a zero base
    /// indentation).
    /// </param>
    /// <param name="comparison">The property name comparison.</param>
    /// <param name="withLeadingComments">
    /// True when <paramref name="jsonValue"/> starts with the comments of the property (see
    /// <see cref="JsonSourceCodeExtensions.GetJsonValueText(SourceCode, JsonPropertySpan, bool)"/>): they replace the
    /// comments on the lines above the property (no comment removes them). The blank lines before the property are kept.
    /// </param>
    /// <returns>True on success, false on error.</returns>
    public static bool SetJsonValue( this SourceCodeEditor editor,
                                     IActivityMonitor monitor,
                                     IReadOnlyList<string> path,
                                     string jsonValue,
                                     StringComparison comparison = StringComparison.Ordinal,
                                     bool withLeadingComments = false )
    {
        if( !CheckEditor( monitor, editor ) ) return false;
        var p = FindProperty( monitor, editor, path, comparison );
        if( p == null ) return false;
        var tokens = editor.Code.Tokens;
        var layout = new Layout( editor.Code );
        var value = ParseValue( monitor, layout.Indent( jsonValue, layout.LineIndentation( p.NameIndex ) ) );
        if( value == null ) return false;
        var v = p.ValueSpan;
        Token? name = withLeadingComments ? WithComments( tokens[p.NameIndex], value[0].LeadingTrivias ) : null;
        value[0] = With( value[0], leading: tokens[v.Beg].LeadingTrivias );
        value[^1] = With( value[^1], trailing: tokens[v.End - 1].TrailingTrivias );
        // The span bookkeeping of the editor handles 1:1 replacements, whole span removals and insertions: a replacement
        // that changes the token count is done as a removal then an insertion (the code is reparsed after).
        using( var e = editor.OpenGlobalEditor() )
        {
            if( name != null ) e.Replace( p.NameIndex, name );
            if( value.Count == v.Length )
            {
                e.Replace( v.Beg, value.ToArray() );
            }
            else
            {
                e.RemoveRange( v.Beg, v.Length );
                e.InsertAt( v.Beg, value.ToArray() );
            }
        }
        return editor.Reparse( monitor );
    }

    /// <inheritdoc cref="SetJsonValue(SourceCodeEditor, IActivityMonitor, IReadOnlyList{string}, string, StringComparison, bool)"/>
    public static bool SetJsonValue( this SourceCodeEditor editor,
                                     IActivityMonitor monitor,
                                     string path,
                                     string jsonValue,
                                     StringComparison comparison = StringComparison.Ordinal,
                                     bool withLeadingComments = false )
        => SetJsonValue( editor, monitor, JsonSourceCodeExtensions.SplitJsonPath( path ), jsonValue, comparison, withLeadingComments );

    /// <summary>
    /// Sets the comment on the lines above an existing property (an object or any value): each line of the comment is
    /// written as a line comment (<c>// line</c>, an empty line is <c>//</c>), at the indentation of the property. The
    /// comments above the property are replaced; null or white space removes them. The blank lines before the property
    /// and its value are kept. A property that follows a token on its line (in an inline object) starts a new line with
    /// its comment, one indentation unit deeper than the line.
    /// </summary>
    /// <param name="editor">This editor.</param>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="path">The path of the property.</param>
    /// <param name="comment">The text of the comment (its lines, without the comment markers), or null.</param>
    /// <param name="comparison">The property name comparison.</param>
    /// <param name="maxWidth">
    /// When positive, a line of the comment that would be longer (its indentation and <c>// </c> included) is wrapped at
    /// its spaces (a word longer than the width stays on its own line). The line breaks of the comment are kept.
    /// </param>
    /// <returns>True on success, false on error.</returns>
    public static bool SetJsonComment( this SourceCodeEditor editor,
                                       IActivityMonitor monitor,
                                       IReadOnlyList<string> path,
                                       string? comment,
                                       StringComparison comparison = StringComparison.Ordinal,
                                       int maxWidth = 0 )
    {
        if( !CheckEditor( monitor, editor ) ) return false;
        var p = FindProperty( monitor, editor, path, comparison );
        if( p == null ) return false;
        var layout = new Layout( editor.Code );
        bool lineStart = layout.IsLineStart( p.NameIndex );
        var indentation = lineStart ? layout.LineIndentation( p.NameIndex ) : layout.LineIndentation( p.NameIndex ) + layout.IndentUnit;
        // The comment lines above a placeholder value: parsed as the leading trivias of the value, they are indented and
        // written with the newline of the code like the comments of SetJsonValue's withLeadingComments.
        var text = new StringBuilder();
        if( !string.IsNullOrWhiteSpace( comment ) )
        {
            int width = maxWidth > 0 ? maxWidth - indentation.Length - 3 : int.MaxValue;
            foreach( var line in comment.ReplaceLineEndings( "\n" ).Trim( '\n' ).Split( '\n' ) )
            {
                var l = line.TrimEnd();
                if( l.Length == 0 ) text.Append( "//\n" );
                else foreach( var w in Wrap( l, width ) ) text.Append( "// " ).Append( w ).Append( '\n' );
            }
        }
        text.Append( "null" );
        var placeholder = ParseValue( monitor, layout.Indent( text.ToString(), indentation ) );
        if( placeholder == null ) return false;
        var name = WithComments( editor.Code.Tokens[p.NameIndex], placeholder[0].LeadingTrivias );
        var (first, _) = JsonSourceCodeExtensions.GetCommentRange( placeholder[0].LeadingTrivias );
        if( !lineStart && first >= 0 )
        {
            // On its own line: the property can't follow a line comment on the line of the previous token.
            var leading = ImmutableArray.CreateBuilder<Trivia>();
            leading.Add( new Trivia( TokenType.Whitespace, layout.NewLine + indentation ) );
            leading.AddRange( placeholder[0].LeadingTrivias.Skip( first ) );
            name = With( name, leading: leading.ToImmutable() );
        }
        using( var e = editor.OpenGlobalEditor() )
        {
            if( !lineStart && first >= 0 )
            {
                // The line of the previous token doesn't end with its whitespace.
                var previous = editor.Code.Tokens[p.NameIndex - 1];
                var trailing = previous.TrailingTrivias;
                int keep = trailing.Length;
                while( keep > 0 && trailing[keep - 1].TokenType == TokenType.Whitespace ) --keep;
                if( keep < trailing.Length ) e.Replace( p.NameIndex - 1, With( previous, trailing: trailing.RemoveRange( keep, trailing.Length - keep ) ) );
            }
            e.Replace( p.NameIndex, name );
        }
        return editor.Reparse( monitor );

        // The lines of a line: broken at its spaces before the width (its leading spaces are kept on the first one).
        static IEnumerable<string> Wrap( string line, int width )
        {
            while( line.Length > width )
            {
                int cut = line.LastIndexOf( ' ', Math.Min( width, line.Length - 1 ) );
                if( cut <= 0 || line.AsSpan( 0, cut ).IsWhiteSpace() ) cut = line.IndexOf( ' ', width );
                if( cut < 0 ) break;
                yield return line.Substring( 0, cut ).TrimEnd();
                line = line.Substring( cut + 1 ).TrimStart();
            }
            yield return line;
        }
    }

    /// <inheritdoc cref="SetJsonComment(SourceCodeEditor, IActivityMonitor, IReadOnlyList{string}, string?, StringComparison, int)"/>
    public static bool SetJsonComment( this SourceCodeEditor editor,
                                       IActivityMonitor monitor,
                                       string path,
                                       string? comment,
                                       StringComparison comparison = StringComparison.Ordinal,
                                       int maxWidth = 0 )
        => SetJsonComment( editor, monitor, JsonSourceCodeExtensions.SplitJsonPath( path ), comment, comparison, maxWidth );

    // The name of a property with new comments above it (the comment trivias of newComments, if any): its old comments
    // are replaced. Its blank lines before them are kept, its indentation is the one of the name (or of its old comments
    // when the name followed them on their line).
    static Token WithComments( Token name, ImmutableArray<Trivia> newComments )
    {
        var leading = name.LeadingTrivias;
        var (first, last) = JsonSourceCodeExtensions.GetCommentRange( leading );
        string before = Concat( leading, 0, first < 0 ? leading.Length : first );
        string after = first < 0 ? before : Concat( leading, last + 1, leading.Length );
        string indentation = after.Contains( '\n' ) ? AfterLastNewLine( after ) : AfterLastNewLine( before );
        var b = ImmutableArray.CreateBuilder<Trivia>();
        var whitespace = before.Substring( 0, before.LastIndexOf( '\n' ) + 1 ) + indentation;
        if( whitespace.Length > 0 ) b.Add( new Trivia( TokenType.Whitespace, whitespace ) );
        var (newFirst, _) = JsonSourceCodeExtensions.GetCommentRange( newComments );
        if( newFirst >= 0 ) b.AddRange( newComments.Skip( newFirst ) );
        return With( name, leading: b.ToImmutable() );

        static string Concat( ImmutableArray<Trivia> trivias, int beg, int end )
        {
            var s = new StringBuilder();
            for( int i = beg; i < end; ++i ) s.Append( trivias[i].Content );
            return s.ToString();
        }

        static string AfterLastNewLine( string s ) => s.Substring( s.LastIndexOf( '\n' ) + 1 );
    }

    /// <summary>
    /// Adds a property at the end of an object, or after one of its properties (an error if it already exists). It is
    /// written with the indentation of its siblings; a comma is inserted after the previous property, before its trailing
    /// comment if any. An empty object becomes a multi-line one.
    /// </summary>
    /// <param name="editor">This editor.</param>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="objectPath">The path of the object (empty for the root object).</param>
    /// <param name="name">The property name.</param>
    /// <param name="jsonValue">The value (JSON), written with a zero base indentation.</param>
    /// <param name="comparison">The property name comparison.</param>
    /// <param name="after">
    /// The name of the property after which the new one is added (an error if it doesn't exist). Null to add it after the
    /// last one.
    /// </param>
    /// <returns>True on success, false on error.</returns>
    public static bool AddJsonProperty( this SourceCodeEditor editor,
                                        IActivityMonitor monitor,
                                        IReadOnlyList<string> objectPath,
                                        string name,
                                        string jsonValue,
                                        StringComparison comparison = StringComparison.Ordinal,
                                        string? after = null )
    {
        Throw.CheckNotNullArgument( name );
        if( !CheckEditor( monitor, editor ) ) return false;
        var o = editor.Code.FindJsonObject( objectPath, comparison );
        if( o == null )
        {
            monitor.Error( $"Unable to find the JSON object '{string.Join( ':', objectPath )}'." );
            return false;
        }
        if( o.FindProperty( name, comparison ) != null )
        {
            monitor.Error( $"The JSON object '{string.Join( ':', objectPath )}' already has a property '{name}'." );
            return false;
        }
        JsonPropertySpan? last;
        if( after != null )
        {
            last = o.FindProperty( after, comparison );
            if( last == null )
            {
                monitor.Error( $"The JSON object '{string.Join( ':', objectPath )}' has no property '{after}'." );
                return false;
            }
        }
        else
        {
            last = o.Properties.LastOrDefault();
        }
        var tokens = editor.Code.Tokens;
        var layout = new Layout( editor.Code );
        var objectIndentation = layout.LineIndentation( o.Span.Beg );
        if( last == null )
        {
            // An empty object: it becomes a multi-line one.
            var propertyIndentation = objectIndentation + layout.IndentUnit;
            var prop = ParseProperty( monitor, name, layout.Indent( jsonValue, propertyIndentation ) );
            if( prop == null ) return false;
            prop[0] = With( prop[0], leading: Whitespace( propertyIndentation ) );
            prop[^1] = With( prop[^1], trailing: Whitespace( layout.NewLine ) );
            int openIdx = o.Span.Beg;
            int closeIdx = o.Span.End - 1;
            var open = tokens[openIdx];
            var close = tokens[closeIdx];
            using( var e = editor.OpenGlobalEditor() )
            {
                e.Replace( openIdx, With( open, trailing: layout.EnsureEndsWithNewLine( open.TrailingTrivias ) ) );
                if( IsWhitespaceOnly( close.LeadingTrivias ) )
                {
                    e.Replace( closeIdx, With( close, leading: Whitespace( objectIndentation ) ) );
                }
                e.InsertAt( openIdx + 1, prop.ToArray() );
            }
            return editor.Reparse( monitor );
        }
        return AppendAfter( monitor, editor, layout, last.NameIndex, last.Span.End,
                            indentation => ParseProperty( monitor, name, layout.Indent( jsonValue, indentation ) ) );
    }

    // Appends an item (a property, a value) after one of its container (beg and end: the tokens of this one), with its
    // separator, on the layout of this one (its own line or the same line). An item followed by a comma (not the last
    // one, or a trailing comma style) gets the new one after its comma, with a comma of its own.
    static bool AppendAfter( IActivityMonitor monitor, SourceCodeEditor editor, Layout layout, int lastBeg, int lastEnd, Func<string, List<Token>?> create )
    {
        var tokens = editor.Code.Tokens;
        bool multiLine = layout.IsLineStart( lastBeg );
        var indentation = multiLine ? layout.LineIndentation( lastBeg ) : "";
        var newProp = create( indentation );
        if( newProp == null ) return false;
        int lastIdx = lastEnd - 1;
        var lastToken = tokens[lastIdx];
        bool lastEndsLine = HasNewLine( lastToken.TrailingTrivias );
        if( tokens[lastEnd].TokenType == TokenType.Comma )
        {
            // A trailing comma: the new item goes after it, with its own trailing comma.
            int commaIdx = lastEnd;
            var comma = tokens[commaIdx];
            newProp[0] = With( newProp[0], leading: Whitespace( multiLine ? indentation : "" ) );
            newProp[^1] = With( newProp[^1], trailing: ImmutableArray<Trivia>.Empty );
            newProp.Add( new Token( TokenType.Comma,
                                    ImmutableArray<Trivia>.Empty,
                                    ",",
                                    HasNewLine( comma.TrailingTrivias ) ? Whitespace( layout.NewLine ) : Whitespace( " " ) ) );
            if( !multiLine && comma.TrailingTrivias.IsEmpty )
            {
                newProp[0] = With( newProp[0], leading: Whitespace( " " ) );
            }
            using( var e = editor.OpenGlobalEditor() )
            {
                e.InsertAt( commaIdx + 1, newProp.ToArray() );
            }
            return editor.Reparse( monitor );
        }
        // The comma takes the trailing trivias of the last value (a comment stays after the comma).
        ImmutableArray<Trivia> commaTrailing;
        ImmutableArray<Trivia> newLastTrailing;
        if( multiLine )
        {
            commaTrailing = lastEndsLine ? lastToken.TrailingTrivias : layout.EnsureEndsWithNewLine( lastToken.TrailingTrivias );
            newLastTrailing = lastEndsLine ? Whitespace( layout.NewLine ) : lastToken.TrailingTrivias;
            newProp[0] = With( newProp[0], leading: Whitespace( indentation ) );
        }
        else
        {
            commaTrailing = Whitespace( " " );
            newLastTrailing = lastToken.TrailingTrivias;
        }
        newProp[^1] = With( newProp[^1], trailing: newLastTrailing );
        newProp.Insert( 0, new Token( TokenType.Comma, ImmutableArray<Trivia>.Empty, ",", commaTrailing ) );
        using( var e = editor.OpenGlobalEditor() )
        {
            e.Replace( lastIdx, With( lastToken, trailing: ImmutableArray<Trivia>.Empty ) );
            e.InsertAt( lastIdx + 1, newProp.ToArray() );
        }
        return editor.Reparse( monitor );
    }

    /// <inheritdoc cref="AddJsonProperty(SourceCodeEditor, IActivityMonitor, IReadOnlyList{string}, string, string, StringComparison)"/>
    public static bool AddJsonProperty( this SourceCodeEditor editor,
                                        IActivityMonitor monitor,
                                        string objectPath,
                                        string name,
                                        string jsonValue,
                                        StringComparison comparison = StringComparison.Ordinal,
                                        string? after = null )
        => AddJsonProperty( editor, monitor, JsonSourceCodeExtensions.SplitJsonPath( objectPath ), name, jsonValue, comparison, after );

    /// <summary>
    /// Sets the value of a property, adding it at the end of its object (or after one of its properties) if it doesn't
    /// exist (the object must exist).
    /// </summary>
    /// <param name="editor">This editor.</param>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="path">The path of the property.</param>
    /// <param name="jsonValue">The value (JSON), written with a zero base indentation.</param>
    /// <param name="comparison">The property name comparison.</param>
    /// <param name="after">
    /// When the property is added: the name of the property after which it is added (an error if it doesn't exist).
    /// Null to add it after the last one.
    /// </param>
    /// <returns>True on success, false on error.</returns>
    public static bool EnsureJsonValue( this SourceCodeEditor editor,
                                        IActivityMonitor monitor,
                                        IReadOnlyList<string> path,
                                        string jsonValue,
                                        StringComparison comparison = StringComparison.Ordinal,
                                        string? after = null )
    {
        Throw.CheckArgument( path.Count > 0 );
        if( !CheckEditor( monitor, editor ) ) return false;
        return editor.Code.FindJsonProperty( path, comparison ) != null
                ? SetJsonValue( editor, monitor, path, jsonValue, comparison )
                : AddJsonProperty( editor, monitor, path.Take( path.Count - 1 ).ToArray(), path[^1], jsonValue, comparison, after );
    }

    /// <inheritdoc cref="EnsureJsonValue(SourceCodeEditor, IActivityMonitor, IReadOnlyList{string}, string, StringComparison)"/>
    public static bool EnsureJsonValue( this SourceCodeEditor editor,
                                        IActivityMonitor monitor,
                                        string path,
                                        string jsonValue,
                                        StringComparison comparison = StringComparison.Ordinal,
                                        string? after = null )
        => EnsureJsonValue( editor, monitor, JsonSourceCodeExtensions.SplitJsonPath( path ), jsonValue, comparison, after );

    /// <summary>
    /// Removes a property with its comma, the comments on the lines above it and the comment that follows it on its line.
    /// An object that becomes empty is written <c>{}</c> when it has no comment.
    /// </summary>
    /// <param name="editor">This editor.</param>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="path">The path of the property.</param>
    /// <param name="comparison">The property name comparison.</param>
    /// <returns>True on success, false on error.</returns>
    public static bool RemoveJsonProperty( this SourceCodeEditor editor,
                                           IActivityMonitor monitor,
                                           IReadOnlyList<string> path,
                                           StringComparison comparison = StringComparison.Ordinal )
    {
        if( !CheckEditor( monitor, editor ) ) return false;
        var p = FindProperty( monitor, editor, path, comparison );
        if( p == null ) return false;
        return RemoveItem( monitor, editor, p.Span.Beg, p.Span.End );
    }

    // Removes an item (a property, a value) of its container with its separator (beg and end: its tokens).
    static bool RemoveItem( IActivityMonitor monitor, SourceCodeEditor editor, int beg, int end )
    {
        var tokens = editor.Code.Tokens;
        using( var e = editor.OpenGlobalEditor() )
        {
            if( tokens[end].TokenType == TokenType.Comma )
            {
                // Removes the item and its comma (and the comment after the comma).
                e.RemoveRange( beg, end - beg + 1 );
            }
            else if( tokens[beg - 1].TokenType == TokenType.Comma )
            {
                // The last item: removes the previous comma. The previous value keeps the comment of the comma
                // (it was about it) or takes the end of line of the removed property.
                var comma = tokens[beg - 1];
                var previous = tokens[beg - 2];
                var trailing = HasNewLine( comma.TrailingTrivias )
                                ? comma.TrailingTrivias
                                : tokens[end - 1].TrailingTrivias;
                e.Replace( beg - 2, With( previous, trailing: trailing ) );
                e.RemoveRange( beg - 1, end - beg + 1 );
            }
            else
            {
                // The only item.
                var open = tokens[beg - 1];
                var close = tokens[end];
                if( IsWhitespaceOnly( open.TrailingTrivias ) && IsWhitespaceOnly( close.LeadingTrivias ) )
                {
                    e.Replace( beg - 1, With( open, trailing: ImmutableArray<Trivia>.Empty ) );
                    e.Replace( end, With( close, leading: ImmutableArray<Trivia>.Empty ) );
                }
                e.RemoveRange( beg, end - beg );
            }
        }
        return editor.Reparse( monitor );
    }

    /// <inheritdoc cref="RemoveJsonProperty(SourceCodeEditor, IActivityMonitor, IReadOnlyList{string}, StringComparison)"/>
    public static bool RemoveJsonProperty( this SourceCodeEditor editor,
                                           IActivityMonitor monitor,
                                           string path,
                                           StringComparison comparison = StringComparison.Ordinal )
        => RemoveJsonProperty( editor, monitor, JsonSourceCodeExtensions.SplitJsonPath( path ), comparison );

    /// <summary>
    /// Renames a property: only its name changes (its value, its comments and its place are kept). An error when its object
    /// has another property with the new name.
    /// </summary>
    /// <param name="editor">This editor.</param>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="path">The path of the property.</param>
    /// <param name="newName">The new name.</param>
    /// <param name="comparison">The property name comparison.</param>
    /// <returns>True on success, false on error.</returns>
    public static bool RenameJsonProperty( this SourceCodeEditor editor,
                                           IActivityMonitor monitor,
                                           IReadOnlyList<string> path,
                                           string newName,
                                           StringComparison comparison = StringComparison.Ordinal )
    {
        Throw.CheckNotNullArgument( newName );
        if( !CheckEditor( monitor, editor ) ) return false;
        var p = FindProperty( monitor, editor, path, comparison );
        if( p == null ) return false;
        var other = p.Owner?.FindProperty( newName, comparison );
        if( other != null && other != p )
        {
            monitor.Error( $"The JSON property '{string.Join( ':', path )}' can't be renamed: its object already has a property '{newName}'." );
            return false;
        }
        var name = editor.Code.Tokens[p.NameIndex];
        using( var e = editor.OpenGlobalEditor() )
        {
            e.Replace( p.NameIndex, new Token( name.TokenType, name.LeadingTrivias, JsonSerializer.Serialize( newName, _nameOptions ), name.TrailingTrivias ) );
        }
        return editor.Reparse( monitor );
    }

    /// <inheritdoc cref="RenameJsonProperty(SourceCodeEditor, IActivityMonitor, IReadOnlyList{string}, string, StringComparison)"/>
    public static bool RenameJsonProperty( this SourceCodeEditor editor,
                                           IActivityMonitor monitor,
                                           string path,
                                           string newName,
                                           StringComparison comparison = StringComparison.Ordinal )
        => RenameJsonProperty( editor, monitor, JsonSourceCodeExtensions.SplitJsonPath( path ), newName, comparison );

    /// <summary>
    /// Replaces the strings of a value (the property names are not values): <paramref name="replace"/> gets each string
    /// (unescaped) and returns its new value, or null to keep it. The comments and the layout are kept.
    /// </summary>
    /// <param name="editor">This editor.</param>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="path">The path of the property whose value is scanned, empty for the whole document.</param>
    /// <param name="replace">Gets the new value of a string, null to keep it.</param>
    /// <param name="count">The number of strings replaced.</param>
    /// <param name="comparison">The property name comparison.</param>
    /// <returns>True on success, false on error.</returns>
    public static bool ReplaceJsonStrings( this SourceCodeEditor editor,
                                           IActivityMonitor monitor,
                                           IReadOnlyList<string> path,
                                           Func<string, string?> replace,
                                           out int count,
                                           StringComparison comparison = StringComparison.Ordinal )
    {
        Throw.CheckNotNullArgument( replace );
        count = 0;
        if( !CheckEditor( monitor, editor ) ) return false;
        var tokens = editor.Code.Tokens;
        int beg = 0, end = tokens.Count;
        if( path.Count > 0 )
        {
            var p = FindProperty( monitor, editor, path, comparison );
            if( p == null ) return false;
            (beg, end) = (p.ValueSpan.Beg, p.ValueSpan.End);
        }
        var replacements = new List<(int Index, Token Token)>();
        for( int i = beg; i < end; ++i )
        {
            var t = tokens[i];
            // A string followed by a colon is a property name.
            if( t.TokenType != TokenType.GenericString || (i + 1 < tokens.Count && tokens[i + 1].TokenType == TokenType.Colon) ) continue;
            var v = replace( JsonAnalyzer.UnescapeString( t.Text.Span ) );
            if( v == null ) continue;
            replacements.Add( (i, new Token( t.TokenType, t.LeadingTrivias, JsonSerializer.Serialize( v, _nameOptions ), t.TrailingTrivias )) );
        }
        count = replacements.Count;
        if( count == 0 ) return true;
        using( var e = editor.OpenGlobalEditor() )
        {
            foreach( var (index, token) in replacements ) e.Replace( index, token );
        }
        return editor.Reparse( monitor );
    }

    /// <inheritdoc cref="ReplaceJsonStrings(SourceCodeEditor, IActivityMonitor, IReadOnlyList{string}, Func{string, string?}, out int, StringComparison)"/>
    public static bool ReplaceJsonStrings( this SourceCodeEditor editor,
                                           IActivityMonitor monitor,
                                           string path,
                                           Func<string, string?> replace,
                                           out int count,
                                           StringComparison comparison = StringComparison.Ordinal )
        => ReplaceJsonStrings( editor, monitor, JsonSourceCodeExtensions.SplitJsonPath( path ), replace, out count, comparison );

    /// <summary>
    /// Appends a value at the end of an array, on the layout of its last item (its own line or the same line). An empty
    /// array becomes <c>[ value ]</c>, or a multi-line one when it spans lines.
    /// </summary>
    /// <param name="editor">This editor.</param>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="path">The path of the property whose value is the array.</param>
    /// <param name="jsonValue">The value (JSON), written with a zero base indentation.</param>
    /// <param name="comparison">The property name comparison.</param>
    /// <returns>True on success, false on error.</returns>
    public static bool AddJsonArrayItem( this SourceCodeEditor editor,
                                         IActivityMonitor monitor,
                                         IReadOnlyList<string> path,
                                         string jsonValue,
                                         StringComparison comparison = StringComparison.Ordinal )
    {
        if( !CheckEditor( monitor, editor ) ) return false;
        var a = FindArray( monitor, editor, path, comparison );
        if( a == null ) return false;
        var layout = new Layout( editor.Code );
        var items = editor.Code.GetJsonArrayItems( a );
        if( items.Count > 0 )
        {
            var last = items[^1];
            return AppendAfter( monitor, editor, layout, last.Beg, last.End,
                                indentation => ParseValue( monitor, layout.Indent( jsonValue, indentation ) ) );
        }
        var tokens = editor.Code.Tokens;
        int openIdx = a.Span.Beg;
        int closeIdx = a.Span.End - 1;
        var open = tokens[openIdx];
        var close = tokens[closeIdx];
        var arrayIndentation = layout.LineIndentation( openIdx );
        bool multiLine = HasNewLine( open.TrailingTrivias ) || HasNewLine( close.LeadingTrivias );
        var itemIndentation = multiLine ? arrayIndentation + layout.IndentUnit : arrayIndentation;
        var item = ParseValue( monitor, layout.Indent( jsonValue, itemIndentation ) );
        if( item == null ) return false;
        item[0] = With( item[0], leading: Whitespace( multiLine ? itemIndentation : " " ) );
        item[^1] = With( item[^1], trailing: Whitespace( multiLine ? layout.NewLine : " " ) );
        using( var e = editor.OpenGlobalEditor() )
        {
            if( IsWhitespaceOnly( open.TrailingTrivias ) ) e.Replace( openIdx, With( open, trailing: multiLine ? Whitespace( layout.NewLine ) : ImmutableArray<Trivia>.Empty ) );
            if( IsWhitespaceOnly( close.LeadingTrivias ) ) e.Replace( closeIdx, With( close, leading: multiLine ? Whitespace( arrayIndentation ) : ImmutableArray<Trivia>.Empty ) );
            e.InsertAt( openIdx + 1, item.ToArray() );
        }
        return editor.Reparse( monitor );
    }

    /// <inheritdoc cref="AddJsonArrayItem(SourceCodeEditor, IActivityMonitor, IReadOnlyList{string}, string, StringComparison)"/>
    public static bool AddJsonArrayItem( this SourceCodeEditor editor,
                                         IActivityMonitor monitor,
                                         string path,
                                         string jsonValue,
                                         StringComparison comparison = StringComparison.Ordinal )
        => AddJsonArrayItem( editor, monitor, JsonSourceCodeExtensions.SplitJsonPath( path ), jsonValue, comparison );

    /// <summary>
    /// Removes an item of an array with its comma, the comments on the lines above it and the comment that follows it on
    /// its line. An array that becomes empty is written <c>[]</c> when it has no comment.
    /// </summary>
    /// <param name="editor">This editor.</param>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="path">The path of the property whose value is the array.</param>
    /// <param name="index">The index of the item (see <see cref="JsonSourceCodeExtensions.GetJsonArrayItems"/>).</param>
    /// <param name="comparison">The property name comparison.</param>
    /// <returns>True on success, false on error.</returns>
    public static bool RemoveJsonArrayItem( this SourceCodeEditor editor,
                                            IActivityMonitor monitor,
                                            IReadOnlyList<string> path,
                                            int index,
                                            StringComparison comparison = StringComparison.Ordinal )
    {
        if( !CheckEditor( monitor, editor ) ) return false;
        var a = FindArray( monitor, editor, path, comparison );
        if( a == null ) return false;
        var items = editor.Code.GetJsonArrayItems( a );
        if( index < 0 || index >= items.Count )
        {
            monitor.Error( $"The JSON array '{string.Join( ':', path )}' has no item {index} (it has {items.Count})." );
            return false;
        }
        return RemoveItem( monitor, editor, items[index].Beg, items[index].End );
    }

    /// <inheritdoc cref="RemoveJsonArrayItem(SourceCodeEditor, IActivityMonitor, IReadOnlyList{string}, int, StringComparison)"/>
    public static bool RemoveJsonArrayItem( this SourceCodeEditor editor,
                                            IActivityMonitor monitor,
                                            string path,
                                            int index,
                                            StringComparison comparison = StringComparison.Ordinal )
        => RemoveJsonArrayItem( editor, monitor, JsonSourceCodeExtensions.SplitJsonPath( path ), index, comparison );

    static JsonArraySpan? FindArray( IActivityMonitor monitor, SourceCodeEditor editor, IReadOnlyList<string> path, StringComparison comparison )
    {
        var p = FindProperty( monitor, editor, path, comparison );
        if( p == null ) return null;
        if( p.Value is JsonArraySpan a ) return a;
        monitor.Error( $"The JSON property '{string.Join( ':', path )}' is not an array." );
        return null;
    }

    static bool CheckEditor( IActivityMonitor monitor, SourceCodeEditor editor )
    {
        Throw.CheckNotNullArgument( editor );
        if( editor.Analyzer is not JsonAnalyzer )
        {
            monitor.Error( "The SourceCodeEditor must be bound to the JsonAnalyzer to edit JSON." );
            return false;
        }
        if( editor.NeedReparse && !editor.Reparse( monitor ) ) return false;
        return true;
    }

    static JsonPropertySpan? FindProperty( IActivityMonitor monitor, SourceCodeEditor editor, IReadOnlyList<string> path, StringComparison comparison )
    {
        Throw.CheckArgument( path.Count > 0 );
        var p = editor.Code.FindJsonProperty( path, comparison );
        if( p == null )
        {
            monitor.Error( $"Unable to find the JSON property '{string.Join( ':', path )}'." );
        }
        return p;
    }

    static List<Token>? ParseValue( IActivityMonitor monitor, string jsonValue )
    {
        var r = new JsonAnalyzer().Parse( jsonValue.AsMemory() );
        if( !r.Success || r.SourceCode.Tokens.Count == 0 )
        {
            monitor.Error( $"Invalid JSON value: {r.FirstError?.ErrorMessage ?? "empty"}{Environment.NewLine}{jsonValue}" );
            return null;
        }
        return Detach( r.SourceCode.Tokens );
    }

    static List<Token>? ParseProperty( IActivityMonitor monitor, string name, string jsonValue )
    {
        var quoted = JsonSerializer.Serialize( name, _nameOptions );
        var r = new JsonAnalyzer().Parse( $"{{{quoted}: {jsonValue}}}".AsMemory() );
        if( !r.Success )
        {
            monitor.Error( $"Invalid JSON value: {r.FirstError?.ErrorMessage}{Environment.NewLine}{jsonValue}" );
            return null;
        }
        var t = r.SourceCode.Tokens;
        return Detach( t.Skip( 1 ).Take( t.Count - 2 ) );
    }

    // The parsed tokens reference their own text: they are kept as they are (their text is the inserted text).
    static List<Token> Detach( IEnumerable<Token> tokens ) => tokens.ToList();

    static Token With( Token t, ImmutableArray<Trivia>? leading = null, ImmutableArray<Trivia>? trailing = null )
    {
        return new Token( t.TokenType, leading ?? t.LeadingTrivias, t.Text, trailing ?? t.TrailingTrivias );
    }

    static ImmutableArray<Trivia> Whitespace( string s ) => s.Length == 0
                                                            ? ImmutableArray<Trivia>.Empty
                                                            : [new Trivia( TokenType.Whitespace, s )];

    static bool HasNewLine( ImmutableArray<Trivia> trivias )
    {
        foreach( var t in trivias ) if( t.Content.Span.Contains( '\n' ) ) return true;
        return false;
    }

    static bool IsWhitespaceOnly( ImmutableArray<Trivia> trivias )
    {
        foreach( var t in trivias ) if( t.TokenType != TokenType.Whitespace ) return false;
        return true;
    }

    // The layout of the edited code: its new line, its indentation unit, the indentation of a line.
    internal readonly struct Layout
    {
        readonly IReadOnlyList<Token> _tokens;
        public readonly string NewLine;
        public readonly string IndentUnit;

        public Layout( SourceCode code )
        {
            _tokens = code.Tokens;
            var text = code.ToString();
            int iNL = text.IndexOf( '\n' );
            NewLine = iNL > 0 && text[iNL - 1] == '\r' ? "\r\n" : iNL >= 0 ? "\n" : Environment.NewLine;
            IndentUnit = "  ";
            foreach( var o in code.Spans.AllSpans.OfType<JsonObjectSpan>() )
            {
                var first = o.Properties.FirstOrDefault();
                if( first != null && IsLineStart( first.NameIndex ) )
                {
                    var objectIndentation = LineIndentation( o.Span.Beg );
                    var propertyIndentation = LineIndentation( first.NameIndex );
                    if( propertyIndentation.Length > objectIndentation.Length
                        && propertyIndentation.StartsWith( objectIndentation, StringComparison.Ordinal ) )
                    {
                        IndentUnit = propertyIndentation.Substring( objectIndentation.Length );
                        break;
                    }
                }
            }
        }

        public bool IsLineStart( int index )
        {
            if( index == 0 ) return true;
            return HasNewLine( _tokens[index - 1].TrailingTrivias ) || HasNewLine( _tokens[index].LeadingTrivias );
        }

        // The indentation of the line of the token at index: the whitespace that starts the line.
        public string LineIndentation( int index )
        {
            while( index > 0 && !IsLineStart( index ) ) --index;
            var leading = new StringBuilder();
            foreach( var t in _tokens[index].LeadingTrivias ) leading.Append( t.Content );
            var s = leading.ToString();
            int iNL = s.LastIndexOf( '\n' );
            if( iNL >= 0 ) s = s.Substring( iNL + 1 );
            int i = 0;
            while( i < s.Length && (s[i] == ' ' || s[i] == '\t') ) ++i;
            return s.Substring( 0, i );
        }

        // The lines after the first one are indented (the empty lines stay empty).
        public string Indent( string jsonValue, string indentation )
        {
            var lines = jsonValue.Replace( "\r\n", "\n" ).Trim().Split( '\n' );
            for( int i = 1; i < lines.Length; ++i )
            {
                if( lines[i].Length > 0 ) lines[i] = indentation + lines[i];
            }
            return string.Join( NewLine, lines );
        }

        public ImmutableArray<Trivia> EnsureEndsWithNewLine( ImmutableArray<Trivia> trivias )
        {
            return HasNewLine( trivias ) ? trivias : trivias.Add( new Trivia( TokenType.Whitespace, NewLine ) );
        }
    }
}
