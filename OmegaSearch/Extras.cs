using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Diagnostics;
using System.Net.Http;
using System.Text.Json;
using System.Security.Cryptography;
using WpfToolkit.Controls;

partial class Finder {
    readonly DispatcherTimer remember=new(){Interval=TimeSpan.FromSeconds(1.5)};
    readonly List<Filter> recent=[];
    readonly string historyFile=Path.Combine(Catalog.Home,"recent.json");
    bool comparing;
    CancellationTokenSource? compare;
    List<Entry> Selected()=> (gridMode?Tiles.SelectedItems:Results.SelectedItems).Cast<Entry>().ToList();
    static void Option(ContextMenu menu,string name,Action action){
        var item=new MenuItem{Header=name};
        item.Click+=(_,_)=>action();
        menu.Items.Add(item);
    }
    static ContextMenu MenuFor(Button owner)=>new(){PlacementTarget=owner,Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom};
    static string Setting(string name)=>Path.Combine(Catalog.Home,name);
    static bool On(string name)=>File.Exists(Setting(name));
    static void Toggle(string name,bool value){
        if(value)File.WriteAllText(Setting(name),"1");else File.Delete(Setting(name));
    }
    void StoreHistory(){
        try{File.WriteAllText(historyFile,JsonSerializer.Serialize(recent));}catch(IOException){}
    }
    void SetupExtras(){
        Fuzzy.Click+=(_,_)=>Find();
        Zoom.ValueChanged+=(_,_)=>ResizeTiles();
        Tiles.Loaded+=(_,_)=>ResizeTiles();
        Tiles.IsVisibleChanged+=(_,_)=>{if(Tiles.IsVisible)Dispatcher.InvokeAsync(ResizeTiles);};
        ResizeTiles();
        try{recent.AddRange(JsonSerializer.Deserialize<List<Filter>>(File.ReadAllText(historyFile))??[]);}catch{}
        remember.Tick+=(_,_)=>{
            remember.Stop();
            var filter=Current();
            if(filter.Query.Trim()==""||On("private-search"))return;
            recent.RemoveAll(r=>string.Equals(r.Query,filter.Query,StringComparison.OrdinalIgnoreCase));
            recent.Insert(0,filter);
            if(recent.Count>25)recent.RemoveRange(25,recent.Count-25);
            StoreHistory();
        };
        History.Click+=(_,_)=>{
            var menu=MenuFor(History);
            foreach(var f in recent)Option(menu,f.Query,()=>Apply(f));
            if(recent.Count==0)menu.Items.Add("No recent searches");
            Option(menu,"Clear history",()=>{remember.Stop();recent.Clear();StoreHistory();});
            Option(menu,On("private-search")?"Enable history":"Pause history",()=>Toggle("private-search",!On("private-search")));
            menu.IsOpen=true;
        };
        Saved.PreviewMouseRightButtonUp+=(_,e)=>{
            var menu=MenuFor(Saved);
            foreach(var f in saved)Option(menu,"Remove "+f.Query+" "+string.Join(",",f.Types),()=>{
                saved.Remove(f);File.WriteAllText(savedFile,JsonSerializer.Serialize(saved));Saved.Content=$"Favourites ({saved.Count})";
            });
            if(saved.Count>0)menu.IsOpen=true;
            e.Handled=true;
        };
        Saved.ToolTip="Click to restore, right-click to remove";
        void CountSelected(){
            int n=gridMode?Tiles.SelectedItems.Count:Results.SelectedItems.Count;
            SelectedCount.Text=n==0?"":$"{n:N0} selected";Batch.IsEnabled=n>0;
        }
        Results.SelectionChanged+=(_,_)=>CountSelected();Tiles.SelectionChanged+=(_,_)=>CountSelected();
        CountSelected();
        Batch.Click+=(_,_)=>{
            var menu=MenuFor(Batch);
            Option(menu,"Copy paths",()=>ActionFor(2));
            Option(menu,"Copy files to folder…",CopyFiles);
            Option(menu,"Copy files to clipboard",()=>{
                var paths=new System.Collections.Specialized.StringCollection();
                paths.AddRange(Selected().Select(i=>i.Path).ToArray());
                try{Clipboard.SetFileDropList(paths);}catch(Exception ex){MessageBox.Show(ex.Message);}
            });
            menu.IsOpen=true;
        };
        Dupe.Click+=(_,_)=>CompareFiles();
        ToolsMenu.Click+=(_,_)=>{
            var menu=MenuFor(ToolsMenu);
            Option(menu,Catalog.Recognize?"Turn off OCR":"Enable OCR for scans and images",()=>{
                try{
                    bool enable=!Catalog.Recognize;
                    if(enable&&!Ocr.Available){MessageBox.Show("Install an OCR language in Windows Language settings first.");return;}
                    Toggle("ocr",enable);Catalog.Recognize=enable;Catalog.QueueOcr=enable;
                    if(enable)MessageBox.Show("OCR runs locally after document indexing. Select Document text to search the results.");
                }catch(Exception ex){MessageBox.Show(ex.Message);}
            });
            Option(menu,"Check GitHub for updates",()=>CheckUpdates(true));
            Option(menu,On("automatic")?"Disable automatic updates":"Enable automatic updates",()=>{
                bool enable=!On("automatic");Toggle("automatic",enable);if(enable)CheckUpdates(false);
            });
            Option(menu,"Clear thumbnail cache",()=>{
                string dir=Setting("thumbnails-v2");
                if(Directory.Exists(dir))foreach(var path in Directory.EnumerateFiles(dir,"*.png"))try{File.Delete(path);}catch(IOException){}
                OmegaSearch.Artwork.Clear();
            });
            menu.IsOpen=true;
        };
        Loaded+=(_,_)=>{if(On("automatic"))CheckUpdates(false);};
        var daily=new DispatcherTimer{Interval=TimeSpan.FromDays(1)};
        daily.Tick+=(_,_)=>{if(On("automatic"))CheckUpdates(false);};daily.Start();
    }
    void ResizeTiles(){
        int width=Zoom.Value switch{0=>118,2=>222,_=>156};
        Resources["TileWidth"]=(double)(width-22);
        Resources["PhotoWidth"]=(double)(width-32);
        Resources["PhotoHeight"]=(double)(width-58);
        var panel=FindPanel(Tiles);
        if(panel!=null)panel.ItemSize=new Size(width,width+20);
    }
    static VirtualizingWrapPanel? FindPanel(DependencyObject element){
        if(element is VirtualizingWrapPanel panel)return panel;
        for(int i=0;i<System.Windows.Media.VisualTreeHelper.GetChildrenCount(element);i++)
            if(FindPanel(System.Windows.Media.VisualTreeHelper.GetChild(element,i)) is {} result)return result;
        return null;
    }
    async void CopyFiles(){
        var selection=Selected();
        var folderDialog=new Microsoft.Win32.OpenFolderDialog();
        if(folderDialog.ShowDialog()!=true)return;
        string destination=folderDialog.FolderName;
        Batch.IsEnabled=false;
        int copied=await Task.Run(()=>{
            int n=0;
            foreach(var file in selection)try{File.Copy(file.Path,Path.Combine(destination,file.Name),false);n++;}
            catch(IOException){}catch(UnauthorizedAccessException){}
            return n;
        });
        Batch.IsEnabled=true;
        MessageBox.Show($"Copied {copied:N0}. Skipped {selection.Count-copied:N0} existing or inaccessible files.","OMEGA SEARCH");
    }
    void CancelComparison(){
        compare?.Cancel();compare=null;comparing=false;Dupe.Content="Find duplicates";
    }
    async void CompareFiles(){
        if(comparing){CancelComparison();Find();return;}
        if(lastResult is not {} source)return;
        comparing=true;
        using var cancel=compare=new CancellationTokenSource();
        Dupe.Content="Cancel comparison";
        var progress=new Progress<string>(value=>{if(compare==cancel)Count.Text=value;});
        try{
            var duplicates=await Task.Run(()=>Duplicates.Find(source,cancel.Token,progress),cancel.Token);
            if(compare!=cancel)return;
            Results.ItemsSource=Tiles.ItemsSource=duplicates;
            Empty.Visibility=duplicates.Count==0?Visibility.Visible:Visibility.Collapsed;
            Empty.Text="No identical files found";
            Dupe.Content="All results";
        }catch(OperationCanceledException){}
        catch(Exception ex){CancelComparison();MessageBox.Show(ex.Message);}
        finally{if(compare==cancel)compare=null;}
    }
    bool checking;
    async void CheckUpdates(bool manual){
        if(checking)return;
        checking=true;
        try{
            using var http=new HttpClient{Timeout=TimeSpan.FromMinutes(5)};
            http.DefaultRequestHeaders.UserAgent.ParseAdd("OmegaSearch/2.0");
            using var release=JsonDocument.Parse(await http.GetStringAsync("https://api.github.com/repos/pastemedia/Omega-Search/releases/latest"));
            var root=release.RootElement;
            var tag=root.GetProperty("tag_name").GetString()!;
            if(!Version.TryParse(tag.TrimStart('v'),out var version)||version<=typeof(Finder).Assembly.GetName().Version){
                if(manual)MessageBox.Show("You have the latest version.","OMEGA SEARCH");return;
            }
            var asset=root.GetProperty("assets").EnumerateArray().FirstOrDefault(a=>a.GetProperty("name").GetString()!.EndsWith("-Setup.exe",StringComparison.OrdinalIgnoreCase));
            if(asset.ValueKind==JsonValueKind.Undefined||!asset.TryGetProperty("digest",out var digest)||digest.GetString() is not string hash||!hash.StartsWith("sha256:"))
                throw new IOException("No verified installer is available for this version.");
            string url=asset.GetProperty("browser_download_url").GetString()!;
            if(!url.StartsWith("https://github.com/pastemedia/Omega-Search/releases/download/",StringComparison.Ordinal))throw new InvalidDataException();
            if(manual&&MessageBox.Show($"Download version {version}?","OMEGA SEARCH",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
            var path=Setting($"Update-{version}-{Guid.NewGuid():N}.exe");
            try{
                using(var download=await http.GetStreamAsync(url))
                using(var dst=File.Open(path,FileMode.CreateNew,FileAccess.Write))await download.CopyToAsync(dst);
                using(var src=File.OpenRead(path)){
                    if(!Convert.ToHexString(await SHA256.HashDataAsync(src)).Equals(hash[7..],StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Installer verification failed.");
                }
                if(MessageBox.Show($"Install verified download {version} and exit OMEGA SEARCH?","Update",MessageBoxButton.YesNo)==MessageBoxResult.Yes){
                    Process.Start(new ProcessStartInfo(path){UseShellExecute=true});exit=true;Close();return;
                }
            }catch{File.Delete(path);throw;}
            File.Delete(path);
        }catch(Exception ex){if(manual)MessageBox.Show(ex.Message,"Update unavailable");}
        finally{checking=false;}
    }
}
