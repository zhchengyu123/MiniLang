namespace MiniLang.Cli;

internal static class Program
{
    private static int Main(string[] args)
    {
        int exitCode = CliApplication.Run(
            args,
            Console.Out,
            Console.Error);

        Console.Out.Flush();
        Console.Error.Flush();
        return exitCode;
    }
}
