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
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Obj=System.Collections.Generic.Dictionary<string,object>;

namespace Campfire {
  partial class Check {
    static string Alias(char ch){return new string(ch,24);}
    static Obj Peer(int seat,char id,bool host){
      return new Obj{{"slot",seat},{"ref",Alias(id)},{"host",host},{"avatar",true}};
    }
    static Obj Player(int seat,char id,bool host){
      var row=Peer(seat,id,host);row["selected"]=!host;row["label"]=host?"MOCK_HOST":"MOCK_COMPANION";return row;
    }
    static Obj Near(char id,int distance,string name=null){
      var row=new Obj{{"ref",Alias(id)},{"dm",distance}};
      if(name!=null)row["label"]=name;
      return row;
    }
    static Obj Region(bool partial,params Obj[] rows){
      var data=new Obj{{"partial",partial},{"count",rows.Length}};
      if(rows.Length>0)data["seen"]=rows;
      return data;
    }
    static string SceneState(string session="30000-2",bool combat=false,int feature=1,int second=2){
      return js.Serialize(new{version=2,status="ok",session=session,serial=combat?1:0,fighting=combat,perspective=feature,
        party=new[]{new{slot=1,hp=12,max=12,phase="free"},new{slot=second,hp=9,max=12,phase=combat?"waiting":"free"}}});
    }
    static Obj RosterResponse(string ticket){
      return new Obj{{"ticket",ticket},{"version",1},{"mode","r"},{"session","30000-2"},{"serial",0},
        {"status","roster"},{"members",new[]{Player(1,'a',true),Player(2,'b',false)}}};
    }
    static Obj FrameResponse(string ticket,bool labels=false){
      return new Obj{{"ticket",ticket},{"version",1},{"mode",labels?"n":"v"},{"session","30000-2"},{"serial",0},
        {"status","view"},{"main",Peer(1,'a',true)},{"other",Peer(2,'b',false)},{"gap",167},{"sameRegion",true},{"linked",false},{"mutual",false},
        {"mine",Region(false,Near('c',19,labels?"MOCK_SECRET_LEFT":null),Near('d',89,labels?"MOCK_SHARED":null))},
        {"theirs",Region(false,Near('e',64,labels?"MOCK_RIGHT":null),Near('d',98,labels?"MOCK_SHARED":null))}};
    }
    static bool RejectSight(Action operation){
      try{operation();return false;}
      catch(Notice){return true;}
      catch(InvalidDataException){return true;}
      catch(InvalidCastException){return true;}
      catch(KeyNotFoundException){return true;}
    }
    static void RenderSight(Grid root,string scene,int width=828,int height=585){
      root.Measure(new Size(width,height));root.Arrange(new Rect(0,0,width,height));root.UpdateLayout();
      var status=(TextBlock)root.FindName("Status");
      Assert(status.ActualHeight>0&&status.TranslatePoint(new Point(0,status.ActualHeight),root).Y<=height,
        "sight status within bounds "+scene);
      if(Environment.GetEnvironmentVariable("CAMPFIRE_TEST_PREVIEW")!="1")return;
      var bitmap=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);bitmap.Render(root);
      var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));
      using(var file=File.Create("preview/"+scene+".png"))png.Save(file);
    }
    static void WaitForSight(Task job,int timeout=7400){
      if(!job.IsCompleted){
        var frame=new DispatcherFrame();
        var watch=System.Diagnostics.Stopwatch.StartNew();
        var poll=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(12)};
        poll.Tick+=delegate{if(job.IsCompleted||watch.ElapsedMilliseconds>timeout)frame.Continue=false;};
        poll.Start();
        try{Dispatcher.PushFrame(frame);}finally{poll.Stop();}
      }
      if(!job.IsCompleted)throw new Exception("sight event loop exceeded deadline");
      job.GetAwaiter().GetResult();
    }
    static async Task UntilSight(Func<bool> ready){
      var time=System.Diagnostics.Stopwatch.StartNew();
      while(!ready()){
        if(time.ElapsedMilliseconds>3500)throw new Exception("sight dispatcher timed out");
        await Task.Delay(20);
      }
    }
    static void SightWire(SightFrame frame,bool live,bool change,int used,bool permitted,SightReport report=null){
      bool current=true;
      int verifications=0;
      var preview=new SightPreview(frame,live,()=>current,token=>{verifications++;return Task.FromResult(0);},report);
      using(var reader=new ScriptReader(6,delegate{if(change)current=false;},used))
      using(var stream=new MemoryStream())
      using(var writer=new StreamWriter(stream,new UTF8Encoding(false)){AutoFlush=true})
      using(var client=new Astra()){
        client.Reserve=0;
        client.AttachTestStreams(reader,writer);
        if(live&&!frame.Demo)client.Check().GetAwaiter().GetResult();
        bool rejected=RejectSight(()=>preview.RequestReply(client).GetAwaiter().GetResult());
        string wire=Encoding.UTF8.GetString(stream.ToArray());
        Assert(permitted!=rejected&&wire.Contains("turn/start")==permitted,"sight opt-in, quota, fresh identity and simulation gate");
        Assert(verifications==(permitted?1:0),"only an eligible confirmed request triggers the final identity check");
        if(permitted)Assert(client.Reserve==15&&wire.Contains(js.Serialize((report??new SightReport(frame.Theirs)).Prompt()))
          &&!wire.Contains("MOCK_")&&!wire.Contains("30000-2")&&!wire.Contains(Alias('b'))&&!wire.Contains("队员 1")
          &&wire.Split(new[]{"turn/start"},StringSplitOptions.None).Length==2,"only anonymous companion bins reach one fresh mock turn");
        if(!live||frame.Demo)Assert(wire.Length==0,"local sight preview emits no protocol traffic");
      }
      preview.Close();
    }
    static void SightContract(string path){
      var binding=new SightBinding();
      File.WriteAllText(path,SceneState("30000-2",false,0));
      Assert(RejectSight(()=>new SightQuery(Party.Read(path),binding,false)),"old mod does not receive a sight request");
      File.WriteAllText(path,SceneState("wrong:marker"));
      Assert(RejectSight(()=>new SightQuery(Party.Read(path),binding,false)),"no delimiter in session");
      File.WriteAllText(path,SceneState("30000-2",true));
      Assert(RejectSight(()=>new SightQuery(Party.Read(path),binding,false)),"no observation in combat");
      File.WriteAllText(path,SceneState());
      var state=Party.Read(path);
      var list=new SightQuery(state,binding,true);
      var raw=RosterResponse(list.Ticket);
      var players=list.Decode(js.Serialize(raw),state).Roster;
      Assert(!state.Summary.Contains("perspective")&&!state.Summary.Contains("30000")&&players.Main.Host&&players.Others.Count==1,
        "roster query isolated from ordinary party prompt");
      Assert(list.Marker(123).EndsWith(":r:0:0")&&list.Decode(js.Serialize(RosterResponse("old")),state)==null,
        "unbound request only lists avatars and ignores stale responses");
      foreach(var invalid in new[]{new[]{Player(1,'a',true),Player(1,'b',false)},new[]{Player(1,'a',true),Player(2,'a',false)},
        new[]{Player(1,'a',true),Player(2,'b',true)},new[]{Player(1,'a',false)},new[]{Player(1,'a',true),Player(3,'b',false)}}){
        raw["members"]=invalid;
        Assert(RejectSight(()=>list.Decode(js.Serialize(raw),state)),"reject missing or duplicate roster identity");
      }
      Assert(RejectSight(()=>binding.Choose(players,players.Main,state))&&
        RejectSight(()=>binding.Choose(players,new Avatar(Alias('b'),2,false),state)),"host and forged candidate blocked");
      foreach(bool selected in new[]{false,true}){
        var row=Player(2,'b',false);row["selected"]=selected;
        foreach(string name in new[]{"MOCK_HOST",null}){
          if(name==null)row.Remove("label");else row["label"]=name;
          var same=RosterResponse(list.Ticket);same["members"]=new[]{Player(1,'a',true),row};
          var roster=list.Decode(js.Serialize(same),state).Roster;
          Assert(roster.Identifiable(roster.Others[0])==selected,"missing or duplicate name needs explicit control marker");
          if(!selected)Assert(RejectSight(()=>binding.Choose(roster,roster.Others[0],state))&&!binding.Bound,
            "no binding by a slot alone");
        }
      }
      var unrelated=new SightBinding();
      Assert(RejectSight(()=>unrelated.Choose(players,players.Others[0],state)),"cannot transfer binding between runs");
      binding.Choose(players,players.Others[0],state);
      var query=new SightQuery(state,binding,false);
      Assert(query.Marker(123).EndsWith(":v:"+Alias('a')+":"+Alias('b'))&&!list.Current(state,binding),"both run-scoped identities sent, old roster invalid");
      var normal=query.Decode(js.Serialize(FrameResponse(query.Ticket)),state).Frame;
      Assert(binding.Matches(normal)&&normal.Current(state)&&normal.Shared==1&&!normal.Linked&&normal.Gap==167,"independent, unchained views with one shared NPC");
      Action<Obj>[] mutations={
        d=>d["status"]="fake",d=>d["version"]=2,d=>d["serial"]=1,d=>d["session"]="other",d=>d["mode"]="r",
        d=>d["raw"]="MOCK_SECRET",d=>d["main"]=Peer(1,'b',true),d=>d["other"]=Peer(2,'b',true),
        d=>d["other"]=Peer(1,'b',false),d=>d["other"]=Peer(3,'b',false),d=>d["other"]=Peer(2,'x',false),
        d=>d["sameRegion"]=false,d=>d["gap"]=-1,d=>d["linked"]=1,d=>d.Remove("gap"),d=>d["mutual"]=true,
        d=>((Obj)d["other"])["avatar"]=false,
        d=>d["mine"]=Region(false,Near('a',33)),d=>d["theirs"]=Region(false,Near('c',4),Near('c',5)),
        d=>d["theirs"]=Region(false,Near('c',121)),d=>d["theirs"]=Region(false,Near('c',-2)),
        d=>d["mine"]=Region(true,Near('d',8),Near('e',4)),d=>d["theirs"]=Region(false,Near('e',8,"hidden")),
        d=>((Obj)d["theirs"])["count"]=13,d=>((Obj)d["mine"])["count"]=1,d=>((Obj)d["mine"])["x"]=3
      };
      foreach(var change in mutations){
        var item=FrameResponse(query.Ticket);change(item);
        Assert(RejectSight(()=>query.Decode(js.Serialize(item),state)),"invalid field or inconsistent observation rejected");
      }
      foreach(string error in new[]{"host","users","busy","avatars","unbound","ambiguous","group","position","spatial","changed","incomplete","unavailable"}){
        var failure=new Obj{{"version",1},{"ticket",query.Ticket},{"mode","v"},{"session","30000-2"},{"serial",0},{"status",error}};
        Assert(RejectSight(()=>query.Decode(js.Serialize(failure),state)),"reject game response "+error);
      }
      var nameQuery=new SightQuery(state,binding,true);
      var named=nameQuery.Decode(js.Serialize(FrameResponse(nameQuery.Ticket,true)),state).Frame;
      var prompt=new SightReport(named.Theirs).Prompt();
      Assert(named.Mine.People[0].Label=="MOCK_SECRET_LEFT"&&named.Theirs.People[0].Label=="MOCK_RIGHT"
        &&!prompt.Contains("MOCK_")&&prompt.Contains("3 米内 0 个")&&prompt.Contains("至 8 米 1 个")&&prompt.Length<250,"local labels never enter bounded prompt");
      var stranger=FrameResponse(nameQuery.Ticket,true);
      stranger["mine"]=Region(true,Near('f',2,"OTHER"),Near('9',25,"OTHER"));
      var swapped=nameQuery.Decode(js.Serialize(stranger),state).Frame;
      Assert(swapped.Shared==0&&prompt==new SightReport(swapped.Theirs).Prompt(),"moving the player cannot affect companion context");
      stranger["theirs"]=Region(false,Near('e',10,"BAD\nTEXT"));
      Assert(RejectSight(()=>nameQuery.Decode(js.Serialize(stranger),state)),"reject multiline source labels");
      stranger["theirs"]=Region(true);stranger["sameRegion"]=false;stranger.Remove("gap");
      var remote=nameQuery.Decode(js.Serialize(stranger),state).Frame;
      Assert(remote.Gap==null&&remote.Theirs.Partial&&new SightReport(remote.Theirs).Local.Contains("看不全"),"different region has no distance and an incomplete view cannot assert safety");
      SightWire(named,false,false,0,false);
      SightWire(named,true,false,84,true);
      SightWire(named,true,false,85,false);
      SightWire(named,true,true,5,false);
      SightWire(SightDemo.Frame(1),true,false,0,false);
      binding.Clear();
      Assert(!binding.Matches(normal)&&!query.Current(state,binding)&&!binding.Bound,"forget rotates scope and invalidates prior frames");
    }
    static void SightFixtures(string path){
      string json=Environment.GetEnvironmentVariable("CAMPFIRE_TEST_VIEWS");
      if(String.IsNullOrEmpty(json))return;
      var sample=(Obj)js.DeserializeObject(json);
      var binding=new SightBinding();
      File.WriteAllText(path,js.Serialize(sample["party"]));
      var state=Party.Read(path);
      Func<string,SightResult> read=delegate(string name){
        var query=new SightQuery(state,binding,name=="named");
        var data=(Obj)sample[name];data["ticket"]=query.Ticket;
        return query.Decode(js.Serialize(data),state);
      };
      var roster=read("roster").Roster;
      var alternate=roster.Others.Find(r=>!r.IsAvatar);
      Assert(alternate!=null&&RejectSight(()=>binding.Choose(roster,alternate,state))&&!binding.Bound,
        "ordinary party member cannot be bound as an avatar");
      var temporary=new SightQuery(state,binding,false,roster,alternate);
      var diag=(Obj)sample["trial"];diag["ticket"]=temporary.Ticket;
      var comparison=temporary.Decode(js.Serialize(diag),state).Frame;
      Assert(comparison.Trial&&!binding.Matches(comparison)&&comparison.Other.Slot==2&&comparison.Shared>=1,
        "Lua fixture for temporary non-avatar comparison only");
      SightWire(comparison,true,false,0,false);
      binding.Choose(roster,roster.Others[0],state);
      var frame=read("frame").Frame;
      var second=read("named").Frame;
      var proof=new SightQuery(state,binding,frame);
      var verification=(Obj)sample["verified"];verification["ticket"]=proof.Ticket;
      Assert(proof.Decode(js.Serialize(verification),state).Verified&&proof.Marker(123).Contains(":k:"),
        "Lua confirms only the selected identities and no other view before sending");
      verification["mine"]=Region(false);
      Assert(RejectSight(()=>proof.Decode(js.Serialize(verification),state)),"identity receipt cannot carry observations");
      Assert(RejectSight(()=>new SightQuery(state,binding,comparison))&&RejectSight(()=>new SightQuery(state,binding,SightDemo.Frame(0))),
        "no verification lane from a trial or rehearsal");
      Assert(frame.Shared==1&&frame.Other.Slot==3&&frame.Other.Ref==binding.Friend&&frame.Theirs.People[0].Label==null,
        "Lua to desktop contract accepts only perspective records");
      Assert(second.Mine.People[0].Label=="MOCK_A"&&second.Theirs.People[0].Label=="MOCK_B"
        &&new SightReport(frame.Theirs).Prompt()==new SightReport(second.Theirs).Prompt(),"Lua fixture makes same anonymous prompt with labels");
      var journey=new SightWalk();
      journey.Add(frame);journey.Add(read("corner").Frame);journey.Add(read("blocked").Frame);
      Assert(journey.AwaySamples==2&&journey.Reunion==null,"actual Lua receipts behind wall cannot unlock a meeting");
      journey.Add(read("meet").Frame);
      Assert(journey.Reunion!=null&&journey.Reunion.AwaySamples==2&&journey.Reunion.Local.Contains("2 个")
        &&journey.Reunion.Prompt().Contains("3 米内 1 个")&&journey.Reunion.Prompt().Contains("至 8 米 1 个")
        &&!journey.Latest.Linked,"actual Lua receipts unlock an unchained reunion and exclude meeting-only contacts");
      SightWire(journey.Latest,true,false,45,true,journey.Reunion);
      File.WriteAllText(path,js.Serialize(sample["reloaded"]));
      state=Party.Read(path);
      var fresh=read("rebound").Frame;
      Assert(fresh.Other.Slot==4&&binding.Matches(fresh)&&!frame.Current(state)&&fresh.Current(state),"real Lua fixture reidentifies different slot after reload");
      var walk=new SightWalk();walk.Add(frame);walk.Add(fresh);
      Assert(walk.Samples==1&&walk.Theirs.Count==2&&walk.Mine.Count==2,"no prior visit carried across Lua load tokens");
    }
    static void SightMeetings(){
      var walk=new SightWalk();
      var main=new Avatar("MOCK_MAIN",1,true);
      var friend=new Avatar("MOCK_FRIEND",2,false);
      var mine=new FieldOfView(new List<Sighting>{new Sighting("MOCK_PLAYER_ONLY",3,"MOCK_NAME")},true);
      var empty=new FieldOfView(new List<Sighting>(),false);
      var theirs=new FieldOfView(new List<Sighting>{new Sighting("MOCK_A",31,"MOCK_A"),new Sighting("MOCK_B",81,"MOCK_B")},false);
      Func<int?,bool,bool,FieldOfView,SightFrame> make=(gap,linked,mutual,side)=>
        new SightFrame("MOCK_KEY","MOCK_SCOPE",main,friend,linked,gap,mine,side,false,mutual);
      var meet=make(30,true,true,mine);
      walk.Add(meet);walk.Add(make(79,false,false,mine));walk.Add(make(100,true,false,mine));walk.Add(meet);
      Assert(walk.AwaySamples==0&&walk.Reunion==null,"nearby, still linked or meeting without a prior leg creates no report");
      walk.Add(make(80,false,false,theirs));
      var next=new FieldOfView(new List<Sighting>{new Sighting("MOCK_A",30),new Sighting("MOCK_C",80)},false);
      walk.Add(make(null,false,false,next));
      walk.Add(make(30,false,false,mine));walk.Add(make(31,true,false,mine));
      Assert(walk.AwaySamples==2&&walk.Reunion==null,"near but not mutually visible never counts as a meeting");
      walk.Add(meet);
      var report=walk.Reunion;
      string body=report.Prompt();
      Assert(report.AwaySamples==2&&walk.AwaySamples==0&&report.Local.Contains("3 个")&&report.Local.Contains("分开")
        &&body.Contains("3 米内 1 个")&&body.Contains("至 8 米 1 个")&&body.Contains("至 12 米 1 个")
        &&!body.Contains("MOCK")&&!body.Contains("有遗漏")&&body.Contains("不能当作同时在场")&&body.Length<=280,
        "one per companion contact, nearest interval only, no player or meeting data");
      SightWire(meet,true,false,5,true,report);SightWire(meet,true,true,5,false,report);
      walk.Add(meet);walk.Add(meet);
      Assert(walk.Reunion==report&&walk.AwaySamples==0,"lingering together cannot repeat a reunion");
      walk.Add(make(90,false,false,new FieldOfView(new List<Sighting>(),true)));walk.Add(meet);
      Assert(walk.Reunion!=report&&walk.Reunion.AwaySamples==1&&walk.Reunion.Local.Contains("看不全")
        &&report.Prompt()==body,"new leg is separate and an incomplete view stays uncertain");
      walk.Clear();
      for(int i=0;i<140;i++)walk.Add(make(88,false,false,new FieldOfView(new List<Sighting>{new Sighting("MOCK_"+i,30)},false)));
      walk.Add(meet);
      Assert(walk.Reunion.Local.Contains("至少 128")&&walk.Reunion.Prompt().Contains("有遗漏"),"bounded reunion is visibly incomplete");
      var other=new Avatar("MOCK_DIFFERENT",2,false);
      walk.Add(new SightFrame("MOCK_KEY","MOCK_SCOPE",main,other,true,23,mine,empty,false,true));
      Assert(walk.Samples==1&&walk.Reunion==null&&walk.Theirs.Count==0,"identity change clears reports even at the same seat");
      var trial=new Avatar("MOCK_DIFFERENT",2,false,null,false,false);
      walk.Add(new SightFrame("MOCK_KEY","MOCK_SCOPE",main,trial,false,100,mine,theirs));
      walk.Add(new SightFrame("MOCK_KEY","MOCK_SCOPE",main,trial,true,20,mine,theirs,false,true));
      Assert(walk.Reunion==null&&walk.AwaySamples==0,"trial observations cannot generate a report");
      walk.Add(make(90,false,false,theirs));
      var snapshot=walk.Latest;
      walk.ForgetNames();
      Assert(walk.Latest!=snapshot&&walk.Latest.Observed==snapshot.Observed&&walk.Latest.Mine.People[0].Label==null
        &&walk.Latest.Theirs.People[0].Label==null&&walk.AwaySamples==1&&walk.Samples==1,"folding anonymizes both views without adding a sample");
      walk.Add(new SightFrame("MOCK_LOAD","MOCK_SCOPE",main,friend,true,23,mine,empty,false,true));
      Assert(walk.Reunion==null&&walk.AwaySamples==0&&walk.Theirs.Count==0,"a load invalidates an unfinished leg");
    }
    static void SightFiles(string path){
      string folder=Path.GetDirectoryName(path);
      string reference=Path.Combine(folder,"artifacts","V"+BuildInfo.Version,"CampfireObserver.pak");
      string target=Path.Combine(folder,"Mods","CampfireObserver.pak");
      string lab=Path.Combine(Path.GetDirectoryName(reference),"WalkLab","CampfireObserver.pak");
      var files=new ObserverFiles(folder,folder);
      File.WriteAllText(path,SceneState("30000-2",false,0));
      var view=new SightWindow(path,new SightBinding(),false,files);
      var root=(Grid)view.Content;
      var button=(Button)root.FindName("CheckFiles");
      Func<string,string> text=name=>((TextBlock)root.FindName(name)).Text;
      Action inspect=()=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      try{
        Assert(text("Status").Contains(BuildInfo.SightMod)&&button.Visibility==Visibility.Visible,
          "old mod detected without asking the game to sample a view");
        inspect();
        Assert(!Directory.Exists(Path.GetDirectoryName(target))&&!Directory.Exists(Path.GetDirectoryName(reference))&&text("EmptyTitle").Contains("参考包"),
          "missing reference does not create game or build folders");
        Directory.CreateDirectory(Path.GetDirectoryName(reference));Directory.CreateDirectory(Path.GetDirectoryName(target));
        byte[] fake=Encoding.ASCII.GetBytes("LSPK"+new string('M',45));
        File.WriteAllBytes(reference,fake);inspect();
        Assert(text("EmptyTitle").Contains("未找到")&&!File.Exists(target),"manual install only, absent target stays absent");
        File.WriteAllText(target,"short");inspect();
        Assert(files.Compare()==ObserverFiles.Result.Unreadable&&text("EmptyTitle").Contains("无法比较"),"invalid package is not treated as an old version");
        File.WriteAllBytes(target,fake);
        using(var locked=new FileStream(target,FileMode.Open,FileAccess.Read,FileShare.None)){
          inspect();Assert(text("EmptyTitle").Contains("无法比较"),"locked package produces safe local notice");
        }
        var stamp=File.GetLastWriteTimeUtc(target);
        inspect();
        Assert(text("EmptyTitle").Contains("一致")&&text("Status").Contains("无法据此判断")&&File.GetLastWriteTimeUtc(target)==stamp,
          "same bytes do not prove in-game activation or cause any write");
        RenderSight(root,"sight-files",732,520);
        fake[fake.Length-1]=(byte)'N';File.WriteAllBytes(reference,fake);inspect();
        Assert(text("EmptyTitle").Contains("不同")&&File.ReadAllBytes(target)[fake.Length-1]=='M'&&!text("Status").Contains(folder),
          "byte mismatch prompts a manual comparison, no overwrite or private directory in notice");
        Directory.CreateDirectory(Path.GetDirectoryName(lab));
        File.WriteAllBytes(lab,File.ReadAllBytes(target));inspect();
        Assert(files.Compare()==ObserverFiles.Result.WalkLab&&text("EmptyTitle").Contains("单步实验包")&&
          text("Status").Contains("无法据此判断")&&File.GetLastWriteTimeUtc(target)==stamp,
          "identify the optional lab reference without claiming that the native component is enabled");
        WaitForSight(view.Read());
        Assert(!File.Exists(Path.Combine(folder,"read-sight.txt"))&&text("EmptyHint").Contains(BuildInfo.SightMod),
          "choosing read on an older observer cannot place a request");
      }finally{
        view.Close();
        File.Delete(target);File.Delete(reference);File.Delete(lab);
        if(Directory.Exists(Path.GetDirectoryName(lab)))Directory.Delete(Path.GetDirectoryName(lab),false);
        foreach(string dir in new[]{Path.GetDirectoryName(target),Path.GetDirectoryName(reference),Path.Combine(folder,"artifacts")})
          if(Directory.Exists(dir))Directory.Delete(dir,false);
      }
    }
    static void SightRehearsal(string path){
      File.Delete(path);
      var walk=new SightWalk();
      var first=SightDemo.Frame(0);
      walk.Add(first);
      Assert(first.Shared==1&&walk.Theirs.Count==3&&walk.Mine.Count==2,"separate first-sighting counts");
      walk.Add(SightDemo.Frame(1));
      Assert(walk.Samples==2&&walk.Theirs.Count==3&&!walk.Theirs.First(walk.Latest.Theirs.People[0]),"losing sight does not invent contacts");
      walk.Add(SightDemo.Frame(2));
      Assert(walk.Theirs.Count==4&&walk.Mine.Count==2&&walk.Theirs.First(walk.Latest.Theirs.People[0]),"first sight for companion independent of player");
      walk.Add(SightDemo.Frame(3));
      Assert(walk.Samples==1&&walk.Theirs.Count==3,"simulated reload isolates history");
      var memory=new SightMemory();
      for(int i=0;i<140;i++)memory.Add(new FieldOfView(new List<Sighting>{new Sighting(i.ToString(),10)},false));
      Assert(memory.Capped&&memory.Count==128,"local encounter memory bounded");
      var view=new SightWindow(path,new SightBinding(),true,new ObserverFiles(Path.GetDirectoryName(path),Path.GetDirectoryName(path)));
      Assert(view.Title.Contains("V"+BuildInfo.Version)&&Assembly.GetExecutingAssembly().GetName().Version.ToString()==BuildInfo.Version+".0",
        "window and desktop build number agree");
      var root=(Grid)view.Content;
      Action<string> click=name=>((Button)root.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      Func<string,string> read=name=>((TextBlock)root.FindName(name)).Text;
      RenderSight(root,"sight-empty");
      Assert(read("Status").Contains("没有连接")&&!File.Exists(path),"empty view explains rehearsal without game data");
      click("ToggleDemo");
      Assert(view.CreateSurvey()==null&&((Button)root.FindName("Survey")).Visibility==Visibility.Collapsed,
        "offline scene has no route to the game comparison");
      Assert(read("Mode").Contains("合成")&&read("TheirCount")=="3 个角色"&&read("MineCount")=="2 个角色"
        &&read("Report").Contains("3 个")&&!read("Report").Contains("摊主"),"offline rehearsal labeled with companion-only report");
      RenderSight(root,"sight");
      var preview=view.CreatePreview();
      Assert(preview!=null&&!preview.Unchanged(),"demo window blocks actual model even from connected mode");preview.Close();
      var later=(CheckBox)root.FindName("Later");
      later.IsChecked=true;later.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
      var mine=(StackPanel)root.FindName("MineRows");
      var firstRow=(DockPanel)mine.Children[0];
      Assert(view.CreatePreview()==null&&read("TheirCount")==""&&read("TheirTotal")==""&&read("Report")==""
        &&((StackPanel)root.FindName("TheirRows")).Children.Count==0&&((Border)root.FindName("Sealed")).Visibility==Visibility.Visible
        &&!read("Connection").Contains("双方")&&((DockPanel)mine.Children[1]).Children.Count==3
        &&((TextBlock)((Border)firstRow.Children[1]).Child).Text=="01",
        "meeting-only mode hides names, counts, overlap, numbering and preview on both sides");
      RenderSight(root,"sight-later");
      click("OnPet");
      Assert(view.Rehearsal==null&&!((Button)root.FindName("OnPet")).IsEnabled,"sealed rehearsal cannot reveal the synthetic report on the pet");
      click("Next");
      Assert(read("TheirCount")==""&&read("Report")==""&&view.CreatePreview()==null,"a wall does not release the sealed view");
      later.IsChecked=false;later.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
      Assert(read("TheirCount")=="1 个角色"&&read("MineCount")=="2 个角色","occlusion visible on one side");
      later.IsChecked=true;later.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
      click("Next");
      Assert(((Border)root.FindName("Sealed")).Visibility==Visibility.Collapsed&&read("TheirCount")=="2 个角色",
        "mutual meeting opens the view automatically");
      Assert(read("Connection").StartsWith("同组跟随")&&read("Connection").Contains("2 个角色"),"reunion counts shared people");
      Assert(read("Speaker").Contains("分开时 2 次采样")&&read("Report").Contains("3 个")&&read("Report").Contains("分开"),
        "rehearsal meeting selects the outward report");
      RenderSight(root,"sight-meet",732,520);
      view.FitToWorkArea(new Size(620,456));
      var small=new Size(view.Width-18,view.Height-42);
      root.Measure(small);root.Arrange(new Rect(small));root.UpdateLayout();
      var status=(TextBlock)root.FindName("Status");
      Assert(view.Width<=620&&view.Height<=456&&root.LayoutTransform.Value.M11<1&&status.ActualHeight>0
        &&((Button)root.FindName("Preview")).ActualWidth>0,"compact work area keeps the footer available");
      view.FitToWorkArea(new Size(1200,760));
      var trip=view.CreatePreview();
      Assert(!trip.Unchanged()&&trip.Title.Contains("会合"),"no model for a synthetic reunion");trip.Close();
      click("Trip");
      Assert(!read("Speaker").Contains("会合")&&read("Report").Contains("2 个"),"rehearsal can switch to current view");
      click("Trip");click("Fold");
      Assert(!view.Folded&&read("Report").Contains("分开"),"no background mode for rehearsal");
      later.IsChecked=false;later.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
      click("Next");
      Assert(read("TheirInfo").Contains("队员 4")&&read("Time").Contains("第 1 次")&&((Button)root.FindName("Trip")).Visibility==Visibility.Collapsed,
        "new demo load forgets old count and reunion");
      click("Next");
      Assert(view.CreatePreview()==null&&read("Report")==""&&read("EmptyTitle").Contains("不在"),"missing avatar empties both views");
      click("Next");
      Assert(read("TheirCount").Contains("不完整")&&read("Report").Contains("看不全"),"incomplete demo signals uncertainty");
      click("ToggleDemo");view.Close();
      Assert(!File.Exists(Path.Combine(Path.GetDirectoryName(path),"read-sight.txt")),"rehearsal does not write game request");
    }
    static void SightReplay(string path){
      string rootDir=Path.GetDirectoryName(path),request=Path.Combine(rootDir,"read-sight.txt"),reply=Path.Combine(rootDir,"sight.json");
      var binding=new SightBinding();
      var view=new SightWindow(path,binding,true);
      var root=(Grid)view.Content;
      Func<string,Button> button=name=>(Button)root.FindName(name);
      Func<string,string> display=name=>((TextBlock)root.FindName(name)).Text;
      var repeat=(CheckBox)root.FindName("Repeat");
      var names=(CheckBox)root.FindName("Names");
      var later=(CheckBox)root.FindName("Later");
      var choice=(ComboBox)root.FindName("Choices");
      Func<string,Task,string> respond=delegate(string mode,Task job){
        string marker=File.ReadAllText(request);
        var pieces=marker.Split(':');
        Assert(pieces.Length==8&&pieces[5]==mode&&pieces[2]=="30000-2"&&pieces[4]==binding.Scope,"fixed sight marker "+mode);
        object data=mode=="r"?RosterResponse(pieces[1]):FrameResponse(pieces[1],mode=="n");
        File.WriteAllText(reply,js.Serialize(data));
        WaitForSight(job);
        Assert(!File.Exists(reply)&&!File.Exists(request),"matched request and response cleaned up");
        return marker;
      };
      File.WriteAllText(path,SceneState());
      respond("r",view.Read());
      Assert(!binding.Bound&&choice.Items.Count==1&&choice.SelectedIndex==-1&&!button("Observe").IsEnabled,"no implicit first candidate");
      RenderSight(root,"sight-choose");
      choice.SelectedIndex=0;
      Assert(later.Visibility==Visibility.Visible,"meeting-only mode available before choosing the avatar");
      respond("v",view.Read());
      Assert(binding.Bound&&display("TheirCount")=="2 个角色"&&names.IsChecked==false&&repeat.IsChecked==false,"anonymous one-shot is default");
      button("OnPet").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      Assert(view.Rehearsal==null,"actual game data cannot be passed to the rehearsal bubble");
      var original=view.CreatePreview();
      Assert(original.Unchanged(),"confirmed seat can open preview");
      names.IsChecked=true;
      respond("n",view.Read());
      Assert(!original.Unchanged(),"new sample invalidates previous preview");original.Close();
      RenderSight(root,"sight-live-mock",732,520);
      var exposed=view.CreatePreview();
      later.IsChecked=true;later.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
      Assert(names.IsChecked==false&&!names.IsEnabled&&!exposed.Unchanged()&&view.CreatePreview()==null
        &&display("TheirCount")==""&&display("Report")=="","meeting mode strips local labels and revokes preview");
      exposed.Close();
      respond("v",view.Read());
      Assert(view.CreatePreview()==null&&display("Report")==""&&!display("Connection").Contains("双方"),
        "unseen companion observation has no upload preview even in live mode");
      later.IsChecked=false;later.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
      Assert(names.IsEnabled&&names.IsChecked==false&&display("TheirCount")=="2 个角色","peek returns anonymous records only");
      names.IsChecked=true;
      WaitForSight(view.Tick(DateTime.UtcNow.AddMinutes(1)));
      Assert(!File.Exists(request),"no background polling without opt-in");
      repeat.IsChecked=true;repeat.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
      WaitForSight(view.Tick(DateTime.UtcNow));
      Assert(!File.Exists(request),"automatic sampling waits five seconds");
      respond("n",view.Tick(DateTime.UtcNow.AddSeconds(6)));
      var preview=view.CreatePreview();
      File.WriteAllText(path,SceneState("40000-4"));
      WaitForSight(view.Tick(DateTime.UtcNow));
      Assert(!preview.Unchanged()&&view.CreatePreview()==null&&repeat.IsChecked==false&&names.IsChecked==false
        &&display("Report")==""&&binding.Bound,"reload clears views and opt-ins but retains both role references");
      preview.Close();
      File.WriteAllText(path,SceneState());
      respond("v",view.Read());
      names.IsChecked=repeat.IsChecked=true;
      File.WriteAllText(path,SceneState("50000-6"));
      WaitForSight(view.Read());
      Assert(!File.Exists(request)&&view.CreatePreview()==null&&names.IsChecked==false&&repeat.IsChecked==false
        &&display("Report")=="","manual refresh cannot carry name/repeat permissions across a reload between ticks");
      File.WriteAllText(path,SceneState());
      respond("v",view.Read());
      var task=view.Read();
      File.WriteAllText(path,SceneState("50000-6"));
      WaitForSight(task);
      Assert(!File.Exists(request)&&display("Report")==""&&view.CreatePreview()==null,"lost state during request never returns stale observations");
      File.WriteAllText(path,SceneState());
      task=view.Read();
      var delayed=FrameResponse(File.ReadAllText(request).Split(':')[1]);
      File.WriteAllText(reply,js.Serialize(delayed));
      button("ToggleDemo").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      WaitForSight(task);
      Assert(!File.Exists(reply)&&!File.Exists(request)&&display("Mode").Contains("合成")&&display("TheirCount")=="3 个角色",
        "entering rehearsal cancels an arriving game receipt without overwriting the synthetic view");
      button("ToggleDemo").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      task=view.Read();
      File.WriteAllText(request,"different-marker");
      view.Close();
      WaitForSight(task);
      Assert(File.ReadAllText(request)=="different-marker"&&binding.Bound,"closing cancels read without deleting unrelated marker");
      File.Delete(request);
      view=new SightWindow(path,binding,false);root=(Grid)view.Content;
      respond("v",view.Read());
      var local=view.CreatePreview();
      Assert(!local.Unchanged(),"live game and local-only app still cannot send");local.Close();
      button("Forget").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      Assert(!binding.Bound&&view.CreatePreview()==null&&display("Report")=="","releasing pair invalidates observation and history");
      view.Close();
      Assert(Directory.GetFiles(rootDir).Length==1,"no local notes or transcript generated by sightings");
    }
    static void SightConfirmation(string path){
      string folder=Path.GetDirectoryName(path);
      string request=Path.Combine(folder,"read-sight.txt"),reply=Path.Combine(folder,"sight.json");
      foreach(var scenario in new[]{"ok","wrong","users","cancel","reload","dialog","stale"}){
        File.WriteAllText(path,SceneState());
        var current=Party.Read(path);
        var binding=new SightBinding();
        var list=new SightQuery(current,binding,false);
        var actors=list.Decode(js.Serialize(RosterResponse(list.Ticket)),current).Roster;
        binding.Choose(actors,actors.Others[0],current);
        var view=new SightWindow(path,binding,true);
        var job=view.Read();
        File.WriteAllText(reply,js.Serialize(FrameResponse(File.ReadAllText(request).Split(':')[1])));
        WaitForSight(job);
        var p=view.CreatePreview();
        using(var reader=new ScriptReader(0,delegate{}))
        using(var bytes=new MemoryStream())
        using(var writer=new StreamWriter(bytes,new UTF8Encoding(false)){AutoFlush=true})
        using(var client=new Astra()){
          client.AttachTestStreams(reader,writer);
          client.Check().GetAwaiter().GetResult();
          var answer=p.RequestReply(client);
          var parts=File.ReadAllText(request).Split(':');
          Func<string> wire=()=>Encoding.UTF8.GetString(bytes.ToArray());
          Assert(parts[5]=="k"&&parts[6]==binding.Lead&&parts[7]==binding.Friend&&wire().Contains("thread/start")
            &&!wire().Contains("turn/start"),"verify pair after simulated budget and before message "+scenario);
          var receipt=new Obj{{"ticket",parts[1]},{"mode","k"},{"session","30000-2"},{"serial",0},{"version",1},
            {"status","verified"},{"main",Peer(1,'a',true)},{"other",Peer(2,'b',false)}};
          if(scenario=="cancel"){File.WriteAllText(reply,js.Serialize(receipt));p.Close();}
          else if(scenario=="reload")File.WriteAllText(path,SceneState("70000-1"));
          else{
            if(scenario=="wrong")receipt["other"]=Peer(2,'f',false);
            if(scenario=="users")receipt["status"]="users";
            if(scenario=="dialog")receipt["status"]="busy";
            if(scenario=="stale"){
              foreach(byte[] raw in new[]{new byte[0],new byte[32769],new byte[]{0xff},Encoding.UTF8.GetBytes("[]")}){
                File.WriteAllBytes(reply,raw);
                WaitForSight(Task.Delay(170));
                Assert(!answer.IsCompleted&&File.Exists(request)&&File.Exists(reply)&&!wire().Contains("turn/start"),
                  "incomplete or malformed preexisting receipt cannot block the next valid one");
              }
              File.WriteAllText(reply,"{\"ticket\":\"no-match\"}");
              WaitForSight(Task.Delay(170));
              Assert(!answer.IsCompleted&&File.Exists(request)&&File.Exists(reply)&&!wire().Contains("turn/start"),
                "empty or unrelated previous response neither consumed nor approved");
            }
            File.WriteAllText(reply,js.Serialize(receipt));
          }
          bool failed=false,success=scenario=="ok"||scenario=="stale";
          try{WaitForSight(answer);}
          catch(Notice){failed=true;}
          catch(OperationCanceledException){if(scenario!="cancel")throw;failed=true;}
          Assert(failed!=success&&wire().Contains("turn/start")==success&&!wire().Contains("MOCK_")&&!wire().Contains(parts[1])
            &&!wire().Contains(parts[6])&&!File.Exists(request)&&!File.Exists(reply),
            "only verified report can reach a mock turn, with no identifying values "+scenario);
          if(scenario!="cancel")p.Close();
          Assert(!p.Unchanged(),"closed previews cannot be used again");
          if(!success&&scenario!="cancel")Assert(view.CreatePreview()==null,"verification failure clears earlier observations");
        }
        view.Close();
      }
    }
    static void SightBackground(string path){
      string folder=Path.GetDirectoryName(path);
      string request=Path.Combine(folder,"read-sight.txt"),reply=Path.Combine(folder,"sight.json");
      File.WriteAllText(path,SceneState());
      var w=new Companion(path);
      var flags=BindingFlags.NonPublic|BindingFlags.Instance;
      Func<string,object> field=name=>typeof(Companion).GetField(name,flags).GetValue(w);
      var pet=(Grid)w.Content;
      var sight=(Button)pet.FindName("SightBadge");
      var aside=(Button)pet.FindName("AsideBadge");
      var draft=(TextBox)pet.FindName("Input");
      var stop=(MenuItem)field("stopSight");
      var selection=(SightBinding)field("sight");
      DispatcherTimer clock=null;
      draft.Text="MOCK_UNSENT";
      try{
        Assert(sight.Visibility==Visibility.Collapsed&&stop.Visibility==Visibility.Collapsed&&field("sightWindow")==null
          &&!File.Exists(request),"no background sight controls or request on launch");
        var view=w.PrepareSight();
        var root=(Grid)view.Content;
        Func<string,Button> button=name=>(Button)root.FindName(name);
        Func<string,string> display=name=>((TextBlock)root.FindName(name)).Text;
        var repeat=(CheckBox)root.FindName("Repeat");
        var names=(CheckBox)root.FindName("Names");
        var choices=(ComboBox)root.FindName("Choices");
        Func<string,string> ticket=delegate(string mode){
          var pieces=File.ReadAllText(request).Split(':');
          Assert(pieces.Length==8&&pieces[5]==mode,"background request mode "+mode);
          return pieces[1];
        };
        Action<Task,Obj> answer=delegate(Task op,Obj body){
          File.WriteAllText(reply,js.Serialize(body));WaitForSight(op);
          Assert(!File.Exists(request)&&!File.Exists(reply),"only owned request and response removed");
        };
        var job=view.Read();
        var data=RosterResponse(ticket("r"));
        ((Obj[])data["members"])[1]["avatar"]=false;
        answer(job,data);
        Assert(!selection.Bound&&display("EmptyTitle").Contains("普通队员"),"offer comparison with no second avatar");
        choices.SelectedIndex=0;job=view.Read();
        data=FrameResponse(ticket("t"));data["mode"]="t";((Obj)data["other"])["avatar"]=false;
        answer(job,data);
        Assert(!selection.Bound&&view.CreatePreview()==null&&display("OtherHeading")=="队员对照"&&display("Report")==""
          &&((Border)root.FindName("Briefing")).Visibility==Visibility.Collapsed,"trial neither binds nor offers a report");
        var old=view.CreateSurvey();
        Assert(old!=null&&!((Button)((Grid)old.Content).FindName("Begin")).IsEnabled&&button("Survey").Visibility==Visibility.Visible,
          "perspective-only observer remains usable and cannot start a manual stream");
        old.Close();
        Assert(display("OtherHeading")=="队员对照"&&display("TheirCount").Length>0&&!File.Exists(request),
          "opening and dismissing a manual preview preserves the original view");
        view.Fold();WaitForSight(view.Tick(DateTime.UtcNow.AddMinutes(1)));
        Assert(!view.Folded&&!File.Exists(request),"trial cannot fold or become periodic");
        choices.SelectedIndex=-1;
        Assert(display("TheirCount")==""&&display("MineCount")=="","changing trial selection purges observations");
        button("Forget").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        job=view.Read();answer(job,RosterResponse(ticket("r")));
        choices.SelectedIndex=0;job=view.Read();answer(job,FrameResponse(ticket("v")));
        view.Fold();
        Assert(!view.Folded&&!button("Fold").IsEnabled,"fold requires an explicit repeat choice");
        names.IsChecked=true;job=view.Read();answer(job,FrameResponse(ticket("n"),true));
        repeat.IsChecked=true;repeat.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        var row=(DockPanel)((StackPanel)root.FindName("MineRows")).Children[0];
        Assert(((TextBlock)row.Children[row.Children.Count-1]).Text=="MOCK_SECRET_LEFT"&&button("Fold").IsEnabled,
          "named display before folding");
        view.Fold();
        row=(DockPanel)((StackPanel)root.FindName("MineRows")).Children[0];
        Assert(view.Folded&&view.CreatePreview()==null&&names.IsChecked==false&&repeat.IsChecked==true
          &&((TextBlock)row.Children[row.Children.Count-1]).Text=="附近角色"&&sight.Content.ToString()=="本机观察中"
          &&sight.Visibility==Visibility.Visible&&stop.Visibility==Visibility.Visible,"fold erases labels, disables model and exposes local badge");
        job=view.Tick(DateTime.UtcNow.AddSeconds(7));
        data=FrameResponse(ticket("v"));data["gap"]=23;data["mutual"]=true;data["linked"]=true;
        data["theirs"]=Region(false);
        answer(job,data);
        Assert(sight.Content.ToString()=="会合简报"&&display("Speaker").Contains("2 次采样")&&display("Report").Contains("2 个")
          &&draft.Text=="MOCK_UNSENT"&&aside.Visibility==Visibility.Collapsed&&field("server")==null&&field("aside")==null,
          "anonymous reunion badge does not speak, open a model or replace chat");
        aside.Visibility=Visibility.Visible;
        pet.Measure(new Size(w.Width,w.Height));pet.Arrange(new Rect(0,0,w.Width,w.Height));pet.UpdateLayout();
        Assert(sight.ActualHeight>0&&sight.TranslatePoint(new Point(0,0),pet).Y>=0&&
          sight.TranslatePoint(new Point(0,sight.ActualHeight),pet).Y<=aside.TranslatePoint(new Point(0,0),pet).Y,
          "combat and meeting badges both fit");
        Assert(w.PrepareSight()==view&&!view.Folded&&sight.Visibility==Visibility.Collapsed&&display("Speaker").Contains("会合"),
          "reopen same panel at the unread report");
        view.Fold();view.Resume(true);
        var preview=view.CreatePreview();
        Assert(preview.Unchanged()&&preview.Title.Contains("会合"),"reopening follows current consent");
        button("Trip").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(!preview.Unchanged()&&display("Report").Contains("没看见"),"switching to current view invalidates old preview");preview.Close();
        var later=(CheckBox)root.FindName("Later");
        later.IsChecked=true;later.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        job=view.Read();data=FrameResponse(ticket("v"));data["theirs"]=Region(false,Near('f',30));answer(job,data);
        preview=view.CreatePreview();
        Assert(preview!=null&&preview.Unchanged()&&preview.Title.Contains("会合")&&display("Speaker").Contains("上次会合")
          &&display("Report").Contains("2 个")&&display("TheirCount")==""&&button("Trip").Visibility==Visibility.Collapsed,
          "separating again only exposes the earlier completed report");
        preview.Close();
        RenderSight(root,"sight-unread",732,520);
        view.Fold();w.PrepareSight();
        preview=view.CreatePreview();
        Assert(!preview.Unchanged()&&button("Preview").Content.ToString()=="查看匿名内容","return to local mode revokes upload");preview.Close();
        view.Fold();
        File.WriteAllText(path,SceneState("30000-2",true));
        WaitForSight(view.Tick(DateTime.UtcNow.AddSeconds(7)));
        Assert(view.Folded&&sight.Content.ToString()=="观察已暂停"&&repeat.IsChecked==false&&display("Report")==""&&selection.Bound
          &&!File.Exists(request),"combat clears folded contents without changing identity");
        File.WriteAllText(path,SceneState());
        WaitForSight(view.Tick(DateTime.UtcNow.AddMinutes(2)));
        Assert(!File.Exists(request)&&repeat.IsChecked==false,"no silent restart after combat");
        stop.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert(field("sightWindow")==null&&sight.Visibility==Visibility.Collapsed&&aside.Visibility==Visibility.Visible
          &&stop.Visibility==Visibility.Collapsed&&draft.Text=="MOCK_UNSENT","stop affects only sight");
        view=w.PrepareSight();root=(Grid)view.Content;
        job=view.Read();answer(job,FrameResponse(ticket("v")));
        repeat=(CheckBox)root.FindName("Repeat");repeat.IsChecked=true;view.Fold();
        job=view.Tick(DateTime.UtcNow.AddSeconds(9));
        ticket("v");
        w.StopSight();WaitForSight(job);
        Assert(!File.Exists(request)&&field("sightWindow")==null&&selection.Bound,"stop cancels an in-flight folded request");
        view=w.PrepareSight();
        job=view.Read();answer(job,FrameResponse(ticket("v")));
        // Keep both native windows hidden and exercise the real DispatcherTimer
        // and the owned-window shutdown path without showing anything on screen.
        w.Visibility=Visibility.Hidden;w.ShowInTaskbar=false;view.ShowActivated=false;
        new WindowInteropHelper(w).EnsureHandle();view.Owner=w;
        new WindowInteropHelper(view).EnsureHandle();
        clock=(DispatcherTimer)typeof(SightWindow).GetField("monitor",flags).GetValue(view);
        ((CheckBox)((Grid)view.Content).FindName("Repeat")).IsChecked=true;
        clock.Interval=TimeSpan.FromMilliseconds(35);
        view.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        view.Fold();
        typeof(SightWindow).GetField("nextRead",flags).SetValue(view,DateTime.UtcNow.AddSeconds(-1));
        WaitForSight(UntilSight(()=>File.Exists(request)));
        data=FrameResponse(ticket("v"));data["gap"]=16;data["mutual"]=true;
        File.WriteAllText(reply,js.Serialize(data));
        WaitForSight(UntilSight(()=>sight.Content!=null&&sight.Content.ToString()=="会合简报"));
        Assert(clock.IsEnabled&&view.Folded&&!w.IsVisible&&!view.IsVisible&&!File.Exists(reply)&&!File.Exists(request)
          &&draft.Text=="MOCK_UNSENT"&&aside.Visibility==Visibility.Visible,
          "timer can complete a meeting while both native test windows remain hidden");
      }finally{w.Close();}
      Assert(!selection.Bound&&field("sightWindow")==null&&!clock.IsEnabled&&Directory.GetFiles(folder).Length==1,
        "exit clears pair, hidden view and requests without writing a diary");
    }
    static void SightTests(){
      string folder=Directory.CreateDirectory("mock-sight-"+Guid.NewGuid().ToString("N")).FullName;
      string path=Path.Combine(folder,"state.json");
      var previous=SynchronizationContext.Current;
      try{
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        SightContract(path);SightFixtures(path);SightMeetings();SightFiles(path);SightRehearsal(path);SightReplay(path);
        SightBackground(path);SightConfirmation(path);SurveyTests(path);
      }finally{
        SynchronizationContext.SetSynchronizationContext(previous);
        foreach(string name in new[]{"state.json","read-sight.txt","sight.json"})File.Delete(Path.Combine(folder,name));
        Directory.Delete(folder,false);
      }
    }
  }
}
