using FileAttributes=System.IO.FileAttributes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Streams;
using System.Globalization;

namespace OmegaSearch;

// Only realized tiles request thumbnails. All cache access stays on the dispatcher.
public sealed class Artwork : Image
{
    public int Pixels { get; set; } = 24;
    static readonly SemaphoreSlim workers = new(3);
    static readonly Dictionary<string, ImageSource> cache = new();
    static readonly Queue<string> keys = new();
    CancellationTokenSource? request;

    public Artwork()
    {
        IsVisibleChanged += (_, _) => Refresh();
        Loaded += (_, _) => Refresh();
        Unloaded += (_, _) => { request?.Cancel(); Source = null; };
        DataContextChanged += (_, _) => Refresh();
    }

    static void Store(string key, ImageSource source)
    {
        if (!cache.TryAdd(key, source)) return;
        keys.Enqueue(key);
        while (keys.Count > 256) cache.Remove(keys.Dequeue());
    }

    static ImageSource Icon(string ext)
    {
        string label = ext.Length == 0 ? "FILE" : ext[..Math.Min(4,ext.Length)];
        string key = "icon:" + label;
        if (cache.TryGetValue(key, out var found)) return found;
        var color = label switch {
            "PDF" => "#E34943", "XLS" or "XLSX" or "CSV" => "#15965D",
            "MP3" or "WAV" or "M4A" or "FLAC" => "#E83777",
            "MP4" or "MOV" or "AVI" or "MKV" => "#805BDC",
            "JPG" or "JPEG" or "PNG" or "GIF" or "WEBP" or "HEIC" => "#008F9A",
            "ZIP" or "RAR" or "7Z" or "PPT" or "PPTX" => "#DB720C",
            "DOC" or "DOCX" or "TXT" => "#1673D6", _ => "#637994"
        };
        var fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        var group = new DrawingGroup();
        using (var g=group.Open()) {
            g.DrawGeometry(fill,null,Geometry.Parse("M 8,0 H 46 L 70,24 V 80 Q 70,88 62,88 H 8 Q 0,88 0,80 V 8 Q 0,0 8,0 Z"));
            g.DrawGeometry(new SolidColorBrush(Color.FromArgb(130,255,255,255)),null,Geometry.Parse("M46,0 V17 Q46,24 53,24 H70 Z"));
            var text = new FormattedText(label,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
                new Typeface("Segoe UI Bold"),label.Length>3?18:22,Brushes.White,1);
            g.DrawText(text,new Point((70-text.Width)/2,40));
        }
        var result = new DrawingImage(group);result.Freeze();Store(key,result);return result;
    }

    async void Refresh()
    {
        request?.Cancel();request?.Dispose();request=null;
        Source=null;
        if(!IsVisible || !IsLoaded || DataContext is not global::Entry file) return;
        var ext=file.Extension.ToUpperInvariant();
        Source=Icon(ext);
        if(Pixels<48 || !(" JPG JPEG PNG GIF BMP WEBP HEIC TIFF TIF MP4 AVI WMV MOV MKV M4V WEBM PDF ".Contains(" "+ext+" ")))return;
        var key=$"{Pixels}|{file.Ticks}|{file.Size}|{file.Path}";
        if(cache.TryGetValue(key,out var hit)){Source=hit;return;}
        request=new();
        var token=request.Token;
        int pixels=Pixels;
        try {
            await Task.Delay(100,token);
            await workers.WaitAsync(token);
            try {
                var bitmap=await Task.Run(()=>Read(file,pixels,token),token);
                if(bitmap!=null && !token.IsCancellationRequested){
                    Source=bitmap;
                    if(pixels<=224)Store(key,bitmap);
                }
            } finally {workers.Release();}
        } catch(Exception) { /* Keep the file icon for unavailable files and codecs. */ }
    }

    static async Task<BitmapSource?> Read(global::Entry entry,int pixels,CancellationToken token)
    {
        var attrs=File.GetAttributes(entry.Path);
        if((attrs&(FileAttributes.Offline|FileAttributes.ReparsePoint))!=0)return null;
        var file=await StorageFile.GetFileFromPathAsync(entry.Path).AsTask(token);
        using var buffer=new MemoryStream();
        if(entry.Extension.Equals("pdf",StringComparison.OrdinalIgnoreCase)){
            if(entry.Size>67108864)return null;
            var pdf=await PdfDocument.LoadFromFileAsync(file).AsTask(token);
            using var page=pdf.GetPage(0);
            using var output=new InMemoryRandomAccessStream();
            double scale=pixels/Math.Max(page.Size.Width,page.Size.Height);
            var options=new PdfPageRenderOptions{DestinationWidth=(uint)Math.Max(1,page.Size.Width*scale),DestinationHeight=(uint)Math.Max(1,page.Size.Height*scale)};
            await page.RenderToStreamAsync(output,options).AsTask(token);
            output.Seek(0);
            await output.AsStreamForRead().CopyToAsync(buffer,token);
        }else{
            using var thumb=await file.GetThumbnailAsync(ThumbnailMode.SingleItem,(uint)pixels,ThumbnailOptions.ResizeThumbnail).AsTask(token);
            if(thumb==null||thumb.Type!=ThumbnailType.Image||thumb.Size>8388608)return null;
            await thumb.AsStreamForRead().CopyToAsync(buffer,token);
        }
        token.ThrowIfCancellationRequested();
        buffer.Position=0;
        var image=new BitmapImage();
        image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;image.StreamSource=buffer;image.EndInit();
        image.Freeze();return image;
    }
}
