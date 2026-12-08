using CK.Core;
using CK.Transform.Core;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CK.Xml.Transform;

/// <summary>
/// Navigation in a <see cref="SourceCode"/> parsed by the <see cref="XmlAnalyzer"/>. Reading the elements builds the
/// spans (see <see cref="SourceCode.Spans"/>): they are valid until the next change of the code.
/// </summary>
public static class XmlSourceCodeExtensions
{
    /// <summary>
    /// Gets the top level elements (a document has one, a fragment can have more).
    /// </summary>
    /// <param name="code">This source code.</param>
    /// <returns>The top level elements.</returns>
    public static IEnumerable<XmlElementSpan> GetXmlElements( this SourceCode code ) => code.Spans.OfType<XmlElementSpan>();

    /// <summary>
    /// Gets the first top level element (the root element of a document) or null.
    /// </summary>
    /// <param name="code">This source code.</param>
    /// <returns>The root element or null.</returns>
    public static XmlElementSpan? GetXmlRootElement( this SourceCode code ) => GetXmlElements( code ).FirstOrDefault();

    /// <summary>
    /// Gets all the elements (depth first).
    /// </summary>
    /// <param name="code">This source code.</param>
    /// <returns>All the elements.</returns>
    public static IEnumerable<XmlElementSpan> GetAllXmlElements( this SourceCode code ) => code.Spans.AllSpans.OfType<XmlElementSpan>();

    /// <summary>
    /// Selects the elements by a path of element names separated by '/', from the top level elements:
    /// <c>"Project/ItemGroup/PackageReference"</c> selects the <c>PackageReference</c> of every <c>ItemGroup</c> of the
    /// <c>Project</c> root element.
    /// </summary>
    /// <param name="code">This source code.</param>
    /// <param name="path">The element names separated by '/'.</param>
    /// <param name="comparison">
    /// The name comparison. XML names are case sensitive, the MSBuild ones are not (use <see cref="StringComparison.OrdinalIgnoreCase"/>).
    /// </param>
    /// <returns>The selected elements, in document order.</returns>
    public static IEnumerable<XmlElementSpan> SelectXmlElements( this SourceCode code,
                                                                 string path,
                                                                 StringComparison comparison = StringComparison.Ordinal )
    {
        Throw.CheckNotNullOrEmptyArgument( path );
        var names = path.Split( '/' );
        IEnumerable<XmlElementSpan> current = GetXmlElements( code ).Where( e => e.HasName( names[0], comparison ) );
        for( int i = 1; i < names.Length; ++i )
        {
            var name = names[i];
            current = current.SelectMany( e => e.ElementsNamed( name, comparison ) );
        }
        return current;
    }

    /// <summary>
    /// Gets the deepest element that contains a token.
    /// </summary>
    /// <param name="code">This source code.</param>
    /// <param name="index">The token index.</param>
    /// <returns>The element or null.</returns>
    public static XmlElementSpan? GetXmlElementAt( this SourceCode code, int index )
    {
        var s = code.Spans.GetChildrenSpanAt( index );
        while( s != null && s is not XmlElementSpan ) s = s.Parent;
        return (XmlElementSpan?)s;
    }
}
