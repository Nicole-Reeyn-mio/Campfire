using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace Campfire {
  partial class Check {
    static void FinishScout(ScoutTrip trip){
      for(int i=0;i<125&&trip.Running;i++){
        int cell=trip.Cat;
        trip.Tick();
        if(trip.Cat==trip.Player||trip.Wall(trip.Cat)||BoardRound.Distance(cell,trip.Cat)>1)
          throw new Exception("scout moved outside the route");
        if((!trip.Finished||!trip.AtCamp)&&trip.Report!=null)
          throw new Exception("disclosed sightings before reunion");
        if(trip.Trail.Count>BoardRound.Size*2)throw new Exception("unlimited scouting");
      }
      if(trip.Running)throw new Exception("scout run failed to stop");
    }
    static void ScoutTests(){
      foreach(int goal in new[]{ScoutTrip.Pine,ScoutTrip.Brook}){
        var trip=new ScoutTrip(Outing.Fork);
        Assert(trip.Pick==ScoutTrip.Brook&&!trip.Running&&trip.AtCamp&&trip.CampCount==1,
          "shorter route suggested without moving");
        Assert(trip.Select(goal)&&trip.Pick==goal&&trip.Start(false),"player chooses one observation point");
        Assert(!trip.Select(goal)&&!trip.Start(true),"ignore stale double tap while scout moves");
        FinishScout(trip);
        Assert(trip.Visited&&!trip.Finished&&trip.Cat==goal&&trip.Gap>80&&trip.Separated&&trip.Report==null
          &&!trip.Note.Contains("身影"),"visiting the point does not reveal its people");
        Assert(!trip.Select(goal==ScoutTrip.Pine?ScoutTrip.Brook:ScoutTrip.Pine)&&trip.ComeBack(),
          "one observation point only then explicit return");
        FinishScout(trip);
        Assert(trip.Report!=null&&trip.Gap<=30&&trip.AtCamp&&trip.Finished&&trip.Report.AwaySamples>1,
          "multiple outbound and return snapshots qualify at reunion");
        int count=goal==ScoutTrip.Pine?2:1;
        Assert(trip.Report.Local.Contains(count+" 个")&&trip.Report.Prompt().Contains("3 米内 "+count+" 个")
          &&trip.Report.Prompt().Contains("8 米至 12 米 0 个")&&!trip.Report.Local.Contains("camp-only"),
          "different routes surface only distinct companion sightings "+count);
        Assert(!trip.Start(true)&&!trip.ComeBack(),"completed scouting never chains");
        var straight=new ScoutTrip(Outing.Fork);
        straight.Select(goal);straight.Start(true);FinishScout(straight);
        Assert(straight.Report.Local==trip.Report.Local,"automatic and manual scouting agree");
        var vacant=new ScoutTrip(Outing.Empty);
        vacant.Select(goal);vacant.Start(true);FinishScout(vacant);
        Assert(vacant.Report.Local.Contains("没看见")&&vacant.CampCount==1&&vacant.Report.Prompt().Contains("3 米内 0 个")
          &&vacant.Report.Prompt().Contains("至 8 米 0 个")&&vacant.Report.Prompt().Contains("至 12 米 0 个"),
          "nearby camp contact cannot become a companion discovery");
        var danger=new ScoutTrip(Outing.Alarm);danger.Select(goal);danger.Start(true);FinishScout(danger);
        int stuck=danger.Cat;
        Assert(danger.Alarm&&!danger.Finished&&!danger.Visited&&!danger.ComeBack()&&!danger.Select(goal)&&!danger.Start(true),
          "encounter blocks automatic advance, return and attack");
        danger.Tick();danger.Halt();
        Assert(danger.Cat==stuck&&danger.Report==null,"alarm cannot be overridden by extra ticks");
      }
      var fall=new ScoutTrip(Outing.Rockfall);
      int old=fall.Pick;
      fall.Start(true);FinishScout(fall);
      Assert(fall.Rock>=0&&fall.Wall(fall.Rock)&&fall.Trail.Count==3&&fall.Cat!=fall.Rock&&!fall.Visited&&fall.Pick==-1,
        "new rock stops the trip before entering the tile");
      Assert(!fall.Select(old)&&!fall.Running,"cannot teleport across a cut route");
      fall.Suggest();
      Assert(fall.Pick==ScoutTrip.Pine&&fall.Pick!=old&&!fall.Route.Contains(fall.Rock)&&!fall.Running,"reroute only on demand");
      fall.Start(true);FinishScout(fall);
      Assert(fall.Report!=null&&fall.Report.Local.Contains("2 个"),"replanned path reaches a meeting");
      var early=new ScoutTrip(Outing.Fork);early.Start(true);early.Tick();early.Tick();
      Assert(!early.AtCamp&&!early.Separated&&early.ComeBack(),"recall before a qualifying separation");
      FinishScout(early);
      Assert(early.AtCamp&&early.Report==null&&early.Note.Contains("没走远"),"early return cannot invent a report");
      foreach(Outing scene in Enum.GetValues(typeof(Outing))){
        for(int i=0;i<22;i++){
          var w=new ScoutTrip(scene);w.Start(true);
          for(int j=0;j<i;j++)w.Tick();
          w.Halt();int here=w.Cat;
          for(int j=0;j<24;j++)w.Tick();
          if(w.Running||w.Cat!=here||w.Pick!=-1||w.Route.Count!=0)throw new Exception("scout kept a route after halt");
        }
      }
      Assert(true,"88 timed recalls leave no delayed steps");
      var window=new PracticeWindow{ShowActivated=false,ShowInTaskbar=false};
      new WindowInteropHelper(window).EnsureHandle();
      var root=(Grid)window.Content;
      Func<string,Button> button=n=>(Button)root.FindName(n);
      Func<string,string> label=n=>((TextBlock)root.FindName(n)).Text;
      Action<string> click=n=>button(n).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      var choices=(ComboBox)root.FindName("Scenes");
      var board=(PracticeBoard)((Viewbox)root.FindName("Map")).Child;
      Action finish=delegate{for(int i=0;i<50;i++)window.Advance();};
      click("Switch");
      Assert(choices.Items.Count==4&&window.Lesson==null&&window.Trip!=null&&!window.Ticking&&window.Rehearsal==null,
        "scouting board opens paused");
      DrawPanel(root,"scout");
      board.Choose(ScoutTrip.Pine);click("Confirm");finish();
      Assert(window.Trip.Visited&&window.Trip.Report==null&&window.Rehearsal==null&&label("Points")=="暂保密"&&button("End").IsEnabled,
        "no report bubble at destination");
      DrawPanel(root,"scout-arrival");
      click("End");finish();
      Assert(window.Trip.Finished&&label("Note").Contains("2 个")&&label("Speaker")=="会合简报"&&window.Rehearsal==null,
        "explicit return uses isolated report, no automatic bubble");
      DrawPanel(root,"scout-meeting");
      click("ShowRound");
      Assert(window.Trip.Report==null&&window.Trip.Trail.Count==0&&!window.Ticking&&window.Trip.Pick==ScoutTrip.Brook,
        "second route starts with empty memory and independent approval");
      click("ShowRound");finish();
      Assert(window.Trip.Report.Local.Contains("1 个")&&!label("Note").Contains("2 个"),"no prior route leaks into next report");
      choices.SelectedIndex=(int)Outing.Rockfall;click("ShowRound");finish();
      Assert(!window.Ticking&&window.Trip.Rock>=0&&window.Trip.Report==null,"WPF shows blocked route and resets last trip");
      DrawPanel(root,"scout-rock");
      choices.SelectedIndex=(int)Outing.Alarm;click("ShowRound");finish();
      Assert(!window.Ticking&&window.Trip.Alarm&&!button("End").IsEnabled&&!button("Confirm").IsEnabled,"encounter stops WPF route");
      DrawPanel(root,"scout-alert");
      click("Switch");Assert(choices.Items.Count==8&&window.Trip==null&&window.Lesson!=null&&!window.Ticking&&label("Speaker")=="黑猫的打算",
        "switching boards clears movement intent");
      click("Switch");click("ShowRound");
      for(int j=0;j<5;j++)window.Advance();
      click("End");finish();
      Assert(window.Trip.AtCamp&&window.Trip.Finished&&window.Trip.Report!=null&&!window.Ticking,"recall replaces remaining steps with a fresh return path");
      window.CanRehearse=false;click("Restart");click("ShowRound");finish();click("Confirm");
      Assert(!button("Confirm").IsEnabled&&window.Rehearsal==null,"busy desktop response cannot be replaced by a scouting report");
      window.CanRehearse=true;click("Restart");click("ShowRound");finish();
      var text=window.Trip.Report.Local;click("Confirm");
      Assert(text==window.Rehearsal&&text.Contains("1 个")&&!window.Ticking,"only the synthetic reunion can go to the cat");
    }
  }
}
