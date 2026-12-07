using CK.Core;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;

namespace CK.Transform.Core;

/// <summary>
/// Source code is created by a <see cref="TokenizerHead"/> and can be mutated by a <see cref="SourceCodeEditor"/>
/// (only from a <see cref="TransformerHost.Transform(IActivityMonitor, string, IEnumerable{CK.Transform.Core.TransformerFunction})"/>).
/// </summary>
[DebuggerDisplay("{ToString(),nq}")]
public sealed class SourceCode
{
    internal readonly SourceSpanRoot _spans;
    // This can be a ImmutableList<Token> or a ImmutableList<Token>.Builder (a RB tree)
    // but ImmutableList is not that good for iteration and indexed access.
    // This should be benchmarked with real sized lists before considering this, but this is doable.
    List<Token> _tokens;
    string? _toString;
    // Not null when the spans are built on demand.
    ISourceSpanBuilder? _spanBuilder;
    bool _spansBuilt;
    int _version;
    // Flag for single SourceCodeEditor.
    internal bool HasEditor;

    internal SourceCode( List<Token> tokens, SourceSpanRoot spans, string? sourceText )
    {
        _spans = new SourceSpanRoot();
        if( spans._firstChild != null ) spans.TransferTo( _spans );
        _tokens = tokens;
        _toString = sourceText;
    }

    /// <summary>
    /// Gets the top spans.
    /// <para>
    /// When <see cref="HasOnDemandSpans"/> is true, they are built (from the tokens) by this call if the tokens have
    /// changed since the last build.
    /// </para>
    /// </summary>
    public ISourceSpanRoot Spans
    {
        get
        {
            if( _spanBuilder != null && !_spansBuilt ) BuildSpans();
            return _spans;
        }
    }

    /// <summary>
    /// Gets whether the spans are built on demand (by the <see cref="ISourceSpanBuilder"/> analyzer that parsed this
    /// code) rather than by the parse: a span is then valid until the next change of the tokens (see <see cref="Version"/>).
    /// </summary>
    public bool HasOnDemandSpans => _spanBuilder != null;

    /// <summary>
    /// Gets a number incremented each time the tokens change. A span built on demand (see <see cref="HasOnDemandSpans"/>)
    /// is valid only for the version it has been built for.
    /// </summary>
    public int Version => _version;

    /// <summary>
    /// Gets the tokens.
    /// </summary>
    public IReadOnlyList<Token> Tokens => _tokens;

    internal List<Token> InternalTokens => _tokens;

    internal void SetSpanBuilder( ISourceSpanBuilder builder )
    {
        Throw.CheckState( "An analyzer that builds its spans on demand must not add spans while parsing.", !_spans.HasChildren );
        _spanBuilder = builder;
        _spansBuilt = false;
    }

    void BuildSpans()
    {
        Throw.DebugAssert( _spanBuilder != null && !_spansBuilt && !_spans.HasChildren );
        // Set first: a builder that reads the Spans gets the ones built so far (no infinite recursion).
        _spansBuilt = true;
        _spanBuilder.BuildSpans( this, new SourceSpanCollector( _spans ) );
    }

    // Called by the editor before the tokens change: the spans are shifted, or discarded when they are built on demand.
    internal void OnInsertTokens( int index, int count, bool insertBefore )
    {
        if( _spanBuilder == null ) _spans.OnInsertTokens( index, count, insertBefore );
    }

    // Called by the editor once the tokens are removed: the spans are shifted, or discarded when they are built on demand.
    internal void OnRemoveTokens( TokenSpan removedHead )
    {
        if( _spanBuilder == null ) _spans.OnRemoveTokens( removedHead );
    }

    internal void OnTokensChanged()
    {
        _toString = null;
        ++_version;
        if( _spanBuilder != null && _spansBuilt )
        {
            // Detaches the spans: a span kept by a caller is no more in the code.
            _spans.ClearChildren();
            _spansBuilt = false;
        }
    }

    internal void TransferTo( SourceCode code )
    {
        code._tokens = _tokens;
        code._spans.ClearChildren();
        code._spanBuilder = _spanBuilder;
        code._spansBuilt = false;
        // Spans built on demand are built again for the target code (a span may reference its code).
        if( _spanBuilder == null && _spans.HasChildren ) _spans.TransferTo( code._spans );
        code.OnTokensChanged();
        code._toString = _toString;
    }

    /// <summary>
    /// Overridden to return the text of the source.
    /// </summary>
    /// <returns>The text.</returns>
    public override string ToString() => _toString ??= _tokens.Write( new StringBuilder() ).ToString();
}
