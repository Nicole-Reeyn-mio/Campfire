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
    internal int Limit {get{return Frequent?6:3;}}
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
    internal bool Take(double now,bool enabled,bool muted,bool occupied){
      Trim(now);
      if(!enabled||muted||occupied||attempts.Count>=Limit||now-previous<(Frequent?180:600))return false;
      attempts.Enqueue(now);
      previous=now;
      return true;
    }
    internal static string Prompt(bool active){
      return (active?"队伍刚进入战斗。":"队伍刚脱离战斗。")+"只根据这条提示，以旅伴口吻说一句简短的话。不猜敌人、战果或剧情。";
    }
  }
}
