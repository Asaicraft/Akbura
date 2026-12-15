using Akbura.Preview.Client;
using Microsoft.Win32.SafeHandles;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Akbura.Preview.Tests;

/// <summary>
/// Exercises the same client, build, stdio and native window boundary as the VS adapter.
/// </summary>
public sealed class PreviewProcessTests
{
    [Fact]
    public void UnsavedEditsRecoverInTheSameChildWindow()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var host = Environment.GetEnvironmentVariable("AKBURA_PREVIEW_HOST")
            ?? Path.Combine(AppContext.BaseDirectory, "Akbura.Preview.Host.dll");
        var directory = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
            "../../../../../Akbura.Previewer/Akbura.Previewer"));
        var project = Path.Combine(directory, "Akbura.Previewer.csproj");
        var document = Path.Combine(directory, "Component.akbura");
        var saved = File.ReadAllText(document);
        const string source = """
            using Avalonia.Controls;
            param string Title = "Привет";
            state int count = 1;
            <StackPanel>
                <TextBlock Text={Title}/>
                <Button Content={$"Count: {count}"} Click={count++}/>
            </StackPanel>
            """;
        var parent = CreateWindowExW(0, "STATIC", "", 0, 0, 0, 800, 600, 0, 0, 0, 0);
        Assert.NotEqual(0, parent);
        try
        {
            var replies = new ConcurrentQueue<PreviewStatusEventArgs>();
            using var client = new PreviewClient(host);
            client.StatusChanged += (_, reply) => replies.Enqueue(reply);
            client.Start(project, document, source, parent, 400, 300);
            var initial = Receive(replies, "ready", 1);
            var child = (nint)initial.WindowHandle;
            Assert.Equal(parent, GetParent(child));
            GetWindowThreadProcessId(child, out var pid);
            Assert.NotEqual(Environment.ProcessId, pid);
            using var process = Process.GetProcessById(pid);
            var processHandle = process.SafeHandle;

            client.Resize(634, 352);
            client.Focus();
            PumpUntil(() => GetClientRect(child, out var rect) && rect.Right == 634 && rect.Bottom == 352);
            client.Update("using Avalonia.Controls;\n<Button Content={");
            var failure = Receive(replies, "error", 2);
            Assert.NotEmpty(failure.Message);
            Assert.Equal(parent, GetParent(child));

            client.Update(() => throw new InvalidOperationException("A superseded snapshot was read."));
            client.Update(source.Replace("Привет", "Новое значение"));
            var repaired = Receive(replies, "ready", 4);
            Assert.Equal(initial.WindowHandle, repaired.WindowHandle);
            Assert.Equal(saved, File.ReadAllText(document));
            client.Dispose();
            PumpUntil(() => process.HasExited, 15);
            Assert.True(GetExitCodeProcess(processHandle, out var exitCode));
            Assert.Equal(0, exitCode);
        }
        finally
        {
            DestroyWindow(parent);
        }
    }

    private static PreviewStatusEventArgs Receive(ConcurrentQueue<PreviewStatusEventArgs> replies, string kind, long revision)
    {
        PreviewStatusEventArgs? result = null;
        PumpUntil(() => replies.TryDequeue(out result) && result.Kind != "loading");
        Assert.True(result!.Kind == kind, $"Expected {kind}, got {result.Kind}. {result.Message}");
        Assert.Equal(revision, result.Revision);
        return result;
    }

    // Cross-process SetParent and focus changes can synchronously message the parent.
    private static void PumpUntil(Func<bool> completed, int seconds = 180)
    {
        var timeout = Stopwatch.StartNew();
        while (!completed())
        {
            while (PeekMessageW(out var message, 0, 0, 0, 1))
            {
                TranslateMessage(in message);
                DispatchMessageW(in message);
            }
            Assert.True(timeout.Elapsed.TotalSeconds < seconds, "Timed out waiting for the preview host.");
            Thread.Sleep(10);
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint CreateWindowExW(uint exStyle, string className, string title, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(nint window);

    [DllImport("user32.dll")]
    private static extern nint GetParent(nint child);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out int processId);

    [DllImport("kernel32.dll")]
    private static extern bool GetExitCodeProcess(SafeProcessHandle process, out int exitCode);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(nint child, out System.Drawing.Rectangle rect);

    [DllImport("user32.dll")]
    private static extern bool PeekMessageW(out WindowMessage message, nint hwnd, uint first, uint last, uint remove);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(in WindowMessage message);

    [DllImport("user32.dll")]
    private static extern nint DispatchMessageW(in WindowMessage message);
}
