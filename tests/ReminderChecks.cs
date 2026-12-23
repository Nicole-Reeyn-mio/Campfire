using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Campfire {
  partial class Check {
    static void PaintPet(Grid root,string name){
      var size=new Size(root.Width,root.Height);
      root.Measure(size);root.Arrange(new Rect(size));root.UpdateLayout();
      if(Environment.GetEnvironmentVariable("CAMPFIRE_TEST_PREVIEW")!="1")return;
      var bitmap=new RenderTargetBitmap((int)size.Width*2,(int)size.Height*2,192,192,PixelFormats.Pbgra32);
      bitmap.Render(root);
      var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
      using(var stream=File.Create("preview/"+name+".png"))encoder.Save(stream);
    }

    static void ReminderTests(){
      var path=Path.GetFullPath("synthetic-notices-"+Guid.NewGuid().ToString("N")+".json");
      const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
      double now=200;
      int attempts=0;
      var pet=new Companion(path,()=>now,()=>{attempts++;throw new Exception("unexpected client in a local rehearsal");});
      var type=typeof(Companion);
      Func<string,object> field=name=>type.GetField(name,flags).GetValue(pet);
      var demo=(Reminder)field("reminder");
      var timer=(DispatcherTimer)typeof(Reminder).GetField("timer",flags).GetValue(demo);
      var fade=(DispatcherTimer)field("fade");
      var pulse=(Pulse)field("pulse");
      var root=(Grid)pet.Content;
      var badge=(Button)root.FindName("TryBadge");
      var real=(Button)root.FindName("AsideBadge");
      var input=(TextBox)root.FindName("Input");
      var line=(TextBlock)root.FindName("Line");
      var editor=(StackPanel)root.FindName("Editor");
      var bubble=(Grid)root.FindName("Bubble");
      var menu=(ContextMenu)field("popup");
      MenuItem practice=null;
      foreach(object o in menu.Items){
        var section=o as MenuItem;
        if(section==null||!Convert.ToString(section.Header).Contains("主动发言与本机统计"))continue;
        foreach(object item in section.Items){
          var option=item as MenuItem;
          if(option!=null&&Convert.ToString(option.Header).Contains("试一条气泡"))practice=option;
        }
      }
      Action play=()=>practice.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
      Action<Button> click=b=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      int before=root.Children.Count;
      string initial=pulse.Stats(now);
      var previous=SynchronizationContext.Current;
      try{
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        Assert(practice!=null&&!demo.Waiting&&!demo.Showing&&!timer.IsEnabled,"no local reminder rehearsal on launch");
        var view=pet.PrepareSight();
        var panel=(Grid)view.Content;
        click((Button)panel.FindName("ToggleDemo"));
        click((Button)panel.FindName("Next"));click((Button)panel.FindName("Next"));
        click((Button)panel.FindName("OnPet"));
        Assert(view.Rehearsal!=null&&view.Rehearsal.Contains("分开")&&view.Rehearsal.Contains("3 个")
          &&!view.Rehearsal.Contains("摊主")&&field("sightWindow")==null,"handoff includes only visible synthetic meeting text");
        line.Text="MOCK_PREVIOUS_LINE";input.Text="MOCK_UNSENT";
        bubble.Visibility=Visibility.Collapsed;
        demo.Start(view.Rehearsal);
        var skin=(Artwork)typeof(Reminder).GetField("sample",flags).GetValue(demo);
        var sampleLine=skin.Get<TextBlock>("Line");
        Assert(demo.Showing&&!demo.Waiting&&timer.IsEnabled&&timer.Interval==TimeSpan.FromSeconds(7)
          &&skin.Get<TextBlock>("Title").Text=="本机演练"&&sampleLine.Text==view.Rehearsal
          &&skin.Get<Grid>("Pet").Visibility==Visibility.Collapsed&&skin.Get<Button>("Menu").Visibility==Visibility.Collapsed
          &&!skin.Get<Button>("Mode").IsHitTestVisible,"sample is clearly labeled with no working model switch or second cat");
        PaintPet(root,"notice");
        Assert(sampleLine.ActualHeight>0&&sampleLine.TranslatePoint(new Point(0,sampleLine.ActualHeight),root).Y<=root.Height,
          "synthetic meeting fits actual camp bubble");
        demo.Expire();
        PaintPet(root,"notice-badge");
        Assert(!demo.Showing&&demo.Waiting&&!timer.IsEnabled&&badge.ActualWidth>0&&bubble.Visibility==Visibility.Collapsed
          &&real.Visibility==Visibility.Collapsed&&field("lastAside")==null,"sample reminder is independent of real one");
        click(badge);
        Assert(demo.Showing&&!demo.Waiting&&!timer.IsEnabled&&sampleLine.Text==view.Rehearsal
          &&skin.Get<Button>("Mode").Content.ToString().Contains("回看"),"explicit sample replay stays open without any client");
        click(skin.Get<Button>("Fold"));
        Assert(!demo.Waiting&&!demo.Showing&&bubble.Visibility==Visibility.Collapsed&&line.Text=="MOCK_PREVIOUS_LINE"
          &&input.Text=="MOCK_UNSENT"&&(double)field("quietUntil")==0,"close restores hidden chat with no false quiet period");

        type.GetField("live",flags).SetValue(pet,true);
        editor.Visibility=bubble.Visibility=Visibility.Visible;
        play();
        Assert(demo.Showing&&!sampleLine.Text.Contains("MOCK")&&bubble.Visibility==Visibility.Collapsed
          &&timer.IsEnabled,"local example stays synthetic in Astra mode");
        demo.Stop();
        Assert(editor.Visibility==Visibility.Visible&&bubble.Visibility==Visibility.Visible&&line.Text=="MOCK_PREVIOUS_LINE"
          &&input.Text=="MOCK_UNSENT"&&!fade.IsEnabled,"an existing open editor and draft are restored without a timeout");

        type.GetMethod("DisplayAside",flags).Invoke(pet,new object[]{"MOCK_REAL_ASIDE",false});
        Assert(fade.IsEnabled,"real reply had its own fade before the test");
        play();
        Assert(!fade.IsEnabled&&demo.Showing,"real fade paused during explicit preview");
        demo.Stop();
        Assert(fade.IsEnabled&&bubble.Visibility==Visibility.Visible&&line.Text=="MOCK_REAL_ASIDE",
          "dismissing the sample restores the real reply and its own fade");
        type.GetMethod("HideBubble",flags).Invoke(pet,new object[]{true});
        double quiet=(double)field("quietUntil");
        var replay=(MenuItem)field("replay");
        string realHeader=replay.Header.ToString();
        play();demo.Expire();
        Assert(demo.Waiting&&real.Visibility==Visibility.Visible&&(string)field("lastAside")=="MOCK_REAL_ASIDE"
          &&realHeader==replay.Header.ToString()&&(double)field("quietUntil")==quiet,
          "demo and actual reply coexist without changing the real replay label or cooldown");
        click(real);
        Assert(!demo.Waiting&&!demo.Showing&&line.Text=="MOCK_REAL_ASIDE"&&input.Text=="MOCK_UNSENT",
          "real replay always takes precedence");
        type.GetField("busy",flags).SetValue(pet,true);play();
        Assert(!demo.Showing,"cannot start sample while waiting for a chat reply");
        type.GetField("busy",flags).SetValue(pet,false);
        Assert(attempts==0&&field("server")==null&&field("aside")==null&&pulse.Stats(now)==initial
          &&root.Children.Count==before+1,"no fake combat transition, duplicate overlay, account or model request");

        // The original chat must still block a real candidate even while the overlay is showing.
        ((MenuItem)field("speak")).IsChecked=true;
        now=260;play();
        File.WriteAllText(path,SceneState("30000-2",true));
        type.GetMethod("Opportunity",flags).Invoke(pet,new object[]{Party.Read(path),now});
        Assert(!demo.Showing&&attempts==0&&input.Text=="MOCK_UNSENT"&&pulse.Stats(now)==initial
          &&((MenuItem)field("entryStatus")).Header.ToString().Contains("草稿"),
          "an actual opportunity rechecks the original draft independently of the sample");
        timer.Interval=TimeSpan.FromMilliseconds(45);play();
        WaitForSight(UntilSight(()=>demo.Waiting));
        Assert(!demo.Showing&&demo.Waiting&&!timer.IsEnabled,"real dispatcher automatically leaves a sample badge");
        play();
      }finally{SynchronizationContext.SetSynchronizationContext(previous);pet.Close();File.Delete(path);}
      Assert(!timer.IsEnabled&&!demo.Showing&&!demo.Waiting,"closing pet disposes the active preview and badge");
    }
  }
}
