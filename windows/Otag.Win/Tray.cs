using Forms = System.Windows.Forms;
using static Otag.Texts;

namespace Otag.Win;

/// <summary>The icon next to the clock: pause, the window, and the only way to quit.</summary>
internal sealed class Tray : IDisposable
{
    private readonly Forms.NotifyIcon icon;
    private readonly Action open, toggle, type, quit;
    private bool isMuted = true;

    public Tray(Action open, Action toggle, Action type, Action quit)
    {
        (this.open, this.toggle, this.type, this.quit) = (open, toggle, type, quit);
        icon = new Forms.NotifyIcon { Icon = Picture() ?? System.Drawing.SystemIcons.Application, Visible = true };
        icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Guard.Run("the tray", open); };
        Build();
    }

    /// <summary>The way to quit must be there also when its picture cannot be read.</summary>
    internal static System.Drawing.Icon? Picture()
    {
        try
        {
            using var stream = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Otag;component/Assets/Otag.ico")).Stream;
            return new(stream, Forms.SystemInformation.SmallIconSize);
        }
        catch (Exception error) { Log.Error("reading the picture for the tray", error); return null; }
    }

    public void Show(bool muted) { isMuted = muted; Build(); }

    /// <summary>Also when the language has changed.</summary>
    public void Build()
    {
        var menu = new Forms.ContextMenuStrip();
        void Item(string text, Action action, string keys = "") => menu.Items.Add(new Forms.ToolStripMenuItem(text, null, (_, _) => Guard.Run("the tray", action)) { ShortcutKeyDisplayString = keys });
        Item(L("Otag'ı aç", "Open Otag"), open);
        Item(L("Yazarak sor", "Ask by typing"), type, "Ctrl+Alt+Space");
        menu.Items.Add(new Forms.ToolStripSeparator());
        Item(isMuted ? L("Dinlemeye başla", "Start listening") : L("Dinlemeyi duraklat", "Pause listening"), toggle);
        menu.Items.Add(new Forms.ToolStripSeparator());
        Item(L("Otag'dan çık", "Quit Otag"), quit);
        var old = icon.ContextMenuStrip;
        icon.ContextMenuStrip = menu;
        // This may come from a click on the old menu itself.
        if (old is not null) System.Windows.Application.Current.Dispatcher.BeginInvoke(old.Dispose);
        icon.Text = isMuted ? L("Otag dinlemiyor", "Otag is not listening") : L("Otag dinliyor", "Otag is listening");
    }

    public void Dispose() { icon.Visible = false; icon.Dispose(); }
}
