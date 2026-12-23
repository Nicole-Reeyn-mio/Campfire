using System;
using System.Windows;
using System.Windows.Controls;

namespace Campfire {
  sealed partial class Companion {
    readonly Button company,topic;
    readonly MenuItem companyMenu;
    MenuItem frequency,wander,wanderStatus;
    int nextTopic;
    bool CanQuote {get{return showingAside&&lastAside!=null&&line.Text==lastAside;}}
    void RefreshTopic(){
      bool quote=CanQuote;
      topic.Content=quote?"接这句":"找话聊";
      topic.IsEnabled=!busy&&!ear.Active&&input.Text.Length==0;
      topic.ToolTip=quote?"把这句主动回应放进输入框，你可以改好再发":"在空白输入框放一个话题，不会自动发送";
    }
    void OfferTopic(){
      if(busy||ear.Active||closed||input.Text.Length!=0||reminder.Showing)return;
      bool quote=CanQuote;
      if(quote){
        string excerpt=lastAside.Trim();
        if(excerpt.Length>104){
          int end=Char.IsHighSurrogate(excerpt[103])?103:104;
          excerpt=excerpt.Substring(0,end)+"…";
        }
        input.Text="接着你那句「"+excerpt+"」，";
      }else input.Text=pulse.Style.Topic(nextTopic++);
      input.CaretIndex=input.Text.Length;
      input.Focus();
      DraftNotice(quote?"只引用这句 · 编辑后再发送":"话题已放入草稿 · 可编辑，尚未发送");
    }
    void DraftNotice(string normal){
      SetNotice(live&&journalText.Length!=0&&server==null?"草稿未发送 · 发送时会附上已选便笺":normal);
    }
    internal void DiscussTrip(string question){
      if(!pulse.Style.Lively||!journeys.CanDiscuss()||String.IsNullOrEmpty(question))return;
      Edit(true);input.Text=question;input.CaretIndex=input.Text.Length;
      DraftNotice("旅途话题 · 已放入草稿，尚未发送");
    }
    void UpdateCompany(bool ready){
      var style=pulse.Style;
      company.Content=style.Name;
      company.Visibility=partyTimer.IsEnabled?Visibility.Collapsed:Visibility.Visible;
      companyMenu.Header="陪伴模式 · "+style.Name+"…";
      companyMenu.IsEnabled=company.IsEnabled=ready;
      keepReserve.Header="为手动聊天预留 "+style.Reserve+"% 额度";
      frequency.IsEnabled=!style.Lively;
      RefreshTopic();RefreshWanderMenu();
    }
    internal CompanyWindow PrepareCompany(){
      return new CompanyWindow(pulse,live,speak.IsChecked,wander.IsChecked,mute.IsChecked,
        exitOnly.IsChecked,shareStats.IsChecked,keepReserve.IsChecked);
    }
    void OpenCompany(){
      if(busy||ear.Active||closed)return;
      reminder.Stop();
      if(sightWindow!=null&&sightWindow.OnJourney){
        Edit(false);SetNotice("请先结束这趟旅途，再切换陪伴模式。");return;
      }
      bool resume=fade.IsEnabled;
      fade.Stop();
      try{
        var window=PrepareCompany();window.Owner=this;
        if(window.ShowDialog()==true)ApplyCompany(window);
      }finally{if(resume&&!closed&&bubble.Visibility==Visibility.Visible)ScheduleHide();}
    }
    internal void ApplyCompany(CompanyWindow window){
      if(closed||busy||ear.Active||sightWindow!=null&&sightWindow.OnJourney)return;
      var next=window.Selected;
      bool changed=next!=pulse.Style;
      if(changed||!window.Battle&&!exploring||!window.Wander&&exploring)Silence("陪伴设置变更");
      if(changed||!window.Wander)StopWander();
      if(changed||!window.Battle)shareStats.IsChecked=false;
      if(changed)nextTopic=0;
      pulse.Style=journeys.Style=next;
      speak.IsChecked=live&&window.Battle;
      wander.IsChecked=live&&window.Wander;
      UpdateControls();
      SetNotice(DefaultNotice());
    }
    void AddWanderMenu(MenuItem menu){
      wanderStatus=new MenuItem{IsEnabled=false,Header="探索 · 未开启"};
      wander=new MenuItem{IsCheckable=true,Header="探索停步时闲聊…"};
      menu.Items.Add(new Separator());menu.Items.Add(wander);menu.Items.Add(wanderStatus);
      wander.Click+=delegate{
        if(!wander.IsChecked){StopWander();return;}
        wander.IsChecked=false;
        if(live&&pulse.Style.Lively&&MessageBox.Show(this,
          "探索时，单人主机的只读 Mod 会在本机短暂比较移动和停步。停步后可自动把时机提示发给 GPT-6.3 Astra，不附姓名、坐标、日志、便笺或聊天。\n\n消耗 Codex 订阅额度，预留 "+pulse.Style.Reserve+"%。"+pulse.Limits+"，与战斗回应共用。仅本次开启吗？",
          "探索闲聊",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes)
          wander.IsChecked=true;
      };
    }
    void RefreshWanderMenu(){
      if(wander==null)return;
      wander.IsEnabled=live&&pulse.Style.Lively;
      wander.Header=!pulse.Style.Lively?"探索闲聊 · 切换到结伴畅聊后可用":!live?"探索闲聊 · 请先选用 Astra":"探索停步时闲聊…";
    }
  }
}
