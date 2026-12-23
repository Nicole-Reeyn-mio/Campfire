using System;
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
  internal sealed class JourneyWindow:SightTool {
    readonly Grid root;
    readonly SightBinding binding;
    readonly SightFrame frame;
    readonly string partyPath;
    readonly JourneyAccess access;
    readonly Companionship style;
    readonly DispatcherTimer clock=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(350)};
    readonly ComboBox scene;
    readonly RadioButton online;
    readonly CheckBox again,hint,walk;
    readonly bool lab;
    bool Pilot {get{return lab&&walk.IsChecked==true;}}
    bool lastTrial;
    string probeStatus;
    TrailOptions probeView;
    readonly bool hints;
    readonly int pace;
    CancellationTokenSource pending;
    Expedition journey;
    TrailLeg voiced;
    internal TrailVoice Rehearsal {get;private set;}
    internal string Conversation {get;private set;}
    bool CanDiscuss {get{return !closed&&!failed&&pending==null&&style.Lively&&journey!=null&&
        journey.Conversation()!=null&&access!=null&&access.Style==style&&(access.CanDiscuss==null||access.CanDiscuss());}}
    internal TrailVoice TakeIntention(){
      if(closed||failed||journey==null||journey.Steps.Count==0||(!Practice&&!Folded))return null;
      var step=journey.Steps[journey.Steps.Count-1];
      if(!step.Confirmed||step==voiced||(step.Added.HasValue&&!Practice))return null;
      voiced=step;return new TrailVoice(step.Decision,journey.Online,Practice);
    }
    bool closed,failed,expired;
    string problem;
    internal Task Current {get;private set;}
    internal override bool Watching {get{return !closed&&pending!=null&&!pending.IsCancellationRequested&&journey!=null&&journey.Started;}}
    internal override string BadgeText {
      get{return failed||journey==null?"旅途已停止":journey.Badge??"准备出发";}
    }
    internal bool Requesting {get{return Watching&&journey.Online;}}
    internal bool Stopped {get{return failed||closed;}}
    bool Practice {get{return frame==null;}}
    bool Online {get{return online.IsChecked==true;}}
    T Get<T>(string name) where T:class{return (T)root.FindName(name);}
    Button ButtonOf(string name){return Get<Button>(name);}
    void Write(string name,string value){Get<TextBlock>(name).Text=value;}
    void Visible(string name,bool shown){Get<FrameworkElement>(name).Visibility=shown?Visibility.Visible:Visibility.Collapsed;}
    internal JourneyWindow(JourneyAccess gate,string path=null,SightBinding selected=null,SightFrame pair=null,int stepMs=150){
      access=gate;partyPath=path;binding=selected;frame=pair==null?null:pair.SeatsOnly();pace=stepMs;
      style=gate==null?Companionship.Quiet:gate.Style;
      Title="旅伴的打算 · 篝火 V"+BuildInfo.Version;
      ShowInTaskbar=false;WindowStartupLocation=WindowStartupLocation.CenterOwner;ResizeMode=ResizeMode.CanMinimize;
      using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("Journey"))root=(Grid)XamlReader.Load(s);
      Content=root;
      var area=SystemParameters.WorkArea;
      double scale=Math.Max(0.45,Math.Min(1,Math.Min((area.Width-34)/760,(area.Height-60)/612)));
      root.LayoutTransform=scale==1?Transform.Identity:new ScaleTransform(scale,scale);
      Width=Math.Ceiling(760*scale)+16;Height=Math.Ceiling(612*scale)+39;
      scene=Get<ComboBox>("Scene");again=Get<CheckBox>("Continue");hint=Get<CheckBox>("Hint");
      online=Get<RadioButton>("Online");online.ToolTip="使用 GPT-6.3 Astra 和现有 Codex 订阅。需先在黑猫菜单切换模式、取消静音并清空草稿。";
      again.ToolTip="只在确认落脚点和见闻后重新观察。每段最多决定一次，等候就结束。";
      again.Content="停稳后继续，整趟最多 "+style.Legs+" 次";
      scene.ItemsSource=PracticeTrail.Scenes;scene.SelectedIndex=0;
      Visible("Scene",Practice);Visible("Hint",!Practice);again.IsChecked=Practice;
      walk=Get<CheckBox>("Walk");
      var state=Practice?null:Party.Read(path);
      hints=state!=null&&state.SupportsHint;
      lab=state!=null&&state.SupportsWalk&&!frame.Trial&&frame.Other.IsAvatar;
      Visible("Walk",lab);
      if(lab)again.Content="停稳后继续（最多 "+style.Legs+" 次）";
      walk.Click+=delegate{
        if(!lab||closed||pending!=null)return;
        hint.IsChecked=again.IsChecked=false;
        clock.Stop();journey=null;failed=expired=false;problem=probeStatus=null;Paint();
      };
      hint.ToolTip=hints?"只给单人主机的本地客户端发送短时方向提示。不会控制行走。":"当前游戏未提供路标。";
      hint.Click+=delegate{
        if(closed||pending!=null||Practice)return;
        clock.Stop();journey=null;failed=expired=false;problem=probeStatus=null;Paint();
      };
      Write("Origin",Practice?"虚构场景  ·  本机试走":"游戏只读  ·  "+frame.Other.Seat+"  ·  由你操作");
      ButtonOf("Probe").Click+=delegate{
        if(!lab||closed||pending!=null||Pilot||Online||journey!=null)return;
        Current=InspectOnly();
      };
      ButtonOf("Replay").Click+=delegate{
        if(!Practice||closed||pending!=null)return;
        var replay=new WalkReplayWindow{Owner=this};replay.ShowDialog();
      };
      ButtonOf("Look").Click+=delegate{Begin(false);};
      ButtonOf("Go").Click+=delegate{Begin(true);};
      ButtonOf("Stop").Click+=delegate{StopOrReturn();};
      ButtonOf("Fold").Click+=delegate{if(!Practice)FoldToPet();};
      ButtonOf("OnPet").Click+=delegate{
        if(!Practice||pending!=null||failed)return;
        Rehearsal=TakeIntention();
        if(Rehearsal!=null)Close();
      };
      ButtonOf("Discuss").Click+=delegate{
        if(!CanDiscuss)return;
        Conversation=journey.Conversation();Close();
      };
      online.Checked+=delegate{Switch();};online.Unchecked+=delegate{Switch();};
      scene.SelectionChanged+=delegate{if(Practice&&pending==null)Begin(false);};
      again.Checked+=delegate{Controls();};again.Unchecked+=delegate{Controls();};
      PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
        if(e.Key==Key.Escape){e.Handled=true;if(!e.IsRepeat)StopOrReturn();}
      };
      clock.Tick+=delegate{Tick();};
      Closed+=delegate{closed=true;clock.Stop();if(pending!=null)pending.Cancel();};
      if(Practice)Begin(false);else Paint();
    }
    void Switch(){
      if(closed||pending!=null)return;
      if(probeStatus!=null){probeStatus=problem=null;failed=false;}
      again.IsChecked=Practice&&!Online;
      if(Practice)Begin(false);
      else{
        if(journey!=null&&journey.Started){journey=null;failed=false;problem=null;expired=false;}
        Paint();
      }
    }
    void Tick(){
      if(closed||journey==null)return;
      if(!journey.Current){
        if(pending!=null){
          problem="连接、旅伴或订阅许可有变。这趟已停止。";
          pending.Cancel();clock.Stop();
        }else if(!journey.Started){expired=true;clock.Stop();Paint();}
        return;
      }
      if(pending==null&&journey.Seconds==0){
        expired=true;clock.Stop();Paint();return;
      }
      Controls();
    }
    void StopOrReturn(){
      if(closed)return;
      if(pending==null){Close();return;}
      problem=Pilot?"已撤回本次许可，请松开 F7。":"已停止。不会再请求决定，也不会操作角色。";
      pending.Cancel();clock.Stop();Controls();
    }
    // No Expedition, model request, movement permission or destination
    // claim. The diagnostic is a different request all the way to SDL.
    async Task InspectOnly(){
      var call=pending=new CancellationTokenSource();
      failed=expired=lastTrial=false;problem=null;clock.Stop();
      probeView=null;
      probeStatus="正在核对身份和一条短路。请切回游戏，保持站定。";
      try{
        again.IsChecked=hint.IsChecked=false;
        Paint();StartReading();
        var state=Party.Read(partyPath);
        if(!state.SupportsWalk)throw new Notice("尚未连上实验包。");
        var offer=new TrailOffer(frame,state,binding);
        await offer.Read(partyPath,binding,call.Token);
        await offer.Read(partyPath,binding,call.Token);
        probeView=offer.Options;
        var route=new RouteGuide(offer.Pair,offer.Options.Approach,Party.Read(partyPath),binding,offer,true,true);
        await route.Plan(partyPath,binding,call.Token);
        await route.Watch(partyPath,binding,false,true,call.Token,delegate{
          if(!closed&&route.WalkPhase<2){
            probeStatus=route.WalkPhase==0?"正在连接原生组件。":"请让游戏保持在前台，等待镜头稳定。";
            Paint();
          }
        });
        call.Token.ThrowIfCancellationRequested();
        if(route.WalkPhase!=24)throw new Notice("没有收到检查结果。");
        probeStatus=WalkLease.Label(24);
      }catch(Exception error){
        failed=true;
        if(problem==null)problem=error is Notice?error.Message:"未能完成检查，没有尝试行走。";
      }finally{
        pending=null;call.Dispose();if(!closed)Paint();probeView=null;
      }
    }
    void Begin(bool run){
      if(closed||pending!=null)return;
      if(run&&(journey==null||!journey.Ready||expired||failed||Online&&(access==null||!access.Allowed)))return;
      Current=Work(run);
    }
    async Task Work(bool run){
      var call=pending=new CancellationTokenSource();
      failed=expired=false;problem=null;
      try{
        if(!run){
          journey=null;voiced=null;lastTrial=false;probeStatus=null;
          if(!Practice)StartReading();
          ITrail source=Practice?(ITrail)new PracticeTrail(scene.SelectedIndex,pace):
            new GameTrail(partyPath,binding,frame,!Pilot&&hint.IsChecked==true,Pilot);
          journey=new Expedition(source,access,Paint);
        }
        clock.Start();
        if(run)await journey.Run(Online,!Pilot&&again.IsChecked==true,call.Token);
        else await journey.Prepare(call.Token);
        call.Token.ThrowIfCancellationRequested();
      }catch(Exception error){
        failed=true;
        if(problem==null)problem=error is Notice?error.Message:
          "未能核实本次旅途，已停止。不会自动重试。";
      }finally{
        pending=null;call.Dispose();
        if(failed||run||closed)clock.Stop();
        if(!closed){
          if(run&&Online)again.IsChecked=false;
          if(run&&Pilot){lastTrial=true;walk.IsChecked=false;}
          Paint();
        }
      }
    }
    void Controls(){
      bool free=!closed&&pending==null;
      bool can=access!=null&&access.Allowed;
      bool ready=free&&!failed&&!expired&&journey!=null&&journey.Ready;
      bool requested=journey!=null&&journey.Started;
      scene.IsEnabled=free;online.IsEnabled=free&&can;
      Get<RadioButton>("Local").IsEnabled=free;
      again.IsEnabled=free&&!requested&&!Pilot;
      hint.IsEnabled=free&&hints&&!Pilot;
      walk.IsEnabled=lab&&free;
      Get<RadioButton>("Local").Content=Pilot?"本机决定":"本机模拟";
      ButtonOf("Stop").Content=free?"返回":"停止这趟";
      var go=ButtonOf("Go");
      go.Content=Pilot?(Online?"同意请求一次并准备试走":"准备单步试走"):Online?(again.IsChecked==true?"同意并请求  ·  最多 "+style.Legs+" 次":"同意并请求 Astra 一次"):"开始本机模拟";
      go.IsEnabled=ready&&(!Online||can);
      ButtonOf("Look").IsEnabled=free;
      ButtonOf("Look").Content=Practice?"重新准备":journey==null?"看一眼现场":"重新观察";
      Visible("Probe",lab&&!Pilot&&!Online&&journey==null);
      ButtonOf("Probe").IsEnabled=free;
      Visible("Replay",Practice&&free&&!requested);
      Visible("Fold",!Practice&&Watching);
      Visible("OnPet",Practice&&free&&requested&&!failed&&journey.Steps.Count!=0);
      Visible("Discuss",free&&requested&&!failed&&journey.Conversation()!=null);
      ButtonOf("Discuss").IsEnabled=CanDiscuss;
      ButtonOf("Discuss").ToolTip=CanDiscuss?"只把一个相关问题放进聊天草稿，你可以改好再发。":"先处理聊天草稿或正在进行的对话。";
      Write("Counter",requested?"已决定 "+journey.Steps.Count+" 次  ·  订阅请求 "+journey.Requests+" 次":
        ready?"本次观察还剩 "+journey.Seconds+" 秒":free?"尚未发送":"正在观察");
    }
    void Paint(){
      if(closed)return;
      var question=journey==null?null:journey.Question;
      var options=question==null?null:question.Options;
      bool running=journey!=null&&journey.Started;
      bool steps=running&&journey.Steps.Count!=0;
      bool trial=Pilot||lastTrial&&running;
      Write("Origin",Practice?"虚构场景  ·  本机试走":trial&&pending==null&&lastTrial?"单步实验记录  ·  "+frame.Other.Seat:trial?"单步实验  ·  "+frame.Other.Seat+"  ·  松开 F7 停止":
          "游戏只读  ·  "+frame.Other.Seat+"  ·  由你操作");
      Write("Source",Online?"GPT-6.3 Astra  ·  真实订阅":trial?"本机决定  ·  不请求模型":"本机模拟  ·  不请求模型");
      Get<Border>("SourceBadge").Background=Brush(Online?0xFAE2BB:0xDEEEE4);
      Write("Gap",options==null?"待观察":options.Gap);
      Write("People",options==null?"待观察":options.Close+" 位     /     "+options.Mid+" 位     /     "+options.Far+" 位");
      Write("Choices",options==null?"待核对":question.Choices);
      Write("Heading",steps?(Online?"Astra 的打算与核对结果":"模拟打算与核对结果"):
        Online?"即将发送的内容":Practice?"本机演练的起点":"旅伴自己的视角");
      Visible("Explanation",!steps);Visible("Steps",steps);Visible("JourneyScroll",steps);
      if(steps)Timeline();
      else{
        Get<StackPanel>("Steps").Children.Clear();
        Write("Preview",Pilot&&!Online?
          (question!=null?"旅伴会根据自己的视野选择是否走一步。"+question.Options.People+"。":"仅限游戏里的第二位自创旅伴。请先手动分组，选中这位旅伴。")+"\n"+
          "游戏保持前台，等提示后按住 F7，最多行走 4 秒。松手、切窗或操作鼠标会撤回方向。\n"+
          "请先确认 F7 没有绑定游戏动作。已有手柄、战斗中或无法核对时，不启动。":
          question!=null?(Online?question.Text:question.Local):
          "看一眼现场会结束原有定时观察。只检查这位旅伴的视野、分组和可走的短路。\n"+
          "两人需分组、在同一层，且能互相看见。出现敌意或信息不全就停。\n"+
          "你仍然控制角色。建议通过复核后，选中旅伴，按游戏平常的方式走。");
        Write("Privacy",Pilot?"本次会尝试让真实角色行走，可能切换游戏的操作界面。请只在可回退的测试存档使用。"+
          (Online?"仅把上面的匿名观察交给 Astra 决定一次。":"方向和停止都由本机处理。"):
          Online?style.Name+" · 每次独立对话。续问带新观察、上一段方向和新增人数，回到近处可带本趟最近一次发现的人数。"+style.JourneyLimit+"不附姓名、坐标、聊天、日志或便笺。":
          Practice?"只用本机规则选择打算和试走，不读游戏，不消耗额度。可换一个场景，看看遇到阻碍或敌意时会怎样。":
          "本机规则只提出打算。不会自动移动、请求模型或记录到手记。开启游戏内路标后，选中队员时会尝试提示方向和落点。");
      }
      string status=failed?problem:expired?"现场已改变或过期，请重新观察。":journey==null?
        "先在本机观察，确认后再出发。":journey.Status;
      Write("Status",status);
      Write("Help",lastTrial&&running&&pending==null?"本次行走许可已撤回。再次试走需要重新勾选和观察。":Pilot?"实验组件单独安装。切回游戏，等提示再按住 F7。松开即停，本次只允许一步。":
        Online?(running&&pending==null?"已经发送的请求可能消耗订阅额度。未采用的回答不会重发。":
        "点击同意后才会消耗 Codex 订阅额度。可按 Esc 停止。"):
        Practice?"切换到 Astra 需先在黑猫菜单选择订阅模式。演练不会写入冒险经历。":
        "按 Esc 或右键黑猫上方的提示可停止观察。游戏里的移动由你控制。");
      Controls();
      if(lab&&!Pilot&&!Online&&journey==null)Write("Help","可先点「只检查，不走」，切回游戏几秒。无需按键，不会接管角色。");
      if(probeStatus!=null){
        if(probeView!=null&&!failed){
          Write("Gap",probeView.Gap);
          Write("People",probeView.Close+" 位     /     "+probeView.Mid+" 位     /     "+probeView.Far+" 位");
          Write("Choices",probeView.Choices);
        }
        Write("Origin","行走检查  ·  "+frame.Other.Seat+"  ·  保持站定");
        Write("Source","仅本机检查  ·  不请求模型");
        Write("Heading","检查实验组件能否收到现场信号");
        Write("Preview","检查当前选中的旅伴、分组、路线、镜头和原生组件。\n"+
          "无需按 F7。检查只接收归零信号，不会创建虚拟手柄。\n"+
          "检查通过也无法确认游戏能否控制这位角色，或能否及时停稳。");
        Write("Privacy","这次检查不会授权行走，不写入手记。试走需要重新勾选 F7 单步实验并确认。");
        Write("Counter","订阅请求 0 次");
        Write("Status",failed?problem:probeStatus);
        Write("Help",pending==null?"本次检查已经结束。行走仍然关闭。":"切回游戏停留几秒再来看结果。可随时点停止。");
      }
      UpdateBadge();
    }
    static Brush Brush(int rgb){
      return new SolidColorBrush(Color.FromRgb((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb));
    }
    void Timeline(){
      var rows=Get<StackPanel>("Steps");
      int before=rows.Children.Count;
      rows.Children.Clear();
      for(int i=0;i<journey.Steps.Count;i++){
        var step=journey.Steps[i];
        var row=new DockPanel{Height=66,Margin=new Thickness(0,0,0,3)};
        var word=step.Confirmed?TrailDecision.Label(step.Decision.Intent):"复核";
        row.Children.Add(new Border{Width=94,CornerRadius=new CornerRadius(9),Background=Brush(0xE4EDE0),
          Child=new TextBlock{Text="0"+(i+1)+"   "+word,FontSize=15,Foreground=Brush(0x185347),
            FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center}});
        var info=new StackPanel{Margin=new Thickness(14,0,0,0),VerticalAlignment=VerticalAlignment.Center};
        info.Children.Add(new TextBlock{Text=step.Confirmed?step.Decision.Line:"等待确认旅伴的打算",TextWrapping=TextWrapping.Wrap,FontSize=14});
        info.Children.Add(new TextBlock{Text=step.Outcome,FontSize=13,TextWrapping=TextWrapping.Wrap,
          Foreground=Brush(0x80552C),Margin=new Thickness(0,3,0,0)});
        row.Children.Add(info);rows.Children.Add(row);
      }
      if(rows.Children.Count>before)Get<ScrollViewer>("JourneyScroll").ScrollToEnd();
    }
  }
}
