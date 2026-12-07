The XML language of CK.Transform: a strict analyzer that keeps the source text exactly (comments and layout), transformer functions for the .xml, .csproj, .props, .targets and .slnx files, and element edits that change only the edited tokens.

Register `XmlLanguage` in a `TransformerHost` to apply `create <csproj> transformer` functions to XML texts.
`XmlAnalyzer` parses the text into tokens (see `XmlTokenTypeExtensions`); its `XmlElementSpan` are built on demand.
`XmlSourceCodeExtensions` navigates the elements and `XmlCodeEditorExtensions` edits them (`AddXmlElement`,
`RemoveXmlElement`, `SetXmlAttribute`, `RemoveXmlAttribute`, `SetXmlText`).

See the [README](https://github.com/signature-opensource/CK-Transform/blob/stable/CK.Xml.Transform/README.md).
