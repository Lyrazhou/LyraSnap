using System;
using System.Drawing;
using System.Windows.Forms;
using TrayCapture;

internal static class Tests
{
    private static int _passed, _failed;
    private static readonly DateTime Time = new(2026, 12, 25, 19, 2, 15, 87);
    private static void Check(string name, Action action)
    {
        try { action(); _passed++; Console.WriteLine("PASS " + name); }
        catch (Exception ex) { _failed++; Console.WriteLine("FAIL " + name + ": " + ex.Message); }
    }
    private static void Equal<T>(T expected, T actual) { if (!Equals(expected, actual)) throw new Exception($"expected [{expected}], actual [{actual}]"); }
    private static void True(bool value) { if (!value) throw new Exception("condition false"); }
    private static string P(string pattern, int sequence = 12, ImageFormatKind format = ImageFormatKind.Png) => FilenameFormatter.Preview(pattern, Time, sequence, format);
    private static void Reject(string pattern)
    {
        bool rejected = false;
        try { _ = P(pattern); } catch (Exception) { rejected = true; }
        True(rejected);
    }
    private static void Main()
    {
        Check("default naming", () => Equal("Screenshot_20261225_190215_087.png", P("Screenshot_{yyyyMMdd}_{HHmmss}_{fff}")));
        Check("Chinese and padded sequence", () => Equal("会议_2026-12-25_19-02-15_0012.png", P("会议_{date}_{time}_{seq:0000}")));
        Check("plain sequence", () => Equal("图_12.png", P("图_{seq}")));
        Check("jpg extension", () => Equal("图.jpg", P("图", format: ImageFormatKind.Jpg)));
        Check("png suffix normalized", () => Equal("图.jpg", P("图.png", format: ImageFormatKind.Jpg)));
        Check("jpg suffix normalized", () => Equal("图.png", P("图.jpg")));
        Check("jpeg suffix normalized", () => Equal("图.png", P("图.jpeg")));
        Check("literal dots safe", () => Equal("report.v1.png", P("report.v1")));
        Check("literal spaces safe", () => Equal("图 1.png", P("图 1")));
        Check("year and month tokens", () => Equal("2026_12.png", P("{yyyy}_{MM}")));
        Check("unknown token", () => Reject("图_{unknown}"));
        Check("unmatched opening brace", () => Reject("图_{date"));
        Check("unmatched closing brace", () => Reject("图_date}"));
        Check("empty template", () => Reject(""));
        Check("blank template", () => Reject("   "));
        Check("forward slash", () => Reject("../escape"));
        Check("backslash", () => Reject("..\\escape"));
        Check("colon", () => Reject("file:stream"));
        Check("asterisk", () => Reject("图*"));
        Check("question mark", () => Reject("图?"));
        Check("pipe", () => Reject("图|"));
        Check("double quote", () => Reject("图\""));
        Check("angle bracket", () => Reject("<图>"));
        Check("control character", () => Reject("图\n"));
        Check("trailing dot", () => Reject("图."));
        Check("trailing space", () => Reject("图 "));
        Check("dot traversal", () => Reject(".."));
        Check("reserved CON", () => Reject("CON"));
        Check("reserved aux case", () => Reject("aux"));
        Check("reserved PRN with extension", () => Reject("PRN.txt"));
        Check("reserved NUL", () => Reject("NUL"));
        Check("reserved COM1", () => Reject("COM1"));
        Check("reserved LPT9", () => Reject("LPT9"));
        Check("COM10 permitted", () => Equal("COM10.png", P("COM10")));
        Check("long name rejected", () => Reject(new string('a', 181)));
        Check("negative seq rejected", () => { bool fail = false; try { P("{seq}", -1); } catch { fail = true; } True(fail); });
        Check("default quick hotkey", () => Equal("Ctrl + F12", new AppSettings().QuickHotkey.Display));
        Check("default region hotkey", () => Equal("Ctrl + Alt + F12", new AppSettings().RegionHotkey.Display));
        Check("hotkey distinction", () => True(!new AppSettings().QuickHotkey.SameAs(new AppSettings().RegionHotkey)));
        Check("modifier bits", () => Equal(3u, new HotkeySpec { Ctrl = true, Alt = true }.Modifiers));
        Check("clone independent nested hotkey", () => { var s = new AppSettings(); var clone = s.Clone(); clone.QuickHotkey.Alt = true; True(!s.QuickHotkey.Alt); });
        Check("negative coordinate rectangle roundtrip", () => { var s = new AppSettings(); s.SetFixedRectangle(new Rectangle(-1920, -100, 800, 600)); Equal(new Rectangle(-1920, -100, 800, 600), s.Clone().FixedRectangle); });
        Check("extended filename boundary suite", () => { int count = TrayCapture.Tests.FilenameTests.Run(); Console.WriteLine("EXTENDED_FILENAME_CASES=" + count); });
        var bindings = new[] { new F12Binding(1101, 2), new F12Binding(1102, 3) };
        Check("F12 alone is passed through", () => { var m = new F12KeyMatcher(); Equal((false, 0), m.Process(0x7B, 0, 0, true, bindings)); });
        Check("Ctrl F12 quick default", () => { var m = new F12KeyMatcher(); m.Process(0xA2, 0, 0, true, bindings); Equal((true, 1101), m.Process(0x7B, 0, 0, true, bindings)); });
        Check("Ctrl Alt F12 region not quick", () => { var m = new F12KeyMatcher(); m.Process(0xA2, 0, 0, true, bindings); m.Process(0xA4, 0, 0, true, bindings); Equal((true, 1102), m.Process(0x7B, 0, 0, true, bindings)); });
        Check("F12 repeat suppressed", () => { var m = new F12KeyMatcher(); m.Seed(0xA2, true); m.Process(0x7B, 0, 0, true, bindings); Equal((true, 0), m.Process(0x7B, 0, 0, true, bindings)); });
        Check("F12 consumed release and retrigger", () => { var m = new F12KeyMatcher(); m.Seed(0xA2, true); m.Process(0x7B, 0, 0, true, bindings); Equal((true, 0), m.Process(0x7B, 0, 0, false, bindings)); Equal((true, 1101), m.Process(0x7B, 0, 0, true, bindings)); });
        Check("Extra Shift does not trigger", () => { var m = new F12KeyMatcher(); m.Seed(0xA2, true); m.Seed(0xA0, true); Equal((false, 0), m.Process(0x7B, 0, 0, true, bindings)); });
        Check("Right Ctrl and Alt supported", () => { var m = new F12KeyMatcher(); m.Process(0xA3, 0, 0, true, bindings); m.Process(0xA5, 0, 0, true, bindings); Equal((true, 1102), m.Process(0x7B, 0, 0, true, bindings)); });
        Check("Modifier release tracked", () => { var m = new F12KeyMatcher(); m.Process(0xA2, 0, 0, true, bindings); m.Process(0xA2, 0, 0, false, bindings); Equal((false, 0), m.Process(0x7B, 0, 0, true, bindings)); });
        Check("Both Ctrl sides release independently", () => { var m = new F12KeyMatcher(); m.Seed(0xA2, true); m.Seed(0xA3, true); m.Process(0xA2, 0, 0, false, bindings); Equal(2u, m.Modifiers); });
        Check("Generic extended Ctrl mapped correctly", () => { var m = new F12KeyMatcher(); m.Process(0x11, 0, 1, true, bindings); Equal(2u, m.Modifiers); m.Process(0x11, 0, 1, false, bindings); Equal(0u, m.Modifiers); });
        Check("Unrelated typed keys are passed through", () => { var m = new F12KeyMatcher(); Equal((false, 0), m.Process(0x41, 0, 0, true, bindings)); });
        Check("Cleared bindings do not trigger", () => { var m = new F12KeyMatcher(); m.Seed(0xA2, true); Equal((false, 0), m.Process(0x7B, 0, 0, true, Array.Empty<F12Binding>())); });
        OutputTests.Run(Check);
        Console.WriteLine($"RESULT {_passed} passed / {_failed} failed");
        Environment.ExitCode = _failed == 0 ? 0 : 1;
    }
}
