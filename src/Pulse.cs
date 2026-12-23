using System;
using System.Collections.Generic;

namespace Campfire {
  // One desktop run, monotonic seconds. Never queue a missed opportunity.
  internal sealed class Pulse {
    readonly Queue<double> candidates=new Queue<double>(), attempts=new Queue<double>();
    string session,key;
    bool fighting;
    double last,previous=Double.NegativeInfinity;
    internal bool Frequent;
    internal Companionship Style=Companionship.Quiet;
    bool Faster {get{return Frequent&&!Style.Lively;}}
    internal int Pause {get{return Faster?180:Style.Pause;}}
    internal string Limits {get{return "间隔 "+(Pause/60)+" 分钟，每小时最多 "+Limit+" 次";}}
    internal string Blocked {get;private set;}
    internal int Limit {get{return Faster?6:Style.Asides;}}
    void Trim(double now){
      while(candidates.Count>0&&now-candidates.Peek()>=3600)candidates.Dequeue();
      while(attempts.Count>0&&now-attempts.Peek()>=3600)attempts.Dequeue();
    }
    internal string Stats(double now){
      Trim(now);
      return "本次运行近一小时 · 候选 "+candidates.Count+" · 尝试 "+attempts.Count+"/"+Limit;
    }
    internal bool Observe(double now,string load,string id,bool active){
      bool candidate=load!=null&&session==load&&now-last<=6&&active!=fighting
        &&(active?id!=key:id==key);
      session=load;key=id;fighting=active;last=now;
      Trim(now);
      if(candidate)candidates.Enqueue(now);
      return candidate;
    }
    internal void Walk(double now){Trim(now);candidates.Enqueue(now);}
    internal string Reason(double now,bool enabled,bool muted,string occupied){
      Trim(now);
      double left=previous+Pause-now;
      if(!enabled)return "未开启主动发言";
      if(muted)return "已静音";
      if(occupied!=null)return occupied;
      if(attempts.Count>=Limit)return "已到每小时上限";
      if(left>0)return "冷却中，还剩 "+Math.Ceiling(left)+" 秒";
      return null;
    }
    internal bool Take(double now,bool enabled,bool muted,string occupied){
      Blocked=Reason(now,enabled,muted,occupied);
      if(Blocked!=null)return false;
      attempts.Enqueue(now);
      previous=now;
      return true;
    }
    internal static string Prompt(bool active){
      return (active?"队伍刚进入战斗。":"队伍刚脱离战斗。")+"只根据这条提示，以旅伴口吻说一句简短的话。不猜敌人、战果或剧情。";
    }
  }
}
