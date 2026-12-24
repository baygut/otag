using System.Text.Json;

namespace Otag.Tests;

public class StoreTests
{
    private readonly ManualMain main = new();

    [Fact]
    public void ReadsTheMemoryOfTheMacAppAndWritesTheSameShape()
    {
        var folder = Here.Folder();
        var fixture = Path.Combine(AppContext.BaseDirectory, "Fixtures", "mac-memory.json");
        File.Copy(fixture, Path.Combine(folder, "memory.json"));
        var store = new Store(folder, main);
        Assert.Equal("Işığı aç / \"şimdi\"", store.Turns[0].User);
        Assert.Equal(new DateTime(2026, 9, 21, 14, 13, 20, 250, DateTimeKind.Utc), store.Turns[0].At.ToUniversalTime());
        Assert.True(store.Turns[1].Asked);
        Assert.Null(store.Turns[1].App);
        Assert.Equal(12.5, store.Jobs[0].Seconds);
        Assert.Equal("ekip", store.Facts[0].Name);

        store.WriteNow();
        var before = JsonDocument.Parse(File.ReadAllText(fixture)).RootElement;
        var after = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "memory.json"))).RootElement;
        Assert.True(JsonElement.DeepEquals(before, after), after.ToString());
    }

    [Fact]
    public void AMemoryThatCannotBeReadIsKept()
    {
        var folder = Here.Folder();
        File.WriteAllText(Path.Combine(folder, "memory.json"), "{ broken");
        Assert.Empty(new Store(folder, main).Turns);
        Assert.Single(Directory.GetFiles(folder, "memory-unreadable-*"));
    }

    [Fact]
    public void TheSameNameReplacesWhatItMeant()
    {
        var store = new Store(Here.Folder(), main);
        store.Remember("Master Session", "eski");
        store.Remember("  master session ", "yeni");
        store.Remember("IŞIK", "a");
        store.Remember("ışık", "b");
        Assert.Equal(["b", "yeni"], store.Facts.Select(f => f.Meaning));
        Assert.Contains("- master session: yeni", store.Known);
        store.Forget("MASTER SESSION");
        Assert.Single(store.Facts);
    }

    [Fact]
    public void AnsweredQuestionsAreNotAskedAgain()
    {
        var store = new Store(Here.Folder(), main);
        store.Add("ekibe yaz", "Hangi kanal?", asked: true);
        main.Pass(20);
        store.Add("genel kanal", "Yazdım");
        Assert.Contains("You asked: Hangi kanal? They said: genel kanal", store.Known);
        Assert.Contains("User: genel kanal\nYou: Yazdım", store.Earlier);
    }

    [Fact]
    public void ALookedUpAnswerTakesThePlaceOfIAmLooking()
    {
        var store = new Store(Here.Folder(), main);
        store.Add("kargo nerede", "Bakıyorum");
        store.Answer("kargo nerede", "Yarın gelecek", ["Mail okuyor"]);
        Assert.Equal("Yarın gelecek", Assert.Single(store.Turns).Otag);
    }

    [Fact]
    public void DrawingsAreFiles()
    {
        var store = new Store(Here.Folder(), main);
        store.Save("Yılbaşı ağacı", "", [1, 2, 3]);
        store.Save("Not", "metin");
        Assert.Equal([1, 2, 3], store.Drawing("yilbasi")!.Value.Png);
        var item = store.Kept.Single(k => k.Picture is not null);
        store.Remove(item);
        Assert.False(File.Exists(store.PathOf(item.Picture!)));
        Assert.Null(store.Drawing(""));
    }

    [Fact]
    public void SettingsAreKeptAndUnknownOnesFallBack()
    {
        var folder = Here.Folder();
        var claude = new Claude.ClaudeCode(folder);
        var settings = new Settings(folder) { Language = "tr", Orb = 500 };
        Assert.Equal(Settings.LargestOrb, settings.Orb);
        Assert.Equal("sonnet", settings.Model(claude));
        var changes = 0;
        settings.ModelChanged += () => changes++;
        settings.SetModel(claude, "opus");
        settings.SetModel(claude, "opus");
        Assert.Equal(1, changes);
        Assert.Equal("opus", new Settings(folder).Model(claude));
        Assert.Equal("low", new Settings(folder).JobEffort(claude));
        File.WriteAllText(Path.Combine(folder, "settings.json"), """{"claude.model":"gone","orb.size":"big","language":"xx"}""");
        Assert.Equal("sonnet", new Settings(folder).Model(claude));
        Assert.Equal(60, new Settings(folder).Orb);
        Texts.Language = "en";
    }
}
