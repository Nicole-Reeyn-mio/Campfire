using System;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Reflection;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using System.Threading.Tasks;
using Obj = System.Collections.Generic.Dictionary<string,object>;

namespace Campfire {
  partial class Check {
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
#if OFFLINE_CHECKS
      bool isolated=false;
      try{using(var a=new Astra())a.Check().GetAwaiter().GetResult();}
      catch(InvalidOperationException){isolated=true;}
      Assert(isolated,"offline binary refuses real Codex connections");
#endif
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
#if OFFLINE_CHECKS
      var tag=(string)typeof(Signals).GetField("Tag",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);
      Assert(tag==@"Local\Campfire_Test_"+Environment.GetEnvironmentVariable("CAMPFIRE_TEST_CHANNEL"),
        "test bubbles use a private channel shared only with the test child");
#endif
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
        int waits=0;
        using(var hold=File.Open(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
          var recovered=Party.ReadFresh(path,delegate(int ms){
            waits++;hold.Dispose();File.WriteAllText(path,data.Replace("\"hp\":7","\"hp\":9"));
          });
          Assert(waits==1&&recovered.Summary.Contains("9/11"),"sharing race reopens the current state, no previous values");
        }
        waits=0;
        using(var hold=File.Open(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
          Assert(Party.ReadFresh(path,ms=>waits++).Summary==null&&waits==3,"persistent lock gives up after three retries");
          var stale=Party.ReadFresh(path,delegate(int ms){hold.Dispose();File.SetLastWriteTimeUtc(path,DateTime.UtcNow.AddMinutes(-1));});
          Assert(stale.Summary==null&&stale.Display.Contains("失效"),"a file released after contention must still be fresh");
        }
        waits=0;File.WriteAllText(path,"{\"version\":2,\"status\":\"loading\"}");
        Assert(Party.ReadFresh(path,ms=>waits++).Key==null&&waits==0,"a load transition must not be retried");
        File.Delete(path);waits=0;
        Assert(Party.ReadFresh(path,ms=>waits++).Summary==null&&waits==1,"a persistently missing file gets only one new open");
        var replacement=Party.ReadFresh(path,ms=>File.WriteAllText(path,data.Replace("\"hp\":7","\"hp\":10")));
        Assert(replacement.Summary.Contains("10/11"),"one missing-file gap may resolve only to a fresh replacement");
        using(var hold=File.Open(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
          var delays=new System.Collections.Generic.List<int>();
          var released=Party.ReadFresh(path,delegate(int ms){
            delays.Add(ms);
            if(delays.Count==3){hold.Dispose();File.WriteAllText(path,"{\"version\":2,\"status\":\"loading\"}");}
          });
          Assert(String.Join(",",delays)=="1,3,8"&&released.Summary==null&&released.Display.Contains("进入游戏"),
            "a longer lock cannot hide a load transition");
        }
        File.WriteAllText(path,data);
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
    // Run an interaction between two mock protocol responses on the WPF thread.
    sealed class ScriptReader:StreamReader {
      readonly Queue<string> script;
      readonly int step;
      readonly Action act;
      int index;
      internal ScriptReader(int at,Action action,int used=5):base(Stream.Null){
        script=new Queue<string>(Mock(used,"chatgpt",Astra.Model));step=at;act=action;
      }
      public override Task<string> ReadLineAsync(){
        if(++index==step)act();
        return Task.FromResult(script.Dequeue());
      }
    }
    static void AsideTests(){
      string file=Path.GetFullPath("mock-aside-"+Guid.NewGuid().ToString("N")+".json");
      var flags=BindingFlags.NonPublic|BindingFlags.Instance;
      var type=typeof(Companion);
      try{
        foreach(string scenario in new[]{"before","draft","mute","stale","quiet","normal"}){
          File.WriteAllText(file,js.Serialize(new {version=2,status="ok",session="a",serial=1,fighting=true,
            party=new[]{new {hp=3,max=5,phase="active",slot=1}}}));
          var w=new Companion(file);
          try{
            var root=(Grid)w.Content;
            var badge=(Button)root.FindName("AsideBadge");
            var progress=(TextBlock)root.FindName("AsideProgress");
            var input=(TextBox)root.FindName("Input");
            var line=(TextBlock)root.FindName("Line");
            string initial=line.Text,result="";
            type.GetField("live",flags).SetValue(w,true);
            ((MenuItem)type.GetField("speak",flags).GetValue(w)).IsChecked=true;
            ((Grid)root.FindName("Bubble")).Visibility=Visibility.Collapsed;
            bool observed=false;
            Action act=delegate{
              observed=progress.Visibility==Visibility.Visible;
              if(scenario=="before"||scenario=="draft"){
                type.GetMethod("Edit",flags).Invoke(w,new object[]{false});
                input.Text="测试草稿";
              }else if(scenario=="mute"){
                var mute=(MenuItem)type.GetField("mute",flags).GetValue(w);
                mute.IsChecked=true;mute.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
              }else if(scenario=="stale")File.Delete(file);
              else if(scenario=="quiet")type.GetField("quietUntil",flags).SetValue(w,200d);
            };
            using(var reader=new ScriptReader(scenario=="before"?6:8,act))
            using(var log=new MemoryStream())
            using(var writer=new StreamWriter(log,new UTF8Encoding(false)){AutoFlush=true})
            using(var client=new Astra()){
              client.AttachTestStreams(reader,writer);client.Check().GetAwaiter().GetResult();
              Action<string> report=s=>result=s;
              type.GetMethod("Speak",flags).Invoke(w,new object[]{Party.Read(file),0d,client,report});
              var requests=Encoding.UTF8.GetString(log.ToArray());
              Assert(observed&&progress.Visibility==Visibility.Collapsed&&!requests.Contains("测试草稿")
                &&requests.Split(new[]{"turn/start"},StringSplitOptions.None).Length==(scenario=="before"?1:2),"mock request and progress "+scenario);
              if(scenario=="before")Assert(result.Contains("草稿")&&result.Contains("未发送"),"editing before dispatch blocks generation");
              if(scenario=="mute")Assert(result.Contains("手动静音")&&badge.Visibility==Visibility.Collapsed,"explicit mute cancels response");
              if(scenario=="stale")Assert(result.Contains("失效")&&line.Text==initial,"stale party rejects reply");
              if(scenario=="normal")Assert(result.Contains("已显示")&&line.Text=="好的，走！","ordinary proactive delivery");
              if(scenario=="draft"||scenario=="quiet"){
                Assert(result.Contains("可回看")&&line.Text==initial&&badge.Visibility==Visibility.Visible,"hold completed reply without overwriting "+scenario);
                badge.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert(line.Text=="好的，走！"&&(scenario!="draft"||input.Text=="测试草稿"),"recover completed aside and preserve input");
              }
            }
          }finally{w.Close();}
        }
      }finally{File.Delete(file);}
    }
    // Exercise the real observer, rate limiter, protocol and WPF handlers together.
    // The only state file is synthetic. Advance virtual time instead of sleeping.
    static void BattleReplay(){
      var flags=BindingFlags.Instance|BindingFlags.NonPublic;
      var type=typeof(Companion);
      string dir=Path.GetFullPath("mock-replay-"+Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(dir);
      string battle=Path.Combine(dir,"battle.json"),state=Path.Combine(dir,"state.json");
      try{
        foreach(string scenario in new[]{"short","long","editing","slow","quota","reload","muted","disabled","stats","partial","revoked","exitOnly"}){
          double now=0;
          int clients=0;
          bool useStats=scenario=="stats"||scenario=="partial"||scenario=="revoked"||scenario=="exitOnly";
          Action duringReply=delegate{};
          using(var log=new MemoryStream())
          using(var writer=new StreamWriter(log,new UTF8Encoding(false)){AutoFlush=true}){
            Func<Astra> create=delegate{
              clients++;
              var client=new Astra();
              client.AttachTestStreams(new ScriptReader(scenario=="revoked"?6:8,duringReply,scenario=="quota"?85:5),writer);
              client.Check().GetAwaiter().GetResult();
              return client;
            };
            var w=new Companion(state,()=>now,create);
            try{
              var root=(Grid)w.Content;
              var bubble=(Grid)root.FindName("Bubble");
              var badge=(Button)root.FindName("AsideBadge");
              var input=(TextBox)root.FindName("Input");
              var line=(TextBlock)root.FindName("Line");
              Func<string,MenuItem> menu=name=>(MenuItem)type.GetField(name,flags).GetValue(w);
              var pulse=(Pulse)type.GetField("pulse",flags).GetValue(w);
              pulse.Frequent=true;
              type.GetField("live",flags).SetValue(w,true);
              menu("speak").IsChecked=scenario!="disabled";
              menu("mute").IsChecked=scenario=="muted";
              Assert(!menu("shareStats").IsChecked,"combat details default off "+scenario);
              menu("shareStats").IsChecked=useStats;
              menu("exitOnly").IsChecked=scenario=="exitOnly";
              ((Button)root.FindName("Fold")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
              duringReply=delegate{
                if(scenario=="editing"){
                  type.GetMethod("Edit",flags).Invoke(w,new object[]{false});
                  input.Text="模拟输入";
                }
                if(scenario=="slow")now+=38;
                if(scenario=="revoked"&&clients==2)menu("shareStats").IsChecked=false;
              };
              Action<int,bool,string> sample=delegate(int serial,bool active,string load){
                File.WriteAllText(state,js.Serialize(new{version=2,status="ok",session=load,serial=serial,fighting=active,
                  party=new[]{new{hp=7,max=12,phase=active?"active":"free",slot=1}}}));
                type.GetMethod("Observe",flags).Invoke(w,null);
              };
              for(;now<32;now+=2)sample(0,false,"a");
              sample(1,true,"a");
              string entry=menu("entryStatus").Header.ToString();
              if(scenario=="short"||scenario=="long"||scenario=="reload"){
                Assert(entry.Contains("已显示")&&bubble.Visibility==Visibility.Visible&&line.Text=="好的，走！","replay entry bubble "+scenario);
              }
              int end=scenario=="long"||(useStats&&scenario!="exitOnly")?232:152;
              for(now+=2;now<end;now+=2){
                if(now==62&&bubble.Visibility==Visibility.Visible&&scenario!="editing")
                  type.GetMethod("HideBubble",flags).Invoke(w,new object[]{true});
                sample(1,true,"a");
              }
              File.WriteAllText(battle,js.Serialize(new{version=2,session="a",serial=1,closed=true,trimmed=false,limited=scenario=="partial",
                actors=new[]{new{n=1,label="PRIVATE_ACTOR"}},events=new object[]{
                  new{t=0,kind="begin"},new{t=0,kind="round",a=1},new{t=1,kind="attack",dst=1,a=8,label="PRIVATE_LABEL"},new{t=2,kind="end"}}}));
              sample(1,false,scenario=="reload"?"b":"a");
              string exit=menu("exitStatus").Header.ToString();
              string wire=Encoding.UTF8.GetString(log.ToArray());
              int turns=wire.Split(new[]{"turn/start"},StringSplitOptions.None).Length-1;
              int expected=scenario=="long"||scenario=="stats"||scenario=="partial"?2:scenario=="disabled"||scenario=="muted"||scenario=="quota"?0:1;
              Assert(turns==expected&&clients==(scenario=="quota"?1:scenario=="revoked"?2:expected)&&!wire.Contains("模拟输入")
                &&!wire.Contains("7/12")&&pulse.Stats(now).Contains(scenario=="reload"?"候选 1":"候选 2"),"offline combat replay "+scenario);
              Assert(!wire.Contains("PRIVATE_")&&wire.Contains("最高 8 点")== (scenario=="stats"||scenario=="exitOnly"),"no raw fields and only consented totals "+scenario);
              switch(scenario){
                case "short":
                  Assert(exit.Contains("冷却")&&exit.Contains("60 秒")&&badge.Visibility==Visibility.Visible,"short fight preserves entry reminder");
                  badge.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                  Assert(line.Text=="好的，走！"&&badge.Visibility==Visibility.Collapsed&&log.Length==Encoding.UTF8.GetByteCount(wire),"replay badge without new turn");
                  break;
                case "long":
                  Assert(exit.Contains("已显示")&&menu("replay").Header.ToString().Contains("脱战")
                    &&wire.Contains(Pulse.Prompt(true))&&wire.Contains(Pulse.Prompt(false)),"long fight permits separate exit reply");
                  break;
                case "editing":Assert(entry.Contains("可回看")&&exit.Contains("草稿")&&input.Text=="模拟输入","draft survives both transitions");break;
                case "slow":Assert(entry.Contains("回复较迟")&&badge.Visibility==Visibility.Visible,"slow reply available without interruption");break;
                case "quota":Assert(entry.Contains("15%")&&exit.Contains("冷却"),"reserve blocks generation and respects cooldown");break;
                case "reload":Assert(exit.Contains("尚未观察到"),"reload is not an exit");break;
                case "muted":Assert(entry.Contains("静音")&&exit.Contains("静音"),"mute skips both transitions");break;
                case "disabled":Assert(entry.Contains("未开启")&&exit.Contains("未开启"),"count only when disabled");break;
                case "stats":Assert(exit.Contains("已显示")&&wire.Contains(Pulse.Prompt(true)),"stats only on exit with consent");break;
                case "partial":Assert(wire.Contains(Pulse.Prompt(false)),"incomplete combat data falls back to cue");break;
                case "revoked":Assert(exit.Contains("授权已变")&&exit.Contains("未发送"),"revocation before dispatch");break;
                case "exitOnly":Assert(entry.Contains("仅统计")&&!wire.Contains(Pulse.Prompt(true))&&exit.Contains("已显示"),"short fight saves the attempt for exit");break;
              }
            }finally{w.Close();File.Delete(state);File.Delete(battle);}
          }
        }
      }finally{Directory.Delete(dir,false);}
    }
    static void FeedReplay(){
      string dir=Directory.CreateDirectory("mock-feed-"+Guid.NewGuid().ToString("N")).FullName;
      string state=Path.Combine(dir,"state.json"),ticket=Path.Combine(dir,"read-log.txt"),reply=Path.Combine(dir,"game-log.json");
      var flags=BindingFlags.NonPublic|BindingFlags.Instance;
      var type=typeof(Companion);
      var w=new Companion(state);
      var previous=System.Threading.SynchronizationContext.Current;
      try{
        System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        ((DispatcherTimer)type.GetField("observer",flags).GetValue(w)).Stop();
        var popup=(ContextMenu)type.GetField("popup",flags).GetValue(w);
        MenuItem toggle=null;
        foreach(var item in popup.Items){
          var m=item as MenuItem;
          if(m!=null&&m.Header.ToString().StartsWith("增量读取"))toggle=m;
        }
        toggle.IsChecked=true;toggle.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        var feed=(LocalFeed)type.GetField("feed",flags).GetValue(w);
        var trail=(AdventureTrail)type.GetField("trail",flags).GetValue(w);
        string check="MOCK_X 的洞悉检定成功。";
        bool detachDuringRead=false;
        Action<string[]> capture=delegate(string[] lines){
          File.WriteAllText(state,js.Serialize(new{version=2,status="ok",session="run",serial=0,fighting=false,
            party=new[]{new{hp=2,max=3,phase="free",slot=1}}}));
          type.GetMethod("Observe",flags).Invoke(w,null);
          var token=File.ReadAllText(ticket).Split(':')[1];
          if(detachDuringRead)File.Delete(state);
          File.WriteAllText(reply,js.Serialize(new{version=1,status=lines==null?"missing":"ok",ticket=token,lines=lines,skipped=0,clipped=false}));
          var frame=new DispatcherFrame();
          var watch=System.Diagnostics.Stopwatch.StartNew();
          var poll=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(15)};
          poll.Tick+=delegate{if(!feed.Busy||watch.ElapsedMilliseconds>4000)frame.Continue=false;};
          poll.Start();
          try{Dispatcher.PushFrame(frame);}finally{poll.Stop();}
          if(feed.Busy||File.Exists(reply)||File.Exists(ticket))throw new Exception("synthetic feed did not complete");
        };
        capture(new[]{"a",check});
        capture(null);
        capture(new[]{check,check,"b"});
        Assert(feed.Clues(trail.Current).Length==0,"missing panel forces fresh baseline even with overlap");
        capture(new[]{"b",check});
        Assert(feed.Clues(trail.Current).Length==1&&trail.Store.Read().Count==0,"synthetic UI response through observer to transient clue only");
        var menu=(MenuItem)type.GetField("adventureMenu",flags).GetValue(w);
        type.GetMethod("UpdateAdventureMenu",flags).Invoke(w,null);
        menu.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent));
        Assert(menu.Header.ToString().Contains("1 条线索待核对")&&((MenuItem)menu.Items[3]).Header.ToString()==feed.Summary(trail.Current),
          "menu shows anonymous pending count and session summary");
        string previousPage=trail.Current;
        var previousClue=feed.Clues(previousPage)[0];
        detachDuringRead=true;
        capture(new[]{check,check});
        Assert(trail.Current==AdventureTrail.Offline&&feed.Original(previousPage,previousClue)==null,"disconnect while waiting for native UI drops previous evidence immediately");
        detachDuringRead=false;
        capture(new[]{check,check});
        Assert(trail.Current!=previousPage&&feed.Count(trail.Current)==0,"reused session after interruption starts clean");
        capture(new[]{check,check,check});
        Assert(feed.Count(trail.Current)==1,"new overlapping snapshot on reconnected page");
        toggle.IsChecked=false;toggle.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        type.GetMethod("UpdateAdventureMenu",flags).Invoke(w,null);
        Assert(menu.Header.ToString()=="冒险记忆","disabling capture removes pending badge");
        Assert(feed.Clues(trail.Current).Length==0&&type.GetField("feed",flags).GetValue(w)==null,"turning off capture clears transient evidence");
      }finally{
        System.Threading.SynchronizationContext.SetSynchronizationContext(previous);
        w.Close();
        foreach(string path in new[]{state,ticket,reply,Path.Combine(dir,"adventures-v1.json")})File.Delete(path);
        Directory.Delete(dir,false);
      }
    }
    static void DrawReview(Grid root,string preview){
      root.Measure(new Size(712,492));root.Arrange(new Rect(0,0,712,492));root.UpdateLayout();
      Assert(((TextBox)root.FindName("Note")).ActualHeight>=40,"space for writing at small size "+preview);
      if(Environment.GetEnvironmentVariable("CAMPFIRE_TEST_PREVIEW")!="1")return;
      var bitmap=new RenderTargetBitmap(712,492,96,96,PixelFormats.Pbgra32);bitmap.Render(root);
      var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));
      using(var stream=File.Create("preview/"+preview+".png"))png.Save(stream);
    }
    static void ReviewTests(AdventureTrail trail,Action<string,int,bool> observe,string archive){
      observe("review",1,false);
      var feed=new LocalFeed();
      string a=trail.Current;
      var now=DateTime.UtcNow;
      string one="模拟甲 的察觉检定成功。",two="模拟乙 的察觉检定成功。";
      feed.Add("review","review/1",false,now,new[]{"x"},a);
      feed.Add("review","review/1",false,now,new[]{"x",one,two},a);
      var clues=feed.Clues(a);
      Assert(clues.Length==2&&clues[0].Stamp!=clues[1].Stamp&&clues[0].Code==clues[1].Code,"same-second candidates have distinct incremental row numbers");
      Assert(feed.Original("another",clues[0])==null&&feed.Original(a,Exploration.Parse(two,now))==null,"raw evidence needs matching page and object");
      var view=new AdventureWindow(trail,true,feed);
      var root=(Grid)view.Content;
      var title=(TextBox)root.FindName("Heading");
      var note=(TextBox)root.FindName("Note");
      var source=(ComboBox)root.FindName("NoteSource");
      var line=(TextBlock)root.FindName("Original");
      Func<string,Button> button=name=>(Button)root.FindName(name);
      Action<string> click=name=>button(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      Action pick=delegate{
        var menu=view.ClueMenu(feed.Clues(a));
        var row=(MenuItem)menu.Items[0];
        Assert(!row.Header.ToString().Contains("模拟"),"menu does not expose actor");
        row.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
      };
      pick();
      Assert(line.Text==""&&button("Skip").Visibility==Visibility.Visible,"line starts hidden pending consent");
      click("Reveal");
      Assert(line.Text==two&&!note.Text.Contains("模拟")&&!title.Text.Contains("模拟")&&!File.Exists(archive),"only selected original visible and no copy into note");
      DrawReview(root,"review");
      click("Reveal");
      Assert(line.Text=="","collapsing preview removes the line");
      click("Reveal");click("Skip");
      Assert(feed.Summary(a)=="探索日志 2 行  ·  识别 2 条  ·  待核对 1 条","ignoring a result reduces pending count only");
      Assert(line.Text==""&&feed.Original(a,clues[0])==null&&feed.Original(a,clues[1])==one&&title.Text==""
        &&!button("Save").IsEnabled&&!File.Exists(archive),"skip only removes the selected candidate and derived title");
      pick();click("Reveal");
      note.Text="模拟补记";source.SelectedIndex=3;
      Action<string,string> finish=null;
      view.StartSpeech(done=>finish=done);
      observe("review",0,false);
      Assert(a!=trail.Current&&line.Text==""&&!button("Save").IsEnabled&&button("Detach").Visibility==Visibility.Visible
        &&!button("Detach").IsEnabled,"serial rollback while dictating hides raw evidence and blocks save");
      finish("模拟口述",null);
      Assert(button("Detach").IsEnabled&&!button("Save").IsEnabled&&!File.Exists(archive),"speech completion never unlocks stale branch");
      DrawReview(root,"detached");
      click("Detach");
      Assert(title.Text.StartsWith("随行手记")&&note.Text.Contains("模拟口述")&&source.SelectedIndex==3
        &&!File.Exists(archive)&&button("Save").IsEnabled,"detaching keeps typed text and source and requires explicit save");
      click("Save");
      var kept=trail.Store.Read()[0];
      Assert(kept.Branch==AdventureTrail.Offline&&kept.Check==0&&kept.Facts==null&&kept.Source==3&&kept.Note.Contains("模拟补记")
        &&!kept.Preview().Contains("察觉")&&!File.ReadAllText(archive).Contains("模拟甲"),"rescue never transfers a check or raw line");
      view.Close();
      trail.Store.Change(kept,null,null);
      var editor=new AdventureWindow(trail,true,feed);
      root=(Grid)editor.Content;
      ((TextBox)root.FindName("Heading")).Text="另写的标题";
      ((TextBox)root.FindName("Note")).Text="模拟手记";
      observe("other",0,false);
      Assert(!button("Save").IsEnabled&&button("Detach").IsEnabled,"plain note can also be recovered after reload");
      click("Detach");click("Save");
      kept=trail.Store.Read()[0];
      Assert(kept.Branch==AdventureTrail.Offline&&kept.Title=="另写的标题"&&kept.Note=="模拟手记","custom title remains intact");
      editor.Close();
      trail.Store.Change(kept,null,null);
      a=trail.Current;
      string longLine=new string('甲',48)+" 成功通过了一次驯服动物检定。";
      feed.Add("other","other/0",false,now,new[]{"y"},a);
      feed.Add("other","other/0",false,now,new[]{"y","无关行",longLine},a);
      Assert(feed.Summary(a)=="探索日志 2 行  ·  识别 1 条  ·  待核对 1 条","sampling summary resets with page and excludes baseline");
      view=new AdventureWindow(trail,true,feed);
      root=(Grid)view.Content;pick();click("Reveal");
      DrawReview(root,"long-line");
      ((TextBox)root.FindName("Note")).Text="保留我的文字";
      ((ComboBox)root.FindName("NoteSource")).SelectedIndex=2;
      click("Skip");
      Assert(((TextBox)root.FindName("Note")).Text=="保留我的文字"&&((ComboBox)root.FindName("NoteSource")).SelectedIndex==2
        &&button("Save").IsEnabled&&!File.Exists(archive),"ignore removes evidence without discarding player draft");
      click("Save");view.Close();
      kept=trail.Store.Read()[0];
      Assert(kept.Check==0&&kept.Branch==a&&!kept.Preview().Contains("驯服动物"),"ignored clue never returned through generated title");
      trail.Store.Change(kept,null,null);
      feed.Add("other","other/0",false,now,new[]{longLine,one},a);
      view=new AdventureWindow(trail,true,feed);
      root=(Grid)view.Content;pick();click("Reveal");
      ((TextBox)root.FindName("Heading")).Text="自选标题";
      ((TextBox)root.FindName("Note")).Text="模拟补充";
      var wave=new List<string>{one};
      for(int i=0;i<12;i++)wave.Add(two);
      feed.Add("other","other/0",false,now.AddSeconds(1),wave.ToArray(),a);
      view.RefreshActions();
      Assert(((TextBlock)root.FindName("Original")).Text==""&&!button("Save").IsEnabled
        &&button("Detach").Visibility==Visibility.Visible,"queue eviction blocks commit even when still on the same load");
      click("Detach");click("Save");view.Close();
      kept=trail.Store.Read()[0];
      Assert(kept.Branch==AdventureTrail.Offline&&kept.Check==0&&kept.Title=="自选标题"&&feed.Count(a)==12,
        "expired evidence can be detached without consuming newer candidates");
      trail.Store.Change(kept,null,null);
    }
    static void ExplorationTests(AdventureTrail trail,Action<string,int,bool> observe,string archive){
      var now=DateTime.UtcNow;
      string pass="MOCK_A 成功通过一次察觉检定。",fail="MOCK_B 的调查检定失败！";
      Assert(Exploration.Parse(pass,now).Code==1&&Exploration.Parse(fail,now).Code==-2,"explicit positive and negative Chinese skill checks");
      Assert(Exploration.Parse("甲未能通过一次洞悉检定。",now).Code==-3&&Exploration.Parse("乙在自然检定中成功。",now).Code==7,"alternate result forms");
      foreach(var line in new[]{"甲的调查检定","甲未成功通过调查检定","如果甲的察觉检定成功","甲的运动检定失败。",
        "甲成功通过洞悉检定失败","甲的调查检定成功，乙的调查检定失败","甲的调查检定成功？","甲的调查检定失败。继续","甲的调查检定失败\n乙"})
        Assert(Exploration.Parse(line,now)==null,"skip ambiguous, unrelated or compound line");
      observe("clues",0,false);
      var page=trail.Current;
      var feed=new LocalFeed();
      Action<int,bool,int,string[]> add=(serial,fighting,time,rows)=>
        feed.Add("clues","clues/"+serial,fighting,now.AddSeconds(time),rows,page);
      add(0,false,0,new[]{pass,"a"});
      add(0,false,1,new[]{fail,"b"});
      add(1,true,2,new[]{"b",pass,"c"});
      add(1,false,3,new[]{"c",fail,"d"});
      add(1,false,18,new[]{"d",pass,"e"});
      Assert(feed.Clues(page).Length==0,"baseline, missing overlap, battle and exit grace excluded");
      observe("clues",1,false);
      add(1,false,19,new[]{"e",pass,fail});
      add(1,false,20,new[]{pass,fail});
      var list=feed.Clues(page);
      Assert(feed.Summary(page)=="探索日志 2 行  ·  识别 2 条  ·  待核对 2 条","only eligible incremental lines affect summary");
      Assert(list.Length==2&&list[0].Code==-2&&list[1].Code==1&&!File.Exists(archive),"overlap deduped, newest first, nothing persisted");
      Assert(feed.Clues("other").Length==0&&feed.Clues(AdventureTrail.Offline).Length==0,"clues scoped to a single page");
      var view=new AdventureWindow(trail,true,feed);
      var root=(Grid)view.Content;
      var note=(TextBox)root.FindName("Note");
      var title=(TextBox)root.FindName("Heading");
      var source=(ComboBox)root.FindName("NoteSource");
      var ask=(Button)root.FindName("Ask");
      var save=(Button)root.FindName("Save");
      var pages=(ComboBox)root.FindName("Pages");
      var status=(TextBlock)root.FindName("Status");
      Action click=()=>save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      var menu=view.ClueMenu(list);
      ((MenuItem)menu.Items[0]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
      Assert(title.Text=="调查检定失败"&&save.IsEnabled&&!ask.IsEnabled&&!File.Exists(archive),"selecting a clue only stages it for review");
      ((Button)root.FindName("Reveal")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      Assert(((TextBlock)root.FindName("Original")).Text==fail,"show source before saving");
      string legacy=js.Serialize(new{Version=1,Entries=new[]{new{Id=Guid.NewGuid().ToString("N"),Branch="loose",
        Title="旧手记",Note="合成旧记录",Source=2,CreatedUtc=now.Ticks,Serial=0}}});
      File.WriteAllText(archive,legacy);
      var older=trail.Store.Read()[0];
      Assert(older.Check==0&&older.Source==2&&File.ReadAllText(archive)==legacy,"legacy book read without rewriting");
      click();
      var saved=trail.Store.Read()[0];
      Assert(((TextBlock)root.FindName("Original")).Text==""&&feed.Original(page,list[0])==null,"saved entry no longer exposes raw evidence");
      Assert((int)((Obj)js.DeserializeObject(File.ReadAllText(archive)))["Version"]==2&&trail.Store.Read()[1].Id==older.Id,"protect check records from legacy writers and preserve older notes");
      trail.Store.Change(older,null,null);
      Assert(saved.Check==-2&&saved.Note==""&&feed.Clues(page).Length==1&&ask.IsEnabled,"accept clue without a manual note");
      Assert(!File.ReadAllText(archive).Contains("MOCK_")&&!saved.Preview().Contains("MOCK_")&&saved.Preview().Contains("未确认参与者"),"no actor or raw line in storage or prompt");
      bool expired=false;
      try{trail.SaveClue(page,feed,list[0],"标题","",0);}catch(Notice){expired=true;}
      Assert(expired&&trail.Store.Read().Count==1,"consumed clue cannot be saved twice");
      Action<string,string> early=null,late=null;
      view.StartSpeech(done=>early=done);
      Assert(note.IsReadOnly&&!pages.IsEnabled&&!save.IsEnabled&&!ask.IsEnabled&&!source.IsEnabled,"dictation locks page, save and share");
      view.CancelSpeech();
      view.StartSpeech(done=>late=done);
      early("过期内容",null);
      Assert(note.Text==""&&note.IsReadOnly,"late callback cannot overwrite next dictation");
      late("模拟补充",null);
      source.SelectedIndex=3;
      Assert(note.Text=="模拟补充"&&!note.IsReadOnly&&!ask.IsEnabled&&save.IsEnabled&&trail.Store.Read()[0].Note=="","dictation only changes draft");
      view.StartSpeech(done=>done(null,"模拟错误"));
      Assert(note.Text=="模拟补充"&&status.Text=="模拟错误","speech error preserves draft");
      view.StartSpeech(done=>done(new string('x',600),null));
      Assert(note.Text=="模拟补充"&&status.Text.Contains("上限"),"no partial append on overflow");
      view.StartSpeech(done=>done("第二句",null));
      Assert(note.Text=="模拟补充"+Environment.NewLine+"第二句","dictated lines append");
      click();
      saved=trail.Store.Read()[0];
      Assert(saved.Check==-2&&saved.Source==3&&saved.Preview().Contains("猜测")&&saved.Preview().Contains("调查检定失败"),"player guess remains separate from check");
      if(Environment.GetEnvironmentVariable("CAMPFIRE_TEST_PREVIEW")=="1"){
        root.Measure(new Size(778,530));root.Arrange(new Rect(0,0,778,530));root.UpdateLayout();
        var bitmap=new RenderTargetBitmap(778,530,96,96,PixelFormats.Pbgra32);bitmap.Render(root);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));
        using(var stream=File.Create("preview/exploration.png"))png.Save(stream);
      }
      ((Button)root.FindName("NewNote")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      view.StartSpeech(done=>done("模拟独立口述",null));
      Assert(title.Text.StartsWith("随行手记")&&source.SelectedIndex==0&&save.IsEnabled,"hands-free title and no inferred source");
      click();
      view.StartSpeech(done=>late=done);
      view.Close();
      late("过期内容",null);
      Assert(note.Text=="模拟独立口述","closing discards pending speech");
      var bad=saved.Edit("测试","测试",1);bad.Check=Int32.MinValue;
      bool rejected=false;
      try{bad.Preview();}catch(InvalidDataException){rejected=true;}
      Assert(rejected,"invalid persisted check rejected before prompt");
      var batch=new List<string>{fail};
      for(int i=0;i<15;i++)batch.Add(pass);
      add(1,false,21,batch.ToArray());
      Assert(feed.Clues(page).Length==12&&!feed.Contains(page,list[1]),"bounded queue retains repeated visible checks");
      var stale=feed.Clues(page)[0];
      observe("next",0,false);
      expired=false;
      try{trail.SaveClue(page,feed,stale,"模拟","",0);}catch(Notice){expired=true;}
      Assert(expired&&trail.Store.Read().Count==2,"load changed during review blocks commit");
      trail.Store.Change(saved,null,null);
      Assert((int)((Obj)js.DeserializeObject(File.ReadAllText(archive)))["Version"]==1&&trail.Store.Read().Count==1,"removing final check restores prior format");
      feed.Add("clues","clues/1",false,now,new[]{pass,fail},trail.Current);
      Assert(feed.Clues(page).Length==0&&feed.Clues(trail.Current).Length==0,"new page with reused token clears queue and baseline");
      foreach(var item in trail.Store.Read())trail.Store.Change(item,null,null);
    }
    static void AdventureTests(){
      string dir=Path.GetFullPath("mock-adventure-"+Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(dir);
      string party=Path.Combine(dir,"state.json"),battle=Path.Combine(dir,"battle.json"),
        archive=Path.Combine(dir,"adventures-v1.json"),journal=Path.Combine(dir,"journal.txt");
      var store=new AdventureStore(dir);
      var trail=new AdventureTrail(party,store);
      Action<string,int,bool> observe=delegate(string session,int serial,bool active){
        File.WriteAllText(party,js.Serialize(new{version=2,status="ok",session=session,serial=serial,fighting=active,
          party=new[]{new{hp=4,max=9,phase=active?"active":"free",slot=1}}}));
        trail.Observe(Party.Read(party));
      };
      Action<string,int,string> report=delegate(string session,int serial,string end){
        File.WriteAllText(battle,js.Serialize(new{version=2,session=session,serial=serial,closed=true,trimmed=false,limited=false,
          actors=new object[]{new{n=1,label="MOCK_NAME"},new{n=10001,label="MOCK_ENEMY"}},events=new object[]{
            new{t=0,kind="begin"},new{t=0,edge="before",kind="attack",src=1,dst=10001,a=66,label="Fire"},
            new{t=0,kind="round",a=1},new{t=0,kind="status",label="%%% EMPTY"},
            new{t=1,kind="attack",src=1,dst=10001,a=12,label="MOCK_TYPE"},
            new{t=1,kind="attack",src=10001,dst=1,a=4},new{t=2,kind="attack",src=10001,dst=1,a=0},
            new{t=2,kind="down",src=1},new{t=3,kind="up",src=1},new{t=4,kind="gap"},
            new{t=5,kind="death",src=10001},new{t=6,kind="round",a=2},new{t=6,kind=end}}}));
      };
      try{
        File.WriteAllText(journal,"MOCK_PRIVATE");
        Assert(trail.Refresh()==AdventureTrail.Offline&&store.Read().Count==0&&!trail.Auto,"adventure disabled on startup");
        report("loadA",1,"end");
        observe("loadA",1,true);observe("loadA",1,false);
        Assert(!File.Exists(archive),"no write without opt-in");
        var a=trail.Current;
        var entry=trail.SaveLast(a);
        var facts=entry.Facts;
        Assert(facts.Hits==2&&facts.Peak==12&&facts.Total==16&&facts.PartyDamage==4&&facts.Rounds==1
          &&facts.Partial&&facts.Downs==1&&facts.Recoveries==1&&facts.Deaths==1&&facts.Seconds==6,"anonymous facts exclude boundary and empty rounds");
        Assert(!BattleLog.Read(battle).Body.Contains("%%% EMPTY"),"ignore internal status placeholder");
        var raw=File.ReadAllText(archive);
        Assert(!raw.Contains("MOCK_")&&!raw.Contains("loadA")&&!raw.Contains("actors")&&!raw.Contains("events"),"no names, raw logs, session labels or journal in archive");
        Assert(store.Read()[0].Facts.Total==16&&trail.SaveLast(a).Id==entry.Id,"archive round trip and duplicate prevention");
        trail.SetAuto(true);
        observe("loadA",2,true);observe("loadA",2,false);
        Assert(store.Read().Count==1,"late mod write never imports previous battle");
        report("loadA",2,"end");observe("loadA",2,false);observe("loadA",2,false);
        Assert(store.Read().Count==2&&store.Read()[0].Branch==a,"delayed matching battle saved once");
        var edited=store.Change(entry,"模拟修订","测试补记");
        Assert(edited.Facts.Total==16&&store.Read().Count==2,"editing preserves evidence and other events");
        bool conflict=false;
        try{store.Change(entry,"旧版本","覆盖");}catch(Notice){conflict=true;}
        Assert(conflict,"reject stale edit");
        observe("loadA",3,true);report("loadA",3,"interrupted");observe("loadA",3,false);
        observe("loadB",0,false);
        string b=trail.Current;
        Assert(a!=b&&store.Read().Count==2,"separate loads and skip interrupted battle");
        bool crossed=false;
        try{trail.AddNote(a,"旧分支","草稿");}catch(Notice){crossed=true;}
        Assert(crossed,"load change blocks draft reassignment");
        observe("loadB",1,true);report("loadA",1,"end");observe("loadB",1,false);
        Assert(store.Read().Count==2,"reject other load with identical battle serial");
        report("loadB",1,"end");observe("loadB",1,false);
        Assert(store.Read().Count==3&&store.Read()[0].Branch==b,"same serial on different branch is independent");
        var loose=trail.AddNote(AdventureTrail.Offline,"单独手记","MOCK_LOOSE");
        var current=trail.AddNote(b,"模拟标题","想法仅作参考");
        string[] bounds={"不假装看见现场","不假装你也在场","不替我证实传闻","别当成事实","尚未执行的计划"};
        for(int i=0;i<bounds.Length;i++){
          var labeled=current.Edit(current.Title,current.Note,i);
          Assert(labeled.Preview().Contains(bounds[i])&&labeled.Preview().Contains(AdventureEntry.Sources[i]),"knowledge boundary "+i);
        }
        bool invalidSource=false;
        try{current.Edit("标题","未标明",42).Preview();}catch(InvalidDataException){invalidSource=true;}
        Assert(invalidSource,"invalid source cannot become a prompt");
        var view=new AdventureWindow(trail,true);
        var root=(Grid)view.Content;
        Action draw=delegate{root.Measure(new Size(778,530));root.Arrange(new Rect(0,0,778,530));root.UpdateLayout();};
        draw();
        var entries=(ListBox)root.FindName("Entries");
        var heading=(TextBox)root.FindName("Heading");
        var note=(TextBox)root.FindName("Note");
        var ask=(Button)root.FindName("Ask");
        var pages=(ComboBox)root.FindName("Pages");
        Assert(pages.Items.Count==3&&entries.Items.Count==2&&heading.Text==current.Title&&ask.IsEnabled,"window opens on current branch only");
        entries.SelectedIndex=1;draw();
        Assert(((Border)root.FindName("FactsPanel")).Visibility==Visibility.Visible&&note.ActualHeight>45,"battle facts and editable note fit together");
        if(Environment.GetEnvironmentVariable("CAMPFIRE_TEST_PREVIEW")=="1"){
          var bitmap=new RenderTargetBitmap(778,530,96,96,PixelFormats.Pbgra32);bitmap.Render(root);
          var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));
          using(var stream=File.Create("preview/adventure.png"))png.Save(stream);
        }
        pages.SelectedIndex=2;
        Assert(entries.Items.Count==2&&!((Button)root.FindName("Capture")).IsEnabled&&!((Button)root.FindName("NewNote")).IsEnabled,"historical page cannot receive current events");
        pages.SelectedIndex=1;
        Assert(entries.Items.Count==1&&heading.Text==loose.Title,"loose notes separated from live pages");
        var source=(ComboBox)root.FindName("NoteSource");
        source.SelectedIndex=3;
        Assert(!ask.IsEnabled&&((Button)root.FindName("Save")).IsEnabled,"a source change alone requires saving and a new preview");
        note.Text="MOCK_EDITED";
        Assert(!ask.IsEnabled,"no sharing dirty draft");
        ((Button)root.FindName("Save")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(ask.IsEnabled&&store.Read().Find(x=>x.Id==loose.Id).Note=="MOCK_EDITED","edit note through WPF");
        Assert(source.SelectedIndex==3&&store.Read().Find(x=>x.Id==loose.Id).Source==3,"source survives saving and reload");
        view.Close();
        var preview=new AdventurePreview(current,store);
        string prompt=current.Preview();
        Assert(preview.Unchanged()&&prompt.Contains("模拟标题")&&!prompt.Contains("MOCK_")&&!prompt.Contains("测试补记")
          &&!prompt.Contains("战斗统计")&&!prompt.Contains(current.Branch),"only selected record in send preview");
        foreach(bool remove in new[]{false,true}){
          using(var reader=new ScriptReader(6,delegate{if(remove)store.Change(current,null,null);}))
          using(var log=new MemoryStream())
          using(var writer=new StreamWriter(log,new UTF8Encoding(false)){AutoFlush=true})
          using(var client=new Astra()){
            client.AttachTestStreams(reader,writer);client.Check().GetAwaiter().GetResult();
            bool blocked=false;
            try{preview.RequestReply(client).GetAwaiter().GetResult();}catch(Notice){blocked=true;}
            string wire=Encoding.UTF8.GetString(log.ToArray());
            Assert(blocked==remove&&wire.Contains("turn/start")!=remove&&!wire.Contains("MOCK_")
              &&!wire.Contains("测试补记")&&(remove||wire.Contains(js.Serialize(prompt))),"single selected event and final recheck "+remove);
          }
        }
        Assert(!preview.Unchanged(),"deleted record invalidates open preview");
        preview.Close();
        foreach(var item in store.Read())store.Change(item,null,null);
        observe("loadB",1,false);
        Assert(!File.Exists(archive)&&File.ReadAllText(journal)=="MOCK_PRIVATE"&&File.Exists(battle),"last delete clears local book without reimport or journal changes");
        File.SetLastWriteTimeUtc(party,DateTime.UtcNow.AddMinutes(-3));
        Assert(trail.Refresh()==AdventureTrail.Offline,"stale feed detaches current branch");
        observe("loadB",1,false);
        Assert(trail.Current!=b&&trail.Current!=AdventureTrail.Offline,"after disconnect old session token cannot silently rejoin previous page");
        ExplorationTests(trail,observe,archive);
        ReviewTests(trail,observe,archive);
        File.WriteAllText(archive,"{");
        bool bad=false;
        try{trail.AddNote(AdventureTrail.Offline,"模拟","测试");}catch(Exception){bad=true;}
        Assert(bad&&File.ReadAllText(archive)=="{","never overwrite malformed archive");
      }finally{
        foreach(string file in new[]{party,battle,archive,journal})File.Delete(file);
        Directory.Delete(dir,false);
      }
    }
    static void UI(){
      var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
      JournalTests();
      BattleTests();
      AdventureTests();
      FeedReplay();
      SightTests();
      PracticeTests();
      ScoutTests();
      ReminderTests();
      AsideTests();
      BattleReplay();
      var pulse=new Pulse();
      Assert(!pulse.Observe(0,"s","s/0",false)&&pulse.Observe(2,"s","s/1",true)
        &&!pulse.Observe(4,"s","s/1",true)&&pulse.Observe(6,"s","s/1",false),"transition counts");
      Assert(!pulse.Observe(8,"other","x",true)&&!pulse.Observe(19,"other","x",false)
        &&pulse.Stats(19).Contains("候选 2"),"no replay on reload or disconnect");
      Assert(!pulse.Take(20,false,false,null)&&!pulse.Take(20,true,true,null)&&!pulse.Take(20,true,false,"忙碌")&&pulse.Blocked=="忙碌","off mute and busy");
      Assert(pulse.Take(20,true,false,null)&&!pulse.Take(619,true,false,null)&&pulse.Blocked.Contains("1 秒")&&pulse.Take(620,true,false,null)
        &&pulse.Take(1220,true,false,null)&&!pulse.Take(1820,true,false,null)&&pulse.Blocked.Contains("上限")&&pulse.Take(3620,true,false,null),"cooldown and rolling hour");
      pulse.Frequent=true;
      Assert(!pulse.Take(3799,true,false,null)&&pulse.Take(3800,true,false,null)&&pulse.Limit==6,"frequency change preserves history");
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
      Assert(((Grid)root.FindName("Pet")).ToolTip.ToString().Contains(BuildInfo.Version),"cat tooltip identifies the running version");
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
      var badge=(Button)root.FindName("AsideBadge");
      var replay=(MenuItem)typeof(Companion).GetField("replay",f).GetValue(w);
      var fade=(System.Windows.Threading.DispatcherTimer)typeof(Companion).GetField("fade",f).GetValue(w);
      var display=typeof(Companion).GetMethod("DisplayAside",f);
      var hide=typeof(Companion).GetMethod("HideBubble",f);
      Assert(!replay.IsEnabled&&badge.Visibility==Visibility.Collapsed,"no reminder on startup");
      display.Invoke(w,new object[]{"模拟进战",true});
      Assert(fade.Interval.TotalSeconds==30&&fade.IsEnabled&&line.Text=="模拟进战","longer display for proactive reply");
      hide.Invoke(w,new object[]{true});draw();
      Assert(badge.Visibility==Visibility.Visible&&badge.ActualWidth>0&&badge.TranslatePoint(new Point(0,0),root).Y>=0
        &&b.Visibility==Visibility.Collapsed,"timeout leaves visible reminder");
      badge.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      Assert(!fade.IsEnabled&&badge.Visibility==Visibility.Collapsed&&line.Text=="模拟进战"&&input.Text.Length==360,"replay preserves draft and stays open");
      display.Invoke(w,new object[]{"模拟脱战",false});
      ((Button)root.FindName("Fold")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      Assert(badge.Visibility==Visibility.Collapsed&&replay.Header.ToString().Contains("脱战"),"explicit dismiss leaves menu replay only");
      typeof(Companion).GetMethod("WatchParty",f).Invoke(w,null);
      replay.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
      Assert(!timer.IsEnabled&&line.Text=="模拟脱战"&&editor.Visibility==Visibility.Visible,"replay latest even after party display");
      ((Button)root.FindName("Example")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      Assert(fade.Interval.TotalSeconds==17,"ordinary display time unchanged");
      Assert(typeof(Companion).GetField("server",f).GetValue(w)==null,"no server in local mode");
      Assert(!((Listen)typeof(Companion).GetField("ear",f).GetValue(w)).Active,"no microphone on launch");
      Assert(Listen.NormalizeNames("伯德之门，阿斯戴伦和隐心")=="博德之门，阿斯代伦和影心","optional game vocabulary");
      var ear=(Listen)typeof(Companion).GetField("ear",f).GetValue(w);
      Assert(!ear.Manual&&!ear.Names&&!ear.CanFinish&&ear.UseLocal==Listen.Installed,"safe initial speech defaults");
      var memory=typeof(Companion).GetField("journalText",f);
      memory.SetValue(w,"测试暗号");
      typeof(Companion).GetMethod("Disconnect",f).Invoke(w,null);
      Assert(!replay.IsEnabled&&typeof(Companion).GetField("lastAside",f).GetValue(w)==null,"disconnect clears last aside");
      Assert((string)memory.GetValue(w)=="","disconnect clears consent snapshot");
      w.Close(); app.Shutdown();
    }
    [STAThread] public static int Main(string[] args){
      if(args.Length==1&&(args[0]=="--replay"||args[0]=="--replay-route"||args[0]=="--replay-journey")){
        try{ReplayObserver(args[0]=="--replay-route",args[0]=="--replay-journey");return 0;}
        catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
      }
      try{ Protocol(); PartyTests(); NativeLogTests(); BubbleTest(); UI(); Console.WriteLine("PASS "+pass+" checks"); return 0; }
      catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
  }
}
