namespace CK.Transform.Core;

/// <summary>
/// Implemented by an <see cref="Analyzer"/> whose spans are built on demand: its parse produces the tokens only (it adds
/// no span), and the <see cref="SourceCode.Spans"/> are built from the tokens the first time they are read. A change of
/// the tokens discards them: they are built again at the next read.
/// <para>
/// A span of such a source code is valid until the next change of its tokens (<see cref="SourceCode.Version"/>): the
/// spans are a view of the tokens, they are never shifted by the edits.
/// </para>
/// </summary>
public interface ISourceSpanBuilder
{
    /// <summary>
    /// Builds the spans of a source code from its <see cref="SourceCode.Tokens"/> (never from its <see cref="SourceCode.Spans"/>).
    /// <para>
    /// The tokens may not be the ones of a parse: an edit can insert any token (a <see cref="TokenType.GenericAny"/>
    /// raw text before a reparse). A token that is unknown here is content without structure.
    /// </para>
    /// </summary>
    /// <param name="code">The source code.</param>
    /// <param name="collector">Collects the spans (in any order, as long as they don't intersect).</param>
    void BuildSpans( SourceCode code, SourceSpanCollector collector );
}

/// <summary>
/// Collects the spans built by a <see cref="ISourceSpanBuilder"/>.
/// </summary>
public readonly struct SourceSpanCollector
{
    readonly SourceSpanRoot _root;

    internal SourceSpanCollector( SourceSpanRoot root ) => _root = root;

    /// <summary>
    /// Adds a span. This throws if the span is already attached or if it intersects an already added span.
    /// </summary>
    /// <typeparam name="T">The span type.</typeparam>
    /// <param name="span">The span to add.</param>
    /// <returns>The <paramref name="span"/>.</returns>
    public T Add<T>( T span ) where T : SourceSpan
    {
        _root.Add( span );
        return span;
    }
}
