using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Otag;

/// <summary>What the user can choose. Kept in a small file; everything takes effect at once. Main thread.</summary>
public sealed class Settings
{
    public const double SmallestOrb = 40, LargestOrb = 100;

    private readonly string file;
    private readonly JsonObject kept;

    public event Action? LanguageChanged, OrbChanged, ModelChanged, JobModelChanged, SpeechChanged;

    public Settings(string folder)
    {
        file = Path.Combine(folder, "settings.json");
        JsonObject? read = null;
        try { if (File.Exists(file)) read = JsonNode.Parse(File.ReadAllText(file)) as JsonObject; }
        catch (Exception error) when (error is JsonException or IOException) { Log.Error("reading the settings", error); }
        kept = read ?? [];
        Texts.Language = Language;
    }

    /// <summary>"tr" or "en": what Otag hears, answers in and shows.</summary>
    public string Language
    {
        get => Text("language") is "tr" or "en" ? Text("language")! : CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr" ? "tr" : "en";
        set { if (Keep("language", value)) { Texts.Language = value; LanguageChanged?.Invoke(); } }
    }

    public double Orb
    {
        get => Math.Clamp(Number("orb.size") ?? 60, SmallestOrb, LargestOrb);
        set { if (Keep("orb.size", Math.Clamp(value, SmallestOrb, LargestOrb))) OrbChanged?.Invoke(); }
    }

    /// <summary>A named place, or two parts of the screen's size.</summary>
    public string OrbPlace { get => Text("orb.place") ?? "Top"; set => Keep("orb.place", value); }

    /// <summary>The model that listens and acts on the screen, and how much it thinks first.</summary>
    public string Model(IAssistant a) => Pick(a, "model", a.Models);
    public string Effort(IAssistant a) => Pick(a, "effort", a.Efforts);
    /// <summary>The same for background jobs.</summary>
    public string JobModel(IAssistant a) => Pick(a, "jobs.model", a.Models);
    public string JobEffort(IAssistant a) => Pick(a, "jobs.effort", a.Efforts);

    public void SetModel(IAssistant a, string id) { if (Keep($"{a.Id}.model", id)) ModelChanged?.Invoke(); }
    public void SetEffort(IAssistant a, string id) { if (Keep($"{a.Id}.effort", id)) ModelChanged?.Invoke(); }
    public void SetJobModel(IAssistant a, string id) { if (Keep($"{a.Id}.jobs.model", id)) JobModelChanged?.Invoke(); }
    public void SetJobEffort(IAssistant a, string id) { if (Keep($"{a.Id}.jobs.effort", id)) JobModelChanged?.Invoke(); }

    public bool ListensAtStart { get => Flag("listens") ?? true; set => Keep("listens", value); }

    /// <summary>Which speech model, by its id in <see cref="SpeechModel"/>. Null until the user has chosen.</summary>
    public string? Speech { get => Text("speech.model"); set { if (Keep("speech.model", value)) SpeechChanged?.Invoke(); } }

    /// <summary>"cpu" after the graphics card has failed once.</summary>
    public string SpeechRuntime { get => Text("speech.runtime") ?? "gpu"; set => Keep("speech.runtime", value); }

    /// <summary>Whether Windows takes the speakers' sound out of the microphone.</summary>
    public bool CancelsEcho { get => Flag("speech.echo") ?? true; set { if (Keep("speech.echo", value)) SpeechChanged?.Invoke(); } }

    /// <summary>For the models. The user may still speak another language, and is then answered in it.</summary>
    public string Prompt => $"The user's default language is {(Language == "tr" ? "Turkish" : "English")}. Write to them in it, unless they speak or ask for another.";

    private string Pick(IAssistant a, string key, IReadOnlyList<Choice> choices)
    {
        var id = Text($"{a.Id}.{key}");
        return choices.Any(c => c.Id == id) ? id! : (choices.FirstOrDefault(c => c.IsAdvised) ?? choices[0]).Id;
    }

    private string? Text(string key) => kept[key] is JsonValue v && v.TryGetValue(out string? s) ? s : null;
    private double? Number(string key) => kept[key] is JsonValue v && v.TryGetValue(out double d) ? d : null;
    private bool? Flag(string key) => kept[key] is JsonValue v && v.TryGetValue(out bool b) ? b : null;

    private bool Keep(string key, JsonNode? value)
    {
        if (JsonNode.DeepEquals(kept[key], value)) return false;
        kept[key] = value;
        try { SafeFile.Write(file, kept.ToJsonString(new JsonSerializerOptions { WriteIndented = true })); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Log.Error("keeping the settings", error); }
        return true;
    }
}

internal static class SafeFile
{
    /// <summary>All of it or nothing: a PC that is switched off meanwhile must not leave half a file.</summary>
    public static void Write(string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var part = file + ".part";
        File.WriteAllText(part, text, LineProcess.Utf8);
        File.Move(part, file, true);
    }
}
