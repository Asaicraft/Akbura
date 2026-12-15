using System.Runtime.InteropServices;

namespace Akbura.Preview.Tests;

/// <summary>
/// Blittable storage for a Win32 MSG forwarded unmodified by the test message pump.
/// </summary>
[StructLayout(LayoutKind.Sequential, Size = 48)]
internal struct WindowMessage;
