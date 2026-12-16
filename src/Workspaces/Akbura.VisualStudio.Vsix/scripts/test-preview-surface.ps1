param([Parameter(Mandatory)] [string] $AssemblyPath)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase
Add-Type -Namespace AkburaPreviewTest -Name Native -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern System.IntPtr GetParent(System.IntPtr window);
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern bool IsWindow(System.IntPtr window);
'@

# Exercise the actual WPF adapter without starting Visual Studio or running a project.
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $AssemblyPath).Path)
$type = $assembly.GetType('Akbura.VisualStudio.Vsix.Preview.PreviewSurface', $true)
$surface = [Activator]::CreateInstance($type, $true)
$script:ready = 0
$script:destroyed = 0
$surface.add_SurfaceReady({ $script:ready++ })
$surface.add_SurfaceDestroyed({ $script:destroyed++ })
$parameters = [Windows.Interop.HwndSourceParameters]::new('Preview test', 720, 540)
$parameters.WindowStyle = 0
$source = [Windows.Interop.HwndSource]::new($parameters)
try {
    $panel = [Windows.Controls.Grid]::new()
    $surface.Visibility = 'Hidden'
    [void] $panel.Children.Add($surface)
    $source.RootVisual = $panel
    $handle = $surface.Handle
    if ([AkburaPreviewTest.Native]::GetParent($handle) -ne $source.Handle) {
        throw 'The preview requires a native parent HWND before Start.'
    }

    $surface.Visibility = 'Visible'
    foreach ($width in 320, 240) {
        $surface.Width = $width
        $surface.Height = 160
        $panel.UpdateLayout()
        $source.Dispatcher.Invoke([Windows.Threading.DispatcherPriority]::ApplicationIdle, [Action] {})
        $scale = $source.CompositionTarget.TransformToDevice.M11
        if ($surface.Handle -ne $handle -or $script:ready -ne 1) {
            throw 'Ordinary resize must keep one native surface.'
        }
        if ([Math]::Abs($surface.PixelWidth - $width * $scale) -gt 1) {
            throw "Unexpected preview width $($surface.PixelWidth) for $width at scale $scale."
        }
    }
}
finally {
    $surface.Dispose()
    $surface.Dispose()
    $released = ![AkburaPreviewTest.Native]::IsWindow($handle)
    $source.Dispose()
}
if (!$released -or $script:destroyed -ne 1) {
    throw 'The preview HWND survived disposal.'
}
Write-Host 'Verified WPF preview HWND creation, resizing and disposal.'
