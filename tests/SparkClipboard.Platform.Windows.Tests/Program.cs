using SparkClipboard.Core.Clipboard;
using SparkClipboard.Core.Ports;
using SparkClipboard.Platform.Windows.Clipboard;
using SparkClipboard.Platform.Windows.Hotkeys;
using SparkClipboard.Platform.Windows.SourceApplications;
using SparkClipboard.Platform.Windows.Threading;
using SparkClipboard.Worker;

var tests = new (string Name, Func<Task> Run)[]
{
    ("maps hotkey modifiers to Win32 flags", MapsHotkeyModifiersToWin32Flags),
    ("resolves canonical clipboard format names", ResolvesCanonicalClipboardFormatNames),
    ("parses console logging options", ParsesConsoleLoggingOptions),
    ("STA runner executes work on a STA thread", StaRunnerExecutesWorkOnStaThread),
    ("STA runner propagates exceptions", StaRunnerPropagatesExceptions),
    ("extracts 16px and 64px application PNG icons", ExtractsApplicationPngIcons)
};
var failed = 0;
foreach (var test in tests)
{
    try { await test.Run(); Console.WriteLine($"PASS {test.Name}"); }
    catch (Exception ex) { failed++; Console.WriteLine($"FAIL {test.Name}"); Console.WriteLine(ex); }
}
Console.WriteLine($"\n{tests.Length - failed}/{tests.Length} tests passed.");
return failed == 0 ? 0 : 1;

static Task MapsHotkeyModifiersToWin32Flags()
{
    Assert.Equal(0x4000u | 0x0002u | 0x0004u, WindowsHotkeyModifiers.ToWin32(HotkeyModifiers.Control | HotkeyModifiers.Shift, true));
    return Task.CompletedTask;
}

static Task ResolvesCanonicalClipboardFormatNames()
{
    Assert.Equal(13u, WindowsClipboardFormatRegistry.ResolveId(ClipboardFormatNames.UnicodeText));
    Assert.Equal(ClipboardFormatNames.DropFiles, WindowsClipboardFormatRegistry.ResolveName(15));
    Assert.Equal(17u, WindowsClipboardFormatRegistry.ResolveId(ClipboardFormatNames.DibV5));
    Assert.Equal(ClipboardFormatNames.DibV5, WindowsClipboardFormatRegistry.ResolveName(17));
    Assert.True(WindowsClipboardFormatRegistry.ResolveName(0x0200) is null, "Unnamed private numeric formats must not be persisted across sessions.");
    return Task.CompletedTask;
}

static Task ParsesConsoleLoggingOptions()
{
    var options = WorkerLoggingOptions.Parse(["--console", "--log-level", "Debug", "--dry-run"]);
    Assert.True(options.ConsoleEnabled, "--console should enable console logging.");
    Assert.Equal("Debug", options.MinimumLevel.ToString());
    Assert.Equal("--dry-run", options.WorkerArguments.Single());
    return Task.CompletedTask;
}

static async Task StaRunnerExecutesWorkOnStaThread()
{
    using var runner = new StaThreadRunner("SparkClipboard Platform Test STA");
    Assert.Equal(ApartmentState.STA, await runner.InvokeAsync(() => Thread.CurrentThread.GetApartmentState()));
}

static async Task StaRunnerPropagatesExceptions()
{
    using var runner = new StaThreadRunner("SparkClipboard Platform Test STA");
    await Assert.ThrowsAsync<InvalidOperationException>(() => runner.InvokeAsync(() => throw new InvalidOperationException("expected")));
}

static Task ExtractsApplicationPngIcons()
{
    var source = new SparkClipboard.Core.History.ClipboardSourceApplication(
        Path.Combine(Environment.SystemDirectory, "notepad.exe"), "Notepad", SparkClipboard.Core.History.SourceApplicationPlatform.Windows);
    var icons = new WindowsSourceApplicationIconProvider().ExtractIcons(source);
    Assert.Equal(2, icons.Count);
    Assert.True(icons.Select(icon => icon.SizePx).Order().SequenceEqual([16, 64]), "Both configured icon sizes should be extracted.");
    Assert.True(icons.All(icon => icon.PngBytes.Span.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })), "Icon data must be PNG.");
    return Task.CompletedTask;
}

internal static class Assert
{
    public static void Equal<T>(T expected, T actual) { if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new InvalidOperationException($"Expected '{expected}', got '{actual}'."); }
    public static void True(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    public static async Task ThrowsAsync<T>(Func<Task> action) where T : Exception { try { await action(); } catch (T) { return; } throw new InvalidOperationException($"Expected {typeof(T).Name}."); }
}
