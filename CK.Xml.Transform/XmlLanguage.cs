using CK.Transform.Core;

namespace CK.Xml.Transform;

/// <summary>
/// The XML language. Accepts the ".xml", ".csproj", ".props", ".targets" and ".slnx" file name extensions.
/// </summary>
public sealed class XmlLanguage : TransformLanguage
{
    internal const string _languageName = "Xml";

    /// <summary>
    /// Initializes a new XmlLanguage instance.
    /// </summary>
    public XmlLanguage()
        : base( _languageName, ".xml", ".csproj", ".props", ".targets", ".slnx" )
    {
    }

    /// <inheritdoc/>
    protected override TransformLanguageAnalyzer CreateAnalyzer( TransformerHost.Language language )
    {
        return new XmlTransformStatementAnalyzer( language, new XmlAnalyzer() );
    }
}

sealed class XmlTransformStatementAnalyzer : TransformLanguageAnalyzer
{
    internal XmlTransformStatementAnalyzer( TransformerHost.Language language, XmlAnalyzer analyzer )
        : base( language, analyzer )
    {
    }
}
