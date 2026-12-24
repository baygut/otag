namespace Otag.Tests;

public class CameraTests
{
    private static CameraFrame Frame(int seed, int contrast = 200)
    {
        // Blocks of light and dark, as sharp as printed text.
        var light = new byte[640 * 360];
        var random = new Random(seed);
        for (var y = 0; y < 360; y += 6) for (var x = 0; x < 640; x += 3) { var v = (byte)(random.Next(2) * contrast); for (var dy = 0; dy < 6; dy++) for (var dx = 0; dx < 3 && x + dx < 640; dx++) light[(y + dy) * 640 + x + dx] = v; }
        return new(light, 640, 360, 640, () => [(byte)seed]);
    }

    private static CameraFrame Plain(byte value) => new([.. Enumerable.Repeat(value, 640 * 360)], 640, 360, 640, () => [value]);

    private static double? FirstLook(CameraWatch watch, Func<double, CameraFrame> what, double from, double to)
    {
        for (var t = from; t < to; t += 0.05) if (watch.Look(what(t), t)) return t;
        return null;
    }

    [Fact]
    public void LooksWhenTextIsHeldStill()
    {
        var watch = new CameraWatch();
        watch.Open(0);
        watch.Letters = 60;
        watch.Want(0, false);
        // Nothing to see while the hand moves, then a page held still from the third second on.
        var at = FirstLook(watch, t => t < 3 ? Plain((byte)(t * 20 % 2 < 1 ? 30 : 220)) : Frame(1), 0, 10);
        Assert.InRange(at!.Value, 3.3, 3.6);
        // Not again without being asked, and not the same picture again at once.
        Assert.Null(FirstLook(watch, _ => Frame(1), at.Value + 0.05, at.Value + 3));
        watch.Want(at.Value + 3, false);
        Assert.InRange(FirstLook(watch, _ => Frame(1), at.Value + 3, at.Value + 15)!.Value, at.Value + 9.9, at.Value + 10.2);
    }

    [Fact]
    public void AThingWithoutTextHasToStayLonger()
    {
        var watch = new CameraWatch();
        watch.Open(0);
        watch.Want(0, false);
        Assert.InRange(FirstLook(watch, _ => Frame(2), 0, 10)!.Value, 1.5, 1.8);
    }

    [Fact]
    public void NewThingsAreLookedAtSoon()
    {
        var watch = new CameraWatch();
        watch.Open(0);
        watch.Letters = 60;
        watch.Want(0, false);
        FirstLook(watch, _ => Frame(1), 0, 5);
        watch.Want(5, true);
        Assert.InRange(FirstLook(watch, _ => Frame(3), 5, 9)!.Value, 5.3, 6.5);
    }

    private readonly ManualMain main = new();
    private readonly FakeCamera device = new();

    [Fact]
    public void OpensEarlyAndClosesWhenItWasSomethingElse()
    {
        var camera = new CameraControl(main, device);
        camera.GetReady();
        Assert.True(camera.IsOpen && camera.IsAhead);
        camera.Close();
        Assert.False(camera.IsOpen);
        Assert.Equal(1, device.Stops);
        camera.GetReady();
        main.Pass(7);
        Assert.False(camera.IsOpen);
    }

    [Fact]
    public void GivesOnePictureForEachLook()
    {
        var camera = new CameraControl(main, device);
        List<CameraLook> looks = [];
        camera.Look("", looks.Add);
        Here.Until(() => { device.Frames!(Frame(1)); Thread.Sleep(20); return looks.Count == 1; }, "a look");
        Assert.True(camera.IsOpen && camera.IsReading);
        camera.Look("Biraz yaklaştır", looks.Add);
        Assert.Equal("Biraz yaklaştır", camera.Note);
        Assert.False(camera.IsReading);
        camera.Cancel();
        Assert.True(looks[1].IsCancelled);
        Assert.False(camera.IsOpen);
    }

    [Fact]
    public void AUserWhoClosesItWhileItReadsIsNotAskedAgain()
    {
        var camera = new CameraControl(main, device);
        List<CameraLook> looks = [];
        camera.Look("", looks.Add);
        Here.Until(() => { device.Frames!(Frame(1)); Thread.Sleep(20); return looks.Count == 1; }, "a look");
        camera.Cancel();
        camera.Look("yaklaştır", looks.Add);
        Assert.True(looks[1].IsCancelled);
        Assert.Equal(1, device.Starts);
    }

    [Fact]
    public void AMissingCameraIsSaid()
    {
        device.Problem = "Kamera yok";
        CameraLook? look = null;
        new CameraControl(main, device).Look("", l => look = l);
        Assert.Equal("Kamera yok", look!.Problem);
    }
}
