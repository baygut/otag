namespace Otag.Win;

/// <summary>
/// Everything the Start menu can open, classic programs and Store apps alike, from the folder Windows itself keeps
/// for it ("shell:AppsFolder").
/// </summary>
internal sealed class AppList : IAppList
{
    private volatile Dictionary<string, string> apps = [];
    private DateTime read = DateTime.MinValue;
    private readonly Lock gate = new();

    public IReadOnlyCollection<string> Names { get { Refresh(); return apps.Keys; } }

    public string? IdOf(string name) => apps.TryGetValue(name, out var id) ? id : null;

    /// <summary>New apps are noticed within some minutes. The first reading takes a moment, so it is done at the start.</summary>
    public void Refresh()
    {
        lock (gate)
        {
            if (DateTime.UtcNow - read < TimeSpan.FromMinutes(apps.Count == 0 ? 0.5 : 10)) return;
            read = DateTime.UtcNow;
        }
        // The shell's objects want a thread of the old kind.
        var thread = new Thread(() => Guard.Run("reading the list of apps", () =>
        {
            var type = Type.GetTypeFromProgID("Shell.Application") ?? throw new InvalidOperationException("no shell");
            dynamic shell = Activator.CreateInstance(type)!;
            List<(string, string)> found = [];
            foreach (var item in shell.NameSpace("shell:AppsFolder").Items()) found.Add(((string)item.Name ?? "", (string)item.Path ?? ""));
            apps = AppAliases.Index(found);
            Log.Write($"{found.Count} apps in the Start menu");
        })) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if (apps.Count == 0) thread.Join(6000);
    }
}
