using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Otag;

/// <summary>
/// What Otag remembers between runs: the conversation, finished jobs, saved things and facts. The file has the same
/// shape as the Mac app's, so one can read the other's. Main thread.
/// </summary>
public sealed class Store
{
    public sealed record Turn(Guid Id, DateTime At, string User, string Otag, bool Asked = false, string? App = null, List<string>? Steps = null);
    public sealed record Saved(Guid Id, DateTime At, string Title, string Text, string? Picture = null);
    public sealed record OldJob(Guid Id, DateTime At, string Title, string Text, bool Ok, double? Seconds = null, List<string>? Steps = null, string? Instructions = null);
    /// <summary>Something that stays true: what the user calls a place, a person or a habit, and what they mean by it.</summary>
    public sealed record Fact(Guid Id, DateTime At, string Name, string Meaning);
    internal sealed record Whole(List<Turn>? Turns, List<Saved>? Saved, List<OldJob>? Jobs, List<Fact>? Facts);

    public List<Turn> Turns { get; private set; } = [];
    public List<Saved> Kept { get; private set; } = [];
    public List<OldJob> Jobs { get; private set; } = [];
    public List<Fact> Facts { get; private set; } = [];
    public event Action? Changed;

    public string Folder { get; }
    private readonly IMain main;
    private string File => Path.Combine(Folder, "memory.json");
    private IDisposable? writing;
    private volatile string known = "";

    /// <summary>The facts in the form the models read. Read from any thread.</summary>
    public string Known => known;

    internal static readonly JsonSerializerOptions Shape = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new AppleDate(), new AppleId() },
    };

    public Store(string folder, IMain main)
    {
        (Folder, this.main) = (folder, main);
        Directory.CreateDirectory(Path.Combine(folder, "Pictures"));
        if (System.IO.File.Exists(File))
        {
            try
            {
                var old = JsonSerializer.Deserialize<Whole>(System.IO.File.ReadAllText(File), Shape) ?? throw new JsonException("empty");
                (Turns, Kept, Jobs, Facts) = (old.Turns ?? [], old.Saved ?? [], old.Jobs ?? [], old.Facts ?? []);
            }
            catch (Exception error) when (error is JsonException or FormatException)
            {
                // Never write over a memory that could not be read.
                Log.Error("reading the memory", error);
                System.IO.File.Move(File, Path.Combine(folder, $"memory-unreadable-{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}.json"), true);
            }
        }
        Tell();
    }

    public void Add(string user, string otag, bool asked = false, string? app = null, IReadOnlyList<string>? steps = null)
    {
        Turns.Add(new(Guid.NewGuid(), main.Now, user, otag, asked, app, steps is null ? null : [.. steps]));
        if (Turns.Count > 300) Turns.RemoveRange(0, Turns.Count - 300);
        Tell();
        Write();
    }

    /// <summary>Puts an answer that came later in the place of "I am looking".</summary>
    public void Answer(string words, string text, IReadOnlyList<string> steps)
    {
        var i = Turns.FindLastIndex(t => t.User == words);
        if (i >= 0) Turns[i] = Turns[i] with { Otag = text, Asked = false, App = null, Steps = [.. steps] };
        else Turns.Add(new(Guid.NewGuid(), main.Now, words, text, Steps: [.. steps]));
        Write();
    }

    public void Add(Job job, bool ok)
    {
        Jobs.Insert(0, new(Guid.NewGuid(), main.Now, job.Title, job.Text, ok, job.Ended is { } end ? (end - job.Started).TotalSeconds : null, [.. job.Trail], job.Instructions));
        if (Jobs.Count > 60) Jobs.RemoveRange(60, Jobs.Count - 60);
        Write();
    }

    public void Save(string title, string text, byte[]? png = null)
    {
        var id = Guid.NewGuid();
        string? picture = null;
        if (png is not null)
        {
            picture = $"Pictures/{id.ToString().ToUpperInvariant()}.png";
            System.IO.File.WriteAllBytes(PathOf(picture), png);
        }
        Kept.Insert(0, new(id, main.Now, title, text, picture));
        Write();
    }

    public void Remove(Saved item)
    {
        if (item.Picture is { } picture) try { System.IO.File.Delete(PathOf(picture)); } catch (IOException error) { Log.Error("deleting a picture", error); }
        Kept.RemoveAll(s => s.Id == item.Id);
        Write();
    }

    public string PathOf(string picture) => Path.Combine(Folder, picture.Replace('/', Path.DirectorySeparatorChar));

    public void ForgetConversation() { Turns = []; Jobs = []; Tell(); Write(); }

    // MARK: What stays true

    /// <summary>The same name said again replaces what it meant.</summary>
    public void Remember(string name, string meaning, Guid? id = null)
    {
        (name, meaning) = (name.Trim().Cut(80), meaning.Trim().Cut(400));
        if (name.Length == 0 || meaning.Length == 0) return;
        Facts.RemoveAll(f => f.Id == id || Turkish.Bare(f.Name) == Turkish.Bare(name));
        Facts.Insert(0, new(Guid.NewGuid(), main.Now, name, meaning));
        if (Facts.Count > 200) Facts.RemoveRange(200, Facts.Count - 200);
        Tell();
        Write();
    }

    public void Forget(string name)
    {
        Facts.RemoveAll(f => Turkish.Bare(f.Name) == Turkish.Bare(name));
        Tell();
        Write();
    }

    /// <summary>A saved drawing by its name, or else the newest one.</summary>
    public (string Title, byte[] Png)? Drawing(string title)
    {
        var all = Kept.Where(s => s.Picture is not null).ToList();
        var one = (title.Length == 0 ? null : all.FirstOrDefault(s => Turkish.Bare(s.Title).Contains(Turkish.Bare(title)))) ?? all.FirstOrDefault();
        if (one is null) return null;
        try { return (one.Title, System.IO.File.ReadAllBytes(PathOf(one.Picture!))); } catch (IOException) { return null; }
    }

    /// <summary>Questions it already asked, with the answers, so that it need not ask again.</summary>
    private IEnumerable<string> Answered => Turns.Zip(Turns.Skip(1))
        .Where(p => p.First.Asked && (p.Second.At - p.First.At).TotalSeconds < 180).TakeLast(15)
        .Select(p => $"- You asked: {p.First.Otag.Cut(160)} They said: {p.Second.User.Cut(200)}");

    /// <summary>Hands the knowledge to the models, which read it when they start.</summary>
    private void Tell()
    {
        var text = "";
        if (Facts.Count > 0) text += "\n\nWhat you know about this user. Act on it and never ask for it:\n" + string.Join('\n', Facts.Select(f => $"- {f.Name}: {f.Meaning}"));
        if (Answered.ToList() is { Count: > 0 } old) text += "\n\nThings you asked before and what they said. Do not ask the same again:\n" + string.Join('\n', old);
        known = text;
    }

    /// <summary>What the model should know from before, so that a new start goes on from there.</summary>
    public string Earlier
    {
        get
        {
            var recent = string.Join('\n', Turns.TakeLast(12).Select(t => $"User: {t.User.Cut(300)}\nYou: {t.Otag.Cut(300)}"));
            var saved = Kept.Count == 0 ? "" : "Saved in Otag:\n" + string.Join('\n', Kept.Take(25).Select(s => $"- {s.Title}: {s.Text.Cut(120)}"));
            return string.Join('\n', new[] { recent, saved }.Where(s => s.Length > 0));
        }
    }

    private void Write()
    {
        Changed?.Invoke();
        writing?.Dispose();
        writing = main.After(0.5, WriteNow);
    }

    public void WriteNow()
    {
        writing?.Dispose();
        writing = null;
        try { SafeFile.Write(File, JsonSerializer.Serialize(new Whole(Turns, Kept, Jobs, Facts), Shape)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Log.Error("writing the memory", error); }
    }

    /// <summary>The Mac app writes a date as seconds since the start of 2001, in UTC.</summary>
    private sealed class AppleDate : JsonConverter<DateTime>
    {
        private static readonly DateTime Start = new(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        public override DateTime Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => Start.AddSeconds(reader.GetDouble()).ToLocalTime();
        public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options) => writer.WriteNumberValue((value.ToUniversalTime() - Start).TotalSeconds);
    }

    private sealed class AppleId : JsonConverter<Guid>
    {
        public override Guid Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => Guid.Parse(reader.GetString()!);
        public override void Write(Utf8JsonWriter writer, Guid value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString().ToUpperInvariant());
    }
}
