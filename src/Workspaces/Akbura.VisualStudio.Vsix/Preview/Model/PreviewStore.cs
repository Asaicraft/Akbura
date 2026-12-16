using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Akbura.Preview.Client;
using System.Threading.Tasks;

namespace Akbura.VisualStudio.Vsix.Preview;

/// <summary>
/// Serializes local writes in order. Atomic replacement keeps other IDE instances
/// from reading a partially written file. Grants never share a file with display settings.
/// </summary>
internal sealed class PreviewStore(string directory)
{
    private Task _tail = Task.CompletedTask;
    internal static readonly PreviewStore Local = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Akbura", "Preview", "v1"));

    internal static string Key(string solution, string project) =>
        Path.GetFullPath(solution).ToUpperInvariant() + "\n" + Path.GetFullPath(project).ToUpperInvariant();

    internal static string DocumentKey(string key, string document) =>
        key + "\n" + Path.GetFullPath(document).ToUpperInvariant();

    private string FileName(string key, string category)
    {
        using var hash = SHA256.Create();
        return Path.Combine(directory, category + "-" + BitConverter.ToString(hash.ComputeHash(
            Encoding.UTF8.GetBytes(key))).Replace("-", "") + (category == "view" ? ".xml" : ".txt"));
    }

    private Task<T> QueueAsync<T>(Func<T> action)
    {
        lock (this)
        {
            var task = _tail.ContinueWith(_ => action(), TaskScheduler.Default);
            _tail = task;
            return task;
        }
    }

    internal Task<string> PermissionAsync(string key) => QueueAsync(() =>
    {
        try
        {
            var value = File.ReadAllText(FileName(key, "permission"));
            return value is "enabled" or "manual" ? value : "unknown";
        }
        catch (Exception) { return "unknown"; }
    });

    internal Task<PreviewSettings> LoadAsync(string key) => QueueAsync(() =>
        Read(key) ?? Read("defaults") ?? new PreviewSettings());

    private PreviewSettings? Read(string key)
    {
        try
        {
            var item = XElement.Parse(File.ReadAllText(FileName(key, "view")));
            var value = new PreviewSettings
            {
                Version = (int)item.Attribute("version")!,
                Side = (string)item.Attribute("side")!,
                CodeOnly = (bool)item.Attribute("codeOnly")!,
                Right = (double)item.Attribute("right")!,
                Bottom = (double)item.Attribute("bottom")!,
                Options = new PreviewOptions((string)item.Attribute("viewport")!,
                    (int)item.Attribute("width")!, (int)item.Attribute("height")!,
                    (string)item.Attribute("zoomMode")!, (int)item.Attribute("zoomPercent")!,
                    (string)item.Attribute("theme")!, (bool?)item.Attribute("canvasDots") ?? false)
            };
            return value.Valid ? value : null;
        }
        catch (Exception) { return null; }
    }

    internal Task<bool> GrantAsync(string key, string permission) =>
        QueueAsync(() => Write(key, "permission", permission));

    internal Task<bool> SaveAsync(string key, PreviewSettings? settings)
    {
        var copy = settings?.Copy();
        return QueueAsync(() => Write(key, "view", copy == null ? null : new XElement("preview",
            new XAttribute("version", copy.Version), new XAttribute("side", copy.Side),
            new XAttribute("codeOnly", copy.CodeOnly), new XAttribute("right", copy.Right),
            new XAttribute("bottom", copy.Bottom), new XAttribute("viewport", copy.Options.Viewport),
            new XAttribute("width", copy.Options.Width), new XAttribute("height", copy.Options.Height),
            new XAttribute("zoomMode", copy.Options.ZoomMode), new XAttribute("zoomPercent", copy.Options.ZoomPercent),
            new XAttribute("theme", copy.Options.Theme),
            new XAttribute("canvasDots", copy.Options.CanvasDots)).ToString(SaveOptions.DisableFormatting)));
    }

    private bool Write(string key, string category, string? content)
    {
        try
        {
            Directory.CreateDirectory(directory);
            var path = FileName(key, category);
            if (content == null)
            {
                File.Delete(path);
                return true;
            }
            var temp = path + "." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllText(temp, content);
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally { File.Delete(temp); }
            return true;
        }
        catch (Exception) { return false; }
    }
}
