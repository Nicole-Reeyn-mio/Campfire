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
  sealed partial class Companion:Window {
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
    MenuItem adventureMenu,autoArchive;
    readonly SightBinding sight=new SightBinding();
    readonly Reminder reminder;
    MenuItem sightMenu,stopSight,practiceMenu,journeyMenu;
    readonly JourneyAccess journeys;
    readonly Button sightBadge;
    SightWindow sightWindow;
    bool readingSight,practicing;
    AdventureTrail trail;
    bool readingAdventure;
    BattleWindow battleWindow;
    readonly DispatcherTimer observer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
    LocalFeed feed;
    readonly Pulse pulse=new Pulse();
    readonly Func<double> seconds;
    readonly Func<Astra> newAside;
    MenuItem speak,mute,stats,entryStatus,exitStatus,replay,shareStats,exitOnly;
    readonly Button asideBadge;
    readonly TextBlock progress;
    string lastAside;
    bool pendingAside,showingAside;
    Astra aside;
    bool reactingToEntry;
    Action<string> reportAside;
    double quietUntil;
    string HoldReason(){return Occupied(false);}
    string Occupied(bool checkingMenu){
      if(practicing)return "正在本机演练";
      if(readingSight)return "正在核对独立视角";
      if(sightWindow!=null&&sightWindow.OnJourney)return "旅伴正在探路";
      if(closed||!IsEnabled)return "窗口忙碌";
      if(readingAdventure)return "正在查看冒险记忆";
      if(busy)return "正在对话";
      if(ear.Active)return "正在听写";
      if(partyTimer.IsEnabled)return "正在查看队伍";
      if(!checkingMenu&&popup.IsOpen)return "菜单已展开";
      if(battleWindow!=null)return "正在查看战斗回顾";
      if(input.Text.Length!=0)return "有未发送的草稿";
      if(bubble.Visibility==Visibility.Visible)return checkingMenu?"收起气泡 30 秒后再等时机":"气泡已展开";
      double left=quietUntil-seconds();
      if(left>0)return checkingMenu?"收起后还要等 "+Math.Ceiling(left)+" 秒":"收起气泡后 30 秒内";
      return null;
    }
    internal string Readiness(){
      if(!live)return "本地试玩 · 仅统计，先切换到 Astra";
      if(!speak.IsChecked&&!wander.IsChecked)return "未开启 · 可在陪伴模式中勾选";
      string scope=speak.IsChecked?(exitOnly.IsChecked?"脱战":"战斗")+(wander.IsChecked?"和探索":""):"探索";
      if(mute.IsChecked)return scope+" · 已静音";
      if(aside!=null)return scope+" · 正在等回应";
      double now=seconds();
      string reason=pulse.Reason(now,true,false,Occupied(true));
      if(reason==null&&!speak.IsChecked&&now-lastWalk<180)
        reason="探索间隔还剩 "+Math.Ceiling(180-now+lastWalk)+" 秒";
      if(reason==null){
        var state=Party.Read(partyPath);
        if(state.Key==null)reason="等待完整的游戏状态";
        else if(!speak.IsChecked&&!state.SupportsRoam)reason="等待 "+BuildInfo.RoamMod+" 只读 Mod";
        else reason="收起菜单后等下个时机";
      }
      return scope+" · "+reason;
    }
    void Silence(string reason){
      if(aside==null)return;
      reportAside(reason+"，已停止");
      var old=aside;aside=null;reportAside=null;
      exploring=false;walkStart=null;
      progress.Visibility=Visibility.Collapsed;
      old.Dispose();
    }
    void Opportunity(Party state,double now){
      var row=state.Fighting?entryStatus:exitStatus;
      string label=(state.Fighting?"进战":"脱战")+" "+DateTime.Now.ToString("HH:mm:ss")+" · ";
      Action<string> report=message=>row.Header=label+message;
      if(state.Fighting&&exitOnly.IsChecked){
        report("仅统计，已选只在脱战时说");return;
      }
      // A real opportunity gets the original chat state and the usual quiet
      // policy. The demo must neither hide an editor nor create a cooldown.
      if(reminder.Showing&&live&&speak.IsChecked&&!mute.IsChecked)reminder.Stop();
      if(!pulse.Take(now,live&&speak.IsChecked,mute.IsChecked,aside!=null?"上次回应尚未完成":HoldReason())){
        report(pulse.Blocked);
        return;
      }
      var client=newAside();
      client.Reserve=pulse.Style.Reserve;
      Speak(state,now,client,report);
    }
    string AsidePrompt(Party state){
      if(!state.Fighting&&shareStats.IsChecked){
        var folder=System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(partyPath));
        var facts=BattleLog.ConfirmedFacts(System.IO.Path.Combine(folder,"battle.json"),state);
        if(facts!=null&&!facts.Partial)
          return "队伍刚脱离战斗。这里只知道这场战斗的匿名统计。挑一个值得在意的细节说一句旅伴的话，别报表，别猜身份、战果或剧情。\n"+facts.Summary();
      }
      return Pulse.Prompt(state.Fighting);
    }
    void Speak(Party state,double start,Astra client,Action<string> report){
      React(state,start,client,report,AsidePrompt(state),false);
    }
    async void React(Party state,double start,Astra client,Action<string> report,string prompt,bool roaming){
      reminder.Stop();
      aside=client;
      exploring=roaming;walkStart=roaming?state:null;
      reactingToEntry=state.Fighting;
      reportAside=report;
      progress.Text="正在核对额度…";
      progress.Visibility=Visibility.Visible;
      string blocked=null;
      Func<bool> enabled=()=>client==aside&&live&&!mute.IsChecked&&(roaming?CanWander:speak.IsChecked);
      Func<bool> allow=delegate{
        if(!enabled())return false;
        var fresh=Party.Read(partyPath);
        if(roaming&&!watch.Current(state,fresh))blocked="探索状态变化或失效";
        else if(fresh.Key!=state.Key||fresh.Fighting!=state.Fighting)blocked="战斗状态变化或失效";
        else if(!roaming&&prompt!=Pulse.Prompt(state.Fighting)&&prompt!=AsidePrompt(fresh))blocked="统计或授权已变";
        else if(seconds()-start>35)blocked="等待超过 35 秒";
        else blocked=HoldReason();
        if(blocked!=null)return false;
        progress.Text="Astra 正在回应…";
        report("正在等待回复");
        return true;
      };
      report("正在核对订阅与额度");
      try{
        string reply=await client.Reply(prompt,"",null,allow,null,pulse.Style);
        if(!enabled())return;
        var fresh=Party.Read(partyPath);
        if(roaming&&!watch.Current(state,fresh)){report("探索状态变化或失效，未显示");return;}
        if(fresh.Key!=state.Key||fresh.Fighting!=state.Fighting){
          report("战斗状态变化或失效，未显示");return;
        }
        string reason=seconds()-start>35?"回复较迟":HoldReason();
        if(reason==null){
          DisplayAside(reply,state.Fighting);
          report("已显示回应");
        }else{
          RememberAside(reply,state.Fighting);
          showingAside=false;
          asideBadge.Visibility=Visibility.Visible;
          report(reason+"，可回看");
        }
      }catch(Notice e){if(client==aside)report(blocked==null?e.Message:blocked+"，未发送");}
      catch(Exception){if(client==aside)report("主动回应不可用，已跳过");}
      finally{
        if(aside==client){aside=null;reportAside=null;exploring=false;walkStart=null;progress.Visibility=Visibility.Collapsed;}
        client.Dispose();
      }
    }
    // A reply that arrives while the player is typing must not replace their chat.
    void RememberAside(string reply,bool fighting){
      lastAside=reply;
      replay.Header="回看上次回应 · "+(exploring?"探索":fighting?"进战":"脱战")+" "+DateTime.Now.ToString("HH:mm");
      replay.IsEnabled=true;
      pendingAside=true;
    }
    void DisplayAside(string reply,bool fighting){
      RememberAside(reply,fighting);
      ShowText(reply,false,true);
    }
    void ReplayAside(){
      if(lastAside==null||busy||ear.Active)return;
      pendingAside=false;
      ShowText(lastAside,true,true);
    }
    bool CanRehearse {get{return !closed&&!busy&&!ear.Active&&aside==null;}}
    void SetupPulse(){
      var menu=Item("主动发言与本机统计",delegate{});
      var ready=new MenuItem{IsEnabled=false};
      stats=new MenuItem{IsEnabled=false};
      entryStatus=new MenuItem{IsEnabled=false,Header="进战 · 尚未观察到"};
      exitStatus=new MenuItem{IsEnabled=false,Header="脱战 · 尚未观察到"};
      replay=new MenuItem{IsEnabled=false,Header="回看上次回应"};
      replay.Click+=delegate{ReplayAside();};
      asideBadge.Click+=delegate{ReplayAside();};
      speak=new MenuItem{IsCheckable=true,Header="本次开启 Astra 主动发言…"};
      shareStats=new MenuItem{IsCheckable=true,Header="脱战时附上匿名统计…",IsEnabled=false};
      exitOnly=new MenuItem{IsCheckable=true,Header="只在脱战时说"};
      mute=new MenuItem{IsCheckable=true,Header="静音主动发言"};
      frequency=new MenuItem{IsCheckable=true,Header="轻声时更频繁（3 分钟 / 每小时最多 6 次）"};
      var practice=new MenuItem{Header="试一条气泡与提醒（仅本机）",
        ToolTip="演练气泡 7 秒后收起，点黑猫上方的演练提醒可回看。无需游戏或订阅，不影响战斗计数。"};
      practice.Click+=delegate{
        if(CanRehearse)reminder.Start("呼，先歇会儿。等你准备好了，咱们再出发。");
      };
      menu.Items.Add(ready);menu.Items.Add(stats);menu.Items.Add(entryStatus);menu.Items.Add(exitStatus);
      menu.Items.Add(replay);menu.Items.Add(practice);menu.Items.Add(speak);menu.Items.Add(exitOnly);
      menu.Items.Add(shareStats);menu.Items.Add(mute);menu.Items.Add(frequency);
      AddWanderMenu(menu);
      menu.SubmenuOpened+=delegate{
        ready.Header=Readiness();
        stats.Header=pulse.Stats(seconds());
        replay.IsEnabled=lastAside!=null&&!busy&&!ear.Active;
        practice.IsEnabled=CanRehearse;
        speak.IsEnabled=live;
        shareStats.IsEnabled=live&&speak.IsChecked;
        speak.Header=live?"本次开启 Astra 战斗回应…":"先切换至 Astra 才能开启";
        RefreshWanderMenu();
      };
      frequency.Click+=delegate{pulse.Frequent=frequency.IsChecked;};
      exitOnly.Click+=delegate{if(exitOnly.IsChecked&&reactingToEntry)Silence("仅在脱战时说");};
      mute.Click+=delegate{if(mute.IsChecked){Silence("手动静音");StopWander();StopJourney();}};
      shareStats.Click+=delegate{
        if(!shareStats.IsChecked)return;
        shareStats.IsChecked=false;
        if(live&&speak.IsChecked&&MessageBox.Show(this,"本次运行中，遇到允许主动发言的脱战时机，将自动把本场匿名统计交给 Astra。包括时长、轮数、双方伤害次数与总量、单次最高伤害、队员所受伤害总量、倒地、解除倒地和死亡次数。\n\n不附姓名、日志原文、便笺或手记。不会增加请求次数，输入会多用少量订阅额度。统计不完整时仍只发脱战提示。开启吗？",
          "脱战统计",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes)
          shareStats.IsChecked=true;
      };
      speak.Click+=delegate{
        if(!speak.IsChecked){shareStats.IsChecked=false;if(!exploring)Silence("已关闭战斗回应");return;}
        speak.IsChecked=false;
        if(live&&MessageBox.Show(this,"进战或脱战时，自动将对应提示发给 GPT-6.3 Astra，消耗 Codex 订阅额度。每次独立对话，不附日志、便笺或聊天。预留 "+pulse.Style.Reserve+"% 额度。"+pulse.Limits+"，与探索闲聊共用次数。收起气泡后才会触发。开启吗？",
          "主动发言",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes)
          speak.IsChecked=true;
      };
    }
    async void Observe(){
      var state=Party.Read(partyPath);
      if(trail!=null){
        trail.Observe(state);
        autoArchive.IsChecked=trail.Auto;
      }
      double now=seconds();
      if(exploring&&state.Fighting)Silence("已经进战");
      if(pulse.Observe(now,state.Session,state.Key,state.Fighting))Opportunity(state,now);
      ObserveWander(state,now);
      var local=feed;
      if(local==null)return;
      if(state.Key==null){local.Reset();local.Status="等待新版模组的完整状态";return;}
      if(local.Busy)return;
      string page=trail.Current;
      local.Busy=true;
      var result=await GameLog.Capture(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(partyPath)));
      local.Busy=false;
      if(closed||local!=feed)return;
      var after=Party.Read(partyPath);
      trail.Sync(after);
      if(state.Session!=after.Session||after.Key==null||page!=trail.Current||after.Serial<state.Serial){local.Reset();return;}
      if(!result.Success){local.Interrupted(result.Caption+" · "+result.Body);return;}
      local.Add(after.Session,after.Key,after.Fighting,DateTime.UtcNow,
        result.Body.Split(new[]{Environment.NewLine},StringSplitOptions.RemoveEmptyEntries),page);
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
    public Companion(string path=null):this(path,null,()=>new Astra()){}
    internal Companion(string path,Func<double> elapsedSeconds,Func<Astra> createAside){
      var clock=System.Diagnostics.Stopwatch.StartNew();
      seconds=elapsedSeconds??(()=>clock.Elapsed.TotalSeconds);
      journeys=new JourneyAccess(()=>live&&CanRehearse&&!mute.IsChecked&&input.Text.Length==0&&!readingAdventure&&!practicing);
      journeys.CanDiscuss=()=>CanRehearse&&input.Text.Length==0;
      newAside=createAside;
      partyPath=path??Party.FileName;
      watch=new WanderWatch(partyPath);
      Title="篝火 · 桌面旅伴 V"+BuildInfo.Version; WindowStyle=WindowStyle.None; ResizeMode=ResizeMode.NoResize;
      AllowsTransparency=true; Background=Brushes.Transparent; Topmost=true; ShowActivated=false;
      Width=art.Root.Width; Height=art.Root.Height; Content=art.Root;
      pet=art.Get<Grid>("Pet");bubble=art.Get<Grid>("Bubble");editor=art.Get<StackPanel>("Editor");
      pet.ToolTip="篝火 V"+BuildInfo.Version+"  ·  "+pet.ToolTip;
      asideBadge=art.Get<Button>("AsideBadge");
      sightBadge=art.Get<Button>("SightBadge");
      sightBadge.Click+=delegate{OpenSight();};
      sightBadge.MouseRightButtonUp+=delegate(object sender,MouseButtonEventArgs e){e.Handled=true;StopSight();};
      bool resumeFade=false;
      reminder=new Reminder(art,delegate{resumeFade=fade.IsEnabled;fade.Stop();},
        delegate{if(resumeFade&&!closed&&bubble.Visibility==Visibility.Visible)ScheduleHide();});
      progress=art.Get<TextBlock>("AsideProgress");
      input=art.Get<TextBox>("Input");title=art.Get<TextBlock>("Title");line=art.Get<TextBlock>("Line");
      hint=art.Get<TextBlock>("Hint");micLabel=art.Get<TextBlock>("MicLabel");notice=art.Get<TextBlock>("Notice");
      mode=art.Get<Button>("Mode");send=art.Get<Button>("Send");mic=art.Get<Button>("Mic");
      company=art.Get<Button>("Company");topic=art.Get<Button>("Topic");
      company.Click+=delegate{OpenCompany();};
      topic.Click+=delegate{OfferTopic();};
      example=art.Get<Button>("Example");scroll=art.Get<ScrollViewer>("Scroll");
      ear=new Listen(Dispatcher);
      ear.Status=delegate(string s){SetNotice(s);UpdateControls();};
      waitTimer.Tick+=delegate{if(busy&&server!=null)line.Text=server.Stage+" · "+(int)elapsed.Elapsed.TotalSeconds+" 秒";};
      var area=SystemParameters.WorkArea;
      Left=area.Right-Width-12;Top=area.Bottom-Height-18;
      art.Get<Button>("Menu").Click+=delegate{OpenMenu();};
      art.Get<Button>("Fold").Click+=delegate{Fold();};
      mode.Click+=delegate { ChangeMode(); };
      input.TextChanged+=delegate { hint.Visibility=String.IsNullOrEmpty(input.Text)?Visibility.Visible:Visibility.Collapsed;RefreshTopic(); };
      PreviewKeyDown+=delegate(object sender,KeyEventArgs e) {
        if(e.Key==Key.Escape){if(reminder.Showing)reminder.Stop();else if(busy) StopReply();else if(ear.Active) CancelMic();else Fold();e.Handled=true;}
      };
      input.KeyDown+=delegate(object sender,KeyEventArgs e){
        if(e.Key==Key.Return && !e.IsRepeat && !busy && !ear.Active){e.Handled=true;Send();}
      };
      mic.Click+=delegate { ToggleMic(); };
      send.Click+=delegate{ if(busy) StopReply();else Send(); };
      example.Click+=delegate{
        if(ear.Active){CancelMic();return;}
        if(live) {UsageInfo();return;}
        ShowText(pulse.Style.Lively?pulse.Style.LocalAnswer(pulse.Style.Topic(++index),index):Local.Sample(++index),true);
      };
      pet.MouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs e){
        if(reminder.Showing)reminder.Stop();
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
      companyMenu=Item("陪伴模式…",OpenCompany);
      journalMenu=Item("旅伴记忆…",EditJournal);
      SetupAdventure();
      budget=Item("查看本轮用量",UsageInfo);
      keepReserve=Item("为其他任务预留 15% 额度",delegate{},true,true);
      popup.Items.Add(new Separator());
      watchParty=Item("查看队伍（只读）",WatchParty);
      sightMenu=Item("独立视角与本机演练…",OpenSight);
      sightMenu.ToolTip="单人只读观察。先在本机体验分开和会合，不用启动游戏。";
      stopSight=Item("停止本机观察",StopSight);
      stopSight.Visibility=Visibility.Collapsed;
      practiceMenu=Item("旅伴行动 · 本机演练…",OpenPractice);
      practiceMenu.ToolTip="在棋盘上试试走位、出手、分头探路和会合。不会接管游戏角色。";
      journeyMenu=Item("旅伴的打算 · 试走…",OpenJourney);
      journeyMenu.ToolTip="无需启动游戏。默认本机模拟，单独同意后才能请 Astra 就虚构场景做决定。";
      SetupPulse();
      observer.Tick+=delegate{Observe();};
      observer.Start();
      MenuItem increment=null;
      increment=Item("增量读取原文（仅本机）",delegate{
        if(increment.IsChecked)Adventures();
        if(feed!=null)feed.Reset();
        feed=increment.IsChecked?new LocalFeed():null;
        if(battleWindow!=null){battleWindow.Feed=feed;battleWindow.Reload();}
      },true);
      increment.ToolTip="在本机对照战斗记录，并为冒险记忆暂存最近 12 条探索检定线索。取消勾选会清空缓存。";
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
      fade.Tick+=delegate { if(IsMouseOver||popup.IsOpen) return; HideBubble(true); };
      SourceInitialized+=delegate{
        hwnd=new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(hwnd).AddHook(KeyHook);
      };
      Loaded+=delegate{art.Animate(motion.IsChecked);ScheduleHide();};
      Closed+=delegate{
        closed=true;reminder.Stop();StopSight();sight.Clear();observer.Stop();fade.Stop();partyTimer.Stop();waitTimer.Stop();ear.Dispose();Disconnect();if(notes!=null)notes.Dispose();if(hotKey.IsChecked)UnregisterHotKey(hwnd,Hot);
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
    void OpenMenu(){
      if(reminder.Showing)reminder.Stop();
      UpdateAdventureMenu();
      popup.PlacementTarget=pet;popup.Placement=System.Windows.Controls.Primitives.PlacementMode.MousePoint;popup.IsOpen=true;
    }
    void UpdateAdventureMenu(){
      int waiting=feed==null?0:feed.Count(trail.Refresh());
      adventureMenu.Header=waiting==0?"冒险记忆":"冒险记忆  ·  "+waiting+" 条线索待核对";
    }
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
    void ShowSightBadge(){
      string badge=sightWindow==null?null:sightWindow.BadgeText;
      sightBadge.Content=badge;
      stopSight.Visibility=sightBadge.Visibility=badge==null?Visibility.Collapsed:Visibility.Visible;
      sightMenu.Header=badge==null?"独立视角与本机演练…":"独立视角  ·  "+badge+"…";
      if(badge==null||sightWindow.JourneyStopped){
        if(reminder.Travel)reminder.Stop();
      }else PresentIntention(sightWindow.TakeIntention());
    }
    internal void PresentIntention(TrailVoice voice){
      if(voice!=null&&CanRehearse&&!mute.IsChecked&&!readingAdventure&&!partyTimer.IsEnabled&&
          !popup.IsOpen&&input.Text.Length==0&&!pendingAside&&!showingAside&&!reminder.Waiting&&
          (reminder.Travel||!reminder.Showing))reminder.Intention(voice);
    }
    internal void StopSight(){
      if(sightWindow!=null)sightWindow.Close();
    }
    void StopJourney(){
      if(reminder.Travel)reminder.Stop();
      if(sightWindow!=null&&sightWindow.OnJourney)StopSight();
    }
    internal SightWindow PrepareSight(){
      reminder.Stop();
      if(sightWindow==null){
        var window=new SightWindow(partyPath,sight,live);
        window.JourneyGate=journeys;
        sightWindow=window;
        window.BadgeChanged+=ShowSightBadge;
        window.Closed+=delegate{
          window.BadgeChanged-=ShowSightBadge;
          sightWindow=null;ShowSightBadge();
        };
      }else sightWindow.Resume(live);
      sightWindow.CanRehearse=CanRehearse;
      return sightWindow;
    }
    internal JourneyWindow PrepareJourney(){return new JourneyWindow(journeys);}
    void OpenJourney(){
      if(closed||busy||ear.Active||readingSight||readingAdventure||practicing)return;
      if(sightWindow!=null&&sightWindow.OnJourney){OpenSight();return;}
      reminder.Stop();readingSight=true;
      try{
        var window=PrepareJourney();window.Owner=this;window.ShowDialog();
        if(window.Conversation!=null)DiscussTrip(window.Conversation);
        else if(CanRehearse)reminder.Intention(window.Rehearsal);
      }
      catch(Exception){MessageBox.Show(this,"暂时无法打开旅伴的打算。请检查本机程序版本。","旅伴的打算");}
      finally{readingSight=false;}
    }
    void OpenPractice(){
      if(closed||busy||ear.Active||readingSight||readingAdventure)return;
      reminder.Stop();practicing=true;
      try{
        var window=new PracticeWindow{Owner=this,CanRehearse=CanRehearse};window.ShowDialog();
        if(CanRehearse&&window.Rehearsal!=null)reminder.Start(window.Rehearsal);
      }
      catch(Exception){MessageBox.Show(this,"暂时无法打开演练棋盘。请检查本机程序版本。","旅伴行动");}
      finally{practicing=false;}
    }
    void OpenSight(){
      if(closed||busy||ear.Active||readingSight||readingAdventure)return;
      readingSight=true;
      try{
        var window=PrepareSight();
        window.Owner=this;window.ShowCurrent();
        if(window.Conversation!=null)DiscussTrip(window.Conversation);
        else if(CanRehearse&&window.Rehearsal!=null)reminder.Start(window.Rehearsal);
      }
      catch(Exception){StopSight();MessageBox.Show(this,"暂时无法打开独立视角。请检查本机程序版本。","独立视角");}
      finally{readingSight=false;}
    }
    AdventureTrail Adventures(){
      if(trail==null){
        var store=partyPath==Party.FileName?AdventureStore.ForPlayer():
          new AdventureStore(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(partyPath)));
        trail=new AdventureTrail(partyPath,store);
        trail.PageChanged+=delegate{if(feed!=null)feed.Reset();};
      }
      return trail;
    }
    void SetupAdventure(){
      adventureMenu=Item("冒险记忆",delegate{});
      var open=new MenuItem{Header="查看记录与写手记…"};
      autoArchive=new MenuItem{Header="本次自动保存战斗摘要",IsCheckable=true};
      var status=new MenuItem{IsEnabled=false};
      var scan=new MenuItem{IsEnabled=false};
      adventureMenu.Items.Add(open);adventureMenu.Items.Add(autoArchive);adventureMenu.Items.Add(status);adventureMenu.Items.Add(scan);
      adventureMenu.SubmenuOpened+=delegate{
        status.Header=trail==null?"未开启自动保存":trail.Status;
        scan.Visibility=feed==null?Visibility.Collapsed:Visibility.Visible;
        if(feed!=null)scan.Header=feed.Summary(trail.Current);
      };
      open.Click+=delegate{
        if(busy||ear.Active||readingAdventure)return;
        readingAdventure=true;
        try{new AdventureWindow(Adventures(),live,feed,ear){Owner=this}.ShowDialog();}
        catch(Exception){MessageBox.Show(this,"无法打开冒险记忆。请检查本机记录的格式与权限，原文件未被替换。","冒险记忆");}
        finally{readingAdventure=false;}
      };
      autoArchive.Click+=delegate{
        bool enable=autoArchive.IsChecked;
        if(enable)enable=MessageBox.Show(this,"本次运行中，自动把观察到的已结束战斗统计保存为本机明文。每次读档单独记录。不会保存姓名、游戏原文或聊天，也不会自动发送。退出后停止，已有记录保留。开启吗？",
          "本机冒险记忆",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
        autoArchive.IsChecked=enable;
        try{Adventures().SetAuto(enable);}
        catch(Exception){autoArchive.IsChecked=false;MessageBox.Show(this,"无法访问本机冒险记忆目录。","冒险记忆");}
      };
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
      reminder.Stop();
      if(partyTimer.IsEnabled){Fold();return;}
      fade.Stop();
      showingAside=false;asideBadge.Visibility=Visibility.Collapsed;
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
      if(msg==0x312&&w.ToInt32()==Hot&&hotKey.IsChecked&&IsEnabled&&!closed&&!readingAdventure&&!readingSight){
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
      MessageBox.Show(this,"上次发送前："+server.Remaining+"\n\n"+(server.Usage??"本次未收到 Token 统计。")+"\n\n"+(keepReserve.IsChecked?"手动聊天在任一额度窗口仅余 "+pulse.Style.Reserve+"% 或更少时暂停发送。":"手动聊天已关闭预留。")+"检查有延迟，无法精确预知单次消耗。","本次 Astra 会话",MessageBoxButton.OK,MessageBoxImage.Information);
    }
    void UpdateControls(){
      bool ready=!busy&&!ear.Active;
      UpdateCompany(ready);
      asideBadge.IsEnabled=ready;
      sightBadge.IsEnabled=ready;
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
      adventureMenu.IsEnabled=ready;
      sightMenu.IsEnabled=ready;
      practiceMenu.IsEnabled=ready;
      journeyMenu.IsEnabled=ready;
      journalMenu.Header=journalText.Length!=0?"旅伴记忆 · 本次启用…":"旅伴记忆…";
      budget.IsEnabled=live && ready && server!=null && server.Turns>0;
    }
    void ScheduleHide(){
      fade.Stop();
      fade.Interval=TimeSpan.FromSeconds(showingAside?30:17);
      if(!partyTimer.IsEnabled&&editor.Visibility!=Visibility.Visible&&!pin.IsChecked&&!ear.Active&&!busy)fade.Start();
    }
    void ShowText(string s,bool edit,bool proactive=false){
      reminder.Stop();
      LeaveParty();
      showingAside=proactive;asideBadge.Visibility=Visibility.Collapsed;
      line.Text=s;scroll.ScrollToTop();bubble.Visibility=Visibility.Visible;
      editor.Visibility=edit?Visibility.Visible:Visibility.Collapsed;
      RefreshTopic();
      ScheduleHide();
    }
    void Fold(){HideBubble(false);}
    void HideBubble(bool automatic){
      if(reminder.Showing)reminder.Stop();
      if(showingAside&&!automatic)pendingAside=false;
      quietUntil=seconds()+30;
      LeaveParty();
      if(ear.Active) CancelMic();
      fade.Stop();editor.Visibility=Visibility.Collapsed;bubble.Visibility=Visibility.Collapsed;
      asideBadge.Visibility=pendingAside?Visibility.Visible:Visibility.Collapsed;
    }
    void Edit(bool focus){
      reminder.Stop();
      if(showingAside)pendingAside=false;
      asideBadge.Visibility=Visibility.Collapsed;
      LeaveParty();
      fade.Stop();bubble.Visibility=Visibility.Visible;editor.Visibility=Visibility.Visible;
      RefreshTopic();
      if(focus&&IsVisible&&!busy&&!ear.Active){Activate();input.Focus();input.CaretIndex=input.Text.Length;}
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
    void Disconnect(){
      StopJourney();
      speak.IsChecked=shareStats.IsChecked=wander.IsChecked=false;StopWander();Silence("已断开");
      lastAside=null;showingAside=pendingAside=false;asideBadge.Visibility=Visibility.Collapsed;
      replay.IsEnabled=false;replay.Header="回看上次回应";
      waitTimer.Stop();elapsed.Stop();journalText="";var old=server;server=null;if(old!=null)old.Dispose();
    }
    void StopReply(){
      Disconnect();busy=false;UpdateControls();
      ShowText("已停止，临时会话已结束。",true);SetNotice("输入已保留，已处理的内容可能计入额度。");
    }
    async void Send(string party=null){
      if(busy||ear.Active||closed)return;
      var text=input.Text.Trim();
      if(text.Length==0||text.Length>360){SetNotice("请输入 1 至 360 个字。");return;}
      if(!live) {
        ShowText(pulse.Style.LocalAnswer(text,++index),true);input.Clear();SetNotice(DefaultNotice());input.Focus();return;
      }
      if(server==null)server=new Astra{PartyPath=partyPath};
      server.Reserve=keepReserve.IsChecked?pulse.Style.Reserve:0;
      var current=server;busy=true; UpdateControls();
      SetNotice("连接中 · 可以点停止结束本次会话");
      elapsed.Restart();waitTimer.Start();
      ShowText("正在连接 Codex…",true);
      try{
        var answer=await current.Converse(text,journalText,party,pulse.Style);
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
