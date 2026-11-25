namespace StreamQuest;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--play-quest-audio"])
        {
            return QuestWebAudio.PlayAsync().GetAwaiter().GetResult();
        }

        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm(args is ["--direct-view"]));
        return 0;
    }
}
