using System;
using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace Campfire {
  internal sealed class PracticeWindow:Window {
    readonly Grid root;
    readonly ComboBox scenes;
    readonly PracticeBoard board=new PracticeBoard();
    readonly DispatcherTimer pulse=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(30)};
    readonly Stopwatch time=new Stopwatch();
    long next,hop;
    bool closed,explore;
    BoardRound Round {get{return board.Round;}}
    internal Practice Lesson {get{return Round as Practice;}}
    internal ScoutTrip Trip {get{return Round as ScoutTrip;}}
    internal bool CanRehearse=true;
    internal string Rehearsal {get;private set;}
    internal bool Ticking {get{return pulse.IsEnabled;}}
    Button ButtonOf(string name){return (Button)root.FindName(name);}
    void Write(string name,string s){((TextBlock)root.FindName(name)).Text=s;}

    internal PracticeWindow(){
      Title="旅伴行动 · 本机演练 · 篝火 V"+BuildInfo.Version;ShowInTaskbar=false;
      WindowStartupLocation=WindowStartupLocation.CenterScreen;ResizeMode=ResizeMode.CanMinimize;
      using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Practice"))root=(Grid)XamlReader.Load(stream);
      Content=root;Fit(SystemParameters.WorkArea.Size);
      ((Viewbox)root.FindName("Map")).Child=board;
      board.Choose=delegate(int cell){if(!closed&&!Round.Running){Round.Select(cell);Update();}};
      scenes=(ComboBox)root.FindName("Scenes");
      scenes.SelectionChanged+=delegate{if(!closed&&scenes.SelectedIndex>=0)Reset();};
      ButtonOf("Restart").Click+=delegate{Reset();};
      ButtonOf("Switch").Click+=delegate{if(!closed&&!Round.Running)SetMode(!explore);};
      ButtonOf("Confirm").Click+=delegate{
        if(explore&&Trip.Report!=null){
          if(CanRehearse){Rehearsal=Trip.Report.Local;Close();}
        }else if(explore&&Trip.Visited&&Trip.Pick<0){
          if(Trip.ComeBack())StartClock();Update();
        }else Begin(false);
      };
      ButtonOf("ShowRound").Click+=delegate{
        if(explore&&Trip.Finished&&Trip.Visited){
          int spot=Trip.VisitedSpot==ScoutTrip.Brook?ScoutTrip.Pine:ScoutTrip.Brook;
          Reset();Trip.Select(spot);Update();
        }else Begin(true);
      };
      ButtonOf("Halt").Click+=delegate{Halt();};
      ButtonOf("End").Click+=delegate{
        if(explore){
          if(Trip.ComeBack())StartClock();
        }else Lesson.End();
        Update();
      };
      ButtonOf("Suggest").Click+=delegate{Round.Suggest();Update();};
      pulse.Tick+=delegate{
        if(closed){pulse.Stop();return;}
        long t=time.ElapsedMilliseconds;
        if(Round.Running&&t>=next){
          // Do not catch up a queue of overdue steps after a stalled UI.
          if(t-next>1200){Halt();return;}
          Advance(true);next=t+Interval;
        }
        if(board.Motion<1||board.Swing<1){
          double phase=Math.Max(0,Math.Min(1,(t-hop)/300.0));
          if(board.Motion<1)board.Motion=phase;
          if(board.Swing<1)board.Swing=phase;
          board.InvalidateVisual();
        }
        if(!Round.Running&&board.Motion>=1&&board.Swing>=1){pulse.Stop();time.Stop();}
      };
      PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
        if(e.Key!=Key.Escape||scenes.IsDropDownOpen)return;
        e.Handled=true;
        if(e.IsRepeat)return;
        if(Round.Running||Round.Pick>=0)Halt();else Close();
      };
      Deactivated+=delegate{if(!closed&&Round.Running)Halt();};
      StateChanged+=delegate{if(WindowState==WindowState.Minimized&&Round.Running)Halt();};
      Closed+=delegate{closed=true;pulse.Stop();time.Stop();if(Round.Running)Round.Halt();};
      SetMode(false);
    }
    int Interval {get{return explore?380:500;}}
    void SetMode(bool scout){
      explore=scout;
      Write("Heading",scout?"分头探路":"旅伴行动");
      Write("Instruction",scout?"点松林或溪岸选目的地，也可以让黑猫自己选。":"点空地选落脚点，点木靶让黑猫自己找路。");
      Write("Scale",scout?"每格 2 米":"每格 1 米");
      Write("Measure",scout?"离你多远":"剩余移动");
      Write("Units",scout?"路上见闻":"剩余行动");
      Write("Footer",scout?"合成场景，分开至少 8 米才记下见闻。回到 3 米内、彼此可见再分享。切走时暂停，不连接模型。":
        "只在这张棋盘上行动。切走窗口会停下。演练不读取游戏，不请求模型，也不写入冒险手记。");
      foreach(string name in new[]{"AimIcon","AimLabel"})
        ((FrameworkElement)root.FindName(name)).Visibility=scout?Visibility.Collapsed:Visibility.Visible;
      ((FrameworkElement)root.FindName("Spots")).Visibility=scout?Visibility.Visible:Visibility.Collapsed;
      ButtonOf("End").Content=scout?"叫它回来":"结束演练回合";
      ButtonOf("Switch").Content=scout?"←  返回练习场":"分头探路  →";
      ButtonOf("ShowRound").Content=scout?"探完再回来":"看黑猫走一轮";
      ButtonOf("ShowRound").ToolTip=scout?"沿选好的路线去探路。如果路上没有意外，会自己回来。随时按 Esc 停止。":
        "只在棋盘演示。先预览再走近，有机会再出手一次。随时按 Esc 停止。";
      ButtonOf("Suggest").Content=scout?"让黑猫选":"重新找路";
      string usage=scout?"方向键选择松林或溪岸，回车设为目的地。":"一格一米，最多三米。方向键移动光标，回车选择。";
      AutomationProperties.SetName(board,"演练棋盘。"+usage);
      ((Viewbox)root.FindName("Map")).ToolTip=usage;
      scenes.SelectedIndex=-1;scenes.ItemsSource=scout?ScoutTrip.Scenes:Practice.Scenes;
      scenes.SelectedIndex=0;
    }
    internal void Fit(Size area){
      double scale=Math.Max(0.45,Math.Min(1,Math.Min((area.Width-34)/858,(area.Height-60)/586)));
      root.LayoutTransform=scale==1?Transform.Identity:new ScaleTransform(scale,scale);
      Width=Math.Ceiling(858*scale)+16;Height=Math.Ceiling(586*scale)+39;
    }
    void Reset(){
      if(Round!=null&&Round.Running)Round.Halt();
      pulse.Stop();time.Reset();board.Motion=board.Swing=1;board.Hover=-1;
      board.Round=explore?(BoardRound)new ScoutTrip((Outing)scenes.SelectedIndex):new Practice((Drill)scenes.SelectedIndex);
      Update();
    }
    void StartClock(){
      board.Motion=board.Swing=1;time.Restart();next=Interval;pulse.Start();
    }
    void Begin(bool round){
      if(closed||Round.Running)return;
      if(Round.Start(round))StartClock();
      Update();
    }
    internal void Halt(){
      pulse.Stop();time.Stop();board.Motion=board.Swing=1;Round.Halt();Update();
    }
    internal void Advance(bool animate=false){
      if(closed||!Round.Running)return;
      bool strike=Lesson!=null&&!Lesson.Struck;
      int cell=Round.Cat;Round.Tick();
      if(animate&&cell!=Round.Cat){hop=time.ElapsedMilliseconds;board.Motion=0;}
      if(animate&&strike&&Lesson.Struck){hop=time.ElapsedMilliseconds;board.Swing=0;}
      if(!Round.Running&&(!animate||board.Motion>=1&&board.Swing>=1)){
        pulse.Stop();time.Stop();board.Motion=board.Swing=1;
      }
      Update();
    }
    void Update(){
      Write("Status",Round.Status);Write("Note",Round.Note);
      if(explore)ShowTrip();else ShowLesson();
      ButtonOf("Halt").IsEnabled=Round.Running||Round.Pick>=0;
      ButtonOf("Switch").IsEnabled=!Round.Running;
      board.Cursor=Round.Running?Cursors.Arrow:Cursors.Hand;
      scenes.IsEnabled=!Round.Running;
      board.InvalidateVisual();
    }
    void ShowTrip(){
      var item=Trip;
      bool report=item.Report!=null,planned=item.Pick>=0;
      Write("Speaker",report?"会合简报":"黑猫的打算");
      Write("Plan",item.Finished?"回到营地":planned?(item.Returning?"回到你身边":"去"+item.Goal):item.Alarm?"停止探索":item.Visited?"等你叫我回来":"原地等候");
      Write("Cost",item.Finished?(report?"你这边的见闻没有算进简报":"未达到分开记录的距离"):
        planned?"还要走 "+(2*item.Route.Count)+" 米  ·  途中可以停下":
        item.Alarm?"没有出手或自行追击":item.Visited?"先会合，再分享这趟的见闻":"选个目的地才能继续");
      Write("Turn","你在营地  ·  附近见到 "+item.CampCount+" 个身影");
      Write("Distance",Sighting.Range(item.Gap));
      Write("Points",report?"已分享":item.Finished?"无记录":item.Alarm?"已中止":item.Separated?"暂保密":"未分开");
      Write("Result",item.Finished?(report?"只回顾黑猫分开时的所见":"这次离营地还不够远"):
        item.Alarm?"遭遇中止  ·  可点重来":"已走 "+(2*item.Trail.Count)+" 米  ·  仅本机演练");
      ButtonOf("Confirm").Content=report?"在黑猫上看":item.Finished?"已会合":item.Alarm?"遇敌停步":
        item.Running?(item.Returning?"正在返回…":"正在探路…"):item.Returning?"继续回营地":item.Visited?"回到你身边":"只走到那里";
      ButtonOf("Confirm").IsEnabled=report?CanRehearse:item.Ready&&(planned||item.Visited);
      bool again=item.Finished&&item.Visited;
      ButtonOf("ShowRound").Content=again?"换另一条路":"探完再回来";
      ButtonOf("ShowRound").ToolTip=again?"清除这趟演练，预览另一处。确认后才会出发。":
        "沿选好的路线去探路。如果路上没有意外，会自己回来。随时按 Esc 停止。";
      ButtonOf("ShowRound").IsEnabled=again||item.Ready&&!item.Visited&&!item.Returning;
      ButtonOf("Suggest").IsEnabled=item.Ready&&!item.Visited;
      ButtonOf("End").IsEnabled=!item.AtCamp&&!item.Finished&&!item.Alarm&&!(item.Returning&&item.Running);
    }
    void ShowLesson(){
      var item=Lesson;
      Write("Speaker","黑猫的打算");
      bool free=!item.Running&&!item.Finished;
      bool walking=item.Kind==MoveKind.Walk,attack=item.Kind==MoveKind.Strike;
      Write("Result",item.Result);
      Write("Plan",walking?"走到旗子处":attack?"主手普通攻击":"没有待执行动作");
      Write("Cost",walking?"还要走 "+item.Route.Count+" 米  ·  不消耗行动":
        attack?"消耗 1 次行动  ·  只攻击木靶":item.Finished?"点「重来」可再演练一轮":
        !item.Turn?"现在轮到你，可以切换场景":item.Left==0?"可以结束回合或切换场景":"可以重选位置或切换场景");
      Write("Turn",item.Finished?"已结束  ·  交还回合":item.Turn?"第 1 回合  ·  黑猫行动":"第 1 回合  ·  轮到你");
      Write("Points",item.Points+" 次");Write("Distance",item.Left+" 米");
      ButtonOf("Confirm").Content=item.Running?(item.Auto?"正在演示一轮…":item.Waiting>0?"正在复核…":"正在行动…"):
        walking?"只走这一步":attack?"只攻击一次":"确认这一步";
      ButtonOf("Confirm").IsEnabled=free&&(walking||attack);
      ButtonOf("ShowRound").IsEnabled=free&&item.Turn&&item.Points>0&&item.Present&&item.Visible;
      ButtonOf("Suggest").IsEnabled=free&&item.Turn&&item.Points>0&&item.Present&&item.Visible;
      ButtonOf("End").IsEnabled=free&&item.Turn;
    }
  }
}
