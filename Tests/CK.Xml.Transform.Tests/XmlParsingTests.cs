using CK.Transform.Core;
using NUnit.Framework;
using Shouldly;
using System;
using System.Linq;
using static CK.Testing.MonitorTestHelper;

namespace CK.Xml.Transform.Tests;

[TestFixture]
public class XmlParsingTests
{
    internal const string Project = """
        <?xml version="1.0" encoding="utf-8"?>
        <!-- The project. -->
        <Project Sdk="Microsoft.NET.Sdk">

          <PropertyGroup>
            <TargetFramework>net10.0</TargetFramework>
            <Description><![CDATA[A <description> & more.]]></Description>
          </PropertyGroup>

          <ItemGroup>
            <!-- The core. -->
            <PackageReference Include="CK.Core" Version="1.0.0" />
            <PackageReference Include='CK.Monitoring' Version="2.0.0"/> <!-- Logs. -->
            <ProjectReference Include="..\Other\Other.csproj" Condition=" '$(X)' == 'A&amp;B' " />
          </ItemGroup>

        </Project>
        """;

    [Test]
    public void the_text_is_kept_exactly()
    {
        var code = new XmlAnalyzer().ParseOrThrow( Project );
        code.ToString().ShouldBe( Project );
        code.HasOnDemandSpans.ShouldBeTrue();
        var root = code.GetXmlRootElement().ShouldNotBeNull();
        root.Name.ShouldBe( "Project" );
        root.GetAttribute( "Sdk" ).ShouldBe( "Microsoft.NET.Sdk" );
        root.Elements.Select( e => e.Name ).ShouldBe( ["PropertyGroup", "ItemGroup"] );
        code.ToString().ShouldBe( Project );
    }

    [Test]
    public void the_comments_and_white_spaces_are_trivias()
    {
        var code = new XmlAnalyzer().ParseOrThrow( Project );
        var tokens = code.Tokens;
        tokens[0].TokenType.IsXmlProcessingInstruction().ShouldBeTrue();
        tokens[1].Text.ToString().ShouldBe( "<Project" );
        tokens[1].LeadingTrivias.Select( t => t.Content.ToString().ReplaceLineEndings() )
                 .ShouldBe( ["<!-- The project. -->", Environment.NewLine] );
        tokens.Where( t => t.TokenType.IsXmlText() ).Select( t => t.Text.ToString() ).ShouldBe( ["net10.0"] );
        tokens.Count( t => t.TokenType.IsXmlCData() ).ShouldBe( 1 );
        tokens.Count( t => t.TokenType == TokenType.Equals ).ShouldBe( 7 );
    }

    [Test]
    public void navigation()
    {
        var code = new XmlAnalyzer().ParseOrThrow( Project );
        var refs = code.SelectXmlElements( "Project/ItemGroup/PackageReference" ).ToList();
        refs.Select( r => r.GetAttribute( "Include" ) ).ShouldBe( ["CK.Core", "CK.Monitoring"] );
        refs[1].IsEmptyElementTag.ShouldBeTrue();
        refs[1].FindAttribute( "Include" ).ShouldNotBeNull().Quote.ShouldBe( '\'' );
        code.SelectXmlElements( "project/itemgroup/packagereference" ).ShouldBeEmpty();
        code.SelectXmlElements( "project/itemgroup/packagereference", StringComparison.OrdinalIgnoreCase ).Count().ShouldBe( 2 );

        var p = code.GetAllXmlElements().Single( e => e.HasName( "ProjectReference" ) );
        p.GetAttribute( "Condition" ).ShouldBe( " '$(X)' == 'A&B' " );
        p.Attributes.Select( a => a.Name ).ShouldBe( ["Include", "Condition"] );
        p.ParentElement.ShouldNotBeNull().Name.ShouldBe( "ItemGroup" );

        var props = code.GetXmlRootElement()!.FindElement( "PropertyGroup" ).ShouldNotBeNull();
        props.FindElement( "TargetFramework" )!.Text.ShouldBe( "net10.0" );
        props.FindElement( "Description" )!.Text.ShouldBe( "A <description> & more." );
        props.Text.ShouldBe( "" );
        code.GetXmlRootElement()!.Descendants.Count().ShouldBe( 7 );
    }

    [Test]
    public void a_fragment_is_valid()
    {
        var code = new XmlAnalyzer().ParseOrThrow( "Some text <A/> &amp; <B x='1'>b</B>" );
        code.GetXmlElements().Select( e => e.Name ).ShouldBe( ["A", "B"] );
        code.Tokens[0].Text.ToString().ShouldBe( "Some text" );
        new XmlAnalyzer().ParseOrThrow( "" ).Tokens.ShouldBeEmpty();
        new XmlAnalyzer().ParseOrThrow( "  <!-- only a comment -->  " ).Tokens.ShouldBeEmpty();
    }

    [TestCase( "<A></B>", "Expected '</A>', got '</B>'." )]
    [TestCase( "<A><B></A>", "Expected '</B>', got '</A>'." )]
    [TestCase( "</A>", "Unexpected end tag '</A>': no element is opened." )]
    [TestCase( "<A>", "Missing '</A>'." )]
    [TestCase( "<A x='1' x='2'/>", "Duplicate attribute 'x' in element 'A'." )]
    [TestCase( "<A x/>", "Expected '='." )]
    [TestCase( "<A x=1/>", "Expected 'a quoted attribute value'." )]
    [TestCase( "<A x='<'/>", "Expected 'a quoted attribute value'." )]
    [TestCase( "<A <!-- c -->/>", "Missing 'an attribute, > or /> (element A)'." )]
    [TestCase( "<A/> <!-- unterminated", "Unterminated comment." )]
    [TestCase( "< A/>", "Invalid markup." )]
    [TestCase( "<A/><![CDATA[ x", "Invalid markup." )]
    public void well_formedness_errors( string text, string error )
    {
        var r = new XmlAnalyzer().Parse( text );
        r.Success.ShouldBeFalse();
        r.FirstError!.ErrorMessage.ShouldBe( error );
    }

    [Test]
    public void spans_are_built_on_demand_and_invalidated_by_an_edit()
    {
        var code = new XmlAnalyzer().ParseOrThrow( "<A><B/></A>" );
        int version = code.Version;
        var a = code.GetXmlRootElement()!;
        var b = a.Elements.Single();
        a.IsCurrent.ShouldBeTrue();
        // Reading the spans again doesn't build them again.
        code.GetXmlRootElement().ShouldBeSameAs( a );
        using( var editor = new SourceCodeEditor( code ) )
        {
            editor.SetXmlAttribute( TestHelper.Monitor, b, "x", "1" ).ShouldBeTrue();
            code.Version.ShouldBeGreaterThan( version );
            a.IsCurrent.ShouldBeFalse();
            b.IsCurrent.ShouldBeFalse();
            a.IsDetached.ShouldBeTrue();
            Should.Throw<InvalidOperationException>( () => b.Name );
            Should.Throw<ArgumentException>( () => editor.SetXmlAttribute( TestHelper.Monitor, b, "y", "2" ) );
            Should.Throw<InvalidOperationException>( () => editor.AddSourceSpan( new XmlElementSpanFake() ) );
            var newB = code.GetXmlRootElement()!.Elements.Single();
            newB.GetAttribute( "x" ).ShouldBe( "1" );
        }
        code.ToString().ShouldBe( "<A><B x=\"1\"/></A>" );
    }

    sealed class XmlElementSpanFake : SourceSpan
    {
        public XmlElementSpanFake() : base( 0, 1 ) { }
    }

    [Test]
    public void encoding()
    {
        XmlEncoding.Decode( "a &lt;&gt;&amp;&quot;&apos; &#65;&#x42; &unknown; & b" ).ShouldBe( "a <>&\"' AB &unknown; & b" );
        XmlEncoding.EscapeText( "a<b>&c" ).ShouldBe( "a&lt;b&gt;&amp;c" );
        XmlEncoding.QuoteAttributeValue( "a\"b'c<" ).ShouldBe( "\"a&quot;b'c&lt;\"" );
        XmlEncoding.QuoteAttributeValue( "a\"b'c", '\'' ).ShouldBe( "'a\"b&apos;c'" );
    }
}
