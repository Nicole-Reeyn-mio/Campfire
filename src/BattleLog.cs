using System;
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Web.Script.Serialization;
using Obj = System.Collections.Generic.Dictionary<string,object>;

namespace Campfire {
  // Body and actor labels stay local. Facts is the only exportable projection.
  internal sealed class BattleLog {
    internal readonly string Caption, Body;
    internal readonly bool Valid;
    internal string Key;
    internal BattleFacts Facts;
    internal static BattleFacts ConfirmedFacts(string path,Party state){
      if(state.Key==null||state.Fighting||state.Serial<=0)return null;
      var log=Read(path);
      return log.Key==state.Key?log.Facts:null;
    }
    internal readonly List<string[]> Evidence=new List<string[]>();
    internal string Compare(string line){
      foreach(var pair in Evidence)
        if(line.Contains(pair[0])&&Regex.IsMatch(line,@"(?<![0-9])"+pair[1]+@"(?![0-9])")&&line.Contains(pair[2]))
          return "〔目标名、点数与类型相符，待核〕";
      return "";
    }

    BattleLog(string caption,string body,bool valid=false){
      Caption=caption; Body=body; Valid=valid;
    }
    static int Number(Obj row,string field,int min,int max){
      int value=(int)row[field];
      if(value<min || value>max)throw new InvalidDataException();
      return value;
    }
    internal static string Plain(string s,int length){
      if(s==null||s.Length>length)throw new InvalidDataException();
      return Regex.Replace(s,@"[\p{Cc}\p{Cf}\p{Zl}\p{Zp}]+"," ").Trim();
    }
    static string Label(Obj row,string fallback){
      if(!row.ContainsKey("label"))return fallback;
      string value=Plain((string)row["label"],180);
      return value.Length==0?fallback:value;
    }
    static string Damage(string type){
      switch(type){
        case "Slashing":return "挥砍";
        case "Piercing":return "穿刺";
        case "Bludgeoning":return "钝击";
        case "Fire":return "火焰";
        case "Cold":return "寒冷";
        case "Acid":return "强酸";
        case "Thunder":return "雷鸣";
        case "Lightning":return "闪电";
        case "Poison":return "毒素";
        case "Psychic":return "心灵";
        case "Radiant":return "光耀";
        case "Force":return "力场";
        case "Necrotic":return "黯蚀";
        case "None":return "";
        default:return type;
      }
    }
    static string Actor(Obj row,string key,Dictionary<int,string> names){
      if(!row.ContainsKey(key))return "未知对象";
      int n=Number(row,key,1,10128);
      string label;
      return names.TryGetValue(n,out label)?label:(n<10000?"队员"+n:"对象"+(n-10000));
    }
    static string Detail(Obj row,string kind,Dictionary<int,string> names){
      string group=row.ContainsKey("link")?"#"+Number(row,"link",1,Int32.MaxValue)+"  ":"";
      string who=Actor(row,"src",names);
      string target=Actor(row,"dst",names);
      if(row.ContainsKey("owner"))who+="（归属 "+Actor(row,"owner",names)+"）";
      string name=Label(row,"未知技能");
      switch(kind){
        case "aim":return group+who+" 选定目标 "+target+"  「"+name+"」";
        case "cast":return group+who+" 施放「"+name+"」";
        case "attack":
          int amount=Number(row,"a",0,1000000);
          return group+who+" → "+target+"   "+amount+" 点"+Damage(Label(row,""))+"伤害";
        case "miss":return group+who+" → "+target+"   未命中";
        case "status":
          string status=Label(row,"");
          if(status==""||Regex.IsMatch(status,@"^%+\s*EMPTY$",RegexOptions.IgnoreCase))return "";
          return group+who+" → "+target+"   状态「"+status+"」";
        case "use":case "fail":return who+" 使用「"+Label(row,"未识别物品")+"」"+(kind=="fail"?"失败":"成功");
        case "down":return who+" 倒地";
        case "up":return who+" 解除倒地";
        case "death":return who+" 死亡";
        default:throw new InvalidDataException();
      }
    }
    static string Describe(Obj row,string kind,Dictionary<int,string> names,int version){
      switch(kind){
        case "begin":return "开始记录战斗";
        case "end":return "队伍已脱离战斗";
        case "interrupted":return "切换或载入游戏，记录中断";
        case "gap":return "部分状态缺失，已重新读取";
        case "round":return "第 "+Number(row,"a",0,100000)+" 轮";
      }
      if(version==2&&!row.ContainsKey("slot"))return Detail(row,kind,names);
      Number(row,"slot",1,9999);
      string who=Actor(row,"slot",names)+"  ";
      switch(kind){
        case "turn":return who+"回合开始";
        case "done":return who+"回合结束";
        case "seen":return who+"正在行动（采样）";
        case "idle":return who+"等待回合（采样）";
        case "absent":return who+"离开队伍列表";
        case "member":
        case "hp":
        case "limit":
          int a=Number(row,"a",0,1000000), b=Number(row,"b",0,1000000);
          if(kind=="member"){
            if(b<1||a>b)throw new InvalidDataException();
            return who+"生命  "+a+" / "+b;
          }
          if(kind=="limit")return who+"生命上限  "+a+" → "+b;
          return who+"生命  "+a+" → "+b+"  ("+(b>a?"+":"")+(b-a)+")";
        default:throw new InvalidDataException();
      }
    }
    internal static BattleLog Read(string path){
      if(!File.Exists(path))return new BattleLog("还没有记录",
        "启用 Campfire Observer 后，进入一场战斗。\n\n不用提前打开这个窗口。战后点「战斗回顾」或重新打开即可。");
      try{
        var stamp=File.GetLastWriteTimeUtc(path);
        byte[] bytes;
        const int limit=524288;
        using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)){
          long size=f.Length;
          if(size<2||size>limit)throw new InvalidDataException();
          bytes=new byte[(int)size];
          if(f.Read(bytes,0,bytes.Length)!=size||size!=f.Length||File.GetLastWriteTimeUtc(path)!=stamp)
            throw new IOException();
        }
        var json=new JavaScriptSerializer{MaxJsonLength=limit,RecursionLimit=6};
        var data=(Obj)json.DeserializeObject(new UTF8Encoding(false,true).GetString(bytes));
        var rows=(object[])data["events"];
        int version=(int)data["version"];
        if((version!=1&&version!=2)||rows.Length<1||rows.Length>200)throw new InvalidDataException();
        var names=new Dictionary<int,string>();
        if(version==2){
          var actors=(object[])data["actors"];
          if(actors.Length>128)throw new InvalidDataException();
          var counts=new Dictionary<string,int>();
          foreach(Obj actor in actors){
            string label=Label(actor,"");
            int count;
            counts.TryGetValue(label,out count);
            counts[label]=count+1;
          }
          var numbered=new Dictionary<string,int>();
          foreach(Obj actor in actors){
            int n=Number(actor,"n",1,10128);
            string suffix=n<10000?"队员"+n:"对象"+(n-10000);
            var label=Label(actor,"");
            if(label=="")label=suffix;
            else if(n<10000)label+="（"+suffix+"）";
            else if(counts[label]>1){
              int index;
              numbered.TryGetValue(label,out index);
              numbered[label]=++index;
              label+="（"+index+"）";
            }
            names.Add(n,label);
          }
        }
        bool trimmed=(bool)data["trimmed"],closed=(bool)data["closed"];
        string last=null;
        var body=new StringBuilder();
        if(trimmed)body.AppendLine("已达到 200 条，只保留最近的记录。");
        if((bool)data["limited"])body.AppendLine("部分游戏事件未接通，可能漏记。");
        var evidence=new List<string[]>();
        var positive=new HashSet<string>();
        var rounds=new HashSet<int>();
        var facts=new BattleFacts{Partial=trimmed||(bool)data["limited"]};
        int round=-1,total=0,hits=0,deaths=0,ups=0,downs=0;
        foreach(Obj r in rows){
          string k=(string)r["kind"];
          if(r.ContainsKey("edge"))continue;
          if(k=="gap")facts.Partial=true;
          if(k=="round")round=(int)r["a"];
          if(k=="death")deaths++;
          if(k=="up")ups++;
          if(k=="down")downs++;
          bool hit=k=="attack"&&(int)r["a"]>0;
          if(round>0&&(hit||k=="cast"||k=="aim"||k=="use"||k=="fail"||k=="miss"))rounds.Add(round);
          if(!hit)continue;
          hits++;total+=Number(r,"a",1,1000000);
          facts.Peak=Math.Max(facts.Peak,(int)r["a"]);
          if(r.ContainsKey("dst")&&Number(r,"dst",1,10128)<10000)facts.PartyDamage+=(int)r["a"];
          if(r.ContainsKey("link")&&r.ContainsKey("dst"))positive.Add(r["link"]+"/"+r["dst"]);
          string target=Actor(r,"dst",names).Split('（')[0],type=Damage(Label(r,""));
          if(target.Length>0&&target!="未知对象"&&type.Length>0)evidence.Add(new[]{target,r["a"].ToString(),type});
        }
        if(version==2)body.AppendFormat("结构化事件 · 当前保留片段\n有动作 {0} 轮，正伤害 {1} 次共 {2} 点（双方合计）。倒地 {3} 次，解除 {4} 次，死亡 {5} 次。未推断击杀者。\n\n",rounds.Count,hits,total,downs,ups,deaths);
        int prior=0;
        for(int i=0;i<rows.Length;i++){
          var row=(Obj)rows[i];
          string kind=(string)row["kind"];
          if((i==0&&!trimmed&&kind!="begin")||(i>0&&kind=="begin")||
            (i<rows.Length-1&&(kind=="end"||kind=="interrupted")))throw new InvalidDataException();
          int seconds=Number(row,"t",prior,Int32.MaxValue);
          prior=seconds;
          string desc=Describe(row,kind,names,version);
          last=kind;
          if(desc=="")continue;
          if(kind=="round"&&i>0){
            body.AppendLine();
            if(version==2&&!rounds.Contains((int)row["a"]))desc+="（未记录到动作）";
          }
          if(kind=="attack"&&(int)row["a"]==0)desc+="（零值回调，不计入）";
          if(kind=="miss"&&row.ContainsKey("link")&&row.ContainsKey("dst")&&positive.Contains(row["link"]+"/"+row["dst"]))
            desc+="（同一动作对该目标也有伤害，不能判定整招落空）";
          if(row.ContainsKey("edge")){
            if((string)row["edge"]=="before")desc="战前 8 秒内 · "+desc;
            else if((string)row["edge"]=="after")desc="战后 +"+Number(row,"delay",0,16)+" 秒 · "+desc;
            else throw new InvalidDataException();
            body.AppendLine("相邻记录    "+desc);
          }else body.AppendFormat("{0:00}:{1:00}    {2}",seconds/60,seconds%60,desc).AppendLine();
        }
        if(closed!=(last=="end"||last=="interrupted"))throw new InvalidDataException();
        string result=last=="end"?"已脱战":last=="interrupted"?"记录中断":"未记录到结束";
        var log=new BattleLog(stamp.ToLocalTime().ToString("MM-dd HH:mm:ss")+" 更新   ·   "+result+(version==1?" · 基础记录":"")+
          "   ·   "+rows.Length+" 条",body.ToString().TrimEnd(),true);
        log.Evidence.AddRange(evidence);
        if(data.ContainsKey("session")){
          string load=Plain((string)data["session"],64);
          if(load.Length==0||load.Contains("/"))throw new InvalidDataException();
          log.Key=load+"/"+Number(data,"serial",1,Int32.MaxValue);
          if(version==2&&last=="end"){
            facts.Seconds=prior;facts.Rounds=rounds.Count;facts.Hits=hits;facts.Total=total;
            facts.Deaths=deaths;facts.Downs=downs;facts.Recoveries=ups;
            log.Facts=facts;
          }
        }
        return log;
      }catch(Exception){
        return new BattleLog("记录暂不可用","文件可能还在写入。请稍后刷新，或检查桌宠和 Mod 版本。");
      }
    }
  }

  internal sealed class BattleWindow:Window {
    readonly string file;
    readonly TextBlock caption;
    readonly TextBlock footer;
    readonly Button native,refresh;
    readonly TextBox body;
    internal LocalFeed Feed;
    internal BattleWindow(string path){
      file=path;
      Title="最近一战 · 篝火";
      FontFamily=new FontFamily("Microsoft YaHei UI");
      Width=616;Height=548;MinWidth=446;MinHeight=320;
      ShowInTaskbar=false;WindowStartupLocation=WindowStartupLocation.CenterScreen;
      Background=new SolidColorBrush(Color.FromRgb(255,250,235));
      var panel=new DockPanel{Margin=new Thickness(20,16,20,16)};
      Content=panel;
      var header=new DockPanel();
      DockPanel.SetDock(header,Dock.Top);panel.Children.Add(header);
      native=new Button{Content="读取游戏原文",Padding=new Thickness(12,5,12,5),
        Margin=new Thickness(7,0,0,0),ToolTip="手动读取已加载的游戏日志，可能包含探索或其他战斗的内容。仅在本机显示。"};
      native.Click+=delegate{ReadNative();};
      DockPanel.SetDock(native,Dock.Right);header.Children.Add(native);
      refresh=new Button{Content="战斗回顾",ToolTip="重新读取 Mod 记录的最近一战",Padding=new Thickness(12,5,12,5),Foreground=Brushes.White,
        Background=new SolidColorBrush(Color.FromRgb(20,107,92))};
      refresh.Click+=delegate{Reload();};
      DockPanel.SetDock(refresh,Dock.Right);header.Children.Add(refresh);
      header.Children.Add(new TextBlock{Text="最近一战",FontSize=21,FontWeight=FontWeights.Bold,
        Foreground=new SolidColorBrush(Color.FromRgb(68,39,58))});
      caption=new TextBlock{FontSize=13,Foreground=Brushes.SaddleBrown,Margin=new Thickness(0,6,0,12)};
      DockPanel.SetDock(caption,Dock.Top);panel.Children.Add(caption);
      footer=new TextBlock{
        FontSize=12,Foreground=Brushes.SaddleBrown,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,10,0,0)};
      DockPanel.SetDock(footer,Dock.Bottom);panel.Children.Add(footer);
      body=new TextBox{IsReadOnly=true,IsReadOnlyCaretVisible=false,FontSize=15,TextWrapping=TextWrapping.Wrap,
        Background=Brushes.White,Foreground=new SolidColorBrush(Color.FromRgb(51,34,54)),
        Padding=new Thickness(11,9,11,9),VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
      TextBlock.SetLineHeight(body,26);
      panel.Children.Add(body);
      PreviewKeyDown+=delegate(object sender,KeyEventArgs e){if(e.Key==Key.Escape)Close();};
      Reload();
    }
    internal void Reload(){
      var log=BattleLog.Read(file);
      footer.Text="仅存本机  ·  同一 # 编号关联同一次动作  ·  同名角色用括号里的编号区分";
      caption.Text=log.Caption;body.Text=log.Body+(Feed==null?"":Feed.Render(log));
      body.ScrollToHome();
    }
    async void ReadNative(){
      if(!native.IsEnabled)return;
      native.IsEnabled=refresh.IsEnabled=false;
      footer.Text="仅在本机显示  ·  游戏面板可能包含探索和其他战斗的条目";
      caption.Text="正在读取游戏日志…";
      body.Text="请保持游戏正在运行。等候时间最多约 10 秒。";
      var result=await GameLog.Capture(Path.GetDirectoryName(Path.GetFullPath(file)));
      native.IsEnabled=refresh.IsEnabled=true;
      caption.Text=result.Caption;body.Text=result.Body;
      body.ScrollToEnd();
    }
  }
}
