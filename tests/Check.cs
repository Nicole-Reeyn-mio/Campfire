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
    static string Simulate(string[] script,bool expectBlock,string note=""){
      var enc=new UTF8Encoding(false);
      using(var src=new MemoryStream(enc.GetBytes(String.Join("\n",script)+"\n")))
      using(var log=new MemoryStream())
      using(var reader=new StreamReader(src,enc))
      using(var writer=new StreamWriter(log,enc){AutoFlush=true})
      using(var a=new Astra()){
        a.AttachTestStreams(reader,writer);
        try{
          a.Check().GetAwaiter().GetResult();
          var answer=a.Reply("走吗？",note).GetAwaiter().GetResult();
          Assert(!expectBlock,"expected to allow the turn");
          Assert(answer=="好的，走！","read only a final answer for the current turn");
          Assert(a.Usage.Contains("213")&&a.Usage.Contains("57"),"use actual token fields");
          Assert(a.Reply("带火把了没？",note).GetAwaiter().GetResult()=="我带了火把。"&&a.Turns==2,"second reply in same thread");
        } catch (Notice e){if(!expectBlock) throw;Console.WriteLine("blocked: "+e.Message);}
        return enc.GetString(log.ToArray());
      }
    }
    static void Protocol(){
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
    static void UI(){
      var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
      JournalTests();
      var w=new Companion();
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
      try{ Protocol(); BubbleTest(); UI(); Console.WriteLine("PASS "+pass+" checks"); return 0; }
      catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
  }
}
