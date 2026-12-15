using Akbura.HotReload;
using Avalonia;
using Avalonia.Controls;
using System.Reflection;
using System.Runtime.Loader;

namespace Akbura.Preview.Host;

/// <summary>
/// Owns one in-memory component revision and removes its Avalonia registrations on replacement.
/// </summary>
internal sealed class PreviewAssembly : IDisposable
{
    private readonly AssemblyLoadContext _context = new("Akbura preview", isCollectible: true);
    private Assembly? _assembly;

    public PreviewAssembly(byte[] image)
    {
        try
        {
            using var stream = new MemoryStream(image, writable: false);
            _assembly = _context.LoadFromStream(stream);
        }
        catch
        {
            _context.Unload();
            throw;
        }
    }

    public Control CreateComponent(string typeName)
    {
        ObjectDisposedException.ThrowIf(_assembly == null, this);
        var type = _assembly.GetType(typeName, throwOnError: true)!;
        return Activator.CreateInstance(type) as Control ??
            throw new InvalidOperationException($"'{type.Name}' is not an Avalonia control.");
    }

    public void Dispose()
    {
        if (_assembly is not { } assembly)
        {
            return;
        }

        _assembly = null;
        try
        {
            AvaloniaPropertyRegistry.Instance.UnregisterByModule(GetLoadableTypes(assembly)
                .Where(static type => type.IsAssignableTo(typeof(AvaloniaObject))));
            AvaloniaPropertyRegistryHotReload.RemoveAssembly(assembly);
        }
        finally
        {
            _context.Unload();
        }
    }

    internal static IEnumerable<Type> GetLoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            // Unrelated project types may reference unavailable optional dependencies.
            return exception.Types.OfType<Type>();
        }
    }
}
