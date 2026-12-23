using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Obj=System.Collections.Generic.Dictionary<string,object>;

namespace Campfire {
  partial class Check {
    static void ReplayJourney(Companion pet,SightWindow view,string scratch,Grid grid){
      var later=(CheckBox)grid.FindName("Later");
      later.IsChecked=true;
      if(view.CreateJourney()!=null)throw new Exception("journey must respect a private reunion");
      later.IsChecked=false;
      var panel=view.CreateJourney();
      if(panel==null)throw new Exception("confirmed companion not found");
      panel.Owner=view;panel.ShowActivated=false;
      new WindowInteropHelper(panel).EnsureHandle();
      var root=(Grid)panel.Content;
      Func<string,string> label=n=>((TextBlock)root.FindName(n)).Text;
      Action<string> click=n=>((Button)root.FindName(n)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      var more=(CheckBox)root.FindName("Continue");
      if(more.IsChecked!=false||((RadioButton)root.FindName("Online")).IsEnabled)throw new Exception("unexpected subscription or continuation");
      click("Look");WaitForSight(panel.Current);
      if(!((Button)root.FindName("Go")).IsEnabled)throw new Exception("missing options "+label("Status"));
      more.IsChecked=true;click("Go");click("Fold");view.ParkSurvey(panel);
      if(!view.OnJourney||!view.Folded)throw new Exception("journey was not parked");
      WaitForSight(panel.Current,45000);
      var steps=((StackPanel)root.FindName("Steps")).Children;
      var bubble=(Reminder)typeof(Companion).GetField("reminder",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(pet);
      if(steps.Count!=3||!label("Counter").Contains("订阅请求 0")||view.BadgeText!="决定等候"||
        view.OnJourney||panel.IsVisible||view.IsVisible||pet.IsVisible||!bubble.Travel||!bubble.Showing||panel.TakeIntention()!=null||
        File.Exists(Path.Combine(scratch,"read-sight.txt"))||File.Exists(Path.Combine(scratch,"sight.json")))
        throw new Exception("journey did not stop at reunion "+label("Status")+" "+label("Counter"));
    }
    static string JourneyState(bool combat=false){
      var state=(Obj)js.DeserializeObject(GuideState(true,"30000-2",combat));
      state["trailChoice"]=1;
      return js.Serialize(state);
    }
    static Obj OfferData(){
      return new Obj{{"phase","options"},{"band",2},{"close",0},{"mid",1},{"far",2},{"approach",true},{"depart",true}};
    }
    static void JourneyContract(string path){
      var binding=new SightBinding();
      File.WriteAllText(path,GuideState());
      var old=Party.Read(path);var frame=SurveyFrame(old,binding);
      Assert(!old.SupportsDecision&&RejectSight(()=>new TrailOffer(frame,old,binding)),"decision support negotiated separately");
      File.WriteAllText(path,JourneyState());var state=Party.Read(path);
      var trialBinding=new SightBinding();
      var trial=SurveyFrame(state,trialBinding,true);
      Assert(state.SupportsDecision&&RejectSight(()=>new TrailOffer(trial,state,trialBinding))
        &&RejectSight(()=>new TrailOffer(SightDemo.Frame(1),state,binding))&&RejectSight(()=>new TrailOffer(frame,state,trialBinding)),
        "no ordinary member, unconfirmed avatar or rehearsal may pose as the traveler");
      var offer=new TrailOffer(frame,state,binding);
      Assert(offer.Pair.Theirs.People.Count+offer.Pair.Mine.People.Count==0&&!offer.Pair.Gap.HasValue&&
        offer.Pair.Main.Label==null&&offer.Pair.Other.Label==null&&!offer.Permits(false),"retain just the ephemeral pair");
      var query=new SightQuery(state,binding,offer,false);
      var parts=query.Marker(1760000000).Split(':');
      Assert(parts.Length==9&&parts[5]=="s"&&parts[8]==offer.Run&&RejectSight(()=>new SightQuery(state,binding,offer,true)),
        "new offer marker before revalidation");
      Func<Obj,SightResult> read=row=>query.Decode(js.Serialize(GuideReply(query.Ticket,"s",row)),state);
      var options=read(OfferData()).Options;
      Assert(options.Approach&&options.Depart&&options.Band==2&&options.Mid==1&&options.Far==2,"decode only coarse sight bands");
      foreach(var edit in new Action<Obj>[]{
        r=>r["mid"]=-1,r=>r["far"]=12,r=>r["band"]=1,r=>r["band"]=0,r=>r["band"]=4,r=>r["mid"]=Int32.MaxValue,
        r=>r["approach"]="yes",r=>r["close"]=true,r=>r["far"]="0",
        r=>r["depart"]=r["approach"]=false,r=>r.Remove("mid"),r=>r["target"]="extra",r=>r["phase"]="danger"}){
        var data=OfferData();edit(data);Assert(RejectSight(()=>read(data)),"reject malformed, unsafe or extended options");
      }
      foreach(string phase in new[]{"uncertain","danger","changed","expired","blocked","linked","unavailable"})
        Assert(RejectSight(()=>read(new Obj{{"phase",phase}})),"halt before decision on "+phase);
      var wrong=GuideReply(query.Ticket,"s",OfferData(),true);
      Assert(RejectSight(()=>query.Decode(js.Serialize(wrong),state))&&
        RejectSight(()=>query.Decode(js.Serialize(GuideReply(query.Ticket,"i",OfferData())),state))&&
        RejectSight(()=>query.Decode(js.Serialize(GuideReply(query.Ticket,"s",OfferData())),old)),
        "no switched role, phase or lost capability");
      offer.Accept(options);
      var verify=new SightQuery(state,binding,offer,true);
      Assert(verify.Marker(1760000001).EndsWith(":"+offer.Run)&&verify.Marker(1).Split(':')[5]=="i"&&verify.Ticket!=query.Ticket
        &&RejectSight(()=>new SightQuery(state,binding,offer,false)),"recheck is bound to same offer with new ticket");
      var changed=OfferData();changed["mid"]=0;changed["far"]=3;
      Assert(RejectSight(()=>offer.Accept(new TrailOptions(changed))),"different bands even with the same count invalidate readiness");
      var toward=new RouteGuide(offer.Pair,true,state,binding,offer);
      var away=new RouteGuide(offer.Pair,false,state,binding,offer);
      Assert(toward.Run==offer.Run&&away.Run==offer.Run&&toward.Mode(false,false)=="x"&&away.Mode(false,false)=="y"
        &&!toward.Matches(old,binding)&&RejectSight(()=>new RouteGuide(frame,false,state,binding,offer)),"commit remains bound to original pair");
      var commit=new SightQuery(state,binding,away,false,false);
      var rowLink=RouteData("proposed",false);rowLink["linked"]=true;
      Assert(RejectSight(()=>commit.Decode(js.Serialize(GuideReply(commit.Ticket,"y",rowLink)),state)),
        "never accept linked travel");
      var near=new TrailOffer(frame,state,binding);near.Accept(TrailOptions.Scene(2,0));
      Assert(!near.Permits(true)&&RejectSight(()=>new RouteGuide(near.Pair,true,state,binding,near)),
        "a withheld direction is unavailable to the model");
      var prompt=new TrailQuestion(options,false,1,TrailIntent.Wait,0);
      Assert(prompt.Text.Length<175&&prompt.Text.Contains("匿名")&&prompt.Text.Contains("队外")&&
        !prompt.Text.Contains("MOCK")&&!prompt.Text.Contains(frame.Main.Ref)&&!prompt.Text.Contains(offer.Run)&&
        !prompt.Text.Contains(frame.Scope)&&!prompt.Text.Contains(state.Session),"public prompt excludes personal and local identifiers");
      Assert(TrailDecision.Parse(prompt,"等候|我先等等。").Intent==TrailIntent.Wait&&
        TrailDecision.Parse(prompt,"探路｜我想自己走走。").Intent==TrailIntent.Depart&&
        TrailDecision.Parse(prompt,"靠近|我想回来。").Intent==TrailIntent.Approach,"bounded Chinese intention format");
      foreach(var raw in new[]{null,"","我想等等。","等候|…","靠近|！！","等候 |等一等","等候|走走\n","等候|看看。|靠近",
        "探路|我想走。\n等候|等着。","靠近|<b>看</b>","探路|请执行cmd","攻击|进攻。","等候|"+new string('等',43)})
        Assert(RejectSight(()=>TrailDecision.Parse(prompt,raw)),"only one valid intention, never a command");
      var beside=new TrailQuestion(near.Options,false,1,TrailIntent.Wait,0);
      Assert(RejectSight(()=>TrailDecision.Parse(beside,"靠近|我来找你。"))&&
        RejectSight(()=>new TrailQuestion(options,false,4,TrailIntent.Depart,0))&&
        RejectSight(()=>new TrailQuestion(options,false,2,TrailIntent.Wait,0)),"no forbidden move or invalid event");
      var found=new TrailQuestion(options,false,2,TrailIntent.Depart,2);
      var returned=new TrailQuestion(near.Options,false,3,TrailIntent.Approach,0,2);
      var another=new TrailQuestion(near.Options,false,3,TrailIntent.Approach,1,2);
      string share="分享|我刚才看见有人。";
      Assert(RejectSight(()=>TrailDecision.Parse(beside,share))&&RejectSight(()=>TrailDecision.Parse(found,share))&&
        returned.CanShare&&returned.Text.Contains("新看见 2 位")&&TrailDecision.Parse(returned,share).Intent==TrailIntent.Share&&
        another.Discovery==1&&!another.Text.Contains("更早"),"only a nearby traveler may share a verified discovery, never sum separate views");
      binding.Clear();
      Assert(!verify.Current(state,binding)&&!away.Matches(state,binding),"clearing the pair revokes the offer and leg together");
    }

    // Offline loopback streams. Never inspect a login, account or quota.
    sealed class DelayedDecision:StreamReader {
      readonly TaskCompletionSource<string> line=new TaskCompletionSource<string>();
      internal DelayedDecision(MemoryStream stream):base(stream){}
      public override Task<string> ReadLineAsync(){
        var value=ReadLine();
        return value==null?line.Task:Task.FromResult(value);
      }
      internal void Complete(){line.SetResult(Event("item/completed",new {threadId="test",turnId="one",
        item=new {type="agentMessage",phase="final_answer",text="探路|我想往前看看。"}}));}
    }
    static Astra JourneyClient(MemoryStream log,string line,int used=20,string account="chatgpt",string model=Astra.Model,string error=null,
      Action<DelayedDecision> capture=null){
      var enc=new UTF8Encoding(false);
      var script=new List<string>();
      var standard=Mock(used,account,model);
      script.AddRange(new[]{standard[0],standard[1],standard[2],Budget(4,used),
        Response(5,new {thread=new {id="test"},model=model,modelProvider="openai",approvalPolicy="never",sandbox=new{type="readOnly"}}),
        Response(6,new {turn=new {id="one"}}),standard[7]});
      script.Add(Event("item/completed",new {threadId="test",turnId="one",item=new {type="agentMessage",text="探路|先走。",phase="commentary"}}));
      if(error=="reroute")script.Add(Event("model/rerouted",new{}));
      var msg=Event("item/completed",new {threadId="test",turnId=error=="missing"?null:"one",item=new {type="agentMessage",text=line,phase="final_answer"}});
      if(error=="duplicate")script.Add(msg);
      if(capture==null){script.Add(msg);script.Add(standard[9]);script.Add(standard[10]);}
      var client=new Astra{Reserve=0};
      var source=new MemoryStream(enc.GetBytes(String.Join("\n",script)+"\n"));
      StreamReader reader;
      if(capture!=null){var delayed=new DelayedDecision(source);capture(delayed);reader=delayed;}
      else reader=new StreamReader(source);
      client.AttachTestStreams(reader,new StreamWriter(log,enc){AutoFlush=true,NewLine="\n"});
      return client;
    }
    static string Wire(MemoryStream log){return Encoding.UTF8.GetString(log.ToArray());}
    static string JourneyInput(string wire){
      foreach(string row in wire.Split('\n'))if(row.Contains("turn/start")){
        var args=(Obj)((Obj)js.DeserializeObject(row))["params"];
        var input=(object[])args["input"];
        if(input.Length!=1||args.Count!=4||(string)args["model"]!=Astra.Model||((Obj)input[0]).Count!=2)throw new Exception("unexpected wire input");
        return (string)((Obj)input[0])["text"];
      }
      return null;
    }
    static void JourneyProtocol(){
      var q=new TrailQuestion(TrailOptions.Scene(5,0),true,1,TrailIntent.Wait,0);
      int checks=0,sends=0;
      Func<Task> recheck=()=>{checks++;return Task.FromResult(0);};
      Action charge=()=>sends++;
      var log=new MemoryStream();
      using(var client=JourneyClient(log,"探路|我想看看前面。")){
        var job=client.Decide(q,()=>true,recheck,charge);WaitForSight(job);
        var wire=Wire(log);
        Assert(job.Result.Intent==TrailIntent.Depart&&checks==1&&sends==1&&client.Turns==1&&client.Reserve==15&&JourneyInput(wire)==q.Text&&
          wire.Contains(TrailQuestion.Instructions)&&!wire.Contains(Astra.Instruction)&&wire.Contains("\"ephemeral\":true")&&
          wire.Contains("\"project_doc_max_bytes\":0")&&wire.Contains("account/rateLimits/read")&&wire.Contains("model/list"),
          "single new subscription thread, known prompt, quota and final recheck");
        Assert(RejectSight(()=>WaitForSight(client.Decide(q,()=>true,recheck,charge)))&&
          RejectSight(()=>WaitForSight(client.Reply("测试"))) &&Wire(log)==wire,"no reuse for a second turn or ordinary chat");
      }
      foreach(string cause in new[]{"login","quota","model","denied","stale","revoked","duplicate","missing","reroute","invalid"}){
        checks=sends=0;bool permit=cause!="denied";
        log=new MemoryStream();
        using(var client=JourneyClient(log,cause=="invalid"?"没有方向":"等候|我等等。",cause=="quota"?85:20,
          cause=="login"?"key":"chatgpt",cause=="model"?"different":Astra.Model,cause)){
          Assert(RejectSight(()=>WaitForSight(client.Decide(q,()=>permit,delegate{
            if(cause=="stale")throw new Notice("expired");
            if(cause=="revoked")permit=false;
            return recheck();
          },charge))),"reject decision on "+cause);
          bool issued=cause=="missing"||cause=="duplicate"||cause=="reroute"||cause=="invalid";
          Assert((JourneyInput(Wire(log))!=null)==issued&&sends==(issued?1:0),"no hidden retry after "+cause);
        }
      }
      double now=0;bool enabled=true;
      var access=new JourneyAccess(()=>enabled,null,()=>now);
      for(int i=1;i<=6;i++){
        access.Charge();
        Assert(access.Count==i&&RejectSight(()=>access.Charge()),"shared eight-second delay or hourly cap");
        now+=8;
      }
      Assert(RejectSight(()=>access.Open()),"seventh request refused before account query");
      now=3599.9;Assert(access.Count==6,"rolling window still full");
      now=3600;access.Charge();Assert(access.Count==6,"one fresh slot after a full hour");
      enabled=false;now=7201;
      Assert(RejectSight(()=>access.Charge())&&access.Count==0,"mute invalidates the permit");
    }
    static void JourneyLoop(){
      var none=CancellationToken.None;
      for(int i=0;i<4;i++){
        var modelCalls=0;
        var access=new JourneyAccess(()=>true,()=>{modelCalls++;throw new Exception("unexpected client");});
        var scene=new PracticeTrail(i,0);
        var trip=new Expedition(scene,access,null);
        WaitForSight(trip.Prepare(none));
        Assert(trip.Ready&&trip.Steps.Count==0&&modelCalls==0,"preview only, no subscription");
        if(i==1||i==2){
          Assert(RejectSight(()=>WaitForSight(trip.Run(false,true,none)))&&trip.Steps.Count==1&&scene.Distance==6&&
            !trip.Steps[0].Added.HasValue&&trip.Steps[0].Outcome.Contains(i==1?"受阻":"敌意"),"stop between samples on hazard");
        }else{
          WaitForSight(trip.Run(false,true,none));
          Assert(trip.Steps.Count==(i==0?3:1)&&trip.Badge=="决定等候"&&scene.Distance==5,"return after discovery or decide to stay");
          if(i==0)Assert(trip.Steps[0].Added==1&&trip.Steps[1].Added==0&&trip.Steps[2].Decision.Intent==TrailIntent.Wait,
            "event-driven rehearsal only on stable landing");
        }
        Assert(!trip.Ready&&trip.Requests==0&&modelCalls==0&&RejectSight(()=>WaitForSight(trip.Run(true,false,none))),
          "an old observation can never be promoted to a paid request");
      }
      var logs=new List<MemoryStream>();var lines=new[]{"探路|我想顺着路看看。","靠近|我想折回去找你。","等候|就等在这儿吧。"};
      double t=0;
      var gate=new JourneyAccess(()=>true,delegate{
        var stream=new MemoryStream();
        logs.Add(stream);return JourneyClient(stream,lines[logs.Count-1]);
      },()=>t);
      var world=new PracticeTrail(0,0);
      var run=new Expedition(world,gate,delegate{t+=9;});
      WaitForSight(run.Prepare(none));WaitForSight(run.Run(true,true,none));
      Assert(run.Steps.Count==3&&world.Distance==5&&logs.Count==3&&run.Requests==3&&gate.Count==3,
        "one simulated subscription turn per event and none per movement sample");
      var second=JourneyInput(Wire(logs[1]));
      Assert(second.Contains("虚构")&&second.Contains("探路")&&second.Contains("1 位在起点")&&!second.Contains("顺着路")&&
        !JourneyInput(Wire(logs[2])).Contains("折回"),"next turn gets bounded observation, never earlier prose");
      var failLog=new MemoryStream();
      var denied=new Expedition(new PracticeTrail(0,0),new JourneyAccess(()=>true,()=>JourneyClient(failLog,"无效")),null);
      WaitForSight(denied.Prepare(none));
      Assert(RejectSight(()=>WaitForSight(denied.Run(true,true,none)))&&denied.Steps.Count==0&&denied.Requests==1,"malformed reply cannot fall back to scripted travel");
      using(var cut=new CancellationTokenSource()){
        var stopped=new Expedition(new PracticeTrail(0,0),null,delegate{cut.Cancel();});
        try{WaitForSight(stopped.Prepare(cut.Token));throw new Exception("continued after stop");}
        catch(OperationCanceledException){Assert(!stopped.Ready,"cancelled preview creates no authority");}
      }
    }
    static void JourneyPanel(string path){
      var log=new MemoryStream();
      var pet=new Companion(path);pet.ShowActivated=false;pet.ShowInTaskbar=false;
      new WindowInteropHelper(pet).EnsureHandle();
      var panel=pet.PrepareJourney();var root=(Grid)panel.Content;
      Func<string,Button> btn=n=>(Button)root.FindName(n);
      Func<string,string> label=n=>((TextBlock)root.FindName(n)).Text;
      Action<string> click=n=>btn(n).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      Func<RadioButton> online=()=>(RadioButton)root.FindName("Online");
      Func<CheckBox> again=()=>(CheckBox)root.FindName("Continue");
      Func<StackPanel> rows=()=>(StackPanel)root.FindName("Steps");
      var f=BindingFlags.NonPublic|BindingFlags.Instance;
      Assert(((MenuItem)typeof(Companion).GetField("journeyMenu",f).GetValue(pet)).IsEnabled&&
        !online().IsEnabled&&online().IsChecked==false&&btn("Go").IsEnabled&&label("Preview").Contains("虚构"),
        "pet rehearsal needs neither game nor subscription");
      DrawPanel(root,"journey-ready",760,612);
      click("Go");Assert(panel.Watching&&!btn("Look").IsEnabled&&!btn("Go").IsEnabled,"only one journey in flight");
      click("Stop");WaitForSight(panel.Current);
      Assert(!panel.Watching&&label("Status").Contains("停止")&&!btn("Go").IsEnabled,"Esc or stop discards the observation");
      panel.Close();
      panel=new JourneyWindow(null,null,null,null,0);root=(Grid)panel.Content;
      again().IsChecked=false;click("Go");WaitForSight(panel.Current);click("OnPet");
      var voice=panel.Rehearsal;
      Assert(voice!=null&&voice.Intent=="探路"&&voice.Source=="本机演练"&&panel.TakeIntention()==null,
        "one explicit captioned travel intention after a rehearsal");
      var overlay=(Reminder)typeof(Companion).GetField("reminder",f).GetValue(pet);
      var screen=(Grid)pet.Content;var draft=(TextBox)screen.FindName("Input");var original=(TextBlock)screen.FindName("Line");
      var mute=(MenuItem)typeof(Companion).GetField("mute",f).GetValue(pet);
      string saved=original.Text;
      draft.Text="OFFLINE_DRAFT";pet.PresentIntention(voice);
      Assert(!overlay.Showing&&draft.Text=="OFFLINE_DRAFT","a parked journey never covers an unsent draft");
      draft.Text="";mute.IsChecked=true;pet.PresentIntention(voice);
      Assert(!overlay.Showing,"mute suppresses the automatic travel bubble");
      mute.IsChecked=false;pet.PresentIntention(voice);
      Assert(overlay.Showing&&overlay.Travel&&!overlay.Waiting&&original.Text==saved,
        "travel bubble is separate from the live reply and rehearsal replay");
      PaintPet(screen,"journey-pet");
      overlay.Expire();
      Assert(!overlay.Showing&&!overlay.Travel&&!overlay.Waiting&&original.Text==saved,"travel expiration restores the original bubble without a fake notification");
      var permit=(JourneyAccess)typeof(Companion).GetField("journeys",f).GetValue(pet);
      typeof(Companion).GetField("live",f).SetValue(pet,true);
      Assert(permit.Allowed,"a clean idle pet can offer the separate consent prompt");
      foreach(var field in new[]{"busy","practicing","readingAdventure"}){
        typeof(Companion).GetField(field,f).SetValue(pet,true);
        Assert(!permit.Allowed,"do not begin a background subscription during "+field);
        typeof(Companion).GetField(field,f).SetValue(pet,false);
      }
      draft.Text="MOCK_NOT_SENT";Assert(!permit.Allowed,"a draft revokes future turns");
      draft.Text="";mute.IsChecked=true;Assert(!permit.Allowed,"manual mute revokes journey authorization");
      typeof(Companion).GetField("live",f).SetValue(pet,false);
      pet.Close();
      var access=new JourneyAccess(()=>true,()=>JourneyClient(log,"等候|我打算先歇会儿。"));
      panel=new JourneyWindow(access,null,null,null,0);root=(Grid)panel.Content;
      click("Go");WaitForSight(panel.Current);
      Assert(rows().Children.Count==3&&label("Heading").Contains("模拟")&&label("Counter").Contains("订阅请求 0")&&log.Length==0,
        "scripted journey is always labeled as a simulation");
      DrawPanel(root,"journey",760,612);
      ((ComboBox)root.FindName("Scene")).SelectedIndex=2;
      click("Go");WaitForSight(panel.Current);
      Assert(rows().Children.Count==1&&label("Status").Contains("敌意")&&!panel.Watching,"local simulation stops on danger");
      DrawPanel(root,"journey-stopped",760,612);
      ((ComboBox)root.FindName("Scene")).SelectedIndex=4;again().IsChecked=true;
      click("Go");WaitForSight(panel.Current);
      Assert(rows().Children.Count==3&&label("Status").Contains("愿意")&&panel.BadgeText=="会合分享"&&
        label("Choices").Contains("分享")&&log.Length==0,"a close reunion can end in a factual local report");
      DrawPanel(root,"journey-reunion",760,612);
      ((ComboBox)root.FindName("Scene")).SelectedIndex=0;
      online().IsChecked=true;
      var preview=label("Preview");
      Assert(again().IsChecked==false&&btn("Go").Content.ToString().Contains("一次")&&label("Source").Contains("真实")&&
        log.Length==0&&preview.Contains("虚构")&&btn("Go").IsEnabled,"opt-in preview only, continuation resets");
      DrawPanel(root,"journey-subscription-preview",760,612);
      click("Go");WaitForSight(panel.Current);
      Assert(rows().Children.Count==1&&JourneyInput(Wire(log))==preview&&label("Counter").Contains("订阅请求 1")&&
        !btn("Go").IsEnabled,"mock subscription sends exactly the approved preview");
      panel.Close();
      foreach(string reason in new[]{"stop","close","muted"}){
        log=new MemoryStream();DelayedDecision late=null;bool allow=true;
        var gate=new JourneyAccess(()=>allow,()=>JourneyClient(log,"",capture:r=>late=r));
        panel=new JourneyWindow(gate);root=(Grid)panel.Content;
        online().IsChecked=true;again().IsChecked=true;
        click("Go");WaitForSight(UntilSight(()=>JourneyInput(Wire(log))!=null));
        Assert(panel.Requesting&&gate.Count==1,"one pending turn before "+reason);
        if(reason=="stop")click("Stop");else if(reason=="close")panel.Close();else allow=false;
        WaitForSight(panel.Current,2000);late.Complete();
        WaitForSight(Task.Delay(25));
        Assert(!panel.Watching&&rows().Children.Count==0&&gate.Count==1&&panel.Rehearsal==null,
          "stop promptly and ignore delayed answer after "+reason);
        if(reason!="close")panel.Close();
      }
    }
    static void JourneyGame(string path){
      string folder=Path.GetDirectoryName(path),req=Path.Combine(folder,"read-sight.txt"),reply=Path.Combine(folder,"sight.json");
      File.WriteAllText(path,JourneyState());
      var binding=new SightBinding();var pair=SurveyFrame(Party.Read(path),binding);
      var log=new MemoryStream();
      var access=new JourneyAccess(()=>true,()=>JourneyClient(log,"探路|我想往前再走两步。"));
      var panel=new JourneyWindow(access,path,binding,pair);
      var root=(Grid)panel.Content;
      Func<string,Button> btn=n=>(Button)root.FindName(n);
      Func<string,string> label=n=>((TextBlock)root.FindName(n)).Text;
      Action<string> click=n=>btn(n).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      string previous="";
      Func<string,Obj,string> respond=(mode,data)=>{
        WaitForSight(UntilSight(()=>File.Exists(req)&&File.ReadAllText(req)!=previous));
        previous=File.ReadAllText(req);var fields=previous.Split(':');
        Assert(fields.Length==9&&fields[5]==mode,"authorized decision marker "+mode);
        File.WriteAllText(reply,js.Serialize(GuideReply(fields[1],mode,data)));
        return fields[8];
      };
      int start=0;panel.Starting+=delegate{start++;};
      Assert(!File.Exists(req)&&!btn("Go").IsEnabled&&((CheckBox)root.FindName("Hint")).IsChecked==false,
        "no polling or pointer on opening the game source");
      click("Look");var run=respond("s",OfferData());WaitForSight(panel.Current);
      Assert(btn("Go").IsEnabled&&log.Length==0&&start==1&&!File.Exists(req)&&!File.Exists(reply)&&!label("Preview").Contains("MOCK"),
        "anonymous options arrive before consent");
      ((RadioButton)root.FindName("Online")).IsChecked=true;
      var preview=label("Preview");
      Assert(!preview.Contains("虚构")&&preview.Contains("匿名")&&label("Origin").Contains("由你操作"),"distinct live data source");
      click("Go");click("Go");
      Assert(respond("i",OfferData())==run&&JourneyInput(Wire(log))==null,"verify at the last moment before turn/start");
      Assert(respond("i",OfferData())==run&&JourneyInput(Wire(log))==preview,"same offer and same visible preview after generation");
      Assert(respond("y",RouteData("proposed",false))==run,"the only action is a relative direction for read-only comparison");
      respond("j",RouteData("pick",false));WaitForSight(UntilSight(()=>panel.BadgeText.Contains("选中")));
      respond("j",RouteData("ready",false));WaitForSight(UntilSight(()=>panel.BadgeText.Contains("背向")));
      click("Fold");Assert(panel.Folded&&panel.Watching&&panel.Requesting,"read-only trip can be parked");
      respond("j",RouteData("moving",false,194,6));
      var land=RouteData("arrived",false,195,5);land.Add("view",new Obj{{"before",3},{"after",3},{"added",1}});
      respond("j",land);WaitForSight(panel.Current);
      Assert(panel.BadgeText=="旅途结束"&&!panel.Watching&&access.Count==1&&!File.Exists(req)&&!File.Exists(reply),
        "arrival does not authorize a second turn by default");
      panel.Resume();panel.Close();
      panel=new JourneyWindow(null,path,binding,pair);root=(Grid)panel.Content;
      click("Look");respond("s",OfferData());WaitForSight(panel.Current);
      var marker=(CheckBox)root.FindName("Hint");
      marker.IsChecked=true;marker.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
      Assert(marker.IsEnabled&&!btn("Go").IsEnabled&&!File.Exists(req),"changing pointer preference requires a fresh observation");
      click("Look");respond("s",OfferData());WaitForSight(panel.Current);
      click("Go");respond("i",OfferData());respond("y",new Obj{{"phase","changed"}});
      WaitForSight(panel.Current);
      Assert(!panel.Watching&&((StackPanel)root.FindName("Steps")).Children.Count==0&&label("Status").Contains("已丢弃")
        &&panel.TakeIntention()==null,"failed path commit leaves no displayed or spoken intention "+label("Status"));
      panel.Close();
      foreach(var cause in new[]{"danger","reload","revoke","stop","after"}){
        File.WriteAllText(path,JourneyState());log=new MemoryStream();bool allowed=true;
        access=new JourneyAccess(()=>allowed,()=>JourneyClient(log,"等候|我先看看。"));
        panel=new JourneyWindow(access,path,binding,pair);root=(Grid)panel.Content;
        click("Look");respond("s",OfferData());WaitForSight(panel.Current);
        ((RadioButton)root.FindName("Online")).IsChecked=true;
        click("Go");
        if(cause=="stop")click("Stop");
        else if(cause=="reload")File.WriteAllText(path,JourneyState(true));
        else if(cause=="revoke"){allowed=false;respond("i",OfferData());}
        else{
          if(cause=="after")respond("i",OfferData());
          respond("i",new Obj{{"phase","danger"}});
        }
        WaitForSight(panel.Current);
        Assert(!panel.Watching&&!btn("Go").IsEnabled&&!File.Exists(req)&&!File.Exists(reply)&&
          ((StackPanel)root.FindName("Steps")).Children.Count==0&&(JourneyInput(Wire(log))!=null)==(cause=="after"),
          "terminal revocation without adopting a stale intention on "+cause);
        panel.Close();
      }
    }
    static void TimedJourney(){
      int clients=0;
      var panel=new JourneyWindow(new JourneyAccess(()=>true,()=>{clients++;throw new Exception("expired");}));
      try{
        var root=(Grid)panel.Content;var go=(Button)root.FindName("Go");
        ((RadioButton)root.FindName("Online")).IsChecked=true;
        var elapsed=System.Diagnostics.Stopwatch.StartNew();
        Assert(go.IsEnabled,"explicit preview valid at start");
        WaitForSight(Task.Delay(51000),55000);
        go.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(!go.IsEnabled&&clients==0&&!panel.Watching&&((TextBlock)root.FindName("Status")).Text.Contains("过期"),
          "actual 50 second deadline rejects stale previews without opening a client");
        Console.WriteLine("Journey expiry checked after "+(int)elapsed.Elapsed.TotalSeconds+" seconds");
      }finally{panel.Close();}
    }
    static void JourneyTests(string path){
      JourneyContract(path);JourneyProtocol();JourneyLoop();JourneyPanel(path);JourneyGame(path);
      if(Environment.GetEnvironmentVariable("CAMPFIRE_TEST_FULL_WATCH")=="1")TimedJourney();
    }
  }
}
