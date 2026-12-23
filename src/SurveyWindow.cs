using System;
using System.Diagnostics;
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
  internal abstract class SightTool:Window {
    internal abstract bool Watching {get;}
    internal abstract string BadgeText {get;}
    internal event Action Starting;
    internal event Action Changed;
    internal bool Folded {get;private set;}
    protected SightTool(){Closed+=delegate{Folded=false;Starting=null;};}
    protected void StartReading(){
      var check=Starting;
      if(check!=null)check();
      Starting=null;
    }
    protected void FoldToPet(){
      if(Folded||!Watching)return;
      Folded=true;
      if(IsVisible)Hide();
    }
    protected void UpdateBadge(){if(Folded&&Changed!=null)Changed();}
    internal void Resume(){Folded=false;WindowStartupLocation=WindowStartupLocation.CenterScreen;}
  }
  internal sealed class SurveyWindow:SightTool {
    readonly Grid root;
    readonly string partyPath;
    readonly SightBinding binding;
    readonly SightFrame frame;
    readonly Stopwatch elapsed=new Stopwatch();
    readonly DispatcherTimer clock=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(250)};
    CancellationTokenSource pending;
    TurnSurvey survey;
    bool closed;
    Button FindButton(string name){return (Button)root.FindName(name);}
    void Write(string name,string text){((TextBlock)root.FindName(name)).Text=text;}
    internal override bool Watching {get{return pending!=null&&!pending.IsCancellationRequested;}}
    internal Task Current {get;private set;}
    internal override string BadgeText {
      get{
        if(!Watching)return survey!=null&&(survey.Step!=null||survey.Attack!=null)?"行动结果":"核对已停止";
        return survey.Step!=null?"已记下位移":survey.Attack!=null?"已记下出手":"行动核对中";
      }
    }

    internal SurveyWindow(string path,SightBinding selection,SightFrame pair){
      partyPath=path;binding=selection;
      // Discard names, sightings and distances. Only the original pair can
      // authorize a check, and the load is verified again on explicit start.
      frame=pair.SeatsOnly();
      Title="核对一次行动 · 篝火 V"+BuildInfo.Version;
      ShowInTaskbar=false;WindowStartupLocation=WindowStartupLocation.CenterOwner;
      ResizeMode=ResizeMode.CanMinimize;
      using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("Survey"))root=(Grid)XamlReader.Load(s);
      Content=root;
      var area=SystemParameters.WorkArea;
      double scale=Math.Max(0.45,Math.Min(1,Math.Min((area.Width-34)/640,(area.Height-60)/514)));
      root.LayoutTransform=scale==1?Transform.Identity:new ScaleTransform(scale,scale);
      Width=Math.Ceiling(640*scale)+16;Height=Math.Ceiling(514*scale)+39;
      Write("Seat",(frame.Trial?"临时对照":"已选旅伴")+"  ·  "+frame.Other.Seat);
      if(!Party.Read(path).SupportsTrace){
        Write("State","需要只读 Mod "+BuildInfo.TraceMod+"。旧包仍可继续用原有功能。");
        FindButton("Begin").IsEnabled=false;
      }
      FindButton("Begin").Click+=delegate{
        if(!closed&&pending==null&&Current==null&&FindButton("Begin").IsEnabled)Current=Start();
      };
      FindButton("Cancel").Click+=delegate{StopOrReturn();};
      FindButton("Fold").Click+=delegate{if(!closed)FoldToPet();};
      clock.Tick+=delegate{
        int left=Math.Max(0,TurnSurvey.Seconds-(int)elapsed.Elapsed.TotalSeconds);
        Write("Clock",String.Format("{0:00}:{1:00}",left/60,left%60));
      };
      PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
        if(e.Key==Key.Escape){e.Handled=true;if(!e.IsRepeat)StopOrReturn();}
      };
      Closed+=delegate{closed=true;clock.Stop();elapsed.Stop();if(pending!=null)pending.Cancel();};
    }
    void StopOrReturn(){
      if(pending==null){Close();return;}
      pending.Cancel();
      Write("State","已停止核对。");
    }
    internal void Paint(TurnSurvey result){
      if(closed)return;
      Write("State",result.Latest.Focus);
      Write("Walk",result.Step??result.Latest.Travel);
      Write("Attack",result.Attack??result.Latest.Check);
      foreach(string side in new[]{"Walk","Attack"}){
        bool ok=side=="Walk"?result.Step!=null:result.Attack!=null;
        if(!ok)continue;
        Write(side+"Label",side=="Walk"?"位置采样":"游戏事件");
        ((Border)root.FindName(side+"Card")).Background=new SolidColorBrush(Color.FromRgb(238,248,236));
      }
      UpdateBadge();
    }
    async Task Start(){
      var op=new CancellationTokenSource();
      pending=op;
      FindButton("Begin").IsEnabled=false;
      FindButton("Begin").Visibility=Visibility.Collapsed;
      FindButton("Cancel").Content="停止核对   Esc";
      elapsed.Restart();clock.Start();
      Write("State","正在复核队员与本次载入…");
      string result="已停止核对。";
      try{
        survey=new TurnSurvey(frame,Party.Read(partyPath),binding);
        StartReading();
        Write("Instruction","可以收起到黑猫，切回游戏选中这位队员。点黑猫头上的提示可回看，右键提示可结束并清除这次核对。");
        FindButton("Fold").Visibility=Visibility.Visible;
        result=await survey.Watch(partyPath,binding,op.Token,()=>{if(Watching)Paint(survey);});
      }catch(OperationCanceledException){}
      catch(Notice problem){survey=null;result=problem.Message;}
      catch(Exception){survey=null;result="这次没有拿到可靠的本机回执，已停止核对。";}
      finally{
        clock.Stop();elapsed.Stop();
        pending=null;op.Dispose();
        if(!closed){
          Write("Clock","已结束");Write("State",result);
          Write("Instruction","本次核对已结束。关闭窗口后清空结果。想再核对一次，请先回到独立视角重新读取。");
          if(survey==null){
            foreach(string name in new[]{"WalkCard","AttackCard"})
              ((Border)root.FindName(name)).ClearValue(Border.BackgroundProperty);
          }
          if(survey==null||survey.Step==null){
            Write("WalkLabel","未记录");
            Write("Walk",survey!=null&&survey.Latest!=null?"最后一次采样  ·  "+survey.Latest.Travel:"没有可核对的位置采样。");
          }
          if(survey==null||survey.Attack==null){
            Write("AttackLabel","未记录");
            Write("Attack",survey!=null&&survey.Latest!=null?"最后一次采样  ·  "+survey.Latest.Check:"没有可核对的主手攻击。");
          }
          FindButton("Fold").Visibility=Visibility.Collapsed;
          FindButton("Cancel").Content="返回独立视角";UpdateBadge();
        }
      }
    }
  }
}
