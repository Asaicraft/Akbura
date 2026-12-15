using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Akbura.Preview.Client;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Text;
using Task = System.Threading.Tasks.Task;

namespace Akbura.VisualStudio.Vsix.Preview;

/// <summary>
/// Pins one editor buffer to a preview process until the user switches files,
/// restarts the project, or closes either side of the session.
/// </summary>
internal sealed partial class PreviewControl : UserControl, IDisposable
{
    private readonly IServiceProvider _services;
    private PreviewEditor? _editor;

    public PreviewControl(IServiceProvider services)
    {
        _services = services;
        InitializeComponent();
        Surface.SurfaceDestroyed += OnSurfaceDestroyed;
    }

    private void StartActiveFile(object sender, RoutedEventArgs e)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        try
        {
            Start(PreviewEditor.FromActiveDocument(_services));
        }
        catch (Exception exception)
        {
            Status.Text = exception.Message;
        }
    }

    private void Restart(object sender, RoutedEventArgs e)
    {
        if (_editor != null)
        {
            Start(_editor);
        }
    }

    private void Start(PreviewEditor editor)
    {
        Stop();
        try
        {
            if (Surface.Handle == IntPtr.Zero)
            {
                throw new InvalidOperationException("The preview window is not ready. Choose Start again.");
            }

            var hostPath = Path.Combine(Path.GetDirectoryName(typeof(AkburaPackage).Assembly.Location)!,
                "PreviewHost", "Akbura.Preview.Host.dll");
            var client = new PreviewClient(hostPath);
            Surface.Client = client;
            client.StatusChanged += OnStatusChanged;
            client.Start(editor.ProjectPath, editor.Document.FilePath, editor.Document.TextBuffer.CurrentSnapshot.GetText(),
                Surface.Handle.ToInt64(), Surface.PixelWidth, Surface.PixelHeight);

            _editor = editor;
            editor.View.Closed += OnViewClosed;
            editor.Document.FileActionOccurred += OnFileAction;
            editor.Document.TextBuffer.Changed += OnBufferChanged;

            StartButton.Content = "_Switch file";
            RestartButton.IsEnabled = StopButton.IsEnabled = true;
            PinnedFile.Text = $"{Path.GetFileName(editor.Document.FilePath)}  ·  {Path.GetFileName(editor.ProjectPath)}";
            PinnedFile.ToolTip = editor.Document.FilePath + Environment.NewLine + editor.ProjectPath;
            PinnedFile.Visibility = Visibility.Visible;
            Instructions.Visibility = Visibility.Collapsed;
            Surface.Visibility = Visibility.Visible;
            Status.Text = "Starting preview…";
        }
        catch (Exception exception)
        {
            Stop();
            Status.Text = exception.Message;
        }
    }

    private void OnBufferChanged(object sender, TextContentChangedEventArgs e)
    {
        if (sender == _editor?.Document.TextBuffer)
        {
            Surface.Client?.Update(e.After.GetText);
        }
    }

    private void OnStatusChanged(object sender, PreviewStatusEventArgs e) =>
        ShowStatusAsync(sender, e).FileAndForget("Akbura/Preview/UpdateStatus");

    private async Task ShowStatusAsync(object sender, PreviewStatusEventArgs e)
    {
        await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
        // A previous process can finish after Restart has already connected its replacement.
        if (sender != Surface.Client)
        {
            return;
        }

        if (e.Kind == "exited")
        {
            Stop();
        }

        Status.Text = e.Message;
    }

    private void OnFileAction(object sender, TextDocumentFileActionEventArgs e)
    {
        if ((e.FileActionType & FileActionTypes.DocumentRenamed) != 0)
        {
            Stop();
            Status.Text = "The file was renamed. Choose Start to preview it again.";
        }
    }

    private void OnViewClosed(object sender, EventArgs e) => Stop();
    private void OnSurfaceDestroyed(object? sender, EventArgs e) => Stop();
    private void StopPreview(object sender, RoutedEventArgs e) => Stop();

    public void Stop()
    {
        if (_editor != null)
        {
            _editor.Document.TextBuffer.Changed -= OnBufferChanged;
            _editor.Document.FileActionOccurred -= OnFileAction;
            _editor.View.Closed -= OnViewClosed;
            _editor = null;
        }

        if (Surface.Client is { } client)
        {
            Surface.Client = null;
            client.StatusChanged -= OnStatusChanged;
            client.Dispose();
        }

        StartButton.Content = "_Start";
        RestartButton.IsEnabled = StopButton.IsEnabled = false;
        Surface.Visibility = Visibility.Hidden;
        Instructions.Visibility = Visibility.Visible;
        PinnedFile.Visibility = Visibility.Collapsed;
        PinnedFile.ToolTip = null;
        Status.Text = "";
    }

    public void Dispose()
    {
        Stop();
        Surface.SurfaceDestroyed -= OnSurfaceDestroyed;
        Surface.Dispose();
    }
}
