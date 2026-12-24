namespace Otag;

/// <summary>What the models are told. The texts are in the Prompts folder, one for the conversation and one for jobs.</summary>
public static class Prompts
{
    public static string Brain(Settings settings, Store store, IAssistant assistant) =>
        $"{Read("brain.txt")}\n{settings.Prompt}{store.Known}\n\nThe user's skills, which jobs can use (name them in the instructions):\n"
        + string.Join('\n', assistant.Skills.Select(s => $"{s.Name}: {s.About}"));

    /// <param name="assistant">Each has its own way to tools and approvals, told in a part of its own.</param>
    public static string Job(Settings settings, Store store, string assistant) => $"{JobAlone(assistant)}\n{settings.Prompt}{store.Known}";
    internal static string JobAlone(string assistant) => Read("job.txt").Replace("{TOOLS}\n", Read($"job-{assistant}.txt"));

    internal static string Read(string name)
    {
        using var stream = typeof(Prompts).Assembly.GetManifestResourceStream(name) ?? throw new FileNotFoundException(name);
        using var reader = new StreamReader(stream);
        // Git gives text files Windows' line ends when they are checked out there.
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }
}
