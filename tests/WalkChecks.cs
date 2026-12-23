using System;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Obj=System.Collections.Generic.Dictionary<string,object>;

namespace Campfire {
  partial class Check {
    // Native integration uses the offline channel exclusively. None of the
    // checks may acquire the mapping used by the regular desktop build.
    static void ReplayWalk(SightWindow view,string scratch){
      var scenario=Environment.GetEnvironmentVariable("CAMPFIRE_TEST_WALK");
      if(String.IsNullOrEmpty(scenario)||!WalkLease.Channel.StartsWith(@"Local\Campfire.Test."))
        throw new Exception("missing private walking channel");
      ((CheckBox)((Grid)view.Content).FindName("Later")).IsChecked=false;
      var panel=view.CreateJourney();
      if(panel==null)throw new Exception("missing walk panel "+((TextBlock)((Grid)view.Content).FindName("EmptyHint")).Text+" / "+
        ((TextBlock)((Grid)view.Content).FindName("Status")).Text);
      panel.Owner=view;panel.ShowActivated=false;new WindowInteropHelper(panel).EnsureHandle();
      var root=(Grid)panel.Content;
      Action<string> click=n=>((Button)root.FindName(n)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      Func<string,string> label=n=>((TextBlock)root.FindName(n)).Text;
      var walk=(CheckBox)root.FindName("Walk");
      if(!walk.IsEnabled||walk.IsChecked!=false||walk.Visibility!=Visibility.Visible)throw new Exception("walk must default off");
      if(scenario=="inspect"||scenario=="badcamera"||scenario=="inspectpad"){
        var probe=(Button)root.FindName("Probe");
        if(!probe.IsEnabled||probe.Visibility!=Visibility.Visible)throw new Exception("missing diagnostic");
        click("Probe");WaitForSight(panel.Current,30000);
        int phase=scenario=="inspect"?24:scenario=="badcamera"?20:12;
        if(!label("Status").Contains(WalkLease.InspectionLabel(phase))||walk.IsChecked==true||!walk.IsEnabled||
          !probe.IsEnabled||panel.Watching||panel.Requesting||!label("Counter").Contains("订阅请求 0")||
          File.Exists(Path.Combine(scratch,"read-sight.txt"))||((Button)root.FindName("Go")).IsEnabled)
          throw new Exception("diagnostic "+scenario+" "+label("Status"));
        panel.Close();return;
      }
      walk.IsChecked=true;walk.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
      click("Look");WaitForSight(panel.Current);
      if(!((Button)root.FindName("Go")).IsEnabled)throw new Exception("no route "+label("Status"));
      click("Go");
      if(scenario=="cancel"){
        WaitForSight(UntilSight(()=>panel.BadgeText.Contains("正在试走")));
        WaitForSight(System.Threading.Tasks.Task.Delay(100));click("Stop");
      }else if(scenario=="freeze"){
        WaitForSight(UntilSight(()=>panel.BadgeText.Contains("正在试走")));
        Thread.Sleep(380);
      }
      WaitForSight(panel.Current,30000);
      string status=label("Status");
      bool expected=scenario=="straight"||scenario=="bend"||scenario=="side"||scenario=="rotated";
      if(panel.Watching||walk.IsChecked!=false||!label("Counter").Contains("订阅请求 0")||
         status.Contains("已核实这一段")!=expected||File.Exists(Path.Combine(scratch,"read-sight.txt")))
        throw new Exception("walk verdict "+scenario+" "+status+" "+label("Counter"));
      if(scenario=="otherpad"&&!status.Contains(WalkLease.Label(12))||
         (scenario=="prekey"||scenario=="preclick")&&!status.Contains(WalkLease.Label(9))||
         scenario=="early"&&!status.Contains(WalkLease.Label(7)))
        throw new Exception("wrong pre-flight stop "+scenario+" "+status);
      if(!expected&&!status.Contains("未接管")&&!status.Contains("停止")&&!status.Contains("已撤回")&&!status.Contains("试走结束")&&!status.Contains("许可")&&
          !status.Contains("已交还")&&!status.Contains("中断")&&!status.Contains("路线")&&!status.Contains("组件"))
        throw new Exception("unknown stop "+scenario+" "+status);
      panel.Close();
    }
    static string WalkState(){
      var row=(Obj)js.DeserializeObject(JourneyState());
      row["stepWatch"]=row["walkLab"]=1;
      return js.Serialize(row);
    }
    static void WalkTests(string path){
      File.WriteAllText(path,JourneyState());
      var binding=new SightBinding();var state=Party.Read(path);var frame=SurveyFrame(state,binding);
      var normal=new JourneyWindow(null,path,binding,frame);
      Assert(!state.SupportsWalk&&((CheckBox)((Grid)normal.Content).FindName("Walk")).Visibility==Visibility.Collapsed,
        "normal observer has no walking control");
      Assert(((Button)((Grid)normal.Content).FindName("Probe")).Visibility==Visibility.Collapsed,
        "no optional experimental checks in a normal observer");
      normal.Close();
      var old=new TrailOffer(frame,state,binding);old.Accept(new TrailOptions(OfferData()));
      Assert(RejectSight(()=>new GameTrail(path,binding,frame,false,true))&&
        RejectSight(()=>new RouteGuide(old.Pair,true,state,binding,old,true)),"observer cannot be upgraded by the desktop");
      foreach(var invalid in new object[]{0,2,true,"1",null}){
        var bad=(Obj)js.DeserializeObject(WalkState());bad["walkLab"]=invalid;
        File.WriteAllText(path,js.Serialize(bad));
        Assert(!Party.Read(path).SupportsWalk,"walk capability is a single exact integer");
      }
      foreach(string required in new[]{"routeGuide","stepWatch","trailChoice"}){
        var bad=(Obj)js.DeserializeObject(WalkState());bad.Remove(required);
        File.WriteAllText(path,js.Serialize(bad));
        Assert(!Party.Read(path).SupportsWalk,"walk requires "+required);
      }
      File.WriteAllText(path,WalkState());state=Party.Read(path);
      Assert(state.SupportsWalk&&WalkLease.Channel.StartsWith(@"Local\Campfire.Test."),"testing cannot reach live channel");
      var offer=new TrailOffer(frame,state,binding);
      offer.Accept(new TrailOptions(OfferData()));
      var route=new RouteGuide(offer.Pair,true,state,binding,offer,true);
      var trip=new GameTrail(path,binding,frame,false,true);
      Assert(route.Pilot&&route.Decision&&route.WatchStep&&trip.Current,"lab only under a current decision");
      Assert(RejectSight(()=>new GameTrail(path,binding,frame,true,true))&&
        RejectSight(()=>new RouteGuide(frame,true,state,binding,null,true)),"no hint or manual look as a control path");
      var trial=new SightBinding();var guest=SurveyFrame(state,trial,true);
      Assert(RejectSight(()=>new GameTrail(path,trial,guest,false,true))&&
        RejectSight(()=>new RouteGuide(guest,true,state,trial,null,true)),"ordinary members are outside the lab");
      var req=new SightQuery(state,binding,route,false,false);
      Assert(req.Marker(100).Split(':').Length==9,"request for a proposal never grants motion");
      var proof=req.Decode(js.Serialize(GuideReply(req.Ticket,"x",RouteData())),state).Route;
      typeof(RouteGuide).GetProperty("Latest",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)
        .SetValue(route,proof,null);
      var marker=new SightQuery(state,binding,route,true,false,true).Marker(101);
      Assert(marker.Contains(":j:")&&marker.EndsWith(":"+offer.Run+":3")&&
        RejectSight(()=>new SightQuery(state,binding,route,true,false,false))&&
        RejectSight(()=>new SightQuery(state,binding,route,true,true,true)),"exactly one decision watch mode can arm");
      var dry=new RouteGuide(offer.Pair,true,state,binding,offer,true,true);
      typeof(RouteGuide).GetProperty("Latest",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)
        .SetValue(dry,proof,null);
      Assert(new SightQuery(state,binding,dry,true,false,true).Marker(102).EndsWith(":"+offer.Run+":4")&&
        RejectSight(()=>new RouteGuide(offer.Pair,true,state,binding,offer,false,true))&&
        RejectSight(()=>new SightQuery(state,binding,dry,true,true,true)),"diagnostic cannot become an ordinary watch or a hint");
      var panel=new JourneyWindow(null,path,binding,frame);
      var body=(Grid)panel.Content;
      Func<string,CheckBox> box=n=>(CheckBox)body.FindName(n);
      Func<string,string> label=n=>((TextBlock)body.FindName(n)).Text;
      Assert(box("Walk").Visibility==Visibility.Visible&&box("Walk").IsChecked==false&&box("Walk").IsEnabled,
        "even the lab never opts in on open");
      var inspect=(Button)body.FindName("Probe");
      Assert(inspect.Visibility==Visibility.Visible&&inspect.IsEnabled&&label("Help").Contains("只检查"),
        "offer a passive test before accepting a walking experiment");
      DrawPanel(body,"walk-check",760,612);
      inspect.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      Assert(!inspect.IsEnabled&&!box("Walk").IsEnabled&&!panel.Watching&&!panel.Requesting&&
        label("Counter").Contains("订阅请求 0")&&label("Preview").Contains("不会创建虚拟手柄"),
        "diagnostic is cancellable and never becomes a journey");
      ((Button)body.FindName("Stop")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      WaitForSight(panel.Current);
      Assert(inspect.IsEnabled&&box("Walk").IsEnabled&&box("Walk").IsChecked==false&&
        !File.Exists(Path.Combine(Path.GetDirectoryName(path),"read-sight.txt"))&&
        !((Button)body.FindName("Go")).IsEnabled,"abort a diagnostic without granting movement");
      box("Hint").IsChecked=box("Continue").IsChecked=true;
      box("Walk").IsChecked=true;box("Walk").RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
      Assert(!box("Hint").IsEnabled&&!box("Continue").IsEnabled&&box("Continue").IsChecked==false&&
        box("Hint").IsChecked==false&&label("Help").Contains("F7")&&label("Privacy").Contains("真实角色"),
        "the player sees the effect before approving a one-shot walk");
      Assert(inspect.Visibility==Visibility.Collapsed,"a request for motion never shares a button with the passive check");
      DrawPanel(body,"walk-ready",760,612);
      box("Walk").IsChecked=false;box("Walk").RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
      Assert(label("Origin").Contains("由你操作")&&box("Continue").IsEnabled&&box("Hint").IsEnabled,
        "leave experimental mode without restoring another consent");
      panel.Close();
      File.WriteAllText(path,JourneyState());
      Assert(!trip.Current&&!route.Matches(Party.Read(path),binding),"a downgrade always cancels");
      WalkChannel(offer.Run);
      CleanupWalkMarker(path);
      PlaybackTests();
    }
    static void CleanupWalkMarker(string state){
      string sample=Path.Combine(Path.GetDirectoryName(state),"mock-cleanup-request.txt");
      var remove=typeof(SightQuery).GetMethod("RemoveMine",
        System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static);
      string key=Guid.NewGuid().ToString("N");
      Action clean=()=>remove.Invoke(null,new object[]{sample,key,224});
      File.WriteAllText(sample,key);
      using(var hold=new FileStream(sample,FileMode.Open,FileAccess.Read,FileShare.Read)){
        clean();
        Assert(File.Exists(sample),"held request does not block the desktop indefinitely");
      }
      File.WriteAllText(sample,"other");
      clean();
      Assert(File.ReadAllText(sample)=="other","never clean up a replacement request");
      File.WriteAllText(sample,key);
      using(var hold=new FileStream(sample,FileMode.Open,FileAccess.Read,FileShare.Read))
      using(var opened=new ManualResetEventSlim()){
        var reader=new Thread(new ThreadStart(delegate{opened.Set();Thread.Sleep(4);hold.Close();}));
        reader.Start();opened.Wait();clean();reader.Join();
      }
      Assert(!File.Exists(sample),"clean own request even when the last read overlapped stop");
    }
    static void PlaybackTests(){
      var album=WalkAlbum.Read();
      var window=new WalkReplayWindow();
      var body=(Grid)window.Content;
      var option=(ComboBox)body.FindName("Scene");
      var track=(Slider)body.FindName("Progress");
      Func<string,string> label=n=>((TextBlock)body.FindName(n)).Text;
      Action<string> click=n=>((Button)body.FindName(n)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      Assert(album.Length==15&&option.SelectedIndex==1&&!window.Playing,"a read-only gallery opens on the recorded side route");
      DrawPanel(body,"walk-replay",854,582);
      for(int i=0;i<album.Length;i++){
        option.SelectedIndex=i;
        var scene=album[i];
        Assert(track.Value==scene.End.Time&&label("Power").EndsWith(" 0%")&&
          label("Phase").Contains(scene.Arrived?"目标":"停止")&&label("Verdict")==scene.Verdict,
          "playback ends neutral "+scene.Code);
        track.Value=0;
        Assert(label("Power").Contains("45%")&&label("Distance").Contains("0.00")&&!window.Playing,
          "scrub back to actual first input "+scene.Code);
        track.Value=track.Maximum/2;
        Assert(((Image)body.FindName("Map")).Source!=null&&label("Phase").Contains("方向")&&
          !label("Time").StartsWith("0.00"),"scrub middle "+scene.Code);
        if(i==2)DrawPanel(body,"walk-bend",854,582);
        track.Value=track.Maximum;
        if(i==10)DrawPanel(body,"walk-stop",854,582);
        if(i==3)DrawPanel(body,"walk-turned",854,582);
        var detail=(TextBlock)body.FindName("Reason");
        Assert(detail.TranslatePoint(new Point(0,detail.ActualHeight),body).Y<468,"details fit "+scene.Code);
      }
      click("Next");Assert(option.SelectedIndex==0,"next wraps");
      click("Previous");Assert(option.SelectedIndex==14,"previous wraps");
      click("Play");Assert(window.Playing&&track.Value==0,"play from neutral end restarts at origin");
      click("Speed");WaitForSight(UntilSight(()=>!window.Playing));
      Assert(track.Value==track.Maximum&&label("Power").Contains(" 0%"),"clock pauses at final measurement");
      click("Play");click("Play");Assert(!window.Playing,"pause is immediate");
      click("Play");click("Next");Assert(!window.Playing,"changing scenarios halts playback");
      click("Play");window.Close();Assert(!window.Playing,"closing stops the local timer");
      foreach(string invalid in new[]{"","0 0 0 0 0 5","0 0 0 0 0 6","0 0 0 33000 0 5","0 0 0 13000 0 5 extra"})
        Assert(RejectSight(()=>new WalkSample(invalid,null)),"reject malformed playback data");
    }
    static void WalkChannel(string run){
      foreach(var bad in new[]{null,"",new string('a',31),new string('F',32),"../stride.txt"}){
        using(var time=new CancellationTokenSource())
          Assert(RejectSight(()=>new WalkLease(bad,time,()=>true,delegate{})),"invalid run cannot allocate a lease");
      }
      using(var time=new CancellationTokenSource())
        Assert(RejectSight(()=>new WalkLease(run,time,()=>false,delegate{})),"no initial authorization");
      foreach(var phase in new[]{2,3,4,5,6,12,24,-1,-2,-3,-4}){
        using(var timeout=new CancellationTokenSource())
        using(var check=new WalkLease(run,timeout,()=>true,delegate{},true))
        using(var file=MemoryMappedFile.OpenExisting(WalkLease.Channel))
        using(var view=file.CreateViewAccessor(0,WalkLease.Size)){
          Assert(view.ReadInt32(0)==WalkLease.ProbeMagic&&view.ReadInt32(0)!=WalkLease.Magic&&!check.Landed,
            "diagnostic handshake is separate "+phase);
          view.Write(48,phase==-3?0:44);view.Write(52,phase<0?24:phase);
          view.Write(56,WalkLease.Now-(phase==-2?1000:0));view.Write(64,phase==-1?1:0);
          if(phase==-4)view.Write(0,WalkLease.Magic);
          WaitForSight(UntilSight(()=>timeout.IsCancellationRequested));
          Assert(check.Inspected==(phase==24)&&!check.Landed&&(check.Failure==null)==(phase==24)&&
            view.ReadInt32(0)==0&&view.ReadInt64(8)==0,"only zero-output, timely diagnostic can pass "+phase);
        }
      }
      foreach(var stage in new[]{6,7,8,9,10,11,12,13,14,15,16,17,18,19,20,21,22,23,24,99,-1,-2,-3,-4,-5,-6}){
        bool allowed=true;
        using(var time=new CancellationTokenSource())
        using(var guard=new WalkLease(run,time,()=>allowed,delegate{}))
        using(var memory=MemoryMappedFile.OpenExisting(WalkLease.Channel))
        using(var port=memory.CreateViewAccessor(0,WalkLease.Size)){
          byte[] field=new byte[32];port.ReadArray(16,field,0,field.Length);
          Assert(port.ReadInt32(0)==WalkLease.Magic&&port.ReadInt32(4)>0&&port.ReadInt64(8)>0&&
            Encoding.ASCII.GetString(field)==run&&port.ReadInt32(48)==0,"lease has only the run, clock and process handshake");
          if(stage==6)Assert(RejectSight(()=>new WalkLease(run,time,()=>true,delegate{})),"concurrent lease refused");
          Action<int,int> reply=(phase,frames)=>{
            port.Write(48,801);port.Write(52,phase);port.Write(56,WalkLease.Now);port.Write(64,frames);
          };
          reply(3,0);WaitForSight(UntilSight(()=>guard.Phase==3||time.IsCancellationRequested));
          Assert(!time.IsCancellationRequested&&!guard.Landed,"ready does not mean moved");
          if(stage==6){
            reply(5,5);WaitForSight(UntilSight(()=>guard.Phase==5||time.IsCancellationRequested));reply(6,12);
          }else if(stage>0)reply(stage,0);
          else if(stage==-1)allowed=false;
          else if(stage==-2)port.Write(48,802);
          else if(stage==-3)port.Write(56,WalkLease.Now+10000);
          else if(stage==-4)reply(6,0);
          else if(stage==-5)reply(3,11);
          else if(stage==-6)port.Write(56,WalkLease.Now-300);
          WaitForSight(UntilSight(()=>time.IsCancellationRequested||guard.Landed));
          Assert(guard.Landed==(stage==6)&&time.IsCancellationRequested!=(stage==6)
            &&(guard.Failure==null)==(stage==6)&&port.ReadInt32(0)==0&&port.ReadInt64(8)==0,
            "terminal or invalid peer revokes immediately "+stage);
          guard.Revoke();
        }
      }
    }
  }
}
