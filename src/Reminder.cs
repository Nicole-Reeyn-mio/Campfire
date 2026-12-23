using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Campfire {
  // Transient overlay with no conversation, microphone or model handlers.
  // Only the explicit rehearsal leaves a replay badge. A travel intention
  // lives in the open journey and must never replace the real reply or draft.
  internal sealed class Reminder {
    readonly Artwork owner;
    readonly Grid original;
    readonly Button badge;
    readonly Action pause,resume;
    readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(7)};
    Visibility previous;
    Artwork sample;
    string message;
    TrailVoice trip;
    internal bool Travel {get{return trip!=null;}}
    internal bool Showing {get;private set;}
    internal bool Waiting {get{return badge.Visibility==Visibility.Visible;}}
    internal Reminder(Artwork desktop,Action pauseFade,Action resumeFade){
      owner=desktop;pause=pauseFade;resume=resumeFade;
      original=owner.Get<Grid>("Bubble");
      badge=owner.Get<Button>("TryBadge");
      badge.Click+=delegate{if(Waiting)Show(false);};
      badge.MouseRightButtonUp+=delegate(object sender,System.Windows.Input.MouseButtonEventArgs e){e.Handled=true;Stop();};
      timer.Tick+=delegate{Expire();};
    }
    internal void Start(string text){Present(text,null);}
    internal void Intention(TrailVoice voice){
      if(voice!=null)Present(voice.Line,voice);
    }
    void Present(string text,TrailVoice voice){
      if(String.IsNullOrWhiteSpace(text))return;
      Stop();
      if(sample==null){
        sample=new Artwork();
        sample.Get<Grid>("Pet").Visibility=Visibility.Collapsed;
        sample.Get<Button>("Menu").Visibility=Visibility.Collapsed;
        sample.Get<Button>("Company").Visibility=Visibility.Collapsed;
        sample.Get<TextBlock>("Title").Text="本机演练";
        var mode=sample.Get<Button>("Mode");
        mode.IsHitTestVisible=false;mode.ToolTip=null;
        var close=sample.Get<Button>("Fold");
        close.ToolTip="结束演练，恢复原来的气泡";
        close.Click+=delegate{Stop();};
        sample.Root.Visibility=Visibility.Collapsed;
        owner.Root.Children.Add(sample.Root);
      }
      sample.Get<TextBlock>("Title").Text=voice==null?"本机演练":voice.Source;
      sample.Get<Button>("Fold").ToolTip=voice==null?"结束演练，恢复原来的气泡":"收起这句打算，行程仍可在黑猫上方查看";
      trip=voice;message=text;Show(true);
    }
    void Show(bool first){
      if(Showing||message==null)return;
      badge.Visibility=Visibility.Collapsed;
      previous=original.Visibility;
      pause();original.Visibility=Visibility.Collapsed;
      sample.Get<Button>("Mode").Content=trip!=null?trip.Intent:first?"7 秒后留提醒":"演练回看";
      sample.Get<TextBlock>("Line").Text=message;
      sample.Root.Visibility=Visibility.Visible;
      Showing=true;
      if(first)timer.Start();
    }
    void Restore(){
      timer.Stop();
      if(!Showing)return;
      Showing=false;
      sample.Root.Visibility=Visibility.Collapsed;
      original.Visibility=previous;resume();
    }
    internal void Expire(){
      if(!Showing||!timer.IsEnabled)return;
      if(Travel){Stop();return;}
      Restore();badge.Visibility=Visibility.Visible;
    }
    internal void Stop(){
      Restore();message=null;trip=null;
      if(sample!=null)sample.Get<TextBlock>("Line").Text="";
      badge.Visibility=Visibility.Collapsed;
    }
  }
}
