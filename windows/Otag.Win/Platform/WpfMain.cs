using System.Windows.Threading;

namespace Otag.Win;

/// <summary>The thread of the windows.</summary>
internal sealed class WpfMain(Dispatcher dispatcher) : IMain
{
    public DateTime Now => DateTime.Now;
    public void Post(Action action) => dispatcher.BeginInvoke(() => Guard.Run("the main thread", action));

    public T Ask<T>(Func<T> question) => dispatcher.CheckAccess() ? question() : dispatcher.Invoke(question);

    public IDisposable After(double seconds, Action action)
    {
        var timer = new DispatcherTimer(DispatcherPriority.Normal, dispatcher) { Interval = TimeSpan.FromSeconds(Math.Max(0, seconds)) };
        timer.Tick += (_, _) => { timer.Stop(); Guard.Run("a timer", action); };
        timer.Start();
        return new Ending(timer);
    }

    private sealed class Ending(DispatcherTimer timer) : IDisposable { public void Dispose() => timer.Stop(); }
}
