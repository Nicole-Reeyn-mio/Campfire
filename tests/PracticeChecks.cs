using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Campfire {
  partial class Check {
    static void DrawPanel(Grid root,string name,int width=858,int height=586){
      root.Measure(new Size(width,height));root.Arrange(new Rect(0,0,width,height));root.UpdateLayout();
      var bottom=(TextBlock)(root.FindName("Footer")??root.FindName("Privacy")??root.FindName("Help"));
      if(root.FindName("Steps")!=null&&root.FindName("Help")!=null)bottom=(TextBlock)root.FindName("Help");
      Assert(bottom.ActualHeight>0&&bottom.TranslatePoint(new Point(0,bottom.ActualHeight),root).Y<=height,"visible help text "+name);
      if(Environment.GetEnvironmentVariable("CAMPFIRE_TEST_PREVIEW")!="1")return;
      var image=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
      image.Render(root);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));
      using(var file=File.Create("preview/"+name+".png"))png.Save(file);
    }
    static void FinishPractice(Practice game){
      for(int i=0;i<24&&game.Running;i++)game.Tick();
      if(game.Running)throw new Exception("unbounded practice run");
    }
    static void AllPracticeMoves(){
      int cases=0,allowed=0;
      foreach(Drill scene in Enum.GetValues(typeof(Drill))){
        for(int i=-1;i<=Practice.Size;i++){
          var lesson=new Practice(scene);
          int source=lesson.Cat,ap=lesson.Points;
          bool ok=lesson.Select(i);cases++;
          if(!ok){
            if(lesson.Start(false)||lesson.Running||lesson.Kind!=MoveKind.None||lesson.Cat!=source||lesson.Points!=ap)
              throw new Exception("blocked move still armed");
            continue;
          }
          allowed++;
          int n=source;
          if(lesson.Route.Count>3||lesson.Pick==lesson.Player||lesson.Wall(lesson.Pick))throw new Exception("unsafe destination");
          foreach(int square in lesson.Route){
            if(square<0||square>=Practice.Size||lesson.Wall(square)||square==lesson.Player||square==lesson.Dummy||Practice.Distance(n,square)!=1)
              throw new Exception("unsafe path");
            n=square;
          }
          var pre=lesson.Kind;
          if(!lesson.Start(false)||lesson.Start(true)||lesson.Select(i))throw new Exception("duplicate or replaced plan");
          FinishPractice(lesson);
          if(lesson.Left<0||lesson.Points<0||lesson.Left+lesson.Trail.Count!=3||lesson.Cat==lesson.Player||
            lesson.Cat==lesson.Dummy||lesson.Wall(lesson.Cat)||lesson.Points+(lesson.Struck?1:0)!=ap||
            (pre==MoveKind.Walk&&lesson.Struck)||(pre==MoveKind.Strike&&lesson.Cat!=source))throw new Exception("invalid practice result");
          int at=lesson.Cat;
          lesson.Tick();
          if(lesson.Cat!=at||lesson.Running)throw new Exception("single step chained to another action");
        }
      }
      Assert(cases==448&&allowed>60,"all built-in scenes, 54 tiles and two out-of-range choices each");
      foreach(Drill scene in Enum.GetValues(typeof(Drill))){
        for(int i=0;i<9;i++){
          var l=new Practice(scene);
          l.Start(true);
          for(int j=0;j<i;j++)l.Tick();
          l.Halt();int at=l.Cat,budget=l.Left,ap=l.Points;
          for(int j=0;j<20;j++)l.Tick();
          if(l.Running||l.Cat!=at||l.Left!=budget||l.Points!=ap||l.Start(false)||l.Kind!=MoveKind.None)
            throw new Exception("late practice event after stop");
        }
      }
      Assert(true,"72 interruptions before, between and after simulated steps preserve actual costs");
    }
    static void PracticeTests(){
      AllPracticeMoves();
      var lesson=new Practice(Drill.Clearing);
      Assert(lesson.Kind==MoveKind.Walk&&!lesson.Running&&lesson.Route.Count==3&&lesson.Cat==Practice.Cell(2,3),"practice idle by default");
      Assert(lesson.Start(false),"player confirms one practice move");
      FinishPractice(lesson);
      Assert(lesson.Cat==Practice.Cell(5,3)&&lesson.Left==0&&lesson.Points==1&&!lesson.Struck&&lesson.Kind==MoveKind.Strike,
        "one walk only then wait to confirm strike");
      Assert(lesson.Start(false),"separate attack click");
      FinishPractice(lesson);
      Assert(lesson.Struck&&!lesson.Missed&&lesson.Points==0&&!lesson.Finished&&lesson.Turn,"one hit uses one action and does not end turn");
      Assert(!lesson.Start(true)&&!lesson.Select(lesson.Dummy),"cannot repeat after a spent action");
      lesson.End();Assert(lesson.Finished&&!lesson.Turn&&!lesson.Start(true)&&!lesson.Select(0),"manually return turn");
      foreach(Drill scene in Enum.GetValues(typeof(Drill))){
        lesson=new Practice(scene);lesson.Start(true);FinishPractice(lesson);
        Assert(!lesson.Running&&!lesson.Finished&&lesson.Struck==(scene==Drill.Clearing||scene==Drill.Bend||scene==Drill.Miss)
          &&lesson.Missed==(scene==Drill.Miss),"bounded outcome "+scene);
        if(scene==Drill.Fog)Assert(!lesson.Visible&&lesson.Points==1&&lesson.Note.Contains("看不清"),"sight changes during attack preparation");
        if(scene==Drill.Barricade)Assert(lesson.Trail.Count==1&&lesson.Left==2&&lesson.Points==1&&lesson.Wall(Practice.Cell(4,3)),"blocked path stops on last legal square");
        if(scene==Drill.Withdraw)Assert(!lesson.Present&&lesson.Points==1,"missing target keeps action, no replacement");
        if(scene==Drill.Waiting||scene==Drill.Spent)Assert(lesson.Trail.Count==0&&!lesson.Struck,"not ready "+scene);
      }
      lesson=new Practice(Drill.Bend);
      Assert(lesson.Route.Count==3&&!lesson.Route.Contains(Practice.Cell(3,3)),"shortest detour respecting corner visibility");
      Assert(!lesson.Select(lesson.Player)&&!lesson.Select(Practice.Cell(8,5))&&!lesson.Select(Practice.Cell(3,3)),"reject occupying player, distant and blocked tiles");
      Assert(PracticeBoard.TileAt(new Point(0,0))==0&&PracticeBoard.TileAt(new Point(503,335))==53
        &&PracticeBoard.TileAt(new Point(504,335))==-1&&PracticeBoard.TileAt(new Point(-1,20))==-1
        &&PracticeBoard.TileAt(new Point(double.NaN,0))==-1,"board pointer uses only its own range");
      var window=new PracticeWindow();window.ShowActivated=false;window.ShowInTaskbar=false;
      new WindowInteropHelper(window).EnsureHandle();
      var root=(Grid)window.Content;
      Func<string,Button> button=n=>(Button)root.FindName(n);
      Action<string> click=n=>button(n).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      var choices=(ComboBox)root.FindName("Scenes");
      var board=(PracticeBoard)((Viewbox)root.FindName("Map")).Child;
      Assert(choices.Items.Count==8&&!window.Ticking&&!window.Lesson.Running,"WPF rehearsal default scene waits for confirmation");
      DrawPanel(root,"practice");
      board.Choose(window.Lesson.Player);
      Assert(!button("Confirm").IsEnabled&&!button("Halt").IsEnabled,"blocked tile disarms UI");
      board.Choose(Practice.Cell(2,4));click("Confirm");
      Assert(window.Ticking&&window.Lesson.Running&&!button("Confirm").IsEnabled&&button("Halt").IsEnabled,"WPF starts only a selected step");
      for(int i=0;i<3;i++)window.Advance();
      Assert(window.Lesson.Cat==Practice.Cell(2,4)&&!window.Ticking&&window.Lesson.Left==2,"WPF stops after user-set destination");
      click("Restart");click("ShowRound");for(int i=0;i<3;i++)window.Advance();
      click("Halt");
      Assert(!window.Ticking&&window.Lesson.Left==2&&window.Lesson.Stopped&&!button("Confirm").IsEnabled,"stop keeps spent distance");
      DrawPanel(root,"practice-stop");
      choices.SelectedIndex=(int)Drill.Bend;DrawPanel(root,"practice-bend");
      click("ShowRound");for(int i=0;i<16;i++)window.Advance();
      Assert(window.Lesson.Struck&&window.Lesson.Points==0&&!window.Ticking&&!button("ShowRound").IsEnabled,"WPF automatic example stops after exactly one hit");
      DrawPanel(root,"practice-hit");click("End");
      Assert(window.Lesson.Finished&&!button("End").IsEnabled,"end only in the local lesson");
      choices.SelectedIndex=(int)Drill.Fog;click("ShowRound");for(int i=0;i<16;i++)window.Advance();
      DrawPanel(root,"practice-fog");
      Assert(window.Lesson.Stopped&&!button("ShowRound").IsEnabled,"WPF hides unavailable attack");
      window.Fit(new Size(720,480));Assert(window.Height<480&&window.Width<720,"practice shrinks to fit small work area");
      window.Fit(new Size(1920,1080));click("Restart");click("ShowRound");
      typeof(Window).GetMethod("OnDeactivated",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(window,new object[]{EventArgs.Empty});
      Assert(!window.Ticking&&!window.Lesson.Running,"leaving the board returns control");
      click("ShowRound");window.Close();
      Assert(!window.Ticking&&!window.Lesson.Running,"closing active practice cancels delayed step");
      if(Environment.GetEnvironmentVariable("CAMPFIRE_TEST_FULL_WATCH")=="1"){
        var active=new PracticeWindow{ShowActivated=false,ShowInTaskbar=false};
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(50)};
        var clock=System.Diagnostics.Stopwatch.StartNew();var loop=new DispatcherFrame();
        try{
          ((Button)((Grid)active.Content).FindName("ShowRound")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
          timer.Tick+=delegate{if(!active.Ticking||clock.ElapsedMilliseconds>7000)loop.Continue=false;};
          timer.Start();Dispatcher.PushFrame(loop);
          Assert(active.Lesson.Struck&&active.Lesson.Trail.Count==3&&!active.Ticking&&clock.ElapsedMilliseconds>=3800,
            "actual WPF clock completes one simulated round");
        }finally{timer.Stop();active.Close();}
      }
    }
  }
}
