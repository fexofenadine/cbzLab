using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace cbzLab.Dialogs;

//a book's cover as large as the app allows; a click switches between that and the image's full size
public partial class CoverDialog : DialogBase
{
    //the card's heading, footer and margins, left out of the room the picture gets
    private const double ChromeHeight = 150;
    private const double ChromeWidth = 72;

    private bool _fullSize;

    public CoverDialog()
    {
        InitializeComponent();
    }

    private void OnImageTapped(object? sender, TappedEventArgs e)
    {
        if (CoverImage.Source is not Bitmap bitmap)
            return;
        var at = e.GetPosition(CoverImage);
        var (x, y) = (at.X / CoverImage.Bounds.Width, at.Y / CoverImage.Bounds.Height);

        _fullSize = !_fullSize;
        //one image pixel to one screen pixel, whatever the display's scaling
        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        CoverImage.Width = _fullSize ? bitmap.PixelSize.Width / scale : double.NaN;
        CoverImage.Height = _fullSize ? bitmap.PixelSize.Height / scale : double.NaN;
        Scroller.HorizontalScrollBarVisibility = Scroller.VerticalScrollBarVisibility =
            _fullSize ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        if (!_fullSize)
            return;

        //the spot that was clicked ends up in the middle
        Dispatcher.UIThread.Post(() => Scroller.Offset = new Vector(
            Math.Max(0, x * Scroller.Extent.Width - Scroller.Viewport.Width / 2),
            Math.Max(0, y * Scroller.Extent.Height - Scroller.Viewport.Height / 2)), DispatcherPriority.Loaded);
    }

    private void OnClose(object? sender, RoutedEventArgs e) => Close();

    public static async Task ShowAsync(Visual owner, string title, Bitmap cover)
    {
        var dlg = new CoverDialog { Title = title };
        dlg.CoverImage.Source = cover;
        dlg.InfoText.Text = $"{cover.PixelSize.Width} × {cover.PixelSize.Height} pixels. Click the picture for full size.";

        //as tall as the app, and only as wide as that makes the picture
        if (TopLevel.GetTopLevel(owner) is { } top)
        {
            var aspect = (double)cover.PixelSize.Width / cover.PixelSize.Height;
            dlg.DialogHeight = top.ClientSize.Height;
            dlg.DialogWidth = Math.Max(380, (top.ClientSize.Height - ChromeHeight) * aspect + ChromeWidth);
        }
        await DialogHost.ShowAsync(owner, dlg);
    }
}
