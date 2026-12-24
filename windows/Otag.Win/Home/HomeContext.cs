namespace Otag.Win;

/// <summary>What the main window needs from the app.</summary>
internal sealed class HomeContext
{
    public required IReadOnlyList<IAssistant> Assistants { get; init; }
    public required Func<IAssistant> Chosen { get; init; }
    public IAssistant Assistant => Chosen();
    /// <summary>What keeps it from working, if anything.</summary>
    public required Func<string?> Trouble { get; init; }
    public required Conversation Talk { get; init; }
    public required SpeechControl Speech { get; init; }
    /// <summary>Lets the models read what is known again.</summary>
    public required Action Renew { get; init; }
    /// <summary>Puts a drawing on its sheet of paper.</summary>
    public required Func<byte[], byte[]?> Paper { get; init; }
    public Settings Settings => Talk.Settings;
    public Store Store => Talk.Store;
    public Jobs Jobs => Talk.Jobs;
    public HudState Hud => Talk.Hud;
    /// <summary>The services, asked for once and then on request.</summary>
    public IReadOnlyList<Service> Services { get; private set; } = [];
    private IAssistant? servicesOf;
    public bool IsAsking { get; private set; }
    public event Action? ServicesChanged;

    public void AskForServices()
    {
        if (IsAsking) return;
        IsAsking = true;
        ServicesChanged?.Invoke();
        Guard.Later("asking for services", async () =>
        {
            var asked = Assistant;
            if (!ReferenceEquals(asked, servicesOf)) (servicesOf, Services) = (asked, []);
            try
            {
                var found = await asked.ServicesAsync();
                if (found.Count > 0 && ReferenceEquals(asked, Assistant)) Services = found;
            }
            finally { IsAsking = false; ServicesChanged?.Invoke(); }
            // The other one was chosen meanwhile.
            if (!ReferenceEquals(asked, Assistant)) AskForServices();
        });
    }

    public void Open(string title, string text) => Hud.Show(new Card(Card.Kinds.Text, title, text));
}
