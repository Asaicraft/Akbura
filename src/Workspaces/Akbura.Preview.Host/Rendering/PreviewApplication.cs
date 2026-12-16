using Akbura.Engine;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Platform;
using Avalonia.Themes.Fluent;
using System.Reflection;

namespace Akbura.Preview.Host;

/// <summary>
/// Initializes the project's application, services and resources without starting its main window.
/// </summary>
internal static class PreviewApplication
{
    public static IClassicDesktopStyleApplicationLifetime Initialize(Assembly? project, Action<AppBuilder>? configure = null)
    {
        var builder = CreateBuilder(project);
        configure?.Invoke(builder);
        // The templates attach desktop diagnostics in Initialize. A lifetime must be
        // available even though the host owns the dispatcher and the only visible HWND.
        builder.AfterPlatformServicesSetup(_ => EnsureEngine())
            .SetupWithClassicDesktopLifetime([], desktop => desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown);

        var application = builder.Instance!;
        if (application.Styles.Count == 0)
        {
            application.Styles.Add(new FluentTheme());
        }

        return (IClassicDesktopStyleApplicationLifetime)application.ApplicationLifetime!;
    }

    private static AppBuilder CreateBuilder(Assembly? project)
    {
        var factory = project?.EntryPoint?.DeclaringType?.GetMethod(
            "BuildAvaloniaApp", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, Type.EmptyTypes);
        if (factory?.ReturnType == typeof(AppBuilder))
        {
            return factory.CreateDelegate<Func<AppBuilder>>()();
        }

        // Shared UI libraries often declare App in a different assembly from Program.
        if (project != null && FindApplication(project) is { } appType)
        {
            return AppBuilder.Configure(() => (Application)Activator.CreateInstance(appType)!)
                .UsePlatformDetect()
                .AfterPlatformServicesSetup(_ => AssetLoader.SetDefaultAssembly(project));
        }

        return AppBuilder.Configure<Application>()
            .UsePlatformDetect()
            .AfterSetup(builder =>
            {
                if (project != null)
                {
                    AssetLoader.SetDefaultAssembly(project);
                }
                builder.Instance!.Resources.MergedDictionaries.Add(new ResourceInclude(new Uri("avares://Akbura/"))
                {
                    Source = new Uri("avares://Akbura/Styles.axaml"),
                });
            });
    }

    private static Type? FindApplication(Assembly assembly)
    {
        foreach (var type in PreviewAssembly.GetLoadableTypes(assembly))
        {
            if (type is { IsAbstract: false, ContainsGenericParameters: false } &&
                type.IsSubclassOf(typeof(Application)) && type.GetConstructor(Type.EmptyTypes) != null)
            {
                return type;
            }
        }

        return null;
    }

    private static void EnsureEngine()
    {
        // UseAkbura initializes its singleton in an earlier platform setup callback.
        try
        {
            _ = AkburaEngine.Singletone;
        }
        catch (InvalidOperationException)
        {
            AkburaEngine.Singletone = AkburaEngine.Empty;
        }
    }
}
