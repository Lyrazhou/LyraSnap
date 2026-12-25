using System;
using System.Globalization;
using System.Text;

namespace TrayCapture;

/// <summary>Formats a single Windows-safe filename, never a path.</summary>
public static class FilenameFormatter
{
    public const int MaximumFilenameLength = 180;
    private const string InvalidWindowsCharacters = "<>:\"/\\|?*";

    /// <summary>
    /// Supports date/time aliases, sequence tokens and whitelisted custom .NET date fields.
    /// Single date letters are interpreted as custom fields, not culture-dependent standard formats.
    /// Date fields: y(1–5), M/d(1–4), H/h/m/s(1–2), f/F(1–7), t/g(1–2), z(1–3), K(1).
    /// Separators -, _, ., space and T, and quoted literals, are allowed inside date tokens.
    /// </summary>
    /// <exception cref="ArgumentException">The template or resulting filename is invalid.</exception>
    public static string Preview(string template, DateTime time, int seq, ImageFormatKind format)
    {
        if (string.IsNullOrWhiteSpace(template))
            throw Invalid("文件名模板不能为空。", nameof(template));
        if (seq < 0)
            throw Invalid("文件序号不能小于 0。", nameof(seq));
        string extension = format switch
        {
            ImageFormatKind.Png => ".png",
            ImageFormatKind.Jpg => ".jpg",
            _ => throw Invalid("图片格式无效，请选择 PNG 或 JPEG。", nameof(format))
        };

        // A pasted image extension is a convenience, not a literal part of the basename.
        // Remove repeated image extensions too, so .png.jpg never produces duplicates.
        while (TryRemoveImageExtension(template, out string withoutExtension))
            template = withoutExtension;
        if (string.IsNullOrWhiteSpace(template))
            throw Invalid("文件名模板不能只有图片扩展名。", nameof(template));

        StringBuilder result = new();
        for (int index = 0; index < template.Length;)
        {
            char character = template[index];
            if (character == '}')
                throw Invalid("文件名模板包含未配对的右花括号“}”。", nameof(template));
            if (character != '{')
            {
                result.Append(character);
                index++;
                continue;
            }

            int closing = template.IndexOf('}', index + 1);
            if (closing < 0)
                throw Invalid("文件名模板包含未闭合的左花括号“{”。", nameof(template));
            string token = template.Substring(index + 1, closing - index - 1);
            if (token.Length == 0 || token.IndexOf('{') >= 0)
                throw Invalid("文件名模板包含空占位符或嵌套花括号。", nameof(template));
            result.Append(Expand(token, time, seq));
            if (result.Length > MaximumFilenameLength)
                throw Invalid($"文件名过长：包含扩展名不能超过 {MaximumFilenameLength} 个字符。", nameof(template));
            index = closing + 1;
        }

        string stem = result.ToString();
        // Also normalize an extension produced by quoted date literals.
        while (TryRemoveImageExtension(stem, out string withoutExtension))
            stem = withoutExtension;
        ValidateStem(stem);
        string filename = stem + extension;
        if (filename.Length > MaximumFilenameLength)
            throw Invalid($"文件名过长：包含扩展名不能超过 {MaximumFilenameLength} 个字符（当前 {filename.Length} 个）。", nameof(template));
        return filename;
    }

    private static string Expand(string token, DateTime time, int seq)
    {
        if (token == "date") return time.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (token == "time") return time.ToString("HH-mm-ss", CultureInfo.InvariantCulture);
        if (token == "seq") return seq.ToString(CultureInfo.InvariantCulture);
        if (token.StartsWith("seq:", StringComparison.Ordinal))
        {
            string padding = token.Substring(4);
            if (padding.Length == 0 || padding.Length > MaximumFilenameLength)
                throw Invalid("序号格式应为 {seq} 或 {seq:0000}，补零位数最多 180 位。", "template");
            foreach (char character in padding)
                if (character != '0')
                    throw Invalid("序号格式只能使用数字 0，例如 {seq:0000}。", "template");
            return seq.ToString(padding, CultureInfo.InvariantCulture);
        }
        ValidateDateFormat(token);
        try
        {
            string customFormat = token.Length == 1 ? "%" + token : token;
            return time.ToString(customFormat, CultureInfo.InvariantCulture);
        }
        catch (FormatException exception)
        {
            throw new ArgumentException($"日期占位符 {{{token}}} 的格式无效。", "template", exception);
        }
    }

    private static void ValidateDateFormat(string token)
    {
        bool hasDateField = false;
        for (int index = 0; index < token.Length;)
        {
            char character = token[index];
            if (character == '\'' || character == '"')
            {
                char quote = character;
                int closing = token.IndexOf(quote, index + 1);
                if (closing < 0)
                    throw Invalid($"日期占位符 {{{token}}} 的引号未闭合。", "template");
                // Do not accept escapes inside quoted literals: their semantics are ambiguous.
                if (token.Substring(index + 1, closing - index - 1).IndexOf('\\') >= 0)
                    throw Invalid($"日期占位符 {{{token}}} 不支持反斜杠转义。", "template");
                index = closing + 1;
                continue;
            }
            if (character is '-' or '_' or '.' or ' ' or 'T')
            {
                index++;
                continue;
            }
            int maximum = character switch
            {
                'y' => 5,
                'M' or 'd' => 4,
                'H' or 'h' or 'm' or 's' or 't' or 'g' => 2,
                'f' or 'F' => 7,
                'z' => 3,
                'K' => 1,
                _ => 0
            };
            if (maximum == 0)
                throw Invalid($"未知占位符或不支持的日期格式：{{{token}}}。可用 {{yyyyMMdd}}、{{HHmmss}}、{{fff}}、{{date}}、{{time}}、{{seq:0000}}。", "template");
            int end = index + 1;
            while (end < token.Length && token[end] == character) end++;
            if (end - index > maximum)
                throw Invalid($"日期占位符 {{{token}}} 中“{character}”重复过多，最多允许 {maximum} 位。", "template");
            hasDateField = true;
            index = end;
        }
        if (!hasDateField)
            throw Invalid($"未知日期占位符：{{{token}}}，必须包含有效日期字段。", "template");
    }

    private static void ValidateStem(string stem)
    {
        if (string.IsNullOrWhiteSpace(stem))
            throw Invalid("文件名展开后为空，请填写名称或日期、序号占位符。", "template");
        foreach (char character in stem)
        {
            if (character < 32 || InvalidWindowsCharacters.IndexOf(character) >= 0)
                throw Invalid("文件名不能包含控制字符、路径分隔符或 Windows 非法字符：< > : \" / \\ | ? *。", "template");
            if (character is '{' or '}')
                throw Invalid("文件名展开后不能包含残留花括号。", "template");
        }
        if (stem.EndsWith(' ') || stem.EndsWith('.'))
            throw Invalid("文件名不能以空格或句点结尾。", "template");
        // Windows treats a device name as reserved even when it has additional extensions.
        int dot = stem.IndexOf('.');
        string firstPart = (dot < 0 ? stem : stem.Substring(0, dot)).TrimEnd(' ', '.');
        string reserved = firstPart.ToUpperInvariant();
        bool numberedDevice = reserved.Length == 4
            && (reserved.StartsWith("COM", StringComparison.Ordinal) || reserved.StartsWith("LPT", StringComparison.Ordinal))
            && (reserved[3] is >= '1' and <= '9' or '\u00b9' or '\u00b2' or '\u00b3');
        if (reserved is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" || numberedDevice)
            throw Invalid($"“{firstPart}”是 Windows 保留名称，请换一个文件名。", "template");
    }

    private static bool TryRemoveImageExtension(string value, out string withoutExtension)
    {
        foreach (string extension in new[] { ".jpeg", ".png", ".jpg" })
        {
            if (value.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            {
                withoutExtension = value.Substring(0, value.Length - extension.Length);
                return true;
            }
        }
        withoutExtension = value;
        return false;
    }

    private static ArgumentException Invalid(string message, string parameter) => new(message, parameter);
}
