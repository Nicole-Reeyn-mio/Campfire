using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Obj = System.Collections.Generic.Dictionary<string,object>;

namespace Campfire {
  // Compare adjacent snapshots by the longest suffix/prefix overlap, preserving repeats.
  internal sealed class LocalFeed {
    readonly Queue<Tuple<DateTime,string>> pending=new Queue<Tuple<DateTime,string>>();
    string[] prior;
    string session,key;
    DateTime until;
    bool fighting;
    readonly Queue<string> lines=new Queue<string>();
    internal bool Busy;
    // The original line belongs to the bounded feed, never the draft or saved entry.
    readonly List<Tuple<Exploration,string>> clues=new List<Tuple<Exploration,string>>();
    string page;
    long scanned,matched;
    internal string Summary(string branch){
      if(branch==null||branch!=page)return "等待本次载入的原文";
      return "探索日志 "+scanned+" 行  ·  识别 "+matched+" 条  ·  待核对 "+clues.Count+" 条";
    }
    internal int Count(string branch){return branch!=null&&branch==page?clues.Count:0;}
    internal Exploration[] Clues(string branch){
      return branch!=null&&branch==page?clues.ConvertAll(x=>x.Item1).ToArray():new Exploration[0];
    }
    internal string Original(string branch,Exploration clue){
      if(branch==null||branch!=page)return null;
      var item=clues.Find(x=>x.Item1==clue);
      return item==null?null:item.Item2;
    }
    internal bool Contains(string branch,Exploration clue){return Original(branch,clue)!=null;}
    internal void Forget(Exploration clue){clues.RemoveAll(x=>x.Item1==clue);}
    internal void Interrupted(string reason){prior=null;Status=reason;}
    internal string Status="等待新版模组";
    internal void Reset(){
      page=null;clues.Clear();scanned=matched=0;
      pending.Clear();prior=null;session=key=null;lines.Clear();fighting=false;until=DateTime.MinValue;
      Status="等待新版模组";
    }
    internal void Add(string load,string id,bool active,DateTime now,string[] batch,string branch=null){
      if(load!=session||branch!=page){Reset();session=load;page=branch;}
      bool changed=id!=key;
      while(pending.Count>0&&now-pending.Peek().Item1>TimeSpan.FromSeconds(8))pending.Dequeue();
      if(changed){
        lines.Clear();key=id;until=DateTime.MinValue;
        foreach(var item in pending)lines.Enqueue("〔战前附近〕"+item.Item2);
        pending.Clear();
      }
      if(!active&&(fighting||changed&&prior!=null))until=now.AddSeconds(15);
      fighting=active;
      int overlap=prior==null?0:Math.Min(prior.Length,batch.Length);
      for(;overlap>0;overlap--){
        int i=0;
        while(i<overlap&&prior[prior.Length-overlap+i]==batch[i])i++;
        if(i==overlap)break;
      }
      Status=prior==null?"已建立基线":overlap==0?"原文断档，重新建立基线":"已更新";
      prior=batch;
      if(overlap==0)return;
      for(int i=overlap;i<batch.Length;i++){
        if(!active&&now>until){
          if(page!=null&&page!=AdventureTrail.Offline){
            scanned++;
            var clue=Exploration.Parse(batch[i],now,i-overlap+1);
            if(clue!=null){
              matched++;
              if(clues.Count==12)clues.RemoveAt(clues.Count-1);
              clues.Insert(0,Tuple.Create(clue,batch[i]));
            }
          }
          if(pending.Count>=24)pending.Dequeue();
          pending.Enqueue(Tuple.Create(now,batch[i]));
        }else{
          if(lines.Count>=240)lines.Dequeue();
          lines.Enqueue(batch[i]);
        }
      }
    }
    internal string Render(BattleLog log){
      var output=new StringBuilder("\n\n游戏原文增量 · "+Status+" · 边界附近可能含探索条目，不计入统计\n");
      if(key!=null&&key==log.Key)foreach(var s in lines)output.AppendLine(log.Compare(s)+s);
      return output.ToString();
    }
  }

  // A fixed request marker is the only input the client-side reader accepts.
  // No file names, actions or code can be sent to the game.
  internal sealed class GameLog {
    internal readonly string Caption, Body;
    internal readonly bool Success;
    GameLog(string caption,string body,bool success=false){
      Caption=caption;Body=body;Success=success;
    }
    static GameLog Error(string reason){
      return new GameLog("游戏原文 · 暂未读到",reason);
    }
    internal static GameLog Decode(string raw,string ticket){
      var json=new JavaScriptSerializer{MaxJsonLength=524288,RecursionLimit=5};
      var data=(Obj)json.DeserializeObject(raw);
      if((string)data["ticket"]!=ticket)return null;
      if((int)data["version"]!=1)throw new InvalidDataException();
      switch((string)data["status"]){
        case "missing":return Error("找不到游戏的战斗日志面板。请在游戏里展开日志，再点「读取游戏原文」。");
        case "empty":return Error("游戏的日志列表仍为空。请等出现新条目后再试。");
        case "unavailable":return Error("找到了读取入口，但当前界面结构或文本格式无法解析。战斗回顾仍可使用。");
        case "ok":break;
        default:throw new InvalidDataException();
      }
      var lines=(object[])data["lines"];
      int skipped=(int)data["skipped"];
      if(lines.Length<1||lines.Length>120||skipped<0||skipped>4096)throw new InvalidDataException();
      var body=new StringBuilder();
      foreach(string line in lines){
        var value=BattleLog.Plain(line,1800);
        if(value.Length==0)throw new InvalidDataException();
        body.AppendLine(value);
      }
      string label="游戏原文 · "+lines.Length+" 条"+((bool)data["clipped"]?" · 已截取":"");
      if(skipped>0)label+=" · 跳过 "+skipped+" 条";
      return new GameLog(label,body.ToString().TrimEnd(),true);
    }
    static readonly System.Threading.SemaphoreSlim gate=new System.Threading.SemaphoreSlim(1);
    internal static async Task<GameLog> Capture(string folder){
      await gate.WaitAsync();
      try{return await CaptureOnce(folder);}
      finally{gate.Release();}
    }
    static async Task<GameLog> CaptureOnce(string folder){
      string request=Path.Combine(folder,"read-log.txt");
      string reply=Path.Combine(folder,"game-log.json");
      string ticket=Guid.NewGuid().ToString("N");
      string marker=(long)(DateTime.UtcNow-new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc)).TotalSeconds+":"+ticket;
      try{
        if(!Directory.Exists(folder))return Error("请先启用 V0.4.2 模组，进入能操控角色的场景。");
        File.WriteAllText(request,marker,new UTF8Encoding(false));
        for(int n=0;n<40;n++){
          await Task.Delay(250);
          if(!File.Exists(reply))continue;
          try{
            GameLog log;
            using(var f=new FileStream(reply,FileMode.Open,FileAccess.Read,FileShare.Read)){
              long len=f.Length;
              if(len<2||len>524288)continue;
              var bytes=new byte[(int)len];
              if(f.Read(bytes,0,bytes.Length)!=bytes.Length)continue;
              log=Decode(new UTF8Encoding(false,true).GetString(bytes),ticket);
            }
            if(log==null)continue;
            try{File.Delete(reply);}catch(IOException){}catch(UnauthorizedAccessException){}
            return log;
          }catch(IOException){}catch(ArgumentException){}catch(InvalidOperationException){}
        }
        return Error("游戏没有及时回应。请检查 V0.4.2 模组已启用，打开游戏日志并保持游戏运行。窗口最小化或游戏暂停时可能超时。");
      }catch(Exception){
        return Error("无法读取原文。请检查本地文件权限和模组版本。");
      }finally{
        try{
          if(File.Exists(request)&&new FileInfo(request).Length<=48&&File.ReadAllText(request)==marker)
            File.Delete(request);
        }catch(Exception){}
      }
    }
  }
}
