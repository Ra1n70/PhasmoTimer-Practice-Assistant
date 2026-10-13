using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using PhasmoTimer;
using Localization = PhasmoTimer.Localization;

public sealed class Settings
{
    public string Language { get; set; } = Localization.Chinese;
    public bool Automatic { get; set; } = true;
    public bool Sound { get; set; } = false;
    public bool TrainingGhostVisible { get; set; } = false;
    public double Opacity { get; set; } = 1;
    public double BackgroundOpacity { get; set; } = 0.30;
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public int GhostSpeedPercent { get; set; } = 100;
    public int[] CooldownMilestones { get; set; } = { 20, 25 };
    public Dictionary<string,string> Hotkeys { get; set; } = new()
    {
        ["IncenseStart"] = "F6", ["HuntToggle"] = "F7",
        ["CrucifixStart"] = "F8", ["IncenseCancel"] = "F9",
        ["HuntCancel"] = "SHIFT+F7", ["CrucifixCancel"] = "SHIFT+F8",
        ["ResetAll"] = "SHIFT+F9", ["ToggleWindow"] = "SHIFT+F6", ["ToggleDetails"] = "SHIFT+F10", ["SpeedTap"] = "F10", ["SpeedClear"] = "SHIFT+F11"
    };
}
public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        string testSuffix=args.Contains("--smoke-test")?".Smoke."+Guid.NewGuid().ToString("N"):"";
        using var mutex = new Mutex(true, @"Local\PhasmoTimer.Desktop.v1"+testSuffix, out bool first);
        using var restore=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\PhasmoTimer.Restore.v1"+testSuffix);
        if(!first){restore.Set();return;}
        var app=new Application();
        var window=new TimerWindow(args);
        var listener=ThreadPool.RegisterWaitForSingleObject(restore,(_,_)=>window.Dispatcher.BeginInvoke(new System.Action(window.RestoreFromLaunch)),null,Timeout.Infinite,false);
        app.Run(window);
        listener.Unregister(null);
    }
}
public sealed class TimerWindow : Window
{
    [DllImport("user32.dll", SetLastError=true)] static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd, int id);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
    bool hotkeysEnabled;
    int gameProcessId;
    string hotkeyWarning="";
    readonly TimerEngine engine = new();
    readonly FootstepMeter footstepMeter = new();
    readonly TextBlock speedValue = new(), speedInfo = new(), speedHint = new();
    readonly TextBlock trainingLine = new();
    readonly GhostPracticeState practice = new();
    readonly CheckBox trainingSwitch = new();
    AutomaticReader? automaticReader;
    double? automaticSpeed;
    double speedReceived = -100;
    string speedDetail = "等待调查；F10 跟脚步敲";
    readonly Stopwatch monotonic = Stopwatch.StartNew();
    readonly Dictionary<TimerKind,(TextBlock Value,TextBlock Info,TextBlock Milestones)> cards = new();
    readonly Dictionary<int,string> actions = new();
    readonly HashSet<string> alerts = new();
    readonly CancellationTokenSource stopping = new();
    readonly TextBlock status = new(), notice = new(), syncError = new();
    readonly TextBlock events = new();
    readonly TextBlock hotkeyHelp = new();
    readonly TextBlock attemptSummary = new(), attemptDetails = new();
    readonly StackPanel incenseHistory = new();
    readonly Dictionary<long, TextBlock> incenseRows = new();
    string incenseRowIds = "";
    readonly StackPanel details = new(){Visibility=Visibility.Collapsed};
    readonly Border surface = new();
    readonly Settings settings;
    readonly string root = AppContext.BaseDirectory;
    readonly string settingsPath;
    readonly string logPath;
    readonly UiLocalizer localizer = new();
    readonly ComboBox languageChoice = new();
    readonly DispatcherTimer ticker = new() { Interval=TimeSpan.FromMilliseconds(100) };
    readonly bool smokeTest, smokeMismatch;
    string session = "", role = "未知", lastDetail = "", automaticError = "";
    bool connected, gameRunning, automaticIncense, automaticHunt, automaticCrucifix;
    bool autoHidden, userHidden;
    double lastHeartbeat = -100;
    double nextProcessCheck;
    IntPtr hwnd;
    public TimerWindow(string[] args)
    {
        smokeTest = args.Contains("--smoke-test");
        smokeMismatch=smokeTest&&args.Contains("--smoke-version-mismatch");
        Directory.CreateDirectory(Path.Combine(root,"logs"));
        settingsPath = Path.Combine(root,"settings.json");
        logPath = Path.Combine(root,"logs","desktop-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".jsonl");
        try { settings = File.Exists(settingsPath) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(settingsPath)) ?? new() : new(); }
        catch (Exception ex) { settings = new(); MessageBox.Show("配置文件无法读取，使用默认设置：\n"+ex.Message); }
        settings.Language = Localization.Normalize(settings.Language);
        settings.Hotkeys ??= new Settings().Hotkeys;
        foreach(var key in new[]{"SpeedTap","SpeedClear"})
            if(!settings.Hotkeys.ContainsKey(key))settings.Hotkeys[key]=new Settings().Hotkeys[key];
        if(!new[]{50,75,100,125,150}.Contains(settings.GhostSpeedPercent))settings.GhostSpeedPercent=100;

        if(smokeTest){settings.Automatic=true;settings.GhostSpeedPercent=100;settings.Language=Localization.Chinese;}
        settings.CooldownMilestones = Validate(settings.CooldownMilestones, new[]{20,25});
        if (!File.Exists(settingsPath)) File.WriteAllText(settingsPath, JsonSerializer.Serialize(settings,new JsonSerializerOptions{WriteIndented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping}));
        engine.AutomaticEnabled = settings.Automatic;
        Title="PhasmoTimer · 恐鬼症计时"; Width=270;
        SizeToContent=SizeToContent.Height; ResizeMode=ResizeMode.NoResize;
        WindowStyle=WindowStyle.None; AllowsTransparency=true; Background=Brushes.Transparent;
        Topmost=true; ShowActivated=false; ShowInTaskbar=false; Foreground=Brushes.White;
        Opacity=Math.Clamp(settings.Opacity,0.4,1); FontFamily=new FontFamily("Microsoft YaHei UI");
        WindowStartupLocation=WindowStartupLocation.Manual;
        double requestedLeft=settings.WindowLeft??SystemParameters.WorkArea.Right-Width-20;
        double requestedTop=settings.WindowTop??45;
        Left=Math.Clamp(double.IsFinite(requestedLeft)?requestedLeft:0,SystemParameters.VirtualScreenLeft,SystemParameters.VirtualScreenLeft+Math.Max(0,SystemParameters.VirtualScreenWidth-Width));
        Top=Math.Clamp(double.IsFinite(requestedTop)?requestedTop:45,SystemParameters.VirtualScreenTop,SystemParameters.VirtualScreenTop+Math.Max(0,SystemParameters.VirtualScreenHeight-240));
        var outer=new StackPanel{Margin=new Thickness(10,7,10,8)};
        surface.CornerRadius=new CornerRadius(9); surface.Child=outer;
        SetBackgroundOpacity(settings.BackgroundOpacity); Content=surface;
        var header=new Grid{Margin=new Thickness(0,0,0,3),Cursor=System.Windows.Input.Cursors.SizeAll,ToolTip="拖动移动窗口 · Shift+F6 显示/隐藏"};
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        var heading=new TextBlock{Text="恐鬼症计时",FontSize=11,Foreground=Brushes.LightGray,VerticalAlignment=VerticalAlignment.Center};
        heading.MouseLeftButtonDown+=(_,e)=>{if(e.ButtonState==System.Windows.Input.MouseButtonState.Pressed)DragMove();};
        header.Children.Add(heading);
        var headerButtons=new StackPanel{Orientation=Orientation.Horizontal};
        var expand=Button("⋯",()=>{}); expand.ToolTip="展开/收起设置与操作 · Shift+F10"; expand.Padding=new Thickness(6,0,6,0);
        expand.Click+=(_,_)=>Action("ToggleDetails");
        headerButtons.Children.Add(expand);
        var close=Button("×",Close); close.ToolTip="退出助手"; close.Padding=new Thickness(6,0,6,0); close.Margin=new Thickness(0);
        headerButtons.Children.Add(close); Grid.SetColumn(headerButtons,1); header.Children.Add(headerButtons); outer.Children.Add(header);
        status.FontSize=10; status.Foreground=Brushes.LightGray; status.Margin=new Thickness(0,0,0,5); outer.Children.Add(status);
        syncError.FontSize=11;syncError.Foreground=Brushes.Goldenrod;syncError.TextWrapping=TextWrapping.Wrap;syncError.Visibility=Visibility.Collapsed;outer.Children.Add(syncError);
        foreach(var kind in Enum.GetValues<TimerKind>())
        {
            var panel=new StackPanel{Margin=new Thickness(0,4,0,4)};
            var row=new Grid(); row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            var label=new TextBlock{Text=kind==TimerKind.Incense?"圣木":kind==TimerKind.Hunt?"猎杀":"十字架",FontSize=12,VerticalAlignment=VerticalAlignment.Center};
            label.ToolTip=kind==TimerKind.Incense?"F6 记录点燃；F9 取消最新一条":kind==TimerKind.Hunt?"F7 开始/结束；Shift+F7 取消":"F8 开始；Shift+F8 取消";
            row.Children.Add(label);
            var value=new TextBlock{Text="—",FontSize=22,FontWeight=FontWeights.SemiBold,FontFamily=new FontFamily("Consolas")};
            Grid.SetColumn(value,1);row.Children.Add(value);panel.Children.Add(row);
            var info=new TextBlock{FontSize=10,Foreground=Brushes.LightGray,TextTrimming=TextTrimming.CharacterEllipsis};
            var milestones=new TextBlock{FontSize=10,Foreground=Brushes.LightGray};
            panel.Children.Add(info); panel.Children.Add(milestones);
            foreach(var text in new[]{label,value,info,milestones})text.Effect=new System.Windows.Media.Effects.DropShadowEffect{Color=Colors.Black,Opacity=0.9,BlurRadius=3,ShadowDepth=1};
            outer.Children.Add(panel); cards[kind]=(value,info,milestones);
        }
        var speedRow=new Grid{Margin=new Thickness(0,4,0,0)};
        speedRow.ColumnDefinitions.Add(new ColumnDefinition());speedRow.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        speedRow.Children.Add(new TextBlock{Text="鬼速",FontSize=12,VerticalAlignment=VerticalAlignment.Center,ToolTip="自动：最近约1秒的位移估算，受停顿、转弯和网络同步影响。手动：F10 跟每声脚步敲；Shift+F11 清空脚步测量。"});
        speedValue.FontSize=20;speedValue.FontFamily=new FontFamily("Consolas");speedValue.FontWeight=FontWeights.SemiBold;Grid.SetColumn(speedValue,1);speedRow.Children.Add(speedValue);outer.Children.Add(speedRow);
        speedInfo.FontSize=10;speedInfo.Foreground=Brushes.LightGray;speedInfo.TextTrimming=TextTrimming.CharacterEllipsis;outer.Children.Add(speedInfo);
        speedHint.FontSize=11;speedHint.TextWrapping=TextWrapping.Wrap;speedHint.Visibility=Visibility.Collapsed;
        outer.Children.Add(speedHint);
        foreach(var text in new[]{speedValue,speedInfo,speedHint})text.Effect=new System.Windows.Media.Effects.DropShadowEffect{Color=Colors.Black,Opacity=.9,BlurRadius=3,ShadowDepth=1};
        attemptSummary.FontSize=11; attemptSummary.Foreground=Brushes.LightGoldenrodYellow; attemptSummary.TextWrapping=TextWrapping.Wrap;
        attemptSummary.Margin=new Thickness(0,3,0,2);
        attemptSummary.Effect=new System.Windows.Media.Effects.DropShadowEffect{Color=Colors.Black,Opacity=0.9,BlurRadius=3,ShadowDepth=1};
        outer.Children.Add(attemptSummary);
        trainingLine.FontSize=12;trainingLine.Foreground=Brushes.LightSkyBlue;trainingLine.TextWrapping=TextWrapping.Wrap;
        trainingLine.Margin=new Thickness(0,4,0,0);trainingLine.Visibility=Visibility.Collapsed;
        trainingLine.ToolTip="练习模式：直接读取本局鬼种，支持单人、主机和客机。关闭开关立即隐藏并停止鬼种读取。";
        trainingLine.Effect=new System.Windows.Media.Effects.DropShadowEffect{Color=Colors.Black,Opacity=.9,BlurRadius=3,ShadowDepth=1};
        outer.Children.Add(trainingLine);
        details.Visibility=Visibility.Collapsed; details.Margin=new Thickness(0,7,0,0);
        outer.Children.Add(new ScrollViewer{Content=details,MaxHeight=Math.Max(150,SystemParameters.WorkArea.Height-320),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        details.Children.Add(new TextBlock{Text="语言",FontSize=11,Margin=new Thickness(0,0,0,3)});
        languageChoice.Items.Add(new ComboBoxItem{Content="简体中文",Tag=Localization.Chinese});
        languageChoice.Items.Add(new ComboBoxItem{Content="English",Tag=Localization.English});
        languageChoice.SelectedIndex=settings.Language==Localization.English?1:0;
        languageChoice.Width=125;languageChoice.HorizontalAlignment=HorizontalAlignment.Left;languageChoice.Margin=new Thickness(0,0,0,8);
        languageChoice.SelectionChanged+=(_,_)=>SetLanguage((string)((ComboBoxItem)languageChoice.SelectedItem).Tag);
        details.Children.Add(languageChoice);
        trainingSwitch.Content="练习模式：显示鬼种";trainingSwitch.Foreground=Brushes.White;
        trainingSwitch.Margin=new Thickness(0,0,0,7);trainingSwitch.IsChecked=settings.TrainingGhostVisible;
        trainingSwitch.Checked+=(_,_)=>SetTraining(true);trainingSwitch.Unchecked+=(_,_)=>SetTraining(false);
        details.Children.Add(trainingSwitch);
        details.Children.Add(new TextBlock{Text="点燃记录 · 180 秒后移除",FontSize=11,Foreground=Brushes.White});
        details.Children.Add(new ScrollViewer{Content=incenseHistory,MaxHeight=125,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        attemptDetails.FontSize=11; attemptDetails.Foreground=Brushes.LightGoldenrodYellow; attemptDetails.TextWrapping=TextWrapping.Wrap; attemptDetails.Margin=new Thickness(0,6,0,5); details.Children.Add(new ScrollViewer{Content=attemptDetails,MaxHeight=125,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        notice.FontSize=10; notice.TextWrapping=TextWrapping.Wrap; notice.Foreground=Brushes.Goldenrod; details.Children.Add(notice);
        foreach(var kind in Enum.GetValues<TimerKind>())
        {
            var buttons=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,7,0,0)};
            buttons.Children.Add(new TextBlock{Text=kind==TimerKind.Incense?"圣木":kind==TimerKind.Hunt?"猎杀":"十字架",Width=52,FontSize=11,VerticalAlignment=VerticalAlignment.Center});
            buttons.Children.Add(Button(kind==TimerKind.Incense?"记录点燃":kind==TimerKind.Hunt?"开始/结束":"开始/重计",()=>Manual(kind)));
            buttons.Children.Add(Button("取消",()=>Cancel(kind))); details.Children.Add(buttons);
        }
        var speedButtons=new WrapPanel{Margin=new Thickness(0,7,0,0)};
        speedButtons.Children.Add(Button("脚步 F10",()=>Action("SpeedTap")));speedButtons.Children.Add(Button("清空脚步",()=>Action("SpeedClear")));details.Children.Add(speedButtons);
        details.Children.Add(new TextBlock{Text="难度鬼速倍率（手动选择）",FontSize=10,Margin=new Thickness(0,7,0,2)});
        var factor=new ComboBox{ItemsSource=new[]{"50%","75%","100%","125%","150%"},SelectedIndex=Array.IndexOf(new[]{50,75,100,125,150},settings.GhostSpeedPercent),Width=95,HorizontalAlignment=HorizontalAlignment.Left};
        factor.SelectionChanged+=(_,_)=>{settings.GhostSpeedPercent=new[]{50,75,100,125,150}[factor.SelectedIndex];Tick();};details.Children.Add(factor);
        details.Children.Add(new TextBlock{Text="100% 倍率参考",FontSize=11,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,5,0,2)});
        foreach(var referenceLine in new[]{
            ("偏慢：低于 1.6 m/s",Brushes.LightSkyBlue),
            ("接近正常：1.6～1.8 m/s",Brushes.LightGreen),
            ("偏快：高于 1.8 m/s",Brushes.Goldenrod),
            ("视线加速也会偏快",Brushes.Goldenrod)})
            details.Children.Add(new TextBlock{Text=referenceLine.Item1,FontSize=10,Foreground=referenceLine.Item2});
        details.Children.Add(new TextBlock{Text="按所选倍率折算；数据不足或节拍不稳时隐藏。\nF10 跟脚步敲，至少 6 次。",FontSize=10,Foreground=Brushes.LightGray,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,3,0,0)});

        var controls=new WrapPanel{Margin=new Thickness(0,7,0,0)};
        controls.Children.Add(Button("启动游戏",LaunchGame)); controls.Children.Add(Button("全重置",()=>Action("ResetAll"))); controls.Children.Add(Button("快捷键",ShowHotkeys)); details.Children.Add(controls);
        hotkeyHelp.FontSize=11; hotkeyHelp.LineHeight=18; hotkeyHelp.Foreground=Brushes.White; hotkeyHelp.TextWrapping=TextWrapping.Wrap; hotkeyHelp.Margin=new Thickness(0,8,0,3); hotkeyHelp.Visibility=Visibility.Collapsed; details.Children.Add(hotkeyHelp);
        var auto=new CheckBox{Content="自动同步",IsChecked=settings.Automatic,Foreground=Brushes.White,Margin=new Thickness(0,7,0,0)};
        auto.Checked+=(_,_)=>SetAutomatic(true); auto.Unchecked+=(_,_)=>SetAutomatic(false); details.Children.Add(auto);
        var sound=new CheckBox{Content="十字架冷却声音提醒",IsChecked=settings.Sound,Foreground=Brushes.White,Margin=new Thickness(0,5,0,0)};
        sound.Checked+=(_,_)=>settings.Sound=true; sound.Unchecked+=(_,_)=>settings.Sound=false; sound.ToolTip="十字架消耗后，到 20、25 秒各提醒一次；猎杀结束后停止计时，圣木只记录点燃时间。"; details.Children.Add(sound);
        details.Children.Add(new TextBlock{Text="背景透明度",FontSize=10,Margin=new Thickness(0,7,0,0)});
        var opacity=new Slider{Minimum=0.05,Maximum=0.85,Value=Math.Clamp(settings.BackgroundOpacity,0.05,0.85),Margin=new Thickness(0,4,0,0)};
        opacity.ValueChanged+=(_,_)=>SetBackgroundOpacity(opacity.Value); details.Children.Add(opacity);
        events.FontSize=10; events.Foreground=Brushes.LightGray; events.TextWrapping=TextWrapping.Wrap; events.Margin=new Thickness(0,7,0,0); details.Children.Add(events);
        ApplyLanguage();
        SourceInitialized+=(_,_)=>{hwnd=new WindowInteropHelper(this).Handle; HwndSource.FromHwnd(hwnd).AddHook(Hook); UpdateHotkeys();};
        Closed+=(_,_)=>{ ticker.Stop(); SaveSettings(); stopping.Cancel(); foreach(var id in actions.Keys) UnregisterHotKey(hwnd,id); };
        ticker.Tick+=(_,_)=>Tick(); ticker.Start();
        automaticReader=new AutomaticReader(e => Dispatcher.InvokeAsync(() => { connected=true; Receive(e); }), stopping.Token){TrainingEnabled=settings.TrainingGhostVisible};
        if(!smokeTest)_=Task.Run(() => automaticReader.Run());
        if(smokeTest)
        {
            Loaded+=(_,_)=>{
                double now=monotonic.Elapsed.TotalSeconds;
                engine.Start(TimerKind.Incense,now-115,"自动",DateTimeOffset.UtcNow.AddSeconds(-115));
                engine.Start(TimerKind.Incense,now-35,"手动",DateTimeOffset.UtcNow.AddSeconds(-35));
                engine.Start(TimerKind.Crucifix,now-70);
                engine.Start(TimerKind.Hunt,now-60);engine.EndHunt(now-25);engine.Start(TimerKind.Hunt,now);
                if(smokeMismatch){connected=true;lastHeartbeat=now;automaticError="游戏更新后版本尚未适配；自动同步停用，F6 / F7 / F8 手动计时可用。";}
                automaticSpeed=1.7;speedReceived=now;speedDetail="自动位移估算 · 测试数据";
                Tick();
                var end=new DispatcherTimer{Interval=TimeSpan.FromSeconds(4)};
                end.Tick+=(_,_)=>{ end.Stop(); SaveSmokeResult(); Close(); }; end.Start(); };
        }
    }
    static int[] Validate(int[]? values,int[] fallback)=>values is {Length:>0} && values.All(v=>v>0&&v<=3600)?values.Distinct().OrderBy(v=>v).ToArray():fallback;
    Button Button(string text,Action run)
    {
        var b=new Button{Content=text,Padding=new Thickness(9,4,9,4),Margin=new Thickness(0,0,7,0),Background=new SolidColorBrush(Color.FromRgb(48,58,74)),Foreground=Brushes.White,BorderThickness=new Thickness(0)};
        b.Click+=(_,_)=>run();return b;
    }
    public void RestoreFromLaunch()
    {
        userHidden=false;autoHidden=false;Show();Activate();Log("window_restore","double_click");
    }
    void SetBackgroundOpacity(double value)
    {
        settings.BackgroundOpacity=Math.Clamp(value,0.05,0.85);
        double visibleOpacity=details.Visibility==Visibility.Visible?Math.Max(0.65,settings.BackgroundOpacity):settings.BackgroundOpacity;
        surface.Background=new SolidColorBrush(Color.FromArgb((byte)Math.Round(visibleOpacity*255),12,18,25));
    }
    void SaveSettings()
    {
        if(smokeTest)return;
        settings.WindowLeft=Left;settings.WindowTop=Top;
        try{File.WriteAllText(settingsPath,JsonSerializer.Serialize(settings,new JsonSerializerOptions{WriteIndented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping}));}catch(IOException){}
    }
    void ApplyLanguage()
    {
        FontFamily=new FontFamily(settings.Language==Localization.English?"Segoe UI":"Microsoft YaHei UI");
        localizer.Apply(this,settings.Language);
    }
    void SetLanguage(string language)
    {
        settings.Language=Localization.Normalize(language);
        Tick();SaveSettings();
    }
    void SetAutomatic(bool enabled){ settings.Automatic=enabled;engine.AutomaticEnabled=enabled; }
    void SetTraining(bool enabled)
    {
        settings.TrainingGhostVisible=enabled;practice.Clear();
        if(automaticReader!=null)automaticReader.TrainingEnabled=enabled;
        Tick();SaveSettings();
    }
    void UpdateTraining(double now)
    {
        trainingLine.Visibility=settings.TrainingGhostVisible?Visibility.Visible:Visibility.Collapsed;
        string? name=automaticError.Length==0?practice.Current(settings.TrainingGhostVisible,role,now):null;
        string message=name??(automaticError.Length>0?"读取不可用":"等待调查 / 鬼种数据");
        localizer.SetText(trainingLine,TextBlock.TextProperty,(role=="客机"?"客机参考：":"练习鬼种：")+message,settings.Language);
        string tooltip=role=="客机"?"客机显示同步的行为类型；拟魂可能显示正在模仿的鬼种。关闭开关即隐藏并停止读取。":
            "练习模式：直接显示本局原始鬼种。单人、主机均可用；关闭开关即隐藏并停止读取。";
        localizer.SetText(trainingLine,FrameworkElement.ToolTipProperty,tooltip,settings.Language);
    }
    void PruneIncense(double now)
    {
        foreach(var record in engine.PruneIncense(now))LogIncense("incense_expired",record,now);
    }
    void LogIncense(string action,IncenseRecord record,double now)
        =>LogData(action,new{RecordId=record.Id,IgnitedUtc=record.IgnitedUtc,record.Source,AgeSeconds=record.Elapsed(now)});
    void LogAttempt()
    {
        if(engine.LastAttempt is { } snapshot)
        {
            LogData("attempt_intervals",snapshot);
            if(snapshot.Kind==TimerKind.Hunt && engine.HuntHistory.LastOrDefault() is { } hunt)
                LogData("hunt_timing",hunt);
        }
    }
    void Manual(TimerKind kind)
    {
        double now=monotonic.Elapsed.TotalSeconds;PruneIncense(now);
        if(kind==TimerKind.Hunt&&!engine[kind].Hunting){footstepMeter.Reset();automaticSpeed=null;}
        if(kind==TimerKind.Hunt)engine.ToggleHunt(now);else engine.Start(kind,now);
        ClearAlerts(kind);Log("manual",kind.ToString());
        if(kind==TimerKind.Incense)LogIncense("incense_record",engine.IncenseRecords.Last(),now);
        else if(kind==TimerKind.Crucifix||engine[kind].Hunting)LogAttempt();
        Tick();
    }
    void CancelIncense(long id)
    {
        double now=monotonic.Elapsed.TotalSeconds;PruneIncense(now);
        var record=engine.IncenseRecords.FirstOrDefault(r=>r.Id==id) ?? (engine.LatestIgnition?.Id==id?engine.LatestIgnition:null);
        if(record!=null&&engine.CancelIncense(id))LogIncense("incense_cancelled",record,now);
        Tick();
    }
    void Cancel(TimerKind kind)
    {
        PruneIncense(monotonic.Elapsed.TotalSeconds);
        if(kind==TimerKind.Incense){if(engine.LatestIgnition is { } latest)CancelIncense(latest.Id);}
        else engine.Cancel(kind);
        ClearAlerts(kind);Log("cancel",kind.ToString());Tick();
    }
    void ClearAlerts(TimerKind kind)=>alerts.RemoveWhere(x=>x.StartsWith(kind+":",StringComparison.Ordinal));
    void Action(string name)
    {
        switch(name)
        {
            case "IncenseStart":Manual(TimerKind.Incense);break; case "HuntToggle":Manual(TimerKind.Hunt);break;
            case "CrucifixStart":Manual(TimerKind.Crucifix);break;case "IncenseCancel":Cancel(TimerKind.Incense);break;
            case "HuntCancel":Cancel(TimerKind.Hunt);break;case "CrucifixCancel":Cancel(TimerKind.Crucifix);break;
            case "SpeedTap":
                if(footstepMeter.Tap(monotonic.Elapsed.TotalSeconds)){Tick();if(footstepMeter.Estimate() is {} estimate)LogData("speed_tap",estimate);}
                break;
            case "SpeedClear":footstepMeter.Reset();Tick();Log("speed_clear","manual");break;
            case "ResetAll":footstepMeter.Reset();automaticSpeed=null;engine.Reset();alerts.Clear();Log("reset","manual");break;
            case "ToggleDetails":details.Visibility=details.Visibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible;SetBackgroundOpacity(settings.BackgroundOpacity);Tick();break;
            case "ToggleWindow":userHidden=!userHidden;if(userHidden)Hide();else{autoHidden=false;Show();}break;
        }
    }
    void UpdateHotkeys()
    {
        if(hwnd==IntPtr.Zero)return;
        GetWindowThreadProcessId(GetForegroundWindow(),out uint foregroundPid);
        bool enabled=smokeTest||foregroundPid==Environment.ProcessId||(gameProcessId>0&&foregroundPid==gameProcessId);
        if(enabled==hotkeysEnabled)return;
        hotkeysEnabled=enabled;
        if(enabled)Register();
        else {foreach(var id in actions.Keys)UnregisterHotKey(hwnd,id);actions.Clear();}
    }
    void Register()
    {
        hotkeyWarning="";
        int id=1;var failures=new List<string>();
        foreach(var pair in settings.Hotkeys)
        {
            try
            {
                uint mods=0x4000; uint key=0;
                foreach(var token in pair.Value.ToUpperInvariant().Split('+',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries))
                    if(token=="CTRL")mods|=2;else if(token=="ALT")mods|=1;else if(token=="SHIFT")mods|=4;else if(token=="WIN")mods|=8;
                    else key=(uint)System.Windows.Input.KeyInterop.VirtualKeyFromKey(Enum.Parse<System.Windows.Input.Key>(token,true));
                if(key==0||!RegisterHotKey(hwnd,id,mods,key)) failures.Add(pair.Value);
                else actions[id]=pair.Key;
            }
            catch {failures.Add(pair.Value);}
            id++;
        }
        if(failures.Count>0){hotkeyWarning="快捷键冲突："+string.Join("、",failures);Log("hotkey_failure",hotkeyWarning);}
    }
    IntPtr Hook(IntPtr handle,int message,IntPtr wParam,IntPtr lParam,ref bool handled)
    {if(message==0x0312&&actions.TryGetValue(wParam.ToInt32(),out var action)){Action(action);handled=true;}return IntPtr.Zero;}
    void Tick()
    {
        double now=monotonic.Elapsed.TotalSeconds;
        if(now>=nextProcessCheck)
        {
            nextProcessCheck=now+1;
            var processes=Process.GetProcessesByName("Phasmophobia");bool running=processes.Length>0||smokeMismatch;gameProcessId=processes.Length>0?processes[0].Id:0;foreach(var p in processes)p.Dispose();
            if(gameRunning&&!running){footstepMeter.Reset();automaticSpeed=null;engine.Reset();alerts.Clear();role="未知";if(!userHidden){Hide();autoHidden=true;}}
            if(!gameRunning&&running&&autoHidden&&!userHidden){Show();autoHidden=false;}
            gameRunning=running;
        }
        UpdateHotkeys();
        PruneIncense(now);
        if(smokeMismatch)lastHeartbeat=now;
        bool live=connected&&now-lastHeartbeat<4;
        status.ToolTip=gameRunning?"游戏运行中 · "+role+" · "+(live?"只读同步已连接":"等待自动同步"):"游戏未运行 · 可手动计时";
        status.Text=gameRunning?role+" · "+(settings.Automatic?(live?"自动同步":"等待同步"):"手动模式"):"游戏未运行 · 手动可用";
        if(!live)notice.Text="未获得实时事件；手动快捷键可用。Shift+F6 显示 / 隐藏。";
        else notice.Text="自动监测：圣木 "+(automaticIncense?"就绪":"不可用")+" · 猎杀 "+(automaticHunt?"就绪":"不可用")+" · 十字架 "+(automaticCrucifix?"就绪":"不可用")+"（游戏内准确性待验证）";
        bool failed=gameRunning&&live&&settings.Automatic&&automaticError.Length>0;
        syncError.Text=automaticError;syncError.Visibility=failed?Visibility.Visible:Visibility.Collapsed;
        if(failed){status.Text="自动同步不可用 · 手动可用";status.ToolTip=automaticError;notice.Text=automaticError;}
        if(hotkeyWarning.Length>0){status.Text+=" · 按键冲突";notice.Text=hotkeyWarning;}
        foreach(var pair in cards)
        {
            var kind=pair.Key;var s=engine[kind];double elapsed=kind==TimerKind.Hunt&&!s.Hunting?s.LastHuntDuration:s.Elapsed(now);var card=pair.Value;
            card.Value.Text=!s.Active?"—":TimeSpan.FromSeconds(elapsed).ToString(@"mm\:ss\.f");
            card.Value.Foreground=kind==TimerKind.Hunt&&s.Hunting?Brushes.Salmon:Brushes.White;
            card.Info.Text=s.Source+(kind==TimerKind.Hunt&&s.Active?(s.Hunting?" · 猎杀中":" · 已结束"):"");
            if(kind==TimerKind.Incense&&engine.IncenseRecords.LastOrDefault() is { } latest)
                card.Info.Text=latest.Source+" · 点燃 "+latest.IgnitedUtc.ToLocalTime().ToString("HH:mm:ss")+" · "+engine.IncenseRecords.Count+" 条";
            card.Info.ToolTip=card.Info.Text;
            card.Info.Visibility=s.Active?Visibility.Visible:Visibility.Collapsed;
            if(kind==TimerKind.Hunt)
            {
                card.Milestones.Text="记录实际持续时间，不预测结束";
                card.Milestones.Visibility=s.Active&&s.Hunting?Visibility.Visible:Visibility.Collapsed;
                continue;
            }
            if(kind==TimerKind.Incense){card.Milestones.Visibility=Visibility.Collapsed;continue;}
            var marks=settings.CooldownMilestones;
            card.Milestones.Text=kind==TimerKind.Hunt&&s.Hunting?"记录实际持续时间，不预测结束":string.Join("   ",marks.Select(t=>t+"s："+(!s.Active?"—":elapsed>=t?"已到":Math.Ceiling(t-elapsed)+"s")));
            card.Milestones.Visibility=s.Active?Visibility.Visible:Visibility.Collapsed;
            if(s.Active&&!(kind==TimerKind.Hunt&&s.Hunting))
                foreach(var t in marks)
                    if(elapsed>=t&&alerts.Add(kind+":"+t)&&settings.Sound)System.Media.SystemSounds.Asterisk.Play();
        }
        UpdateSpeed(now);
        UpdateRecords(now);
        UpdateTraining(now);
        events.Text=lastDetail;
        ApplyLanguage();
    }
    void UpdateSpeed(double now)
    {
        if(smokeTest&&automaticSpeed.HasValue)speedReceived=now;
        double? speed=null;string info;bool fresh=true;
        if(footstepMeter.LastTap is {} tap && (now-tap<10 || !settings.Automatic || automaticSpeed==null))
        {
            var estimate=footstepMeter.Estimate();fresh=now-tap<3;
            if(estimate==null)info="脚步采集中 "+footstepMeter.TapCount+"/6 · F10";
            else if(!estimate.Stable)info="脚步节拍不稳 · 请清空后重测";
            else {speed=estimate.MetresPerSecond;info=(fresh?"脚步估算":"上次脚步估算")+" · "+estimate.Bpm.ToString("0")+" BPM";}
        }
        else if(settings.Automatic && automaticSpeed.HasValue && now-speedReceived<1.5)
        {speed=automaticSpeed;info=speedDetail;}
        else info=settings.Automatic?(speedDetail.StartsWith("自动")?"自动数据已过期；F10 跟脚步敲":speedDetail):"F10 跟每声脚步敲 · 至少 6 次";
        speedValue.Text=speed.HasValue?speed.Value.ToString("0.00")+" m/s":"—";
        speedValue.Foreground=fresh?Brushes.White:Brushes.LightGray;
        if(speed.HasValue && settings.GhostSpeedPercent!=100)
            info+=" · 折算100% "+(speed.Value*100/settings.GhostSpeedPercent).ToString("0.00");
        speedInfo.Text=info;speedInfo.ToolTip=info;
        var comparison=SpeedReference.Compare(speed,settings.GhostSpeedPercent);
        speedHint.Visibility=comparison==null?Visibility.Collapsed:Visibility.Visible;
        if(comparison is {} reference)
        {
            string label=reference.Band switch{SpeedBand.Slow=>"偏慢",SpeedBand.Normal=>"正常",_=>"偏快"};
            speedHint.Text=(fresh?"":"上次：")+label;
            if(reference.Band==SpeedBand.Fast)speedHint.Text+=" · 可能加速";
            speedHint.Foreground=!fresh?Brushes.LightGray:reference.Band==SpeedBand.Slow?Brushes.LightSkyBlue:reference.Band==SpeedBand.Normal?Brushes.LightGreen:Brushes.Goldenrod;
            speedHint.ToolTip="当前鬼速倍率 "+settings.GhostSpeedPercent+"%（手动选择）；正常参考区间 "+
                (1.6*settings.GhostSpeedPercent/100).ToString("0.00")+"～"+(1.8*settings.GhostSpeedPercent/100).ToString("0.00")+
                " m/s。折算100%："+reference.Normalized.ToString("0.00")+" m/s。偏快可能来自视线加速或特殊增益，不能单凭速度判定鬼种。";
        }
    }
    void UpdateRecords(double now)
    {
        string ids=string.Join(",",engine.IncenseRecords.Select(r=>r.Id));
        if(ids!=incenseRowIds||incenseHistory.Children.Count==0)
        {
            incenseRowIds=ids;incenseHistory.Children.Clear();incenseRows.Clear();
            if(engine.IncenseRecords.Count==0)incenseHistory.Children.Add(new TextBlock{Text="暂无记录 · F6 记录 / F9 取消最新",FontSize=11,Foreground=Brushes.LightGray,Margin=new Thickness(0,5,0,5)});
            foreach(var record in engine.IncenseRecords.Reverse())
            {
                var row=new DockPanel{Margin=new Thickness(0,5,0,0),LastChildFill=true};
                long id=record.Id;var cancel=Button("取消",()=>CancelIncense(id));cancel.FontSize=10;cancel.Padding=new Thickness(5,2,5,2);cancel.Margin=new Thickness(5,0,0,0);
                DockPanel.SetDock(cancel,Dock.Right);row.Children.Add(cancel);
                var text=new TextBlock{FontSize=11,Foreground=Brushes.White,VerticalAlignment=VerticalAlignment.Center};row.Children.Add(text);
                incenseRows[id]=text;incenseHistory.Children.Add(row);
            }
        }
        foreach(var record in engine.IncenseRecords)
        {
            incenseRows[record.Id].Text="#"+record.Id+"  "+record.IgnitedUtc.ToLocalTime().ToString("HH:mm:ss")+"  · "+record.Elapsed(now).ToString("0.0")+"s";
            incenseRows[record.Id].ToolTip=record.Source+"点燃；180 秒后移出列表，仍用于下一次猎杀间隔。";
        }
        string Format(double? seconds)=>seconds.HasValue?seconds.Value.ToString("0.0")+"s":"—";
        var latest=engine.HuntHistory.LastOrDefault();
        attemptSummary.Text="猎杀间隔  "+Format(latest?.SinceHuntEnd)+"\n点燃→猎杀  "+Format(latest?.Incense?.Seconds);
        attemptSummary.ToolTip="上次猎杀结束→本次开始；最近一次未取消的点燃→本次开始。开始时冻结，不判定圣木是否生效。\n"+
            (latest==null?"等待完整的猎杀开始记录；接入时已猎杀不补算。":"记录于 "+latest.StartedUtc.ToLocalTime().ToString("HH:mm:ss")+" · "+latest.Source)+
            "\n展开查看最近5次；未知间隔显示 —。";
        attemptSummary.Visibility=Visibility.Visible;
        attemptDetails.Text="最近5次猎杀 · 开始时冻结\n"+
            (latest==null?"暂无完整开始记录":string.Join("\n",engine.HuntHistory.Reverse().Select(r=>
                r.StartedUtc.ToLocalTime().ToString("HH:mm:ss")+" · "+r.Source+"\n间隔 "+Format(r.SinceHuntEnd)+" · 点燃 "+Format(r.Incense?.Seconds))));
        attemptDetails.Visibility=Visibility.Visible;
    }
    void Receive(BridgeEvent e)
    {
        if(session!=e.Session){practice.Clear();footstepMeter.Reset();automaticSpeed=null;engine.Reset();alerts.Clear();session=e.Session;Log("bridge_session",session);}
        if(automaticError!=e.AutomaticError){automaticError=e.AutomaticError;if(automaticError.Length>0)Log("automatic_unavailable",automaticError);}
        role=e.Role;lastHeartbeat=monotonic.Elapsed.TotalSeconds;
        if(e.Kind=="training")
        {
            practice.Observe(settings.TrainingGhostVisible?e.TrainingGhostId:null,e.InInvestigation,monotonic.Elapsed.TotalSeconds);
            UpdateTraining(monotonic.Elapsed.TotalSeconds);return;
        }
        automaticIncense=e.IncenseReady;automaticHunt=e.HuntReady;automaticCrucifix=e.CrucifixReady;
        if(role is not ("单人" or "主机" or "客机"))practice.Clear();
        if(e.Kind=="speed"){automaticSpeed=e.GhostSpeed;speedDetail=e.SpeedDetail;speedReceived=monotonic.Elapsed.TotalSeconds;return;}
        if(e.Kind=="hunt_start"&&settings.Automatic){footstepMeter.Reset();automaticSpeed=null;}
        if(e.Kind=="hunt_end"&&settings.Automatic){LogData("speed_hunt_end",new{AutomaticObservedSpeed=automaticSpeed,Footsteps=footstepMeter.Estimate(),Role=role});automaticSpeed=null;}
        if(e.Kind=="status"){File.WriteAllText(Path.Combine(root,"sync-status.json"),JsonSerializer.Serialize(e)); if(!e.IncenseReady&&!e.HuntReady&&!e.CrucifixReady)lastDetail=e.Detail;return;}
        lastDetail=e.Detail;Log("auto_"+e.Kind,e.Detail);
        if(e.Kind=="reset"){practice.Clear();UpdateTraining(monotonic.Elapsed.TotalSeconds);if(settings.Automatic){footstepMeter.Reset();automaticSpeed=null;engine.Reset();alerts.Clear();}return;}
        double now=monotonic.Elapsed.TotalSeconds;
        double age=Math.Max(0,(DateTime.UtcNow.Ticks-e.UtcTicks)/(double)TimeSpan.TicksPerSecond);
        double started=now-age;
        TimerKind kind=e.Kind=="incense"?TimerKind.Incense:e.Kind=="crucifix"?TimerKind.Crucifix:TimerKind.Hunt;
        if(!new[]{"incense","crucifix","hunt_start","hunt_end"}.Contains(e.Kind))return;
        PruneIncense(now);
        if(engine.ApplyAutomatic(kind,e.Session+":"+e.Sequence,e.Kind=="hunt_start",started,now,e.Baseline,new DateTimeOffset(e.UtcTicks,TimeSpan.Zero)))
        {
            ClearAlerts(kind);
            if(kind==TimerKind.Incense)LogIncense("incense_record",engine.IncenseRecords.Last(),now);
            else if(e.Kind is "hunt_start" or "crucifix")LogAttempt();
            if(e.Kind=="hunt_end"&&e.PreviousHuntSeconds>0&&engine[kind].LastHuntDuration==0)lastDetail+="（上次猎杀 "+e.PreviousHuntSeconds.ToString("0.0")+" 秒）";
            // Old snapshot milestones should not all beep when reconnecting.
            var milestones=kind==TimerKind.Incense?Array.Empty<int>():settings.CooldownMilestones;
            foreach(var t in milestones.Where(t=>age>=t))alerts.Add(kind+":"+t);
        }
    }
    void LaunchGame()
    {
        if(gameRunning)return;
        try{Process.Start(new ProcessStartInfo("steam://rungameid/739630"){UseShellExecute=true});}
        catch(Exception ex){MessageBox.Show(Localization.Translate("无法启动游戏："+ex.Message,settings.Language));}
    }
    void ShowHotkeys()
    {
        var names=new Dictionary<string,string>
        {
            ["IncenseStart"]="记录圣木点燃",["HuntToggle"]="猎杀开始 / 结束",
            ["CrucifixStart"]="十字架开始 / 重计",["IncenseCancel"]="取消最新圣木",
            ["HuntCancel"]="取消猎杀",["CrucifixCancel"]="取消十字架",
            ["ResetAll"]="全部重置",["ToggleWindow"]="显示 / 隐藏窗口",["ToggleDetails"]="展开 / 收起面板",["SpeedTap"]="跟脚步敲 / 测速",["SpeedClear"]="清空脚步测量"
        };
        hotkeyHelp.Text=string.Join("\n",settings.Hotkeys.Select(p=>(names.TryGetValue(p.Key,out var name)?name:p.Key)+"："+p.Value.Replace("SHIFT+","Shift＋").Replace("CTRL+","Ctrl＋").Replace("ALT+","Alt＋").Replace("WIN+","Win＋")));
        hotkeyHelp.Visibility=hotkeyHelp.Visibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible;
        ApplyLanguage();
    }
    void Log(string action,string detail)
    {try{File.AppendAllText(logPath,JsonSerializer.Serialize(new{Utc=DateTime.UtcNow,Action=action,Detail=detail})+Environment.NewLine);}catch(IOException){}}
    void LogData(string action,object detail)
    {try{File.AppendAllText(logPath,JsonSerializer.Serialize(new{Utc=DateTime.UtcNow,Action=action,Detail=detail})+Environment.NewLine);}catch(IOException){}}
    void SaveSmokeResult()
    {
        SavePreview(smokeMismatch?"ui-version-mismatch-preview.png":"ui-preview.png");
        details.Visibility=Visibility.Visible;SetBackgroundOpacity(settings.BackgroundOpacity);UpdateLayout();if(!smokeMismatch)SavePreview("ui-expanded-preview.png");
        ShowHotkeys();UpdateLayout();if(!smokeMismatch)SavePreview("ui-hotkeys-preview.png");ShowHotkeys();
        details.Visibility=Visibility.Collapsed;SetBackgroundOpacity(settings.BackgroundOpacity);UpdateLayout();
        automaticSpeed=null;
        footstepMeter.Reset();double sampleNow=monotonic.Elapsed.TotalSeconds;
        for(int i=0;i<7;i++)footstepMeter.Tap(sampleNow-3.6+i*0.6);
        Tick();SavePreview("ui-speed-tap-preview.png");
        double? tapEstimate=footstepMeter.Estimate()?.MetresPerSecond;
        if(tapEstimate is null || Math.Abs(tapEstimate.Value-1/0.675)>0.00001)throw new InvalidOperationException("Footstep UI smoke estimate failed");
        bool slowHint=speedHint.Visibility==Visibility.Visible&&speedHint.Text.Contains("偏慢");
        Action("SpeedClear");bool speedCleared=footstepMeter.TapCount==0;
        int savedPercent=settings.GhostSpeedPercent;bool savedAutomatic=settings.Automatic;
        settings.Automatic=true;settings.GhostSpeedPercent=150;automaticSpeed=2.55;
        Tick();bool normalizedHint=speedHint.Text=="正常"&&speedHint.ToolTip.ToString()!.Contains("150%");
        if(!smokeMismatch)SavePreview("ui-speed-normalized-preview.png");
        automaticSpeed=4.5;Tick();bool fastHint=speedHint.Text.Contains("偏快")&&speedHint.Text.Contains("可能加速");
        if(!smokeMismatch)SavePreview("ui-speed-fast-preview.png");
        automaticSpeed=null;Tick();bool missingHintHidden=speedHint.Visibility==Visibility.Collapsed;
        settings.GhostSpeedPercent=savedPercent;settings.Automatic=savedAutomatic;Tick();
        if(!slowHint||!normalizedHint||!fastHint||!missingHintHidden)throw new InvalidOperationException("Speed hint UI acceptance failed");
        // Exercise the same Receive path used by real automatic events, including >180s ignition.
        double fixtureNow=monotonic.Elapsed.TotalSeconds;
        var fixtureUtc=DateTimeOffset.UtcNow;
        void AutoFixture(string kind,int sequence,double age,bool baseline=false)=>Receive(new BridgeEvent {
            Session="smoke-hunt-timing",Sequence=sequence,Kind=kind,UtcTicks=fixtureUtc.AddSeconds(-age).UtcTicks,
            Role="测试",Detail="模拟间隔事件",Baseline=baseline,AutomaticError=automaticError,IncenseReady=true,HuntReady=true,CrucifixReady=true });
        settings.Automatic=true;
        AutoFixture("incense",1,0);
        // Shift the ignition back before pruning, as an actual event observed earlier would be.
        engine.Reset();
        engine.ApplyAutomatic(TimerKind.Incense,"smoke-old-ignition",false,fixtureNow-260,fixtureNow-260,
            ignitedUtc:fixtureUtc.AddSeconds(-260));
        AutoFixture("hunt_start",2,210); AutoFixture("hunt_end",3,190); AutoFixture("hunt_start",4,0);
        Tick();
        bool huntTimingVisible=attemptSummary.Text.Contains("猎杀间隔  190.0s")&&attemptSummary.Text.Contains("点燃→猎杀  260.0s")&&engine.HuntHistory.Count==2;
        string frozenTiming=attemptSummary.Text;
        AutoFixture("crucifix",5,0);Tick();
        bool huntTimingFrozen=attemptSummary.Text==frozenTiming;
        settings.Automatic=savedAutomatic;
        if(!huntTimingVisible||!huntTimingFrozen)throw new InvalidOperationException("Automatic hunt timing UI failed");
        if(!smokeMismatch)SavePreview("ui-hunt-timing-preview.png");
        details.Visibility=Visibility.Visible;SetBackgroundOpacity(settings.BackgroundOpacity);Tick();
        if(!smokeMismatch)SavePreview("ui-hunt-history-preview.png");
        details.Visibility=Visibility.Collapsed;SetBackgroundOpacity(settings.BackgroundOpacity);
        double finishedNow=monotonic.Elapsed.TotalSeconds;
        engine.Cancel(TimerKind.Hunt);engine.Start(TimerKind.Hunt,finishedNow-53);engine.EndHunt(finishedNow-20);
        Tick();string stoppedHunt=cards[TimerKind.Hunt].Value.Text;
        if(!smokeMismatch)SavePreview("ui-hunt-ended-preview.png");
        Tick();bool huntStopped=stoppedHunt=="00:33.0"&&cards[TimerKind.Hunt].Value.Text==stoppedHunt&&
            cards[TimerKind.Hunt].Info.Text.Contains("已结束")&&cards[TimerKind.Hunt].Milestones.Visibility==Visibility.Collapsed;
        if(!huntStopped)throw new InvalidOperationException("Hunt end display must freeze at duration, not count cooldown");
        int incenseBefore=engine.IncenseRecords.Count;Action("IncenseCancel");int incenseAfter=engine.IncenseRecords.Count;
        bool expiredIgnitionCancelled=engine.LatestIgnition==null&&engine.HuntHistory.All(r=>r.Incense==null)&&attemptSummary.Text.Contains("点燃→猎杀  —");
        if(!expiredIgnitionCancelled)throw new InvalidOperationException("Expired ignition cancellation UI failed");
        string savedAutomaticError=automaticError;automaticError="";
        // Practice UI exercises the real event handler and the actual checkbox.
        trainingSwitch.IsChecked=true;
        Receive(new BridgeEvent{Session=session,Kind="training",Role="单人",SinglePlayer=true,InInvestigation=true,TrainingGhostId=2});Tick();
        bool practiceVisible=trainingLine.Visibility==Visibility.Visible&&trainingLine.Text=="练习鬼种：幻影 Phantom";
        if(!smokeMismatch)SavePreview("ui-training-preview.png");
        trainingSwitch.IsChecked=false;Tick();
        bool practiceOff=trainingLine.Visibility==Visibility.Collapsed&&automaticReader!.TrainingEnabled==false;
        trainingSwitch.IsChecked=true;
        Receive(new BridgeEvent{Session=session,Kind="training",Role="客机",SinglePlayer=false,InInvestigation=true,TrainingGhostId=9});Tick();
        bool practiceGuestVisible=trainingLine.Text=="客机参考：恶魔 Demon";
        if(!smokeMismatch)SavePreview("ui-training-guest-preview.png");
        Receive(new BridgeEvent{Session=session,Kind="training",Role="主机",InInvestigation=true,TrainingGhostId=19});Tick();
        bool practiceHostVisible=trainingLine.Text=="练习鬼种：幻妖 Obake";
        trainingSwitch.IsChecked=false;
        Receive(new BridgeEvent{Session=session,Kind="training",Role="客机",InInvestigation=true,TrainingGhostId=9});Tick();
        bool practiceGuestOff=trainingLine.Visibility==Visibility.Collapsed&&practice.Current(true,"客机",monotonic.Elapsed.TotalSeconds)==null;
        trainingSwitch.IsChecked=true;
        Receive(new BridgeEvent{Session=session,Kind="reset",Role="单人"});Tick();
        bool practiceReset=trainingLine.Text=="练习鬼种：等待调查 / 鬼种数据";
        trainingSwitch.IsChecked=false;
        if(!practiceVisible||!practiceOff||!practiceGuestVisible||!practiceHostVisible||!practiceGuestOff||!practiceReset)throw new InvalidOperationException("Practice switch UI failed");
        // Switch while a hunt runs: timer, role, history and practice state must survive.
        engine.Start(TimerKind.Hunt,monotonic.Elapsed.TotalSeconds-12);
        trainingSwitch.IsChecked=true;
        Receive(new BridgeEvent{Session=session,Kind="training",Role="客机",InInvestigation=true,TrainingGhostId=30});Tick();
        int historyBeforeLanguage=engine.HuntHistory.Count;
        double startBeforeLanguage=engine[TimerKind.Hunt].Started;
        string roleBeforeLanguage=role;
        languageChoice.SelectedIndex=1;
        bool englishUi=settings.Language==Localization.English && trainingLine.Text=="Guest reference: Deildegast" &&
            trainingSwitch.Content.ToString()=="Practice: show ghost type" && attemptSummary.Text.Contains("Hunt interval") &&
            cards[TimerKind.Hunt].Info.Text.Contains("Hunting") && !Title.Contains("恐鬼");
        ShowHotkeys();
        bool englishHotkeys=hotkeyHelp.Text.Contains("Record incense ignition: F6") && !hotkeyHelp.Text.Contains("圣木");
        ShowHotkeys();
        // Regression: Receive runs between 100ms ticks. Inspect immediately, before Tick can hide a wrong-language assignment.
        bool practiceLanguageStable=true,obamboChinese=false,obamboEnglish=false;
        int trainingEventChecks=0;
        bool HasChinese(string text)=>System.Text.RegularExpressions.Regex.IsMatch(text,"[\u4e00-\u9fff]");
        EventHandler observeTrainingText=(_,_)=>{
            if(settings.Language==Localization.English && HasChinese(trainingLine.Text))practiceLanguageStable=false;
        };
        EventHandler observeTrainingTooltip=(_,_)=>{
            if(settings.Language==Localization.English && HasChinese(trainingLine.ToolTip?.ToString()??""))practiceLanguageStable=false;
        };
        var textChanges=System.ComponentModel.DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty,typeof(TextBlock));
        var tooltipChanges=System.ComponentModel.DependencyPropertyDescriptor.FromProperty(FrameworkElement.ToolTipProperty,typeof(TextBlock));
        textChanges.AddValueChanged(trainingLine,observeTrainingText);tooltipChanges.AddValueChanged(trainingLine,observeTrainingTooltip);
        try
        {
            foreach(int selectedLanguage in new[]{1,0,1})
            {
                languageChoice.SelectedIndex=selectedLanguage;
                for(int i=0;i<12;i++)
                {
                    int ghost=i%2==0?27:30;
                    Receive(new BridgeEvent{Session=session,Kind="training",Role="客机",InInvestigation=true,TrainingGhostId=ghost});
                    string expected=Localization.Translate("客机参考："+GhostPracticeMemory.Name(ghost),settings.Language);
                    practiceLanguageStable &= trainingLine.Text==expected;
                    if(settings.Language==Localization.English)practiceLanguageStable &= !HasChinese(trainingLine.ToolTip!.ToString()!);
                    trainingEventChecks++;
                    if(ghost==27 && selectedLanguage==0)obamboChinese |= trainingLine.Text=="客机参考：奥班博 Obambo";
                    if(ghost==27 && selectedLanguage==1)obamboEnglish |= trainingLine.Text=="Guest reference: Obambo";
                    if(i==0&&!smokeMismatch)SavePreview(selectedLanguage==0?"ui-obambo-chinese-preview.png":"ui-obambo-english-preview.png");
                    Tick();practiceLanguageStable &= trainingLine.Text==expected;
                }
            }
            Receive(new BridgeEvent{Session=session,Kind="training",Role="客机",InInvestigation=false,TrainingGhostId=27});
            practiceLanguageStable &= trainingLine.Text=="Guest reference: Waiting for investigation / ghost data";
            trainingSwitch.IsChecked=false;
            Receive(new BridgeEvent{Session=session,Kind="training",Role="客机",InInvestigation=true,TrainingGhostId=27});
            practiceLanguageStable &= trainingLine.Visibility==Visibility.Collapsed && !HasChinese(trainingLine.Text);
            trainingSwitch.IsChecked=true;
            Receive(new BridgeEvent{Session=session,Kind="training",Role="客机",InInvestigation=true,TrainingGhostId=30});
            practiceLanguageStable &= trainingLine.Text=="Guest reference: Deildegast";
        }
        finally
        {
            textChanges.RemoveValueChanged(trainingLine,observeTrainingText);tooltipChanges.RemoveValueChanged(trainingLine,observeTrainingTooltip);
        }
        if(!practiceLanguageStable||!obamboChinese||!obamboEnglish)throw new InvalidOperationException("Training event language must remain selected before the next tick");
        if(!smokeMismatch){SavePreview("ui-english-preview.png");details.Visibility=Visibility.Visible;SetBackgroundOpacity(settings.BackgroundOpacity);SavePreview("ui-english-expanded-preview.png");}
        languageChoice.SelectedIndex=0;
        bool chineseRestored=trainingLine.Text=="客机参考：界灵 Deildegast" && trainingSwitch.Content.ToString()=="练习模式：显示鬼种" && attemptSummary.Text.Contains("猎杀间隔");
        bool languageKeepsState=engine.HuntHistory.Count==historyBeforeLanguage && engine[TimerKind.Hunt].Started==startBeforeLanguage && engine[TimerKind.Hunt].Hunting && role==roleBeforeLanguage;
        trainingSwitch.IsChecked=false;details.Visibility=Visibility.Collapsed;SetBackgroundOpacity(settings.BackgroundOpacity);Tick();
        automaticError=savedAutomaticError;Tick();
        if(!englishUi||!englishHotkeys||!chineseRestored||!languageKeepsState)throw new InvalidOperationException("Runtime language switching UI failed");
        File.WriteAllText(Path.Combine(root,smokeMismatch?"smoke-version-mismatch.json":"smoke-test.json"),JsonSerializer.Serialize(new{PracticeLanguageStable=practiceLanguageStable,TrainingEventChecks=trainingEventChecks,ObamboChinese=obamboChinese,ObamboEnglish=obamboEnglish,EnglishUi=englishUi,EnglishHotkeys=englishHotkeys,ChineseRestored=chineseRestored,LanguageKeepsState=languageKeepsState,WindowLoaded=IsLoaded,Width=ActualWidth,Height=ActualHeight,Transparent=AllowsTransparency,ErrorVisible=syncError.Visibility==Visibility.Visible,BackgroundOpacity=settings.BackgroundOpacity,RegisteredHotkeys=actions.Count,TapSpeed=tapEstimate,SpeedClearWorks=speedCleared,HuntStopped=huntStopped,HuntStoppedText=stoppedHunt,SlowHint=slowHint,NormalizedHint=normalizedHint,FastHint=fastHint,MissingHintHidden=missingHintHidden,IncenseBeforeCancel=incenseBefore,IncenseAfterCancel=incenseAfter,IntervalVisible=attemptSummary.Visibility==Visibility.Visible,HuntTimingVisible=huntTimingVisible,HuntTimingFrozen=huntTimingFrozen,ExpiredIgnitionCancelled=expiredIgnitionCancelled,PracticeVisible=practiceVisible,PracticeOff=practiceOff,PracticeGuestVisible=practiceGuestVisible,PracticeHostVisible=practiceHostVisible,PracticeGuestOff=practiceGuestOff,PracticeReset=practiceReset,ExpandedRecordRowsAfterCancel=incenseRows.Count,IncenseActive=engine[TimerKind.Incense].Active,HuntActive=engine[TimerKind.Hunt].Active,CrucifixActive=engine[TimerKind.Crucifix].Active}));
    }
    void SavePreview(string fileName)
    {
        UpdateLayout();
        Dispatcher.Invoke(new System.Action(()=>{}),DispatcherPriority.ApplicationIdle);
        int width=(int)Math.Ceiling(ActualWidth),height=(int)Math.Ceiling(ActualHeight);
        var bmp=new System.Windows.Media.Imaging.RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);bmp.Render(this);
        var png=new System.Windows.Media.Imaging.PngBitmapEncoder();png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
        using(var file=File.Create(Path.Combine(root,fileName)))png.Save(file);

    }
}
