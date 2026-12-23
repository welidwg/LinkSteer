using System.Collections.Concurrent;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LinkSteer.App.Services;

/// <summary>Extracts and caches frozen WPF <see cref="ImageSource"/> icons from executable files.</summary>
public static class AppIconService
{
    private static readonly ConcurrentDictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static ImageSource? GetIcon(string? exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath))
        {
            return null;
        }

        return Cache.GetOrAdd(exePath, static path =>
        {
            try
            {
                if (!File.Exists(path))
                {
                    return null;
                }

                using Icon? icon = Icon.ExtractAssociatedIcon(path);
                if (icon is null)
                {
                    return null;
                }

                BitmapSource bmp = Imaging.CreateBitmapSourceFromHIcon(
                    icon.Handle,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromWidthAndHeight(32, 32));
                bmp.Freeze();
                return bmp;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ExternalException or ArgumentException)
            {
                return null;
            }
        });
    }
}
