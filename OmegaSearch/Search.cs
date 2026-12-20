record Filter(string Query,string[] Types,string[] Roots,string Extensions,string Minimum,string Maximum,DateTime? Since,string Folder,bool Inside);
static class Search {
    public static readonly Dictionary<string,string> Groups=new(){
        ["Images"]="jpg jpeg png tif tiff bmp webp gif heic svg",
        ["PDF"]="pdf",["Word"]="doc docx rtf",["Excel"]="xls xlsx csv",["PowerPoint"]="ppt pptx",
        ["Audio"]="mp3 wav aac flac m4a ogg wma",["Video"]="mp4 mkv avi mov wmv webm m4v",
        ["Design"]="cdr psd ai eps indd svg",["Archives"]="zip rar 7z tar gz"
    };
    public static bool CanNarrow(Filter before, Filter after) =>
        !before.Inside && !after.Inside && before.Query.Trim().Length>0 &&
        after.Query.Trim().StartsWith(before.Query.Trim(),StringComparison.OrdinalIgnoreCase) &&
        before.Types.SequenceEqual(after.Types) && before.Roots.SequenceEqual(after.Roots) &&
        before.Extensions==after.Extensions && before.Folder==after.Folder &&
        before.Minimum==after.Minimum && before.Maximum==after.Maximum && before.Since==after.Since;
    public static List<Entry> Match(Entry[] data,Filter f,HashSet<string>? hits,CancellationToken token){
        var extensions=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(string group in f.Types)if(Groups.TryGetValue(group,out string? value))extensions.UnionWith(value.Split(' '));
        foreach(string ext in f.Extensions.Split([' ',',',';'],StringSplitOptions.RemoveEmptyEntries))extensions.Add(ext.TrimStart('*','.'));
        double minimum=f.Minimum==""?0:double.Parse(f.Minimum)*1048576;
        double maximum=f.Maximum==""?double.MaxValue:double.Parse(f.Maximum)*1048576;
        if(!double.IsFinite(minimum)||!double.IsFinite(maximum)||minimum<0||maximum<minimum)throw new FormatException();
        long since=f.Since?.ToUniversalTime().Ticks??0;
        string q=f.Query.Trim();
        if(f.Roots.Length==0)return [];
        token.ThrowIfCancellationRequested();
        if(q.Length==0 && extensions.Count==0 && minimum==0 && maximum==double.MaxValue && since==0 && f.Folder=="" &&
           ReferenceEquals(data,Catalog.Items) && f.Roots.SequenceEqual(Catalog.Roots) && data.All(item=>Array.IndexOf(f.Roots,item.Root)>=0))
            return new List<Entry>(data);
        int parts=data.Length<100000?1:Math.Min(Environment.ProcessorCount,8);
        var blocks=new List<Entry>[parts];
        void Scan(int part){
        var lookup=extensions.GetAlternateLookup<ReadOnlySpan<char>>();
        var list=new List<Entry>();
        int start=(int)((long)data.Length*part/parts),end=(int)((long)data.Length*(part+1)/parts);
        for(int i=start;i<end;i++){
            var item=data[i];
            token.ThrowIfCancellationRequested();
            if(item.Size<minimum||item.Size>maximum||item.Ticks<since)continue;
            if(q.Length!=0&&!System.IO.Path.GetFileName(item.Path.AsSpan()).Contains(q.AsSpan(),StringComparison.OrdinalIgnoreCase)&&hits?.Contains(item.Path)!=true)continue;
            if(!(f.Roots.Length==1?f.Roots[0]==item.Root:Array.IndexOf(f.Roots,item.Root)>=0)||f.Folder!=""&&!Catalog.Under(item.Path,f.Folder))continue;
            if(extensions.Count!=0&&!lookup.Contains(System.IO.Path.GetExtension(item.Path.AsSpan()).TrimStart('.')))continue;
            list.Add(item);
        }
        blocks[part]=list;
        }
        if(parts==1){Scan(0);return blocks[0];}
        Parallel.For(0,parts,new ParallelOptions{CancellationToken=token},Scan);
        var result=new List<Entry>(blocks.Sum(block=>block.Count));
        foreach(var block in blocks)result.AddRange(block);
        return result;
    }
}
