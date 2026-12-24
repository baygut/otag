namespace Otag;

public enum MarkKind { Highlight, Underline, Circle, Arrow }

/// <summary>A pen for the screen. Called on the main thread.</summary>
public interface IInk
{
    bool IsShowing { get; }
    bool HasArt { get; }
    void Mark(MarkKind kind, Box around, string label, double seconds = 15);
    /// <summary>Opens a square sheet, 1000 by 1000 from the top left, somewhere on the screen or over a control.</summary>
    void Open(string place, string size, Box? over);
    /// <summary>False when the path cannot be read.</summary>
    bool Pen(string path, uint color, double width, bool shade);
    void Letters(string text, double x, double y, double size, uint color);
    void Clear();
    void ClearMarks();
    /// <summary>The drawing on the screen with a clear background, as PNG.</summary>
    byte[]? Picture();
    /// <summary>A drawing on its sheet of paper, for places where a clear background would swallow the lines.</summary>
    byte[]? OnPaper(byte[] png);
}

/// <summary>A look through the camera: a picture, or why there is none.</summary>
public sealed record CameraLook(byte[]? Jpeg, bool IsCancelled, string Problem)
{
    public static CameraLook Of(byte[] jpeg) => new(jpeg, false, "");
    public static readonly CameraLook Cancelled = new(null, true, "");
    public static CameraLook Failed(string why) => new(null, false, why);
}

/// <summary>What the agent asks of the rest of the app. Called on the agent's thread.</summary>
public interface IAgentHost
{
    /// <summary>What it is doing now, in the user's words.</summary>
    void Step(string words);
    /// <summary>The state of the background jobs, for questions about them.</summary>
    string JobsNow { get; }
    void BeginJob(string title, string instructions, bool lookup);
    void TellJob(int id, string text);
    void StopJob(int id);
    void ShowJobs(bool on);
    void ShowCard(Card card);
    void CloseCards();
    void Save(string title, string text);
    void SaveDrawing(string title);
    void Remember(string name, string meaning);
    void Forget(string name);
    void ShowHome();
    void Glide(GlideWords.Request request, Box place);
    /// <summary>The drawing on the screen, or a saved one, as a picture on paper.</summary>
    (string Title, byte[] Png)? Drawing(string title);
    /// <summary>Writes a picture into the Downloads folder. Null when it went well.</summary>
    string? Export(string title, byte[] png);
    /// <summary>The next good look through the camera. Waits for it; the camera stays open.</summary>
    CameraLook Look(string hint);
    void CloseCamera();
    /// <summary>Draws on the main thread and waits for the answer.</summary>
    T Draw<T>(Func<IInk, T> action);
}
