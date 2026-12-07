using CK.Transform.Core;
using NUnit.Framework;

namespace CK.Xml.Transform.Tests;

[TestFixture]
public class XmlTransformTests
{
    [Test]
    public void inject_into_a_csproj()
    {
        var host = new TransformerHost( new XmlLanguage() );
        host.ApplyAndCheck( """
            <Project>
              <ItemGroup>
                <!--<References/>-->
              </ItemGroup>
            </Project>
            """,
            """"
            create <csproj> transformer
            begin
                inject """

                       <ProjectReference Include="A.csproj" />

                       """ into <References>;
            end
            """",
            """
            <Project>
              <ItemGroup>
                <!--<References>-->
                <ProjectReference Include="A.csproj" />
                <!--</References>-->
              </ItemGroup>
            </Project>
            """ );
    }

    [Test]
    public void replace_in_an_element_span()
    {
        var host = new TransformerHost( new XmlLanguage() );
        host.ApplyAndCheck( """
            <Project>
              <PropertyGroup Condition="A">
                <TargetFramework>net8.0</TargetFramework>
              </PropertyGroup>
              <PropertyGroup>
                <TargetFramework>net8.0</TargetFramework>
              </PropertyGroup>
            </Project>
            """,
            """
            create <xml> transformer
            begin
                in last {element} where "<TargetFramework>"
                    replace "net8.0" with "net10.0";
            end
            """,
            """
            <Project>
              <PropertyGroup Condition="A">
                <TargetFramework>net8.0</TargetFramework>
              </PropertyGroup>
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
              </PropertyGroup>
            </Project>
            """ );
    }

    [Test]
    public void insert_then_reparse()
    {
        var host = new TransformerHost( new XmlLanguage() );
        host.ApplyAndCheck( """
            <A>
              <B />
            </A>
            """,
            """
            create <xml> transformer
            begin
                insert "<C />" after "<B />";
                reparse;
                in first {element} where "<C" replace "<C />" with "<D />";
            end
            """,
            """
            <A>
              <B />
            <D /></A>
            """ );
    }
}
