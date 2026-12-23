// Smoke test the actual distributed WPF assembly against a simulated
// observer loaded from the extracted PAK. Never start the app's entry point.
using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

class Packaged {
  const BindingFlags Instance=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance;
  static object Call(object obj,string name,params object[] args){
    return obj.GetType().GetMethod(name,Instance).Invoke(obj,args);
  }
  static void Need(bool value,string reason){if(!value)throw new Exception(reason);}
  static void Wait(Task task){
    Need(task!=null,"no active operation");
    if(!task.IsCompleted){
      var frame=new DispatcherFrame();
      var elapsed=System.Diagnostics.Stopwatch.StartNew();
      var poll=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(15)};
      poll.Tick+=delegate{if(task.IsCompleted||elapsed.ElapsedMilliseconds>42000)frame.Continue=false;};
      try{poll.Start();Dispatcher.PushFrame(frame);}finally{poll.Stop();}
    }
    Need(task.IsCompleted,"packaged operation did not finish");
    task.GetAwaiter().GetResult();
  }
  static Grid Hidden(Window window,Window owner=null){
    if(owner!=null)window.Owner=owner;
    window.ShowInTaskbar=false;window.ShowActivated=false;
    new WindowInteropHelper(window).EnsureHandle();
    Need(!window.IsVisible,"unexpected visible window");
    return (Grid)window.Content;
  }
  static void Run(string path,string binary,bool journey){
    var assembly=Assembly.LoadFrom(binary);
    var type=assembly.GetType("Campfire.Companion",true);
    var pet=(Window)type.GetConstructor(new[]{typeof(string)}).Invoke(new object[]{path});
    try{
      var body=Hidden(pet);
      var badge=(Button)body.FindName("SightBadge");
      var draft=(TextBox)body.FindName("Input");draft.Text="SYNTHETIC_DRAFT";
      var view=(Window)Call(pet,"PrepareSight");
      var grid=Hidden(view,pet);
      Wait((Task)Call(view,"Read"));
      var choices=(ComboBox)grid.FindName("Choices");
      foreach(object member in choices.Items){
        if((bool)member.GetType().GetField("IsAvatar",Instance).GetValue(member)==journey)choices.SelectedItem=member;
      }
      Need(choices.SelectedIndex>=0,"requested member missing");
      Wait((Task)Call(view,"Read"));
      var open=(Button)grid.FindName(journey?"Journey":"Guide");
      Need(open.IsEnabled&&open.Visibility==Visibility.Visible&&(journey||Call(view,"CreatePreview")==null),"ineligible route");
      var panel=(Window)Call(view,journey?"CreateJourney":"CreateGuide");
      var guide=Hidden(panel,view);
      Action<string> click=n=>((Button)guide.FindName(n)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      Func<string,string> text=n=>((TextBlock)guide.FindName(n)).Text;
      Func<Task> task=()=>(Task)panel.GetType().GetProperty("Current",Instance).GetValue(panel,null);
      if(journey){
        var more=(CheckBox)guide.FindName("Continue");
        Need(more.IsChecked==false&&!((RadioButton)guide.FindName("Online")).IsEnabled&&
          ((CheckBox)guide.FindName("Hint")).IsChecked==false,"unrequested travel settings");
        click("Look");Wait(task());
        Need(((Button)guide.FindName("Go")).IsEnabled&&text("Preview").Contains("匿名"),"no anonymous observation");
        more.IsChecked=true;click("Go");click("Fold");Call(view,"ParkSurvey",panel);
        Need(badge.Visibility==Visibility.Visible,"missing travel badge");
        Wait(task());
        Need((string)badge.Content=="决定等候"&&text("Counter").Contains("订阅请求 0")&&
          ((StackPanel)guide.FindName("Steps")).Children.Count==3,"journey did not stop after the expected events");
      }else{
        var hint=(CheckBox)guide.FindName("Hint");var glance=(CheckBox)guide.FindName("Glance");
        Need(hint.IsEnabled&&glance.IsEnabled&&hint.IsChecked==false&&glance.IsChecked==false,"unexpected initial settings");
        click("Plan");Wait(task());
        Need(text("Reach")=="2 米"&&text("Length")=="2 米"&&((Button)guide.FindName("Compare")).IsEnabled,"route missing");
        hint.IsChecked=glance.IsChecked=true;click("Compare");click("Fold");Call(view,"ParkSurvey",panel);
        Need(badge.Visibility==Visibility.Visible,"missing folded badge");
        Wait(task());
        Need(text("State").Contains("已停在建议点附近")&&text("Distance").Contains("距建议点 0 米")
          &&text("Advice").Contains("抽查 30 次")&&text("Advice").Contains("其中 1 位")&&text("Source").Contains("队员 3")
          &&(string)badge.Content=="落脚处见闻","arrival or viewpoint comparison missing");
      }
      Need(!pet.IsVisible&&!view.IsVisible&&!panel.IsVisible&&draft.Text=="SYNTHETIC_DRAFT"
        &&type.GetField("server",Instance).GetValue(pet)==null&&type.GetField("aside",Instance).GetValue(pet)==null,
        "unexpected interaction");
      Call(pet,"StopSight");
      Need(badge.Visibility==Visibility.Collapsed,"badge not cleared");
      if(journey){
        var rehearsal=(Window)Call(pet,"PrepareJourney");
        var local=Hidden(rehearsal,pet);
        Need(!((RadioButton)local.FindName("Online")).IsEnabled&&((TextBlock)local.FindName("Preview")).Text.Contains("虚构"),
          "packaged rehearsal must not request a model");
        ((Button)local.FindName("Go")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Wait((Task)rehearsal.GetType().GetProperty("Current",Instance).GetValue(rehearsal,null));
        Need(((StackPanel)local.FindName("Steps")).Children.Count==3&&
          ((TextBlock)local.FindName("Counter")).Text.Contains("订阅请求 0"),"packaged local trip did not complete");
        rehearsal.Close();
        var company=(Window)Call(pet,"PrepareCompany");
        var options=Hidden(company,pet);
        Need(((RadioButton)options.FindName("Quiet")).IsChecked==true,"unexpected startup style");
        ((RadioButton)options.FindName("Chatty")).IsChecked=true;
        Need(!((CheckBox)options.FindName("Battle")).IsEnabled&&!((CheckBox)options.FindName("Wander")).IsEnabled,
          "local preview cannot grant network permissions");
        Call(pet,"ApplyCompany",company);company.Close();
        Need(draft.Text=="SYNTHETIC_DRAFT"&&(string)((Button)body.FindName("Company")).Content=="结伴畅聊",
          "draft or style lost on application");
        draft.Clear();
        ((Button)body.FindName("Topic")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Need(draft.Text.Length!=0&&type.GetField("server",Instance).GetValue(pet)==null,"a topic is a draft");
        var extended=(Window)Call(pet,"PrepareJourney");
        local=Hidden(extended,pet);
        ((ComboBox)local.FindName("Scene")).SelectedIndex=4;
        ((Button)local.FindName("Go")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Wait((Task)extended.GetType().GetProperty("Current",Instance).GetValue(extended,null));
        Need(((StackPanel)local.FindName("Steps")).Children.Count==5&&
          ((TextBlock)local.FindName("Counter")).Text.Contains("订阅请求 0"),"packaged extended trip");
        Need(!((Button)local.FindName("Discuss")).IsEnabled,"active draft should block the transfer");
        draft.Clear();
        ((Button)local.FindName("Discuss")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var question=(string)extended.GetType().GetProperty("Conversation",Instance).GetValue(extended,null);
        Call(pet,"DiscussTrip",question);
        Need(draft.Text.Contains("虚构演练")&&draft.Text.Contains("模拟旅伴")&&
          type.GetField("server",Instance).GetValue(pet)==null,"packaged draft cannot present a simulation as an experience");
      }
    }finally{pet.Close();}
  }
  [STAThread]
  static int Main(string[] args){
    Console.OutputEncoding=new System.Text.UTF8Encoding(false);
    try{
      Guid scope;
      Need(args.Length==1&&(args[0]=="--replay-route"||args[0]=="--replay-journey"),"run via Verify.ps1 only");
      Need(Guid.TryParseExact(Environment.GetEnvironmentVariable("CAMPFIRE_TEST_CHANNEL"),"N",out scope),"test scope missing");
      var folder=AppDomain.CurrentDomain.BaseDirectory;
      string scratch=Path.Combine(folder,"link-"+scope.ToString("N"));
      Need(String.Equals(scratch,Environment.CurrentDirectory,StringComparison.OrdinalIgnoreCase)
        &&(File.GetAttributes(scratch)&FileAttributes.ReparsePoint)==0,"unexpected working directory");
      var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
      SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
      try{Run(Path.Combine(scratch,"state.json"),Path.Combine(folder,"Campfire.exe"),args[0]=="--replay-journey");}
      finally{app.Shutdown();}
      Console.WriteLine("PASS offline WPF and Lua round trip");
      return 0;
    }catch(Exception error){Console.Error.WriteLine(error);return 1;}
  }
}
