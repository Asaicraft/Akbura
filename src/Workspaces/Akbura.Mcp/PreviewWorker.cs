using Akbura.Preview.Snapshot;
using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Akbura.Mcp;

/// <summary>
/// Bounds concurrent application lifetimes and the amount of data a child can
/// return. Each request gets a new process with private input and output pipes.
/// </summary>
internal sealed class PreviewWorker : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<(ReadOnlyMemory<byte> Image, ToolDiagnostic? Error)> RenderAsync(
        SnapshotRequest request, CancellationToken cancellationToken)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Preview", "Akbura.Preview.Snapshot.dll");
        if (!File.Exists(path))
            return (default, new("preview_unavailable", "The snapshot worker is missing. Rebuild the MCP server."));

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(90));
            var token = timeout.Token;
            var dotnet = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "..",
                OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet"));
            var start = new ProcessStartInfo(dotnet)
            {
                ArgumentList = { path },
                WorkingDirectory = Path.GetDirectoryName(request.Project)!,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var process = Process.Start(start) ?? throw new IOException("Could not launch the snapshot worker.");
            try
            {
                // Project output may contain arbitrary logs. Never relay it to MCP stdout.
                var logs = process.StandardError.BaseStream.CopyToAsync(Stream.Null, token);
                await JsonSerializer.SerializeAsync(process.StandardInput.BaseStream, request, cancellationToken: token)
                    .ConfigureAwait(false);
                process.StandardInput.Close();
                var output = await ReadOutputAsync(process.StandardOutput.BaseStream, token).ConfigureAwait(false);
                await process.WaitForExitAsync(token).ConfigureAwait(false);
                await logs.ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (process.ExitCode != 0)
                {
                    var status = process.ExitCode switch
                    {
                        SnapshotRequest.MissingOutput => "build_required",
                        SnapshotRequest.CompileFailure => "compilation_failed",
                        SnapshotRequest.ImageTooLarge => "image_too_large",
                        _ => "render_failed"
                    };
                    var message = output.IsEmpty || output.Length > 16384
                        ? $"The preview process exited with code {process.ExitCode}."
                        : Encoding.UTF8.GetString(output.Span);
                    return (default, new(status, message));
                }
                if (!MatchesViewport(output.Span, request))
                    return (default, new("render_failed", "The preview process returned an invalid image."));
                return (output, null);
            }
            finally
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync().ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (default, new("preview_timeout", "The preview exceeded 90 seconds."));
        }
        catch (Exception exception) when (exception is IOException or System.ComponentModel.Win32Exception or InvalidDataException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return (default, new("render_failed", exception.Message));
        }
        finally
        {
            _gate.Release();
        }
    }

    private static async Task<ReadOnlyMemory<byte>> ReadOutputAsync(Stream stream, CancellationToken token)
    {
        var buffer = new ArrayBufferWriter<byte>();
        while (true)
        {
            var read = await stream.ReadAsync(buffer.GetMemory(4096), token).ConfigureAwait(false);
            if (read == 0) return buffer.WrittenMemory;
            if (buffer.WrittenCount + read > SnapshotRequest.MaxImageBytes)
                throw new InvalidDataException("The preview response exceeded the image size limit.");
            buffer.Advance(read);
        }
    }

    private static bool MatchesViewport(ReadOnlySpan<byte> png, SnapshotRequest request)
    {
        ReadOnlySpan<byte> signature = [137, 80, 78, 71, 13, 10, 26, 10];
        return png.Length >= 45 && png.StartsWith(signature) && png.Slice(12, 4).SequenceEqual("IHDR"u8) &&
            BinaryPrimitives.ReadInt32BigEndian(png[16..]) == request.Width &&
            BinaryPrimitives.ReadInt32BigEndian(png[20..]) == request.Height &&
            png.Slice(png.Length - 8, 4).SequenceEqual("IEND"u8);
    }

    public void Dispose() => _gate.Dispose();
}
