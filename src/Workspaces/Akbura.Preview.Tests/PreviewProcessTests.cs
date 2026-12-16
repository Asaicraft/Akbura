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
    public void ClosingDuringBuildReleasesTheProcessTreeBeforeChangingParent()
    {
        if (!OperatingSystem.IsWindows()) return;
        var host = Environment.GetEnvironmentVariable("AKBURA_PREVIEW_HOST")
            ?? Path.Combine(AppContext.BaseDirectory, "Akbura.Preview.Host.dll");
        var root = Directory.CreateTempSubdirectory("akbura-cancel-");
        try
        {
            var project = Path.Combine(root.FullName, "Cancel.csproj");
            var document = Path.Combine(root.FullName, "Component.akbura");
            File.WriteAllText(document, "<Border/>");
            File.WriteAllText(project, """
                <Project DefaultTargets="Build">
                  <Target Name="Restore"/>
                  <Target Name="Build">
                    <Exec Command="powershell.exe -NoProfile -NonInteractive -Command &quot;[IO.File]::WriteAllText('child.pid', [string]$PID); Start-Sleep -Seconds 45&quot;" />
                  </Target>
                </Project>
                """);
            for (var index = 0; index < 2; index++)
            {
                var marker = Path.Combine(root.FullName, "child.pid");
                File.Delete(marker);
                var parent = CreateWindowExW(0, "STATIC", "", 0, 0, 0, 640, 480, 0, 0, 0, 0);
                Assert.NotEqual(0, parent);
                try
                {
                    using var client = new PreviewClient(host);
                    var replies = new ConcurrentQueue<PreviewStatusEventArgs>();
                    client.StatusChanged += (_, reply) => replies.Enqueue(reply);
                    client.Start(project, document, "<Border/>", parent, 640, 480, new PreviewOptions(theme: "dark"));
                    PumpUntil(() => client.Completion.IsCompleted || File.Exists(marker) && new FileInfo(marker).Length > 0, 30);
                    Assert.True(File.Exists(marker), string.Join(Environment.NewLine, replies.Select(r => r.Message)));
                    using var child = Process.GetProcessById(int.Parse(File.ReadAllText(marker)));
                    client.Dispose();
                    client.Dispose();
                    PumpUntil(() => client.Completion.IsCompletedSuccessfully && child.HasExited, 10);
                }
                finally { DestroyWindow(parent); }
            }
        }
        finally { root.Delete(recursive: true); }
    }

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
            var metrics = new ConcurrentQueue<PreviewStatusEventArgs>();
            using var client = new PreviewClient(host);
            var builds = 0;
            client.StatusChanged += (_, reply) =>
            {
                if (reply.Kind == "loading" && reply.Message.StartsWith("Building ", StringComparison.Ordinal))
                    Interlocked.Increment(ref builds);
                if (reply.Kind == "displayMetrics")
                    metrics.Enqueue(reply);
                replies.Enqueue(reply);
            };
            client.Start(project, document, source, parent, 400, 300);
            client.Configure(new PreviewOptions("fixed", 390, 844, "fit", theme: "dark"));
            client.Configure(new PreviewOptions(zoomPercent: 75));
            Assert.Equal(3, client.DisplayRevision);
            Assert.Throws<ArgumentException>(() => client.Configure(new PreviewOptions("fixed", 1, 1)));
            var initial = Receive(replies, "ready", 1);
            Assert.Equal(.75d, ReceiveZoom(metrics, client.DisplayRevision));
            var child = (nint)initial.WindowHandle;
            Assert.Equal(parent, GetParent(child));
            GetWindowThreadProcessId(child, out var pid);
            Assert.NotEqual(Environment.ProcessId, pid);
            using var process = Process.GetProcessById(pid);
            var processHandle = process.SafeHandle;

            client.Resize(634, 352);
            client.Focus();
            client.Configure(new PreviewOptions("fixed", 1280, 720, "fit"));
            PumpUntil(() => GetClientRect(child, out var rect) && rect.Right == 634 && rect.Bottom == 352);
            var fit = ReceiveZoom(metrics, client.DisplayRevision);
            client.Resize(180, 352);
            var smaller = ReceiveZoom(metrics, client.DisplayRevision, fit);
            Assert.True(smaller < fit);
            Assert.Equal(1, client.Revision);
            client.Update("using Avalonia.Controls;\n<Button Content={");
            var failure = Receive(replies, "error", 2);
            Assert.NotEmpty(failure.Message);
            Assert.Equal(parent, GetParent(child));
            client.Configure(new PreviewOptions(zoomPercent: 150, canvasDots: true, shellTheme: "dark"));
            Assert.Equal(1.5d, ReceiveZoom(metrics, client.DisplayRevision));
            Assert.Equal(2, client.Revision);

            client.Update(() => throw new InvalidOperationException("A superseded snapshot was read."));
            client.Update(source.Replace("Привет", "Новое значение"));
            client.Configure(PreviewOptions.Default);
            var repaired = Receive(replies, "ready", 4);
            Assert.Equal(initial.WindowHandle, repaired.WindowHandle);
            for (var revision = 5; revision < 15; revision++)
            {
                client.Update(source.Replace("Привет", "Revision " + revision));
                client.Configure(new PreviewOptions(zoomPercent: revision % 2 == 0 ? 75 : 150));
                var update = Receive(replies, "ready", revision);
                Assert.Equal(initial.WindowHandle, update.WindowHandle);
            }
            client.Update(saved);
            Assert.Equal(initial.WindowHandle, Receive(replies, "ready", 15).WindowHandle);
            var dark = new PreviewOptions(theme: "light", canvasDots: true, shellTheme: "dark");
            client.Configure(dark);
            Assert.Equal(1d, ReceiveZoom(metrics, client.DisplayRevision));
            var displayRevision = client.DisplayRevision;
            client.Configure(dark);
            Assert.Equal(displayRevision, client.DisplayRevision);
            client.Configure(new PreviewOptions(theme: "dark", canvasDots: false, shellTheme: "highContrast"));
            Assert.Equal(1d, ReceiveZoom(metrics, client.DisplayRevision));
            Assert.Equal(15, client.Revision);
            Assert.DoesNotContain(replies, reply => reply.Kind is "ready" or "error");
            Assert.Equal(1, builds);
            GetWindowThreadProcessId(child, out var samePid);
            Assert.Equal(pid, samePid);
            Assert.Equal(saved, File.ReadAllText(document));
            client.Dispose();
            PumpUntil(() => process.HasExited, 15);
            PumpUntil(() => client.Completion.IsCompletedSuccessfully, 15);
            Assert.True(GetExitCodeProcess(processHandle, out var exitCode));
            Assert.Equal(0, exitCode);
        }
        finally
        {
            DestroyWindow(parent);
        }
    }

    private static double ReceiveZoom(ConcurrentQueue<PreviewStatusEventArgs> metrics, long displayRevision,
        double below = double.PositiveInfinity)
    {
        PreviewStatusEventArgs? metric = null;
        PumpUntil(() => metrics.TryDequeue(out metric) && metric.DisplayRevision == displayRevision &&
            metric.EffectiveZoom < below, 15);
        Assert.Equal(0, metric!.Revision);
        Assert.True(metric.EffectiveZoom > 0d && double.IsFinite(metric.EffectiveZoom));
        return metric.EffectiveZoom;
    }

    private static PreviewStatusEventArgs Receive(ConcurrentQueue<PreviewStatusEventArgs> replies, string kind, long revision)
    {
        PreviewStatusEventArgs? result = null;
        PumpUntil(() => replies.TryDequeue(out result) && result.Kind is not ("loading" or "displayMetrics"));
        Assert.True(result!.Kind == kind, $"Expected {kind}, got {result.Kind}. {result.Message}");
        Assert.Equal(revision, result.Revision);
        return result;
    }

    // Cross-process SetParent and focus changes can synchronously message the parent.
    private static void PumpUntil(Func<bool> completed, int seconds = 240)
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
