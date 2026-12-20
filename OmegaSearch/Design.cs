using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.RegularExpressions;

static class Design {
    const int Limit=8*1024*1024;
    public static bool Supports(string ext)=>ext.ToUpperInvariant() is "PSD" or "PSB" or "EPS" or "INDD" or "AI" or "CDR" or "SVG";
    static byte[] Block(Stream file,long start,int count){
        if(count<=0||count>Limit||start<0||start>file.Length-count)throw new InvalidDataException();
        file.Position=start;
        var bytes=new byte[count];file.ReadExactly(bytes);return bytes;
    }
    public static bool IsPdf(string path){
        using var f=File.OpenRead(path);
        return Block(f,0,5).AsSpan().SequenceEqual("%PDF-"u8);
    }
    public static byte[]? Extract(string path){
        using var f=File.OpenRead(path);
        if(f.Length<32)return null;
        byte[] head=Block(f,0,32);
        if(head.AsSpan(0,2).SequenceEqual("PK"u8)){
            using var zip=new ZipArchive(f);
            foreach(var part in zip.Entries.OrderByDescending(e=>e.Length)){
                string name=part.FullName.ToLowerInvariant();
                if(part.Length>Limit||part.Length<8||!(name.Contains("thumbnail")||name.Contains("preview"))||
                    !(name.EndsWith(".png")||name.EndsWith(".jpg")||name.EndsWith(".bmp")))continue;
                using var src=part.Open();
                byte[] data=new byte[part.Length];src.ReadExactly(data);return data;
            }
        }
        if(head.AsSpan(0,4).SequenceEqual("8BPS"u8)){
            long start=30L+BinaryPrimitives.ReadUInt32BigEndian(head.AsSpan(26));
            var size=BinaryPrimitives.ReadUInt32BigEndian(Block(f,start,4));
            long end=start+4+size;
            for(long pos=start+4;pos+12<=end && pos<start+67108864;){
                var h=Block(f,pos,7);
                if(!h.AsSpan(0,4).SequenceEqual("8BIM"u8))break;
                int id=BinaryPrimitives.ReadUInt16BigEndian(h.AsSpan(4));
                pos+=6+((h[6]+2)&~1);
                var length=BinaryPrimitives.ReadUInt32BigEndian(Block(f,pos,4));pos+=4;
                if((id==1036||id==1033)&&length>28&&length<Limit&&BinaryPrimitives.ReadInt32BigEndian(Block(f,pos,4))==1)
                    return Block(f,pos+28,(int)length-28);
                pos+=length+(length&1);
            }
        }
        if(BinaryPrimitives.ReadUInt32LittleEndian(head)==0xC6D3D0C5){
            int offset=BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(20));
            int length=BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(24));
            if(offset>0&&length>0)return Block(f,offset,length);
        }
        // InDesign and Illustrator often store JPEG thumbnails in XMP metadata.
        int n=(int)Math.Min(f.Length,4194304);
        foreach(long offset in new[]{0L,f.Length-n}.Distinct()){
            var data=Block(f,offset,n);
            if(data.AsSpan().IndexOf("GImg:image"u8)<0)continue;
            var m=Regex.Match(Encoding.ASCII.GetString(data),@"(?:xmpGImg|xapGImg):image(?:\s*=\s*[""']|>)([^<""']+)",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(200));
            if(m.Success)return Convert.FromBase64String(System.Net.WebUtility.HtmlDecode(m.Groups[1].Value));
        }
        return null;
    }
}
