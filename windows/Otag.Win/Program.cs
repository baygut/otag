namespace Otag.Win;

public static class Program
{
    [STAThread]
    public static int Main(string[] arguments) => arguments is [SpeechServer.Argument, ..] ? SpeechServer.Run(arguments) : 0;
}
