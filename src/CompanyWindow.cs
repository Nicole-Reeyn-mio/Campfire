using System;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace Campfire {
  internal sealed class CompanyWindow:Window {
    readonly Grid root;
    readonly bool online,muted,exitOnly,automaticStats,reserve;
    readonly Companionship current;
    int example;
    static readonly string[] topics={"今天想走哪条路？","小猫，喵一声？","在吗？"};
    internal T Get<T>(string name) where T:class {return (T)root.FindName(name);}
    internal Companionship Selected {get{return Get<RadioButton>("Chatty").IsChecked==true?Companionship.Chatty:Companionship.Quiet;}}
    internal bool Battle {get{return online&&Get<CheckBox>("Battle").IsChecked==true;}}
    internal bool Wander {get{return online&&Selected.Lively&&Get<CheckBox>("Wander").IsChecked==true;}}
    internal CompanyWindow(Pulse settings,bool live,bool fight,bool explore,bool silent,bool exits,bool stats,bool keep){
      current=settings.Style;online=live;muted=silent;exitOnly=exits;automaticStats=stats;reserve=keep;
      Title="陪伴模式 · 篝火 V"+BuildInfo.Version;
      ShowInTaskbar=false;WindowStartupLocation=WindowStartupLocation.CenterOwner;ResizeMode=ResizeMode.CanMinimize;
      using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("Company"))root=(Grid)XamlReader.Load(s);
      Content=root;
      var area=SystemParameters.WorkArea;
      double scale=Math.Max(0.45,Math.Min(1,Math.Min((area.Width-34)/696,(area.Height-60)/532)));
      root.LayoutTransform=scale==1?Transform.Identity:new ScaleTransform(scale,scale);
      Width=Math.Ceiling(696*scale)+16;Height=Math.Ceiling(532*scale)+39;
      Write("Current","当前 · "+current.Name+"     切换保留这段对话、草稿和计数。");
      Write("Provider",live?"GPT-6.3 Astra  ·  订阅":"本地试玩  ·  不联网");
      Card("Quiet",Companionship.Quiet,settings.Frequent);
      Card("Chatty",Companionship.Chatty,false);
      var battle=Get<CheckBox>("Battle");
      var wander=Get<CheckBox>("Wander");
      battle.IsEnabled=online;
      battle.Content=exitOnly?"只在脱战时主动回应":"进战或脱战时主动回应";
      battle.IsChecked=online&&fight;
      wander.IsChecked=online&&explore&&current.Lively;
      Get<RadioButton>(current.Lively?"Chatty":"Quiet").IsChecked=true;
      Get<RadioButton>("Chatty").Checked+=delegate{Switch();};
      Get<RadioButton>("Quiet").Checked+=delegate{Switch();};
      battle.Click+=delegate{PreviewConsent();};
      wander.Click+=delegate{PreviewConsent();};
      Get<Button>("Another").Click+=delegate{example=(example+1)%topics.Length;ShowSample();};
      Get<Button>("Apply").Click+=delegate{DialogResult=true;};
      PreviewConsent();ShowSample();
    }
    void Card(string id,Companionship style,bool fast){
      var rate=new Pulse{Style=style,Frequent=fast};
      Write(id+"Rate","主动回应"+rate.Limits);
      Write(id+"Trip","旅途最多 "+style.Legs+" 次 / 趟    ·    预留 "+style.Reserve+"%");
      Get<RadioButton>(id).ToolTip="旅途默认只问一次。勾选继续后整趟最多 "+style.Legs+" 次。"+style.JourneyLimit;
    }
    void Write(string id,string text){Get<TextBlock>(id).Text=text;}
    void Switch(){
      // Changing a limit is never implicit permission for a higher rate.
      Get<CheckBox>("Battle").IsChecked=false;
      Get<CheckBox>("Wander").IsChecked=false;
      ShowSample();PreviewConsent();
    }
    void ShowSample(){
      Write("Example","本机示例   /   "+topics[example]);
      Write("Sample",Selected.LocalAnswer(topics[example],example));
    }
    void PreviewConsent(){
      var style=Selected;
      Get<CheckBox>("Wander").IsEnabled=online&&style.Lively;
      Write("Gate",muted?"已静音，应用后仍保持静音":!online?"选用 Astra 后可开启":!style.Lively?"探索闲聊限畅聊模式":"两项共用次数");
      Write("Privacy",!online?"这里的示例均为预写台词。切换模式不会联网，重启后恢复轻声陪伴。想和 Astra 说话时，点气泡顶部的「本地试玩」。主动回应和旅途续问都需另外开启。":
        "勾选后，黑猫会在气泡收起时自动发送相应时机提示，消耗 Codex 订阅额度。"+
        (style.Lively?"探索需只读 Mod "+BuildInfo.RoamMod+"，本机比较位置，不上传坐标。探索闲聊至少间隔 3 分钟。":"")+
        (Battle&&current==style&&automaticStats?"保留已选的脱战匿名统计。":"")+
        "不附日志、便笺或聊天。切换时需重新勾选。旅途另行确认。"+
        (reserve?"":"手动聊天已关闭预留。"));
      Write("Footer",online&&(Battle||Wander)?"仅本次运行 · 主动回应将使用 Astra 订阅":"仅本次运行 · 不会开启主动发言");
      Get<Button>("Apply").Content=Battle||Wander?"同意并应用":"应用设置";
    }
  }
}
