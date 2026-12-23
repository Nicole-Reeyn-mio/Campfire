using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Obj=System.Collections.Generic.Dictionary<string,object>;

namespace Campfire {
  partial class Check {
    static void ReplayGuide(Companion pet,SightWindow view,string scratch){
      var panel=view.CreateGuide();
      if(panel==null||view.CreatePreview()!=null)throw new Exception("route needs the temporary pair. "+
        ((TextBlock)((Grid)view.Content).FindName("EmptyHint")).Text+" / "+((TextBlock)((Grid)view.Content).FindName("Status")).Text);
      panel.Owner=view;panel.ShowActivated=false;
      new System.Windows.Interop.WindowInteropHelper(panel).EnsureHandle();
      var grid=(Grid)panel.Content;
      Action<string> click=n=>((Button)grid.FindName(n)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      Func<string,string> text=n=>((TextBlock)grid.FindName(n)).Text;
      var hint=(CheckBox)grid.FindName("Hint");
      var glance=(CheckBox)grid.FindName("Glance");
      if(hint.IsChecked!=false||!hint.IsEnabled||glance.IsChecked!=false||!glance.IsEnabled)throw new Exception("unexpected guide opt-in");
      click("Plan");WaitForSight(panel.Current);
      if(text("Reach")!="2 米"||text("Length")!="2 米"||!((Button)grid.FindName("Compare")).IsEnabled)
        throw new Exception("no verified route. "+text("State")+" / "+text("Advice"));
      hint.IsChecked=glance.IsChecked=true;click("Compare");click("Fold");view.ParkSurvey(panel);
      if(!panel.Folded||!view.Folded||!panel.Watching)throw new Exception("route not parked");
      WaitForSight(panel.Current,45000);
      if(panel.Watching||view.BadgeText!="落脚处见闻"||!text("Distance").Contains("距建议点 0 米")
        ||!text("Advice").Contains("停下时看见 2 位")||!text("Advice").Contains("其中 1 位")||!text("Source").Contains("队员 3")
        ||view.IsVisible||panel.IsVisible||pet.IsVisible||File.Exists(Path.Combine(scratch,"read-sight.txt"))
        ||File.Exists(Path.Combine(scratch,"sight.json")))throw new Exception("route not confirmed. "+
          text("State")+" / "+text("Advice")+" / "+text("Distance"));
    }
    static string GuideState(bool hints=true,string session="30000-2",bool combat=false){
      var data=(Obj)js.DeserializeObject(SurveyState(combat,combat?1:0,session));
      data["routeGuide"]=1;
      if(hints)data["routeHint"]=1;
      return js.Serialize(data);
    }
    static Obj RouteData(string phase="proposed",bool toward=true,int moved=0,int left=200){
      return new Obj{{"phase",phase},{"toward",toward},{"reach",200},{"length",216},{"linked",false},
        {"moved",moved},{"left",left}};
    }
    static Obj GuideReply(string ticket,string mode,Obj evidence,bool trial=false){
      var msg=SurveyReply(ticket,false,trial);
      msg["mode"]=mode;msg["status"]="route";msg["evidence"]=evidence;
      return msg;
    }
    static void GuideContract(string path){
      var binding=new SightBinding();
      File.WriteAllText(path,SurveyState());
      var old=Party.Read(path);var pair=SurveyFrame(old,binding);
      Assert(old.SupportsTrace&&!old.SupportsGuide&&!old.SupportsHint&&RejectSight(()=>new RouteGuide(pair,true,old,binding)),
        "a prior mod remains eligible for manual survey only");
      File.WriteAllText(path,GuideState(false));var desktop=Party.Read(path);
      Assert(desktop.SupportsGuide&&!desktop.SupportsHint,"two separate optional capabilities");
      File.WriteAllText(path,GuideState());var state=Party.Read(path);
      Assert(state.SupportsGuide&&state.SupportsHint&&RejectSight(()=>new RouteGuide(SightDemo.Frame(0),true,state,binding)),
        "no route from a demo");
      var plan=new RouteGuide(pair,true,state,binding);
      Assert(plan.Pair.Mine.People.Count==0&&plan.Pair.Theirs.People.Count==0&&plan.Pair.Gap==null
        &&plan.Pair.Main.Label==null&&plan.Pair.Other.Label==null,"guide retains only temporary pair");
      Assert(!plan.CanWatch&&RejectSight(()=>new SightQuery(state,binding,plan,true,false))
        &&RejectSight(()=>new SightQuery(state,binding,plan,false,true))&&RejectSight(()=>new SightQuery(state,binding,plan,false,false,true)),
        "no comparison, second viewpoint or hint during preview");
      var query=new SightQuery(state,binding,plan,false,false);
      var marker=query.Marker(1760000000).Split(':');
      Assert(marker.Length==9&&marker[5]=="a"&&marker[8]==plan.Run&&plan.Mode(true,true)=="h"
        &&plan.Mode(true,false)=="p"&&plan.Mode(true,true,true)=="q"&&plan.Mode(true,false,true)=="j"
        &&new RouteGuide(pair,false,state,binding).Mode(false,false)=="b","fixed direction and comparison modes");
      Func<Obj> response=()=>GuideReply(query.Ticket,"a",RouteData());
      var proof=query.Decode(js.Serialize(response()),state).Route;
      Assert(!proof.Finished&&proof.Direction.Contains("朝你")&&proof.Advice.Contains("绕行")&&proof.Reach==200&&proof.Length==216,
        "distinguish reach and total length");
      Assert(query.Decode(js.Serialize(GuideReply(new string('f',32),"a",RouteData())),state)==null,"stale route ticket ignored");
      Action<Action<Obj>> reject=edit=>{
        var row=response();edit(row);
        Assert(RejectSight(()=>query.Decode(js.Serialize(row),state)),"reject invalid route envelope");
      };
      reject(r=>r["mode"]="b");reject(r=>r["mode"]="c");reject(r=>r["serial"]=1);reject(r=>r["session"]="1-9");
      reject(r=>r["status"]="trace");reject(r=>r["goal"]="MOCK_POINT");
      reject(r=>((Obj)r["main"])["host"]=false);reject(r=>((Obj)r["other"])["ref"]=Alias('e'));
      reject(r=>((Obj)r["other"])["avatar"]=false);reject(r=>((Obj)r["other"])["slot"]=1);
      reject(r=>((Obj)r["other"])["label"]="MOCK_LABEL");
      foreach(var entry in new Obj{{"toward",false},{"linked",1},{"position",1},{"phase","ready"},{"reach",99},{"length",301},
        {"left",199},{"moved",1},{"ticket","MOCK_UNRELATED"}}){
        reject(r=>((Obj)r["evidence"])[entry.Key]=entry.Value);
      }
      reject(r=>((Obj)r["evidence"])["length"]=199);
      reject(r=>((Obj)r["evidence"])["length"]=277);
      reject(r=>((Obj)r["evidence"])["length"]=230.5);
      reject(r=>((Obj)r["evidence"])["phase"]="MOCK_SECRET");
      reject(r=>((Obj)r["evidence"]).Remove("length"));
      foreach(string reason in new[]{"near","range","blocked","hidden","expired","offcourse","changed","unavailable","unproven"}){
        var issue=new Obj{{"phase",reason}};
        string message="";
        try{query.Decode(js.Serialize(GuideReply(query.Ticket,"a",issue)),state);}
        catch(Notice p){message=p.Message;}
        Assert(message.Length>5&&!message.Contains(reason),"localized refusal "+reason);
        issue["private"]="MOCK_SECRET";reject(r=>r["evidence"]=issue);
      }
      foreach(var deg in new[]{32,-32,48,-48}){
        var angled=RouteData();angled["bend"]=deg;
        var side=new RouteProof(angled,true,null);
        Assert(side.Advice.Contains(deg>0?"右":"左")&&side.Advice.Contains(Math.Abs(deg)+"°")&&side.Direction.Contains("斜"),
          "side route relative to the approved heading");
        angled["phase"]="ready";
        Assert(new RouteProof(angled,true,side).Bend==deg,"unchanged side accepted");
        angled["bend"]=-deg;
        Assert(RejectSight(()=>new RouteProof(angled,true,side))&&RejectSight(()=>new RouteProof(RouteData("ready"),true,side)),
          "cannot change or drop a side during a step");
      }
      foreach(object bad in new object[]{0,31,49,32.0,"32",int.MinValue,null}){
        var angled=RouteData();angled["bend"]=bad;
        Assert(RejectSight(()=>new RouteProof(angled,true,null)),"angle is a closed choice");
      }
      var pick=new RouteProof(RouteData("pick"),true,proof);
      var ready=new RouteProof(RouteData("ready"),true,pick);
      var moving=new RouteProof(RouteData("moving",true,109,95),true,ready);
      var close=new RouteProof(RouteData("moving",true,190,12),true,moving);
      var arrive=new RouteProof(RouteData("arrived",true,191,11),true,close);
      var rawStep=RouteData("arrived",true,191,11);
      Assert(RejectSight(()=>new RouteProof(rawStep,true,close,false,true)),"a monitored leg cannot settle without movement samples");
      rawStep["step"]=new Obj{{"travel",205},{"checks",23}};
      var step=new RouteProof(rawStep,true,close,false,true);
      Assert(step.Sampling.Contains("23 次")&&step.Sampling.Contains("2.05 米")&&RejectSight(()=>new RouteProof(rawStep,true,close)),
        "step results require explicit scoped observation");
      foreach(var error in new[]{new Obj{{"travel",160},{"checks",23}},new Obj{{"travel",205},{"checks",2}},
          new Obj{{"travel",267},{"checks",23}},new Obj{{"travel",205},{"checks",384}},
          new Obj{{"travel",205},{"checks",23},{"pos","SECRET"}},new Obj{{"travel",205},{"checks","23"}},
          new Obj{{"travel",205},{"checks",null}},new Obj{{"travel",205},{"checks",5.5}},new Obj()}){
        rawStep["step"]=error;
        Assert(RejectSight(()=>new RouteProof(rawStep,true,close,false,true)),"bad sample totals and extra identity rejected");
      }
      state.SupportsStep=true;
      var watched=new RouteGuide(pair,true,state,binding);
      Assert(watched.WatchStep&&watched.Matches(state,binding)&&!plan.Matches(state,binding),"no mid-flight change of sampling capability");
      state.SupportsStep=false;
      Assert(!watched.Matches(state,binding),"loss of sampling fails closed");
      var shortStep=new RouteProof(RouteData("short",true,107,95),true,moving);
      Assert(arrive.Finished&&shortStep.Finished&&arrive.Status!=shortStep.Status&&arrive.Advice.Contains("无法确定"),
        "two endpoint outcomes with explicit limits");
      var seen=RouteData("arrived",true,191,11);
      Assert(RejectSight(()=>new RouteProof(seen,true,close,true)),"missing sight result cannot silently imply an empty view");
      seen["view"]=new Obj{{"partial",true}};
      Assert(new RouteProof(seen,true,close,true).View.Contains("无法比较")&&RejectSight(()=>new RouteProof(seen,true,close)),
        "partial sight requires opt-in and never reports a count");
      seen["view"]=new Obj{{"before",2},{"after",1},{"added",0}};
      Assert(new RouteProof(seen,true,close,true).View.Contains("没有新增"),"no new faces on a shorter list");
      foreach(var entry in new Obj{{"before",0},{"after",13},{"added",2},{"partial",false},{"name","MOCK_SECRET"},{"ids",new int[]{1}}}){
        seen["view"]=new Obj{{"before",2},{"after",1},{"added",0}};
        ((Obj)seen["view"])[entry.Key]=entry.Value;
        Assert(RejectSight(()=>new RouteProof(seen,true,close,true)),"reject private or impossible view counts");
      }
      Action<RouteProof,Obj> invalid=(previous,data)=>Assert(RejectSight(()=>new RouteProof(data,true,previous)),
        "reject impossible route progression");
      invalid(proof,RouteData("moving",true,160,40));invalid(ready,RouteData("arrived",true,195,5));
      invalid(ready,RouteData("moving",true,24,176));invalid(moving,RouteData("arrived",true,191,11));
      invalid(moving,RouteData("short",true,119,90));invalid(close,RouteData("arrived",true,191,21));
      invalid(pick,RouteData("pick",true,16,184));invalid(ready,RouteData("pick"));
      invalid(moving,RouteData("ready"));invalid(moving,RouteData("short",true,189,15));
      invalid(moving,RouteData("arrived",true,129,71));invalid(moving,RouteData("moving",true,11,89));
      invalid(arrive,RouteData("arrived",true,194,10));invalid(proof,RouteData("proposed"));
      var mismatch=RouteData("ready");mismatch["linked"]=true;invalid(proof,mismatch);
      mismatch=RouteData("ready");mismatch["length"]=219;invalid(proof,mismatch);
      File.WriteAllText(path,GuideState(true,"30000-2",true));
      Assert(!query.Current(Party.Read(path),binding),"active combat invalidates route");
      File.WriteAllText(path,GuideState(true,"30000-3"));
      Assert(!query.Current(Party.Read(path),binding),"load invalidates route");
      binding.Clear();
      Assert(!query.Current(state,binding),"binding cleared during plan");
      var trial=SurveyFrame(state,binding,true);
      Assert(new RouteGuide(trial,true,state,binding).Mode(false,false)=="c"&&new RouteGuide(trial,false,state,binding).Mode(false,false)=="d"
        &&!binding.Bound,"temporary routing never binds an ordinary member");
    }
    static void GuidePanel(string path){
      string folder=Path.GetDirectoryName(path),req=Path.Combine(folder,"read-sight.txt"),reply=Path.Combine(folder,"sight.json");
      var binding=new SightBinding();File.WriteAllText(path,SurveyState());
      var pair=SurveyFrame(Party.Read(path),binding);
      Func<GuideWindow> create=()=>new GuideWindow(path,binding,pair);
      var panel=create();var root=(Grid)panel.Content;
      Func<string,string> label=n=>((TextBlock)root.FindName(n)).Text;
      Func<string,Button> btn=n=>(Button)root.FindName(n);
      Action<string> click=n=>btn(n).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      Func<CheckBox> hint=()=>(CheckBox)root.FindName("Hint");
      Func<CheckBox> glance=()=>(CheckBox)root.FindName("Glance");
      Func<string,Obj,string> respond=(mode,data)=>{
        WaitForSight(UntilSight(()=>File.Exists(req)));
        var parts=File.ReadAllText(req).Split(':');
        Assert(parts.Length==9&&parts[5]==mode,"authorized marker "+mode);
        File.WriteAllText(reply,js.Serialize(GuideReply(parts[1],mode,data)));
        return parts[8];
      };
      Action finish=()=>{WaitForSight(panel.Current);Assert(!File.Exists(req)&&!File.Exists(reply),"cleanup only this guide exchange");};
      click("Plan");Assert(!btn("Plan").IsEnabled&&panel.Current==null&&label("Advice").Contains(BuildInfo.GuideMod),
        "no request on unsupported observer");panel.Close();
      File.WriteAllText(path,GuideState());panel=create();root=(Grid)panel.Content;
      int starts=0;panel.Starting+=delegate{starts++;};
      click("Fold");click("Compare");
      Assert(!File.Exists(req)&&starts==0&&!panel.Watching&&!panel.Folded&&!btn("Compare").IsEnabled&&hint().IsChecked==false
        &&glance().IsChecked==false&&glance().IsEnabled,
        "opening guide never requests a plan or a pointer hint");
      click("Plan");var first=panel.Current;click("Plan");click("Fold");click("Compare");
      Assert(starts==1&&first==panel.Current&&!panel.Folded&&!btn("Plan").IsEnabled,"one plan at a time");
      var run=respond("a",RouteData());finish();
      Assert(label("Source")=="游戏寻路"&&label("Reach")=="2 米"&&label("Length")=="2.16 米"&&btn("Compare").IsEnabled,
        "show anonymous proposal and require a second click");
      DrawPanel(root,"guide",708,546);
      ((RadioButton)root.FindName("Apart")).IsChecked=true;
      Assert(label("Reach")=="—"&&!btn("Compare").IsEnabled&&!File.Exists(req)&&label("Bearing").Contains("背向"),
        "changing direction invalidates the preview immediately");
      click("Plan");var next=respond("b",RouteData("proposed",false));finish();
      Assert(run!=next&&starts==1,"new route identity without reopening the original view");
      hint().IsChecked=true;click("Compare");
      Assert(panel.Watching&&!hint().IsEnabled&&btn("Fold").Visibility==Visibility.Visible
        &&btn("Plan").Visibility==Visibility.Collapsed,"comparison freezes controls");
      foreach(string phase in new[]{"pick","ready","moving","arrived"}){
        var data=phase=="moving"?RouteData(phase,false,197,9):phase=="arrived"?RouteData(phase,false,201,7):RouteData(phase,false);
        Assert(respond("h",data)==next,"comparison uses same anonymous run");
        if(phase=="pick")WaitForSight(UntilSight(()=>label("State").Contains("选中")));
        if(phase=="ready"){WaitForSight(UntilSight(()=>label("State").Contains("在游戏")));DrawPanel(root,"guide-active",708,546);}
        if(phase=="moving"){WaitForSight(UntilSight(()=>panel.BadgeText.Contains("还差")));click("Fold");}
      }
      finish();
      Assert(panel.Folded&&!panel.Watching&&panel.BadgeText=="已到附近"&&label("State").Contains("建议点附近")
        &&label("Distance").Contains("0.07 米")&&!btn("Compare").IsEnabled,"comparison ends on stable sample");
      panel.Resume();DrawPanel(root,"guide-arrived",708,546);panel.Close();
      File.WriteAllText(path,GuideState());panel=create();root=(Grid)panel.Content;
      click("Plan");respond("a",RouteData());finish();glance().IsChecked=true;click("Compare");
      Assert(!glance().IsEnabled,"cannot silently switch views mid-route");
      respond("j",RouteData("ready"));WaitForSight(UntilSight(()=>label("State").Contains("在游戏")));
      respond("j",RouteData("moving",true,188,19));WaitForSight(UntilSight(()=>label("State").Contains("停稳")));
      var arrived=RouteData("arrived",true,190,14);arrived.Add("view",new Obj{{"before",2},{"after",3},{"added",1}});
      respond("j",arrived);finish();
      Assert(label("Advice").Contains("其中 1 位")&&label("Source").Contains("队员 2 的视野")
        &&panel.BadgeText=="落脚处见闻","display exclusively the selected member's comparison");
      DrawPanel(root,"guide-view",708,546);panel.Close();
      File.WriteAllText(path,GuideState());panel=new GuideWindow(path,binding,pair,false);root=(Grid)panel.Content;
      Assert(!glance().IsEnabled&&glance().ToolTip.ToString().Contains("会合再听"),"deferred mode keeps glance off");
      click("Plan");respond("a",RouteData());finish();glance().IsChecked=true;click("Compare");
      respond("p",new Obj{{"phase","changed"}});finish();panel.Close();
      foreach(string outcome in new[]{"blocked","close","cancel","reload","stale","offcourse","early","loss","drop","change","decline"}){
        File.WriteAllText(path,GuideState(outcome!="drop"));
        panel=create();root=(Grid)panel.Content;
        if(outcome=="decline")panel.Starting+=delegate{throw new Notice("已退出原视角。");};
        click("Plan");
        if(outcome=="decline"){
          finish();click("Plan");Assert(!btn("Plan").IsEnabled&&!File.Exists(req),"stale initial view cannot be bypassed on retry");
          panel.Close();continue;
        }
        if(outcome=="blocked")respond("a",new Obj{{"phase","blocked"}});
        else if(outcome=="early")click("Stop");
        else respond("a",RouteData());
        finish();
        if(outcome=="blocked"||outcome=="early"){
          Assert(!btn("Compare").IsEnabled&&label("Reach")=="—","no comparison for refused plan "+outcome);
          panel.Close();continue;
        }
        if(outcome=="stale"){
          File.SetLastWriteTimeUtc(path,DateTime.UtcNow.AddSeconds(-8));WaitForSight(UntilSight(()=>!btn("Compare").IsEnabled));
          Assert(label("Length")=="—"&&!btn("Plan").IsEnabled,"clear a stale route while awaiting the player");panel.Close();continue;
        }
        if(outcome=="drop")Assert(!hint().IsEnabled&&hint().IsChecked==false,"no gameplay overlay if not advertised");
        if(outcome=="loss")hint().IsChecked=true;
        click("Compare");
        if(outcome=="close")panel.Close();
        else if(outcome=="cancel"){click("Fold");click("Stop");}
        else if(outcome=="reload")File.WriteAllText(path,GuideState(true,"30000-3"));
        else if(outcome=="loss")File.WriteAllText(path,GuideState(false));
        else if(outcome=="change")binding.Clear();
        else{
          respond("p",RouteData("ready"));WaitForSight(UntilSight(()=>label("State").Contains("在游戏")));
          respond("p",new Obj{{"phase","offcourse"}});
        }
        finish();
        Assert(!panel.Watching&&!File.Exists(req)&&!File.Exists(reply)&&(outcome=="close"||
          label("Reach")=="—"&&!btn("Compare").IsEnabled&&panel.BadgeText=="对照已停止"),"terminate guide on "+outcome);
        if(outcome=="offcourse")DrawPanel(root,"guide-stopped",708,546);
        if(outcome!="close")panel.Close();
        if(!binding.Bound)pair=SurveyFrame(Party.Read(path),binding);
      }
    }
    static void TimedGuide(string path){
      string folder=Path.GetDirectoryName(path),req=Path.Combine(folder,"read-sight.txt"),reply=Path.Combine(folder,"sight.json");
      var binding=new SightBinding();File.WriteAllText(path,GuideState());
      var pair=SurveyFrame(Party.Read(path),binding);
      var panel=new GuideWindow(path,binding,pair);var root=(Grid)panel.Content;
      Action<string> click=n=>((Button)root.FindName(n)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      var beat=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
      int polls=0;
      beat.Tick+=delegate{
        File.WriteAllText(path,GuideState());
        if(!File.Exists(req))return;
        var marker=File.ReadAllText(req).Split(':');
        if(marker[5]!="a"&&marker[5]!="p")throw new Exception("unexpected pointer opt-in");
        if(marker[5]=="p")polls++;
        File.WriteAllText(reply,js.Serialize(GuideReply(marker[1],marker[5],RouteData(marker[5]=="p"?"ready":"proposed"))));
      };
      try{
        var timer=System.Diagnostics.Stopwatch.StartNew();
        beat.Start();click("Plan");WaitForSight(panel.Current);
        WaitForSight(Task.Delay(19000),23000);
        Assert(((TextBlock)root.FindName("State")).Text.Contains("过期")&&!File.Exists(req),"18 second unconfirmed preview clears automatically");
        click("Plan");WaitForSight(panel.Current);timer.Restart();
        click("Compare");WaitForSight(panel.Current,35000);
        int sec=(int)timer.Elapsed.TotalSeconds;
        Assert(sec>=29&&sec<=34&&polls>=20&&((TextBlock)root.FindName("Advice")).Text.Contains("30 秒"),
          "unchanged position with healthy observer ends after 30 seconds");
        Assert(!panel.Watching&&!File.Exists(req)&&!File.Exists(reply),"timed guide cleanup");
        Console.WriteLine("Guide expiration passed, watch duration "+sec+" seconds, "+polls+" mock heartbeats");
      }finally{beat.Stop();panel.Close();}
    }
    static void GuideTests(string path){
      GuideContract(path);GuidePanel(path);
      if(Environment.GetEnvironmentVariable("CAMPFIRE_TEST_FULL_WATCH")=="1")TimedGuide(path);
    }
  }
}
