using Akbura.Preview.Compiler;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security;

namespace Akbura.Preview.Tests;

/// <summary>
/// Exercises disk-backed MSBuild inputs and unsaved edits without a window or package restore.
/// </summary>
public sealed class PreviewCompilerTests
{
    [Fact]
    public async Task OnlyTheSelectedBufferChangesAndSyntaxErrorsCanBeRepaired()
    {
        var root = Directory.CreateTempSubdirectory("akbura-preview-");
        try
        {
            var project = Path.Combine(root.FullName, "Sample.csproj");
            var views = root.CreateSubdirectory("Views").FullName;
            var component = Path.Combine(views, "Panel.akbura");
            var child = Path.Combine(views, "Child.akbura");
            var references = SecurityElement.Escape(AppContext.BaseDirectory);
            File.WriteAllText(project, $$"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net10.0</TargetFramework>
                    <RootNamespace>Sample.Custom</RootNamespace>
                  </PropertyGroup>
                  <ItemGroup>
                    <Reference Include="{{references}}Akbura.dll" />
                    <Reference Include="{{references}}Avalonia*.dll" />
                    <AdditionalFiles Include="**/*.akbura;**/*.akcss" />
                    <CompilerVisibleProperty Include="AkburaBlackSilenceDiagnostics" />
                    <CompilerVisibleProperty Include="AkburaDiagnosticPublisher" />
                  </ItemGroup>
                </Project>
                """);
            File.WriteAllText(Path.Combine(root.FullName, "GlobalUsings.akbura"), """
                using Avalonia.Controls;
                using Sample.Custom.Styles.akcss;
                """);
            File.WriteAllText(Path.Combine(root.FullName, "Styles.akcss"), ".card { Padding: 3; }");
            File.WriteAllText(Path.Combine(root.FullName, "PreviewLabel.cs"), """
                namespace Sample.Custom;
                internal static class PreviewLabel { public const string Text = "Hello"; }
                """);
            File.WriteAllText(child, "<TextBlock Text={PreviewLabel.Text}/>");
            File.WriteAllText(component, "<Border/>");

            // Prepare the assembly normally supplied by the host's initial build.
            using (var bootstrap = await PreviewCompiler.OpenAsync(project, component, "Debug", "net10.0", default))
            {
                var baseline = bootstrap.Compile(File.ReadAllText(component), default);
                Assert.True(baseline.Success, string.Join(Environment.NewLine, baseline.Diagnostics));
                Directory.CreateDirectory(Path.GetDirectoryName(bootstrap.OutputPath)!);
                File.WriteAllBytes(bootstrap.OutputPath, baseline.AssemblyImage!);
            }

            using var compiler = await PreviewCompiler.OpenAsync(project, component, "Debug", "net10.0", default);
            var simple = compiler.Compile("""<Border Width="80"/>""", default);
            Assert.True(simple.Success, string.Join(Environment.NewLine, simple.Diagnostics));
            Assert.False(ContainsChild(simple));

            // The nested view requires an internal sibling from the original snapshot.
            File.WriteAllText(child, "<Invalid");
            const string source = """<Border class="card"><Child/></Border>""";
            var first = compiler.Compile(source, default);
            Assert.True(first.Success, string.Join(Environment.NewLine, first.Diagnostics));
            Assert.Equal("Sample.Custom.Views.Panel", first.ComponentTypeName);
            Assert.True(ContainsChild(first));
            Assert.Same(first, compiler.Compile(source, default));

            var broken = compiler.Compile(source + "<Button ", default);
            Assert.False(broken.Success);
            Assert.Null(broken.AssemblyImage);
            Assert.Contains(broken.Diagnostics, message => message.Contains("Panel.akbura") && message.Contains("ERR_SyntaxError"));
            Assert.DoesNotContain(broken.Diagnostics, message => message.Contains("MarkupComponentNotFound"));

            var repaired = compiler.Compile("""<Border class="card" Width="120"><Child/></Border>""", default);
            Assert.True(repaired.Success, string.Join(Environment.NewLine, repaired.Diagnostics));
            Assert.Equal(first.ComponentTypeName, repaired.ComponentTypeName);
            Assert.False(first.AssemblyImage.AsSpan().SequenceEqual(repaired.AssemblyImage));
            Assert.Equal("<Border/>", File.ReadAllText(component));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private static bool ContainsChild(PreviewCompilation result)
    {
        using var stream = new MemoryStream(result.AssemblyImage!, writable: false);
        using var image = new PEReader(stream);
        var metadata = image.GetMetadataReader();
        foreach (var handle in metadata.TypeDefinitions)
        {
            if (metadata.StringComparer.Equals(metadata.GetTypeDefinition(handle).Name, "Child"))
            {
                return true;
            }
        }
        return false;
    }
}
