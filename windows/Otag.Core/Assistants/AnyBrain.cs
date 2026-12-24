namespace Otag;

/// <summary>The brain of whichever assistant is chosen. Starting over takes the one that is chosen by then.</summary>
public sealed class AnyBrain(Func<IAssistant> chosen, Func<IAssistant, Setup> setup) : IBrain
{
    private IBrain? inner;
    private IAssistant? owner;
    private IBrain Now => inner ?? throw new InvalidOperationException("no brain was started");

    public string Model { get => inner?.Model ?? ""; set { if (inner is not null) inner.Model = value; } }
    public string Effort { get => inner?.Effort ?? ""; set { if (inner is not null) inner.Effort = value; } }
    public string Timing => inner?.Timing ?? "";
    public string ToName => chosen().ToName;
    public string Explain(string error) => inner?.Explain(error) ?? error;
    public bool IsConnection(string error) => inner?.IsConnection(error) ?? false;

    /// <summary>True when it is another one than before, which has to be started and not started again.</summary>
    private bool Take()
    {
        var now = chosen();
        if (inner is not null && ReferenceEquals(owner, now)) return false;
        inner?.Dispose();
        (owner, inner) = (now, now.CreateBrain(setup(now)));
        return true;
    }

    public void Start() { Take(); Now.Start(); }

    public void Restart()
    {
        if (Take()) { Now.Start(); return; }
        var fresh = setup(owner!);
        (Now.Model, Now.Effort) = (fresh.Model, fresh.Effort);
        Now.Restart();
    }

    public void Stop() => inner?.Stop();
    public void Send(string text, byte[]? jpeg = null) => Now.Send(text, jpeg);
    public void Resend() => Now.Resend();
    public void Interrupt() => Now.Interrupt();
    public Reply Next(TimeSpan timeout) => Now.Next(timeout);
    public void Dispose() => inner?.Dispose();
}
