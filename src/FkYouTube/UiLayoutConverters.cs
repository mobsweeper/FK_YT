using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace FkYouTube;

// Clip only the thumbnail. The button's keyboard focus and action menu
// remain outside the clip, including when the row container is recycled.
public sealed class ThumbnailClipConverter : IMultiValueConverter
{
    public object? Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values is not [double w, double h] || !double.IsFinite(w) || !double.IsFinite(h) || w <= 0 || h <= 0)
            return null;
        var radius = w < 150 ? 7d : 11d;
        var clip = new RectangleGeometry(new Rect(0, 0, w, h), radius, radius);
        clip.Freeze();
        return clip;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

// Thumbnail geometry is presentation-only; source images and cached bytes are unchanged.
public sealed class ThumbnailAspectConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is double width && double.IsFinite(width) && width > 0 ? width * 9 / 16 : 132d;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        DependencyProperty.UnsetValue;
}

public sealed class IsFeedMatchConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
        values is [VideoItem item, VideoItem selected] && ReferenceEquals(item, selected);
    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class QueuedVideoDetailConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is VideoItem item ? item.LocalDetailFactory?.Invoke() ?? item.LocalDetail ?? "" : "";
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        DependencyProperty.UnsetValue;
}
