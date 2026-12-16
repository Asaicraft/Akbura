using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Embedding;
using Avalonia.Input;
using System.ComponentModel;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Akbura.Preview.Host;

/// <summary>
/// Owns the native Avalonia child window on the preview process's dispatcher thread.
/// </summary>
internal sealed class PreviewSurface : IDisposable
{
    private const uint NoZOrder = 0x0004;
    private const uint NoActivate = 0x0010;
    private const uint ShowWindow = 0x0040;

    private readonly IClassicDesktopStyleApplicationLifetime _lifetime;
    private readonly EmbeddableControlRoot _root = new();
    private readonly PreviewContent _content = new();
    private readonly nint _handle;
    private bool _disposed;

    public long WindowHandle => _handle.ToInt64();
    public event Action? ReturnToEditor;
    public event Action<long, double> ZoomChanged
    {
        add => _content.Canvas.ZoomChanged += value;
        remove => _content.Canvas.ZoomChanged -= value;
    }

    private PreviewSurface(IClassicDesktopStyleApplicationLifetime lifetime)
    {
        _lifetime = lifetime;
        _root.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.F6 && e.KeyModifiers == KeyModifiers.None)
            {
                e.Handled = true;
                ReturnToEditor?.Invoke();
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        _handle = _root.TryGetPlatformHandle()?.Handle ?? 0;
    }

    public static PreviewSurface Create(Assembly? projectAssembly, nint parentHandle, int width, int height)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Embedding the preview as an HWND requires Windows.");
        }
        if (parentHandle == 0)
        {
            throw new ArgumentException("The preview requires a parent HWND.", nameof(parentHandle));
        }

        var surface = new PreviewSurface(PreviewApplication.Initialize(projectAssembly));
        try
        {
            if (surface._handle == 0)
            {
                throw new InvalidOperationException("Avalonia did not create a preview HWND.");
            }

            // Avalonia already created a WS_CHILD. Replace its offscreen parent with
            // the IDE host before starting composition to avoid a floating window.
            if (SetParent(surface._handle, parentHandle) == 0 && Marshal.GetLastPInvokeError() != 0)
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }

            surface.Resize(width, height);
            surface._root.Content = surface._content;
            surface._root.Prepare();
            surface._root.StartRendering();
            return surface;
        }
        catch
        {
            surface.Dispose();
            throw;
        }
    }

    public void Resize(int pixelWidth, int pixelHeight)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!SetWindowPos(_handle, 0, 0, 0, Math.Max(0, pixelWidth), Math.Max(0, pixelHeight),
                NoZOrder | NoActivate | ShowWindow))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }
    }

    public void Focus()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        SetFocus(_handle);
        if (_root.FocusManager is { } focus && focus.GetFocusedElement() == null)
        {
            focus.FindFirstFocusableElement()?.Focus(NavigationMethod.Tab);
        }
    }

    public void Show(Control component)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _content.Show(component);
    }

    public void Configure(Client.PreviewOptions options, long displayRevision)
    {
        _content.Configure(options);
        _content.Canvas.TrackDisplay(displayRevision);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _root.StopRendering();
            _content.Dispose();
            _root.Content = null;
        }
        finally
        {
            _root.Dispose();
            _lifetime.MainWindow?.Close();
            (_lifetime as IDisposable)?.Dispose();
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint SetParent(nint child, nint parent);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    private static extern nint SetFocus(nint window);
}
