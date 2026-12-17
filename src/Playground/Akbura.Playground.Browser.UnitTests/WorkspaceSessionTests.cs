using Akbura.Playground.Browser.Workspace;
using Akbura.Workspaces.Completion;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using System.Collections.Immutable;
using System.Text.Json;

namespace Akbura.Playground.Browser.UnitTests;

public sealed class WorkspaceSessionTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public void ChangeBatchPreservesUtf16OffsetsAndCrLfAcrossUndoRedo()
    {
        var original = SourceText.From("a😀b\r\n0123");
        var edits = new[] { new DocumentTextChange(8, 2, "XY"), new DocumentTextChange(1, 2, "🙂") };
        var changed = DocumentTextChanges.Apply(original, edits);
        Assert.Equal("a🙂b\r\n01XY", changed.ToString());
        var undone = DocumentTextChanges.Apply(changed,
            [new DocumentTextChange(8, 2, "23"), new DocumentTextChange(1, 2, "😀")]);
        Assert.True(original.ContentEquals(undone));
        Assert.True(changed.ContentEquals(DocumentTextChanges.Apply(undone, edits)));
    }

    [Fact]
    public async Task InvalidBatchLeavesTextAndVersionsUnchanged()
    {
        using var session = CreateSession();
        var initial = await Catalog(session);
        var document = initial[0].GetProperty("files")[0];
        var uri = document.GetProperty("uri").GetString()!;
        await Assert.ThrowsAsync<ArgumentException>(() => session.DispatchAsync(new WorkspaceRequest
        {
            Method = "change", Uri = uri, BaseVersion = 1, Version = 2,
            Changes = [new DocumentTextChange(2, 1, "x"), new DocumentTextChange(1, 2, "overlap")],
        }));
        var unchanged = (await Catalog(session))[0];
        Assert.Equal(1, unchanged.GetProperty("projectVersion").GetInt32());
        Assert.Equal("sta", unchanged.GetProperty("files")[0].GetProperty("text").GetString());
        Assert.Equal(1, unchanged.GetProperty("files")[0].GetProperty("version").GetInt32());
    }

    [Fact]
    public async Task MismatchedBaseRequiresResyncAndDuplicateResyncIsIdempotent()
    {
        using var session = CreateSession();
        var uri = (await Catalog(session))[0].GetProperty("entryUri").GetString()!;
        var stale = await Send(session, new WorkspaceRequest
        {
            Method = "change", Uri = uri, BaseVersion = 0, Version = 2,
            Changes = [new DocumentTextChange(3, 0, "te")],
        });
        Assert.True(stale.GetProperty("stale").GetBoolean());
        Assert.True(stale.GetProperty("resync").GetBoolean());
        Assert.Equal(1, stale.GetProperty("version").GetInt32());

        var request = new WorkspaceRequest { Method = "change", Uri = uri, Version = 3, Text = "state " };
        var synchronized = await Send(session, request);
        Assert.Equal(3, synchronized.GetProperty("version").GetInt32());
        Assert.Equal(2, synchronized.GetProperty("projectVersion").GetInt32());
        Assert.Equal(synchronized.GetRawText(), (await Send(session, request)).GetRawText());
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.DispatchAsync(new WorkspaceRequest
        {
            Method = "change", Uri = uri, Version = 3, Text = "contradictory text",
        }));
        var older = await Send(session, new WorkspaceRequest { Method = "change", Uri = uri, Version = 2, Text = "old" });
        Assert.True(older.GetProperty("stale").GetBoolean());
        Assert.Equal("state ", (await Catalog(session))[0].GetProperty("files")[0].GetProperty("text").GetString());
    }

    [Fact]
    public async Task AkcssEditInvalidatesSiblingSemanticRequestsWithoutChangingSiblingModelVersion()
    {
        using var session = CreateSession();
        var themes = (await Catalog(session))[2];
        var componentUri = themes.GetProperty("entryUri").GetString()!;
        var stylesUri = themes.GetProperty("files")[1].GetProperty("uri").GetString()!;
        await Send(session, new WorkspaceRequest { Method = "change", Uri = stylesUri, Version = 2, Text = "// changed styles" });
        var stale = await Send(session, new WorkspaceRequest
        {
            Method = "analyze", Uri = componentUri, Version = 1, ProjectVersion = 1,
        });
        Assert.True(stale.GetProperty("stale").GetBoolean());
        Assert.Equal(1, stale.GetProperty("version").GetInt32());
        Assert.Equal(2, stale.GetProperty("projectVersion").GetInt32());
        var catalog = await Catalog(session);
        Assert.Equal(1, catalog[0].GetProperty("projectVersion").GetInt32());
        Assert.Equal(2, catalog[2].GetProperty("projectVersion").GetInt32());
    }

    [Fact]
    public async Task RepeatedCompileReusesOnlyTheCurrentSuccessfulPreviewOfEachExample()
    {
        const string source = "using Avalonia.Controls;\n\n<TextBlock Text=\"First\" />";
        var paths = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))!.Split(Path.PathSeparator);
        var references = paths.Select(path => (MetadataReference)MetadataReference.CreateFromFile(path)).ToImmutableArray();
        using var session = new PlaygroundWorkspaceSession(references,
            path => path.EndsWith(".akcss", StringComparison.Ordinal) ? string.Empty : source);
        var uri = (await Catalog(session))[0].GetProperty("entryUri").GetString()!;
        var original = new WorkspaceRequest { Method = "compile", ExampleId = "counter", ProjectVersion = 1 };
        var other = new WorkspaceRequest { Method = "compile", ExampleId = "purity-ui", ProjectVersion = 1 };

        var first = await session.DispatchAsync(original);
        var firstImage = GetImage(first);
        Assert.Same(first, await session.DispatchAsync(original));
        var otherPreview = await session.DispatchAsync(other);
        Assert.NotSame(first, otherPreview);
        Assert.Same(first, await session.DispatchAsync(original));

        await Send(session, new WorkspaceRequest
        {
            Method = "change", Uri = uri, Version = 2, Text = source.Replace("First", "Second", StringComparison.Ordinal),
        });
        var updated = new WorkspaceRequest { Method = "compile", ExampleId = "counter", ProjectVersion = 2 };
        var second = await session.DispatchAsync(updated);
        Assert.NotEqual(firstImage, GetImage(second));
        var stale = await Send(session, original);
        Assert.True(stale.GetProperty("stale").GetBoolean());
        Assert.False(stale.TryGetProperty("imageBase64", out _));
        Assert.Same(second, await session.DispatchAsync(updated));
        Assert.Same(otherPreview, await session.DispatchAsync(other));

        static string GetImage(object response)
        {
            var result = JsonSerializer.SerializeToElement(response, JsonOptions);
            Assert.True(result.GetProperty("success").GetBoolean(), result.GetProperty("diagnostics").GetRawText());
            return result.GetProperty("imageBase64").GetString()!;
        }
    }

    [Fact]
    public async Task CompletionReturnsNativeCanonicalInsertionWithoutMutatingVersions()
    {
        using var session = CreateSession();
        var uri = (await Catalog(session))[0].GetProperty("entryUri").GetString()!;
        var response = await Send(session, new WorkspaceRequest
        {
            Method = "complete", Uri = uri, Version = 1, ProjectVersion = 1, Position = 3, IsExplicit = true,
        });
        var state = Assert.Single(response.GetProperty("items").EnumerateArray(),
            item => item.GetProperty("label").GetString() == "state");
        Assert.Equal("state ", state.GetProperty("insertText").GetString());
        Assert.Equal(0, state.GetProperty("range").GetProperty("start").GetInt32());
        Assert.Equal(3, state.GetProperty("range").GetProperty("length").GetInt32());
        var resolved = await Send(session, new WorkspaceRequest
        {
            Method = "resolveCompletion", Uri = uri, Version = 1, ProjectVersion = 1,
            CompletionId = response.GetProperty("completionId").GetString(), ItemId = state.GetProperty("id").GetInt32(),
        });
        Assert.NotEmpty(resolved.GetProperty("item").GetProperty("documentation").GetString()!);
        Assert.Equal(1, resolved.GetProperty("projectVersion").GetInt32());
        Assert.Equal(1, resolved.GetProperty("version").GetInt32());
    }

    [Fact]
    public async Task RepeatedCompletionOnUnchangedTextRetainsTheEightNewestSnapshots()
    {
        using var session = CreateSession();
        var uri = (await Catalog(session))[0].GetProperty("entryUri").GetString()!;
        var complete = new WorkspaceRequest
        {
            Method = "complete", Uri = uri, Version = 1, ProjectVersion = 1, Position = 3, IsExplicit = true,
        };
        var resolutions = new WorkspaceRequest[12];
        for (var index = 0; index < resolutions.Length; index++)
        {
            var response = await Send(session, complete);
            var state = Assert.Single(response.GetProperty("items").EnumerateArray(),
                item => item.GetProperty("label").GetString() == "state");
            resolutions[index] = new WorkspaceRequest
            {
                Method = "resolveCompletion", Uri = uri, Version = 1, ProjectVersion = 1,
                CompletionId = response.GetProperty("completionId").GetString(), ItemId = state.GetProperty("id").GetInt32(),
            };
        }

        for (var index = resolutions.Length - 1; index >= 0; index--)
        {
            var resolved = await Send(session, resolutions[index]);
            if (index < 4)
            {
                Assert.True(resolved.GetProperty("stale").GetBoolean());
            }
            else
            {
                Assert.NotEmpty(resolved.GetProperty("item").GetProperty("documentation").GetString()!);
            }
        }
    }

    [Fact]
    public async Task ProjectedAutoImportPreservesNamespaceEditAndCaretThroughBrowserAdapter()
    {
        const string source = "using Avalonia.Controls;\n\nstate ObservableCollec items = default;\n\n<StackPanel/>";
        var paths = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))!.Split(Path.PathSeparator);
        var references = paths.Select(path => (MetadataReference)MetadataReference.CreateFromImage(
            File.ReadAllBytes(path), filePath: Path.GetFileName(path))).ToImmutableArray();
        using var session = new PlaygroundWorkspaceSession(references,
            path => path.EndsWith(".akcss", StringComparison.Ordinal) ? string.Empty : source);
        var uri = (await Catalog(session))[0].GetProperty("entryUri").GetString()!;
        var response = await Send(session, new WorkspaceRequest
        {
            Method = "complete", Uri = uri, Version = 1, ProjectVersion = 1,
            Position = source.IndexOf("ObservableCollec", StringComparison.Ordinal) + "ObservableCollec".Length,
            IsExplicit = true,
        });
        var item = Assert.Single(response.GetProperty("items").EnumerateArray(),
            candidate => candidate.GetProperty("label").GetString() == "ObservableCollection");
        var range = item.GetProperty("range");
        var edits = item.GetProperty("additionalTextEdits").EnumerateArray()
            .Select(edit => new TextChange(new TextSpan(edit.GetProperty("start").GetInt32(),
                edit.GetProperty("length").GetInt32()), edit.GetProperty("text").GetString()!))
            .Append(new TextChange(new TextSpan(range.GetProperty("start").GetInt32(),
                range.GetProperty("length").GetInt32()), item.GetProperty("insertText").GetString()!));
        var changed = SourceText.From(source).WithChanges(edits).ToString();
        Assert.Contains("using System.Collections.ObjectModel;", changed, StringComparison.Ordinal);
        Assert.Contains("state ObservableCollection items = default;", changed, StringComparison.Ordinal);
        Assert.Equal(0, item.GetProperty("caretOffsetFromEnd").GetInt32());
    }

    [Fact]
    public void CompletionCombinesLeadingImportWithPrimaryEditAtSameOffset()
    {
        const string import = "using Avalonia.Controls;\n";
        var change = new AkburaCompletionChange(
            [new TextChange(new TextSpan(0, 0), import), new TextChange(new TextSpan(0, 3), "Button")],
            import.Length + 6, false);
        var suggestion = CompletionChanges.Adapt(Suggestion(), change, 3, 3);
        Assert.Equal(import + "Button", suggestion.InsertText);
        Assert.Empty(suggestion.AdditionalTextEdits);
        Assert.Equal(0, suggestion.CaretOffsetFromEnd);
        Assert.Equal(new SourceRange(0, 3), suggestion.Range);
    }

    [Fact]
    public void CompletionPreservesSeparateImportAndCaretInsideQuotes()
    {
        const string import = "using Avalonia.Controls;\n";
        var change = new AkburaCompletionChange(
            [new TextChange(new TextSpan(0, 0), import), new TextChange(new TextSpan(2, 3), "Text=\"\"")],
            import.Length + 2 + "Text=\"".Length, true);
        var suggestion = CompletionChanges.Adapt(Suggestion(), change, 5, 5);
        Assert.Equal("Text=\"\"", suggestion.InsertText);
        Assert.Equal(1, suggestion.CaretOffsetFromEnd);
        Assert.True(suggestion.TriggerCompletionAfterInsert);
        Assert.Equal(new SourceEdit(0, 0, import), Assert.Single(suggestion.AdditionalTextEdits));
    }

    private static CompletionSuggestion Suggestion() => new(0, "item", "Text", null, "item", "item",
        new SourceRange(0, 3), "item", [], 0, false);

    private static PlaygroundWorkspaceSession CreateSession() => new(
        ImmutableArray.Create<MetadataReference>(MetadataReference.CreateFromFile(typeof(object).Assembly.Location)),
        path => path.EndsWith(".akcss", StringComparison.Ordinal) ? string.Empty : "sta");

    private static async Task<JsonElement> Send(PlaygroundWorkspaceSession session, WorkspaceRequest request) =>
        JsonSerializer.SerializeToElement(await session.DispatchAsync(request), JsonOptions);

    private static async Task<JsonElement> Catalog(PlaygroundWorkspaceSession session) =>
        (await Send(session, new WorkspaceRequest { Method = "initialize" })).GetProperty("examples");
}
