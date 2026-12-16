using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using System.Xml.Linq;

namespace Akbura.Mcp.IntegrationTests;

public sealed partial class StdioProjectTests
{
    [Fact]
    public void PreviewRequiresAnExplicitStartupFlag()
    {
        using var fixture = new ProjectFixture();
        Assert.False(ProjectOptions.Parse(["--project", fixture.ProjectPath]).EnablePreview);
        Assert.True(ProjectOptions.Parse(["--project", fixture.ProjectPath, "--enable-preview"]).EnablePreview);
        Assert.Throws<ArgumentException>(() =>
            ProjectOptions.Parse(["--enable-preview", "--project", fixture.ProjectPath, "--enable-preview"]));
        Assert.Throws<ArgumentException>(() => ProjectOptions.Parse(["--project", "--enable-preview"]));
    }

    [Fact]
    public async Task OptedInPreviewRendersTheSavedRevisionAndRecoversAfterCompilationErrors()
    {
        const string red = "using Avalonia.Controls;\r\n<Border Background=\"#FF0000\" />";
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        var token = timeout.Token;
        using var fixture = new ProjectFixture();
        // Reproduce a real Akbura project where switching diagnostic publishers
        // rewrites the analyzer config monitored by the MCP session.
        var project = XDocument.Load(fixture.ProjectPath);
        project.Root!.Add(new XElement("ItemGroup",
            new XElement("CompilerVisibleProperty",
                new XAttribute("Include", "AkburaWorkspaceDiagnosticsActive;AkburaDiagnosticPublisher"))));
        project.Save(fixture.ProjectPath);
        await fixture.BuildAsync(token);
        await File.WriteAllTextAsync(fixture.ViewPath, red, token);

        var start = CreateProcess(fixture.DirectoryPath);
        start.RedirectStandardInput = true;
        foreach (var argument in new[] { fixture.ServerPath, "--enable-preview", "--project", fixture.ProjectPath, "--target-framework", "net10.0" })
            start.ArgumentList.Add(argument);
        using var server = Process.Start(start)!;
        var stderr = server.StandardError.ReadToEndAsync(token);
        try
        {
            await using var client = await McpClient.CreateAsync(
                new StreamClientTransport(server.StandardInput.BaseStream, server.StandardOutput.BaseStream),
                cancellationToken: token);
            await VerifyPreviewAsync(client, fixture, token);
            server.StandardInput.Close();
            await server.WaitForExitAsync(token);
            Assert.True(server.ExitCode == 0, await stderr);
        }
        finally
        {
            if (!server.HasExited)
            {
                server.Kill(entireProcessTree: true);
                await server.WaitForExitAsync();
            }
        }
    }

    private static async Task VerifyPreviewAsync(McpClient client, ProjectFixture fixture, CancellationToken token)
    {
        const string name = "akbura_preview_component";
        const int width = 137;
        const int height = 83;
        const string blue = "using Avalonia.Controls;\r\n<Border Background=\"#0000FF\" />";
        var tools = await client.ListToolsAsync(cancellationToken: token);
        var preview = Assert.Single(tools, tool => tool.Name == name).ProtocolTool;
        Assert.NotNull(preview.OutputSchema);
        Assert.False(preview.Annotations?.ReadOnlyHint == true);
        var info = Content(await client.CallToolAsync("akbura_project_info", cancellationToken: token), "ready");
        Assert.True(info.GetProperty("previewEnabled").GetBoolean());

        AssertFailure(await RenderAsync("../Outside.akbura"), "unknown_document");
        AssertFailure(await RenderAsync("Helpers.akcss"), "unknown_document");
        AssertFailure(await RenderAsync(w: 63), "invalid_size");
        AssertFailure(await RenderAsync(h: 2049), "invalid_size");
        AssertFailure(await RenderAsync(theme: "invalid"), "invalid_theme");

        var first = AssertPreview(await RenderAsync(), "light", [255, 0, 0]);
        await File.WriteAllTextAsync(fixture.ViewPath, "using Avalonia.Controls;\r\n<Button Content={", token);
        AssertFailure(await RenderAsync(), "compilation_failed");

        await File.WriteAllTextAsync(fixture.ViewPath, blue, token);
        var recovered = AssertPreview(await RenderAsync(fixture.ViewPath, theme: "dark"), "dark", [0, 0, 255]);
        Assert.NotEqual(first, recovered);
        Assert.Equal(blue, await File.ReadAllTextAsync(fixture.ViewPath, token));
        await File.AppendAllTextAsync(fixture.ProjectPath, "\r\n<!-- build inputs changed -->", token);
        AssertFailure(await RenderAsync(), "reload_required");

        ValueTask<CallToolResult> RenderAsync(
            string path = "View.akbura", int w = width, int h = height, string theme = "light") =>
            client.CallToolAsync(name, new Dictionary<string, object?>
            {
                ["documentPath"] = path,
                ["width"] = w,
                ["height"] = h,
                ["theme"] = theme,
            }, cancellationToken: token);

        static void AssertFailure(CallToolResult result, string status)
        {
            Assert.True(result.IsError, result.StructuredContent?.GetRawText());
            Content(result, status, isError: true);
            Assert.DoesNotContain(result.Content, block => block is ImageContentBlock);
        }

        string AssertPreview(CallToolResult result, string theme, ReadOnlySpan<byte> color)
        {
            Assert.False(result.IsError == true, result.StructuredContent?.GetRawText());
            var data = Content(result, "completed");
            Assert.Equal(fixture.ViewPath, data.GetProperty("documentPath").GetString());
            Assert.Equal(width, data.GetProperty("width").GetInt32());
            Assert.Equal(height, data.GetProperty("height").GetInt32());
            Assert.Equal(theme, data.GetProperty("theme").GetString());
            Assert.Contains(result.Content, block => block is TextContentBlock);
            var image = Assert.Single(result.Content.OfType<ImageContentBlock>());
            Assert.Equal("image/png", image.MimeType);
            AssertPng(image.DecodedData.Span, width, height, color);
            var snapshot = data.GetProperty("snapshot");
            Assert.False(string.IsNullOrEmpty(snapshot.GetProperty("solution").GetString()));
            Assert.False(string.IsNullOrEmpty(snapshot.GetProperty("project").GetString()));
            return Assert.IsType<string>(snapshot.GetProperty("document").GetString());
        }
    }

    private static void AssertPng(ReadOnlySpan<byte> png, int width, int height, ReadOnlySpan<byte> expectedRgb)
    {
        ReadOnlySpan<byte> signature = [137, 80, 78, 71, 13, 10, 26, 10];
        Assert.True(png.StartsWith(signature));
        Assert.Equal(width, BinaryPrimitives.ReadInt32BigEndian(png[16..]));
        Assert.Equal(height, BinaryPrimitives.ReadInt32BigEndian(png[20..]));
        Assert.True(png[24] == 8 && png[25] is 2 or 6);

        // For the top-left pixel all PNG filters use a zero predictor.
        using var compressed = new MemoryStream();
        for (var offset = 8; offset < png.Length;)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(png[offset..]);
            if (png.Slice(offset + 4, 4).SequenceEqual("IDAT"u8))
                compressed.Write(png.Slice(offset + 8, length));
            offset += length + 12;
        }
        compressed.Position = 0;
        using var pixels = new ZLibStream(compressed, CompressionMode.Decompress);
        Span<byte> first = stackalloc byte[4];
        pixels.ReadExactly(first);
        Assert.True(first[1..].SequenceEqual(expectedRgb));
    }
}
