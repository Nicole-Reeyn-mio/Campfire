using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;

namespace Campfire {
  // A new nonce per uninterrupted period of consent. A stopped desktop
  // cannot keep the observer alive. Only the owner can renew a live lease.
  internal sealed class WanderWatch {
    static readonly Regex Session=new Regex(@"\A[0-9]{1,30}-[0-9]{1,10}\z");
    static readonly Regex Lease=new Regex(@"\A([0-9]{1,11}):[0-9a-f]{32}:[0-9]{1,30}-[0-9]{1,10}:[0-9]{1,10}\z");
    readonly string marker;
    string key,token,previous;
    long seen,last;
    internal string Status {get;private set;}
    internal WanderWatch(string path){
      marker=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)),"read-roam.txt");
    }
    static string Read(FileStream handle){
      if(handle.Length>110)throw new InvalidDataException();
      var bytes=new byte[(int)handle.Length];
      if(handle.Read(bytes,0,bytes.Length)!=bytes.Length)throw new InvalidDataException();
      return Encoding.ASCII.GetString(bytes);
    }
    static bool Regular(string file){
      return (File.GetAttributes(file)&(FileAttributes.ReparsePoint|FileAttributes.Directory))==0;
    }
    void Renew(Party state,long epoch){
      if(File.Exists(marker)&&!Regular(marker))throw new InvalidDataException();
      var message=epoch.ToString(CultureInfo.InvariantCulture)+":"+token+":"+state.Session+":"+state.Serial.ToString(CultureInfo.InvariantCulture);
      using(var f=new FileStream(marker,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None)){
        string old=Read(f);
        if(old!=""&&old!=previous){
          var match=Lease.Match(old);
          if(!match.Success||epoch-long.Parse(match.Groups[1].Value,CultureInfo.InvariantCulture)<=5)
            throw new InvalidDataException();
        }
        var bytes=Encoding.ASCII.GetBytes(message);
        f.Position=0;f.Write(bytes,0,bytes.Length);f.SetLength(bytes.Length);
        previous=message;
      }
    }
    internal void Clear(){
      if(previous!=null){
        try{
          if(Regular(marker)){
            using(var f=new FileStream(marker,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
              if(Read(f)==previous)f.SetLength(0);
            }
          }
        }catch(Exception){} // expires independently
      }
      previous=token=key=null;seen=last=0;
    }
    internal bool Current(Party snapshot,Party fresh){
      return token!=null&&fresh.SupportsRoam&&fresh.Free&&key==fresh.Key&&snapshot.Key==key&&
        fresh.RoamAck==token&&snapshot.RoamAck==token&&snapshot.Rest!=null&&fresh.Rest==snapshot.Rest;
    }
    internal bool Observe(Party state,long epoch){
      if(!state.SupportsRoam||!state.Free||!Session.IsMatch(state.Session)||epoch<1||epoch>99999999999){
        Clear();
        Status=!state.SupportsRoam?"等待 "+BuildInfo.RoamMod+" 只读 Mod":"等待自由探索";
        return false;
      }
      if(state.Key!=key||epoch<last||epoch-last>5){
        Clear();key=state.Key;token=Guid.NewGuid().ToString("N");
      }
      try{Renew(state,epoch);last=epoch;}
      catch(Exception){Clear();Status="本机停步观察不可用";return false;}
      if(state.RoamAck!=token){Status="等待单人主机角色可自由移动";return false;}
      Status="已连接，等走一段再停步";
      long id;
      if(state.Rest==null||!long.TryParse(state.Rest,NumberStyles.None,CultureInfo.InvariantCulture,out id)||id<=seen)return false;
      seen=id;
      return true;
    }
  }

  sealed partial class Companion {
    readonly WanderWatch watch;
    bool exploring;
    double lastWalk=Double.NegativeInfinity;
    int wanderIndex;
    static readonly string[] cues={
      "说说你自己喜欢怎样的岔路，给同伴留点接话的余地。",
      "聊一件你希望随身带着的小东西，说说缘由。",
      "提个两个人在路上能玩的轻巧小游戏。",
      "想象下次歇脚时想做什么，可以问同伴一个小问题。",
      "给你们俩想个有趣的约定，说说什么时候用得上。",
      "说说你会被什么样的小事勾起好奇心。"
    };
    bool CanWander {get{return live&&pulse.Style.Lively&&wander.IsChecked&&!mute.IsChecked;}}
    void StopWander(){
      watch.Clear();
      if(exploring)Silence("探索闲聊已停止");
      wanderStatus.Header="探索 · "+(wander.IsChecked&&mute.IsChecked?"已静音":"未开启");
    }
    void ObserveWander(Party state,double now){
      if(!CanWander){StopWander();return;}
      var reason=HoldReason();
      if(!exploring&&(reason!=null||aside!=null)){
        watch.Clear();wanderStatus.Header="探索 · "+(reason??"正在回应");return;
      }
      bool candidate=watch.Observe(state,DateTimeOffset.UtcNow.ToUnixTimeSeconds());
      if(exploring){
        if(!watch.Current(walkStart,state))Silence("探索状态已变化");
        return;
      }
      if(!candidate){
        if(now-lastWalk>40)wanderStatus.Header="探索 · "+watch.Status;
        return;
      }
      pulse.Walk(now);
      string label="探索 "+DateTime.Now.ToString("HH:mm:ss")+" · ";
      Action<string> report=message=>wanderStatus.Header=label+message;
      if(!pulse.Take(now,CanWander,mute.IsChecked,now-lastWalk<180?"探索闲聊间隔 3 分钟":HoldReason())){
        report(pulse.Blocked);return;
      }
      lastWalk=now;
      var client=newAside();client.Reserve=pulse.Style.Reserve;
      string cue=cues[wanderIndex++%cues.Length];
      string prompt="探索中刚有过一段停步。这是唯一已知的时机，不知道地点、剧情或同伴现在是否还停着。"+cue+
        "用第一人称说一两句，像轻松搭话，不编造经历，不提监测。";
      React(state,now,client,report,prompt,true);
    }
    Party walkStart;
  }
}
