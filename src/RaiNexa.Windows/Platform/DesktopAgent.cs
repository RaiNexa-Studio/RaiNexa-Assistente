using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using RaiNexa.Core.Voice;
using RaiNexa.Windows.UI;

namespace RaiNexa.Windows.Platform;

/// <summary>The real screen, mouse and keyboard behind the agent. While the user moves the mouse it waits.</summary>
internal sealed class DesktopAgent(
    Capsule capsule,
    Pointer pointer,
    WordNotes notes,
    Func<VoiceAction, string, Task<bool>> confirm,
    Func<byte[], CancellationToken, Task<string>> transcribe,
    Func<bool> shortcutHeld) : IAgentEnvironment
{
    private const int MaxWidth = 1366;
    private const uint LeftDown = 0x2, LeftUp = 0x4, RightDown = 0x8, RightUp = 0x10, Wheel = 0x800;

    private Rectangle _bounds;
    private double _scale = 1;
    private byte[] _seen = [];
    private Point _cursor = Cursor.Position;

    [DllImport("user32.dll")]
    private static extern void mouse_event(uint flags, uint dx, uint dy, int data, UIntPtr extra);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr window);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr window, IntPtr dc);

    [DllImport("gdi32.dll")]
    private static extern int SetStretchBltMode(IntPtr dc, int mode);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool StretchBlt(IntPtr target, int x, int y, int width, int height, IntPtr source, int sx, int sy, int swidth, int sheight, uint operation);

    public async Task<ScreenShot> CaptureAsync(CancellationToken ct)
    {
        await GiveWayAsync(ct).ConfigureAwait(true);
        var window = ForegroundContext.Capture();
        _bounds = window is null ? Screen.PrimaryScreen!.Bounds : Screen.FromHandle(window.Window).Bounds;
        _scale = Math.Min(1.0, (double)MaxWidth / _bounds.Width);
        var width = (int)(_bounds.Width * _scale);
        var height = (int)(_bounds.Height * _scale);
        using var full = new Bitmap(_bounds.Width, _bounds.Height);
        using (var g = Graphics.FromImage(full)) g.CopyFromScreen(_bounds.Location, Point.Empty, _bounds.Size);
        _seen = Glance();
        using var small = new Bitmap(full, width, height);
        using var stream = new MemoryStream();
        small.Save(stream, ImageFormat.Jpeg);
        return new ScreenShot("data:image/jpeg;base64," + Convert.ToBase64String(stream.ToArray()), width, height, window?.AppName, window?.WindowTitle);
    }

    public async Task<ActionResult> ExecuteAsync(VoiceAction action, CancellationToken ct)
    {
        // A held talk key would turn clicks and typing into Ctrl+click and Ctrl+letter.
        while (shortcutHeld()) await Task.Delay(25, ct).ConfigureAwait(true);
        if (await GiveWayAsync(ct).ConfigureAwait(true)) return new ActionResult("not done: the user was using the mouse; look at the screen again");
        // The screen kept moving while the model was thinking: never click where something else is now.
        if (action.Kind is VoiceActionKind.ClickAt or VoiceActionKind.DoubleClickAt or VoiceActionKind.RightClickAt
            && VoiceControl.ParsePoint(action.Value) is { } target
            && ScreenWatch.TargetChanged(_seen, Glance(), target.X / (_bounds.Width * _scale), target.Y / (_bounds.Height * _scale)))
        {
            return new ActionResult("not clicked: the screen changed at that point after the screenshot; look again");
        }

        var ok = true;
        var before = Glance();
        switch (action.Kind)
        {
            case VoiceActionKind.ClickAt:
                Click(action.Value, LeftDown, LeftUp, 1);
                break;
            case VoiceActionKind.DoubleClickAt:
                Click(action.Value, LeftDown, LeftUp, 2);
                break;
            case VoiceActionKind.RightClickAt:
                Click(action.Value, RightDown, RightUp, 1);
                break;
            case VoiceActionKind.Scroll:
                MoveTo(action.Value);
                mouse_event(Wheel, 0, 0, action.Value.EndsWith("up", StringComparison.Ordinal) ? 480 : -480, KeyboardHook.InjectedMarker);
                break;
            case VoiceActionKind.Show:
                var (sx, sy) = VoiceControl.ParsePoint(action.Value)!.Value;
                pointer.ShowAt(new Point(_bounds.X + (int)(sx / _scale), _bounds.Y + (int)(sy / _scale)), string.Join(',', action.Value.Split(',').Skip(2)).Trim());
                return new ActionResult();
            case VoiceActionKind.ReadPage:
                var text = await ForegroundContext.PageTextAsync(TimeSpan.FromSeconds(4)).ConfigureAwait(true);
                return text is null
                    ? new ActionResult("this window does not expose its text; read the screenshot and scroll instead")
                    : new ActionResult(null, text);
            case VoiceActionKind.WaitChange:
                return await WaitForChangeAsync(int.Parse(action.Value, System.Globalization.CultureInfo.InvariantCulture), ct).ConfigureAwait(true);
            case VoiceActionKind.Listen:
                return await ListenAsync(int.Parse(action.Value, System.Globalization.CultureInfo.InvariantCulture), ct).ConfigureAwait(true);
            case VoiceActionKind.Note:
                try { await notes.AddAsync(action.Value, ct).ConfigureAwait(true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new ActionResult("the notes could not be saved: " + ex.Message); }
                break;
            default:
                try { ok = await ActionExecutor.RunOneAsync(action).ConfigureAwait(true); }
                catch (Exception ex) when (ex is not OutOfMemoryException) { return new ActionResult(ex.Message); }
                break;
        }

        if (action.Kind is not VoiceActionKind.Note) await SettleAsync(action.Kind, before, ct).ConfigureAwait(true);
        _cursor = Cursor.Position;
        return new ActionResult(ok ? null : "it did not work");
    }

    /// <summary>
    /// An order the user gave a moment ago, carried out without waiting for the AI. For orders that must be seen on
    /// screen, false means nothing happened there, and the agent takes over by looking.
    /// </summary>
    public static async Task<bool> RunInstantAsync(VoiceAction action)
    {
        var hands = new DesktopAgent(null!, null!, null!, null!, null!, null!);
        var window = ForegroundContext.Capture();
        hands._bounds = window is null ? Screen.PrimaryScreen!.Bounds : Screen.FromHandle(window.Window).Bounds;
        if (action.Kind == VoiceActionKind.Scroll)
        {
            mouse_event(Wheel, 0, 0, action.Value.EndsWith("up", StringComparison.Ordinal) ? 480 : -480, KeyboardHook.InjectedMarker);
            return true;
        }

        var before = hands.Glance();
        if (!await ActionExecutor.RunOneAsync(action, exact: true).ConfigureAwait(true)) return false;
        var limit = action.Kind switch { VoiceActionKind.OpenApp or VoiceActionKind.OpenUrl => 5000, VoiceActionKind.Click => 1200, _ => 0 };
        if (limit == 0) return true;
        for (var clock = System.Diagnostics.Stopwatch.StartNew(); clock.ElapsedMilliseconds < limit;)
        {
            await Task.Delay(50).ConfigureAwait(true);
            if (WindowActivation.Foreground != (window?.Window ?? IntPtr.Zero) || ScreenWatch.Difference(before, hands.Glance()) > 0.002) return true;
        }

        return false;
    }

    /// <summary>
    /// Watches the screen about ten times a second after an action. Returns as soon as it reacted and stopped
    /// moving, so fast pages cost nothing and slow ones are not photographed half loaded.
    /// </summary>
    private async Task SettleAsync(VoiceActionKind kind, byte[] before, CancellationToken ct)
    {
        var opening = kind is VoiceActionKind.OpenApp or VoiceActionKind.OpenUrl;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var reactionLimit = opening ? 6000 : 600;
        var limit = opening ? 10000 : 3000;
        var reacted = false;
        var stillSince = 0L;
        var last = before;
        while (clock.ElapsedMilliseconds < limit)
        {
            await Task.Delay(80, ct).ConfigureAwait(true);
            var now = Glance();
            if (ScreenWatch.Difference(last, now) > 0.004) stillSince = clock.ElapsedMilliseconds;
            reacted |= ScreenWatch.Difference(before, now) > (opening ? 0.05 : 0.002);
            last = now;
            var still = clock.ElapsedMilliseconds - stillSince;
            if (reacted ? still >= (opening ? 500 : 200) : clock.ElapsedMilliseconds >= reactionLimit) return;
        }
    }

    private async Task<ActionResult> WaitForChangeAsync(int seconds, CancellationToken ct)
    {
        var before = Glance();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (clock.Elapsed.TotalSeconds < seconds)
        {
            await Task.Delay(100, ct).ConfigureAwait(true);
            await GiveWayAsync(ct).ConfigureAwait(true);
            if (ScreenWatch.Difference(before, Glance()) <= 0.01) continue;
            await SettleAsync(VoiceActionKind.WaitChange, before, ct).ConfigureAwait(true);
            return new ActionResult(null, $"the screen changed after {clock.Elapsed.TotalSeconds:F0} s");
        }

        return new ActionResult(null, $"nothing changed on screen in {seconds} s");
    }

    /// <summary>A tiny grayscale copy of the monitor being used, shrunk by Windows itself so it is cheap to take often.</summary>
    private byte[] Glance() => Grey(ScreenWatch.Width, ScreenWatch.Height);

    public async Task<ScreenFrame?> LookAsync(bool planning, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (planning) _seen = Glance();
        var (width, height) = ((int)(_bounds.Width * _scale), (int)(_bounds.Height * _scale));
        return await Task.Run(() => new ScreenFrame(width, height, Grey(width, height)), ct).ConfigureAwait(true);
    }

    private byte[] Grey(int width, int height)
    {
        using var small = new Bitmap(width, height, PixelFormat.Format32bppRgb);
        using (var g = Graphics.FromImage(small))
        {
            var target = g.GetHdc();
            var screen = GetDC(IntPtr.Zero);
            try
            {
                _ = SetStretchBltMode(target, 4); // HALFTONE averages, so thin text still counts.
                StretchBlt(target, 0, 0, small.Width, small.Height, screen, _bounds.X, _bounds.Y, _bounds.Width, _bounds.Height, 0x00CC0020);
            }
            finally
            {
                _ = ReleaseDC(IntPtr.Zero, screen);
                g.ReleaseHdc(target);
            }
        }

        var data = small.LockBits(new Rectangle(0, 0, small.Width, small.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        var pixels = new int[small.Width * small.Height];
        Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
        small.UnlockBits(data);
        return Array.ConvertAll(pixels, p => (byte)((((p >> 16) & 255) * 3 + ((p >> 8) & 255) * 6 + (p & 255)) / 10));
    }

    private async Task<ActionResult> ListenAsync(int seconds, CancellationToken ct)
    {
        try
        {
            using var sound = SpeakerSound.TurnOn();
            if (sound is not null) Diary.Add("O som do PC estava mudo; liguei baixinho pra ouvir a aula.");
            var wav = await LoopbackRecorder.RecordAsync(TimeSpan.FromSeconds(seconds), ct).ConfigureAwait(true);
            _cursor = Cursor.Position; // Using the mouse while a lesson plays is fine.
            if (wav is null) return new ActionResult("no sound was playing; check that the video is running and not muted");
            var words = await transcribe(wav, ct).ConfigureAwait(true);
            return new ActionResult(null, words.Length != 0 ? words : "(there was sound, but no words in it)");
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidCastException or RaiNexa.Core.Services.TranscriptionException
                                       or RaiNexa.Core.Services.ProviderNetworkException or RaiNexa.Core.Services.ProviderTimeoutException)
        {
            _cursor = Cursor.Position;
            return new ActionResult("could not listen: " + ex.Message);
        }
    }

    public async Task<bool> ConfirmAsync(VoiceAction action, string why, CancellationToken ct)
    {
        var window = WindowActivation.Foreground;
        var ok = await confirm(action, why).ConfigureAwait(true);
        if (ok) WindowActivation.Activate(window);
        _cursor = Cursor.Position;
        return ok;
    }

    public void Report(int step, string text) => capsule.Step(text);

    /// <summary>When the user takes the mouse, waits until it has been still for a while, then goes on by itself.</summary>
    /// <returns>True when the user had it, so the last screenshot no longer counts.</returns>
    private async Task<bool> GiveWayAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var now = Cursor.Position;
        if (Math.Abs(now.X - _cursor.X) <= 40 && Math.Abs(now.Y - _cursor.Y) <= 40) return false;
        capsule.Step("O mouse é seu. Volto quando você soltar.");
        for (var still = System.Diagnostics.Stopwatch.StartNew(); still.ElapsedMilliseconds < 2500;)
        {
            await Task.Delay(100, ct).ConfigureAwait(true);
            if (Cursor.Position == now) continue;
            now = Cursor.Position;
            still.Restart();
        }

        _cursor = now;
        return true;
    }

    private void MoveTo(string value)
    {
        var (x, y) = VoiceControl.ParsePoint(value)!.Value;
        Cursor.Position = new Point(_bounds.X + (int)(x / _scale), _bounds.Y + (int)(y / _scale));
        _cursor = Cursor.Position;
    }

    private void Click(string value, uint down, uint up, int times)
    {
        MoveTo(value);
        // The face at the top must not catch a click meant for the page under it.
        capsule.ClickThrough = true;
        for (var i = 0; i < times; i++)
        {
            mouse_event(down, 0, 0, 0, KeyboardHook.InjectedMarker);
            mouse_event(up, 0, 0, 0, KeyboardHook.InjectedMarker);
        }

        if (!capsule.IsHandleCreated) return;
        capsule.BeginInvoke(async () =>
        {
            await Task.Delay(150).ConfigureAwait(true);
            capsule.ClickThrough = false;
        });
    }
}
