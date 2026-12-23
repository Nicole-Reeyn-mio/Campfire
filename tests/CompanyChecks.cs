using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Obj=System.Collections.Generic.Dictionary<string,object>;

namespace Campfire {
  partial class Check {
    const BindingFlags PrivateMember=BindingFlags.NonPublic|BindingFlags.Instance;
    static T PetField<T>(Companion w,string key){return (T)typeof(Companion).GetField(key,PrivateMember).GetValue(w);}
    static void PetSet(Companion w,string key,object value){typeof(Companion).GetField(key,PrivateMember).SetValue(w,value);}
    static void PetInvoke(Companion w,string key,params object[] args){typeof(Companion).GetMethod(key,PrivateMember).Invoke(w,args);}
    static void CompanyLimits(){
      var q=Companionship.Quiet;var c=Companionship.Chatty;
      var p=new Pulse();
      Assert(p.Style==q&&p.Pause==600&&p.Limit==3&&q.Reserve==15,"quiet remains the default policy");
      p.Frequent=true;
      Assert(p.Pause==180&&p.Limit==6,"old faster battle option still works");
      Assert(p.Take(0,true,false,null),"count quiet request");
      p.Style=c;
      Assert(p.Limit==12&&p.Pause==60&&c.Reserve==5&&!p.Take(59.99,true,false,null),"switch does not reset cooldown");
      for(int i=1;i<12;i++)Assert(p.Take(i*60,true,false,null),"chatty attempt "+i);
      Assert(!p.Take(720,true,false,null)&&p.Blocked.Contains("上限"),"cap includes all requests");
      p.Style=q;
      Assert(!p.Take(3599.99,true,false,null)&&p.Limit==6,"lower limit never refills bucket");
      p.Style=c;
      Assert(p.Take(3600,true,false,null)&&!p.Take(3601,true,false,null),"rolling hour boundary");
      Assert(!p.Take(5000,false,false,null)&&!p.Take(5000,true,true,null)&&!p.Take(5000,true,false,"busy"),"no mode overrides permission or silence");
      double now=0;
      var access=new JourneyAccess(()=>true,null,()=>now);
      access.Charge();now=3.5;access.Style=c;
      Assert(access.Delay==500&&access.Count==1,"travel ledger survives switch");
      now=4;
      for(int i=1;i<18;i++){access.Charge();now+=4;}
      Assert(access.Count==18&&RejectSight(()=>access.Open()),"lively travel cap");
      access.Style=q;now=3599;
      Assert(RejectSight(()=>access.Charge()),"switching to quiet preserves the travel cap");
      now=3668;
      Assert(access.Count==0&&access.Delay==0,"old travel charges expire");
      var changed=new Expedition(new PracticeTrail(4,0),access,null);
      WaitForSight(changed.Prepare(CancellationToken.None));access.Style=c;
      Assert(!changed.Current&&RejectSight(()=>WaitForSight(changed.Run(false,true,CancellationToken.None))),
        "an observation cannot authorize a new policy");
      Assert(RejectSight(()=>new TrailQuestion(TrailOptions.Scene(4,1),true,6,TrailIntent.Depart,0,1,c)),"no sixth chatty question");
      Assert(RejectSight(()=>new TrailQuestion(TrailOptions.Scene(4,1),true,4,TrailIntent.Depart,0)),"no fourth quiet question");
      var trip=new Expedition(new PracticeTrail(4,0),access,null);
      WaitForSight(trip.Prepare(CancellationToken.None));WaitForSight(trip.Run(false,true,CancellationToken.None));
      Assert(trip.Steps.Count==5&&trip.Steps[0].Decision.Intent==TrailIntent.Depart&&trip.Steps[1].Decision.Intent==TrailIntent.Depart&&
        trip.Steps[2].Decision.Intent==TrailIntent.Approach&&trip.Steps[3].Decision.Intent==TrailIntent.Approach&&
        trip.Steps[4].Decision.Intent==TrailIntent.Share&&trip.Question.Discovery==1&&trip.Requests==0,"two steps out, two back, one verified discovery");
      Assert(trip.Conversation().Contains("虚构演练")&&trip.Conversation().Contains("模拟旅伴")&&
        !trip.Conversation().Contains(trip.Steps[4].Decision.Line)&&c.LocalAnswer(trip.Conversation(),0).Contains("晚霞"),
        "only a locally composed question can leave a fictional outing");
      foreach(int scene in new[]{0,1,2,3,4}){
        var rehearsal=new Expedition(new PracticeTrail(scene,0),access,null);
        WaitForSight(rehearsal.Prepare(CancellationToken.None));
        bool rejected=RejectSight(()=>WaitForSight(rehearsal.Run(false,false,CancellationToken.None)));
        Assert(rejected==(scene==1||scene==2)&&rehearsal.Steps.Count==1&&rehearsal.Requests==0,"no continuation by default "+scene);
        Assert((rehearsal.Conversation()==null)==rejected,"no follow-up on a failed leg "+scene);
      }
      var inputs=new List<MemoryStream>();
      var replies=new[]{"探路|我想往远处看看。","探路|我想再走两步。","靠近|我想回来。","靠近|我再走近一点。","分享|我刚才看见了人。"};
      var script=new JourneyAccess(()=>true,delegate{
        var log=new MemoryStream();var answer=replies[inputs.Count];inputs.Add(log);
        return JourneyClient(log,answer,94);
      },()=>now+=5){Style=c};
      var longer=new Expedition(new PracticeTrail(4,0),script,null);
      WaitForSight(longer.Prepare(CancellationToken.None));WaitForSight(longer.Run(true,true,CancellationToken.None));
      Assert(longer.Steps.Count==5&&longer.Requests==5&&script.Count==5&&inputs.Count==5,"five synthetic subscription decisions at 6 percent remaining");
      Assert(longer.Conversation().Contains("虚构")&&!longer.Conversation().Contains("模拟旅伴")&&!longer.Conversation().Contains("我刚才"),
        "even a mock live decision on an invented scene stays fictional");
      for(int i=0;i<5;i++){
        var input=JourneyInput(Wire(inputs[i]));
        Assert(input.Contains("结伴畅聊，第 "+(i+1)+" 次")&&input.Contains("虚构")&&!input.Contains("我想")&&
          (i!=4||input.Contains("分享")&&input.Contains("更早")),"explicit scope plus event facts only "+i);
      }
      var quota=new MemoryStream();
      var one=new TrailQuestion(TrailOptions.Scene(4,1),true,1,TrailIntent.Wait,0,0,c);
      using(var client=JourneyClient(quota,replies[0],95)){
        Assert(RejectSight(()=>WaitForSight(client.Decide(one,()=>true,()=>System.Threading.Tasks.Task.FromResult(0),
          ()=>{throw new Exception("charged");})))&&client.Reserve==5&&JourneyInput(Wire(quota))==null,"chatty travel still reserves five percent");
      }
    }
    static void CompanyPanel(string path){
      int opens=0;
      var pet=new Companion(path,()=>123d,delegate{opens++;throw new Exception("real connection");});
      pet.ShowInTaskbar=false;new System.Windows.Interop.WindowInteropHelper(pet).EnsureHandle();
      var root=(Grid)pet.Content;
      var input=(TextBox)root.FindName("Input");
      var line=(TextBlock)root.FindName("Line");
      Func<string,Button> button=n=>(Button)root.FindName(n);
      Action<string> click=n=>button(n).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      Func<string,MenuItem> menu=n=>PetField<MenuItem>(pet,n);
      var p=PetField<Pulse>(pet,"pulse");
      var gate=PetField<JourneyAccess>(pet,"journeys");
      var window=pet.PrepareCompany();
      Assert(pet.Readiness().Contains("仅统计"),"explain silent local mode without touching the subscription");
      Assert(window.Selected==Companionship.Quiet&&!window.Get<CheckBox>("Battle").IsEnabled&&
        !window.Get<CheckBox>("Wander").IsEnabled&&!window.Wander&&!window.Battle,"startup local, no automatic sends");
      var original=window.Get<TextBlock>("Sample").Text;
      window.Get<RadioButton>("Chatty").IsChecked=true;
      Assert(original!=window.Get<TextBlock>("Sample").Text&&window.Get<TextBlock>("Provider").Text.Contains("不联网")&&opens==0,"local comparison changes immediately");
      DrawPanel((Grid)window.Content,"company",696,532);
      window.Get<Button>("Another").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      Assert(window.Get<TextBlock>("Sample").Text.Contains("喵")&&p.Style==Companionship.Quiet,"preview has no side effects");
      window.Close();
      Assert(!p.Style.Lively,"cancel leaves pet unchanged");
      PetInvoke(pet,"Edit",false);input.Text="LOCAL_DRAFT";
      window=pet.PrepareCompany();window.Get<RadioButton>("Chatty").IsChecked=true;
      pet.ApplyCompany(window);window.Close();
      Assert(p.Style.Lively&&gate.Style==p.Style&&!PetField<bool>(pet,"live")&&input.Text=="LOCAL_DRAFT"&&
        !button("Topic").IsEnabled&&button("Company").Content.ToString()==p.Style.Name,"switching keeps draft and offline state");
      click("Topic");Assert(input.Text=="LOCAL_DRAFT","never overwrite a draft");
      input.Clear();click("Topic");
      Assert(input.Text==p.Style.Topic(0)&&opens==0&&button("Send").Content.ToString()=="试玩","an invitation is an editable draft");
      click("Send");
      Assert(line.Text.Contains("水声")&&input.Text==""&&opens==0,"local topic and response fit each other");
      click("Topic");click("Send");
      Assert(line.Text.Contains("汤要凉了"),"second invitation has its own answer");
      PaintPet(root,"company-chat");
      PetInvoke(pet,"ShowText","要是真分开走，咱俩先约好在哪儿会合。",true,false);
      var outing=new JourneyWindow(gate,null,null,null,0);
      var layout=(Grid)outing.Content;
      ((ComboBox)layout.FindName("Scene")).SelectedIndex=4;
      ((Button)layout.FindName("Go")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));WaitForSight(outing.Current);
      var discuss=(Button)layout.FindName("Discuss");
      Assert(discuss.IsEnabled&&discuss.Visibility==Visibility.Visible,"completed chatty journey offers a follow-up");
      input.Text="ANOTHER_DRAFT";
      discuss.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      Assert(outing.Conversation==null&&input.Text=="ANOTHER_DRAFT","recheck current draft before preparing the follow-up");
      input.Clear();discuss.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      pet.DiscussTrip(outing.Conversation);
      Assert(input.Text.Contains("虚构")&&input.Text.Contains("探路")&&opens==0,"return an editable, unsent local draft");
      PaintPet(root,"company-discuss");
      click("Send");Assert(line.Text.Contains("晚霞")&&input.Text==""&&opens==0,"offline trip chat uses the local preview");
      PetInvoke(pet,"ShowText",new string('长',115),true,false);input.Text=new string('文',235);
      PaintPet(root,"company-scroll");
      var bubble=(Grid)root.FindName("Bubble");
      Assert(((ScrollViewer)root.FindName("Scroll")).ScrollableHeight>0&&bubble.TranslatePoint(new Point(0,0),root).Y>=0&&
        button("Send").TranslatePoint(new Point(0,30),root).Y<root.Height-12,"long replies and drafts fit on the pet");
      input.Clear();
      PetSet(pet,"live",true);PetSet(pet,"journalText","MOCK_NOTE");
      menu("speak").IsChecked=menu("shareStats").IsChecked=menu("mute").IsChecked=menu("exitOnly").IsChecked=true;
      Assert(pet.Readiness().Contains("已静音"),"readiness explains mute");
      var server=new Astra();PetSet(pet,"server",server);
      window=pet.PrepareCompany();
      Assert(window.Battle&&window.Get<TextBlock>("Privacy").Text.Contains("统计")&&window.Get<TextBlock>("Gate").Text.Contains("静音"),
        "existing permissions shown");
      window.Get<RadioButton>("Quiet").IsChecked=true;
      Assert(!window.Battle&&!window.Wander&&!window.Get<CheckBox>("Wander").IsEnabled,"changing rate drops automatic permissions");
      pet.ApplyCompany(window);window.Close();
      Assert(menu("mute").IsChecked&&menu("exitOnly").IsChecked&&!menu("speak").IsChecked&&!menu("shareStats").IsChecked&&
        PetField<Astra>(pet,"server")==server&&PetField<string>(pet,"journalText")=="MOCK_NOTE"&&opens==0,
        "switch preserves current conversation, silence and exit-only filter");
      menu("mute").IsChecked=false;
      Assert(pet.Readiness().Contains("未开启"),"ready status makes opt-in visible");
      window=pet.PrepareCompany();
      window.Get<RadioButton>("Chatty").IsChecked=true;
      window.Get<CheckBox>("Battle").IsChecked=true;window.Get<CheckBox>("Wander").IsChecked=true;
      window.Get<CheckBox>("Wander").RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
      Assert(window.Wander&&window.Battle&&window.Get<Button>("Apply").Content.ToString().Contains("同意")&&opens==0,
        "two explicit independent consents");
      DrawPanel((Grid)window.Content,"company-subscription",696,532);
      pet.ApplyCompany(window);window.Close();
      Assert(menu("speak").IsChecked&&menu("wander").IsChecked&&!menu("shareStats").IsChecked&&menu("keepReserve").Header.ToString().Contains("5%"),
        "both settings applied without using a client");
      Assert(pet.Readiness().Contains("收起气泡")&&p.Stats(123).Contains("尝试 0/12"),"readiness explains bubble hold without taking a slot");
      PetInvoke(pet,"DisplayAside","我们定个暗号吧。",false);PetInvoke(pet,"Edit",false);
      Assert(button("Topic").Content.ToString()=="接这句"&&input.Text=="","no implicit forwarding of a separate turn");
      click("Topic");Assert(input.Text=="接着你那句「我们定个暗号吧。」，"&&opens==0&&!input.Text.Contains("MOCK_NOTE"),"quote only the visible reply");
      input.Clear();PetInvoke(pet,"DisplayAside",new string('甲',103)+"🐈"+new string('乙',100),true);
      PetInvoke(pet,"Edit",false);click("Topic");
      Assert(input.Text.Length<130&&input.Text.Contains("…")&&!input.Text.Contains("乙")&&!Char.IsSurrogate(input.Text[108]),"bounded quote respects surrogate pairs");
      input.Clear();PetInvoke(pet,"ShowText","OTHER_LOCAL",true,false);click("Topic");
      Assert(!input.Text.Contains("甲")&&!input.Text.Contains("OTHER_LOCAL"),"no stale aside or local text in draft");
      PetInvoke(pet,"Disconnect");pet.Close();
      Assert(!menu("wander").IsChecked&&!menu("speak").IsChecked&&opens==0,"disconnect revokes both");
      var panel=new JourneyWindow(new JourneyAccess(()=>true){Style=Companionship.Chatty},null,null,null,0);
      root=(Grid)panel.Content;
      ((ComboBox)root.FindName("Scene")).SelectedIndex=4;
      click("Go");WaitForSight(panel.Current);
      DrawPanel(root,"company-journey",760,612);
      Assert(((StackPanel)root.FindName("Steps")).Children.Count==5&&((ScrollViewer)root.FindName("JourneyScroll")).ScrollableHeight>0,
        "longer timeline scrolls");
      ((RadioButton)root.FindName("Online")).IsChecked=true;
      var again=(CheckBox)root.FindName("Continue");
      Assert(again.IsChecked==false&&button("Go").Content.ToString().Contains("一次"),"actual journey still defaults to one");
      again.IsChecked=true;
      var privacy=((TextBlock)root.FindName("Privacy")).Text;
      Assert(again.Content.ToString().Contains("5 次")&&button("Go").Content.ToString().Contains("5 次")&&
        privacy.Contains("18 次")&&privacy.Contains("4 秒")&&privacy.Contains("5%"),"current prices and limits before consent");
      DrawPanel(root,"company-journey-preview",760,612);
      panel.Close();
    }
    static void CompanyChat(){
      foreach(int used in new[]{10,85,94,95,99}){
        using(var log=new MemoryStream())
        using(var a=new Astra()){
          a.AttachTestStreams(new ScriptReader(-1,delegate{},used),new StreamWriter(log,new UTF8Encoding(false)){AutoFlush=true});
          a.Check().GetAwaiter().GetResult();
          a.Reserve=Companionship.Chatty.Reserve;
          bool rejected=RejectSight(()=>WaitForSight(a.Converse("MOCK_OPEN","MOCK_SELECTED",null,Companionship.Chatty)));
          Assert(rejected==(used>=95)&&a.Turns==(rejected?0:1),"manual chat reserve "+used);
          if(rejected){Assert(JourneyInput(Wire(log))==null,"no turn after budget hold");continue;}
          a.Reserve=Companionship.Quiet.Reserve;
          rejected=RejectSight(()=>WaitForSight(a.Converse("MOCK_END","MOCK_SELECTED",null,Companionship.Quiet)));
          var sent=Wire(log);
          Assert(JourneyInput(sent).StartsWith("【本轮陪伴模式·结伴畅聊】\n")&&sent.Split(new[]{"thread/start"},StringSplitOptions.None).Length==2&&
            sent.Split(new[]{"MOCK_SELECTED"},StringSplitOptions.None).Length==2&&sent.Contains("MOCK_OPEN")&&
            rejected==(used>=85)&&sent.Contains("【本轮陪伴模式·轻声陪伴】")==!rejected,
            "switch on the same ephemeral thread without duplicating a note "+used);
        }
      }
    }
    static string RestPacket(string nonce="",string id="90000",bool free=true,string scope="867-1"){
      return js.Serialize(new{version=2,status="ok",session=scope,serial=3,fighting=false,perspective=1,roam=1,
        party=new[]{new{hp=9,max=10,slot=1,phase=free?"free":"forced"}},roamAck=nonce,rest=id});
    }
    static void WanderFiles(string path){
      var marker=Path.Combine(Path.GetDirectoryName(path),"read-roam.txt");
      var watch=new WanderWatch(path);
      const long utc=1760000000;
      Func<string,Party> read=packet=>{File.WriteAllText(path,packet);return Party.Read(path);};
      var blank=read(RestPacket());
      Assert(blank.SupportsRoam&&blank.Free&&!watch.Observe(blank,utc)&&File.Exists(marker),"lease created only in an eligible scene");
      var token=File.ReadAllText(marker).Split(':')[1];
      Assert(File.ReadAllText(marker)==utc+":"+token+":867-1:3"&&token.Length==32,"lease contains only scope, time, nonce");
      var second=new WanderWatch(path);
      Assert(!second.Observe(blank,utc+2)&&File.ReadAllText(marker).Contains(token),"do not overwrite another running pet's request");
      second.Clear();Assert(File.ReadAllText(marker).Contains(token),"do not clear someone else's marker");
      foreach(string invalid in new[]{"","0","-1","9.4"," 1","00000x","8888888888888888888","9\n","9:3","四"}){
        var bad=read(RestPacket(token,invalid));
        Assert(bad.Key!=null&&!watch.Observe(bad,utc+1),"invalid alert has no effect on party or chat");
      }
      Assert(!watch.Observe(read(RestPacket(new string('a',32))),utc+1),"wrong lease rejected");
      var hit=read(RestPacket(token));
      Assert(watch.Observe(hit,utc+2)&&watch.Current(hit,hit)&&!hit.Summary.Contains(token)&&!hit.Summary.Contains("90000"),
        "eligible event and private counters");
      Assert(!watch.Observe(hit,utc+3)&&!watch.Observe(read(RestPacket(token,"89999")),utc+4),"no duplicate or out-of-order opportunity");
      var fresh=read(RestPacket(token,"90001"));
      Assert(!watch.Current(hit,fresh)&&watch.Observe(fresh,utc+5),"different event invalidates earlier cue");
      Assert(!watch.Observe(fresh,utc+11)&&File.ReadAllText(marker).Split(':')[1]!=token&&!watch.Current(hit,hit),
        "missed desktop heartbeat rotates the nonce");
      Assert(!watch.Observe(read(RestPacket(token,"90001",false)),utc+12)&&File.ReadAllText(marker)=="","turn-based play cancels observation");
      Assert(!watch.Observe(read(RestPacket(token,"90002",true,"text")),utc+13)&&File.ReadAllText(marker)=="","unrecognised observation scope");
      File.WriteAllText(marker,"FOREIGN");
      Assert(!watch.Observe(blank,utc+14)&&File.ReadAllText(marker)=="FOREIGN","unexpected marker not replaced");
      File.WriteAllText(marker,utc+":"+token+":867-1:3");
      Assert(!watch.Observe(blank,utc+15)&&!File.ReadAllText(marker).Contains(token),"expired lease can restart");
      var ticket=File.ReadAllText(marker).Split(':')[1];
      var fixture=Environment.GetEnvironmentVariable("CAMPFIRE_TEST_ROAM");
      if(!String.IsNullOrEmpty(fixture)){
        var data=(Obj)js.DeserializeObject(fixture);
        data["roamAck"]=ticket;
        var actual=read(js.Serialize(data));
        Assert(actual.Rest!=null&&actual.Session=="867-1"&&watch.Observe(actual,utc+16)&&!watch.Observe(actual,utc+17),"Lua pause reaches desktop exactly once");
      }
      watch.Clear();
      Assert(File.ReadAllText(marker)==""&&!watch.Current(hit,hit),"clear detaches lease");
      File.Delete(marker);
    }
    static void WanderPanel(string path){
      var file=Path.Combine(Path.GetDirectoryName(path),"read-roam.txt");
      foreach(string scenario in new[]{"local","optout","quiet","combatOnly","draft","normal","muted","late","invalid","budget","before","disconnect","reload"}){
        File.WriteAllText(path,RestPacket());
        double now=1000;
        int attempts=0;
        Action during=delegate{};
        using(var log=new MemoryStream()){
          Func<Astra> create=delegate{
            attempts++;
            var client=new Astra();
            client.AttachTestStreams(new ScriptReader(scenario=="before"?6:8,()=>during(),scenario=="budget"?95:94),
              new StreamWriter(log,new UTF8Encoding(false)){AutoFlush=true});
            client.Check().GetAwaiter().GetResult();
            return client;
          };
          var pet=new Companion(path,()=>now,create);
          try{
            PetField<DispatcherTimer>(pet,"observer").Stop();
            var root=(Grid)pet.Content;
            var input=(TextBox)root.FindName("Input");
            var line=(TextBlock)root.FindName("Line");var old=line.Text;
            ((Grid)root.FindName("Bubble")).Visibility=Visibility.Collapsed;
            Func<string,MenuItem> menu=k=>PetField<MenuItem>(pet,k);
            PetSet(pet,"live",scenario!="local");
            PetSet(pet,"journalText","OFFLINE_NOTE");
            var cw=pet.PrepareCompany();
            if(scenario!="quiet")cw.Get<RadioButton>("Chatty").IsChecked=true;
            cw.Get<CheckBox>("Battle").IsChecked=scenario=="combatOnly";
            cw.Get<CheckBox>("Wander").IsChecked=scenario!="optout"&&scenario!="combatOnly";
            pet.ApplyCompany(cw);cw.Close();
            menu("mute").IsChecked=scenario=="muted";
            if(scenario=="draft")input.Text="MOCK_DRAFT";
            Action pump=delegate{now+=2;PetInvoke(pet,"Observe");};
            pump();
            if(scenario=="local"||scenario=="quiet"||scenario=="optout"||scenario=="muted"||scenario=="draft"||scenario=="combatOnly"){
              Assert(!File.Exists(file)&&log.Length==0&&attempts==0,"no monitoring or connection "+scenario);continue;
            }
            var nonce=File.ReadAllText(file).Split(':')[1];
            File.WriteAllText(path,RestPacket(nonce));
            during=delegate{
              if(scenario=="late"||scenario=="before")input.Text="MOCK_DRAFT";
              if(scenario=="invalid")File.WriteAllText(path,RestPacket(nonce,"98000"));
              if(scenario=="reload")File.WriteAllText(path,RestPacket(nonce,"90000",true,"867-2"));
              if(scenario=="disconnect")PetInvoke(pet,"Disconnect");
            };
            pump();
            string wire=Wire(log);string ask=JourneyInput(wire);
            Assert(attempts==1&&!wire.Contains("OFFLINE_NOTE")&&!wire.Contains(nonce)&&!wire.Contains("MOCK_DRAFT")&&
              !wire.Contains("867-1")&&!wire.Contains("90000")&&!wire.Contains("9/10"),"anonymous pause only "+scenario);
            bool canceled=scenario=="budget"||scenario=="before";
            Assert(canceled?ask==null:ask.StartsWith("【本轮陪伴模式·结伴畅聊】")&&ask.Contains("停步")&&ask.Length<160,"pre-send guard and bounded cue "+scenario);
            if(scenario=="normal"){
              Assert(line.Text=="好的，走！"&&menu("replay").Header.ToString().Contains("探索")&&
                PetField<Pulse>(pet,"pulse").Stats(now).Contains("尝试 1/12"),"one new cue reaches pet");
              PetInvoke(pet,"Edit",false);
              PaintPet(root,"company-reply");
              Assert(((Button)root.FindName("Topic")).Content.ToString()=="接这句","manual reply available");
              PetInvoke(pet,"Fold");now+=31;pump();
              Assert(pet.Readiness().Contains("冷却"),"explain rolling cooldown after hiding");
              Assert(attempts==1,"the same cue does not replay");
              File.WriteAllText(path,RestPacket(nonce,"97000"));
              now+=61;pump();
              Assert(pet.Readiness().Contains("探索间隔"),"explain exploration interval");
              Assert(attempts==1&&menu("wanderStatus").Header.ToString().Contains("3 分钟"),"longer exploration pause spacing");
            }else{
              Assert(line.Text==old,"no stale or blocked text "+scenario);
              if(scenario=="late")Assert(input.Text=="MOCK_DRAFT"&&((Button)root.FindName("AsideBadge")).Visibility==Visibility.Visible,
                "a late reply does not clobber the draft");
            }
          }finally{
            pet.Close();
            if(File.Exists(file)){Assert(File.ReadAllText(file)=="","closing releases lease "+scenario);File.Delete(file);}
          }
        }
      }
    }
    static void CompanyTests(string original){
      var dir=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(original)),"companion-"+Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(dir);
      var path=Path.Combine(dir,"state.json");
      try{
        CompanyLimits();CompanyPanel(path);CompanyChat();WanderFiles(path);WanderPanel(path);
      }finally{
        File.Delete(path);File.Delete(Path.Combine(dir,"read-roam.txt"));Directory.Delete(dir);
      }
    }
  }
}
