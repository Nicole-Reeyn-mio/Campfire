using System;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Campfire {
  // Only the player's explicit note goes here. Never read or write dialogue transcripts.
  internal sealed class Journal {
    internal const int Limit=600;
    static readonly Encoding Utf8=new UTF8Encoding(false,true);
    readonly string folder;
    readonly string file;
    internal Journal(string root){
      if(String.IsNullOrEmpty(root)) throw new IOException("未找到本机数据目录。");
      folder=root;
      file=Path.Combine(folder,"journal.txt");
    }
    internal static Journal ForPlayer(){
      string local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
      if(String.IsNullOrEmpty(local)) throw new IOException("未找到本机数据目录。");
      return new Journal(Path.Combine(local,"Campfire"));
    }
    internal string Read(){
      if(!File.Exists(file)) return "";
      if(new FileInfo(file).Length>4096) throw new InvalidDataException("便笺过大。");
      var value=File.ReadAllText(file,Utf8);
      if(value.Length>Limit) throw new InvalidDataException("便笺超出长度限制。");
      return value;
    }
    internal void Save(string text){
      if(text==null || text.Length>Limit) throw new ArgumentException("便笺超出长度限制。");
      if(String.IsNullOrWhiteSpace(text)){
        if(File.Exists(file)) File.Delete(file);
        return;
      }
      Directory.CreateDirectory(folder);
      string temp=Path.Combine(folder,Path.GetRandomFileName());
      try{
        using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
        using(var writer=new StreamWriter(f,Utf8)) writer.Write(text);
        if(File.Exists(file)) File.Replace(temp,file,null);
        else File.Move(temp,file);
      } finally {
        if(File.Exists(temp)) File.Delete(temp);
      }
    }
  }

  internal sealed class JournalWindow : Window {
    readonly TextBox note;
    readonly CheckBox share;
    readonly TextBlock count;
    readonly Journal store;
    readonly string original, active;
    readonly bool hasThread;
    internal string Attachment {get;private set;}
    internal bool Cleared {get;private set;}

    static TextBlock Caption(string s,int size,string color) {
      return new TextBlock{Text=s,FontSize=size,TextWrapping=TextWrapping.Wrap,
        Foreground=(Brush)new BrushConverter().ConvertFromString(color),Margin=new Thickness(0,3,0,6)};
    }
    internal JournalWindow(Journal journal,bool live,string current,bool connected) {
      store=journal; original=store.Read(); active=current; hasThread=connected;
      Title="旅伴记忆 · 篝火"; FontFamily=new FontFamily("Microsoft YaHei UI");
      Width=456;SizeToContent=SizeToContent.Height;ResizeMode=ResizeMode.NoResize;
      ShowInTaskbar=false; WindowStartupLocation=WindowStartupLocation.CenterOwner;
      Background=new SolidColorBrush(Color.FromRgb(255,250,235));
      var pane=new StackPanel{Margin=new Thickness(22,15,22,18)};
      Content=pane;
      var heading=Caption("下次见面，想让我记住什么？",19,"#44273A");
      heading.FontWeight=FontWeights.Bold;
      pane.Children.Add(heading);
      pane.Children.Add(Caption("只保存你写在这里的内容。可以写下喜欢的称呼、一起定的暗号，或上次分别时的约定。",13,"#654537"));
      note=new TextBox{Text=original,FontSize=15,MinHeight=140,MaxLength=Journal.Limit,
        Height=156,Padding=new Thickness(9),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
        TextWrapping=TextWrapping.Wrap,AcceptsReturn=true,Background=Brushes.White};
      pane.Children.Add(note);
      count=Caption("",12,"#775443");count.HorizontalAlignment=HorizontalAlignment.Right;
      pane.Children.Add(count);
      share=new CheckBox{IsEnabled=live,IsChecked=live && active.Length>0 && active==original,
        Content=live?"下一次发送时，将这份便笺附给 Astra":"切换到 Astra 模式后，可选择附上便笺",FontSize=14};
      pane.Children.Add(share);
      pane.Children.Add(Caption("保存在当前 Windows 用户的本机明文文件中。勾选后，便笺会随新对话的第一句联网发送，消耗额度。结束该对话后需重新选择。",12,"#775443"));
      var actions=new DockPanel{Margin=new Thickness(0,10,0,0)};
      var clear=new Button{Content="清空草稿",Padding=new Thickness(9,5,9,5)};
      DockPanel.SetDock(clear,Dock.Left); actions.Children.Add(clear);
      var right=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
      var cancel=new Button{Content="取消",IsCancel=true,Padding=new Thickness(12,5,12,5)};
      var save=new Button{Content="保存",Margin=new Thickness(8,0,0,0),Padding=new Thickness(18,5,18,5),
        Background=new SolidColorBrush(Color.FromRgb(34,105,96)),Foreground=Brushes.White};
      right.Children.Add(cancel);right.Children.Add(save);actions.Children.Add(right);pane.Children.Add(actions);
      clear.Click+=delegate{note.Clear();share.IsChecked=false;note.Focus();};
      note.TextChanged+=delegate{Refresh(live);};
      save.Click+=delegate{Commit();};
      Refresh(live);
    }
    void Refresh(bool live){
      count.Text=note.Text.Length+" / "+Journal.Limit;
      share.IsEnabled=live&&!String.IsNullOrWhiteSpace(note.Text);
      if(!share.IsEnabled) share.IsChecked=false;
    }
    void Commit(){
      string next=note.Text.Trim();
      string attachment=share.IsChecked==true?next:"";
      bool delete=next.Length==0&&original.Length!=0;
      bool reset=hasThread&&active!=attachment;
      string warning=(delete?"将删除本机便笺。\n":"")+
        (reset?"更改附带的记忆会结束当前 Astra 对话。已发出的内容无法撤回。\n":"");
      if(warning.Length!=0 && MessageBox.Show(this,warning+"确认保存吗？","旅伴记忆",MessageBoxButton.YesNo,
          MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
      try{
        if(store.Read()!=original) {
          MessageBox.Show(this,"便笺已在其他地方改动。请先复制你的草稿，取消后重新打开。","旅伴记忆");
          return;
        }
        if(next!=original) store.Save(next);
      }catch(Exception){
        MessageBox.Show(this,"未能保存，请检查本机文件权限。原会话未改变。","旅伴记忆");return;
      }
      Cleared=delete;Attachment=attachment;DialogResult=true;
    }
  }
}
