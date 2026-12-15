using Akbura.Preview.Client;
using Akbura.Preview.Compiler;
using Avalonia.Threading;
using System.Threading.Channels;

namespace Akbura.Preview.Host;

/// <summary>
/// Serializes incremental edits for one component and dispatches only current,
/// successful compilations to the Avalonia UI thread.
/// </summary>
internal sealed class PreviewSession(TextWriter output)
{
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Channel<PreviewMessage> _edits = Channel.CreateBounded<PreviewMessage>(
        new BoundedChannelOptions(1) { SingleWriter = true, SingleReader = true, FullMode = BoundedChannelFullMode.DropOldest });
    private readonly object _gate = new();
    private CancellationTokenSource? _compiling;
    private PreviewMessage? _lastSize;
    private PreviewSurface? _surface;
    private PreviewAssembly? _activeAssembly;
    private long _revision;

    public void Run(PreviewMessage open, TextReader input)
    {
        var project = open.Project;
        var document = open.Document;
        if (open.Kind != "open" || open.WindowHandle == 0 || open.Text == null ||
            !File.Exists(project) || !Path.GetExtension(project).Equals(".csproj", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrEmpty(document) || !Path.GetExtension(document).Equals(".akbura", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Opening a preview requires a C# project, an Akbura file and a parent HWND.");
        }

        var token = _lifetime.Token;
        QueueEdit(open);
        _ = Task.Run(() => ReadCommands(input));
        try
        {
            Directory.SetCurrentDirectory(Path.GetDirectoryName(project)!);
            Send("loading", "Building " + Path.GetFileName(project) + "…");
            PreviewProject.BuildAsync(project, token).GetAwaiter().GetResult();
            Send("loading", "Loading project and compiler…");
            using var compiler = PreviewCompiler.OpenAsync(project, document, "Debug", null, token).GetAwaiter().GetResult();
            token.ThrowIfCancellationRequested();
            using var dependencies = new PreviewProject(compiler.OutputPath);
            var assembly = PreviewProject.Load(compiler.OutputPath);
            using var surface = PreviewSurface.Create(assembly, (nint)open.WindowHandle, open.Width, open.Height);
            lock (_gate)
            {
                _surface = surface;
                if (_lastSize != null)
                    surface.Resize(_lastSize.Width, _lastSize.Height);
            }

            var worker = Task.Run(() => CompileAsync(compiler, token));
            try
            {
                Dispatcher.UIThread.MainLoop(token);
            }
            finally
            {
                _lifetime.Cancel();
                worker.GetAwaiter().GetResult();
            }
        }
        finally
        {
            _lifetime.Cancel();
            _activeAssembly?.Dispose();
        }
    }

    private void ReadCommands(TextReader input)
    {
        try
        {
            while (input.ReadLine() is { } line)
            {
                var request = PreviewMessage.Decode(line);
                switch (request.Kind)
                {
                    case "update" when request.Text != null:
                        QueueEdit(request);
                        break;
                    case "resize":
                        lock (_gate)
                        {
                            _lastSize = request;
                            if (_surface is { } surface)
                                Dispatcher.UIThread.Post(() => surface.Resize(request.Width, request.Height));
                        }
                        break;
                    case "focus":
                        lock (_gate)
                        {
                            if (_surface is { } active)
                                Dispatcher.UIThread.Post(active.Focus);
                        }
                        break;
                    default:
                        throw new InvalidDataException("Unknown preview command.");
                }
            }
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
        }
        finally
        {
            _lifetime.Cancel();
        }
    }

    private void QueueEdit(PreviewMessage request)
    {
        lock (_gate)
        {
            if (request.Revision <= _revision)
                return;

            _revision = request.Revision;
            _compiling?.Cancel();
            _edits.Writer.TryWrite(request);
        }
    }

    private async Task CompileAsync(PreviewCompiler compiler, CancellationToken token)
    {
        try
        {
            await foreach (var request in _edits.Reader.ReadAllAsync(token))
            {
                using var work = CancellationTokenSource.CreateLinkedTokenSource(token);
                lock (_gate)
                {
                    if (request.Revision != _revision)
                        continue;
                    _compiling = work;
                }

                try
                {
                    var editToken = work.Token;
                    var result = compiler.Compile(request.Text!, editToken);
                    editToken.ThrowIfCancellationRequested();
                    if (!result.Success)
                    {
                        Send("error", string.Join(Environment.NewLine, result.Diagnostics), request.Revision);
                        continue;
                    }

                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        editToken.ThrowIfCancellationRequested();
                        Show(result);
                    }, DispatcherPriority.Normal, editToken).GetTask().WaitAsync(editToken);
                    Send("ready", result.ComponentTypeName!, request.Revision, _surface!.WindowHandle);
                }
                catch (OperationCanceledException) when (work.IsCancellationRequested)
                {
                    // A newer buffer snapshot or the end of the session superseded this operation.
                }
                catch (Exception exception)
                {
                    Send("error", exception.GetBaseException().Message, request.Revision);
                }
                finally
                {
                    lock (_gate)
                        _compiling = null;
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        finally
        {
            _lifetime.Cancel();
        }
    }

    private void Show(PreviewCompilation result)
    {
        var next = new PreviewAssembly(result.AssemblyImage!);
        try
        {
            _surface!.Show(next.CreateComponent(result.ComponentTypeName!));
        }
        catch
        {
            next.Dispose();
            throw;
        }
        _activeAssembly?.Dispose();
        _activeAssembly = next;
    }

    private void Send(string kind, string message, long revision = 0, long handle = 0)
    {
        output.WriteLine(new PreviewMessage
        {
            Kind = kind,
            Revision = revision,
            WindowHandle = handle,
            Text = message
        }.Encode());
    }
}
