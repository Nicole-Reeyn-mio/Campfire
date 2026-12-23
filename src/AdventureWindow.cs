using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

namespace Campfire {
  internal sealed class AdventureWindow:Window {
    readonly AdventureTrail trail;
    readonly LocalFeed feed;
    readonly Listen voice;
    Exploration draft;
    bool dictating;
    int utterance;
    readonly bool live;
    readonly Grid root;
    readonly ComboBox pages,noteSource;
    readonly ListBox entries;
    readonly TextBox title,note;
    readonly TextBlock status;
    List<AdventureEntry> records;
    AdventureEntry selected;
    string branch;
    bool loading;
    T Get<T>(string name) where T:class{return (T)root.FindName(name);}
    Button ButtonOf(string name){return Get<Button>(name);}
    internal AdventureWindow(AdventureTrail data,bool connected,LocalFeed local=null,Listen settings=null){
      trail=data;live=connected;feed=local;
      voice=new Listen(Dispatcher);
      if(settings!=null){voice.UseLocal=settings.UseLocal;voice.Names=settings.Names;voice.Manual=settings.Manual;}
      Title="冒险记忆 · 篝火";ShowInTaskbar=false;WindowStartupLocation=WindowStartupLocation.CenterScreen;
      Width=818;Height=574;MinWidth=730;MinHeight=535;
      using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Adventure"))
        root=(Grid)XamlReader.Load(stream);
      Content=root;
      pages=Get<ComboBox>("Pages");entries=Get<ListBox>("Entries");
      title=Get<TextBox>("Heading");note=Get<TextBox>("Note");status=Get<TextBlock>("Status");
      title.MaxLength=AdventureEntry.TitleLimit;note.MaxLength=AdventureEntry.NoteLimit;
      noteSource=Get<ComboBox>("NoteSource");
      noteSource.ItemsSource=AdventureEntry.Sources;
      voice.Status=delegate(string text){status.Text=text;UpdateActions();};
      ButtonOf("Dictate").Click+=delegate{
        if(dictating){
          if(voice.CanFinish){voice.EndPhrase();UpdateActions();}
          else CancelSpeech();
          return;
        }
        StartSpeech(done=>voice.Start(part=>{},done));
      };
      ButtonOf("Clues").Click+=delegate{Run(ChooseClue);};
      ButtonOf("Reveal").Click+=delegate{Run(Reveal);};
      ButtonOf("Skip").Click+=delegate{Run(()=>KeepWriting(false));};
      ButtonOf("Detach").Click+=delegate{Run(()=>KeepWriting(true));};
      noteSource.SelectionChanged+=delegate{if(!loading)UpdateActions();};
      ButtonOf("Ask").ToolTip=live?"预览后单独确认，使用独立的一次性对话":"先在黑猫菜单切换到 Astra 模式";
      pages.SelectionChanged+=delegate{
        if(loading||pages.SelectedItem==null)return;
        if(!Discard()){SelectPage(branch);return;}
        ShowBranch((string)((ComboBoxItem)pages.SelectedItem).Tag,null);
      };
      entries.SelectionChanged+=delegate{
        if(loading||entries.SelectedItem==null)return;
        var next=(AdventureEntry)((ListBoxItem)entries.SelectedItem).Tag;
        if(!Discard()){SelectEntry(selected);return;}
        Display(next);
      };
      title.TextChanged+=delegate{if(!loading)UpdateActions();};
      note.TextChanged+=delegate{if(!loading)UpdateActions();};
      ButtonOf("Reload").Click+=delegate{if(Discard())Run(()=>Reload(null));};
      ButtonOf("Capture").Click+=delegate{if(Discard())Run(()=>Reload(trail.SaveLast(branch)));};
      ButtonOf("NewNote").Click+=delegate{
        if(!Discard())return;
        SelectEntry(null);Display(null);title.Focus();
      };
      ButtonOf("Save").Click+=delegate{Run(Save);};
      ButtonOf("Delete").Click+=delegate{Run(Delete);};
      ButtonOf("Ask").Click+=delegate{Run(Ask);};
      var monitor=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
      monitor.Tick+=delegate{RefreshActions();};
      Loaded+=delegate{monitor.Start();};
      Closed+=delegate{monitor.Stop();trail.PageChanged-=RefreshActions;HideOriginal();voice.Dispose();};
      Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs args){CancelSpeech();if(!Discard())args.Cancel=true;};
      PreviewKeyDown+=delegate(object sender,KeyEventArgs args){
        if(args.Key==Key.Escape){args.Handled=true;if(dictating)CancelSpeech();else Close();}
      };
      Reload(null);
      trail.PageChanged+=RefreshActions;
    }
    void HideOriginal(){
      Get<TextBlock>("Original").Text="";
      Get<ScrollViewer>("Excerpt").Visibility=Visibility.Collapsed;
      ButtonOf("Reveal").Content="核对原文";
    }
    void Reveal(){
      if(Get<ScrollViewer>("Excerpt").Visibility==Visibility.Visible){
        HideOriginal();status.Text="已收起原文。保存时只记检定结果和你填写的内容。";return;
      }
      string line=draft!=null&&branch==trail.Refresh()?feed.Original(branch,draft):null;
      if(line==null){RefreshActions();return;}
      Get<TextBlock>("Original").Text=line;
      var excerpt=Get<ScrollViewer>("Excerpt");
      excerpt.Visibility=Visibility.Visible;excerpt.ScrollToEnd();
      ButtonOf("Reveal").Content="收起原文";
      status.Text="仅本机显示这一行。保存时只记检定结果和你填写的内容。";
    }
    bool Stale(){
      return selected==null&&branch!=AdventureTrail.Offline&&
        (branch!=trail.Current||draft!=null&&!feed.Contains(branch,draft));
    }
    internal void RefreshActions(){
      if(loading||branch==null)return;
      UpdateClues();
      bool current=branch!=AdventureTrail.Offline&&branch==trail.Current;
      foreach(ComboBoxItem choice in pages.Items){
        string id=(string)choice.Tag;
        if(id!=AdventureTrail.Offline&&id!=trail.Current&&choice.Content.ToString().StartsWith("本次载入"))
          choice.Content="之前载入  ·  "+id.Substring(0,6);
      }
      ButtonOf("Capture").IsEnabled=!dictating&&current;
      ButtonOf("NewNote").IsEnabled=!dictating&&(current||branch==AdventureTrail.Offline);
      if(Stale()){
        HideOriginal();
        Get<TextBlock>("Source").Text="草稿已暂停  ·  转为独立手记时只保留你的文字和来源";
        Get<Border>("FactsPanel").Visibility=Visibility.Collapsed;
        Get<TextBlock>("Context").Text=branch!=trail.Current?
          "载入已改变或连接中断。草稿留在原页，可将自己写的内容转为独立手记。":
          "所选线索已过期。可以将自己写的内容转为独立手记。";
      }else if(current){
        Get<TextBlock>("Context").Text="仅本次载入。重读存档后另开一页，不自动合并。  ·  "+trail.Status;
      }else if(branch!=AdventureTrail.Offline){
        Get<TextBlock>("Context").Text="历史记录与当前游戏分开。可以修订手记，不能向旧分支追加战斗。";
      }
      UpdateActions();
    }
    void KeepWriting(bool independent){
      if(dictating||selected!=null)return;
      trail.Refresh();
      if(independent!=Stale()||!independent&&draft==null){RefreshActions();return;}
      string heading=title.Text,body=note.Text;
      int source=noteSource.SelectedIndex;
      if(draft!=null&&heading.Trim()==Exploration.Label(draft.Code))heading="";
      if(independent){
        SelectPage(AdventureTrail.Offline);
        ShowBranch(AdventureTrail.Offline,null);
      }else feed.Forget(draft);
      SelectEntry(null);Display(null);
      title.Text=String.IsNullOrWhiteSpace(heading)&&!String.IsNullOrWhiteSpace(body)?
        "随行手记 "+DateTime.Now.ToString("MM-dd HH:mm"):heading;
      note.Text=body;noteSource.SelectedIndex=source;
      RefreshActions();
      status.Text=independent?"已转为独立草稿，不关联读档。核对后再保存。":"已忽略这条线索。自己填写的内容仍可编辑。";
      note.Focus();
    }
    void UpdateClues(){
      int count=feed==null||branch!=trail.Current?0:feed.Count(branch);
      ButtonOf("Clues").Content=count==0?"探索线索":"探索线索 · "+count;
    }
    void ChooseClue(){
      if(feed==null){status.Text="请先在黑猫右键菜单开启「增量读取原文（仅本机）」。";return;}
      if(branch==AdventureTrail.Offline||branch!=trail.Refresh()){
        status.Text="探索线索只在本次载入可用。请连接游戏后刷新。";return;
      }
      var items=feed.Clues(branch);
      if(items.Length==0){status.Text=feed.Summary(branch)+"。"+feed.Status;return;}
      var anchor=ButtonOf("Clues");
      var menu=ClueMenu(items);
      menu.PlacementTarget=anchor;menu.Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom;
      menu.IsOpen=true;
    }
    internal ContextMenu ClueMenu(Exploration[] items){
      var menu=new ContextMenu{FontFamily=new FontFamily("Microsoft YaHei UI"),FontSize=14};
      foreach(var clue in items){
        var row=new MenuItem{Header=clue.Stamp+"   "+Exploration.Label(clue.Code)};
        row.Click+=delegate{Run(()=>PickClue(clue));};
        menu.Items.Add(row);
      }
      return menu;
    }
    void PickClue(Exploration clue){
      if(dictating||!Discard())return;
      if(feed==null||branch!=trail.Refresh()||!feed.Contains(branch,clue)){status.Text="线索已过期，请刷新。";return;}
      SelectEntry(null);Display(null,clue);note.Focus();
    }
    internal void StartSpeech(Action<Action<string,string>> start){
      if(dictating||note.Text.Length>=AdventureEntry.NoteLimit)return;
      int token=++utterance;
      SetRecording(true);
      status.Text="本机听写中。按 Esc 取消，只追加到当前草稿。";
      start(delegate(string text,string error){
        if(!dictating||token!=utterance)return;
        SetRecording(false);
        if(error!=null||String.IsNullOrWhiteSpace(text)){status.Text=error??"没听清，请重试。";return;}
        string next=note.Text+(note.Text.Length>0?Environment.NewLine:"")+text.Trim();
        if(next.Length>AdventureEntry.NoteLimit){status.Text="超过手记上限，原稿保留。请分短句重试。";return;}
        note.Text=next;
        if(String.IsNullOrWhiteSpace(title.Text))title.Text="随行手记 "+DateTime.Now.ToString("MM-dd HH:mm");
        note.CaretIndex=next.Length;note.ScrollToEnd();
        status.Text="已追加到原稿。请核对内容与来源，尚未保存或发送。";
      });
    }
    void SetRecording(bool value){
      dictating=value;
      pages.IsEnabled=entries.IsEnabled=noteSource.IsEnabled=ButtonOf("Reload").IsEnabled=ButtonOf("Clues").IsEnabled=!value;
      title.IsReadOnly=note.IsReadOnly=value;
      RefreshActions();
    }
    internal void CancelSpeech(){
      if(!dictating)return;
      voice.Dispose();SetRecording(false);status.Text="听写已取消，原稿保留。";
    }
    void Run(Action task){
      try{task();}
      catch(Notice e){status.Text=e.Message;}
      catch(Exception){status.Text="操作未完成。请检查本机记录文件、内容长度与权限。";}
    }
    bool Dirty(){
      return draft!=null||title.Text!=(selected==null?"":selected.Title)||note.Text!=(selected==null?"":selected.Note)
        ||(!String.IsNullOrWhiteSpace(note.Text)&&noteSource.SelectedIndex!=(selected==null?0:selected.Source));
    }
    bool Discard(){
      return !Dirty()||MessageBox.Show(this,"当前修改还没保存。放弃修改吗？","冒险记忆",
        MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
    }
    void Reload(AdventureEntry focus){
      var all=trail.Store.Read();
      string current=trail.Refresh();
      records=all;
      loading=true;pages.Items.Clear();
      var names=new HashSet<string>();
      if(current!=AdventureTrail.Offline){
        names.Add(current);
        pages.Items.Add(new ComboBoxItem{Tag=current,Content="本次载入  ·  "+current.Substring(0,6)});
      }
      names.Add(AdventureTrail.Offline);
      pages.Items.Add(new ComboBoxItem{Tag=AdventureTrail.Offline,Content="独立手记  ·  不关联读档"});
      foreach(var item in records){
        if(!names.Add(item.Branch))continue;
        pages.Items.Add(new ComboBoxItem{Tag=item.Branch,Content="历史  "+item.When.ToString("MM-dd HH:mm")+"  ·  "+item.Branch.Substring(0,6)});
      }
      string which=focus!=null&&names.Contains(focus.Branch)?focus.Branch:current;
      SelectPage(which);
      ShowBranch(which,focus);
    }
    void SelectPage(string id){
      loading=true;
      foreach(ComboBoxItem page in pages.Items)if((string)page.Tag==id){pages.SelectedItem=page;break;}
      loading=false;
    }
    void SelectEntry(AdventureEntry item){
      loading=true;
      entries.SelectedIndex=-1;
      if(item!=null)foreach(ListBoxItem row in entries.Items){
        if(((AdventureEntry)row.Tag).Id==item.Id){entries.SelectedItem=row;entries.ScrollIntoView(row);break;}
      }
      loading=false;
    }
    void ShowBranch(string id,AdventureEntry focus){
      branch=id;
      loading=true;entries.Items.Clear();
      AdventureEntry next=null;
      foreach(var item in records){
        if(item.Branch!=id)continue;
        if(next==null||focus!=null&&item.Id==focus.Id)next=item;
        var cell=new StackPanel();
        cell.Children.Add(new TextBlock{Text=item.Title,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis});
        string kind=item.Check!=0?"探索检定":item.Facts!=null?"战斗摘要":item.Source==0?"手记":AdventureEntry.Sources[item.Source];
        cell.Children.Add(new TextBlock{Text=item.When.ToString("MM-dd HH:mm")+"  ·  "+kind,
          Foreground=Brushes.SaddleBrown,FontSize=12,Margin=new Thickness(0,3,0,0)});
        entries.Items.Add(new ListBoxItem{Tag=item,Content=cell,ToolTip=item.Title});
      }
      Get<TextBlock>("Empty").Visibility=next==null?Visibility.Visible:Visibility.Collapsed;
      if(id==AdventureTrail.Offline)
        Get<TextBlock>("Context").Text="独立手记不关联任何存档。进入游戏后点刷新，可查看本次载入。";
      SelectEntry(next);Display(next);
    }
    void Display(AdventureEntry item,Exploration clue=null){
      loading=true;selected=item;draft=clue;
      HideOriginal();
      Get<TextBlock>("Stamp").Text=clue==null?"":"本机读取  "+clue.Stamp;
      int check=clue!=null?clue.Code:item==null?0:item.Check;
      title.Text=item!=null?item.Title:clue==null?"":Exploration.Label(check);note.Text=item==null?"":item.Note;
      noteSource.SelectedIndex=item==null?0:item.Source;
      bool battle=item!=null&&item.Facts!=null;
      Get<TextBlock>("Source").Text=clue!=null?"探索线索  ·  核对后点保存，可补充手记":item==null?"新手记  ·  可直接听写或输入文字":
        item.When.ToString("yyyy-MM-dd HH:mm")+"  ·  "+(battle?"只读战斗统计  /  可补充手记":check!=0?"只读探索检定":"玩家手记");
      Get<Border>("FactsPanel").Visibility=battle||check!=0?Visibility.Visible:Visibility.Collapsed;
      Get<TextBlock>("Facts").Text=clue!=null?"日志识别  ·  "+Exploration.Label(check)+"  ·  人物和后果未知":
        battle?item.Facts.Summary():check!=0?Exploration.Evidence(check):"";
      status.Text="本机明文保存。主动发言不会读取这些记录。只有预览并确认后才发送选中的一条。";
      loading=false;RefreshActions();
    }
    void UpdateActions(){
      Get<TextBlock>("Count").Text=note.Text.Length+" / "+AdventureEntry.NoteLimit;
      ButtonOf("Dictate").Content=!dictating?"听写":voice.CanFinish?"完成":"取消";
      ButtonOf("Dictate").IsEnabled=dictating||note.Text.Length<AdventureEntry.NoteLimit;
      bool expired=Stale(),pending=draft!=null&&!expired;
      Get<DockPanel>("Review").Visibility=pending?Visibility.Visible:Visibility.Collapsed;
      ButtonOf("Skip").Visibility=pending?Visibility.Visible:Visibility.Collapsed;
      ButtonOf("Detach").Visibility=expired?Visibility.Visible:Visibility.Collapsed;
      ButtonOf("Delete").Visibility=selected!=null?Visibility.Visible:Visibility.Collapsed;
      ButtonOf("Ask").Visibility=selected!=null?Visibility.Visible:Visibility.Collapsed;
      ButtonOf("Skip").IsEnabled=ButtonOf("Detach").IsEnabled=!dictating;
      ButtonOf("Save").IsEnabled=!dictating&&!expired&&(selected!=null||ButtonOf("NewNote").IsEnabled)&&Dirty()&&!String.IsNullOrWhiteSpace(title.Text)
        &&(!String.IsNullOrWhiteSpace(note.Text)||draft!=null||selected!=null&&(selected.Facts!=null||selected.Check!=0));
      ButtonOf("Delete").IsEnabled=!dictating&&selected!=null;
      ButtonOf("Ask").IsEnabled=!dictating&&live&&selected!=null&&!Dirty();
    }
    void Save(){
      int source=noteSource.SelectedIndex;
      var saved=draft!=null?trail.SaveClue(branch,feed,draft,title.Text,note.Text,source):
        selected==null?trail.AddNote(branch,title.Text,note.Text,source):trail.Store.Change(selected,title.Text,note.Text,source);
      Reload(saved);status.Text="已保存到本机。";
    }
    void Delete(){
      if(selected==null||MessageBox.Show(this,"删除这条记录和相关手记？未保存的修改也会丢失。游戏和最近一战不受影响。",
        "删除本机记录",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
      trail.Store.Change(selected,null,null);
      Reload(selected);status.Text="已删除这条本机记录。";
    }
    void Ask(){
      if(!live||selected==null||Dirty())return;
      var preview=new AdventurePreview(selected,trail.Store){Owner=this};
      preview.ShowDialog();
    }
  }

  // Standalone preview and response. Never reuse the chat or attach its journal.
  internal sealed class AdventurePreview:OneShotPreview {
    internal AdventurePreview(AdventureEntry item,AdventureStore data)
      :base(item.Preview(),"冒险回想",true,delegate(string prompt){
          var row=data.Read().Find(e=>e.Id==item.Id);
          return row!=null&&row.Branch==item.Branch&&row.Preview()==prompt;
        },"不附便笺、其他记录或聊天。回复只在这里显示。"){}
  }

  internal sealed class SightPreview:OneShotPreview {
    internal SightPreview(SightFrame frame,bool live,Func<bool> current,
        Func<CancellationToken,Task> verify,SightReport reunion=null)
      :base(frame.Trial?"队员对照只在本机显示。":(reunion??new SightReport(frame.Theirs)).Prompt(),
        reunion==null?"旅伴见闻":"会合简报",live&&!frame.Demo&&!frame.Trial&&verify!=null,
        ignored=>!frame.Demo&&!frame.Trial&&current(),frame.Demo||frame.Trial?"演练和队员对照无法发送。":
        live?"发送前再核对角色。只附旅伴的匿名数量和距离分段，不附你的视角、角色名或手记。":"本地试玩，无法发送。切换 Astra 模式后可重新观察。",verify){}
  }

  internal abstract class OneShotPreview:Window {
    readonly TextBox text;
    readonly TextBlock info;
    readonly Button submit;
    readonly Func<string,bool> valid;
    readonly Func<CancellationToken,Task> verify;
    readonly CancellationTokenSource stopped=new CancellationTokenSource();
    readonly bool enabled;
    readonly string topic;
    readonly string prompt;
    Astra client;
    protected OneShotPreview(string message,string subject,bool canSend,Func<string,bool> check,string detail,
        Func<CancellationToken,Task> beforeSend=null){
      prompt=message;topic=subject;enabled=canSend;valid=check;verify=beforeSend;
      Width=510;Height=432;MinWidth=420;MinHeight=310;
      WindowStartupLocation=WindowStartupLocation.CenterOwner;ShowInTaskbar=false;
      Title=(canSend?"发送预览":"本机预览")+" · "+topic;FontFamily=new FontFamily("Microsoft YaHei UI");
      Background=new SolidColorBrush(Color.FromRgb(255,249,235));
      var panel=new DockPanel{Margin=new Thickness(20)};
      Content=panel;
      info=new TextBlock{Text=(canSend?"确认后将下方整段文字单独发给 GPT-6.3 Astra，消耗 Codex 订阅额度，预留 15%。":"")+detail,
        FontSize=14,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,12)};
      DockPanel.SetDock(info,Dock.Top);panel.Children.Add(info);
      var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,12,0,0)};
      DockPanel.SetDock(actions,Dock.Bottom);panel.Children.Add(actions);
      actions.Children.Add(new Button{Content="关闭",IsCancel=true,Padding=new Thickness(16,6,16,6)});
      submit=new Button{Content="确认并发送这一条",Margin=new Thickness(9,0,0,0),Padding=new Thickness(16,6,16,6),
        Foreground=Brushes.White,Background=new SolidColorBrush(Color.FromRgb(25,103,88))};
      if(canSend)actions.Children.Add(submit);
      text=new TextBox{Text=prompt,IsReadOnly=true,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,Padding=new Thickness(10),
        FontSize=15,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
      panel.Children.Add(text);
      submit.Click+=delegate{Send();};
      Closed+=delegate{stopped.Cancel();stopped.Dispose();if(client!=null)client.Dispose();client=null;};
    }
    internal bool Unchanged(){return enabled&&!stopped.IsCancellationRequested&&valid(prompt);}
    internal Task<string> RequestReply(Astra connection){
      if(!Unchanged())throw new Notice("内容已失效或仅供本机查看。未发送。");
      connection.Reserve=15;
      Func<Task> check=null;
      if(verify!=null)check=()=>verify(stopped.Token);
      return connection.Reply(prompt,"",null,Unchanged,check);
    }
    async void Send(){
      if(!enabled||!submit.IsEnabled)return;
      submit.IsEnabled=false;
      info.Text="正在等 Astra 回复。关闭会停止等待，已处理的请求可能消耗额度。";
      client=new Astra{Reserve=15};
      try{
        var answer=await RequestReply(client);
        if(client==null)return;
        if(!Unchanged()){info.Text="上下文已变化，已丢弃回复。已处理的请求可能消耗额度。";return;}
        Title="Astra · "+topic;info.Text="独立的一次回应。关闭后不会写入冒险记忆。";
        text.Text=answer;text.ScrollToHome();
      }catch(Notice e){if(client!=null)info.Text=e.Message;}
      catch(Exception){if(client!=null)info.Text="无法完成这次回应。请检查记录或订阅连接。";}
      finally{if(client!=null)client.Dispose();client=null;}
    }
  }
}
