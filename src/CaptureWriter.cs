using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;

namespace TrayCapture;

public static class CaptureWriter
{
    // .NET 10 uses Unicode Windows paths. OS policy, filesystem and permissions still apply.
    private const int MaximumWindowsPathLength = 32766;

    /// <summary>Validates settings without creating directories or writing probe files.</summary>
    public static string? Validate(AppSettings settings)
    {
        if (settings is null) return "截图保存设置不能为空。";
        string? directoryError = ValidateDirectory(settings.SaveDirectory);
        if (directoryError is not null) return directoryError;
        if (settings.NextSequence < 1) return "下一个文件序号必须大于等于 1。";
        if (settings.NextSequence == int.MaxValue) return "文件序号已达到上限，请重新设置较小的序号。";
        if (settings.ImageFormat == ImageFormatKind.Jpg && settings.JpegQuality is < 1 or > 100)
            return "JPEG 图片质量必须在 1 到 100 之间。";
        try
        {
            string filename = FilenameFormatter.Preview(settings.FilenameTemplate, DateTime.Now, settings.NextSequence, settings.ImageFormat);
            // Reserve the full filename budget for collision suffixes as well.
            string directory = GetDirectoryForCurrentPlatform(settings.SaveDirectory);
            if ((long)directory.Length + 1 + FilenameFormatter.MaximumFilenameLength > MaximumWindowsPathLength)
                return "保存路径过长：目录加文件名不能超过 Windows 长路径上限（32766 个字符）。请缩短目录。";
            if (Path.Combine(directory, filename).Length > MaximumWindowsPathLength)
                return "完整保存路径过长，请缩短目录或文件名模板。";
            return null;
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return exception.Message;
        }
    }

    /// <summary>
    /// Saves one screenshot, atomically choosing a free name. Only a successful save advances
    /// NextSequence; the caller is responsible for persisting settings afterwards.
    /// </summary>
    public static string Save(Bitmap screenshot, AppSettings settings)
    {
        if (screenshot is null) throw new ArgumentNullException(nameof(screenshot), "待保存的截图不能为空。");
        if (settings is null) throw new ArgumentNullException(nameof(settings), "截图保存设置不能为空。");
        // Serialize calls sharing this settings object, including sequence allocation.
        lock (settings)
        {
            string? validation = Validate(settings);
            if (validation is not null) throw new ArgumentException(validation, nameof(settings));

            int sequence = settings.NextSequence;
            ImageFormatKind format = settings.ImageFormat;
            int jpegQuality = settings.JpegQuality;
            string filename = FilenameFormatter.Preview(settings.FilenameTemplate, DateTime.Now, sequence, format);
            string directory = GetDirectoryForCurrentPlatform(settings.SaveDirectory);
            if (!Path.IsPathFullyQualified(directory))
                throw new PlatformNotSupportedException("当前操作系统不能写入此 Windows 路径。请在 Windows 上保存，或选择当前系统的绝对路径。");
            // All validation and preview happen before this first filesystem mutation.
            try
            {
                Directory.CreateDirectory(directory);
                string stem = Path.GetFileNameWithoutExtension(filename);
                string extension = Path.GetExtension(filename);
                for (long collision = 0; ; collision = checked(collision + 1))
                {
                    string candidate = collision == 0 ? filename : CollisionFilename(stem, extension, collision);
                    string path = Path.Combine(directory, candidate);
                    if (path.Length > MaximumWindowsPathLength)
                        throw new PathTooLongException("完整保存路径超过 Windows 长路径上限，请缩短目录。 ");

                    FileStream stream;
                    try
                    {
                        stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    }
                    catch (IOException exception) when (IsCollision(exception, path))
                    {
                        // Never open, truncate or delete a pre-existing candidate.
                        continue;
                    }

                    // Cleanup is deliberately scoped to a path we successfully created.
                    try
                    {
                        using (stream)
                        {
                            if (format == ImageFormatKind.Png)
                            {
                                screenshot.Save(stream, ImageFormat.Png);
                            }
                            else
                            {
                                ImageCodecInfo encoder = FindJpegEncoder();
                                using EncoderParameters parameters = new(1);
                                // EncoderParameters owns and disposes its EncoderParameter entries.
                                parameters.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)jpegQuality);
                                screenshot.Save(stream, encoder, parameters);
                            }
                            stream.Flush(true);
                        }
                    }
                    catch (Exception exception)
                    {
                        // The using statement has closed the handle before removal.
                        try
                        {
                            File.Delete(path);
                        }
                        catch (Exception cleanupException) when (cleanupException is IOException or UnauthorizedAccessException or SecurityException)
                        {
                            throw new IOException($"截图保存失败，残缺文件无法删除：{path}。请手动删除该文件。原有同名文件未被修改。", new AggregateException(exception, cleanupException));
                        }
                        throw;
                    }

                    settings.NextSequence = sequence + 1;
                    return path;
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SecurityException
                or ExternalException or ArgumentException or NotSupportedException or InvalidOperationException or OverflowException)
            {
                throw new IOException(SaveErrorMessage(exception), exception);
            }
        }
    }

    private static ImageCodecInfo FindJpegEncoder()
    {
        foreach (ImageCodecInfo encoder in ImageCodecInfo.GetImageEncoders())
            if (encoder.FormatID == ImageFormat.Jpeg.Guid) return encoder;
        throw new InvalidOperationException("系统未提供 JPEG 编码器，无法保存 JPEG 截图。");
    }

    private static string CollisionFilename(string stem, string extension, long collision)
    {
        string suffix = "_" + collision.ToString("D3", CultureInfo.InvariantCulture);
        int available = FilenameFormatter.MaximumFilenameLength - extension.Length - suffix.Length;
        if (available < 1) throw new IOException("同名文件数量过多，无法生成安全的文件名。");
        if (stem.Length > available)
        {
            // Do not split a Chinese supplementary character / UTF-16 surrogate pair.
            int length = available;
            if (char.IsHighSurrogate(stem[length - 1])) length--;
            stem = stem.Substring(0, length).TrimEnd(' ', '.');
        }
        if (stem.Length == 0) throw new IOException("添加重名后缀后文件名为空，请缩短模板。");
        return stem + suffix + extension;
    }

    private static bool IsCollision(IOException exception, string path)
    {
        int code = exception.HResult & 0xffff;
        // Windows ERROR_FILE_EXISTS / ERROR_ALREADY_EXISTS; Unix EEXIST supports test stubs.
        return code is 80 or 183 or 17 || File.Exists(path) || Directory.Exists(path);
    }

    private static string? ValidateDirectory(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory)) return "保存目录不能为空，请选择绝对路径。";
        if (directory.Length > MaximumWindowsPathLength) return "保存目录超过 Windows 长路径上限，请缩短目录。";

        string path = directory;
        bool extended = path.StartsWith("\\\\?\\", StringComparison.Ordinal);
        if (extended)
        {
            path = path.Substring(4);
            if (path.StartsWith("UNC\\", StringComparison.OrdinalIgnoreCase)) path = "\\\\" + path.Substring(4);
        }
        if (path.StartsWith("\\\\.\\", StringComparison.Ordinal))
            return "保存目录不能使用 Windows 设备路径。请使用本地磁盘或 UNC 共享目录。";

        bool drivePath = path.Length >= 3 && IsDriveLetter(path[0]) && path[1] == ':' && IsSeparator(path[2]);
        bool uncPath = path.StartsWith("\\\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal);
        bool nativeAbsolute = !extended && Path.IsPathFullyQualified(directory);
        if (uncPath)
        {
            string[] segments = path.Substring(2).Split(new[] { '\\', '/' }, StringSplitOptions.None);
            if (segments.Length < 2 || string.IsNullOrWhiteSpace(segments[0]) || string.IsNullOrWhiteSpace(segments[1])
                || segments[0] is "." or ".." || segments[1] is "." or "..")
                return "UNC 保存目录必须包含服务器名和共享名，例如 \\\\服务器\\共享\\截图。";
        }
        else if (!drivePath && (!nativeAbsolute || extended))
        {
            return "保存目录必须是完整绝对路径，例如 C:\\截图 或 \\\\服务器\\共享\\截图；不能使用相对路径。";
        }

        for (int index = 0; index < path.Length; index++)
        {
            char character = path[index];
            if (character < 32 || "<>\"|?*".IndexOf(character) >= 0 || (character == ':' && !(drivePath && index == 1)))
                return "保存目录包含 Windows 不允许的字符，请重新选择目录。";
        }
        try
        {
            _ = GetDirectoryForCurrentPlatform(directory);
            return null;
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException or SecurityException)
        {
            return "保存目录无效：" + exception.Message;
        }
    }

    private static string GetDirectoryForCurrentPlatform(string directory)
    {
        // On Windows, normalize drive/UNC paths; Linux validators can still inspect Windows settings.
        // Native absolute paths are normalized on either platform, without any filesystem access.
        if (OperatingSystem.IsWindows() || Path.IsPathFullyQualified(directory)) return Path.GetFullPath(directory);
        return directory;
    }

    private static bool IsDriveLetter(char character) => character is >= 'A' and <= 'Z' or >= 'a' and <= 'z';
    private static bool IsSeparator(char character) => character is '/' or '\\';

    private static string SaveErrorMessage(Exception exception)
    {
        if (exception is PathTooLongException)
            return "保存路径过长，或 Windows/文件系统不支持该长路径。请缩短目录和模板，必要时启用 Windows 长路径支持。";
        if (exception is UnauthorizedAccessException or SecurityException)
            return "没有保存目录的写入权限，或目录已被保护。请改用可写的本地目录或确认 UNC 共享权限。";
        if (exception is ExternalException)
            return "图片编码失败，请确认截图尚未释放、系统编码器可用且磁盘空间充足。";
        if (exception is OverflowException)
            return "同名文件数量过多，无法继续生成安全文件名。请更换目录或模板。";
        return "截图保存失败：" + exception.Message;
    }
}
