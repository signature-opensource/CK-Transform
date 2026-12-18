# CK.Xml.Transform

Project files (`.csproj`, `.props`, `.targets`), solution files (`.slnx`) and other XML files are read by people: their
comments are documentation and their layout matters. A tool that adds a reference or changes an attribute must not
reformat the file nor drop its comments, and must not edit it with regular expressions that a comment or an unusual
layout fools. This project is the XML language of [CK.Transform.Core](../CK.Transform.Core/README.md): it keeps the
source text exactly, lets the transformers of the core apply to it, and edits a document element by element, changing
only the edited tokens.

## The language

[`XmlLanguage`](XmlLanguage.cs) is the `TransformLanguage` named `Xml`, for the `.xml`, `.csproj`, `.props`, `.targets`
and `.slnx` files:

```csharp
var host = new TransformerHost( new XmlLanguage() );
var function = host.TryParseFunction( monitor, """"
    create <csproj> transformer
    begin
        inject """

               <ProjectReference Include="A.csproj" />

               """ into <References>;
    end
    """" );
SourceCode? result = host.Transform( monitor, source, function );
```

The statements are the ones of the core (`inject ... into`, `in`, `replace`, `insert`, `unless`, `reparse` and the
`begin` ... `end` blocks). The span specification `{element}` selects the innermost elements (`in last {element} where
"<TargetFramework>"`). A match pattern (`"..."`) is parsed into XML tokens and must match whole tokens. An injection
point is a comment that contains `<Name />` (like `<!--<Name/>-->`): once something is injected into it, it becomes
`<!--<Name>-->` ... `<!--</Name>-->`.

## The analyzer

[`XmlAnalyzer`](XmlAnalyzer.cs) is the `TargetLanguageAnalyzer` of the language. It is strict: the text must be
well-formed (an end tag closes the last opened element, an attribute value is quoted and appears once in its element),
and the parse stops on the first error. It accepts a fragment: zero or more elements, with text around them.

- The white spaces between the markup and the comments (`<!-- ... -->`) are trivias: they survive every edit.
- A text is a token from its first to its last non white space character; a `<![CDATA[ ... ]]>` section is text too.
- The XML declaration, the processing instructions (`<?...?>`) and the `<!DOCTYPE ...>` are opaque tokens.

The tokens are described by the predicates of [`XmlTokenTypeExtensions`](XmlTokenTypeExtensions.cs) (which reserves
the token class n°21 for "Xml"): `IsXmlStartTag` (`<name`), then the attributes (`IsXmlAttributeName`, a
`TokenType.Equals`, `IsXmlAttributeValue`), then `IsXmlStartTagClose` (`>`) or `IsXmlEmptyElementClose` (`/>`);
`IsXmlEndTag` (`</name>`), `IsXmlText`, `IsXmlCData`, `IsXmlProcessingInstruction` and `IsXmlDocType`.
[`XmlEncoding`](XmlEncoding.cs) decodes the references of a text or a value (`XmlEncoding.Decode`) and escapes them
(`XmlEncoding.EscapeText`, `XmlEncoding.QuoteAttributeValue`).

### Elements built on demand

The parse produces the tokens only. The analyzer is a `ISourceSpanBuilder` (see the
[spans built on demand](../CK.Transform.Core/README.md#spans-built-on-demand)): the [`XmlElementSpan`](XmlElementSpan.cs)
are built from the tokens when the spans are read, and built again after a change of the tokens. An element holds token
indexes only; its name, attributes and text are read from the tokens. It is valid until the next change of its code
(`XmlElementSpan.IsCurrent`): its members throw once the code has changed, the elements must be read again.

| Member | Gives |
|--------|-------|
| `Name`, `HasName( name, comparison )` | The element name. |
| `Attributes`, `FindAttribute( name, comparison )`, `GetAttribute( name, comparison )` | The `XmlAttribute` (`Name`, decoded `Value`, `Quote`, `NameIndex`, `ValueIndex`) or the decoded value. |
| `Elements`, `ElementsNamed`, `FindElement`, `Descendants`, `DescendantsNamed`, `HasElements`, `ParentElement` | The element tree. |
| `Text` | The decoded text tokens and CDATA sections of the element (not of its child elements), trimmed. |
| `IsEmptyElementTag`, `StartTagIndex`, `StartTagCloseIndex`, `EndTagIndex`, `ContentStart`, `ContentEnd` | The tokens of the element. |

[`XmlSourceCodeExtensions`](XmlSourceCodeExtensions.cs) navigates a `SourceCode`: `GetXmlElements` (the top level
elements), `GetXmlRootElement`, `GetAllXmlElements`, `SelectXmlElements( "Project/ItemGroup/PackageReference" )` and
`GetXmlElementAt( index )`.

The names are compared with a `StringComparison`: XML names are case sensitive (`Ordinal`, the default), the MSBuild
ones are not (`OrdinalIgnoreCase`).

## Editing

[`XmlCodeEditorExtensions`](XmlCodeEditorExtensions.cs) edits through a `SourceCodeEditor`. The code is not reparsed:
the new tokens are XML tokens, and the elements are built again on demand. The elements given to these methods must be
current (read after the last edit). The methods that can fail (`AddXmlElement`, `SetXmlAttribute`, `SetXmlText`) take
the monitor after the editor: on failure (an invalid XML fragment, a text in an element that has child elements), an
error is logged in it.

```csharp
var code = new XmlAnalyzer().ParseOrThrow( text );
using( var editor = new SourceCodeEditor( code ) )
{
    var group = code.SelectXmlElements( "Project/ItemGroup", StringComparison.OrdinalIgnoreCase ).First();
    editor.AddXmlElement( monitor, group, """<PackageReference Include="CK.Core" Version="1.0.0" />""" );
    var old = code.GetAllXmlElements().Where( e => e.GetAttribute( "Include" ) == "Old" );
    editor.RemoveXmlElements( old );
}
string result = code.ToString();
```

| Method | What it does to the layout |
|--------|----------------------------|
| `AddXmlElement( parent, xml, after )` | Adds the fragment (elements, with their comments) after `after` or after the last child element, on its own line with the indentation of its siblings (inline when they are inline). A parent without child elements (`<X />`, `<X></X>`) becomes a multi-line one when it starts a line, indented by the indentation unit of the document. When blank lines are above and below the anchor (the siblings are separated by blank lines), the fragment comes after the blank line below, followed by one when a sibling follows it. Returns the first added element. |
| `RemoveXmlElement( element )` | Removes the element; when it starts a line, its line, the comments on the lines right above it (up to a blank line) and the comment after it on its line; the blank line above goes too when a blank line or the end tag of the parent follows (no blank line is doubled nor left before an end tag). A parent left without child elements is not removed. |
| `RemoveXmlElements( elements )` | Removes several elements (read before the first removal) the same way. |
| `SetXmlAttribute( element, name, value )` | Replaces the value token (with its quote), or adds the attribute after the last one. |
| `RemoveXmlAttribute( element, name )` | Removes the attribute and the white space before it. |
| `SetXmlText( element, text )` | Replaces the text tokens of an element without child elements: `<X />` becomes `<X>text</X>`, white spaces alone become `<X>text</X>`, an empty text removes the text. |

A fragment is written with a zero base indentation: a multi-line fragment is indented at the level of the new element.
The line endings are the ones of the document (its first line ending, or `Environment.NewLine` when it has none); the
indentation unit is read from the document (two spaces when it has no nested element on its own line).

## Tests

The tests in [CK.Xml.Transform.Tests](../Tests/CK.Xml.Transform.Tests) parse a commented project file
(`XmlParsingTests`), edit it and compare the result byte for byte (`XmlEditTests`), and apply the statements of the core
(`XmlTransformTests`).
