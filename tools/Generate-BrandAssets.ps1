param([string]$ProjectRoot = (Split-Path $PSScriptRoot -Parent))
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Drawing
Add-Type -ReferencedAssemblies System.Drawing -ErrorAction Stop -TypeDefinition @'
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

public static class BrandAssets
{
    public static void Generate(string sourcePath, string pngPath, string iconPath)
    {
        using (Bitmap original = new Bitmap(sourcePath))
        using (Bitmap alpha = new Bitmap(original.Width, original.Height, PixelFormat.Format32bppArgb))
        {
            int left = original.Width, top = original.Height, right = 0, bottom = 0;
            for (int y = 0; y < original.Height; y++)
            for (int x = 0; x < original.Width; x++)
            {
                Color p = original.GetPixel(x, y);
                int brightness = Math.Max(p.R, Math.Max(p.G, p.B));
                int opacity = Math.Max(0, Math.Min(255, (brightness - 26) * 255 / 229));
                alpha.SetPixel(x, y, Color.FromArgb(opacity, 255, 255, 255));
                if (opacity > 16)
                {
                    left = Math.Min(left, x); top = Math.Min(top, y);
                    right = Math.Max(right, x); bottom = Math.Max(bottom, y);
                }
            }
            if (right <= left || bottom <= top) throw new InvalidOperationException("Logo não encontrada.");
            int pad = Math.Max(12, (bottom - top) / 35);
            Rectangle crop = Rectangle.FromLTRB(Math.Max(0, left - pad), Math.Max(0, top - pad),
                Math.Min(original.Width, right + pad + 1), Math.Min(original.Height, bottom + pad + 1));
            using (Bitmap trimmed = alpha.Clone(crop, PixelFormat.Format32bppArgb))
            {
                trimmed.Save(pngPath, ImageFormat.Png);
                using (Bitmap icon = new Bitmap(256, 256, PixelFormat.Format32bppArgb))
                {
                    using (Graphics g = Graphics.FromImage(icon))
                    {
                        g.Clear(Color.Transparent);
                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                        float scale = Math.Min(220f / trimmed.Width, 220f / trimmed.Height);
                        int width = (int)(trimmed.Width * scale), height = (int)(trimmed.Height * scale);
                        g.DrawImage(trimmed, new Rectangle((256 - width) / 2, (256 - height) / 2, width, height));
                    }
                    using (MemoryStream pngStream = new MemoryStream())
                    {
                        icon.Save(pngStream, ImageFormat.Png);
                        byte[] pngBytes = pngStream.ToArray();
                        using (FileStream ico = File.Create(iconPath))
                        using (BinaryWriter writer = new BinaryWriter(ico))
                        {
                            writer.Write((short)0); writer.Write((short)1); writer.Write((short)1);
                            writer.Write((byte)0); writer.Write((byte)0); writer.Write((byte)0);
                            writer.Write((byte)0); writer.Write((short)1); writer.Write((short)32);
                            writer.Write(pngBytes.Length); writer.Write(22);
                            writer.Write(pngBytes);
                        }
                    }
                }
            }
        }
    }
}
'@

$source = Join-Path $ProjectRoot 'Assets\monodrop-logo.jpg'
$png = Join-Path $ProjectRoot 'Assets\monodrop-logo-transparent.png'
$icon = Join-Path $ProjectRoot 'Assets\monodrop.ico'
[BrandAssets]::Generate($source, $png, $icon)
Write-Output "Generated $png and $icon from original logo."
