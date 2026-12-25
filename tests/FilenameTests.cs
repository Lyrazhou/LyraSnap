using System;
using TrayCapture;

namespace TrayCapture.Tests;

/// <summary>Link this file and FilenameFormatter.cs into a console runner; no test framework required.</summary>
public static class FilenameTests
{
    public static int Run()
    {
        int passed = 0;
        DateTime sample = new(2026, 12, 25, 19, 2, 3, 456, DateTimeKind.Unspecified);
        void Equal(string template, string expected, ImageFormatKind format = ImageFormatKind.Png, int seq = 12)
        {
            string actual = FilenameFormatter.Preview(template, sample, seq, format);
            if (actual != expected) throw new InvalidOperationException($"模板 {template}：期望 {expected}，实际 {actual}");
            passed++;
        }
        void Reject(string template, ImageFormatKind format = ImageFormatKind.Png, int seq = 12)
        {
            try { FilenameFormatter.Preview(template, sample, seq, format); }
            catch (ArgumentException exception)
            {
                if (string.IsNullOrWhiteSpace(exception.Message)) throw new InvalidOperationException("验证错误必须提供说明。");
                passed++;
                return;
            }
            throw new InvalidOperationException($"非法模板未被拒绝：{template}");
        }

        Equal("Screenshot_{yyyyMMdd}_{HHmmss}_{fff}", "Screenshot_20261225_190203_456.png");
        Equal("截图_{date}_{time}_{seq:0000}", "截图_2026-12-25_19-02-03_0012.png");
        Equal("截图_{seq}", "截图_12.png");
        Equal("截图_{seq:00}", "截图_1234.png", seq: 1234);
        Equal("零_{seq}", "零_0.png", seq: 0);
        Equal("截图.PNG", "截图.jpg", ImageFormatKind.Jpg);
        Equal("截图.JPEG", "截图.png");
        Equal("截图.jpg.png.JPEG", "截图.jpg", ImageFormatKind.Jpg);
        Equal("截图.png.backup", "截图.png.backup.png");
        Equal("{yyyy-MM-dd}_{HH-mm-ss}", "2026-12-25_19-02-03.png");
        Equal("{yyyy-MM-ddTHH-mm-ss}", "2026-12-25T19-02-03.png");
        Equal("{yyyy'年'MM'月'dd'日'}", "2026年12月25日.png");
        Equal("{M}_{d}_{H}_{m}_{s}_{f}", "12_25_19_2_3_4.png");
        Equal("{fff}_{fffffff}", "456_4560000.png");
        Equal("{MMM}_{dddd}", "Dec_Friday.png");
        Equal("com10_lpt0", "com10_lpt0.png");
        Equal("console", "console.png");
        Equal(".截图", ".截图.png");
        Equal("a..b", "a..b.png");
        Equal(new string('中', 176), new string('中', 176) + ".png");
        Equal(new string('a', 176), new string('a', 176) + ".jpg", ImageFormatKind.Jpg);

        foreach (string template in new[]
        {
            "", " ", ".png", ".jpg.jpeg", "{unknown}", "{filename}", "{foo}", "{abc}",
            "{}", "{yyyy", "yyyy}", "{{yyyy}}", "{yyyy}}", "{yyyy{MMdd}}", "{seq:}",
            "{seq:000x}", "{seq:D4}", "{seq:0000.0}", "{Seq}", "{Date}",
            "{yyyyyy}", "{HHH}", "{ffffffff}", "{'literal'}", "{yyyy'年}", "{yyyy\\MM}",
            "a/b", "a\\b", "../截图", "..\\截图", "C:\\截图", "a:b", "a*b", "a?b",
            "a\"b", "a<b", "a>b", "a|b", "a\0b", "a\nb", "尾空格 ", "尾句点.",
            "尾句点..png", "尾空格 .jpg", ".", "..", "CON", "con.jpg", "CON.backup",
            "CON .backup", "PRN", "AUX", "NUL", "COM1", "COM9", "LPT1", "LPT9",
            "COM¹", "LPT²", "CONIN$", "CONOUT$", new string('a', 177), new string('中', 181)
        }) Reject(template);
        Reject("name", (ImageFormatKind)99);
        Reject("{seq}", seq: -1);
        Reject("{seq:" + new string('0', 181) + "}");
        Reject(null!);
        return passed;
    }
}
