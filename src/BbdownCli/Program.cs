using System.Text;

namespace BbdownCli;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        ConfigureConsole( );
        using var cts = new CancellationTokenSource( );
        ConsoleCancelEventHandler cancelHandler = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cts.Cancel( );
        };
        Console.CancelKeyPress += cancelHandler;
        try
        {
            return await CliApp.RunAsync(args, Console.Out, Console.Error, Console.In, cts.Token).ConfigureAwait(false);
        }
        finally
        {
            Console.CancelKeyPress -= cancelHandler;
        }
    }

    private static void ConfigureConsole( )
    {
        var utf8 = new UTF8Encoding(false);
        try
        {
            Console.OutputEncoding = utf8;
        }
        catch
        {
            // 某些宿主不允许改编码，忽略后仍按默认流写入
        }

        if (Console.IsOutputRedirected)
        {
            Console.SetOut(new StreamWriter(Console.OpenStandardOutput( ), utf8) { AutoFlush = true });
        }

        if (Console.IsErrorRedirected)
        {
            Console.SetError(new StreamWriter(Console.OpenStandardError( ), utf8) { AutoFlush = true });
        }
    }
}
