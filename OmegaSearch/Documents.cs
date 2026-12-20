using System.IO.Compression;
using System.Xml;
using OpenMcdf;

static class Documents {
    const int Limit=2000000;
    public static bool Eligible(Entry e)=>e.Size is >0 and <=67108864 &&
        e.Extension.ToLowerInvariant() is "pdf" or "doc" or "docx" or "xls" or "xlsx" or "ppt" or "pptx" or "txt" or "csv" or "rtf" or "md";
    public static string Read(string path){
        using var stream=File.OpenRead(path);
        if(stream.Length>67108864)return "";
        var result=new StringBuilder();
        var ext=Path.GetExtension(path).ToLowerInvariant();
        switch(ext){
            case ".pdf":
                using(var pdf=UglyToad.PdfPig.PdfDocument.Open(stream)){
                    foreach(var page in pdf.GetPages()){
                        result.AppendLine(UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor.ContentOrderTextExtractor.GetText(page));
                        if(result.Length>=Limit)break;
                    }
                }break;
            case ".xls":case ".xlsx":
                using(var book=ExcelDataReader.ExcelReaderFactory.CreateReader(stream)){
                    do{
                        result.AppendLine(book.Name);
                        while(result.Length<Limit&&book.Read()){
                            for(int i=0;i<book.FieldCount;i++)result.Append(book.GetValue(i)).Append(' ');
                            result.AppendLine();
                        }
                    }while(result.Length<Limit&&book.NextResult());
                }break;
            case ".docx":case ".pptx":
                using(var zip=new ZipArchive(stream)){
                    foreach(var part in zip.Entries.Where(e=>e.FullName=="word/document.xml"||e.FullName.StartsWith("ppt/slides/slide")&&e.FullName.EndsWith(".xml"))){
                        using var xml=XmlReader.Create(part.Open(),new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,MaxCharactersInDocument=64000000});
                        while(xml.Read()&&result.Length<Limit){
                            if(xml.NodeType==XmlNodeType.Text)result.Append(xml.Value);
                            if(xml.NodeType==XmlNodeType.EndElement&&xml.LocalName=="p")result.AppendLine();
                        }
                        if(result.Length>=Limit)break;
                    }
                }break;
            case ".rtf":
                using(var box=new System.Windows.Forms.RichTextBox()){box.LoadFile(stream,System.Windows.Forms.RichTextBoxStreamType.RichText);result.Append(box.Text);}break;
            case ".doc":case ".ppt":
                using(var cf=RootStorage.Open(stream)){
                    if(ext==".ppt")Slides(Data(cf,"PowerPoint Document"),result);
                    else Word(cf,result);
                }break;
            default:
                using(var reader=new StreamReader(stream)){
                    char[] buf=new char[Limit];return new string(buf,0,reader.ReadBlock(buf,0,buf.Length));
                }
        }
        return result.ToString(0,Math.Min(result.Length,Limit));
    }
    // MS-DOC FibRgFcLcb97.fcClx and the PlcPcd piece table.
    static byte[] Data(RootStorage cf,string name){using var s=cf.OpenStream(name); if(s.Length>67108864)throw new InvalidDataException();var data=new byte[s.Length];s.ReadExactly(data);return data;}
    static void Word(RootStorage cf,StringBuilder result){
        var doc=Data(cf,"WordDocument");
        if((doc[11]&1)!=0)return;
        var table=Data(cf,(doc[11]&2)!=0?"1Table":"0Table");
        int p=BitConverter.ToInt32(doc,418);
        while(table[p]==1)p+=3+BitConverter.ToUInt16(table,p+1);
        if(table[p++]!=2)return;
        int count=(BitConverter.ToInt32(table,p)-4)/12;p+=4;
        for(int i=0;i<count&&result.Length<Limit;i++){
            int n=BitConverter.ToInt32(table,p+4*i+4)-BitConverter.ToInt32(table,p+4*i);
            int pos=BitConverter.ToInt32(table,p+4*(count+1)+8*i+2);
            if((pos&0x40000000)!=0)result.Append(Encoding.GetEncoding(1252).GetString(doc,(pos&0x3fffffff)/2,n));
            else result.Append(Encoding.Unicode.GetString(doc,pos,checked(n*2)));
        }
    }
    static void Slides(byte[] data,StringBuilder result){
        int pos=0;
        while(pos<=data.Length-8&&result.Length<Limit){
            int type=BitConverter.ToUInt16(data,pos+2),length=BitConverter.ToInt32(data,pos+4);
            bool container=(data[pos]&15)==15;pos+=8;
            if(length<0||length>data.Length-pos)break;
            if(container)continue;
            if(type is 4000 or 4008)result.AppendLine((type==4000?Encoding.Unicode:Encoding.GetEncoding(1252)).GetString(data,pos,length));
            pos+=length;
        }
    }
}
