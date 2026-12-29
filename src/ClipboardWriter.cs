using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TrayCapture;

internal static class ClipboardWriter
{
    internal static async Task CopyAsync(Bitmap screenshot)
    {
        if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
            throw new InvalidOperationException("复制截图需要在 Windows STA 界面线程执行。");

        // CF_BITMAP is widely supported; PNG provides a lossless alternative for compatible apps.
        // Only memory is used, never a temporary image file.
        using var png = new MemoryStream();
        screenshot.Save(png, ImageFormat.Png);
        png.Position = 0;
        var data = new DataObject();
        data.SetImage(screenshot);
        data.SetData("PNG", false, png);
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                png.Position = 0;
                // copy=true materializes the data so it outlives this bitmap and the app.
                Clipboard.SetDataObject(data, true, 1, 0);
                return;
            }
            catch (ExternalException ex) when ((uint)ex.HResult == 0x800401D0u)
            {
                if (attempt >= 7)
                    throw new InvalidOperationException("剪贴板正被其他程序占用，截图未复制。请稍后重试；本次未保存文件。", ex);
                // Continue on the captured WindowsForms synchronization context, not a pool thread.
                await Task.Delay(100);
            }
        }
    }
}
