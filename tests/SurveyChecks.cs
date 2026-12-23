using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Obj=System.Collections.Generic.Dictionary<string,object>;

namespace Campfire {
  partial class Check {
    // Run separately in a fresh test directory. No UI is shown, and the
    // process driving the mock Lua heartbeats never substitutes a ticket.
    static void ReplayObserver(bool route,bool journey){
      Console.OutputEncoding=new System.Text.UTF8Encoding(false);
      Guid tag;
      if(!Guid.TryParseExact(Environment.GetEnvironmentVariable("CAMPFIRE_TEST_CHANNEL"),"N",out tag))
        throw new Exception("missing test scope");
      string scratch=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"link-"+tag.ToString("N"));
      if(!String.Equals(Environment.CurrentDirectory,scratch,StringComparison.OrdinalIgnoreCase)
          ||(File.GetAttributes(scratch)&FileAttributes.ReparsePoint)!=0)throw new Exception("unexpected test directory");
      var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
      SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(app.Dispatcher));
      string path=Path.Combine(scratch,"state.json");
      var pet=new Companion(path,()=>50,delegate{throw new Exception("no model in offline replay");});
      pet.ShowActivated=false;pet.ShowInTaskbar=false;
      new System.Windows.Interop.WindowInteropHelper(pet).EnsureHandle();
      try{
        var view=pet.PrepareSight();view.Owner=pet;view.ShowActivated=false;
        new System.Windows.Interop.WindowInteropHelper(view).EnsureHandle();
        var grid=(Grid)view.Content;
        var list=(ComboBox)grid.FindName("Choices");
        WaitForSight(view.Read());
        foreach(Avatar member in list.Items)if(member.IsAvatar==journey)list.SelectedItem=member;
        if(list.SelectedIndex<0)throw new Exception("Lua roster missing the selected member. "+((TextBlock)grid.FindName("EmptyHint")).Text);
        WaitForSight(view.Read());
        if(journey&&Party.Read(path).SupportsWalk)ReplayWalk(view,scratch);
        else if(journey)ReplayJourney(pet,view,scratch,grid);
        else if(route)ReplayGuide(pet,view,scratch);
        else ReplaySurvey(pet,view,scratch,path,grid);
      }finally{pet.Close();app.Shutdown();}
      Console.WriteLine("PASS offline WPF and Lua round trip");
    }
    static void ReplaySurvey(Companion pet,SightWindow view,string scratch,string path,Grid grid){
        var panel=view.CreateSurvey();
        if(panel==null||view.CreatePreview()!=null)throw new Exception("temporary view did not match. "+((TextBlock)grid.FindName("EmptyHint")).Text);
        panel.Owner=view;panel.ShowActivated=false;
        new System.Windows.Interop.WindowInteropHelper(panel).EnsureHandle();
        var body=(Grid)panel.Content;
        foreach(string name in new[]{"Begin","Fold"})
          ((Button)body.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        view.ParkSurvey(panel);
        if(!panel.Folded||!view.Folded||!panel.Watching)throw new Exception("not parked");
        WaitForSight(panel.Current,45000);
        string movement=((TextBlock)body.FindName("Walk")).Text,action=((TextBlock)body.FindName("Attack")).Text;
        if(view.BadgeText!="行动结果"||!((TextBlock)body.FindName("State")).Text.Contains("自动停止")
          ||!movement.Contains("1.25 米")||!action.Contains("伤害、未命中和零伤害")||!action.Contains("1 → 0")
          ||panel.Watching||view.IsVisible||panel.IsVisible||pet.IsVisible||File.Exists(Path.Combine(scratch,"read-sight.txt"))
          ||File.Exists(Path.Combine(scratch,"sight.json")))throw new Exception("replay ended without two verified results or cleanup. "+
            ((TextBlock)body.FindName("State")).Text+" / "+movement+" / "+action+" / "+Party.Read(path).Display);
    }
    static string SurveyState(bool combat=false,int serial=0,string session="30000-2",int enabled=1){
      var data=(Obj)js.DeserializeObject(SceneState(session,combat));
      data["turnTrace"]=enabled;data["serial"]=serial;
      if(combat)((Obj)((object[])data["party"])[1])["phase"]="active";
      return js.Serialize(data);
    }
    static SightFrame SurveyFrame(Party state,SightBinding binding,bool trial=false){
      var list=new SightQuery(state,binding,false);
      var players=RosterResponse(list.Ticket);
      ((Obj[])players["members"])[1]["avatar"]=!trial;
      var roster=list.Decode(js.Serialize(players),state).Roster;
      if(!trial)binding.Choose(roster,roster.Others[0],state);
      var look=trial?new SightQuery(state,binding,false,roster,roster.Others[0]):new SightQuery(state,binding,false);
      var pair=FrameResponse(look.Ticket);
      if(trial){pair["mode"]="t";((Obj)pair["other"])["avatar"]=false;}
      return look.Decode(js.Serialize(pair),state).Frame;
    }
    static Obj SurveyReply(string ticket,bool combat=false,bool trial=false){
      var evidence=new Obj{{"focus",combat?"active":"free"},{"travel",combat?"watch":"recorded"},{"check",combat?"seen":"watch"}};
      if(combat)evidence.Add("strike",new Obj{{"before",1},{"after",0},{"miss",true},{"damage",true},{"zero",false}});
      else evidence.Add("step",new Obj{{"combat",false},{"cm",225}});
      var other=Peer(2,'b',false);other["avatar"]=!trial;
      return new Obj{{"ticket",ticket},{"version",1},{"mode",trial?"u":"w"},{"session","30000-2"},{"serial",combat?1:0},
        {"status","trace"},{"main",Peer(1,'a',true)},{"other",other},{"evidence",evidence}};
    }
    static void SurveyFixtures(string path){
      string raw=Environment.GetEnvironmentVariable("CAMPFIRE_TEST_TURNS");
      if(String.IsNullOrEmpty(raw))return;
      var data=(Obj)js.DeserializeObject(raw);
      File.WriteAllText(path,js.Serialize(data["party"]));
      var initial=Party.Read(path);
      Assert(initial.SupportsTrace&&!initial.Fighting&&initial.SupportsSight,"Lua turn capability on a complete heartbeat");
      var binding=new SightBinding();
      Func<SightQuery,string,Party,SightResult> read=delegate(SightQuery query,string key,Party state){
        var row=(Obj)data[key];row["ticket"]=query.Ticket;
        return query.Decode(js.Serialize(row),state);
      };
      var roster=read(new SightQuery(initial,binding,false),"roster",initial).Roster;
      var member=roster.Others.Find(x=>!x.IsAvatar);
      var trial=read(new SightQuery(initial,binding,false,roster,member),"trial",initial).Frame;
      var temp=new TurnSurvey(trial,initial,binding);
      foreach(string key in new[]{"ordinary","walk"}){
        var query=new SightQuery(initial,binding,temp);
        var proof=read(query,key,initial).Proof;
        Assert(proof.Focus.Contains("探索")&&(key=="walk"?proof.Step.Contains("1 米"):proof.Step==null)&&proof.Attack==null,
          "Lua to desktop ordinary comparison "+key);
      }
      binding.Choose(roster,roster.Others[0],initial);
      Assert(!temp.Matches(initial,binding),"choosing an avatar invalidates temporary Lua checks");
      var frame=read(new SightQuery(initial,binding,false),"frame",initial).Frame;
      var survey=new TurnSurvey(frame,initial,binding);
      survey.Accept(read(new SightQuery(initial,binding,survey),"free",initial).Proof);
      Assert(survey.Step.Contains("3 米")&&survey.Attack==null,"Lua three metre sample in exploration");
      File.WriteAllText(path,js.Serialize(data["combat"]));var combat=Party.Read(path);
      Assert(combat.Acting(2)&&combat.Fighting&&survey.Matches(combat,binding),"allow first combat without carrying an old baseline");
      Func<string,TurnProof> combatRead=key=>read(new SightQuery(combat,binding,survey),key,combat).Proof;
      var travel=combatRead("combatWalk");Assert(travel.Step.Contains("1.75 米")&&travel.Step.Contains("9 米")&&travel.Step.Contains("7 米"),"Lua movement values passed as sampled");
      var pending=combatRead("pending");Assert(pending.Attack==null&&pending.Check.Contains("正等"),"aim waits for terminal callback");
      var both=combatRead("both");
      Assert(both.Attack.Contains("同时")&&both.Attack.Contains("1 → 0"),"mixed damage and miss preserve independent outcomes");
      Assert(combatRead("zero").Attack.Contains("命中未知"),"zero callback stays uncertain");
      Assert(combatRead("miss").Attack.Contains("未能核对")&&combatRead("miss").Attack.Contains("未命中"),"turn ends without post-action pool");
      Assert(combatRead("only").Attack.Contains("结果未知"),"aim with no matching damage remains unresolved");
      Assert(combatRead("damage").Attack.Contains("有伤害"),"damage on matched main-hand action");
      string mixed=combatRead("mixed").Attack;
      Assert(mixed.Contains("同时有伤害")&&mixed.Contains("未命中")&&mixed.Contains("零伤害"),"preserve all three attack flags");
      var contested=combatRead("ambiguous");
      Assert(contested.Attack==null&&contested.Check.Contains("不止一个"),"a duplicate callback cannot revive a disputed action");
      survey.Accept(both);
      survey.Accept(travel);
      Assert(survey.Complete&&survey.Step.Contains("3 米")&&survey.Attack==both.Attack,"retain the first result of each kind only");
    }
    static void SurveyContract(string path){
      File.WriteAllText(path,SurveyState());var state=Party.Read(path);
      var binding=new SightBinding();var frame=SurveyFrame(state,binding);
      Assert(RejectSight(()=>new TurnSurvey(SightDemo.Frame(0),state,binding)),"no manual checks from a synthetic frame");
      var survey=new TurnSurvey(frame,state,binding);
      var query=new SightQuery(state,binding,survey);
      string marker=query.Marker(1760000000);
      Assert(marker.Split(':').Length==9&&marker.EndsWith(":"+survey.Run)&&marker.Contains(":w:")&&marker.Length<=224,
        "anonymous activity marker is fixed shape, no IDs or coordinates");
      Assert(query.Decode(js.Serialize(SurveyReply(new string('c',32))),state)==null,"receipt ticket isolation");
      var walk=query.Decode(js.Serialize(SurveyReply(query.Ticket)),state).Proof;
      Assert(walk.Step.Contains("2.25")&&walk.Attack==null,"desktop parses position delta");
      Action<Action<Obj>> reject=edit=>{
        var row=SurveyReply(query.Ticket);edit(row);
        Assert(RejectSight(()=>query.Decode(js.Serialize(row),state)),"reject incompatible activity receipt");
      };
      reject(row=>row.Add("raw","MOCK_SECRET"));
      reject(row=>((Obj)row["main"])["host"]=false);
      reject(row=>((Obj)row["other"])["ref"]=Alias('f'));
      reject(row=>((Obj)row["other"])["avatar"]=false);
      reject(row=>((Obj)row["other"])["slot"]=1);
      reject(row=>row["mode"]="u");
      reject(row=>row["session"]="12300-1");
      reject(row=>row["serial"]=1);
      reject(row=>row["version"]=2);
      reject(row=>row["status"]="view");
      Func<Obj,Obj> evidence=row=>(Obj)row["evidence"];
      Func<Obj,Obj> step=row=>(Obj)evidence(row)["step"];
      reject(row=>evidence(row)["focus"]="active");
      reject(row=>evidence(row)["travel"]="moving");
      reject(row=>evidence(row)["check"]="seen");
      reject(row=>evidence(row)["check"]="pending");
      reject(row=>evidence(row)["check"]="MOCK_SECRET");
      reject(row=>evidence(row)["actor"]="MOCK_PRIVATE");
      reject(row=>step(row)["cm"]=24);
      reject(row=>step(row)["cm"]=301);
      reject(row=>step(row)["cm"]=25.5);
      reject(row=>step(row)["combat"]=true);
      reject(row=>step(row)["after"]=0);
      reject(row=>step(row)["position"]=5);
      File.WriteAllText(path,SurveyState(true,1));var active=Party.Read(path);
      Assert(!query.Current(active,binding)&&survey.Matches(active,binding),"invalidate free-roam ticket as battle starts");
      var combat=new SightQuery(active,binding,survey);
      Func<Obj,Obj> strike=row=>(Obj)evidence(row)["strike"];
      Action<Action<Obj>> refuse=edit=>{
        var row=SurveyReply(combat.Ticket,true);edit(row);
        Assert(RejectSight(()=>combat.Decode(js.Serialize(row),active)),"reject unverified or oversized combat result");
      };
      refuse(row=>strike(row)["before"]=0);
      refuse(row=>strike(row)["after"]=-1);
      refuse(row=>strike(row)["miss"]="yes");
      refuse(row=>strike(row)["target"]="MOCK_SECRET");
      refuse(row=>evidence(row)["check"]="turn");
      refuse(row=>evidence(row)["focus"]="free");
      refuse(row=>evidence(row).Remove("strike"));
      refuse(row=>{evidence(row)["travel"]="recorded";evidence(row)["step"]=new{combat=true,cm=115,before=50,after=0};});
      foreach(string stage in new[]{"watch","pending","link","turn","unknown","spent","weapon","target","hidden","range","ambiguous"}){
        var row=SurveyReply(combat.Ticket,true);evidence(row)["check"]=stage;evidence(row).Remove("strike");
        var proof=combat.Decode(js.Serialize(row),active).Proof;
        Assert(!String.IsNullOrEmpty(proof.Check)&&proof.Attack==null,"manual refusal "+stage);
      }
      foreach(string value in new[]{SurveyState(true,2),SurveyState(false,0,"12345-7"),SurveyState(false,0,"30000-2",0),SurveyState(false,1)}){
        File.WriteAllText(path,value);var other=Party.Read(path);
        Assert(!survey.Matches(other,binding)&&RejectSight(()=>new SightQuery(other,binding,survey)),"reject changed session, capability loss or missed fight");
      }
      binding.Clear();Assert(!query.Current(state,binding)&&!survey.Matches(state,binding),"forget disarms a survey");
    }
    static void SurveyPanel(string path){
      var folder=Path.GetDirectoryName(path);string req=Path.Combine(folder,"read-sight.txt"),reply=Path.Combine(folder,"sight.json");
      File.WriteAllText(path,SurveyState());
      var binding=new SightBinding();var frame=SurveyFrame(Party.Read(path),binding,true);
      Func<SurveyWindow> create=()=>new SurveyWindow(path,binding,frame);
      var dialog=create();var root=(Grid)dialog.Content;
      Func<string,string> label=name=>((TextBlock)root.FindName(name)).Text;
      Action<string> click=name=>((Button)root.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      Assert(!dialog.Watching&&label("Seat").Contains("临时对照")&&!File.Exists(req),"viewing the explanation starts nothing");
      var stored=(SightFrame)typeof(SurveyWindow).GetField("frame",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(dialog);
      Assert(stored.Mine.People.Count==0&&stored.Theirs.People.Count==0&&stored.Main.Label==null&&stored.Other.Label==null
        &&stored.Gap==null&&stored.Trial,"the action check keeps only the temporary identities, no sightings or names");
      DrawPanel(root,"survey",640,514);
      click("Begin");Assert(dialog.Watching&&File.Exists(req),"explicit local opt-in");
      DrawPanel(root,"survey-running",640,514);
      string[] fields=File.ReadAllText(req).Split(':');
      Assert(fields.Length==9&&fields[5]=="u"&&!binding.Bound,"ordinary action comparison cannot bind");
      File.WriteAllText(reply,js.Serialize(SurveyReply(fields[1],false,true)));
      WaitForSight(UntilSight(()=>label("Walk").Contains("2.25")));
      WaitForSight(UntilSight(()=>File.Exists(req)));
      string old=File.ReadAllText(req);
      File.WriteAllText(path,SurveyState(true,1));
      WaitForSight(UntilSight(()=>File.Exists(req)&&File.ReadAllText(req)!=old));
      string[] fight=File.ReadAllText(req).Split(':');
      Assert(fight[3]=="1"&&fight[8]==fields[8]&&fight[1]!=fields[1],"new authenticated ticket at battle transition");
      File.WriteAllText(reply,js.Serialize(SurveyReply(fight[1],true,true)));
      WaitForSight(dialog.Current);
      Assert(!dialog.Watching&&label("State").Contains("自动停止")&&label("Walk").Contains("2.25")
        &&label("Attack").Contains("同时")&&!File.Exists(req)&&!File.Exists(reply)&&!binding.Bound,"a single manual run ends after both categories");
      DrawPanel(root,"survey-done",640,514);dialog.Close();
      foreach(string mode in new[]{"stop","close","reload","stale","skip","change","end","after-step"}){
        File.WriteAllText(path,SurveyState());dialog=create();root=(Grid)dialog.Content;click("Begin");
        Assert(dialog.Watching,"watch active for "+mode);
        string ticket=File.ReadAllText(req).Split(':')[1];
        if(mode=="stop"){
          File.WriteAllText(reply,js.Serialize(SurveyReply(ticket,false,true)));
          click("Cancel");
        }else if(mode=="close")dialog.Close();
        else if(mode=="stale")File.SetLastWriteTimeUtc(path,DateTime.UtcNow.AddSeconds(-9));
        else if(mode=="reload")File.WriteAllText(path,SurveyState(false,0,"666-33"));
        else if(mode=="skip")File.WriteAllText(path,SurveyState(true,2));
        else if(mode=="change")File.WriteAllText(reply,js.Serialize(SurveyReply(ticket,false,false)));
        else if(mode=="after-step"){
          File.WriteAllText(reply,js.Serialize(SurveyReply(ticket,false,true)));
          WaitForSight(UntilSight(()=>label("Walk").Contains("2.25")));
          File.WriteAllText(path,SurveyState(false,0,"777-44"));
        }
        else{
          File.WriteAllText(path,SurveyState(true,1));
          WaitForSight(UntilSight(()=>File.Exists(req)&&File.ReadAllText(req).Split(':')[3]=="1"));
          var data=SurveyReply(File.ReadAllText(req).Split(':')[1],true,true);
          data["evidence"]=new Obj{{"check","watch"},{"focus","wait"},{"travel","wait"}};
          File.WriteAllText(reply,js.Serialize(data));
          WaitForSight(UntilSight(()=>label("State").Contains("等这位")));
          File.WriteAllText(path,SurveyState(false,1));
          WaitForSight(UntilSight(()=>File.Exists(req)));
          data["ticket"]=File.ReadAllText(req).Split(':')[1];File.WriteAllText(reply,js.Serialize(data));
        }
        WaitForSight(dialog.Current);
        Assert(!dialog.Watching&&!File.Exists(req)&&!File.Exists(reply)&&!label("Walk").Contains("2.25")
          &&!label("Attack").Contains("同时"),"end, cancel or reject stale manual receipt "+mode);
        if(mode=="end")Assert(label("State").Contains("战斗已结束"),"do not roll a manual watch into another encounter");
        var original=dialog.Current;
        click("Begin");click("Fold");
        Assert(dialog.Current==original&&!dialog.Watching&&!dialog.Folded&&!File.Exists(req),"no hidden restart or refold on "+mode);
        if(mode!="close")dialog.Close();
      }
    }
    static void FoldedSurvey(string path){
      var folder=Path.GetDirectoryName(path);string req=Path.Combine(folder,"read-sight.txt"),reply=Path.Combine(folder,"sight.json");
      File.WriteAllText(path,SurveyState());
      int models=0;
      var pet=new Companion(path,()=>50,delegate{models++;throw new Exception("unexpected generation");});
      pet.ShowInTaskbar=false;pet.ShowActivated=false;
      new System.Windows.Interop.WindowInteropHelper(pet).EnsureHandle();
      var main=(Grid)pet.Content;
      var badge=(Button)main.FindName("SightBadge");
      var input=(TextBox)main.FindName("Input");input.Text="MOCK_UNSENT";
      var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
      var selection=(SightBinding)typeof(Companion).GetField("sight",flags).GetValue(pet);
      try{
        foreach(string outcome in new[]{"trial","done","stop","exit"}){
          File.WriteAllText(path,SurveyState());
          bool trial=outcome=="trial";
          if(!trial&&!selection.Bound){
            var turn=SurveyFrame(Party.Read(path),selection);
            Assert(selection.Matches(turn),"synthetic pair chosen for combined check");
          }
          var view=pet.PrepareSight();view.ShowActivated=false;view.Owner=pet;
          new System.Windows.Interop.WindowInteropHelper(view).EnsureHandle();
          var viewRoot=(Grid)view.Content;
          var job=view.Read();var fields=File.ReadAllText(req).Split(':');
          if(trial){
            var roster=RosterResponse(fields[1]);
            ((Obj[])roster["members"])[1]["avatar"]=false;
            File.WriteAllText(reply,js.Serialize(roster));WaitForSight(job);
            ((ComboBox)viewRoot.FindName("Choices")).SelectedIndex=0;
            job=view.Read();fields=File.ReadAllText(req).Split(':');
          }
          var pair=FrameResponse(fields[1]);
          if(trial){pair["mode"]="t";((Obj)pair["other"])["avatar"]=false;}
          File.WriteAllText(reply,js.Serialize(pair));
          WaitForSight(job);
          var later=(CheckBox)viewRoot.FindName("Later");
          var repeat=(CheckBox)viewRoot.FindName("Repeat");
          if(!trial){
            later.IsChecked=true;later.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            Assert(view.CreateSurvey()==null&&!((Button)viewRoot.FindName("Survey")).IsEnabled
              &&view.CreateGuide()==null&&!((Button)viewRoot.FindName("Guide")).IsEnabled,"respect deferred sight report before checking actions");
            later.IsChecked=false;later.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            repeat.IsChecked=true;repeat.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
          }
          var panel=view.CreateSurvey();var grid=(Grid)panel.Content;
          panel.ShowActivated=false;panel.Owner=view;
          new System.Windows.Interop.WindowInteropHelper(panel).EnsureHandle();
          Action<string> click=n=>((Button)grid.FindName(n)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
          click("Fold");Assert(!panel.Folded&&repeat.IsChecked==!trial&&!File.Exists(req),"no background action check before explicit start");
          click("Begin");
          Assert(panel.Watching&&repeat.IsChecked==false&&view.CreatePreview()==null,"starting action check clears periodic observations");
          click("Fold");view.ParkSurvey(panel);
          Assert(panel.Folded&&view.Folded&&badge.Visibility==Visibility.Visible&&badge.Content.ToString()=="行动核对中"
            &&!view.IsVisible&&!panel.IsVisible&&input.Text=="MOCK_UNSENT","fold manual check into the real pet badge");
          string[] parts=File.ReadAllText(req).Split(':');
          Assert(parts[5]==(trial?"u":"w")&&parts.Length==9,"folded check keeps a survey ticket only");
          if(trial){
            var watch=panel.Current;
            File.WriteAllText(reply,js.Serialize(SurveyReply(parts[1],false,true)));
            WaitForSight(UntilSight(()=>badge.Content.ToString()=="已记下位移"&&File.Exists(req)));
            Assert(pet.PrepareSight()==view&&view.TakeSurvey()==panel&&!selection.Bound&&panel.Watching,"reopen a running temporary comparison");
            panel.Resume();click("Fold");view.ParkSurvey(panel);
            Assert(panel.Current==watch&&File.ReadAllText(req).Split(':')[8]==parts[8]&&badge.Content.ToString()=="已记下位移",
              "folding twice preserves the original check and its deadline");
            File.WriteAllText(path,SurveyState(false,0,"87654-1"));
            WaitForSight(watch);
            Assert(badge.Content.ToString()=="核对已停止"&&!selection.Bound&&!File.Exists(req)&&!File.Exists(reply)
              &&!((TextBlock)grid.FindName("Walk")).Text.Contains("2.25"),"clear temporary results on load while folded");
            pet.StopSight();
          }else if(outcome=="done"){
            File.WriteAllText(reply,js.Serialize(SurveyReply(parts[1])));
            WaitForSight(UntilSight(()=>badge.Content.ToString()=="已记下位移"));
            File.WriteAllText(path,SurveyState(true,1));
            WaitForSight(UntilSight(()=>File.Exists(req)&&File.ReadAllText(req).Split(':')[3]=="1"));
            File.WriteAllText(reply,js.Serialize(SurveyReply(File.ReadAllText(req).Split(':')[1],true)));
            WaitForSight(panel.Current);
            Assert(badge.Content.ToString()=="行动结果"&&input.Text=="MOCK_UNSENT"&&!File.Exists(req)
              &&!File.Exists(reply),"complete folded survey leaves only a local result badge");
            Assert(pet.PrepareSight()==view&&view.TakeSurvey()==panel&&badge.Visibility==Visibility.Collapsed,
              "reopen the same result from the cat");
            panel.Resume();Assert(!panel.Folded&&!panel.Watching&&((TextBlock)grid.FindName("Attack")).Text.Contains("同时"),
              "result review cannot silently restart the watch");
            panel.Close();pet.StopSight();
          }else{
            if(outcome=="stop")pet.StopSight();else pet.Close();
            WaitForSight(panel.Current);
            Assert(!panel.Watching&&!File.Exists(req)&&!File.Exists(reply)&&badge.Visibility==Visibility.Collapsed,
              "folded request cancelled on "+outcome);
          }
        }
        Assert(models==0,"manual checks never invoked the model client");
      }finally{if(pet.IsLoaded)pet.Close();}
    }
    static void FullSurvey(string path){
      var folder=Path.GetDirectoryName(path);
      string req=Path.Combine(folder,"read-sight.txt"),reply=Path.Combine(folder,"sight.json");
      File.WriteAllText(path,SurveyState());
      var binding=new SightBinding();var frame=SurveyFrame(Party.Read(path),binding);
      var dialog=new SurveyWindow(path,binding,frame);
      var root=(Grid)dialog.Content;
      var manual=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
      int pulses=0;string tag=null;
      manual.Tick+=delegate{
        File.WriteAllText(path,SurveyState());
        if(!File.Exists(req))return;
        string[] fields=File.ReadAllText(req).Split(':');
        if(tag==null)tag=fields[8];
        if(fields[8]!=tag||fields[5]!="w")throw new Exception("Unexpected session during full watch");
        var msg=SurveyReply(fields[1]);
        msg["evidence"]=new Obj{{"focus","free"},{"travel","watch"},{"check","watch"}};
        File.WriteAllText(reply,js.Serialize(msg));
        pulses++;
      };
      var clock=System.Diagnostics.Stopwatch.StartNew();
      try{
        manual.Start();
        ((Button)root.FindName("Begin")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        WaitForSight(dialog.Current,133000);
        int seconds=(int)clock.Elapsed.TotalSeconds;
        Assert(seconds>=119&&seconds<=130&&pulses>=90&&!dialog.Watching&&
          ((TextBlock)root.FindName("State")).Text.Contains("两分钟"),"real-time 120 second local watch stops without a battle");
        Assert(!File.Exists(req)&&!File.Exists(reply)&&binding.Bound,"deadline removes temporary files only");
        Console.WriteLine("Watch duration "+seconds+" seconds, "+pulses+" mock heartbeats");
      }finally{manual.Stop();dialog.Close();}
    }
    static void SurveyTests(string path){
      SurveyFixtures(path);SurveyContract(path);SurveyPanel(path);FoldedSurvey(path);GuideTests(path);JourneyTests(path);CompanyTests(path);WalkTests(path);
      if(Environment.GetEnvironmentVariable("CAMPFIRE_TEST_FULL_WATCH")=="1")FullSurvey(path);
    }
  }
}
