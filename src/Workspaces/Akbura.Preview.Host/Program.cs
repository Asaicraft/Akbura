using Akbura.Preview.Client;
using System.Text;

namespace Akbura.Preview.Host;

/// <summary>
/// Starts one .NET 10 desktop preview and reserves stdout for the editor protocol.
/// </summary>
internal static class Program
{
    [STAThread]
    public static int Main()
    {
        using var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8);
        using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
        Console.SetOut(Console.Error);
        Console.SetIn(TextReader.Null);
        try
        {
            if (input.ReadLine() is { } line)
                new PreviewSession(output).Run(PreviewMessage.Decode(line), input);
            return 0;
        }
        catch (OperationCanceledException)
        {
            return 0;
        }
        catch (Exception exception)
        {
            output.WriteLine(new PreviewMessage { Kind = "exited", Text = exception.GetBaseException().Message }.Encode());
            return 1;
        }
    }
}
