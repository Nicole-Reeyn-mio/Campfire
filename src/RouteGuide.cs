using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Obj=System.Collections.Generic.Dictionary<string,object>;

namespace Campfire {
  // The game owns the path and the destination. The desktop receives only
  // a direction relative to the two seats and coarse distance measurements.
  internal sealed class RouteProof {
    internal readonly string Phase,View;
    internal readonly string Sampling;
    internal readonly int Reach,Length,Left,Moved,Bend;
    internal readonly int? Added;
    internal readonly bool Toward,Linked;
    internal bool Finished {get{return Phase=="arrived"||Phase=="short";}}
    internal string Direction {get{return Bend!=0?(Toward?"斜向靠近":"斜向分开"):(Toward?"朝你这边":"背向你");}}
    internal string Status {
      get{
        switch(Phase){
          case "proposed":return "路线已算好";
          case "pick":return "请选中这位队员";
          case "ready":return "等你在游戏里走";
          case "moving":return "等位置停稳";
          case "arrived":return "已停在建议点附近";
          default:return "停在了别处";
        }
      }
    }
    internal static string Metres(int cm){return (cm/100.0).ToString("0.##",CultureInfo.InvariantCulture)+" 米";}
    internal string Advice {
      get{
        if(Phase=="arrived")return "位置已经稳定。这次只核对了落脚点，实际路线和移动原因无法确定。";
        if(Phase=="short")return "位置已经稳定，没到建议点。我先停下，不会自动换一条路。";
        if(Phase=="pick")return "在游戏里选中刚才的队员，先别走。等我重新核对落脚点。";
        if(Phase=="moving")return "我在看位置变化。停稳一会儿，就能对照这一步。";
        if(Bend!=0)return "直路不合适。"+(Toward?"面向你":"背向你")+"，向"+(Bend>0?"右":"左")+"偏约 "+Math.Abs(Bend)
          +"°，建议点在 "+Metres(Reach)+" 外。"+(Linked?"仍在同组，请留意跟随。":"");
        return (Toward?"朝你靠近约 ":"沿着两人的连线，背向你走约 ")+Metres(Reach)+"。"
          +(Length>Reach+12?"游戏给的路线会略微绕行。":"")+(Linked?"两人仍在同组，请留意跟随。":"");
      }
    }
    static void Need(bool ok){if(!ok)throw new InvalidDataException();}
    internal static string Problem(string phase){
      switch(phase){
        case "danger":return "旅伴看见敌对或正在战斗的角色。这趟先停下。";
        case "linked":return "两人还在同组跟随。请自行决定是否分组，之后再读一次。";
        case "uncertain":return "旅伴身边的情况无法核实，先不做决定。";
        case "near":return "你们已经很近了。可以试试「分开一点」。";
        case "range":return "需要两人站在同一层，水平相距约 1 到 12 米。";
        case "blocked":return "这段路暂时不合适，先别按原来的方向走。";
        case "stalled":return "没有持续前进，这次试走已停止。";
        case "hidden":return "需要两人都看得见对方。现在无法可靠地指路。";
        case "expired":return "这条路线已失效。回到自由探索后可以重新看路。";
        case "offcourse":return "当前位置偏离了建议路线，已停止对照。";
        case "unproven":return "没有连续采到这一步的中间位置，无法核实走法。这一趟先停下。";
        case "changed":return "位置、跟随或操控对象变了，已丢弃原先的建议。";
        case "unavailable":return "这次没有拿到可靠的游戏寻路结果。";
        default:return null;
      }
    }
    static string ReadView(Obj view){
      Need(view!=null);
      if(view.Count==1){
        Need((bool)view["partial"]);
        return "视野采样不完整，无法比较两处见闻。";
      }
      Need(view.Count==3);
      int before=(int)view["before"],after=(int)view["after"],added=(int)view["added"];
      Need(before>=0&&before<=12&&after>=0&&after<=12&&added>=0&&added<=after&&after-added<=before);
      return "起点看见 "+before+" 位，停下时看见 "+after+" 位。"
        +(added>0?"其中 "+added+" 位在起点没看到。":"两次对照没有新增。");
    }
    internal RouteProof(Obj data,bool toward,RouteProof previous,bool glance=false,bool watchStep=false){
      Need(data!=null);
      Phase=(string)data["phase"];
      var problem=Problem(Phase);
      if(problem!=null){Need(data.Count==1);throw new Notice(problem);}
      bool include=glance&&Phase=="arrived";
      bool steps=watchStep&&Phase=="arrived";
      object bend;
      if(data.TryGetValue("bend",out bend)){
        Need(bend is int);
        Bend=(int)bend;
        Need(Bend==32||Bend==-32||Bend==48||Bend==-48);
      }
      Need(data.Count==(include?8:7)+(steps?1:0)+(Bend!=0?1:0));
      if(include){
        var view=(Obj)data["view"];View=ReadView(view);
        if(view.ContainsKey("added"))Added=(int)view["added"];
      }
      Toward=(bool)data["toward"];Linked=(bool)data["linked"];
      Reach=(int)data["reach"];Length=(int)data["length"];Moved=(int)data["moved"];Left=(int)data["left"];
      Need(Toward==toward&&Reach>=100&&Reach<=235&&Length>=Reach&&Length<=300&&Length-Reach<=76);
      if(steps){
        var result=(Obj)data["step"];
        Need(result!=null&&result.Count==2&&result["checks"] is int&&result["travel"] is int);
        int count=(int)result["checks"],travel=(int)result["travel"];
        Need(count>=3&&count<384&&travel>=0&&travel<=Length+50&&travel>=Moved-28);
        Sampling="抽查 "+count+" 次，采样路程约 "+Metres(travel);
      }
      Need(Moved>=0&&Moved<=300&&Left>=0&&Left<=350&&Math.Abs(Reach-Left)<=Moved+2
        &&Reach+Left+2>=Moved&&Moved+Reach+2>=Left);
      if(previous==null){
        Need(Phase=="proposed"&&Left==Reach&&Moved==0);
        return;
      }
      Need(!previous.Finished&&previous.Toward==Toward&&previous.Reach==Reach&&previous.Length==Length&&previous.Linked==Linked
          &&previous.Bend==Bend);
      bool selecting=previous.Phase=="pick"||previous.Phase=="proposed";
      switch(Phase){
        case "pick":Need(selecting&&Moved<=15);break;
        case "ready":Need(previous.Phase!="moving"&&Moved<=25);break;
        case "moving":Need(!selecting&&(previous.Phase=="moving"||Moved>=25));break;
        case "arrived":case "short":
          // A stable final sample can differ from the preceding sample by
          // at most 8 cm in either rounded distance. Never infer arrival
          // from the phase alone when the reported movement contradicts it.
          Need(previous.Phase=="moving"&&Math.Abs(previous.Moved-Moved)<=8&&Math.Abs(previous.Left-Left)<=8
            &&(Phase=="arrived"?Left<=45:Left>=45));break;
        default:throw new InvalidDataException();
      }
    }
  }

  // Each route can be previewed once and compared once. An interrupted
  // preview has no endpoint on the desktop from which to reconstruct a move.
  internal sealed class RouteGuide {
    internal const int PlanSeconds=18,WatchSeconds=30;
    internal readonly string Run=Guid.NewGuid().ToString("N");
    internal readonly SightFrame Pair;
    internal readonly bool Toward;
    internal readonly bool Decision;
    internal readonly bool WatchStep;
    internal readonly bool Pilot,Probe;
    internal int WalkPhase {get;private set;}
    internal RouteProof Latest {get;private set;}
    readonly Stopwatch age=new Stopwatch();
    bool planned,used;
    internal int Left {get{return Math.Max(0,(used?WatchSeconds:PlanSeconds)-(int)age.Elapsed.TotalSeconds);}}
    internal bool CanWatch {get{return !used&&Latest!=null&&Latest.Phase=="proposed"&&Left>0;}}
    internal RouteGuide(SightFrame pair,bool toward,Party state,SightBinding binding,TrailOffer offer=null,bool pilot=false,bool probe=false){
      if(pair==null||pair.Demo||pair.Main.Slot==pair.Other.Slot||!pair.Main.Host||pair.Other.Host||!pair.Main.IsAvatar)
        throw new Notice("必须先确认两位不同的队员。");
      Pair=pair.SeatsOnly();Toward=toward;WatchStep=state!=null&&state.SupportsStep;
      Pilot=pilot;Probe=probe;
      if(probe&&!pilot)throw new Notice("需要实验包才能检查行走条件。");
      if(pilot&&(offer==null||pair.Trial||!pair.Other.IsAvatar||!WatchStep||!state.SupportsWalk))
        throw new Notice("只有单人实验版中已确认的第二位自创旅伴能试走。");
      if(offer!=null){
        if(!Object.ReferenceEquals(pair,offer.Pair)||!offer.Matches(state,binding)||!offer.Permits(toward))
          throw new Notice("原来的选择已经失效，未采用旧方向。");
        Decision=true;Run=offer.Run;
      }
      if(!Matches(state,binding))throw new Notice("当前连接或队员无法核对，请回到独立视角重新读取。");
    }
    internal bool Matches(Party state,SightBinding binding){
      return Pair.Current(state)&&state.SupportsGuide&&state.SupportsStep==WatchStep&&(!Decision||state.SupportsDecision)&&binding.Scope==Pair.Scope
        &&(!Pilot||state.SupportsWalk)&&(Pair.Trial?!binding.Bound:binding.Matches(Pair));
    }
    internal string Mode(bool compare,bool hint,bool glance=false){
      if(compare)return glance?(hint?"q":"j"):(hint?"h":"p");
      if(Decision)return Toward?"x":"y";
      return Pair.Trial?(Toward?"c":"d"):(Toward?"a":"b");
    }
    internal async Task Plan(string path,SightBinding binding,CancellationToken stop){
      if(planned)throw new Notice("这次看路已开始。");
      planned=true;age.Start();
      var request=new SightQuery(Party.Read(path),binding,this,false,false);
      var result=await request.Capture(path,binding,stop);
      stop.ThrowIfCancellationRequested();
      Latest=result.Route;
    }
    internal async Task Watch(string path,SightBinding binding,bool hint,bool glance,CancellationToken stop,Action update){
      if(!CanWatch)throw new Notice("路线已失效，请重新看路。");
      used=true;age.Restart();
      using(var limit=CancellationTokenSource.CreateLinkedTokenSource(stop)){
        limit.CancelAfter(WatchSeconds*1000);
        WalkLease lease=null;
        CancellationTokenRegistration release=default(CancellationTokenRegistration);
        try{
          while(!Latest.Finished){
            limit.Token.ThrowIfCancellationRequested();
            var request=new SightQuery(Party.Read(path),binding,this,true,hint,glance);
            var receipt=await request.Capture(path,binding,limit.Token);
            limit.Token.ThrowIfCancellationRequested();
            Latest=receipt.Route;
            if(Pilot){
              if(Probe&&Latest.Phase!="ready")throw new Notice("请先选中旅伴并保持站定，未尝试行走。");
              if(Latest.Phase=="ready"&&lease==null){
                lease=new WalkLease(Run,limit,()=>Matches(Party.Read(path),binding),phase=>{WalkPhase=phase;update();},Probe);
                release=limit.Token.Register(lease.Revoke);
              }
              if((Latest.Phase=="moving"&&(lease==null||lease.Phase<5))||
                  Latest.Finished&&(lease==null||!lease.Landed||Latest.Phase!="arrived"))
                throw new Notice("未同时核对试走组件和位置变化，已停止。");
            }
            update();
            if(!Latest.Finished)await Task.Delay(75,limit.Token);
          }
        }catch(OperationCanceledException){
          if(stop.IsCancellationRequested)throw;
          if(lease!=null&&lease.Failure!=null)throw new Notice(lease.Failure);
          if(Probe&&lease!=null&&lease.Inspected)return;
          if(Probe)throw new Notice("本次检查已超时，未尝试行走。");
          throw new Notice("30 秒已到，没有核实最终落脚点。");
        }finally{
          release.Dispose();
          if(lease!=null)lease.Dispose();
        }
      }
    }
  }
}
