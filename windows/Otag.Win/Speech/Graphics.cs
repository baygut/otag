using Microsoft.Win32;

namespace Otag.Win;

/// <summary>Whether this PC has a graphics card that is worth using for speech.</summary>
internal static class Graphics
{
    /// <summary>The memory of the largest card, in gigabytes, as Windows notes it for each display driver.</summary>
    public static double Memory => Guard.Get("asking for the graphics card", 0.0, () =>
    {
        using var all = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
        double most = 0;
        foreach (var name in all?.GetSubKeyNames() ?? [])
        {
            if (name.Length != 4 || !name.All(char.IsAsciiDigit)) continue;
            using var card = all!.OpenSubKey(name);
            if (card?.GetValue("HardwareInformation.qwMemorySize") is long bytes) most = Math.Max(most, bytes / 1e9);
        }
        return most;
    });

    public static SpeechModel Advised => Memory >= 3 ? SpeechModel.Turbo : SpeechModel.Small;
}
