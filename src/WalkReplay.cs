using System;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Campfire {
  internal sealed class WalkReplayWindow:Window {
    const int PageWidth=854,PageHeight=582;
    readonly Grid root;
    readonly WalkTrial[] album=WalkAlbum.Read();
    readonly ComboBox scene;
    readonly Slider time;
    readonly DispatcherTimer clock=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(25)};
    readonly Stopwatch elapsed=new Stopwatch();
    WalkMap map;
    WalkTrial trial;
    double origin;
    bool adjusting,realTime;
    internal bool Playing {get{return clock.IsEnabled;}}
    T Get<T>(string id) where T:class{return (T)root.FindName(id);}
    void Write(string name,string content){Get<TextBlock>(name).Text=content;}
    static string Units(double metres){return metres.ToString("0.00",CultureInfo.InvariantCulture)+" 米";}
    internal WalkReplayWindow(){
      Title="旅伴的脚步 · 篝火 V"+BuildInfo.Version;
      ShowInTaskbar=false;WindowStartupLocation=WindowStartupLocation.CenterOwner;ResizeMode=ResizeMode.CanMinimize;
      using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("WalkReplay"))root=(Grid)XamlReader.Load(s);
      Content=root;
      var area=SystemParameters.WorkArea;
      double scale=Math.Max(0.45,Math.Min(1,Math.Min((area.Width-34)/PageWidth,(area.Height-58)/PageHeight)));
      root.LayoutTransform=scale==1?Transform.Identity:new ScaleTransform(scale,scale);
      Width=Math.Ceiling(PageWidth*scale)+16;Height=Math.Ceiling(PageHeight*scale)+39;
      scene=Get<ComboBox>("Scene");time=Get<Slider>("Progress");
      scene.ItemsSource=album;
      scene.SelectionChanged+=delegate{SelectScene();};
      Get<Button>("Previous").Click+=delegate{scene.SelectedIndex=(scene.SelectedIndex+album.Length-1)%album.Length;};
      Get<Button>("Next").Click+=delegate{scene.SelectedIndex=(scene.SelectedIndex+1)%album.Length;};
      Get<Button>("Play").Click+=delegate{Toggle();};
      Get<Button>("Speed").Click+=delegate{
        origin=time.Value;elapsed.Restart();realTime=!realTime;
        Get<Button>("Speed").Content=realTime?"原速 1×":"慢放 ¼×";
      };
      Get<Button>("Speed").Content="慢放 ¼×";
      Get<Button>("Exit").Click+=delegate{Close();};
      time.PreviewMouseLeftButtonDown+=delegate{Pause();};
      time.ValueChanged+=delegate{if(!adjusting){Pause();Paint();}};
      clock.Tick+=delegate{
        if(elapsed.Elapsed.TotalMilliseconds>30000){Pause();return;}
        Seek(origin+elapsed.Elapsed.TotalMilliseconds*(realTime?1:0.25));
        if(time.Value>=time.Maximum)Pause();
      };
      PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
        if(e.Key==Key.Escape&&!scene.IsDropDownOpen){e.Handled=true;Close();}
        else if(e.Key==Key.Space&&!scene.IsDropDownOpen&&!(e.OriginalSource is ButtonBase)){
          e.Handled=true;if(!e.IsRepeat)Toggle();
        }
      };
      Closed+=delegate{Pause();};
      Deactivated+=delegate{Pause();};
      scene.SelectedIndex=1;
    }
    void SelectScene(){
      if(scene.SelectedIndex<0)return;
      Pause();
      trial=album[scene.SelectedIndex];map=new WalkMap(trial);
      Write("Index",(scene.SelectedIndex+1)+"  /  "+album.Length);
      Write("Route","计划直距 "+Units(trial.Points[0].Gap(trial.GoalX,trial.GoalZ)));
      Write("Verdict",trial.Verdict);
      Write("Reason",trial.Detail);
      adjusting=true;
      try{time.Maximum=trial.End.Time;time.Value=time.Maximum;}finally{adjusting=false;}
      Paint();
    }
    void Pause(){
      clock.Stop();elapsed.Reset();
      Get<Button>("Play").Content=time.Value>=time.Maximum?"重播":"播放";
    }
    void Toggle(){
      if(Playing){Pause();return;}
      if(time.Value>=time.Maximum)Seek(0);
      origin=time.Value;elapsed.Restart();clock.Start();
      Get<Button>("Play").Content="暂停";
    }
    void Seek(double value){
      adjusting=true;
      try{time.Value=Math.Min(time.Maximum,Math.Max(0,value));}finally{adjusting=false;}
      Paint();
    }
    void Paint(){
      if(trial==null)return;
      int i=trial.At(time.Value);
      var p=trial.Points[i];
      double portion=i+1<trial.Points.Count?(time.Value-p.Time)/(trial.Points[i+1].Time-p.Time):0;
      Get<Image>("Map").Source=map.Draw(i,portion);
      bool end=p.Step!=5;
      var color=end&&!trial.Arrived?Color.FromRgb(168,68,27):Color.FromRgb(21,98,79);
      Get<Ellipse>("Lamp").Fill=Get<TextBlock>("Phase").Foreground=new SolidColorBrush(color);
      Write("Phase",end?trial.Arrived?"已到目标附近":"已停止试走":"正给出方向");
      Write("Power","摇杆 "+Math.Round(p.Power*100).ToString(CultureInfo.InvariantCulture)+"%");
      double x=p.StickX*30/32767.0,y=p.StickY*30/32767.0;
      Get<Line>("Stick").X2=32.5+x;Get<Line>("Stick").Y2=32.5+y;
      Get<Ellipse>("Thumb").RenderTransform=new TranslateTransform(x,y);
      Write("Distance",Units(p.Distance));Write("Remaining",Units(p.Gap(trial.GoalX,trial.GoalZ)));
      Write("Time",String.Format(CultureInfo.InvariantCulture,"{0:0.00} / {1:0.00} s",time.Value/1000,time.Maximum/1000));
      if(!Playing)Get<Button>("Play").Content=end?"重播":"播放";
    }
  }
}
