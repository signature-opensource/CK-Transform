using CK.Core;
using NUnit.Framework;
using Shouldly;
using System.Linq;
using static CK.Testing.MonitorTestHelper;

namespace CK.Transform.Core.Tests;

public class ReparseTests
{
    [Test]
    public void Reparse_with_a_new_language_parses_with_its_analyzer()
    {
        var h = new TransformerHost( new TestLanguage() );
        var test = h.FindFromFileName( "file.test", out _ ).ShouldNotBeNull();
        var transform = h.FindFromFileName( "file.t", out _ ).ShouldNotBeNull();
        test.TargetLanguageAnalyzer.ShouldNotBeSameAs( transform.TargetLanguageAnalyzer );

        const string text = "create <test> transformer begin end";
        var code = test.TargetLanguageAnalyzer.ParseOrThrow( text );
        code.Spans.OfType<TransformerFunction>().ShouldBeEmpty();
        using var editor = new SourceCodeEditor( code, test );

        editor.Reparse( TestHelper.Monitor, transform ).ShouldBeTrue();

        editor.Language.ShouldBeSameAs( transform );
        editor.Analyzer.ShouldBeSameAs( transform.TargetLanguageAnalyzer );
        code.Spans.OfType<TransformerFunction>().ShouldHaveSingleItem();
        code.ToString().ShouldBe( text );
    }
}
