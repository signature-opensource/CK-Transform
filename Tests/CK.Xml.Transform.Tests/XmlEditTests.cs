using CK.Core;
using CK.Transform.Core;
using NUnit.Framework;
using Shouldly;
using System;
using System.Linq;
using static CK.Testing.MonitorTestHelper;

namespace CK.Xml.Transform.Tests;

[TestFixture]
public class XmlEditTests
{
    static string Edit( string source, Action<SourceCodeEditor, SourceCode> edit )
    {
        var code = new XmlAnalyzer().ParseOrThrow( source );
        bool hasError = false;
        using( TestHelper.Monitor.OnError( () => hasError = true ) )
        using( var editor = new SourceCodeEditor( code ) )
        {
            edit( editor, code );
        }
        hasError.ShouldBeFalse();
        var result = code.ToString();
        // The result is well-formed and its tokens are the ones of a parse.
        new XmlAnalyzer().ParseOrThrow( result ).ToString().ShouldBe( result );
        return result;
    }

    static XmlElementSpan Single( SourceCode code, string name ) => code.GetAllXmlElements().Single( e => e.Name == name );

    [Test]
    public void AddXmlElement_after_the_last_child()
    {
        var result = Edit( XmlParsingTests.Project, ( editor, code ) =>
        {
            var group = code.SelectXmlElements( "Project/ItemGroup" ).Single();
            var added = editor.AddXmlElement( TestHelper.Monitor, group, """<PackageReference Include="CK.New" Version="3.0.0" />""" ).ShouldNotBeNull();
            added.GetAttribute( "Include" ).ShouldBe( "CK.New" );
            added.IsCurrent.ShouldBeTrue();
        } );
        result.ShouldBe( XmlParsingTests.Project.Replace( """
                <ProjectReference Include="..\Other\Other.csproj" Condition=" '$(X)' == 'A&amp;B' " />

            """, """
                <ProjectReference Include="..\Other\Other.csproj" Condition=" '$(X)' == 'A&amp;B' " />
                <PackageReference Include="CK.New" Version="3.0.0" />

            """ ) );
    }

    [Test]
    public void AddXmlElement_after_an_element_with_a_comment_on_its_line()
    {
        var result = Edit( XmlParsingTests.Project, ( editor, code ) =>
        {
            var monitoring = code.GetAllXmlElements().Single( e => e.GetAttribute( "Include" ) == "CK.Monitoring" );
            editor.AddXmlElement( TestHelper.Monitor, monitoring.ParentElement!, """
                <!-- Comments and
                     several elements. -->
                <A>
                  <B />
                </A>
                <C />
                """, after: monitoring ).ShouldNotBeNull().Name.ShouldBe( "A" );
        } );
        result.ShouldBe( XmlParsingTests.Project.Replace( """
                <PackageReference Include='CK.Monitoring' Version="2.0.0"/> <!-- Logs. -->

            """, """
                <PackageReference Include='CK.Monitoring' Version="2.0.0"/> <!-- Logs. -->
                <!-- Comments and
                     several elements. -->
                <A>
                  <B />
                </A>
                <C />

            """ ) );
    }

    [TestCase( "<P>\n  <X />\n</P>", "<P>\n  <X>\n    <Y />\n  </X>\n</P>" )]
    [TestCase( "<P>\n    <X/>\n</P>", "<P>\n    <X>\n        <Y />\n    </X>\n</P>" )]
    [TestCase( "<P>\n\t<X a='1' />\n</P>", "<P>\n\t<X a='1'>\n\t\t<Y />\n\t</X>\n</P>" )]
    [TestCase( "<X />\n", "<X>\n  <Y />\n</X>\n" )]
    [TestCase( "<P><X /></P>", "<P><X><Y /></X></P>" )]
    public void AddXmlElement_in_an_empty_element_tag( string source, string expected )
    {
        var result = Edit( source, ( editor, code ) => editor.AddXmlElement( TestHelper.Monitor, Single( code, "X" ), "<Y />" ).ShouldNotBeNull() );
        result.ShouldBe( expected );
    }

    [TestCase( "<P>\n  <X></X>\n</P>", "<P>\n  <X>\n    <Y />\n  </X>\n</P>" )]
    [TestCase( "<P>\n  <X>\n  </X>\n</P>", "<P>\n  <X>\n    <Y />\n  </X>\n</P>" )]
    [TestCase( "<P>\n  <X> <!-- Empty. --> </X>\n</P>", "<P>\n  <X> <!-- Empty. -->\n    <Y />\n  </X>\n</P>" )]
    [TestCase( "<P>\n  <X>\n    <!-- Empty. -->\n  </X>\n</P>", "<P>\n  <X>\n    <!-- Empty. -->\n    <Y />\n  </X>\n</P>" )]
    [TestCase( "<P>\n  <X>text</X>\n</P>", "<P>\n  <X>text<Y /></X>\n</P>" )]
    [TestCase( "<P><X></X></P>", "<P><X><Y /></X></P>" )]
    public void AddXmlElement_in_an_element_without_child( string source, string expected )
    {
        var result = Edit( source, ( editor, code ) => editor.AddXmlElement( TestHelper.Monitor, Single( code, "X" ), "<Y />" ).ShouldNotBeNull() );
        result.ShouldBe( expected );
    }

    [Test]
    public void AddXmlElement_inline_and_crlf()
    {
        Edit( "<P><A/> <B/></P>", ( editor, code ) => editor.AddXmlElement( TestHelper.Monitor, Single( code, "P" ), "<C/>", Single( code, "A" ) ) )
            .ShouldBe( "<P><A/> <C/> <B/></P>" );
        Edit( "<P>\r\n  <A/>\r\n</P>", ( editor, code ) => editor.AddXmlElement( TestHelper.Monitor, Single( code, "P" ), "<B>\n  <C/>\n</B>" ) )
            .ShouldBe( "<P>\r\n  <A/>\r\n  <B>\r\n    <C/>\r\n  </B>\r\n</P>" );
    }

    [Test]
    public void AddXmlElement_errors()
    {
        var code = new XmlAnalyzer().ParseOrThrow( "<P/>" );
        using var editor = new SourceCodeEditor( code );
        using( TestHelper.Monitor.CollectTexts( out var logs ) )
        {
            editor.AddXmlElement( TestHelper.Monitor, code.GetXmlRootElement()!, "<A>" ).ShouldBeNull();
            editor.AddXmlElement( TestHelper.Monitor, code.GetXmlRootElement()!, "text" ).ShouldBeNull();
            logs.ShouldContain( l => l.StartsWith( "Missing '</A>'." ) );
            logs.ShouldContain( l => l.StartsWith( "No XML element in:" ) );
        }
        code.ToString().ShouldBe( "<P/>" );
    }

    [Test]
    public void RemoveXmlElement_with_the_comments_above_and_on_its_line()
    {
        var result = Edit( XmlParsingTests.Project, ( editor, code ) =>
        {
            editor.RemoveXmlElement( code.GetAllXmlElements().Single( e => e.GetAttribute( "Include" ) == "CK.Core" ) );
            editor.RemoveXmlElement( code.GetAllXmlElements().Single( e => e.GetAttribute( "Include" ) == "CK.Monitoring" ) );
        } );
        result.ShouldBe( XmlParsingTests.Project.Replace( """
                <!-- The core. -->
                <PackageReference Include="CK.Core" Version="1.0.0" />
                <PackageReference Include='CK.Monitoring' Version="2.0.0"/> <!-- Logs. -->

            """, "" ) );
    }

    [TestCase( "<P>\n  <A/>\n\n  <B/>\n  <C/>\n</P>", "B", "<P>\n  <A/>\n\n  <C/>\n</P>" )]
    [TestCase( "<P>\n  <A/>\n\n  <!-- B -->\n  <B/>\n  <C/>\n</P>", "B", "<P>\n  <A/>\n\n  <C/>\n</P>" )]
    [TestCase( "<P>\n  <!-- Not about A. -->\n\n  <A/>\n</P>", "A", "<P>\n  <!-- Not about A. -->\n</P>" )]
    [TestCase( "<P>\n  <A/>\n\n  <B/>\n\n  <C/>\n</P>", "B", "<P>\n  <A/>\n\n  <C/>\n</P>" )]
    [TestCase( "<P>\n  <A/>\n\n  <B/>\n</P>", "B", "<P>\n  <A/>\n</P>" )]
    [TestCase( "<P>\n  <!-- A1 --> <!-- A2 -->\n  <!-- A3 -->\n  <A>\n    <B/>\n  </A>\n</P>", "A", "<P>\n</P>" )]
    [TestCase( "<P>\n  <A/>\n</P>", "A", "<P>\n</P>" )]
    [TestCase( "<P><A/> <B/></P>", "A", "<P><B/></P>" )]
    [TestCase( "<P><A/> <B/></P>", "B", "<P><A/> </P>" )]
    [TestCase( "<A/>\n<B/>\n", "B", "<A/>\n" )]
    [TestCase( "<A/>\n<!-- B -->\n<B/>", "B", "<A/>\n" )]
    public void RemoveXmlElement( string source, string name, string expected )
    {
        Edit( source, ( editor, code ) => editor.RemoveXmlElement( Single( code, name ) ) ).ShouldBe( expected );
    }

    // Siblings separated by blank lines (above and below the anchor) stay separated by blank lines.
    [TestCase( "<P>\n\n  <A/>\n\n</P>", "A", "<P>\n\n  <A/>\n\n  <N/>\n</P>" )]
    [TestCase( "<P>\n\n  <A/>\n\n  <B/>\n</P>", "A", "<P>\n\n  <A/>\n\n  <N/>\n\n  <B/>\n</P>" )]
    [TestCase( "<P>\n  <A/>\n\n</P>", "A", "<P>\n  <A/>\n  <N/>\n\n</P>" )]
    [TestCase( "<P>\n\n  <A/>\n  <B/>\n</P>", "A", "<P>\n\n  <A/>\n  <N/>\n  <B/>\n</P>" )]
    public void AddXmlElement_between_blank_lines( string source, string after, string expected )
    {
        var result = Edit( source, ( editor, code ) => editor.AddXmlElement( TestHelper.Monitor, Single( code, "P" ), "<N/>", Single( code, after ) ).ShouldNotBeNull() );
        result.ShouldBe( expected );
        // Removing the new element gives back the source when the blank line below the anchor is followed by a sibling.
        if( source.Contains( "<B/>" ) ) Edit( result, ( editor, code ) => editor.RemoveXmlElement( Single( code, "N" ) ) ).ShouldBe( source );
    }

    [Test]
    public void RemoveXmlElements()
    {
        Edit( "<P>\n  <A/>\n  <B>\n    <A/>\n  </B>\n  <A/>\n  <C/>\n</P>", ( editor, code ) =>
        {
            editor.RemoveXmlElements( code.GetAllXmlElements().Where( e => e.Name is "A" or "B" ) ).ShouldBe( 3 );
        } ).ShouldBe( "<P>\n  <C/>\n</P>" );
    }

    [TestCase( "<X a='1'/>", "a", "<2&\"", "<X a='&lt;2&amp;\"'/>" )]
    [TestCase( "<X a=\"1\" />", "a", "2", "<X a=\"2\" />" )]
    [TestCase( "<X/>", "b", "2", "<X b=\"2\"/>" )]
    [TestCase( "<X />", "b", "2", "<X b=\"2\" />" )]
    [TestCase( "<X a=\"1\">t</X>", "b", "2", "<X a=\"1\" b=\"2\">t</X>" )]
    [TestCase( "<X\n  a=\"1\"\n  />", "b", "2", "<X\n  a=\"1\" b=\"2\"\n  />" )]
    public void SetXmlAttribute( string source, string name, string value, string expected )
    {
        Edit( source, ( editor, code ) => editor.SetXmlAttribute( TestHelper.Monitor, Single( code, "X" ), name, value ).ShouldBeTrue() ).ShouldBe( expected );
    }

    [Test]
    public void SetXmlAttribute_case_insensitive_and_invalid_name()
    {
        Edit( "<X Include='a'/>", ( editor, code ) =>
        {
            editor.SetXmlAttribute( TestHelper.Monitor, Single( code, "X" ), "include", "b", StringComparison.OrdinalIgnoreCase ).ShouldBeTrue();
        } ).ShouldBe( "<X Include='b'/>" );
        var code = new XmlAnalyzer().ParseOrThrow( "<X/>" );
        using var editor = new SourceCodeEditor( code );
        using( TestHelper.Monitor.CollectTexts( out var logs ) )
        {
            editor.SetXmlAttribute( TestHelper.Monitor, code.GetXmlRootElement()!, "1a", "v" ).ShouldBeFalse();
            logs.ShouldContain( "Invalid XML attribute name '1a'." );
        }
    }

    [TestCase( "<X a=\"1\" b=\"2\">t</X>", "a", "<X b=\"2\">t</X>" )]
    [TestCase( "<X a=\"1\" b=\"2\">t</X>", "b", "<X a=\"1\">t</X>" )]
    [TestCase( "<X a=\"1\" />", "a", "<X />" )]
    [TestCase( "<X\n  a=\"1\"\n  b=\"2\" />", "a", "<X\n  b=\"2\" />" )]
    public void RemoveXmlAttribute( string source, string name, string expected )
    {
        Edit( source, ( editor, code ) => editor.RemoveXmlAttribute( Single( code, "X" ), name ).ShouldBeTrue() ).ShouldBe( expected );
    }

    [Test]
    public void RemoveXmlAttribute_that_does_not_exist()
    {
        Edit( "<X a='1'/>", ( editor, code ) => editor.RemoveXmlAttribute( Single( code, "X" ), "b" ).ShouldBeFalse() ).ShouldBe( "<X a='1'/>" );
    }

    [TestCase( "<X>a</X>", "b<c", "<X>b&lt;c</X>" )]
    [TestCase( "<X> a <!-- c --> </X>", "b", "<X> b <!-- c --> </X>" )]
    [TestCase( "<X>a<![CDATA[b]]>c</X>", "d", "<X>d</X>" )]
    [TestCase( "<X/>", "b", "<X>b</X>" )]
    [TestCase( "<X a='1' />", "b", "<X a='1'>b</X>" )]
    [TestCase( "<X></X>", "b", "<X>b</X>" )]
    [TestCase( "<X>\n  </X>", "b", "<X>b</X>" )]
    [TestCase( "<X> a </X>", "", "<X></X>" )]
    [TestCase( "<X><!-- c -->a</X>", "", "<X><!-- c --></X>" )]
    [TestCase( "<X/>", "", "<X/>" )]
    public void SetXmlText( string source, string text, string expected )
    {
        Edit( source, ( editor, code ) => editor.SetXmlText( TestHelper.Monitor, Single( code, "X" ), text ).ShouldBeTrue() ).ShouldBe( expected );
    }

    [Test]
    public void SetXmlText_refuses_child_elements()
    {
        var code = new XmlAnalyzer().ParseOrThrow( "<X><Y/></X>" );
        using var editor = new SourceCodeEditor( code );
        using( TestHelper.Monitor.CollectTexts( out var logs ) )
        {
            editor.SetXmlText( TestHelper.Monitor, code.GetXmlRootElement()!, "t" ).ShouldBeFalse();
            logs.ShouldContain( "Element 'X' has child elements: its text cannot be set." );
        }
    }
}
