using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Threading;

namespace Campfire {
  static class Local {
    static readonly string[] Lines={
      "你去正门拖住他们，我走后门。\n要是谈崩了，记得往我这边跑。",
      "我在岔路口给你留了块面包。\n……等一下，我好像把路标吃了。",
      "我负责撬锁，你负责望风。\n要是门没锁，这段就别写进日记了。",
      "今晚回营地各讲一个秘密，怎么样？\n你先来，我还在挑。",
      "你绕左边，我上屋顶。听见两声猫叫就过来。\n三声的话，带根绳子。",
      "下次你说“相信我”的时候，\n我得先找块掩体。"
    };
    internal static string Sample(int i){return Lines[i%Lines.Length];}
    internal static string Reply(string message,int i){
      if(message.Contains("长休")||message.Contains("晚安")) return "晚安。火我来添，今天你先睡。";
      if(message.Contains("猫")||message.Contains("喵")) return "我可是正经的冒险者。\n……你刚才是不是打开了一罐鱼？";
      if(message.Contains("哪")||message.Contains("路")) return "我在有两棵树的岔路口。\n你别笑，刚才这里确实只有两棵。";
      if(message.Contains("好")||message.Contains("在吗")) return "在呢。今天咱们挑条没走过的路吧。";
      return Sample(i);
    }
  }
  sealed class Companion:Window {
    [DllImport("user32.dll",SetLastError=true)]
    static extern bool RegisterHotKey(IntPtr handle,int id,uint mods,uint key);
    [DllImport("user32.dll")]
    static extern bool UnregisterHotKey(IntPtr handle,int id);
    const int Hot=4530;
    readonly Artwork art=new Artwork();
    readonly Grid pet,bubble;
    readonly StackPanel editor;
    readonly TextBox input;
    readonly TextBlock title,line,hint,micLabel,notice;
    readonly Button mic,example,send,mode;
    readonly ScrollViewer scroll;
    readonly Listen ear;
    readonly DispatcherTimer fade=new DispatcherTimer{Interval=TimeSpan.FromSeconds(17)};
    readonly ContextMenu popup=new ContextMenu{FontFamily=new FontFamily("Microsoft YaHei UI"),FontSize=14};
    MenuItem switchMode,autoMic,hotKey,motion,pin,budget,allowNotes,keepReserve;
    MenuItem journalMenu,watchParty,sendParty,history;
    BattleWindow battleWindow;
    readonly DispatcherTimer observer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
    LocalFeed feed;
    readonly Pulse pulse=new Pulse();
    readonly System.Diagnostics.Stopwatch clock=System.Diagnostics.Stopwatch.StartNew();
    MenuItem speak,mute,stats,outcome;
    Astra aside;
    double quietUntil;
    bool Occupied(){
      return closed||!IsEnabled||busy||ear.Active||partyTimer.IsEnabled||popup.IsOpen||battleWindow!=null
        ||bubble.Visibility==Visibility.Visible||input.Text.Length!=0||clock.Elapsed.TotalSeconds<quietUntil;
    }
    void Silence(){
      if(aside!=null){outcome.Header="已停止，已处理的请求可能消耗额度";aside.Dispose();aside=null;}
    }
    async void Speak(Party state,double start){
      var client=new Astra{Reserve=15};
      aside=client;
      Func<bool> current=delegate{
        if(client!=aside||!live||!speak.IsChecked||mute.IsChecked||Occupied()||clock.Elapsed.TotalSeconds-start>35)return false;
        var fresh=Party.Read(partyPath);
        return fresh.Key==state.Key&&fresh.Fighting==state.Fighting;
      };
      outcome.Header="正在核对订阅与额度";
      try{
        string reply=await client.Reply(Pulse.Prompt(state.Fighting),"",null,current);
        if(current()){
          ShowText(reply,false);
          outcome.Header="已显示一次主动回应";
        }else if(client==aside)outcome.Header="时机已过，已收起";
      }catch(Notice e){if(client==aside)outcome.Header=e.Message;}
      catch(Exception){if(client==aside)outcome.Header="主动回应不可用，已跳过";}
      finally{if(aside==client)aside=null;client.Dispose();}
    }
    void SetupPulse(){
      var menu=Item("主动发言与本机统计",delegate{});
      stats=new MenuItem{IsEnabled=false};
      outcome=new MenuItem{IsEnabled=false,Header="尚未尝试"};
      speak=new MenuItem{IsCheckable=true,Header="本次开启 Astra 主动发言…"};
      mute=new MenuItem{IsCheckable=true,Header="静音主动发言"};
      var frequency=new MenuItem{IsCheckable=true,Header="更频繁（3 分钟 / 每小时最多 6 次）"};
      menu.Items.Add(stats);menu.Items.Add(outcome);menu.Items.Add(speak);menu.Items.Add(mute);menu.Items.Add(frequency);
      menu.SubmenuOpened+=delegate{
        stats.Header=pulse.Stats(clock.Elapsed.TotalSeconds);
        speak.IsEnabled=live;
        speak.Header=live?"本次开启 Astra 主动发言…":"先切换至 Astra 才能开启";
      };
      frequency.Click+=delegate{pulse.Frequent=frequency.IsChecked;};
      mute.Click+=delegate{if(mute.IsChecked)Silence();};
      speak.Click+=delegate{
        if(!speak.IsChecked){Silence();return;}
        speak.IsChecked=false;
        if(live&&MessageBox.Show(this,"进战或脱战时，自动将对应提示发给 GPT-6.3 Astra，消耗 Codex 订阅额度。每次独立对话，不附日志、便笺或聊天。保留 15% 额度。默认间隔 10 分钟，每小时最多 3 次，可调整频率。收起气泡后才会触发。开启吗？",
          "主动发言",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes)
          speak.IsChecked=true;
      };
    }
    async void Observe(){
      var state=Party.Read(partyPath);
      double now=clock.Elapsed.TotalSeconds;
      if(pulse.Observe(now,state.Session,state.Key,state.Fighting)
          &&pulse.Take(now,live&&speak.IsChecked,mute.IsChecked,Occupied()||aside!=null))
        Speak(state,now);
      var local=feed;
      if(local==null||local.Busy)return;
      if(state.Key==null){local.Status="等待新版模组的完整状态";return;}
      local.Busy=true;
      var result=await GameLog.Capture(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(partyPath)));
      local.Busy=false;
      if(closed||local!=feed)return;
      var after=Party.Read(partyPath);
      if(state.Session!=after.Session||after.Key==null){local.Reset();return;}
      if(!result.Success){local.Status=result.Caption+" · "+result.Body;return;}
      local.Add(after.Session,after.Key,after.Fighting,DateTime.UtcNow,
        result.Body.Split(new[]{Environment.NewLine},StringSplitOptions.RemoveEmptyEntries));
      local.Status+=" · "+result.Caption;
    }
    readonly DispatcherTimer partyTimer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
    MenuItem offlineVoice,manualVoice,fixNames;
    readonly DispatcherTimer waitTimer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
    readonly System.Diagnostics.Stopwatch elapsed=new System.Diagnostics.Stopwatch();
    string journalText="";
    Signals notes;
    Astra server;
    bool busy,live,closed,armed,dragged;
    int index;
    Point origin;
    IntPtr hwnd;
    string beforeSpeech;
    readonly string partyPath;
    public Companion(string path=null){
      partyPath=path??Party.FileName;
      Title="篝火 · 桌面旅伴"; WindowStyle=WindowStyle.None; ResizeMode=ResizeMode.NoResize;
      AllowsTransparency=true; Background=Brushes.Transparent; Topmost=true; ShowActivated=false;
      Width=art.Root.Width; Height=art.Root.Height; Content=art.Root;
      pet=art.Get<Grid>("Pet");bubble=art.Get<Grid>("Bubble");editor=art.Get<StackPanel>("Editor");
      input=art.Get<TextBox>("Input");title=art.Get<TextBlock>("Title");line=art.Get<TextBlock>("Line");
      hint=art.Get<TextBlock>("Hint");micLabel=art.Get<TextBlock>("MicLabel");notice=art.Get<TextBlock>("Notice");
      mode=art.Get<Button>("Mode");send=art.Get<Button>("Send");mic=art.Get<Button>("Mic");
      example=art.Get<Button>("Example");scroll=art.Get<ScrollViewer>("Scroll");
      ear=new Listen(Dispatcher);
      ear.Status=delegate(string s){SetNotice(s);UpdateControls();};
      waitTimer.Tick+=delegate{if(busy&&server!=null)line.Text=server.Stage+" · "+(int)elapsed.Elapsed.TotalSeconds+" 秒";};
      var area=SystemParameters.WorkArea;
      Left=area.Right-Width-12;Top=area.Bottom-Height-18;
      art.Get<Button>("Menu").Click+=delegate{OpenMenu();};
      art.Get<Button>("Fold").Click+=delegate{Fold();};
      mode.Click+=delegate { ChangeMode(); };
      input.TextChanged+=delegate { hint.Visibility=String.IsNullOrEmpty(input.Text)?Visibility.Visible:Visibility.Collapsed; };
      PreviewKeyDown+=delegate(object sender,KeyEventArgs e) {
        if(e.Key==Key.Escape){if(busy) StopReply();else if(ear.Active) CancelMic();else Fold();e.Handled=true;}
      };
      input.KeyDown+=delegate(object sender,KeyEventArgs e){
        if(e.Key==Key.Return && !e.IsRepeat && !busy && !ear.Active){e.Handled=true;Send();}
      };
      mic.Click+=delegate { ToggleMic(); };
      send.Click+=delegate{ if(busy) StopReply();else Send(); };
      example.Click+=delegate{
        if(ear.Active){CancelMic();return;}
        if(live) {UsageInfo();return;}
        ShowText(Local.Sample(++index),true);
      };
      pet.MouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs e){
        origin=PointToScreen(e.GetPosition(this));armed=true;dragged=false;pet.CaptureMouse();e.Handled=true;
      };
      pet.MouseMove+=delegate(object sender,MouseEventArgs e){
        if(!armed || e.LeftButton!=MouseButtonState.Pressed) return;
        Vector d=PointToScreen(e.GetPosition(this))-origin;
        if(d.Length<5) return;
        dragged=true;armed=false;pet.ReleaseMouseCapture();
        try{ DragMove(); } catch (InvalidOperationException){}
        Fit();
      };
      pet.MouseLeftButtonUp+=delegate{
        bool tap=armed&&!dragged; armed=false;pet.ReleaseMouseCapture();if(!tap) return;
        if(editor.Visibility==Visibility.Visible&&!busy&&!ear.Active){
          editor.Visibility=Visibility.Collapsed; ScheduleHide();
        }else Edit(true);
      };
      pet.LostMouseCapture+=delegate{armed=false;};
      pet.MouseRightButtonUp+=delegate {OpenMenu();};
      line.MouseLeftButtonUp+=delegate{Edit(true);};
      switchMode=Item("使用 GPT-6.3 Astra…",ChangeMode);
      journalMenu=Item("旅伴记忆…",EditJournal);
      budget=Item("查看本轮用量",UsageInfo);
      keepReserve=Item("为其他任务预留 15% 额度",delegate{},true,true);
      popup.Items.Add(new Separator());
      watchParty=Item("查看队伍（只读）",WatchParty);
      SetupPulse();
      observer.Tick+=delegate{Observe();};
      observer.Start();
      MenuItem increment=null;
      increment=Item("增量读取原文（仅本机）",delegate{
        feed=increment.IsChecked?new LocalFeed():null;
        if(battleWindow!=null){battleWindow.Feed=feed;battleWindow.Reload();}
      },true);
      history=Item("最近一战 · 本机记录…",OpenBattle);
      sendParty=Item("附上队伍状态发送这句话…",SendParty);
      partyTimer.Tick+=delegate{RefreshParty();};
      popup.Items.Add(new Separator());
      offlineVoice=Item("SenseVoice 本地中文听写",delegate{
        ear.UseLocal=offlineVoice.IsChecked;UpdateControls();Edit(false);
        SetNotice(ear.UseLocal?"已选 SenseVoice · 本机识别":"已选 Windows 听写");
      },true,ear.UseLocal);
      manualVoice=Item("等我点完成再断句",delegate{ear.Manual=manualVoice.IsChecked;},true,false);
      fixNames=Item("纠正游戏专名",delegate{ear.Names=fixNames.IsChecked;},true,false);
      hotKey=Item("用 Ctrl+Alt+M 听一句",ToggleKey,true,false);
      autoMic=Item("听写完成后直接发送",AutoSend,true,false);
      popup.Items.Add(new Separator());
      allowNotes=Item("接收本机文字气泡",ToggleNotes,true,false);
      motion=Item("眨眼和呼吸",delegate{art.Animate(motion.IsChecked);},true,SystemParameters.ClientAreaAnimation);
      pin=Item("气泡常驻",delegate{ScheduleHide();},true,false);
      Item("收起气泡",Fold);
      Item("退出篝火",delegate{Close();});
      fade.Tick+=delegate { if(IsMouseOver||popup.IsOpen) return; Fold(); };
      SourceInitialized+=delegate{
        hwnd=new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(hwnd).AddHook(KeyHook);
      };
      Loaded+=delegate{art.Animate(motion.IsChecked);ScheduleHide();};
      Closed+=delegate{
        closed=true; observer.Stop(); fade.Stop();partyTimer.Stop();waitTimer.Stop();ear.Dispose();Disconnect();if(notes!=null)notes.Dispose();if(hotKey.IsChecked) UnregisterHotKey(hwnd,Hot);
      };
      UpdateControls();
    }
    void Fit(){
      var area=System.Windows.Forms.Screen.FromHandle(hwnd).WorkingArea;
      var s=PresentationSource.FromVisual(this); if(s==null) return;
      var from=s.CompositionTarget.TransformFromDevice;
      Point p=from.Transform(new Point(area.Left,area.Top)),q=from.Transform(new Point(area.Right,area.Bottom));
      Left=Math.Max(p.X,Math.Min(Left,q.X-Width));Top=Math.Max(p.Y,Math.Min(Top,q.Y-Height));
    }
    MenuItem Item(string text,Action click,bool check=false,bool value=false){
      var item=new MenuItem{Header=text,IsCheckable=check,IsChecked=value};
      item.Click+=delegate{click();};popup.Items.Add(item);return item;
    }
    void OpenMenu(){popup.PlacementTarget=pet;popup.Placement=System.Windows.Controls.Primitives.PlacementMode.MousePoint;popup.IsOpen=true;}
    void ToggleNotes(){
      if(notes!=null){notes.Dispose();notes=null;}
      if(!allowNotes.IsChecked) return;
      try{
        notes=new Signals(delegate(string content){
          Dispatcher.BeginInvoke(new Action(delegate {
            if(closed||notes==null||busy||ear.Active||partyTimer.IsEnabled||editor.Visibility==Visibility.Visible) return;
            ShowText("〔本机〕"+content,false);
          }));
        });
        ShowText("本机气泡已开启。其他本机程序可显示短句，不会发给模型。",false);
      }catch{
        allowNotes.IsChecked=false;ShowText("暂时无法接收本机气泡。",false);
      }
    }
    void OpenBattle(){
      if(battleWindow!=null){battleWindow.Activate();return;}
      var folder=System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(partyPath));
      battleWindow=new BattleWindow(System.IO.Path.Combine(folder,"battle.json")){Owner=this};
      battleWindow.Closed+=delegate{battleWindow=null;};
      battleWindow.Feed=feed;battleWindow.Reload();battleWindow.Show();
    }
    void WatchParty(){
      if(busy||ear.Active)return;
      if(partyTimer.IsEnabled){Fold();return;}
      fade.Stop();
      editor.Visibility=Visibility.Collapsed;bubble.Visibility=Visibility.Visible;
      scroll.ScrollToTop();partyTimer.Start();UpdateControls();RefreshParty();
    }
    void RefreshParty(){
      if(partyTimer.IsEnabled)line.Text=Party.Read(partyPath).Display;
    }
    void LeaveParty(){
      if(!partyTimer.IsEnabled)return;
      partyTimer.Stop();line.Text="已收起队伍状态。";UpdateControls();
    }
    void SendParty(){
      if(!live||busy||ear.Active)return;
      Edit(false);
      if(String.IsNullOrWhiteSpace(input.Text)){SetNotice("先输入一句话，再从菜单附上队伍状态。");return;}
      var party=Party.Read(partyPath);
      if(party.Summary==null){ShowText("无法附上队伍状态。请先点「查看队伍（只读）」检查连接。",true);SetNotice("状态不可用，未发送。");return;}
      string prompt="仅这一次，将下列状态和输入框里的话一起发给 Astra，消耗订阅额度。"+
        (journalText.Length>0&&server==null?"本次还将附上已选便笺。":"")+"\n\n"+party.Summary+"\n\n确认发送吗？";
      if(MessageBox.Show(this,prompt,"附上队伍状态",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes)
        Send(party.Summary);
    }
    void ToggleKey(){
      if(hotKey.IsChecked){
        if(!RegisterHotKey(hwnd,Hot,0x4003,0x4D)){
          hotKey.IsChecked=false;Edit(false);SetNotice("快捷键被占用，请点听写。");
        }else{Edit(false);SetNotice(ear.UseLocal?"Ctrl+Alt+M 开始，录音时再按完成。":"Ctrl+Alt+M 开始，再按一次取消。");}
      } else UnregisterHotKey(hwnd,Hot);
    }
    IntPtr KeyHook(IntPtr handle,int msg,IntPtr w,IntPtr l,ref bool handled){
      if(msg==0x312&&w.ToInt32()==Hot&&hotKey.IsChecked&&IsEnabled&&!closed){
        handled=true;
        if(!busy) ToggleMic();
      }
      return IntPtr.Zero;
    }
    void AutoSend(){
      if(!autoMic.IsChecked) return;
      if(!live || MessageBox.Show(this,"仅在你主动点听写或按快捷键时听一句。识别出的文字会不经检查直接发给云端 Astra，消耗订阅额度。游戏声音也可能被误识别。开启吗？","听写后直接发送",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)
        autoMic.IsChecked=false;
      SetNotice(DefaultNotice());
    }
    void EditJournal(){
      if(busy||ear.Active)return;
      try{
        var dialog=new JournalWindow(Journal.ForPlayer(),live,journalText,server!=null){Owner=this};
        if(dialog.ShowDialog()!=true)return;
        if(journalText!=dialog.Attachment){
          Disconnect();
          journalText=dialog.Attachment;
          autoMic.IsChecked=false;
        }
        UpdateControls();Edit(false);
        SetNotice(dialog.Cleared?"本机便笺已删除。":journalText.Length==0?
          "便笺仅保存在本机，不会发给 Astra。":DefaultNotice());
      }catch(Exception){
        MessageBox.Show(this,"无法打开本地便笺，请检查本机文件权限或内容长度。","旅伴记忆");
      }
    }
    string DefaultNotice(){
      if(!live)return "只在本机演示，回复为预写台词";
      if(journalText.Length!=0) return server==null?"下一句会附上便笺 · 消耗订阅额度":"本次对话已附便笺 · 消耗订阅额度";
      return autoMic.IsChecked?"听写后直接发送 · 仅限本次运行":"发送文字会消耗订阅额度 · 不发送录音";
    }
    void SetNotice(string s){notice.Text=s;notice.ToolTip=s;}
    void UsageInfo(){
      if(!live || server==null||server.Turns==0) { SetNotice("尚未收到用量数据。");return;}
      MessageBox.Show(this,"上次发送前："+server.Remaining+"\n\n"+(server.Usage??"本次未收到 Token 统计。")+"\n\n"+(keepReserve.IsChecked?"任一额度窗口仅余 15% 或更少时暂停发送。":"已关闭 15% 预留。")+"检查有延迟，无法精确预知单次消耗。","本次 Astra 会话",MessageBoxButton.OK,MessageBoxImage.Information);
    }
    void UpdateControls(){
      bool ready=!busy&&!ear.Active;
      title.Text=partyTimer.IsEnabled?"队伍 · 只读":live?"Astra":"篝火";mode.Content=live?"6.3 · 订阅":"本地试玩";
      watchParty.Header=partyTimer.IsEnabled?"收起队伍":"查看队伍（只读）";
      watchParty.IsEnabled=ready;sendParty.IsEnabled=ready&&live;
      history.IsEnabled=ready;
      switchMode.Header=live?"断开 Astra，回到本地试玩":"使用 GPT-6.3 Astra…";
      example.Content=ear.Active?"取消":live?"看用量":"换一句";send.Content=busy?"停止":live?"发送":"试玩";
      micLabel.Text=ear.CanFinish?"完成":ear.Active?"请稍候":"听写";
      mic.ToolTip=ear.UseLocal?"SenseVoice 本机识别，录音中再点一次完成":"Windows 中文听写";
      input.IsReadOnly=!ready;mode.IsEnabled=ready;switchMode.IsEnabled=ready;
      send.IsEnabled=!ear.Active;mic.IsEnabled=!busy&&(!ear.Active||ear.CanFinish);example.IsEnabled=!busy;
      offlineVoice.IsEnabled=ready&&Listen.Installed;manualVoice.IsEnabled=ready&&ear.UseLocal;
      fixNames.IsEnabled=ready;
      autoMic.IsEnabled=live&&ready;
      journalMenu.IsEnabled=ready;
      journalMenu.Header=journalText.Length!=0?"旅伴记忆 · 本次启用…":"旅伴记忆…";
      budget.IsEnabled=live && ready && server!=null && server.Turns>0;
    }
    void ScheduleHide(){
      fade.Stop();
      if(!partyTimer.IsEnabled&&editor.Visibility!=Visibility.Visible&&!pin.IsChecked&&!ear.Active&&!busy)fade.Start();
    }
    void ShowText(string s,bool edit){
      LeaveParty();
      line.Text=s;scroll.ScrollToTop();bubble.Visibility=Visibility.Visible;
      editor.Visibility=edit?Visibility.Visible:Visibility.Collapsed;
      ScheduleHide();
    }
    void Fold(){
      quietUntil=clock.Elapsed.TotalSeconds+30;
      LeaveParty();
      if(ear.Active) CancelMic();
      fade.Stop();editor.Visibility=Visibility.Collapsed;bubble.Visibility=Visibility.Collapsed;
    }
    void Edit(bool focus){
      Silence();
      LeaveParty();
      fade.Stop();bubble.Visibility=Visibility.Visible;editor.Visibility=Visibility.Visible;
      if(focus&&!busy&&!ear.Active){Activate();input.Focus();input.CaretIndex=input.Text.Length;}
    }
    void ChangeMode(){
      if(busy||ear.Active) return;
      if(!live) {
        var consent=MessageBox.Show(this,
        "发送时将使用已登录的 Codex 订阅和 GPT-6.3 Astra。输入的文字会联网处理，消耗共享额度。不会发送麦克风录音。"+
        "\n\n这是独立的临时对话，不会读取当前聊天。只有单独确认才附上队伍状态。切换回本地或退出会结束它。主动发言默认关闭，需另行开启。"+
        "\n\n切换到 Astra 吗？","从本地试玩切换到 Astra",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No);
        if(consent!=MessageBoxResult.Yes)return;
      }
      Disconnect();live=!live;autoMic.IsChecked=false;
      input.Clear(); UpdateControls();SetNotice(DefaultNotice());
      ShowText(live?"已选 GPT-6.3 Astra。发第一句时开始新对话。":Local.Sample(0),true);
      Edit(true);
    }
    void ToggleMic(){
      if(busy||closed)return;
      if(ear.Active){
        if(ear.CanFinish){ear.EndPhrase();UpdateControls();}
        else if(!ear.UseLocal)CancelMic();
        return;
      }
      Edit(false);beforeSpeech=input.Text;
      SetNotice(ear.UseLocal?"正在准备麦克风…":"正在本机听写一句… 可点取消。");
      ear.Start(delegate(string draft){input.Text=beforeSpeech+draft;input.CaretIndex=input.Text.Length;},
        delegate(string words,string error){
          if(closed) return;
          input.Text=beforeSpeech+(words??"");input.CaretIndex=input.Text.Length;UpdateControls();
          if(error!=null){SetNotice(error);return;}
          if(live && autoMic.IsChecked && String.IsNullOrWhiteSpace(beforeSpeech)&&input.Text.Length<=360) Send();
          else {SetNotice(live?"请核对文字后点发送。":"听写完成。点试玩查看本地台词。");}
        });
      UpdateControls();
    }
    void CancelMic(){ear.Dispose();input.Text=beforeSpeech;UpdateControls();SetNotice("听写已取消，麦克风已关闭。");}
    void Disconnect(){speak.IsChecked=false;Silence();waitTimer.Stop();elapsed.Stop();journalText="";var old=server;server=null;if(old!=null)old.Dispose();}
    void StopReply(){
      Disconnect();busy=false;UpdateControls();
      ShowText("已停止，临时会话已结束。",true);SetNotice("输入已保留，已处理的内容可能计入额度。");
    }
    async void Send(string party=null){
      if(busy||ear.Active||closed)return;
      var text=input.Text.Trim();
      if(text.Length==0||text.Length>360){SetNotice("请输入 1 至 360 个字。");return;}
      if(!live) {
        ShowText(Local.Reply(text,++index),true);input.Clear();SetNotice(DefaultNotice());input.Focus();return;
      }
      if(server==null)server=new Astra{PartyPath=partyPath};
      server.Reserve=keepReserve.IsChecked?15:0;
      var current=server;busy=true; UpdateControls();
      SetNotice("连接中 · 可以点停止结束本次会话");
      elapsed.Restart();waitTimer.Start();
      ShowText("正在连接 Codex…",true);
      try{
        var answer=await current.Reply(text,journalText,party);
        if(closed||server!=current)return;
        waitTimer.Stop();elapsed.Stop();
        input.Clear();SetNotice("耗时 "+elapsed.Elapsed.TotalSeconds.ToString("0.0")+" 秒 · "+current.Remaining);
        busy=false;UpdateControls();ShowText(answer,false);
      } catch(Exception ex) {
        if(closed||server!=current)return;
        Disconnect();busy=false;UpdateControls();
        ShowText(ex is Notice?ex.Message:"暂时连不上 Codex。请检查桌面端登录和网络。",true);
        SetNotice("输入已保留。临时会话已结束，不自动重发。");
      }
    }
  }
  static class Program {
    [STAThread] public static int Main(string[] args){
      if(args.Length!=0)return args.Length==2&&args[0]=="--bubble"?Signals.Send(args[1]):3;
      bool first;
      using(var one=new Mutex(true,@"Local\CampfireCat_391A_001",out first)){
        if(!first){MessageBox.Show("篝火已经开着了。点一下桌面上的黑猫吧。","篝火");return 0;}
        try {
          var app=new Application(); return app.Run(new Companion());
        } catch(Exception ex) { MessageBox.Show("桌宠启动或运行异常，请关闭后重试。\n"+ex.GetType().Name,"篝火");return 1;}
      }
    }
  }
}
