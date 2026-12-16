using System.Diagnostics;
using System.Text;

namespace Akbura.Preview.Client;

/// <summary>
/// Owns an isolated preview process for a single editor buffer. Editor adapters
/// supply snapshots and a native parent without depending on Avalonia or Roslyn.
/// </summary>
public sealed class PreviewClient : IDisposable
{
    private readonly string _hostPath;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _pending = new(0, 1);
    private readonly Timer _editTimer;
    private readonly TaskCompletionSource<bool> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private PreviewOptions? _options;
    private PreviewMessage? _pendingDisplay;
    private Process? _process;
    private Func<string>? _getText;
    private PreviewMessage? _size;
    private bool _editReady;
    private bool _focus;
    private bool _disposed;
    private long _revision;
    private long _displayRevision;

    public PreviewClient(string hostPath)
    {
        _hostPath = Path.GetFullPath(hostPath);
        _editTimer = new Timer(OnEditReady, null, Timeout.Infinite, Timeout.Infinite);
    }

    public event EventHandler<PreviewStatusEventArgs>? StatusChanged;
    public Task Completion => _completion.Task;
    public long Revision => Interlocked.Read(ref _revision);
    public long DisplayRevision => Interlocked.Read(ref _displayRevision);

    public void Start(string projectPath, string documentPath, string text, long parentHandle, int width, int height)
        => Start(projectPath, documentPath, text, parentHandle, width, height, null);

    public void Start(string projectPath, string documentPath, string text, long parentHandle, int width, int height, PreviewOptions? options)
    {
        if (options?.IsValid() == false)
            throw new ArgumentException("Invalid preview settings.", nameof(options));
        if (!File.Exists(_hostPath))
            throw new FileNotFoundException("The Akbura preview host is missing. Reinstall the Visual Studio extension.", _hostPath);

        var open = new PreviewMessage
        {
            Kind = "open",
            Options = options,
            Project = Path.GetFullPath(projectPath),
            Document = Path.GetFullPath(documentPath),
            Text = text,
            WindowHandle = parentHandle,
            Width = width,
            Height = height,
            Revision = 1,
            DisplayRevision = 1
        };
        var start = new ProcessStartInfo
        {
            FileName = "dotnet",
            Arguments = "\"" + _hostPath + "\"",
            WorkingDirectory = Path.GetDirectoryName(_hostPath),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            StandardOutputEncoding = Encoding.UTF8,
            RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8
        };
        lock (_gate)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(PreviewClient));
            if (_process != null)
                throw new InvalidOperationException("The preview is already running.");

            _revision = open.Revision;
            _displayRevision = open.DisplayRevision;
            _options = options ?? PreviewOptions.Default;
            var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start dotnet.");
            _process = process;
            _ = Task.Run(() => RunAsync(process, open));
        }
    }

    public void Update(string text) => Update(() => text);

    public void Configure(PreviewOptions options)
    {
        if (!options.IsValid())
            throw new ArgumentException("Invalid preview settings.", nameof(options));
        lock (_gate)
        {
            if (_disposed || _process == null || options.Matches(_options))
                return;
            _options = options;
            _pendingDisplay = new PreviewMessage
            {
                Kind = "configure", Options = options, DisplayRevision = ++_displayRevision
            };
            WakeWriter();
        }
    }

    /// <summary>
    /// Defers reading an immutable editor snapshot until typing has paused.
    /// </summary>
    public void Update(Func<string> getText)
    {
        lock (_gate)
        {
            if (_disposed || _process == null)
                return;

            _getText = getText;
            _revision++;
            _editReady = false;
            _editTimer.Change(180, Timeout.Infinite);
        }
    }

    public void Resize(int width, int height)
    {
        lock (_gate)
        {
            if (_disposed || _process == null)
                return;

            _size = new PreviewMessage { Kind = "resize", Width = width, Height = height };
            WakeWriter();
        }
    }

    public void Focus()
    {
        lock (_gate)
        {
            if (_disposed || _process == null)
                return;

            _focus = true;
            WakeWriter();
        }
    }

    private void OnEditReady(object? state)
    {
        lock (_gate)
        {
            if (!_disposed && _getText != null)
            {
                _editReady = true;
                WakeWriter();
            }
        }
    }

    private void WakeWriter()
    {
        if (_pending.CurrentCount == 0)
            _pending.Release();
    }

    private async Task WriteAsync(Stream stream, PreviewMessage open)
    {
        using var writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
        await writer.WriteLineAsync(open.Encode()).ConfigureAwait(false);
        while (true)
        {
            await _pending.WaitAsync().ConfigureAwait(false);
            PreviewMessage? size;
            PreviewMessage? display;
            Func<string>? getText;
            long revision;
            bool focus;
            lock (_gate)
            {
                if (_disposed)
                    return; // Closing stdin also cancels an in-progress project load.

                size = _size;
                display = _pendingDisplay;
                _pendingDisplay = null;
                _size = null;
                focus = _focus;
                _focus = false;
                getText = _editReady ? _getText : null;
                revision = _revision;
                if (getText != null)
                    _getText = null;
            }

            if (size != null)
                await writer.WriteLineAsync(size.Encode()).ConfigureAwait(false);
            if (display != null)
                await writer.WriteLineAsync(display.Encode()).ConfigureAwait(false);
            if (focus)
                await writer.WriteLineAsync(new PreviewMessage { Kind = "focus" }.Encode()).ConfigureAwait(false);
            if (getText != null)
            {
                var edit = new PreviewMessage { Kind = "update", Revision = revision, Text = getText() };
                await writer.WriteLineAsync(edit.Encode()).ConfigureAwait(false);
            }
        }
    }

    private async Task RunAsync(Process process, PreviewMessage open)
    {
        string? failure = null;
        var errors = ReadErrorsAsync(process.StandardError);
        var input = WriteAsync(process.StandardInput.BaseStream, open);
        try
        {
            while (await process.StandardOutput.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                var message = PreviewMessage.Decode(line);
                if (message.Kind == "exited")
                {
                    failure = message.Text;
                    break;
                }
                lock (_gate)
                {
                    if (_disposed || (message.Revision > 0 && message.Revision < _revision))
                        continue;
                    if (message.Kind == "displayMetrics" && (message.DisplayRevision != _displayRevision ||
                        !(message.EffectiveZoom > 0d) || double.IsInfinity(message.EffectiveZoom)))
                        continue;
                }
                StatusChanged?.Invoke(this, new PreviewStatusEventArgs(message));
            }
        }
        catch (Exception exception)
        {
            failure = exception.Message;
        }
        finally
        {
            bool unexpected;
            lock (_gate)
            {
                unexpected = !_disposed;
                Stop();
            }
            try
            {
                await input.ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                failure ??= exception.Message;
            }
            var detail = await errors.ConfigureAwait(false);
            await Completion.ConfigureAwait(false);
            process.Dispose();
            _pending.Dispose();
            if (unexpected)
            {
                var message = new PreviewMessage
                {
                    Kind = "exited",
                    Text = failure ?? detail ?? "The preview process exited."
                };
                StatusChanged?.Invoke(this, new PreviewStatusEventArgs(message));
            }
        }
    }

    private static async Task<string?> ReadErrorsAsync(StreamReader reader)
    {
        string? last = null;
        while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            if (!string.IsNullOrWhiteSpace(line))
                last = line;
        }
        return last;
    }

    public void Dispose()
    {
        lock (_gate)
            Stop();
    }

    private void Stop()
    {
        if (_disposed)
            return;
        _disposed = true;
        _editTimer.Dispose();
        _getText = null;
        if (_process == null)
        {
            _pending.Dispose();
            _completion.TrySetResult(true);
            return;
        }

        WakeWriter();
        var process = _process;
        _ = Task.Run(() =>
        {
            try
            {
                if (!process.WaitForExit(3000))
                {
                    process.Kill();
                    process.WaitForExit();
                }
            }
            catch (InvalidOperationException)
            {
                // The process exited between the timeout and Kill.
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // Keep the lease until exit even if the OS rejected forced shutdown.
                process.WaitForExit();
            }
            _completion.TrySetResult(true);
        });
    }
}
