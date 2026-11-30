using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MonoDrop;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        var app = new App();
        app.InitializeComponent();
        var window = new MainWindow();
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -20000;
        window.Top = -20000;
        window.ShowInTaskbar = false;
        window.Show();
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
        window.Measure(new Size(1440, 850));
        window.Arrange(new Rect(0, 0, 1440, 850));
        window.UpdateLayout();
        var bitmap = new RenderTargetBitmap(1440, 850, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(window);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory("dist");
        using var stream = File.Create(Path.Combine("dist", "visual-check.png"));
        encoder.Save(stream);
        window.Close();
    }
}
