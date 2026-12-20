record Filter(string Query,string[] Types,string[] Roots,string Extensions,string Minimum,string Maximum,DateTime? Since,string Folder,bool Inside,bool Fuzzy=false);
static class Search {
    public static readonly Dictionary<string,string> Groups=new(){
        ["Images"]="jpg jpeg png tif tiff bmp webp gif heic svg",
        ["PDF"]="pdf",["Word"]="doc docx rtf",["Excel"]="xls xlsx csv",["PowerPoint"]="ppt pptx",
        ["Audio"]="mp3 wav aac flac m4a ogg wma",["Video"]="mp4 mkv avi mov wmv webm m4v",
        ["Design"]="cdr psd psb ai eps indd svg",["Archives"]="zip rar 7z tar gz"
    };
    public static bool CanNarrow(Filter before, Filter after) =>
        !before.Fuzzy && !after.Fuzzy && !before.Inside && !after.Inside && before.Query.Trim().Length>0 &&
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
        var typo=f.Fuzzy&&q.Length is >=3 and <=63?new Typo(q):null;
        int parts=data.Length<100000?1:Math.Min(Environment.ProcessorCount,8);
        var blocks=new List<Entry>[parts];
        var secondary=new List<Entry>[parts];
        void Scan(int part){
        var lookup=extensions.GetAlternateLookup<ReadOnlySpan<char>>();
        var list=new List<Entry>();
        var near=secondary[part]=new();
        int start=(int)((long)data.Length*part/parts),end=(int)((long)data.Length*(part+1)/parts);
        for(int i=start;i<end;i++){
            var item=data[i];
            token.ThrowIfCancellationRequested();
            if(item.Size<minimum||item.Size>maximum||item.Ticks<since)continue;
            var name=item.Path.AsSpan(item.NameOffset);
            bool exact=q.Length==0||name.Contains(q.AsSpan(),StringComparison.OrdinalIgnoreCase)||hits?.Contains(item.Path)==true;
            if(!exact&&(typo==null||!typo.Matches(name)))continue;
            if(!(f.Roots.Length==1?f.Roots[0]==item.Root:Array.IndexOf(f.Roots,item.Root)>=0)||f.Folder!=""&&!Catalog.Under(item.Path,f.Folder))continue;
            if(extensions.Count!=0&&!lookup.Contains(System.IO.Path.GetExtension(name).TrimStart('.')))continue;
            (exact?list:near).Add(item);
        }
        blocks[part]=list;
        }
        if(parts==1){Scan(0);blocks[0].AddRange(secondary[0]);return blocks[0];}
        Parallel.For(0,parts,new ParallelOptions{CancellationToken=token},Scan);
        var result=new List<Entry>(blocks.Sum(block=>block.Count));
        foreach(var block in blocks)result.AddRange(block);
        foreach(var block in secondary)result.AddRange(block);
        return result;
    }
}

// Bit-parallel approximate substring search. One insertion, deletion,
// substitution or neighboring transposition is allowed in a filename.
sealed class Typo {
    readonly ulong[] masks=new ulong[128];
    readonly Dictionary<char,ulong> unicode=new();
    readonly ulong last;
    public Typo(string pattern){
        last=1UL<<(pattern.Length-1);
        for(int i=0;i<pattern.Length;i++){
            char c=char.ToUpperInvariant(pattern[i]);
            if(c<128)masks[c]|=1UL<<i;
            else unicode[c]=unicode.GetValueOrDefault(c)|(1UL<<i);
        }
    }
    public bool Matches(ReadOnlySpan<char> name){
        ulong exact=0,one=1,prior=0,prevMask=0;
        foreach(char ch in name){
            char c=ch>='a'&&ch<='z'?(char)(ch-32):ch<128?ch:char.ToUpperInvariant(ch);
            ulong mask=c<128?masks[c]:unicode.GetValueOrDefault(c);
            ulong next=((exact<<1)|1)&mask;
            ulong swap=((((prior<<1)|1)&mask)<<1)&prevMask;
            one=(((one<<1)|1)&mask)|exact|(exact<<1)|1|(next<<1)|swap;
            if((one&last)!=0)return true;
            prior=exact;exact=next;prevMask=mask;
        }
        return false;
    }
}

static class Duplicates {
    public static async Task<List<Entry>> Find(List<Entry> entries,CancellationToken token,IProgress<string>? progress=null){
        var results=new List<Entry>();
        int done=0,skipped=0;
        var groups=entries.GroupBy(e=>e.Size).Where(g=>g.Count()>1).ToList();
        int count=groups.Sum(g=>g.Count());
        foreach(var group in groups){
            var matches=new Dictionary<string,List<Entry>>();
            foreach(var entry in group){
                token.ThrowIfCancellationRequested();
                if(done++%25==0)progress?.Report($"Comparing {done:N0} of {count:N0}");
                try{
                    var info=new FileInfo(entry.Path);
                    if(!info.Exists||info.Length!=entry.Size||(info.Attributes&(FileAttributes.Offline|FileAttributes.ReparsePoint))!=0){skipped++;continue;}
                    using var stream=new FileStream(entry.Path,FileMode.Open,FileAccess.Read,FileShare.Read,131072,FileOptions.Asynchronous|FileOptions.SequentialScan);
                    string hash=Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(stream,token).ConfigureAwait(false));
                    if(!matches.TryGetValue(hash,out var list))matches[hash]=list=[];
                    list.Add(entry);
                }catch(IOException){skipped++;}catch(UnauthorizedAccessException){skipped++;}
            }
            foreach(var list in matches.Values)if(list.Count>1)results.AddRange(list);
        }
        progress?.Report($"{results.Count:N0} matching files · {skipped:N0} skipped");
        return results;
    }
}
