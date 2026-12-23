using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Campfire {
  // One gate shared by all journey dialogs of this pet. Count attempted
  // sends, even if the connection drops before an answer arrives.
  internal sealed class JourneyAccess {
    readonly Queue<double> sent=new Queue<double>();
    readonly Func<double> time;
    readonly Func<bool> permit;
    readonly Func<Astra> client;
    internal Companionship Style=Companionship.Quiet;
    internal Func<bool> CanDiscuss;
    internal JourneyAccess(Func<bool> allow,Func<Astra> create=null,Func<double> now=null){
      permit=allow;client=create??(()=>new Astra());
      var clock=Stopwatch.StartNew();time=now??(()=>clock.Elapsed.TotalSeconds);
    }
    internal bool Allowed {get{return permit!=null&&permit();}}
    double last=Double.NegativeInfinity;
    internal int Count {
      get{while(sent.Count!=0&&time()-sent.Peek()>=3600)sent.Dequeue();return sent.Count;}
    }
    internal int Delay {
      get{
        if(!Allowed)throw new Notice("订阅决策已暂停。请检查 Astra 模式、静音、输入或听写状态。");
        if(Count>=Style.Decisions)throw new Notice("最近一小时的旅途决定已到 "+Style.Decisions+" 次上限。先歇一会儿。");
        return (int)Math.Ceiling(Math.Max(0,Style.Interval-(time()-last))*1000);
      }
    }
    internal Astra Open(){
      if(Delay>0)throw new Notice("还在等上一次请求的间隔。");
      return client();
    }
    internal void Charge(){
      if(Delay>0)throw new Notice("请求太近。这次不再发送。");
      last=time();sent.Enqueue(last);
    }
  }

  internal sealed class TrailLeg {
    internal TrailDecision Decision;
    internal string Outcome;
    internal int? Added;
    internal bool Confirmed;
  }
  // A captioned quote, never a chat or a record of what actually happened.
  internal sealed class TrailVoice {
    internal readonly string Source,Intent,Line;
    internal TrailVoice(TrailDecision decision,bool online,bool synthetic){
      Source=synthetic?(online?"Astra · 演练":"本机演练"):(online?"Astra 的打算":"模拟打算");
      Intent=TrailDecision.Label(decision.Intent);Line=decision.Line;
    }
  }

  internal interface ITrail {
    bool Synthetic {get;}
    bool Current {get;}
    Task<TrailOptions> Inspect(CancellationToken token);
    Task Recheck(CancellationToken token);
    Task Follow(TrailIntent choice,TrailLeg leg,Action<string,string> report,CancellationToken token);
  }

  // The desktop never supplies a waypoint. In game mode movement remains
  // under the player's control. The read-only bridge verifies the landing.
  internal sealed class GameTrail:ITrail {
    readonly SightBinding binding;
    readonly string path;
    readonly SightFrame pair;
    readonly bool hint,pilot;
    TrailOffer offer;
    public bool Synthetic {get{return false;}}
    public bool Current {
      get{
        var party=Party.Read(path);
        return pair.Current(party)&&party.SupportsDecision&&binding.Matches(pair)&&(!hint||party.SupportsHint)&&(!pilot||party.SupportsWalk);
      }
    }
    internal GameTrail(string statePath,SightBinding selected,SightFrame frame,bool hints,bool walk=false){
      path=statePath;binding=selected;pair=frame.SeatsOnly();hint=hints;
      pilot=walk;
      if(pilot&&(hint||frame.Trial||!pair.Other.IsAvatar||!Current))throw new Notice("单步实验需要已确认的独立旅伴。");
    }
    public async Task<TrailOptions> Inspect(CancellationToken token){
      if(pilot&&offer!=null)throw new Notice("单步实验只允许一次决定。");
      offer=new TrailOffer(pair,Party.Read(path),binding,offer!=null);
      await offer.Read(path,binding,token);
      return offer.Options;
    }
    public Task Recheck(CancellationToken token){return offer.Read(path,binding,token);}
    public async Task Follow(TrailIntent choice,TrailLeg leg,Action<string,string> report,CancellationToken token){
      if(choice!=TrailIntent.Depart&&choice!=TrailIntent.Approach)throw new Notice("没有可对照的方向。");
      var route=new RouteGuide(offer.Pair,choice==TrailIntent.Approach,Party.Read(path),binding,offer,pilot);
      await route.Plan(path,binding,token);
      token.ThrowIfCancellationRequested();
      Action progress=delegate{
        var p=route.Latest;
        if(p.Phase=="pick"||p.Phase=="ready")leg.Confirmed=true;
        string badge=p.Phase=="pick"?"选中"+pair.Other.Seat:
          p.Phase=="ready"?p.Direction+" "+RouteProof.Metres(p.Reach):
          p.Phase=="moving"?"还差 "+RouteProof.Metres(p.Left):p.Finished?p.Status:"复核落脚点";
        leg.Outcome=p.Finished?(p.Sampling??p.Status)+"。"+p.View:p.Phase=="proposed"?"请等复核后再走。":p.Advice;
        if(pilot&&(p.Phase=="ready"||p.Phase=="moving")){
          badge=WalkLease.Label(route.WalkPhase);
          leg.Outcome=badge+"。"+(p.Phase=="ready"?p.Advice:"距建议点 "+RouteProof.Metres(p.Left)+"。");
        }
        report(pilot&&p.Phase=="proposed"?"准备实验":badge,(pilot&&!p.Finished&&p.Phase!="proposed"?badge:p.Status)
          +"  ·  "+pair.Other.Seat+"  ·  "+p.Direction+" "+RouteProof.Metres(p.Reach));
      };
      progress();
      await route.Watch(path,binding,hint,true,token,progress);
      token.ThrowIfCancellationRequested();
      if(route.Latest.Phase!="arrived"||!route.Latest.Added.HasValue)
        throw new Notice("没有同时核实落脚点和见闻，到这里就停下。");
      leg.Added=route.Latest.Added;
    }
  }

  // Explicitly synthetic. No game path, identity, observer file, or desktop
  // journal is involved. The simulated mover never talks to the model.
  internal sealed class PracticeTrail:ITrail {
    internal static readonly string[] Scenes={"林道相遇","半路受阻","前方有敌意","原地等候","会合分享"};
    readonly int scene,stepMs;
    internal int Distance {get;private set;}
    internal bool Pause {get{return scene==3;}}
    int People {get{return Distance>=(scene==4?5:7)?1:0;}}
    TrailOptions observed;
    public bool Synthetic {get{return true;}}
    public bool Current {get{return true;}}
    internal PracticeTrail(int selected,int pace=150){
      if(selected<0||selected>=Scenes.Length||pace<0)throw new ArgumentOutOfRangeException();
      scene=selected;stepMs=pace;Distance=scene==4?3:5;
    }
    public Task<TrailOptions> Inspect(CancellationToken token){
      token.ThrowIfCancellationRequested();
      observed=TrailOptions.Scene(Distance,People);
      return Task.FromResult(observed);
    }
    public Task Recheck(CancellationToken token){
      token.ThrowIfCancellationRequested();
      if(!observed.Same(TrailOptions.Scene(Distance,People)))throw new Notice("演练位置有变化，已停下。");
      return Task.FromResult(0);
    }
    public async Task Follow(TrailIntent choice,TrailLeg leg,Action<string,string> report,CancellationToken token){
      await Recheck(token);
      if(choice==TrailIntent.Wait||!observed.Allows(choice))throw new Notice("演练没有可走的方向。");
      int before=People,sign=choice==TrailIntent.Depart?1:-1;
      leg.Confirmed=true;
      for(int tick=1;tick<=10;tick++){
        await Task.Delay(stepMs,token);
        token.ThrowIfCancellationRequested();
        if(tick==6&&(scene==1||scene==2)){
          Distance+=sign;
          leg.Outcome=scene==1?"路面受阻，停在半途。":"视野里出现敌意，停在半途。";
          throw new Notice("本机演练已停止。"+leg.Outcome+"没有再请求决定。");
        }
        leg.Outcome="本机试走  ·  "+RouteProof.Metres(tick*20)+" / 2 米";
        report("本机试走","正在"+TrailDecision.Label(choice)+"  ·  与你相距 "+RouteProof.Metres(Distance*100+tick*20*sign));
      }
      token.ThrowIfCancellationRequested();
      Distance+=2*sign;
      leg.Added=Math.Max(0,People-before);
      leg.Outcome="模拟停稳，与你相距 "+Distance+" 米。"+(leg.Added>0?"新看到一位路人。":"对照起点没有新面孔。");
    }
  }

  // Only the initial explicit start and a verified previous arrival can
  // advance this loop. Interruptions are terminal, with no fallback or retry.
  internal sealed class Expedition {
    readonly ITrail trail;
    readonly JourneyAccess access;
    readonly Companionship style;
    readonly Stopwatch age=new Stopwatch();
    readonly Action changed;
    internal readonly List<TrailLeg> Steps=new List<TrailLeg>();
    internal const int Lifetime=50;
    internal TrailQuestion Question {get;private set;}
    internal string Badge {get;private set;}
    internal string Status {get;private set;}
    internal int Requests {get;private set;}
    internal bool Online {get;private set;}
    internal bool Started {get;private set;}
    internal bool Current {get{return trail.Current&&(access==null||access.Style==style)&&(!Online||access!=null&&access.Allowed);}}
    internal int Seconds {get{return age.IsRunning?Math.Max(0,Lifetime-(int)age.Elapsed.TotalSeconds):0;}}
    internal bool Ready {get{return Question!=null&&!Started&&Seconds>0;}}
    // A manually requested question. Do not export a generated line, sight
    // snapshot, identity or outcome to a separate conversation.
    internal string Conversation(){
      if(!style.Lively||!Started||age.IsRunning||Steps.Count==0||!Steps[Steps.Count-1].Confirmed)return null;
      var intent=Steps[Steps.Count-1].Decision.Intent;
      string source=trail.Synthetic?"虚构演练中，":"游戏路线对照中，";
      source+=Online?"你":"模拟旅伴";
      switch(intent){
        case TrailIntent.Share:return source+"探路后想分享。什么事值得特地回来告诉我？";
        case TrailIntent.Approach:return source+"想靠近我。咱俩在哪儿会合？";
        case TrailIntent.Depart:return source+"想自己探路。你想在路上找点什么？";
        default:return source+"想等一等。要是换你，会怎么叫住我？";
      }
    }
    internal Expedition(ITrail source,JourneyAccess gate,Action update){
      trail=source;access=gate;changed=update;
      style=gate==null?Companionship.Quiet:gate.Style;
    }
    void Report(string badge,string detail){
      Badge=badge;Status=detail;if(changed!=null)changed();
    }
    void Require(CancellationToken stop){
      stop.ThrowIfCancellationRequested();
      if(!Current)throw new Notice("连接、旅伴或订阅许可有变。这趟已停下。");
      if(Seconds<=0)throw new Notice("现场观察已过期，未采用旧打算。");
    }
    async Task Observe(TrailIntent previous,int added,CancellationToken stop){
      age.Restart();
      Report("正在观察",trail.Synthetic?"正在准备虚构场景。":"只读核对分组、旅伴视野和可选短路。");
      var options=await trail.Inspect(stop);
      Require(stop);
      Question=new TrailQuestion(options,trail.Synthetic,Steps.Count+1,previous,added,Question==null?0:Question.Discovery,style);
      Report("打算待定",Started?"已经停稳，正在准备下一次决定。":"请先看一眼现场，再决定要不要出发。");
    }
    internal Task Prepare(CancellationToken stop){
      if(age.IsRunning||Started)throw new Notice("这次观察已开始。");
      return Observe(TrailIntent.Wait,0,stop);
    }
    async Task<TrailDecision> Ask(CancellationToken stop){
      Require(stop);
      if(!Online){
        await trail.Recheck(stop);
        Require(stop);
        var scene=trail as PracticeTrail;
        return TrailDecision.Rehearse(Question,scene!=null&&scene.Pause);
      }
      int wait=access.Delay;
      if(wait>0){
        Report("稍候再问","已停稳，等待两次订阅请求之间的间隔。");
        await Task.Delay(wait+35,stop);
        Require(stop);
      }
      Report("正在问 Astra","正在核对订阅、额度和现场。只会发送预览中的匿名信息。");
      Require(stop);
      using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(stop))
      using(var client=access.Open())
      using(deadline.Token.Register(client.Dispose)){
        deadline.CancelAfter(Seconds*1000);
        try{
          return await client.Decide(Question,
            ()=>!deadline.IsCancellationRequested&&Current&&Seconds>0,
            ()=>trail.Recheck(deadline.Token),
            delegate{Require(deadline.Token);access.Charge();Requests++;});
        }catch(Exception){
          stop.ThrowIfCancellationRequested();
          if(deadline.IsCancellationRequested)throw new Notice("等待时间已到。不会采用迟到的回复。");
          throw;
        }
      }
    }
    internal async Task Run(bool useSubscription,bool continueAfterArrival,CancellationToken stop){
      if(!Ready)throw new Notice("请先重新看一眼现场。");
      Online=useSubscription;Started=true;
      int limit=continueAfterArrival?style.Legs:1;
      while(Steps.Count<limit){
        var decision=await Ask(stop);
        Require(stop);
        if(Online){await trail.Recheck(stop);Require(stop);}
        var leg=new TrailLeg{Decision=decision};
        if(decision.Intent==TrailIntent.Wait||decision.Intent==TrailIntent.Share){
          bool share=decision.Intent==TrailIntent.Share;
          leg.Confirmed=true;
          leg.Outcome=share?"刚才那一段，停稳后有 "+Question.Discovery+" 位是起点没看到的。":"决定留在原地，这一趟到此为止。";
          Steps.Add(leg);age.Stop();
          if(share)Report("会合分享","回到近处，旅伴愿意聊聊刚才的发现。这趟结束了。");
          else Report("决定等候","旅伴想等一等。不会继续请求。");
          return;
        }
        leg.Outcome="正在重新核对这一段，请先别走。";
        Steps.Add(leg);
        Report("正在复核",leg.Outcome);
        Require(stop);
        try{await trail.Follow(decision.Intent,leg,Report,stop);}
        catch{
          if(!leg.Confirmed)Steps.Remove(leg);
          else if(!trail.Synthetic&&!leg.Added.HasValue)leg.Outcome="这一步已停止，未能同时核实落脚点和见闻。";
          throw;
        }
        stop.ThrowIfCancellationRequested();
        if(!leg.Added.HasValue||!Current)throw new Notice("无法确认这一步的结果，已停止。");
        if(Steps.Count==limit)break;
        await Observe(decision.Intent,leg.Added.Value,stop);
      }
      age.Stop();
      Report("旅途结束",limit==1?"已核实这一段。没有开启后续决定。":"这趟的"+(limit==3?"三":"五")+"次决定已经用完，先歇一会儿。");
    }
  }
}
