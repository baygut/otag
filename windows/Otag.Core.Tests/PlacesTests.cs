namespace Otag.Tests;

public class PlacesTests
{
    [Theory]
    [InlineData("ctrl+t", "11", 0x54)]
    [InlineData("Ctrl+Shift+Esc", "11 10", 0x1B)]
    [InlineData("alt+F4", "12", 0x73)]
    [InlineData("return", "", 0x0D)]
    [InlineData("cmd+c", "11", 0x43)]
    [InlineData("win", "", 0x5B)]
    [InlineData("win+shift+s", "5B 10", 0x53)]
    [InlineData("ctrl+I", "11", 0x49)] // Not ı, also on a Turkish PC.
    [InlineData("page down", "", 0x22)]
    [InlineData("f12", "", 0x7B)]
    [InlineData("0", "", 0x30)]
    public void KeysAreFound(string keys, string held, int key)
    {
        var stroke = KeyStroke.Parse(keys)!;
        Assert.Equal(held, string.Join(' ', stroke.Held.Select(h => h.ToString("X2"))));
        Assert.Equal(key, stroke.Key);
    }

    [Fact]
    public void SignsDependOnTheKeyboard()
    {
        Assert.Equal('/', KeyStroke.Parse("ctrl+/")!.Sign);
        Assert.Equal('+', KeyStroke.Parse("ctrl++")!.Sign);
        Assert.Equal([KeyStroke.Ctrl], KeyStroke.Parse("ctrl++")!.Held);
        foreach (var bad in (string[])["", "ctrl+hello", "f99", "t+ctrl+x"]) Assert.Null(KeyStroke.Parse(bad));
    }

    private static readonly Box[] Screens = [new(0, 0, 1920, 1032), new(1920, 100, 1280, 700)];

    [Theory]
    [InlineData("left", 0, 0, 960, 1032)]
    [InlineData("right", 960, 0, 960, 1032)]
    [InlineData("bottom", 0, 516, 1920, 516)]
    [InlineData("full", 0, 0, 1920, 1032)]
    [InlineData("nextscreen", 1960, 140, 800, 600)]
    [InlineData("restore", 5, 6, 7, 8)]
    public void WindowsGoToTheirPlace(string how, double x, double y, double w, double h) =>
        Assert.Equal((new Box(x, y, w, h), null), WindowPlaces.Find(how, new(200, 200, 800, 600), new(5, 6, 7, 8), Screens));

    [Fact]
    public void WindowsStayOnTheirScreen()
    {
        var now = new Box(1900, 90, 1280, 700);
        Assert.Equal(new Box(1920, 100, 640, 700), WindowPlaces.Find("left", now, null, Screens).Place);
        Assert.Equal(Screens[1], WindowPlaces.Find("bigger", Screens[1], null, Screens).Place);
        Assert.Equal("there is only one screen", WindowPlaces.Find("nextscreen", now, null, Screens[..1]).Problem);
        Assert.Equal("there is no earlier size to go back to", WindowPlaces.Find("restore", now, null, Screens).Problem);
        Assert.Equal("unknown window command sideways", WindowPlaces.Find("sideways", now, null, Screens).Problem);
    }

    [Fact]
    public void EveryPixelIsHitExactly()
    {
        foreach (var (origin, size) in ((int, int)[])[(0, 1920), (-1280, 3200), (0, 3840), (-7, 1367), (0, 7680)])
            for (var x = origin; x < origin + size; x++) Assert.Equal(x, (int)((long)MousePlaces.Normal(x, origin, size) * size / 65536) + origin);
    }

    [Fact]
    public void AppsHaveTheirNamesInBothLanguages()
    {
        var apps = AppAliases.Index([("Not Defteri", "Microsoft.WindowsNotepad_8wekyb3d8bbwe!App"), ("Google Chrome", "Chrome"), ("Uninstall Foo", "x"), ("Foo on the web", "https://foo.example"), ("Outlook", @"{x}\OUTLOOK.EXE"),
            ("Outlook (new)", "Microsoft.OutlookForWindows_8wekyb3d8bbwe!Microsoft.OutlookforWindows")]);
        Assert.Equal("Microsoft.WindowsNotepad_8wekyb3d8bbwe!App", apps["Notepad"]);
        Assert.Equal(@"{x}\OUTLOOK.EXE", apps["Outlook"]);
        Assert.DoesNotContain("Uninstall Foo", apps.Keys);
        Assert.DoesNotContain("Foo on the web", apps.Keys);
    }

    [Theory]
    [InlineData("Google Chrome", "Chrome", "Google Chrome", @"C:\Program Files\Google\Chrome\Application\chrome.exe", "", true)]
    [InlineData("Excel", @"{6D8}\Microsoft Office\root\Office16\EXCEL.EXE", "Microsoft Excel", @"C:\Program Files\Microsoft Office\root\Office16\EXCEL.EXE", "", true)]
    [InlineData("Microsoft Teams", "MSTeams_8wekyb3d8bbwe!MSTeams", "Microsoft Teams", @"C:\Program Files\WindowsApps\MSTeams\ms-teams.exe", "MSTeams_8wekyb3d8bbwe!MSTeams", true)]
    [InlineData("Not Defteri", "Microsoft.WindowsNotepad_8wekyb3d8bbwe!App", "Notepad.exe", @"C:\x\Notepad.exe", "Microsoft.WindowsNotepad_8wekyb3d8bbwe!App", true)]
    [InlineData("Word", "x", "Microsoft Excel", @"C:\x\EXCEL.EXE", "", false)]
    [InlineData("Google Chrome", "Chrome", "Microsoft Edge", @"C:\x\msedge.exe", "", false)]
    public void ProgramsAreMatchedToApps(string name, string id, string description, string file, string modelId, bool isIt) => Assert.Equal(isIt, AppMatch.Is(name, id, description, file, modelId));

    [Fact]
    public void DesktopsAreCounted()
    {
        byte[] a = [.. Enumerable.Repeat((byte)1, 16)], b = [.. Enumerable.Repeat((byte)2, 16)];
        Assert.Equal((2, 1), DesktopSteps.Read([.. a, .. b], b));
        Assert.Equal((0, -1), DesktopSteps.Read(null, a));
    }

    [Fact]
    public void DropsAreJoinedWhileTheyAreClose()
    {
        Assert.NotNull(Goo.Neck(new(0, 0), 30, new(50, 0), 15, 120));
        Assert.Null(Goo.Neck(new(0, 0), 30, new(200, 0), 15, 120));
        Assert.Null(Goo.Neck(new(0, 0), 30, new(5, 0), 15, 120));
        var neck = Goo.Neck(new(0, 0), 30, new(50, 0), 15, 120)!.Value;
        Assert.InRange(neck.A.To(new(0, 0)), 29.9, 30.1);
        Assert.InRange(neck.B.To(new(50, 0)), 14.9, 15.1);
    }
}
