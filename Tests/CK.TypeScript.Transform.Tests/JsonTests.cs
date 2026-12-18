using CK.Core;
using CK.Transform.Core;
using NUnit.Framework;
using Shouldly;
using System;
using System.IO;
using System.Linq;
using static CK.Testing.MonitorTestHelper;

namespace CK.TypeScript.Transform.Tests;

[TestFixture]
public class JsonTests
{
    const string AuthCenter = "Builders:Auth3/Auth3.Auth3.Builder:App:Local:AuthCenter";

    // The expected snippets are written with "\r\n": the sample is read with CRLF line endings whatever its checkout (LF on Linux).
    static string ReadSample() => File.ReadAllText( TestHelper.TestProjectFolder.AppendPart( "Samples" ).AppendPart( "ckonf.jsonc" ) ).ReplaceLineEndings( "\r\n" );

    static string Edit( string text, Func<SourceCodeEditor, bool> edit )
    {
        var analyzer = new JsonAnalyzer();
        var code = analyzer.ParseOrThrow( text );
        using var editor = new SourceCodeEditor( code, analyzer );
        edit( editor ).ShouldBeTrue();
        var result = editor.Code.ToString();
        // The result is valid JSON(C).
        new JsonAnalyzer().Parse( result.AsMemory() ).Success.ShouldBeTrue( result );
        return result;
    }

    [Test]
    public void the_sample_round_trip_is_exact()
    {
        var text = ReadSample();
        var code = new JsonAnalyzer().ParseOrThrow( text );
        code.ToString().ShouldBe( text );
        var rpId = code.FindJsonProperty( AuthCenter + ":Passkey:RpId" );
        rpId.ShouldNotBeNull();
        code.GetJsonValueText( rpId ).ShouldBe( "\"localhost\"" );
        code.FindJsonObject( AuthCenter )!.Properties.ShouldContain( p => p.Name == "Oidc" );
        code.FindJsonProperty( "builders:auth3/auth3.auth3.builder", StringComparison.OrdinalIgnoreCase ).ShouldNotBeNull();
        code.FindJsonProperty( "builders:auth3/auth3.auth3.builder" ).ShouldBeNull();
    }

    [Test]
    public void SetJsonValue_on_the_sample()
    {
        var text = ReadSample();
        var result = Edit( text, e => e.SetJsonValue( TestHelper.Monitor, AuthCenter + ":Passkey:RpId", "\"example.com\"" ) );
        result.ShouldBe( text.Replace( "\"RpId\": \"localhost\"", "\"RpId\": \"example.com\"" ) );
    }

    [Test]
    public void AddJsonProperty_after_a_commented_object_on_the_sample()
    {
        var text = ReadSample();
        var result = Edit( text, e => e.AddJsonProperty( TestHelper.Monitor, AuthCenter, "PasswordLost", "true" ) );
        var before = "\r\n            }\r\n            // The approval page";
        var after = "\r\n            },\r\n            \"PasswordLost\": true\r\n            // The approval page";
        text.IndexOf( before ).ShouldBeGreaterThan( 0 );
        result.ShouldBe( text.Replace( before, after ) );
    }

    [Test]
    public void AddJsonProperty_with_a_multi_line_value_on_the_sample()
    {
        var text = ReadSample();
        var result = Edit( text, e => e.AddJsonProperty( TestHelper.Monitor, AuthCenter + ":Oidc", "Google", """
                                                                                {
                                                                                  "Authority": "https://accounts.google.com",
                                                                                  "Scopes": [ "openid" ]
                                                                                }
                                                                                """ ) );
        var before = "              }\r\n              // Another scheme";
        var after = "              },\r\n"
                    + "              \"Google\": {\r\n"
                    + "                \"Authority\": \"https://accounts.google.com\",\r\n"
                    + "                \"Scopes\": [ \"openid\" ]\r\n"
                    + "              }\r\n"
                    + "              // Another scheme";
        text.IndexOf( before ).ShouldBeGreaterThan( 0 );
        result.ShouldBe( text.Replace( before, after ) );
    }

    [Test]
    public void RemoveJsonProperty_last_one_on_the_sample()
    {
        var text = ReadSample();
        var result = Edit( text, e => e.RemoveJsonProperty( TestHelper.Monitor, AuthCenter + ":Passkey" ) );
        int start = text.IndexOf( "},\r\n            \"Passkey\": {" );
        int end = text.IndexOf( "            // The approval page" );
        start.ShouldBeGreaterThan( 0 );
        result.ShouldBe( text.Substring( 0, start ) + "}\r\n" + text.Substring( end ) );
    }

    [Test]
    public void RemoveJsonProperty_then_AddJsonProperty_on_the_sample()
    {
        var text = ReadSample();
        var result = Edit( text, e => e.RemoveJsonProperty( TestHelper.Monitor, AuthCenter + ":SessionLifetime" )
                                      && e.AddJsonProperty( TestHelper.Monitor, AuthCenter + ":Passkey", "Timeout", "\"00:05:00\"" ) );
        var expected = text.Replace( "            \"SessionLifetime\": \"1.00:00:00\",\r\n", "" )
                           .Replace( "\"RpName\": \"CK Sample\"\r\n", "\"RpName\": \"CK Sample\",\r\n              \"Timeout\": \"00:05:00\"\r\n" );
        result.ShouldBe( expected );
    }

    [TestCase( "{\n  \"a\": 1 // c\n}", "{\n  \"a\": 1, // c\n  \"b\": 2\n}" )]
    [TestCase( "{ \"a\": 1 }", "{ \"a\": 1, \"b\": 2 }" )]
    [TestCase( "{\n  \"a\": 1,\n}", "{\n  \"a\": 1,\n  \"b\": 2,\n}" )]
    [TestCase( "{\n\t\"x\": 0,\n\t\"a\": 1\n}", "{\n\t\"x\": 0,\n\t\"a\": 1,\n\t\"b\": 2\n}" )]
    public void AddJsonProperty_layout( string text, string expected )
    {
        Edit( text, e => e.AddJsonProperty( TestHelper.Monitor, "", "b", "2" ) ).ShouldBe( expected );
    }

    [TestCase( "{\n  \"a\": 1,\n  \"c\": 3\n}", "{\n  \"a\": 1,\n  \"b\": 2,\n  \"c\": 3\n}" )]
    [TestCase( "{\n  \"a\": 1, // c\n  \"c\": 3\n}", "{\n  \"a\": 1, // c\n  \"b\": 2,\n  \"c\": 3\n}" )]
    [TestCase( "{\n  \"x\": 0,\n  \"a\": 1\n}", "{\n  \"x\": 0,\n  \"a\": 1,\n  \"b\": 2\n}" )]
    [TestCase( "{ \"a\": 1, \"c\": 3 }", "{ \"a\": 1, \"b\": 2, \"c\": 3 }" )]
    [TestCase( "{\n  \"a\": { \"x\": 0 },\n  \"c\": 3\n}", "{\n  \"a\": { \"x\": 0 },\n  \"b\": 2,\n  \"c\": 3\n}" )]
    public void AddJsonProperty_after_a_property( string text, string expected )
    {
        Edit( text, e => e.AddJsonProperty( TestHelper.Monitor, "", "b", "2", after: "a" ) ).ShouldBe( expected );
    }

    [Test]
    public void AddJsonProperty_after_a_missing_property_is_an_error()
    {
        var analyzer = new JsonAnalyzer();
        var code = analyzer.ParseOrThrow( "{ \"a\": 1 }" );
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        using( var editor = new SourceCodeEditor( code, analyzer ) )
        {
            editor.AddJsonProperty( TestHelper.Monitor, "", "b", "2", after: "z" ).ShouldBeFalse();
            texts.ShouldContain( "The JSON object '' has no property 'z'." );
        }
        code.ToString().ShouldBe( "{ \"a\": 1 }" );
    }

    [Test]
    public void EnsureJsonValue_after_a_property()
    {
        var text = "{\n  \"Domain\": \"A/B\",\n  \"AppContexts\": {}\n}";
        var added = Edit( text, e => e.EnsureJsonValue( TestHelper.Monitor, "GlobalDomainPrefix", "\"A\"", after: "Domain" ) );
        added.ShouldBe( "{\n  \"Domain\": \"A/B\",\n  \"GlobalDomainPrefix\": \"A\",\n  \"AppContexts\": {}\n}" );
        // An existing property keeps its place.
        Edit( added, e => e.EnsureJsonValue( TestHelper.Monitor, "GlobalDomainPrefix", "\"A/B\"", after: "AppContexts" ) )
            .ShouldBe( "{\n  \"Domain\": \"A/B\",\n  \"GlobalDomainPrefix\": \"A/B\",\n  \"AppContexts\": {}\n}" );
    }

    [Test]
    public void AddJsonProperty_in_an_empty_object_without_new_line_uses_the_environment_one()
    {
        Edit( "{}", e => e.AddJsonProperty( TestHelper.Monitor, "", "b", "2" ) ).ShouldBe( $"{{{Environment.NewLine}  \"b\": 2{Environment.NewLine}}}" );
    }

    [Test]
    public void AddJsonProperty_in_an_empty_nested_object()
    {
        Edit( "{\n    \"x\": {}\n}", e => e.AddJsonProperty( TestHelper.Monitor, "x", "a", "{\n    \"b\": true\n}" ) )
            .ShouldBe( "{\n    \"x\": {\n        \"a\": {\n            \"b\": true\n        }\n    }\n}" );
    }

    [TestCase( "{\n  // about a\n  \"a\": 1,\n  \"b\": 2\n}", "a", "{\n  \"b\": 2\n}" )]
    [TestCase( "{\n  \"a\": 1, // about a\n  \"b\": 2 // about b\n}", "b", "{\n  \"a\": 1 // about a\n}" )]
    [TestCase( "{\n  \"x\": {\n    \"a\": 1\n  }\n}", "x:a", "{\n  \"x\": {}\n}" )]
    [TestCase( "{ \"a\": 1, \"b\": 2 }", "b", "{ \"a\": 1 }" )]
    [TestCase( "{ \"a\": 1, \"b\": 2 }", "a", "{ \"b\": 2 }" )]
    [TestCase( "{\n  \"a\": 1,\n  \"b\": 2,\n}", "b", "{\n  \"a\": 1,\n}" )]
    public void RemoveJsonProperty_layout( string text, string path, string expected )
    {
        Edit( text, e => e.RemoveJsonProperty( TestHelper.Monitor, path ) ).ShouldBe( expected );
    }

    [TestCase( "{\n  \"x\": {\n    // about a\n    //  more\n    \"a\": {\n      \"b\": 1 // b\n    }\n  }\n}", "// about a\n//  more\n{\n  \"b\": 1 // b\n}" )]
    [TestCase( "{\n  \"x\": {\n    \"a\": {\n      \"b\": 1\n    }\n  }\n}", "{\n  \"b\": 1\n}" )]
    [TestCase( "{\n  \"x\": {\n\n    /* about a\n       more */\n    \"a\": true\n  }\n}", "/* about a\n   more */\ntrue" )]
    [TestCase( "{\n  \"x\": {\n    /* a */ \"a\": true\n  }\n}", "/* a */ true" )]
    [TestCase( "{\r\n  \"x\": {\r\n    // about a\r\n    \"a\": {\r\n      \"b\": 1\r\n    }\r\n  }\r\n}", "// about a\r\n{\r\n  \"b\": 1\r\n}" )]
    public void GetJsonValueText_with_the_leading_comments( string text, string expected )
    {
        var code = new JsonAnalyzer().ParseOrThrow( text );
        code.GetJsonValueText( code.FindJsonProperty( "x:a" )!, withLeadingComments: true ).ShouldBe( expected );
    }

    // The comments before the value replace the comments above the property; the blank lines before it are kept.
    [TestCase( "{\n  // old\n  \"a\": 1\n}", "// new\n// more\n2", "{\n  // new\n  // more\n  \"a\": 2\n}" )]
    [TestCase( "{\n  // old\n  \"a\": 1\n}", "2", "{\n  \"a\": 2\n}" )]
    [TestCase( "{\n  \"x\": 0,\n\n  // old\n  \"a\": 1\n}", "2", "{\n  \"x\": 0,\n\n  \"a\": 2\n}" )]
    [TestCase( "{\n  \"x\": 0,\n\n  // old\n  \"a\": 1\n}", "// new\n2", "{\n  \"x\": 0,\n\n  // new\n  \"a\": 2\n}" )]
    [TestCase( "{\n  \"a\": 1\n}", "/* new\n   more */\n{\n  \"b\": 2 // b\n}", "{\n  /* new\n     more */\n  \"a\": {\n    \"b\": 2 // b\n  }\n}" )]
    [TestCase( "{\n  \"a\": /* c */ 1 // d\n}", "/* n */ 2", "{\n  /* n */ \"a\": /* c */ 2 // d\n}" )]
    [TestCase( "{\r\n  // old\r\n  \"a\": 1\r\n}", "// new\n2", "{\r\n  // new\r\n  \"a\": 2\r\n}" )]
    public void SetJsonValue_with_the_leading_comments( string text, string value, string expected )
    {
        Edit( text, e => e.SetJsonValue( TestHelper.Monitor, "a", value, withLeadingComments: true ) ).ShouldBe( expected );
    }

    // The comment replaces the comments above the property (any value, an object included); null removes them; the blank
    // lines before the property and the value are kept; an empty line is "//"; the newline of the code is used.
    [TestCase( "{\n  \"a\": 1\n}", "new", "{\n  // new\n  \"a\": 1\n}" )]
    [TestCase( "{\n  // old\n  /* older */\n  \"a\": 1\n}", "new\n\nmore", "{\n  // new\n  //\n  // more\n  \"a\": 1\n}" )]
    [TestCase( "{\n  // old\n  \"a\": 1\n}", null, "{\n  \"a\": 1\n}" )]
    [TestCase( "{\n  // old\n  \"a\": 1\n}", "  \n ", "{\n  \"a\": 1\n}" )]
    [TestCase( "{\n  \"x\": 0,\n\n  // old\n  \"a\": { \"b\": 2 } // t\n}", "new  ", "{\n  \"x\": 0,\n\n  // new\n  \"a\": { \"b\": 2 } // t\n}" )]
    [TestCase( "{\r\n  \"x\": {\r\n    \"a\": 1\r\n  }\r\n}", "one\r\ntwo", "{\r\n  \"x\": {\r\n    // one\r\n    // two\r\n    \"a\": 1\r\n  }\r\n}" )]
    // A property that follows a token on its line (an inline object): the comment and the property start a new line, one
    // indentation unit deeper than the line.
    [TestCase( "{\n  \"x\": { \"a\": 1 }\n}", "new", "{\n  \"x\": {\n    // new\n    \"a\": 1 }\n}" )]
    [TestCase( "{\n  \"x\": { \"a\": 1 }\n}", null, "{\n  \"x\": { \"a\": 1 }\n}" )]
    public void SetJsonComment_replaces_the_comments_above_a_property( string text, string? comment, string expected )
    {
        var path = text.Contains( "\"x\": {" ) ? "x:a" : "a";
        Edit( text, e => e.SetJsonComment( TestHelper.Monitor, path, comment ) ).ShouldBe( expected );
    }

    // The width includes the indentation and "// ": "  // " is 5 characters, the lines have at most 15 characters.
    [TestCase( "aaa bbb ccc ddd eee", "{\n  // aaa bbb\n  // ccc ddd\n  // eee\n  \"a\": 1\n}" )]
    [TestCase( "aaa bbb\n\nccc", "{\n  // aaa bbb\n  //\n  // ccc\n  \"a\": 1\n}" )]
    [TestCase( "aaaaaaaaaaaaaaa bbb", "{\n  // aaaaaaaaaaaaaaa\n  // bbb\n  \"a\": 1\n}" )]
    [TestCase( "aaaaaaaaaa", "{\n  // aaaaaaaaaa\n  \"a\": 1\n}" )]
    public void SetJsonComment_wraps_the_lines_at_a_width( string comment, string expected )
    {
        Edit( "{\n  \"a\": 1\n}", e => e.SetJsonComment( TestHelper.Monitor, "a", comment, maxWidth: 15 ) ).ShouldBe( expected );
    }

    [Test]
    public void SetJsonComment_on_a_missing_property_fails()
    {
        var analyzer = new JsonAnalyzer();
        using var editor = new SourceCodeEditor( analyzer.ParseOrThrow( "{ \"a\": 1 }" ), analyzer );
        editor.SetJsonComment( TestHelper.Monitor, "b", "c" ).ShouldBeFalse();
    }

    [Test]
    public void GetJsonValueText_then_SetJsonValue_with_the_leading_comments_is_a_round_trip()
    {
        var text = ReadSample();
        var code = new JsonAnalyzer().ParseOrThrow( text );
        int count = 0;
        foreach( var p in code.Spans.AllSpans.OfType<JsonPropertySpan>() )
        {
            var path = new System.Collections.Generic.List<string>();
            for( var s = p; s != null; s = s.Owner?.Parent as JsonPropertySpan ) path.Insert( 0, s.Name );
            // The properties of the objects in arrays have no path.
            if( code.FindJsonProperty( path )?.NameIndex != p.NameIndex ) continue;
            var valueText = code.GetJsonValueText( p, withLeadingComments: true );
            Edit( text, e => e.SetJsonValue( TestHelper.Monitor, path, valueText, withLeadingComments: true ) ).ShouldBe( text, string.Join( ':', path ) );
            ++count;
        }
        count.ShouldBeGreaterThan( 10 );
    }

    [TestCase( "{\n  \"a\": /* c */ 1 // d\n}", "a", "2", "{\n  \"a\": /* c */ 2 // d\n}" )]
    [TestCase( "{\n  \"a\": 1\n}", "a", "{\n  \"b\": [ 1, 2 ]\n}", "{\n  \"a\": {\n    \"b\": [ 1, 2 ]\n  }\n}" )]
    [TestCase( "{\n  \"a\": { \"x\": 1 }\n}", "a", "null", "{\n  \"a\": null\n}" )]
    [TestCase( "{\n  \"a\": 1\n}", "b", "-3.5", "{\n  \"a\": 1,\n  \"b\": -3.5\n}" )]
    public void EnsureJsonValue( string text, string path, string value, string expected )
    {
        Edit( text, e => e.EnsureJsonValue( TestHelper.Monitor, path, value ) ).ShouldBe( expected );
    }

    [TestCase( "{ \"a\": [] }", "{ \"a\": [ \"x\" ] }" )]
    [TestCase( "{ \"a\": [ ] }", "{ \"a\": [ \"x\" ] }" )]
    [TestCase( "{ \"a\": [ 1, 2 ] }", "{ \"a\": [ 1, 2, \"x\" ] }" )]
    [TestCase( "{\n  \"a\": [\n  ]\n}", "{\n  \"a\": [\n    \"x\"\n  ]\n}" )]
    [TestCase( "{\n  \"a\": [\n    1, // one\n    { \"b\": 2 } // two\n  ]\n}", "{\n  \"a\": [\n    1, // one\n    { \"b\": 2 }, // two\n    \"x\"\n  ]\n}" )]
    [TestCase( "{\n  \"a\": [\n    -1,\n  ]\n}", "{\n  \"a\": [\n    -1,\n    \"x\",\n  ]\n}" )]
    public void AddJsonArrayItem_layout( string text, string expected )
    {
        Edit( text, e => e.AddJsonArrayItem( TestHelper.Monitor, "a", "\"x\"" ) ).ShouldBe( expected );
    }

    [TestCase( "{ \"a\": [ 1 ] }", 0, "{ \"a\": [] }" )]
    [TestCase( "{ \"a\": [ 1, [ 2, 3 ], -4 ] }", 1, "{ \"a\": [ 1, -4 ] }" )]
    [TestCase( "{ \"a\": [ 1, [ 2, 3 ], -4 ] }", 2, "{ \"a\": [ 1, [ 2, 3 ] ] }" )]
    [TestCase( "{\n  \"a\": [\n    // about 1\n    1,\n    { \"b\": 2 } // two\n  ]\n}", 0, "{\n  \"a\": [\n    { \"b\": 2 } // two\n  ]\n}" )]
    [TestCase( "{\n  \"a\": [\n    1, // one\n    2 // two\n  ]\n}", 1, "{\n  \"a\": [\n    1 // one\n  ]\n}" )]
    public void RemoveJsonArrayItem_layout( string text, int index, string expected )
    {
        Edit( text, e => e.RemoveJsonArrayItem( TestHelper.Monitor, "a", index ) ).ShouldBe( expected );
    }

    [TestCase( "{\n  // about a\n  \"a\": /* c */ 1, // d\n  \"b\": 2\n}", "a", "x", "{\n  // about a\n  \"x\": /* c */ 1, // d\n  \"b\": 2\n}" )]
    [TestCase( "{ \"o\": { \"$Old\": { \"v\": 1 } } }", "o:$Old", "$New", "{ \"o\": { \"$New\": { \"v\": 1 } } }" )]
    [TestCase( "{ \"a\": 1 }", "a", "A", "{ \"A\": 1 }" )]
    [TestCase( "{ \"a\": 1 }", "a", "q\"uote", "{ \"q\\\"uote\": 1 }" )]
    public void RenameJsonProperty_keeps_the_value_and_the_comments( string text, string path, string newName, string expected )
    {
        Edit( text, e => e.RenameJsonProperty( TestHelper.Monitor, path, newName ) ).ShouldBe( expected );
    }

    [Test]
    public void RenameJsonProperty_refuses_an_existing_name()
    {
        var analyzer = new JsonAnalyzer();
        using var editor = new SourceCodeEditor( analyzer.ParseOrThrow( "{ \"a\": 1, \"b\": 2 }" ), analyzer );
        using( TestHelper.Monitor.CollectEntries( out var entries ) )
        {
            editor.RenameJsonProperty( TestHelper.Monitor, "a", "B", StringComparison.OrdinalIgnoreCase ).ShouldBeFalse();
            entries.Count.ShouldBe( 1 );
        }
        editor.Code.ToString().ShouldBe( "{ \"a\": 1, \"b\": 2 }" );
    }

    [TestCase( "", "{ \"$Old\": \"$Old\", \"l\": [ { \"From\": \"$Old\" /* c */, \"To\": \"$X\" } ] }", 2,
               "{ \"$Old\": \"$New\", \"l\": [ { \"From\": \"$New\" /* c */, \"To\": \"$X\" } ] }" )]
    [TestCase( "d:a", "{ \"a\": [ \"$Old\" ], \"d\": { \"a\": [ \"x\", \"$Old\" ] } }", 1,
               "{ \"a\": [ \"$Old\" ], \"d\": { \"a\": [ \"x\", \"$New\" ] } }" )]
    [TestCase( "", "{ \"a\": 1 }", 0, "{ \"a\": 1 }" )]
    public void ReplaceJsonStrings_replaces_the_values_not_the_names( string path, string text, int expectedCount, string expected )
    {
        int count = -1;
        Edit( text, e => e.ReplaceJsonStrings( TestHelper.Monitor, path, s => s == "$Old" ? "$New" : null, out count ) ).ShouldBe( expected );
        count.ShouldBe( expectedCount );
    }

    [Test]
    public void GetJsonArrayItems_gives_the_text_of_each_item()
    {
        var code = new JsonAnalyzer().ParseOrThrow( "{ \"a\": [ \"*, X\", { \"Name\": \"T, Y\" }, -2, [] ], \"b\": 1 }" );
        var a = (JsonArraySpan)code.FindJsonProperty( "a" )!.Value!;
        code.GetJsonArrayItems( a ).Select( i => code.GetJsonText( i ) ).ShouldBe( ["\"*, X\"", "{ \"Name\": \"T, Y\" }", "-2", "[]"] );
        // The value of "b" is not an array.
        using var editor = new SourceCodeEditor( code, new JsonAnalyzer() );
        editor.AddJsonArrayItem( TestHelper.Monitor, "b", "1" ).ShouldBeFalse();
    }

    [TestCase( "1 // last line" )]
    [TestCase( "{ \"a\": 1 } // last line" )]
    [TestCase( "// first line\n{ \"a\": 1 } /* last */" )]
    public void a_comment_can_end_the_text( string text )
    {
        var r = new JsonAnalyzer().Parse( text.AsMemory() );
        r.Success.ShouldBeTrue();
        r.SourceCode.ToString().ShouldBe( text );
    }

    [TestCase( "{ \"a\" 1 }" )]
    [TestCase( "{ 'a': 1 }" )]
    [TestCase( "{ \"a\": undefined }" )]
    [TestCase( "[ 1, 2 " )]
    [TestCase( "{ \"a\": 1 } 2" )]
    [TestCase( "{ \"a\": 1, " )]
    [TestCase( "{ \"a\": 1" )]
    [TestCase( "{" )]
    [TestCase( "{ \"a\": " )]
    public void parse_errors( string text )
    {
        new JsonAnalyzer().Parse( text.AsMemory() ).Success.ShouldBeFalse();
    }

    [Test]
    public void edit_errors_are_logged_and_return_false()
    {
        var analyzer = new JsonAnalyzer();
        var code = analyzer.ParseOrThrow( "{ \"a\": 1 }" );
        using var editor = new SourceCodeEditor( code, analyzer );
        using( TestHelper.Monitor.CollectEntries( out var entries ) )
        {
            editor.SetJsonValue( TestHelper.Monitor, "missing", "1" ).ShouldBeFalse();
            editor.AddJsonProperty( TestHelper.Monitor, "", "a", "2" ).ShouldBeFalse();
            editor.AddJsonProperty( TestHelper.Monitor, "", "b", "{ oops" ).ShouldBeFalse();
            editor.RemoveJsonProperty( TestHelper.Monitor, "a:b" ).ShouldBeFalse();
            entries.Count.ShouldBe( 4 );
        }
        editor.Code.ToString().ShouldBe( "{ \"a\": 1 }" );
    }

    [Test]
    public void JsonLanguage_handles_json_and_jsonc()
    {
        var host = new TransformerHost( new JsonLanguage() );
        host.FindLanguage( ".json", withFileExtensions: true ).ShouldNotBeNull();
        host.FindLanguage( ".jsonc", withFileExtensions: true ).ShouldNotBeNull();
    }
}
