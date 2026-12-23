using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace Campfire {
  internal sealed class SightWindow:Window {
    readonly Grid root;
    readonly string partyPath;
    bool live;
    readonly SightBinding binding;
    readonly ObserverFiles files;
    readonly SightWalk walk=new SightWalk();
    readonly DispatcherTimer monitor=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(650)};
    readonly ComboBox choices,scenes;
    readonly CheckBox repeat,names,later;
    SightRoster roster;
    SightTool parked;
    CancellationTokenSource pending;
    DateTime nextRead;
    bool demo,closed,previewing,lookingBack,unread;
    internal bool Folded {get;private set;}
    internal bool CanRehearse=true;
    internal JourneyAccess JourneyGate;
    internal bool OnJourney {get{return parked is JourneyWindow&&parked.Watching;}}
    internal bool JourneyStopped {get{return parked is JourneyWindow&&((JourneyWindow)parked).Stopped;}}
    internal TrailVoice TakeIntention(){
      var trip=parked as JourneyWindow;
      return trip==null?null:trip.TakeIntention();
    }
    internal string Rehearsal {get;private set;}
    internal string Conversation {get;private set;}
    internal event Action BadgeChanged;
    internal string BadgeText {get{return !Folded||closed?null:parked!=null?parked.BadgeText:
      repeat.IsChecked!=true?"观察已暂停":unread?"会合简报":"本机观察中";}}
    bool Concealed {get{return later.IsChecked==true&&walk.Latest!=null&&!walk.Latest.Trial&&!walk.Latest.Mutual;}}
    SightReport SelectedTrip {get{return lookingBack||Concealed?walk.Reunion:null;}}

    T Get<T>(string name) where T:class{return (T)root.FindName(name);}
    Button ActionOf(string name){return Get<Button>(name);}
    void Write(string name,string text){Get<TextBlock>(name).Text=text;}
    void Visible(string name,bool yes){Get<FrameworkElement>(name).Visibility=yes?Visibility.Visible:Visibility.Collapsed;}
    static Brush Ink(string hex){return (Brush)new BrushConverter().ConvertFromString(hex);}

    internal SightWindow(string path,SightBinding selected,bool connected,ObserverFiles packages=null){
      partyPath=path;binding=selected;live=connected;
      files=packages??(path==Party.FileName?new ObserverFiles(AppDomain.CurrentDomain.BaseDirectory,Party.DataFolder):null);
      Title="独立视角 · 篝火 V"+BuildInfo.Version;ShowInTaskbar=false;WindowStartupLocation=WindowStartupLocation.CenterScreen;
      using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("Sight"))root=(Grid)XamlReader.Load(s);
      Content=root;
      FitToWorkArea(SystemParameters.WorkArea.Size);
      choices=Get<ComboBox>("Choices");scenes=Get<ComboBox>("Scenes");
      repeat=Get<CheckBox>("Repeat");names=Get<CheckBox>("Names");
      later=Get<CheckBox>("Later");
      scenes.ItemsSource=SightDemo.Scenes;
      scenes.SelectionChanged+=delegate{if(demo&&scenes.SelectedIndex>=0)Play(scenes.SelectedIndex);};
      choices.SelectionChanged+=delegate{
        if(walk.Latest!=null&&walk.Latest.Trial){
          walk.Clear();
          Empty("重新核对队员","选择自创角色作为旅伴，或用普通队员进行一次本机对照。","切换角色会清空上一次对照。");
        }
        var target=choices.SelectedItem as Avatar;
        if(roster!=null&&target!=null)
          Write("Status",!roster.Identifiable(target)?SightRoster.Ambiguous:
            target.IsAvatar?"按「确认自创旅伴」表示你已核对该角色由你创建。只在本次桌宠运行中记住选择。":
            "普通队员只做一次匿名对照，不绑定、不生成、不写入手记。");
        Controls();
      };
      ActionOf("ToggleDemo").Click+=delegate{SetMode(!demo);};
      ActionOf("Next").Click+=delegate{
        int next=(scenes.SelectedIndex+1)%SightDemo.Scenes.Length;
        if(next==0)walk.Clear();
        scenes.SelectedIndex=next;
      };
      ActionOf("Observe").Click+=async delegate{await Read();};
      ActionOf("OnPet").Click+=delegate{
        if(!demo||!CanRehearse||walk.Latest==null||!walk.Latest.Demo||Concealed&&SelectedTrip==null)return;
        Rehearsal=(SelectedTrip??new SightReport(walk.Latest.Theirs)).Local;
        Close();
      };
      ActionOf("CheckFiles").Click+=delegate{CheckFiles();};
      ActionOf("Fold").Click+=delegate{Fold();};
      ActionOf("Trip").Click+=delegate{
        if(Concealed||walk.Reunion==null)return;
        lookingBack=!lookingBack;Briefing();
      };
      later.Click+=delegate{
        if(later.IsChecked==true&&!demo){
          names.IsChecked=false;
          walk.ForgetNames();
        }
        if(walk.Latest!=null)PaintFrame(walk.Latest);else Controls();
      };
      ActionOf("Forget").Click+=delegate{
        binding.Clear();Stop();Initial();
      };
      names.Click+=async delegate{
        if(!binding.Bound||demo||later.IsChecked==true)return;
        walk.ForgetNames();HideFrame();await Read();
      };
      repeat.Click+=delegate{
        if(repeat.IsChecked==true)nextRead=DateTime.UtcNow.AddSeconds(5);
        Write("Status",repeat.IsChecked==true?"可以收起到黑猫继续匿名观察。关闭、最小化或连接失效时停止。":"已停止定时观察。可手动刷新。");
        Controls();
      };
      ActionOf("Preview").Click+=delegate{Preview();};
      ActionOf("Survey").Click+=delegate{OpenSurvey(CreateSurvey());};
      ActionOf("Guide").Click+=delegate{OpenSurvey(CreateGuide());};
      ActionOf("Journey").Click+=delegate{OpenSurvey(CreateJourney());};
      monitor.Tick+=async delegate{await Tick(DateTime.UtcNow);};
      Loaded+=delegate{monitor.Start();};
      Closed+=delegate{
        closed=true;monitor.Stop();
        var popup=TakeSurvey();
        if(popup!=null&&popup.Folded)popup.Close();
        Stop();Folded=false;UpdateBadge();
      };
      StateChanged+=delegate{
        if(!demo&&WindowState==WindowState.Minimized){
          Stop();
          Empty("观察已暂停","还原窗口后，点右上方的读取按钮重新核对。","最小化时清除本次见闻。");
        }
      };
      PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
        if(e.Key==Key.Escape&&!choices.IsDropDownOpen&&!scenes.IsDropDownOpen){e.Handled=true;Close();}
      };
      SetMode(false);
    }

    internal void FitToWorkArea(Size area){
      // Leave room for window chrome on compact or high-DPI desktops.
      double factor=Math.Max(0.5,Math.Min(1,Math.Min((area.Width-32)/732,(area.Height-56)/520)));
      root.LayoutTransform=factor==1?Transform.Identity:new ScaleTransform(factor,factor);
      MinWidth=Math.Ceiling(732*factor)+18;MinHeight=Math.Ceiling(520*factor)+42;
      Width=Math.Max(MinWidth,Math.Min(860,area.Width-12));
      Height=Math.Max(MinHeight,Math.Min(635,area.Height-12));
    }
    void UpdateBadge(){if(BadgeChanged!=null)BadgeChanged();}
    internal void Fold(){
      var current=walk.Latest;
      if(closed||demo||Folded||previewing||pending!=null||repeat.IsChecked!=true||!binding.Matches(current))return;
      if(!current.Current(Party.Read(partyPath))){Lost();return;}
      names.IsChecked=false;
      walk.ForgetNames();
      live=false;Folded=true;unread=false;
      PaintFrame(walk.Latest);
      if(IsVisible)Hide();
      UpdateBadge();
    }
    internal void Resume(bool connected){
      if(closed)return;
      live=connected;Folded=false;
      if(!demo&&walk.Latest!=null&&!walk.Latest.Current(Party.Read(partyPath)))Lost();
      if(unread&&walk.Reunion!=null){lookingBack=true;Briefing();}
      unread=false;Controls();UpdateBadge();
    }
    void Controls(){
      bool reading=pending!=null,picking=roster!=null&&roster.Others.Count>0;
      Visible("LiveTools",!demo);Visible("DemoTools",demo);
      Visible("PickPanel",picking);Visible("BoundTools",binding.Bound);
      Visible("Help",!picking&&!binding.Bound);Visible("Forget",binding.Bound||roster!=null);
      Visible("CheckFiles",!demo&&!binding.Bound&&roster==null&&files!=null);
      ActionOf("CheckFiles").IsEnabled=!reading;
      ActionOf("ToggleDemo").Content=demo?"返回实机":"本机演练";
      var target=choices.SelectedItem as Avatar;
      Visible("Later",demo||binding.Bound||target!=null&&target.IsAvatar);
      later.IsEnabled=!reading;
      Visible("Hint",target==null);
      ActionOf("Observe").Content=reading?"正在核对…":binding.Bound?"刷新视角":!picking?"读取角色":
        target==null?"确认选择":target.IsAvatar?"确认自创旅伴":"仅本机对照";
      ActionOf("Observe").IsEnabled=!reading&&(!picking||roster.Identifiable(target));
      ActionOf("Forget").Content=binding.Bound?"清除选择":"重选";
      choices.IsEnabled=!reading;
      names.IsEnabled=!reading&&later.IsChecked!=true;
      repeat.IsEnabled=!reading&&walk.Latest!=null;
      ActionOf("Preview").IsEnabled=!reading&&walk.Latest!=null;
      ActionOf("Preview").Content=live&&!demo?"预览发给 Astra…":"查看匿名内容";
      ActionOf("Fold").IsEnabled=!demo&&!reading&&repeat.IsChecked==true&&binding.Matches(walk.Latest);
      ActionOf("Trip").IsEnabled=!reading;
      Visible("Survey",!demo&&walk.Latest!=null&&!Folded);
      ActionOf("Survey").IsEnabled=!reading&&!previewing&&!Concealed;
      Visible("Guide",!demo&&walk.Latest!=null&&!Folded);
      ActionOf("Guide").IsEnabled=!reading&&!previewing&&!Concealed;
      Visible("Journey",!demo&&walk.Latest!=null&&!walk.Latest.Trial&&!Folded&&binding.Bound);
      ActionOf("Journey").IsEnabled=!reading&&!previewing&&later.IsChecked!=true;
      ActionOf("Journey").ToolTip=later.IsChecked==true?"「会合再听」开启时不共享分头的见闻。":
        "试试旅伴的打算。默认本机模拟，另行同意才能请 Astra 做决定。角色由你操作。";
      ActionOf("Guide").ToolTip=Concealed?"「会合再听」已开启，请在会合后看路。":
        "请游戏为这位队员试算一小段路。只提建议，角色由你操作。";
      ActionOf("Survey").ToolTip=Concealed?"「会合再听」已开启，请在会合后核对行动。":
        "单独开启后只核对该队员的手动操作，最长两分钟。原有定时观察会停止。";
      ActionOf("OnPet").IsEnabled=demo&&CanRehearse&&walk.Latest!=null&&(!Concealed||SelectedTrip!=null);
    }
    void HideFrame(){
      Visible("Views",false);Visible("Briefing",false);Visible("Empty",true);
      ClearSide("Mine");ClearSide("Their");
      Write("Report","");Write("Time","");Write("Speaker","");Visible("Trip",false);
    }
    void ClearSide(string side){
      Get<StackPanel>(side+"Rows").Children.Clear();
      Write(side+"Count","");Write(side+"Info","");Write(side+"Total","");
    }
    void Empty(string title,string hint,string status){
      HideFrame();
      Write("EmptyTitle",title);Write("EmptyHint",hint);Write("Status",status);
      Write("Connection",demo?"本机演练  ·  已清空旧见闻":binding.Bound?"保留角色选择  ·  等待重新核对":"等待选择第二位角色");
      Controls();
    }
    void Stop(){
      var cancel=pending;pending=null;
      if(cancel!=null)cancel.Cancel();
      repeat.IsChecked=false;names.IsChecked=false;
      walk.Clear();roster=null;choices.ItemsSource=null;lookingBack=unread=false;
      HideFrame();if(Folded&&!closed)UpdateBadge();
    }
    void Initial(){
      if(binding.Bound){
        Empty("重新核对原来的两位角色","本次桌宠运行中已记下选择。点「刷新视角」核对身份，找不到原角色时不会换人。",
          "只有本机临时标记保留到桌宠退出。不会控制角色、改动跟随或写入存档。");
        return;
      }
      var state=Party.Read(partyPath);
      string tip=state.Key==null?"没有连接游戏。点右上角「本机演练」就能体验两边的不同视野。":
        !state.SupportsSight?"当前模组不提供独立视角。实机需要只读 Mod "+BuildInfo.SightMod+"，也可以先演练。":
        "已连接只读接口。点击「读取角色」核对单人队伍，再选择你创建的第二位角色。";
      Empty("从两个位置看同一段路","每边只列出游戏判定可见、且在 12 米内的非队伍角色。黑猫只用旅伴那边的观察整理简报。",
        tip);
    }
    void CheckFiles(){
      if(demo||pending!=null||roster!=null||binding.Bound||files==null)return;
      const string reference=@"artifacts\V"+BuildInfo.Version+@"\CampfireObserver.pak";
      const string target=@"%LOCALAPPDATA%\Larian Studios\Baldur's Gate 3\Mods";
      const string local="只在本机比较文件。未更改任何内容，无法据此判断游戏是否已启用模组。";
      switch(files.Compare()){
        case ObserverFiles.Result.Same:
          Empty("两份模组文件一致","Mods 中的文件与项目中 V"+BuildInfo.Version+" 的包逐字节相同，无需重复复制。下次进入单人游戏后点「读取角色」即可。",local);
          break;
        case ObserverFiles.Result.WalkLab:
          Empty("与单步实验包一致","当前文件与本机的 WalkLab 版本一致。实验需要单独的本机组件和逐次许可。日常只读包与实验包二选一。",local);
          break;
        case ObserverFiles.Result.Different:
          Empty("两份模组文件不同","想用独立视角时，请先退出游戏和启动器，备份原文件，再手动替换为项目中的 "+reference+"。","目标目录  ·  "+target);
          break;
        case ObserverFiles.Result.Missing:
          Empty("Mods 下未找到同名文件","实机需要只读模组和 BG3SE。请按安装说明手动放置 "+reference+"。本机演练无需安装。","目标目录  ·  "+target);
          break;
        case ObserverFiles.Result.NoReference:
          Empty("缺少项目里的参考包","桌宠目录下没有 "+reference+"。从源码运行时请先按开发指南构建只读包。",local);
          break;
        default:
          Empty("暂时无法比较文件","文件可能正在使用、格式不符、超过 1 MiB 或无法读取。下次游戏退出后再核对。",local);
          break;
      }
    }
    void SetMode(bool value){
      Stop();demo=value;scenes.SelectedIndex=-1;
      Write("Mode",value?"合成场景 · 仅本机":"单人 · 只读");
      Get<Border>("Badge").Background=Ink(value?"#F7E6BF":"#DDECE1");
      if(demo)scenes.SelectedIndex=0;else Initial();
      Controls();
    }
    void Play(int index){
      if(index==4){
        walk.Clear();
        Empty("旅伴不在这支队伍里","另一位同名角色仍在队中。身份标记不匹配，已停止观察，不会把那个人当成旅伴。",
          "演练中没有读取游戏、写入手记或连接模型。");
        return;
      }
      ShowFrame(SightDemo.Frame(index));
    }

    internal async Task Read(){
      if(demo||closed||previewing||pending!=null)return;
      var operation=new CancellationTokenSource();
      pending=operation;
      try{
        var state=Party.Read(partyPath);
        // A click can arrive after a reload but before the next monitor tick.
        if(!StillCurrent(state)){Lost();return;}
        Avatar comparison=null;
        if(!binding.Bound&&roster!=null&&roster.Others.Count>0){
          var chosen=choices.SelectedItem as Avatar;
          if(chosen!=null&&!chosen.IsAvatar)comparison=chosen;
          else{
            binding.Choose(roster,chosen,state);
            roster=null;choices.ItemsSource=null;walk.Clear();
          }
        }
        var query=new SightQuery(state,binding,!Folded&&later.IsChecked!=true&&names.IsChecked==true,roster,comparison);
        Controls();Write("Status","正在本机核对游戏回执，未连接模型…");
        var result=await query.Capture(partyPath,binding,operation.Token);
        if(pending!=operation||closed||demo)return;
        if(result.Roster!=null){
          roster=result.Roster;
          choices.ItemsSource=roster.Others;choices.SelectedIndex=-1;
          bool found=roster.Others.Count>0;
          bool playable=roster.Others.Exists(person=>person.IsAvatar);
          Empty(playable?"核对你的第二位角色":found?"可用普通队员做一次对照":"尚未找到可用的第二位角色",
            playable?"请核对名称与操控标记，选择你自己创建的角色。只有你能确认自创身份。普通队员只能做本机对照。":
            found?"当前队伍没有可用的第二位玩家角色。选普通队员也能对照两边的视野，无需新开存档。不会绑定旅伴或请求生成。":
            "需要同一单人队伍中另一名可操控的队员。召唤物和离队角色不会代替旅伴。也可使用本机演练。",
            "角色名仅供本机核对。程序不会创建角色、改变跟随关系或代替你行动。");
          Write("Connection","房主  ·  "+roster.Main.ToString());
        }else{
          bool matched=result.Frame.Trial?comparison!=null&&result.Frame.Other.Ref==comparison.Ref:binding.Matches(result.Frame);
          if(!matched||!result.Frame.Current(Party.Read(partyPath)))
            throw new Notice("等候期间角色或队伍已变，旧视角已清空。");
          if(result.Frame.Trial)walk.Clear();
          ShowFrame(result.Frame);
          nextRead=DateTime.UtcNow.AddSeconds(5);
        }
      }catch(OperationCanceledException){}
      catch(Exception e){
        if(pending==operation&&!closed){
          Stop();
          Empty("本次未采用任何见闻",e is Notice?e.Message:"读取失败。请检查本机文件或连接。",
            "未发起模型请求。可以重新核对，或先使用本机演练。");
        }
      }finally{
        if(pending==operation)pending=null;
        operation.Dispose();if(!closed)Controls();
      }
    }
    void Lost(){
      Stop();Empty("已清空旧视角","队伍、载入或战斗状态已变。回到探索后可以重新核对。",
        "定时观察已停止。不会把上一段见闻带进新的载入。");
    }
    bool StillCurrent(Party state){
      return (roster==null||roster.Current(state))&&(walk.Latest==null||walk.Latest.Current(state));
    }
    internal async Task Tick(DateTime now){
      if(demo||closed||WindowState==WindowState.Minimized)return;
      if(walk.Latest==null&&roster==null)return;
      var state=Party.Read(partyPath);
      if(!StillCurrent(state)){Lost();return;}
      if(!previewing&&pending==null&&repeat.IsChecked==true&&now>=nextRead)await Read();
    }
    internal SightPreview CreatePreview(){
      var snapshot=walk.Latest;
      if(snapshot==null||snapshot.Trial||pending!=null||Folded)return null;
      var reunion=SelectedTrip;
      if(Concealed&&reunion==null)return null;
      return new SightPreview(snapshot,live,()=>!closed&&!demo&&!Folded&&live&&walk.Latest==snapshot
        &&reunion==SelectedTrip&&(!Concealed||reunion!=null)&&binding.Matches(snapshot)&&snapshot.Current(Party.Read(partyPath)),
        cancel=>ConfirmPair(snapshot,cancel),reunion);
    }
    async Task ConfirmPair(SightFrame snapshot,CancellationToken cancel){
      try{
        var verify=new SightQuery(Party.Read(partyPath),binding,snapshot);
        if(!(await verify.Capture(partyPath,binding,cancel)).Verified)
          throw new Notice("暂时无法核对旅伴身份，未发送。");
      }catch(Notice e){
        if(!closed&&walk.Latest==snapshot&&!cancel.IsCancellationRequested){
          Stop();Empty("未能复核旅伴身份",e.Message,"定时观察已停止。未发送这条简报。");
        }
        throw;
      }
    }
    internal SurveyWindow CreateSurvey(){
      return CreateTool(frame=>new SurveyWindow(partyPath,binding,frame));
    }
    internal GuideWindow CreateGuide(){
      return CreateTool(frame=>new GuideWindow(partyPath,binding,frame,later.IsChecked!=true));
    }
    internal JourneyWindow CreateJourney(){
      if(later.IsChecked==true||!binding.Bound||walk.Latest==null||walk.Latest.Trial)return null;
      return CreateTool(frame=>new JourneyWindow(JourneyGate,partyPath,binding,frame));
    }
    T CreateTool<T>(Func<SightFrame,T> create) where T:SightTool{
      var frame=walk.Latest;
      if(closed||demo||Folded||previewing||pending!=null||Concealed||frame==null||frame.Demo)return null;
      if(!(frame.Trial?!binding.Bound&&frame.Scope==binding.Scope:binding.Matches(frame)))return null;
      if(!frame.Current(Party.Read(partyPath))){Lost();return null;}
      var dialog=create(frame);
      dialog.Starting+=delegate{
        if(closed||Folded||demo||pending!=null||walk.Latest!=frame||Concealed||
          (dialog is JourneyWindow&&later.IsChecked==true))
          throw new Notice("原视角已改变，未开始核对。");
        Stop();
        Empty("已暂停独立视角","结束核对后可重新读取角色或刷新视角。","原有定时观察已停止。");
      };
      return dialog;
    }
    // Only one read-only activity may be active. Fold the entire
    // modal stack so the rest of the pet can resume its normal controls.
    internal void ParkSurvey(SightTool window){
      if(closed||parked!=null||!window.Folded||walk.Latest!=null||pending!=null)return;
      parked=window;parked.Changed+=UpdateBadge;Folded=true;live=false;
      if(IsVisible)Hide();
      UpdateBadge();
    }
    internal SightTool TakeSurvey(){
      var popup=parked;parked=null;
      if(popup!=null)popup.Changed-=UpdateBadge;
      return popup;
    }
    internal void ShowCurrent(){
      var survey=TakeSurvey();
      if(survey!=null){
        survey.Resume();
        OpenSurvey(survey);
        if(Folded||closed)return;
      }
      ShowDialog();
    }
    void OpenSurvey(SightTool window){
      if(window==null)return;
      previewing=true;
      try{
        window.Owner=this;window.ShowDialog();
        if(window.Folded)ParkSurvey(window);
        else if(window is JourneyWindow&&((JourneyWindow)window).Conversation!=null){
          Conversation=((JourneyWindow)window).Conversation;Close();
        }
      }
      finally{
        previewing=false;
        if(!closed&&!Folded){
          nextRead=DateTime.UtcNow.AddSeconds(5);
          if(walk.Latest==null)Initial();
          else if(!StillCurrent(Party.Read(partyPath)))Lost();else Controls();
        }
      }
    }
    void Preview(){
      if(previewing)return;
      var popup=CreatePreview();
      if(popup==null)return;
      previewing=true;
      try{popup.Owner=this;popup.ShowDialog();}
      finally{previewing=false;nextRead=DateTime.UtcNow.AddSeconds(5);}
    }

    void ShowFrame(SightFrame frame){
      var before=walk.Reunion;
      bool away=walk.AwaySamples>0;
      walk.Add(frame);
      if(walk.Reunion==null||(!away&&walk.AwaySamples>0))lookingBack=false;
      if(walk.Reunion!=null&&walk.Reunion!=before){
        lookingBack=true;
        if(Folded){unread=true;UpdateBadge();}
      }
      PaintFrame(frame);
    }
    void Briefing(){
      var snapshot=walk.Latest;
      bool reunion=SelectedTrip!=null;
      Visible("Trip",!Concealed&&walk.Reunion!=null);
      ActionOf("Trip").Content=reunion?"看这一眼":"会合简报";
      bool show=snapshot!=null&&!snapshot.Trial&&(!Concealed||reunion);
      Visible("Briefing",show);
      if(!show){Write("Report","");Write("Speaker","");return;}
      var report=reunion?walk.Reunion:new SightReport(snapshot.Theirs);
      Write("Report",report.Local);
      Write("Speaker",(demo?"演练  ·  ":"")+(reunion?(Concealed?"上次会合":"会合简报")+"  ·  分开时 "+report.AwaySamples+" 次采样":
        walk.AwaySamples>0?"旅伴简报  ·  分开记录中":"旅伴简报")+"  ·  本机整理");
    }
    void PaintFrame(SightFrame frame){
      Visible("Empty",false);Visible("Views",true);
      Visible("TheirCard",!Concealed);Visible("Sealed",Concealed);
      Write("OtherHeading",frame.Trial?"队员对照":"旅伴那边");
      Write("Time",demo?"演练 · 第 "+walk.Samples+" 次观察":frame.Observed.ToLocalTime().ToString("HH:mm:ss")+" 采样");
      Write("Connection",frame.Separation+(Concealed?"  ·  会合后展开":"  ·  双方都记录到 "+frame.Shared+" 个角色"));
      var numbers=new Dictionary<string,int>();
      // When waiting for a meeting, even the left-side numbering and shared
      // markers must be independent of the unseen right side.
      if(!Concealed)foreach(var person in frame.Theirs.People)numbers[person.Ref]=numbers.Count+1;
      foreach(var person in frame.Mine.People)if(!numbers.ContainsKey(person.Ref))numbers[person.Ref]=numbers.Count+1;
      Card("Mine",frame.Main,frame.Mine,Concealed?null:frame.Theirs,walk.Mine,numbers);
      if(Concealed)ClearSide("Their");
      else Card("Their",frame.Other,frame.Theirs,frame.Mine,walk.Theirs,numbers);
      Briefing();
      Write("Status",frame.Trial?"只在本机做单次队员对照。未绑定旅伴，不会将这些结果发给模型。":
        Concealed?(demo?"演练使用虚构数据。":"只在本机匿名观察。")+"分开时隐藏旅伴记录和共同标记。取消「会合再听」可提前查看。":
        demo?"演练使用虚构数据。简报只取旅伴这一侧，不读取游戏、写入手记或请求生成。":
        "编号仅用于本次对照。双方都记录到的角色标为「共同」。未列出不代表不可见或安全。");
      Controls();
    }
    void Card(string side,Avatar seat,FieldOfView view,FieldOfView opposite,SightMemory memory,Dictionary<string,int> numbers){
      Write(side+"Count",view.People.Count+" 个角色"+(view.Partial?" · 不完整":""));
      Write(side+"Info",seat.Seat+"  ·  可见且在 12 米内  ·  排除队员");
      var panel=Get<StackPanel>(side+"Rows");
      panel.Children.Clear();
      var color=Ink(side=="Mine"?"#8C5425":"#156354");
      if(view.People.Count==0){
        panel.Children.Add(new TextBlock{Text=view.Partial?"这次没有可确认的角色，视野信息不全。":"这次未记录到符合条件的角色。",
          Margin=new Thickness(0,18,0,0),Foreground=color,FontSize=13,TextWrapping=TextWrapping.Wrap});
      }
      int first=0;
      foreach(var person in view.People){
        var line=new DockPanel{Margin=new Thickness(0,7,3,7)};
        var distance=new TextBlock{Text=Sighting.Range(person.Decimetres),FontWeight=FontWeights.SemiBold,
          VerticalAlignment=VerticalAlignment.Center,Foreground=color,FontSize=13,TextAlignment=TextAlignment.Right,MinWidth=53};
        DockPanel.SetDock(distance,Dock.Right);line.Children.Add(distance);
        if(opposite!=null&&opposite.Contains(person)){
          var common=new Border{CornerRadius=new CornerRadius(6),Background=Ink("#E7ECE3"),Padding=new Thickness(7,3,7,3),
            VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(5,0,7,0),
            Child=new TextBlock{Text="共同",FontSize=12,Foreground=Ink("#446555")}};
          DockPanel.SetDock(common,Dock.Right);line.Children.Add(common);
        }
        if(memory.First(person))first++;
        var number=new Border{Width=28,Height=28,CornerRadius=new CornerRadius(14),
          Background=Ink(side=="Mine"?"#FAEDD7":"#E1F0E7"),Margin=new Thickness(0,0,9,0),
          Child=new TextBlock{Text=numbers[person.Ref].ToString("00"),Foreground=color,FontSize=12,
          FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center}};
        DockPanel.SetDock(number,Dock.Left);line.Children.Add(number);
        var label=new TextBlock{Text=person.Label??"附近角色",VerticalAlignment=VerticalAlignment.Center,
          TextTrimming=TextTrimming.CharacterEllipsis,ToolTip=person.Label};
        line.Children.Add(label);panel.Children.Add(line);
      }
      string total=memory.Capped?"本段已记满 "+memory.Count+" 个角色":"本段累计 "+memory.Count+" 个  ·  本次新记 "+first+" 个";
      Write(side+"Total",total);Get<ScrollViewer>(side+"Scroll").ScrollToHome();
    }
  }

  // Interactive local rehearsal. These synthetic references are never valid game bindings.
  internal static class SightDemo {
    internal static readonly string[] Scenes={"01   岔路分开  ·  各自见闻","02   转过墙角  ·  视线受阻",
      "03   路口碰面  ·  重新同组","04   读档重认  ·  队员换号","05   暂时离队  ·  同名也不替换",
      "06   视野不全  ·  保留不确定性"};
    internal static SightFrame Frame(int scene){
      if(scene<0||scene>=Scenes.Length||scene==4)throw new ArgumentOutOfRangeException();
      var lead=new Avatar("lead",1,true);
      var friend=new Avatar("friend",scene>=3?4:2,false);
      var mine=new List<Sighting>();
      var friendSide=new List<Sighting>();
      bool together=scene==2;
      int gap=scene==1?235:together?19:180;
      mine.Add(new Sighting("walker",24,"行人"));
      mine.Add(new Sighting("vendor",86,"摊主"));
      if(together){
        friendSide.Add(new Sighting("walker",35,"行人"));
        friendSide.Add(new Sighting("vendor",77,"摊主"));
      }else if(scene==1){
        friendSide.Add(new Sighting("porter",57,"搬运工"));
      }else if(scene!=5){
        friendSide.Add(new Sighting("porter",18,"搬运工"));
        friendSide.Add(new Sighting("walker2",64,"行人"));
        friendSide.Add(new Sighting("vendor",101,"摊主"));
      }
      return new SightFrame(scene<3?"demo-a":"demo-b","local",lead,friend,together,gap,
        new FieldOfView(mine,false),new FieldOfView(friendSide,scene==5),true,together);
    }
  }
}
