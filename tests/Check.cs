using System;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Reflection;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using System.Threading.Tasks;
using Obj = System.Collections.Generic.Dictionary<string,object>;

namespace Campfire {
  class Check {
    static int pass;
    static JavaScriptSerializer js=new JavaScriptSerializer();
    static void Assert(bool ok,string context){
      if(!ok) throw new Exception("Failed: "+context);
      pass++; Console.WriteLine("PASS  "+context);
    }
    static string Event(string method,object body){
      return js.Serialize(new {method=method,@params=body});
    }
    static string Response(int id,object result){return js.Serialize(new {id=id,result=result});}
    static string Budget(int id,int used){
      return Response(id,new {ordinaryUsageAllowed=true,rateLimitsByLimitId=new{codex=new {
        primary=new{usedPercent=12,windowDurationMins=300},
        secondary=new{usedPercent=used,windowDurationMins=10080} }}});
    }
    static string[] Mock(int used,string account,string model){
      return new string[]{
        Response(1,new{}),
        Response(2,new{account=new{type=account}}),
        Response(3,new {data=new[]{new {model=model}}}),
        Response(4,new{account=new{type=account}}),
        Budget(5,used),
        Response(6,new {thread=new {id="test"},model=model,modelProvider="openai",approvalPolicy="never",sandbox=new{type="readOnly"}}),
        Response(7,new {turn=new {id="one"}}),
        Event("item/completed",new {threadId="another",turnId="one",item=new {type="agentMessage",text="other thread"}}),
        Event("item/completed",new {threadId="test",turnId="one",item=new {type="agentMessage",text="好的，走！",phase="final_answer"}}),
        Event("thread/tokenUsage/updated",new{threadId="test",turnId="one",tokenUsage=new{total=new {inputTokens=213,cachedInputTokens=80,outputTokens=57,reasoningOutputTokens=10}}}),
        Event("turn/completed",new{threadId="test",turn=new{id="one",status="completed"}}),
        Response(8,new{account=new{type=account}}), Budget(9,used),
        Response(10,new{turn=new{id="two"}}),
        Event("item/completed",new {threadId="test",turnId="two",item=new {type="agentMessage",text="我带了火把。"}}),
        Event("turn/completed",new {threadId="test",turn=new{id="two",status="completed"}})
      };
    }
    static string Simulate(string[] script,bool expectBlock,string note="",string path=null,string party=null,Func<bool> allow=null){
      var enc=new UTF8Encoding(false);
      using(var src=new MemoryStream(enc.GetBytes(String.Join("\n",script)+"\n")))
      using(var log=new MemoryStream())
      using(var reader=new StreamReader(src,enc))
      using(var writer=new StreamWriter(log,enc){AutoFlush=true})
      using(var a=new Astra()){
        a.AttachTestStreams(reader,writer);
        if(path!=null)a.PartyPath=path;
        try{
          a.Check().GetAwaiter().GetResult();
          var answer=a.Reply("走吗？",note,party,allow).GetAwaiter().GetResult();
          Assert(!expectBlock,"expected to allow the turn");
          Assert(answer=="好的，走！","read only a final answer for the current turn");
          Assert(a.Usage.Contains("213")&&a.Usage.Contains("57"),"use actual token fields");
          Assert(a.Reply("带火把了没？",note).GetAwaiter().GetResult()=="我带了火把。"&&a.Turns==2,"second reply in same thread");
        } catch (Notice e){if(!expectBlock) throw;Console.WriteLine("blocked: "+e.Message);}
        return enc.GetString(log.ToArray());
      }
    }
    static void Protocol(){
      Assert(!Simulate(Mock(7,"chatgpt",Astra.Model),true,"",null,null,()=>false).Contains("turn/start"),"cancel stale aside before generation");
      string log=Simulate(Mock(84,"chatgpt",Astra.Model),false);
      Assert(log.Split(new string[]{"thread/start"},StringSplitOptions.None).Length==2,"thread is reused");
      Assert(log.Contains("\"model\":\"gpt-6.3-astra\"")&&log.Contains("\"sandbox\":\"read-only\"")&&log.Contains("\"ephemeral\":true"),"model, sandbox and ephemeral session");
      Assert(!log.Contains("我们走吧")&&log.Contains("走吗？"),"text entered by user is present");
      Assert(!Simulate(Mock(85,"chatgpt",Astra.Model),true).Contains("turn/start"),"weekly reserve before generation");
      Assert(!Simulate(Mock(0,"apiKey",Astra.Model),true).Contains("turn/start"),"refuses API key");
      Assert(!Simulate(Mock(0,"chatgpt","unavailable"),true).Contains("turn/start"),"no model fallback");
      var m=Mock(0,"chatgpt",Astra.Model);m[4]=Response(5,new{ordinaryUsageAllowed=false});
      Assert(!Simulate(m,true).Contains("turn/start"),"blocks on ordinary usage restriction");
      m[4]=Response(5,new{rateLimits=new {primary=new{usedPercent=92,windowDurationMins=300}}});
      Assert(!Simulate(m,true).Contains("turn/start"),"5-hour reserve before generation");
      m[4]=Response(5,new{rateLimits=new {}});
      Assert(!Simulate(m,true).Contains("turn/start"),"blocks on missing usage");
      m=Mock(0,"chatgpt",Astra.Model);m[5]=Response(6,new{thread=new{id="test"},model="another"});
      Assert(!Simulate(m,true).Contains("turn/start"),"blocks mismatched model");
      var error=js.Serialize(new{id=5,error=new{code=-32603}});
      var again=js.Serialize(new{id=6,error=new{code=-32603}});
      m=Mock(0,"chatgpt",Astra.Model);m[4]=error;m[5]=again;
      string denied=Simulate(m,true,"private");
      Assert(denied.Split(new[]{"account/rateLimits/read"},StringSplitOptions.None).Length==3 &&
          !denied.Contains("turn/start")&&!denied.Contains("private"),"quota query retries only once, no message");
      m[5]=Budget(6,90);
      Assert(!Simulate(m,true).Contains("turn/start"),"quota guard still applied after retry");
      m=Mock(0,"chatgpt",Astra.Model);
      m[6]=js.Serialize(new{id=7,error=new{code=-32603}});
      Assert(Simulate(m,true).Split(new[]{"turn/start"},StringSplitOptions.None).Length==2,"never retry generation");
    }
    static void BubbleTest(){
      Assert(Signals.Send("")==3 && Signals.Send(new String('啊',121))==3,"rejects empty and oversized notices");
      string received=null;
      using(var bell=new System.Threading.ManualResetEvent(false))
      using(var listen=new Signals(delegate(string s){received=s;bell.Set();})){
        var start=new System.Diagnostics.ProcessStartInfo(Path.GetFullPath("Campfire.exe"),"--bubble \"屋顶有一条路，跟我来！\""){UseShellExecute=false,CreateNoWindow=true,WindowStyle=System.Diagnostics.ProcessWindowStyle.Hidden};
        using(var p=System.Diagnostics.Process.Start(start)){
          Assert(p.WaitForExit(5000)&&p.ExitCode==0,"compiled pet sent test bubble");
          Assert(bell.WaitOne(3000)&&received=="屋顶有一条路，跟我来！","local bubble received intact");
        }
      }
      Assert(Signals.Send("test")==2,"no receiver after exit");
    }
    static void JournalTests(){
      var dir=Path.Combine(Path.GetTempPath(),"Campfire-check-"+Guid.NewGuid().ToString("N"));
      var journal=new Journal(dir);
      const string note="测试暗号「林间萤火」";
      try {
        Assert(journal.Read()==""&&!Directory.Exists(dir),"no journal written on read");
        journal.Save("上次约在桥头见。");
        Assert(new Journal(dir).Read()=="上次约在桥头见。","note survives a fresh reader");
        journal.Save(note);
        Assert(new Journal(dir).Read()==note&&Directory.GetFiles(dir).Length==1,"edit replaces the previous note");
        bool rejected=false;
        try {journal.Save(new string('记',Journal.Limit+1));}catch(ArgumentException){rejected=true;}
        Assert(rejected&&journal.Read()==note,"oversize rejected without data loss");
        var flags=BindingFlags.NonPublic|BindingFlags.Instance;
        var field=typeof(JournalWindow).GetField("share",flags);
        var local=new JournalWindow(journal,false,"",false);
        Assert(!((CheckBox)field.GetValue(local)).IsEnabled,"no sharing in local mode");
        local.Close();
        var live=new JournalWindow(journal,true,"",false);
        var box=(CheckBox)field.GetValue(live);
        Assert(box.IsEnabled&&box.IsChecked==false,"new connection defaults to private");
        box.IsChecked=true;
        ((TextBox)typeof(JournalWindow).GetField("note",flags).GetValue(live)).Clear();
        Assert(!box.IsEnabled&&box.IsChecked==false,"clearing also cancels sharing");
        live.Close();
        string privateLog=Simulate(Mock(7,"chatgpt",Astra.Model),false);
        Assert(!privateLog.Contains(note)&&!privateLog.Contains("旅伴便笺"),"no attachment by default");
        string shared=Simulate(Mock(7,"chatgpt",Astra.Model),false,journal.Read());
        string[] messages=shared.Split(new[]{"\"method\":\"turn/start\""},StringSplitOptions.None);
        Assert(messages.Length==3&&!messages[0].Contains(note)&&messages[1].Contains(note)&&!messages[2].Contains(note),"note only on first user turn, never in setup");
        Assert(!Simulate(Mock(89,"chatgpt",Astra.Model),true,journal.Read()).Contains(note),"no note when quota blocks");
        journal.Save("");
        Assert(!File.Exists(Path.Combine(dir,"journal.txt"))&&new Journal(dir).Read()=="","deletion survives reopen");
      } finally {
        if(Directory.Exists(dir)){
          File.Delete(Path.Combine(dir,"journal.txt"));
          Directory.Delete(dir,false);
        }
      }
    }
    static void PartyTests(){
      string path=Path.GetFullPath("mock-party-"+Guid.NewGuid().ToString("N")+".json");
      var data=js.Serialize(new {version=1,status="ok",party=new[]{
        new {hp=7,max=11,phase="active",name="SHOULD_NOT_LEAK"},
        new {hp=0,max=15,phase="waiting",name="SHOULD_NOT_LEAK"}}});
      try{
        Assert(Party.Read(path).Summary==null,"uninstalled observer");
        File.WriteAllText(path,data);
        string summary=Party.Read(path).Summary;
        Assert(summary!=null&&summary.Contains("7/11")&&summary.Contains("0/15")&&summary.Contains("正在行动")&&summary.Contains("等待回合")&&!summary.Contains("LEAK"),"allowlisted party fields");
        var mock=Mock(1,"chatgpt",Astra.Model);
        Assert(!Simulate(mock,false,"",path).Contains("7/11"),"no implicit game context");
        var turns=Simulate(mock,false,"",path,summary).Split(new[]{"\"method\":\"turn/start\""},StringSplitOptions.None);
        Assert(turns.Length==3&&!turns[0].Contains("7/11")&&turns[1].Contains("7/11")&&!turns[2].Contains("7/11"),"one confirmed user turn only");
        File.WriteAllText(path,data.Replace("\"hp\":7","\"hp\":10"));
        Assert(!Simulate(mock,true,"",path,summary).Contains("turn/start"),"changed preview blocks send");
        File.WriteAllText(path,data);
        File.SetLastWriteTimeUtc(path,DateTime.UtcNow.AddSeconds(-8));
        Assert(Party.Read(path).Display.Contains("失效")&&!Simulate(mock,true,"",path,summary).Contains("turn/start"),"stale party cleared and blocked");
        File.SetLastWriteTimeUtc(path,DateTime.UtcNow.AddMinutes(1));
        Assert(Party.Read(path).Summary==null,"future timestamp");
        foreach(var s in new[]{data.Replace("active","invalid"),data.Replace("\"hp\":7","\"hp\":12"),
          data.Replace("\"version\":1","\"version\":3"),data.Replace("\"ok\"","\"partial\""),
          "{",new string('a',8193),"{\"version\":1,\"status\":\"loading\"}"}){
          File.WriteAllText(path,s);Assert(Party.Read(path).Summary==null,"invalid or incomplete party blocked");
        }
        File.WriteAllText(path,data);
        Assert(Party.Read(path).Summary==summary,"recovered after reload");
        var v2=data.Replace("\"version\":1","\"version\":2");
        File.WriteAllText(path,v2);
        Assert(Party.Read(path).Summary==null,"v2 requires explicit member numbers");
        v2=v2.Replace("\"hp\":7","\"slot\":4,\"hp\":7").Replace("\"hp\":0","\"slot\":2,\"hp\":0");
        File.WriteAllText(path,v2);
        var display=Party.Read(path).Summary;
        Assert(display.StartsWith("队员2   0/15")&&display.Contains("队员4   7/11")&&!display.Contains("主角"),"stable numbered party, sorted by identity");
        File.WriteAllText(path,v2.Replace("\"slot\":4","\"slot\":2"));
        Assert(Party.Read(path).Summary==null,"reject duplicated member numbers");
      }finally{File.Delete(path);}
    }
    static void NativeLogTests(){
      string dir=Path.GetFullPath("native-"+Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(dir);
      string request=Path.Combine(dir,"read-log.txt"),reply=Path.Combine(dir,"game-log.json");
      try{
        var task=GameLog.Capture(dir);
        var fields=File.ReadAllText(request).Split(':');
        Assert(fields.Length==2&&fields[1].Length==32,"one-shot game log request");
        var ticket=fields[1];
        string raw=js.Serialize(new{ticket=ticket,version=1,status="ok",skipped=1,clipped=true,
          lines=new[]{"测试角色造成 7 点伤害","下一行\n测试"},secret="NEVER_DISPLAY"});
        Assert(GameLog.Decode(raw,"unrelated")==null,"ignore previous UI capture");
        File.WriteAllText(reply,raw);
        var result=task.GetAwaiter().GetResult();
        Assert(result.Success&&result.Caption.Contains("跳过 1")&&result.Caption.Contains("已截取")&&
          result.Body.Contains("下一行 测试")&&!result.Body.Contains("NEVER_DISPLAY"),"plain UI text only");
        Assert(!File.Exists(request)&&!File.Exists(reply),"remove consumed snapshot and marker");
        foreach(string status in new[]{"missing","empty","unavailable"}){
          Assert(!GameLog.Decode(js.Serialize(new{ticket=ticket,version=1,status=status}),ticket).Success,"report UI "+status);
        }
        bool blocked=false;
        try{GameLog.Decode(raw.Replace("测试角色",new string('x',1801)),ticket);}
        catch(InvalidDataException){blocked=true;}
        Assert(blocked,"limit native log text");
      }finally{
        File.Delete(request);File.Delete(reply);Directory.Delete(dir,false);
      }
    }
    static void BattleTests(){
      string file=Path.GetFullPath("mock-battle-"+Guid.NewGuid().ToString("N")+".json");
      var events=new object[]{
        new {t=0,kind="begin"},new {t=0,kind="member",slot=1,a=9,b=12},
        new {t=0,kind="round",a=1},new {t=0,kind="turn",slot=1},
        new {t=0,kind="hp",slot=1,a=9,b=4},new {t=0,kind="hp",slot=1,a=4,b=9},
        new {t=1,kind="done",slot=1},new {t=2,kind="seen",slot=2},
        new {t=3,kind="idle",slot=2},new {t=65,kind="end"}
      };
      string data=js.Serialize(new {version=1,closed=true,trimmed=false,limited=false,events=events,note="NEVER_DISPLAY"});
      try{
        Assert(!BattleLog.Read(file).Valid,"empty history before first battle");
        File.WriteAllText(file,data);
        File.SetLastWriteTimeUtc(file,DateTime.UtcNow.AddDays(-1));
        var log=BattleLog.Read(file);
        Assert(log.Valid&&log.Caption.Contains("已脱战")&&log.Body.Contains("01:05")&&!log.Body.Contains("NEVER_DISPLAY"),"read historical events without live timer or raw fields");
        Assert(log.Body.Contains("9 → 4  (-5)")&&log.Body.Contains("4 → 9  (+5)")&&log.Body.Contains("第 1 轮"),"same-second HP changes preserved");
        Assert(log.Body.Contains("回合开始")&&log.Body.Contains("回合结束")&&log.Body.Contains("采样"),"distinguish sampled and observed events");
        var window=new BattleWindow(file);
        var field=typeof(BattleWindow).GetField("body",BindingFlags.NonPublic|BindingFlags.Instance);
        var view=(TextBox)field.GetValue(window);
        var panel=(DockPanel)window.Content;
        panel.Measure(new Size(430,462));panel.Arrange(new Rect(0,0,430,462));panel.UpdateLayout();
        Assert(view.IsReadOnly&&view.Text.Contains("队员2")&&view.ActualHeight>150,"read-only battle window initialized");
        File.WriteAllText(file,data.Replace("\"end\"","\"interrupted\"").Replace("\"trimmed\":false","\"trimmed\":true"));
        typeof(BattleWindow).GetMethod("Reload",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(window,null);
        Assert(view.Text.Contains("中断")&&view.Text.Contains("200"),"reload and truncation are visible");
        var detail=js.Serialize(new{version=2,closed=true,trimmed=false,limited=false,
          actors=new object[]{new{n=1,label="测试角色"},new{n=10002,label="甲"},new{n=10003,label="甲"}},
          events=new object[]{
            new{t=0,kind="begin"},new{t=0,kind="member",slot=1,a=9,b=12},
            new{t=0,kind="aim",src=1,dst=10002,link=3,label="火焰"},
            new{t=0,kind="cast",src=1,label="火焰",link=3},
            new{t=0,kind="attack",src=1,dst=10002,link=3,a=5,label="Fire"},
            new{t=0,kind="miss",src=1,dst=10002,link=3},
            new{t=0,kind="status",src=1,dst=10002,link=3,label="灼烧"},
            new{t=1,kind="attack",src=10003,owner=10002,dst=1,a=0},
            new{t=1,kind="down",src=1},new{t=1,kind="up",src=1},
            new{t=1,kind="use",src=1,label="药水"},new{t=1,kind="fail",src=1},
            new{t=2,kind="death",src=10002},new{t=2,kind="status",label="  "},new{t=2,kind="round",a=2},
            new{t=2,kind="up",src=1,edge="after",delay=4},new{t=3,kind="end"}
          }});
        File.WriteAllText(file,detail);
        typeof(BattleWindow).GetMethod("Reload",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(window,null);
        Assert(view.Text.Contains("测试角色（队员1）")&&view.Text.Contains("甲（1）")&&view.Text.Contains("甲（2）"),"localized actor names and distinct duplicates");
        Assert(view.Text.Split(new[]{"#3"},StringSplitOptions.None).Length==6&&view.Text.Contains("5 点火焰伤害")&&view.Text.Contains("未命中"),"link spell and results by action number");
        Assert(view.Text.Contains("未记录到动作")&&!view.Text.Contains("未知状态")&&view.Text.Contains("战后 +4 秒")&&view.Text.Contains("解除 1 次"),"empty rounds, blank status and adjacent rescue");
        Assert(view.Text.Contains("整招落空")&&view.Text.Contains("共 5 点")&&view.Text.Contains("零值回调"),"mixed results and positive damage only");
        var feed=new LocalFeed();
        var now=DateTime.UtcNow;
        var sample=BattleLog.Read(file);
        sample.Key="a/1";
        feed.Add("a","a/0",false,now,new[]{"旧","基线"});
        feed.Add("a","a/0",false,now,new[]{"基线","环境互动"});
        feed.Add("a","a/1",true,now,new[]{"环境互动","甲 5 火焰","甲 5 火焰"});
        feed.Add("a","a/1",true,now,new[]{"甲 5 火焰","甲 5 火焰","新"});
        Assert(feed.Render(sample).Split(new[]{"待核"},StringSplitOptions.None).Length==3&&!feed.Render(sample).Contains("旧"),"overlap retains duplicate hits without recount");
        feed.Add("a","a/1",false,now,new[]{"新","救助"});
        feed.Add("a","a/1",false,now.AddSeconds(20),new[]{"救助","探索内容"});
        Assert(feed.Render(sample).Contains("环境互动")&&feed.Render(sample).Contains("救助")&&!feed.Render(sample).Contains("探索内容"),"adjacent native windows");
        feed.Add("b","b/1",true,now,new[]{"新","其他"});
        Assert(!feed.Render(sample).Contains("火焰"),"load clears native data");
        Assert(view.Text.Contains("归属")&&view.Text.Contains("0 点伤害")&&view.Text.Contains("状态「灼烧」"),"owner, zero damage and statuses");
        Assert(view.Text.Contains("解除倒地")&&view.Text.Contains("死亡")&&view.Text.Contains("药水")&&view.Text.Contains("使用「未识别物品」失败"),"item result and life state");
        File.WriteAllText(file,detail.Replace("\"link\":3","\"link\":0"));
        Assert(!BattleLog.Read(file).Valid,"do not join invalid action IDs");
        window.Close();
        foreach(string invalid in new[]{"{",new string('x',131073),data.Replace("\"turn\"","\"prompt\""),
          data.Replace("\"closed\":true","\"closed\":false"),data.Replace("\"t\":65","\"t\":0"),
          data.Replace("\"slot\":1","\"slot\":-1"),data.Replace("\"a\":9","\"a\":-1")}){
          File.WriteAllText(file,invalid);
          Assert(!BattleLog.Read(file).Valid,"reject corrupt battle data");
        }
      }finally{File.Delete(file);}
    }
    static void UI(){
      var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
      JournalTests();
      BattleTests();
      var pulse=new Pulse();
      Assert(!pulse.Observe(0,"s","s/0",false)&&pulse.Observe(2,"s","s/1",true)
        &&!pulse.Observe(4,"s","s/1",true)&&pulse.Observe(6,"s","s/1",false),"transition counts");
      Assert(!pulse.Observe(8,"other","x",true)&&!pulse.Observe(19,"other","x",false)
        &&pulse.Stats(19).Contains("候选 2"),"no replay on reload or disconnect");
      Assert(!pulse.Take(20,false,false,false)&&!pulse.Take(20,true,true,false)&&!pulse.Take(20,true,false,true),"off mute and busy");
      Assert(pulse.Take(20,true,false,false)&&!pulse.Take(619,true,false,false)&&pulse.Take(620,true,false,false)
        &&pulse.Take(1220,true,false,false)&&!pulse.Take(1820,true,false,false)&&pulse.Take(3620,true,false,false),"cooldown and rolling hour");
      pulse.Frequent=true;
      Assert(!pulse.Take(3799,true,false,false)&&pulse.Take(3800,true,false,false)&&pulse.Limit==6,"frequency change preserves history");
      var w=new Companion("no-game-"+Guid.NewGuid().ToString("N")+".json");
      w.ShowActivated=false; w.ShowInTaskbar=false;
      w.Visibility=Visibility.Hidden;
      IntPtr h=new WindowInteropHelper(w).EnsureHandle();
      var root=(Grid)w.Content;
      Action draw=delegate{
        var size=new Size(w.Width,w.Height);
        root.Measure(size); root.Arrange(new Rect(size));root.UpdateLayout();
      };
      draw();
      Assert(w.Topmost&&w.AllowsTransparency&&!w.ShowActivated&&h!=IntPtr.Zero,"hidden WPF native window initialized without activation");
      var b=(Grid)root.FindName("Bubble");
      var editor=(StackPanel)root.FindName("Editor");
      var input=(TextBox)root.FindName("Input");
      var line=(TextBlock)root.FindName("Line");
      var send=(Button)root.FindName("Send");
      Assert(editor.Visibility==Visibility.Collapsed&&b.Visibility==Visibility.Visible&&send.Content.ToString()=="试玩","starts in local preview");
      var click=new RoutedEventArgs(Button.ClickEvent);
      editor.Visibility=Visibility.Visible;
      input.Text="我说晚安";
      send.RaiseEvent(click);
      Assert(line.Text.Contains("添")&&input.Text.Length==0,"local answer");
      string first=line.Text;
      ((Button) root.FindName("Example")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      Assert(line.Text!=first,"next sample bubble");
      input.Text=new string('试',360);line.Text=new string('嘿',260);draw();
      Assert(b.DesiredSize.Height<=root.Height&&send.ActualHeight>0,"long response and input composer fit");
      ((Button)root.FindName("Fold")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      Assert(b.Visibility==Visibility.Collapsed,"can collapse");
      var f=BindingFlags.NonPublic|BindingFlags.Instance;
      Assert(!((MenuItem)typeof(Companion).GetField("sendParty",f).GetValue(w)).IsEnabled,"party sending disabled by default");
      var timer=(System.Windows.Threading.DispatcherTimer)typeof(Companion).GetField("partyTimer",f).GetValue(w);
      Assert(!timer.IsEnabled,"party display closed on launch");
      Assert(!((MenuItem)typeof(Companion).GetField("speak",f).GetValue(w)).IsChecked
        &&typeof(Companion).GetField("feed",f).GetValue(w)==null,"automatic speech and native feed default off");
      typeof(Companion).GetMethod("WatchParty",f).Invoke(w,null);
      Assert(timer.IsEnabled&&b.Visibility==Visibility.Visible&&input.Text.Length==360,"watch without losing draft");
      ((Button)root.FindName("Fold")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      Assert(!timer.IsEnabled&&b.Visibility==Visibility.Collapsed,"fold stops polling");
      Assert(typeof(Companion).GetField("server",f).GetValue(w)==null,"no server in local mode");
      Assert(!((Listen)typeof(Companion).GetField("ear",f).GetValue(w)).Active,"no microphone on launch");
      Assert(Listen.NormalizeNames("伯德之门，阿斯戴伦和隐心")=="博德之门，阿斯代伦和影心","optional game vocabulary");
      var ear=(Listen)typeof(Companion).GetField("ear",f).GetValue(w);
      Assert(!ear.Manual&&!ear.Names&&!ear.CanFinish&&ear.UseLocal==Listen.Installed,"safe initial speech defaults");
      var memory=typeof(Companion).GetField("journalText",f);
      memory.SetValue(w,"测试暗号");
      typeof(Companion).GetMethod("Disconnect",f).Invoke(w,null);
      Assert((string)memory.GetValue(w)=="","disconnect clears consent snapshot");
      w.Close(); app.Shutdown();
    }
    [STAThread] public static int Main(){
      try{ Protocol(); PartyTests(); NativeLogTests(); BubbleTest(); UI(); Console.WriteLine("PASS "+pass+" checks"); return 0; }
      catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
  }
}
