using global::Windows.Media.Control;

namespace Otag.Win;

/// <summary>
/// Pauses or resumes what Windows shows as playing, also in a background tab. Unlike the keyboard's media key this
/// tells pause from play, so asking twice is harmless.
/// </summary>
internal static class Media
{
    private static readonly HashSet<string> pausedHere = [];

    public static string? Set(bool play)
    {
        var task = SetAsync(play);
        return task.Wait(TimeSpan.FromSeconds(4)) ? task.Result : "the player did not answer";
    }

    private static async Task<string?> SetAsync(bool play)
    {
        var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        var sessions = manager.GetSessions().ToList();
        static bool Is(GlobalSystemMediaTransportControlsSession s, GlobalSystemMediaTransportControlsSessionPlaybackStatus status) => s.GetPlaybackInfo()?.PlaybackStatus == status;
        if (!play)
        {
            var playing = sessions.Where(s => Is(s, GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)).ToList();
            if (playing.Count == 0) return "nothing is playing";
            pausedHere.Clear();
            var isDone = false;
            foreach (var session in playing) if (await session.TryPauseAsync()) { isDone = true; pausedHere.Add(session.SourceAppUserModelId); }
            return isDone ? null : "the player does not let itself be paused";
        }
        // What was paused here goes on; otherwise what Windows holds for the current one.
        var paused = sessions.Where(s => !Is(s, GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)).ToList();
        var next = paused.FirstOrDefault(s => pausedHere.Contains(s.SourceAppUserModelId)) ?? manager.GetCurrentSession() ?? paused.FirstOrDefault();
        if (next is null) return "there is nothing to play";
        return await next.TryPlayAsync() ? null : "the player does not let itself be started";
    }
}
