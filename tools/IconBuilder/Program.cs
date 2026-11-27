using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

// Builds the Windows icon set from the round badge artwork.
//  * 48..256 px : full badge, outside of the circle transparent
//  * 16..32 px  : "adapted" small version - the star band is unreadable that small, so the scene is cropped
//                 inside the yellow ring and a crisp navy + yellow ring is redrawn at pixel precision
string root = Path.GetFullPath(args.Length > 0 ? args[0] : Path.Combine(AppContext.BaseDirectory, @"..\..\..\..\.."));
string dir = Path.Combine(root, "branding");
using var src = new Bitmap(Path.Combine(dir, "logo-source.png"));
var navy = Color.FromArgb(0x16, 0x27, 0x4B);
var gold = Color.FromArgb(0xFF, 0xD1, 0x3B);

Bitmap Full(int size)
{
    var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
    using var g = Graphics.FromImage(bmp);
    g.SmoothingMode = SmoothingMode.AntiAlias;
    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
    using var clip = new GraphicsPath();
    clip.AddEllipse(0.5f, 0.5f, size - 1f, size - 1f);
    using var tb = new TextureBrush(src, WrapMode.Clamp);
    tb.ScaleTransform(size / (float)src.Width, size / (float)src.Height);
    g.FillPath(tb, clip); // anti-aliased circular cut-out
    return bmp;
}

Bitmap Small(int size)
{
    // zoom in on the two jets (the shark-mouth jet stays recognisable even at 16 px), scale into the icon,
    // then draw a crisp navy rim + yellow ring so it still reads as the badge
    float cropR = src.Width * (size <= 24 ? 0.30f : 0.34f);
    float cx = src.Width * 0.47f, cy = src.Height * 0.53f;
    var crop = new RectangleF(cx - cropR, cy - cropR, cropR * 2, cropR * 2);
    var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
    using var g = Graphics.FromImage(bmp);
    g.SmoothingMode = SmoothingMode.AntiAlias;
    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
    float rim = size <= 16 ? 1.5f : size <= 24 ? 2f : 2.5f;
    using (var clip = new GraphicsPath())
    {
        clip.AddEllipse(rim, rim, size - 2 * rim, size - 2 * rim);
        g.SetClip(clip);
        using var scene = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var sg = Graphics.FromImage(scene))
        {
            sg.InterpolationMode = InterpolationMode.HighQualityBicubic;
            sg.PixelOffsetMode = PixelOffsetMode.HighQuality;
            sg.DrawImage(src, new RectangleF(0, 0, size, size), crop, GraphicsUnit.Pixel);
        }
        Sharpen(scene, size <= 24 ? 0.6f : 0.4f);
        g.DrawImage(scene, new RectangleF(rim, rim, size - 2 * rim, size - 2 * rim), new RectangleF(0, 0, size, size), GraphicsUnit.Pixel);
        g.ResetClip();
    }
    using (var pen = new Pen(navy, rim)) g.DrawEllipse(pen, rim / 2, rim / 2, size - rim, size - rim);
    using (var pen = new Pen(gold, size <= 16 ? 1f : 1.25f)) g.DrawEllipse(pen, rim, rim, size - 2 * rim, size - 2 * rim);
    return bmp;
}

// unsharp-style 3x3 sharpen to counter the softness of heavy downscaling
static void Sharpen(Bitmap b, float amount)
{
    var copy = (Bitmap)b.Clone();
    for (int y = 0; y < b.Height; y++)
        for (int x = 0; x < b.Width; x++)
        {
            var c = copy.GetPixel(x, y);
            float r = 0, gr = 0, bl = 0; int n = 0;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int xx = x + dx, yy = y + dy;
                    if ((dx == 0 && dy == 0) || xx < 0 || yy < 0 || xx >= b.Width || yy >= b.Height) continue;
                    var p = copy.GetPixel(xx, yy); r += p.R; gr += p.G; bl += p.B; n++;
                }
            int S(float v, float avg) => Math.Clamp((int)Math.Round(v + amount * (v - avg)), 0, 255);
            b.SetPixel(x, y, Color.FromArgb(c.A, S(c.R, r / n), S(c.G, gr / n), S(c.B, bl / n)));
        }
    copy.Dispose();
}

var sizes = new[] { 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 };
var frames = sizes.Select(s => (Size: s, Bmp: s <= 48 ? Small(s) : Full(s))).ToList();

// ICO: PNG-compressed frames (supported by Windows Vista+ for every size)
using (var fs = File.Create(Path.Combine(dir, "DCSNavLink.ico")))
using (var w = new BinaryWriter(fs))
{
    var pngs = frames.Select(f => { using var ms = new MemoryStream(); f.Bmp.Save(ms, ImageFormat.Png); return ms.ToArray(); }).ToList();
    w.Write((short)0); w.Write((short)1); w.Write((short)frames.Count);
    int offset = 6 + 16 * frames.Count;
    for (int i = 0; i < frames.Count; i++)
    {
        int s = frames[i].Size;
        w.Write((byte)(s >= 256 ? 0 : s)); w.Write((byte)(s >= 256 ? 0 : s));
        w.Write((byte)0); w.Write((byte)0);
        w.Write((short)1); w.Write((short)32);
        w.Write(pngs[i].Length); w.Write(offset);
        offset += pngs[i].Length;
    }
    foreach (var p in pngs) w.Write(p);
}

// tray source (the app draws a status dot on top) and a big badge for the settings window
Small(64).Save(Path.Combine(dir, "tray-64.png"), ImageFormat.Png);
Full(128).Save(Path.Combine(dir, "badge-128.png"), ImageFormat.Png);

// ---- Android adaptive icon: foreground layer is a 108dp canvas, launchers show (and mask) the centre ~72dp.
// The badge circle is drawn 74dp wide so it fills a circular mask; other mask shapes reveal the navy background,
// which matches the badge's outer band.
string res = Path.Combine(root, "android", "app", "src", "main", "res");
foreach (var (bucket, px) in new[] { ("mdpi", 108), ("hdpi", 162), ("xhdpi", 216), ("xxhdpi", 324), ("xxxhdpi", 432) })
{
    using var fg = new Bitmap(px, px, PixelFormat.Format32bppArgb);
    using (var g = Graphics.FromImage(fg))
    {
        int d = (int)Math.Round(px * 74.0 / 108.0);
        using var badge = Full(d);
        g.DrawImageUnscaled(badge, (px - d) / 2, (px - d) / 2);
    }
    Directory.CreateDirectory(Path.Combine(res, "mipmap-" + bucket));
    fg.Save(Path.Combine(res, "mipmap-" + bucket, "ic_launcher_foreground.png"), ImageFormat.Png);
}
// in-app header image
Directory.CreateDirectory(Path.Combine(res, "drawable-nodpi"));
using (var badge = Full(256)) badge.Save(Path.Combine(res, "drawable-nodpi", "badge.png"), ImageFormat.Png);
// launcher preview: circle and squircle masks on a light and a dark wallpaper
using (var lp = new Bitmap(4 * 200, 200))
using (var g = Graphics.FromImage(lp))
{
    g.SmoothingMode = SmoothingMode.AntiAlias;
    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
    using var fgImg = new Bitmap(Path.Combine(res, "mipmap-xxxhdpi", "ic_launcher_foreground.png"));
    for (int i = 0; i < 4; i++)
    {
        g.FillRectangle(new SolidBrush(i % 2 == 0 ? Color.FromArgb(235, 235, 235) : Color.FromArgb(25, 25, 25)), i * 200, 0, 200, 200);
        // visible area: 72/108 of the canvas, drawn at 144 px
        var area = new RectangleF(i * 200 + 28, 28, 144, 144);
        using var mask = new GraphicsPath();
        if (i < 2) mask.AddEllipse(area);
        else { float r = 40; mask.AddArc(area.X, area.Y, r, r, 180, 90); mask.AddArc(area.Right - r, area.Y, r, r, 270, 90); mask.AddArc(area.Right - r, area.Bottom - r, r, r, 0, 90); mask.AddArc(area.X, area.Bottom - r, r, r, 90, 90); mask.CloseFigure(); }
        g.SetClip(mask);
        g.FillRectangle(new SolidBrush(navy), area);
        float full = 144 * 108f / 72f; // whole 108dp canvas at this scale
        g.DrawImage(fgImg, area.X - (full - 144) / 2, area.Y - (full - 144) / 2, full, full);
        g.ResetClip();
    }
    lp.Save(Path.Combine(dir, "android-launcher-preview.png"), ImageFormat.Png);
}

// preview sheet: every frame at 1x on light and dark backgrounds, plus 4x zoom of the small ones
int sheetW = sizes.Sum() + 20 * sizes.Length + 20;
using (var sheet = new Bitmap(sheetW, 2 * 280 + 4 * 32 + 40))
using (var g = Graphics.FromImage(sheet))
{
    g.Clear(Color.White);
    g.FillRectangle(new SolidBrush(Color.FromArgb(32, 32, 32)), 0, 280, sheetW, 280);
    int x = 20;
    foreach (var f in frames)
    {
        g.DrawImageUnscaled(f.Bmp, x, 270 - f.Size);
        g.DrawImageUnscaled(f.Bmp, x, 550 - f.Size);
        x += f.Size + 20;
    }
    g.InterpolationMode = InterpolationMode.NearestNeighbor;
    g.PixelOffsetMode = PixelOffsetMode.Half;
    x = 20;
    foreach (var f in frames.Where(f => f.Size <= 32))
    {
        g.DrawImage(f.Bmp, x, 570, f.Size * 4, f.Size * 4);
        x += f.Size * 4 + 20;
    }
    sheet.Save(Path.Combine(dir, "icon-preview.png"), ImageFormat.Png);
}
Console.WriteLine("Wrote branding\\DCSNavLink.ico (" + string.Join(", ", sizes) + "), tray-64.png, badge-128.png, icon-preview.png");
