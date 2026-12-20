using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Windows.Input;
using System.Diagnostics;
using System.Text.Json;
using Forms=System.Windows.Forms;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;

partial class Finder:Window {
    readonly string savedFile=Path.Combine(Catalog.Home,"saved.json");
    readonly string darkFile=Path.Combine(Catalog.Home,"dark");
    readonly Forms.NotifyIcon tray=new();
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(1)};
    readonly List<Filter> saved=[];
    readonly CheckBox all=new(){Content="All types",IsChecked=true};
    readonly EventWaitHandle wake;
    CancellationTokenSource pending=new();
    string folder="",places="",status="";
    Entry[]? displayed;
    bool exit,dark,updating;
    [DllImport("user32")]static extern bool RegisterHotKey(nint window,int id,int modifiers,int key);
    [STAThread]static void Main(string[] args){
        if(args.Contains("--service")){System.ServiceProcess.ServiceBase.Run(new VolumeService());return;}
        using var mutex=new Mutex(true,@"Local\OMEGA SEARCH.UI",out bool first);
        using var signal=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\OMEGA SEARCH.Show");
        if(!first){signal.Set();return;}
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Directory.CreateDirectory(Catalog.Home);
        var app=new Application();
        var window=new Finder(signal);
        Catalog.Start();
        window.Show();if(args.Contains("--background"))window.Hide();
        app.Run();
    }
    Finder(EventWaitHandle signal){
        wake=signal;InitializeComponent();
        dark=File.Exists(darkFile);Colors();
        try{saved.AddRange(JsonSerializer.Deserialize<List<Filter>>(File.ReadAllText(savedFile))??[]);}catch{}
        Choice(all,"\uE8A9");
        string[] glyphs=["\uEB9F","\uEA90","\uE8A5","\uE80A","\uE7F4","\uE8D6","\uE714","\uE790","\uE8B7"];
        int icon=0;
        Types.Children.Add(all);
        foreach(string name in Search.Groups.Keys){
            var box=new CheckBox{Content=name,ToolTip=Search.Groups[name]};
            box.Click+=(_,_)=>{all.IsChecked=!Checked(Types).Any();Find();};
            Choice(box,glyphs[icon++]);Types.Children.Add(box);
        }
        all.Click+=(_,_)=>{all.IsChecked=true;foreach(var b in Boxes(Types))b.IsChecked=false;Ext.Clear();Find();};
        foreach(var t in new[]{Query,Ext,MinSize,MaxSize})t.TextChanged+=(_,_)=>Find();
        Inside.Click+=(_,_)=>Find();Since.SelectedDateChanged+=(_,_)=>Find();
        Folder.Click+=(_,_)=>{
            var dialog=new Microsoft.Win32.OpenFolderDialog();
            if(dialog.ShowDialog()==true){folder=dialog.FolderName;Find();}
        };
        Reset.Click+=(_,_)=>Apply(new(Query.Text,[],Catalog.Roots,"","","",null,"",false));
        Clear.Click+=(_,_)=>{Query.Clear();Query.Focus();};
        Open.Click+=(_,_)=>ActionFor(0);Reveal.Click+=(_,_)=>ActionFor(1);Copy.Click+=(_,_)=>ActionFor(2);
        Results.MouseDoubleClick+=(_,e)=>{if(e.OriginalSource is DependencyObject obj&&ItemsControl.ContainerFromElement(Results,obj) is DataGridRow)ActionFor(0);};
        Results.PreviewMouseRightButtonDown+=(_,e)=>{if(e.OriginalSource is DependencyObject obj&&ItemsControl.ContainerFromElement(Results,obj) is DataGridRow row&&!row.IsSelected)row.IsSelected=true;};
        Results.ContextMenu=new ContextMenu();
        foreach(var (label,i) in new[]{"Open file","Open containing folder","Copy path"}.Select((v,i)=>(v,i))){
            var item=new MenuItem{Header=label};item.Click+=(_,_)=>ActionFor(i);Results.ContextMenu.Items.Add(item);
        }
        Results.SelectionChanged+=(_,_)=>ShowPreview();SetupViews();SetupExtras();
        Save.Click+=(_,_)=>{saved.Insert(0,Current());if(saved.Count>30)saved.RemoveAt(30);File.WriteAllText(savedFile,JsonSerializer.Serialize(saved));Saved.Content=$"Favourites ({saved.Count})";};
        Saved.Click+=(_,_)=>{
            var menu=new ContextMenu{PlacementTarget=Saved};
            if(saved.Count==0)menu.Items.Add("No favourites");
            foreach(var f in saved){
                var item=new MenuItem{Header=$"{f.Query}  ·  {string.Join(", ",f.Types)} {f.Extensions}  {f.Folder}  {string.Join(" ",f.Roots)}"};
                item.Click+=(_,_)=>Apply(f);menu.Items.Add(item);
            }
            menu.IsOpen=true;
        };
        Theme.Click+=(_,_)=>{dark=!dark;Colors();if(dark)File.WriteAllText(darkFile,"");else File.Delete(darkFile);};
        Pause.Click+=(_,_)=>{Catalog.Pause=!Catalog.Pause;Pause.Content=Catalog.Pause?"Resume documents":"Pause documents";};
        Rescan.Click+=(_,_)=>Catalog.Rebuild=true;
        tray.Icon=System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!);tray.Text="OMEGA SEARCH";tray.Visible=true;
        tray.ContextMenuStrip=new Forms.ContextMenuStrip();
        tray.ContextMenuStrip.Items.Add("Show OMEGA SEARCH",null,(_,_)=>BringBack());
        tray.ContextMenuStrip.Items.Add("Exit",null,(_,_)=>{exit=true;Close();});
        tray.DoubleClick+=(_,_)=>BringBack();
        Closing+=(_,e)=>{if(!exit){e.Cancel=true;Hide();}else tray.Dispose();};
        SourceInitialized+=(_,_)=>{
            var handle=new WindowInteropHelper(this).Handle;
            RegisterHotKey(handle,1,3,70);
            HwndSource.FromHwnd(handle).AddHook((nint h,int msg,nint w,nint l,ref bool handled)=>{if(msg==0x312)BringBack();return 0;});
        };
        Loaded+=(_,_)=>Query.Focus();
        timer.Tick+=(_,_)=>Tick();timer.Start();
    }
    void BringBack(){Show();WindowState=WindowState.Normal;Activate();Query.Focus();Query.SelectAll();Tick();}
    void Colors(){
        foreach(var (key,value) in new[]{("Ink",dark?"#F5F5F7":"#1D1D1F"),("Paper",dark?"#242426":"#F2F2F7"),("Panel",dark?"#1C1C1E":"#FFFFFF"),("Line",dark?"#424245":"#DEDEE3")})
            Resources[key]=new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
        Theme.Content=dark?"Light mode":"Dark mode";
    }
    IEnumerable<CheckBox> Boxes(Panel panel)=>panel.Children.OfType<CheckBox>().Where(b=>b!=all);
    string[] Checked(Panel panel)=>Boxes(panel).Where(b=>b.IsChecked==true).Select(b=>(string)(b.Tag??b.Content)).ToArray();
    Filter Current()=>new(Query.Text,Checked(Types),Checked(Places),Ext.Text,MinSize.Text,MaxSize.Text,Since.SelectedDate,folder,Inside.IsChecked==true,Fuzzy.IsChecked==true);
    void Apply(Filter f){
        updating=true;
        foreach(var b in Boxes(Places))b.IsChecked=f.Roots.Contains((string)b.Tag);
        foreach(var b in Boxes(Types))b.IsChecked=f.Types.Contains((string)b.Content);
        all.IsChecked=f.Types.Length==0;Query.Text=f.Query;Ext.Text=f.Extensions;MinSize.Text=f.Minimum;MaxSize.Text=f.Maximum;
        Since.SelectedDate=f.Since;
        Advanced.Visibility=f.Since!=null||f.Extensions+f.Minimum+f.Maximum!=""?Visibility.Visible:Visibility.Collapsed;folder=f.Folder;Inside.IsChecked=f.Inside;Fuzzy.IsChecked=f.Fuzzy;updating=false;Find();
    }
    void Tick(){
        if(wake.WaitOne(0)){BringBack();return;}
        if(!IsVisible)return;
        var roots=Catalog.Roots;
        var key=string.Join("|",roots);
        bool changed=places!=key;
        if(changed){
            var off=Boxes(Places).Where(b=>b.IsChecked!=true).Select(b=>b.Tag).ToArray();
            Places.Children.Clear();places=key;
            foreach(var root in roots){
                string name=root==Catalog.Desktop?"Desktop":root==Catalog.Downloads?"Downloads":root;
                var box=new CheckBox{Content=name,Tag=root,ToolTip=root,IsChecked=!off.Contains(root)};
                box.Click+=(_,_)=>Find();Choice(box,name=="Desktop"?"\uE7F8":name=="Downloads"?"\uE896":"\uEDA2");Places.Children.Add(box);
            }
        }
        var now=Catalog.Status;
        Progress.Text=$"{Catalog.Items.Length:N0} files   ·   {now}";
        if(!comparing&&(changed||displayed!=Catalog.Items||Inside.IsChecked==true&&status!=now))Find();
        status=now;
    }
    Filter? lastFilter;
    Entry[]? lastSnapshot;
    List<Entry>? lastResult;
    async void Find(){
        if(updating)return;
        CancelComparison();
        Dupe.IsEnabled=false;
        remember.Stop();
        var f=Current();
        Folder.Content=folder==""?"Choose folder…":"Folder: "+Path.GetFileName(folder);Folder.ToolTip=folder;
        Hint.Visibility=f.Query==""?Visibility.Visible:Visibility.Hidden;
        Hint.Text=f.Inside?"Search names and document text…":"Search by filename…";
        pending.Cancel();pending.Dispose();pending=new();
        var token=pending.Token;
        var data=displayed=Catalog.Items;
        try{
            await Task.Delay(f.Inside?150:f.Fuzzy?75:22,token);
            var clock=Stopwatch.StartNew();
            var prior=lastResult;
            var narrow=lastSnapshot==data && lastFilter!=null && prior!=null && prior.Count<data.Length/3 && Search.CanNarrow(lastFilter,f);
            var matches=await Task.Run(()=>Search.Match(narrow?prior!.ToArray():data,f,f.Inside&&f.Query.Trim().Length>0?Catalog.Content(f.Query.Trim(),token):null,token),token);
            if(token.IsCancellationRequested)return;
            Count.Text=$"{matches.Count:N0} results   ·   {clock.ElapsedMilliseconds} ms";
            lastFilter=f;lastSnapshot=data;lastResult=matches;
            var selected=Results.SelectedItem as Entry;
            bool keep=selected!=null && await Task.Run(()=>matches.Contains(selected),token);
            if(token.IsCancellationRequested)return;
            Results.ItemsSource=Tiles.ItemsSource=matches;
            Dupe.IsEnabled=matches.Count>1;
            if(f.Query.Trim().Length>0)remember.Start();
            if(keep)Results.SelectedItem=Tiles.SelectedItem=selected;
            Empty.Visibility=matches.Count==0?Visibility.Visible:Visibility.Collapsed;
            Empty.Text=f.Roots.Length==0?"Choose a location in the sidebar":data.Length==0?"Waiting for indexed files…":"No matches. Try resetting filters.";
        }catch(OperationCanceledException){}catch(Exception ex){if(!token.IsCancellationRequested){
                Results.ItemsSource=Tiles.ItemsSource=null;
                Count.Text=ex is FormatException?"Check the size range":"Search unavailable";
                Empty.Visibility=Visibility.Visible;
                Empty.Text=ex is FormatException?"Enter valid minimum and maximum sizes in MB.":"Try again after indexing starts.";
            }}
    }
    void ActionFor(int action){
        if(Results.SelectedItem is not Entry e)return;
        try{
            if(action==2)Clipboard.SetText(string.Join(Environment.NewLine,Selected().Select(x=>x.Path)));
            else if(action==1)Process.Start("explorer.exe","/select,\""+e.Path+"\"");
            else Process.Start(new ProcessStartInfo(e.Path){UseShellExecute=true});
        }catch(Exception ex){MessageBox.Show(ex.Message,"OMEGA SEARCH");}
    }
    void ShowPreview(){
        bool active=Results.SelectedItem is Entry;
        NoSelection.Visibility=active?Visibility.Collapsed:Visibility.Visible;
        Open.IsEnabled=Copy.IsEnabled=Reveal.IsEnabled=active;
        TitleText.Text=Details.Text="";
        if(Results.SelectedItem is Entry e){
            TitleText.Text=e.Name;
            Details.Text=$"{e.DisplaySize}  ·  {e.Modified:d}\n\n{e.Path}";
        }
    }

    void Choice(CheckBox box,string glyph){
        box.Style=(Style)FindResource("Choice");
        box.Uid=glyph;
    }
    bool gridMode;
    void Mode(bool grid){
        gridMode=grid;
        ZoomPanel.Visibility=grid?Visibility.Visible:Visibility.Collapsed;
        Results.Visibility=grid?Visibility.Collapsed:Visibility.Visible;
        Tiles.Visibility=grid?Visibility.Visible:Visibility.Collapsed;
        foreach(var b in new[]{ListMode,GridMode}){
            bool selected=(b==GridMode)==grid;
            b.SetResourceReference(BackgroundProperty,selected?"Accent":"Panel");
            if(selected)b.Foreground=Brushes.White;
            else b.SetResourceReference(ForegroundProperty,"Ink");
        }
        if(Results.SelectedItem is Entry item){
            if(grid){Tiles.SelectedItem=item;Tiles.ScrollIntoView(item);}
            else Results.ScrollIntoView(item);
        }
    }
    void SetupViews(){
        Filters.Click+=(_,_)=>Advanced.Visibility=Advanced.IsVisible?Visibility.Collapsed:Visibility.Visible;
        Inspector.Click+=(_,_)=>Sidebar.Visibility=Sidebar.IsVisible?Visibility.Collapsed:Visibility.Visible;
        ListMode.Click+=(_,_)=>Mode(false);
        GridMode.Click+=(_,_)=>Mode(true);
        Tiles.ContextMenu=Results.ContextMenu;
        Tiles.SelectionChanged+=(_,_)=>{if(gridMode)Results.SelectedItem=Tiles.SelectedItem;};
        Tiles.PreviewMouseRightButtonDown+=(_,e)=>{
            if(e.OriginalSource is DependencyObject obj&&ItemsControl.ContainerFromElement(Tiles,obj) is ListBoxItem row&&!row.IsSelected)row.IsSelected=true;
        };
        Tiles.MouseDoubleClick+=(_,e)=>{
            if(e.OriginalSource is DependencyObject obj&&ItemsControl.ContainerFromElement(Tiles,obj) is ListBoxItem)ActionFor(0);
        };
        PreviewKeyDown+=(_,e)=>{
            if(Keyboard.Modifiers==ModifierKeys.Control){
                if(e.Key==Key.F){Query.Focus();Query.SelectAll();}
                else if(e.Key==Key.D1||e.Key==Key.D2)Mode(e.Key==Key.D2);
                else return;
            }else if(e.Key==Key.Escape){Query.Clear();Query.Focus();}
            else if(Results.IsKeyboardFocusWithin||Tiles.IsKeyboardFocusWithin){
                if(e.Key==Key.Enter)ActionFor(0);
                else if(e.Key==Key.Space)Sidebar.Visibility=Sidebar.IsVisible?Visibility.Collapsed:Visibility.Visible;
                else return;
            }else return;
            e.Handled=true;
        };
        ShowPreview();Mode(false);
    }
}
