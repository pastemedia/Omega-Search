using Windows.Media.Ocr;
using Windows.Graphics.Imaging;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;

static class Ocr {
    public static bool Available => OcrEngine.TryCreateFromUserProfileLanguages()!=null;
    public static bool Candidate(string path)=>Path.GetExtension(path).ToLowerInvariant() is ".jpg" or ".jpeg" or ".tif" or ".tiff" or ".png" or ".bmp" or ".pdf";
    public static async Task<string> Read(string path,CancellationToken token){
        var engine=OcrEngine.TryCreateFromUserProfileLanguages()??throw new InvalidOperationException();
        var file=await StorageFile.GetFileFromPathAsync(path).AsTask(token);
        var result=new StringBuilder();
        async Task Recognize(IRandomAccessStream stream){
            stream.Seek(0);
            var decoder=await BitmapDecoder.CreateAsync(stream).AsTask(token);
            double factor=Math.Min(1,Math.Min(OcrEngine.MaxImageDimension,2400u)/(double)Math.Max(decoder.PixelWidth,decoder.PixelHeight));
            var transform=new BitmapTransform{ScaledWidth=Math.Max(1,(uint)(decoder.PixelWidth*factor)),ScaledHeight=Math.Max(1,(uint)(decoder.PixelHeight*factor))};
            using var bitmap=await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Gray8,BitmapAlphaMode.Ignore,transform,ExifOrientationMode.RespectExifOrientation,ColorManagementMode.DoNotColorManage).AsTask(token);
            var text=await engine.RecognizeAsync(bitmap).AsTask(token);
            result.AppendLine(text.Text);
        }
        if(Path.GetExtension(path).Equals(".pdf",StringComparison.OrdinalIgnoreCase)){
            var pdf=await PdfDocument.LoadFromFileAsync(file).AsTask(token);
            for(uint i=0;i<Math.Min(pdf.PageCount,50u);i++){
                token.ThrowIfCancellationRequested();
                using var page=pdf.GetPage(i);
                using var output=new InMemoryRandomAccessStream();
                double scale=2200/Math.Max(page.Size.Width,page.Size.Height);
                var options=new PdfPageRenderOptions{DestinationWidth=(uint)Math.Max(1,page.Size.Width*scale),DestinationHeight=(uint)Math.Max(1,page.Size.Height*scale)};
                await page.RenderToStreamAsync(output,options).AsTask(token);
                await Recognize(output);
            }
        }else{
            using var input=await file.OpenReadAsync().AsTask(token);
            await Recognize(input);
        }
        return result.ToString();
    }
}
