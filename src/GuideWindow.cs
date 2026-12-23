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
  internal sealed class GuideWindow:SightTool {
    readonly Grid root;
    readonly string partyPath;
    readonly SightBinding binding;
    readonly SightFrame frame;
    readonly DispatcherTimer clock=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(250)};
    readonly CheckBox hint,glance;
    readonly RadioButton toward,apart;
    readonly bool hints,mayLook;
    bool allowed,closed,comparing;
    CancellationTokenSource pending;
    RouteGuide route;
    int checkedAt;
    Button ButtonOf(string name){return (Button)root.FindName(name);}
    void Write(string name,string text){((TextBlock)root.FindName(name)).Text=text;}
    internal override bool Watching {get{return comparing&&pending!=null&&!pending.IsCancellationRequested;}}
    internal Task Current {get;private set;}
    internal override string BadgeText {
      get{
        var proof=route==null?null:route.Latest;
        if(proof!=null&&proof.Finished)return proof.View!=null?"落脚处见闻":proof.Phase=="arrived"?"已到附近":"停在别处";
        if(!Watching||proof==null)return "对照已停止";
        if(proof.Phase=="pick")return "选中"+frame.Other.Seat;
        if(proof.Phase=="ready")return proof.Direction+" "+RouteProof.Metres(proof.Reach);
        if(proof.Phase=="moving")return "还差 "+RouteProof.Metres(proof.Left);
        return "核对路线中";
      }
    }
    internal GuideWindow(string path,SightBinding selection,SightFrame pair,bool mayLook=true){
      partyPath=path;binding=selection;frame=pair.SeatsOnly();
      Title="旅伴看路 · 篝火 V"+BuildInfo.Version;
      ShowInTaskbar=false;WindowStartupLocation=WindowStartupLocation.CenterOwner;
      ResizeMode=ResizeMode.CanMinimize;
      using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("Guide"))root=(Grid)XamlReader.Load(s);
      Content=root;
      var area=SystemParameters.WorkArea;
      double scale=Math.Max(0.45,Math.Min(1,Math.Min((area.Width-34)/708,(area.Height-60)/546)));
      root.LayoutTransform=scale==1?Transform.Identity:new ScaleTransform(scale,scale);
      Width=Math.Ceiling(708*scale)+16;Height=Math.Ceiling(546*scale)+39;
      var state=Party.Read(path);
      allowed=state.SupportsGuide;hints=state.SupportsHint;
      hint=(CheckBox)root.FindName("Hint");
      glance=(CheckBox)root.FindName("Glance");
      this.mayLook=mayLook;
      if(!mayLook)glance.ToolTip="「会合再听」开启时，看路只核对落脚点。";
      toward=(RadioButton)root.FindName("Toward");
      apart=(RadioButton)root.FindName("Apart");
      bool approach=pair.Gap.HasValue&&pair.Gap.Value>30;
      toward.IsChecked=approach;apart.IsChecked=!approach;
      toward.Checked+=delegate{ResetPlan();};
      apart.Checked+=delegate{ResetPlan();};
      hint.Checked+=delegate{Help();};hint.Unchecked+=delegate{Help();};
      ButtonOf("Plan").Click+=delegate{Begin(false);};
      ButtonOf("Compare").Click+=delegate{Begin(true);};
      ButtonOf("Stop").Click+=delegate{StopOrReturn();};
      ButtonOf("Fold").Click+=delegate{if(!closed)FoldToPet();};
      clock.Tick+=delegate{RefreshClock();};
      PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
        if(e.Key==Key.Escape){e.Handled=true;if(!e.IsRepeat)StopOrReturn();}
      };
      Closed+=delegate{closed=true;clock.Stop();if(pending!=null)pending.Cancel();route=null;};
      Write("Seat",(frame.Trial?"临时对照":"已选旅伴")+"  ·  "+frame.Other.Seat);
      ResetPlan();Help();
    }
    void Help(){
      Write("Help",!hints?"当前只支持桌面对照。移动由你操作，看路不调用模型。":
        hint.IsChecked==true?"IN 靠近，OUT 分开。Aim 是鼠标落点与建议点的距离，[near] 表示相距不超过 0.4 米。":
        "角色由你操作。请在游戏里确认地面和周围情况。看路不调用模型。");
    }
    void Controls(){
      bool idle=allowed&&pending==null;
      toward.IsEnabled=apart.IsEnabled=idle;
      hint.IsEnabled=idle&&hints;
      glance.IsEnabled=idle&&mayLook;
      ButtonOf("Plan").IsEnabled=idle;
      ButtonOf("Plan").Visibility=ButtonOf("Compare").Visibility=comparing?Visibility.Collapsed:Visibility.Visible;
      ButtonOf("Compare").IsEnabled=idle&&route!=null&&route.CanWatch;
      ButtonOf("Fold").Visibility=comparing?Visibility.Visible:Visibility.Collapsed;
      ButtonOf("Stop").Content=pending==null?"返回独立视角":"停止   Esc";
    }
    void Clear(string status,string message){
      clock.Stop();route=null;
      Write("Reach","—");Write("Length","—");Write("Distance","");
      Write("Clock","");Write("Source","");Write("State",status);Write("Advice",message);
      Controls();UpdateBadge();
    }
    void ResetPlan(){
      if(closed||pending!=null)return;
      bool approach=toward.IsChecked==true;
      ((Grid)root.FindName("Needle")).RenderTransform=new RotateTransform(approach?0:180);
      Write("Bearing",approach?"朝你这边":"背向你");
      if(!allowed){Clear("暂时无法看路","需要只读 Mod "+BuildInfo.GuideMod+" 和游戏寻路支持。请回到独立视角重新读取。");return;}
      Clear("等你确认方向","先请游戏试算一条不超过 3 米的短路线。看路时会停止定时观察，清空这段视角。");
      Write("Source","尚未请求寻路");
      Write("Distance","两人要在同一层、互相可见。");
    }
    void StopOrReturn(){
      if(pending==null){Close();return;}
      pending.Cancel();
    }
    void RefreshClock(){
      if(closed||route==null)return;
      int left=route.Left;
      if(!comparing&&pending==null){
        if(left==0){Clear("路线已过期","建议点已作废。可以重新看路。");return;}
        if(checkedAt!=left){
          checkedAt=left;
          if(!route.Matches(Party.Read(partyPath),binding)){
            allowed=false;Clear("看路已停止","连接或队伍有变。请回到独立视角重新读取。");return;
          }
        }
      }
      Write("Clock",(comparing?"对照剩余 ":"建议有效 ")+left+" 秒");
    }
    void Paint(){
      if(closed||route==null)return;
      var result=route.Latest;
      ((Grid)root.FindName("Needle")).RenderTransform=new RotateTransform((result.Toward?0:180)+result.Bend);
      Write("Bearing",result.Direction);
      Write("State",result.Status);Write("Source",result.View!=null?"位置采样  ·  "+frame.Other.Seat+" 的视野":
        result.Phase=="proposed"?"游戏寻路":"游戏寻路  ·  位置采样");
      Write("Reach",RouteProof.Metres(result.Reach));Write("Length",RouteProof.Metres(result.Length));
      Write("Advice",(result.Sampling==null?"":result.Sampling+"。")+(result.View??result.Advice));
      Write("Distance",result.Phase=="proposed"?"开始对照后，选中"+frame.Other.Seat+"，等提示再走。":
        "距起点 "+RouteProof.Metres(result.Moved)+"     ·     距建议点 "+RouteProof.Metres(result.Left));
      UpdateBadge();
    }
    void Begin(bool compare){
      if(closed||!allowed||pending!=null)return;
      if(compare&&(route==null||!route.CanWatch)){RefreshClock();return;}
      Current=Read(compare);
    }
    async Task Read(bool compare){
      var op=new CancellationTokenSource();
      pending=op;comparing=compare;
      Controls();
      try{
        if(!compare){
          Clear("正在看路","正在核对队员和附近的落脚点…");
          route=new RouteGuide(frame,toward.IsChecked==true,Party.Read(partyPath),binding);
          // A rejected first read may never be retried without a fresh view.
          allowed=false;
          StartReading();
          allowed=true;
          await route.Plan(partyPath,binding,op.Token);
          op.Token.ThrowIfCancellationRequested();
          Paint();checkedAt=-1;RefreshClock();clock.Start();
        }else{
          Write("State","正在核对路线");Write("Advice","请先选中"+frame.Other.Seat+"，等提示再走。");
          Write("Clock","对照剩余 "+RouteGuide.WatchSeconds+" 秒");
          await route.Watch(partyPath,binding,hints&&hint.IsChecked==true,mayLook&&glance.IsChecked==true,
            op.Token,()=>{if(Watching)Paint();});
          op.Token.ThrowIfCancellationRequested();
          clock.Stop();Write("Clock","对照已结束");
        }
      }catch(OperationCanceledException){
        if(!closed)Clear("已停止","本次路线已清空。随时可以返回独立视角。");
      }catch(Notice problem){
        if(!closed)Clear(compare?"对照已停止":"未提供路线",problem.Message);
      }catch(Exception){
        if(!closed)Clear("看路已停止","没有拿到可核对的回执，请回到独立视角重新读取。");
      }finally{
        pending=null;comparing=false;op.Dispose();
        if(!closed){Controls();UpdateBadge();}
      }
    }
  }
}
