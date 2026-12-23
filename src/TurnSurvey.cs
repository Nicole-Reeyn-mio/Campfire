using System;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Obj=System.Collections.Generic.Dictionary<string,object>;

namespace Campfire {
  // A projection of the selected party member's own actions only. Neither
  // target IDs, player text nor coordinates are valid fields in this reply.
  internal sealed class TurnProof {
    internal readonly string Focus,Travel,Check,Step,Attack;
    TurnProof(string focus,string travel,string check,string step,string attack){
      Focus=focus;Travel=travel;Check=check;Step=step;Attack=attack;
    }
    static void Need(bool ok){if(!ok)throw new InvalidDataException();}
    static void Fields(Obj row,params string[] keys){
      Need(row!=null);
      foreach(string key in row.Keys)Need(Array.IndexOf(keys,key)>=0);
    }
    static int ReadCount(Obj row,string key,int min,int max){
      int n=(int)row[key];Need(n>=min&&n<=max);return n;
    }
    static string Metres(int cm){return (cm/100.0).ToString("0.##",CultureInfo.InvariantCulture)+" 米";}
    static string ReadMove(Obj row){
      bool combat=(bool)row["combat"];
      int cm=ReadCount(row,"cm",25,300);
      string text="两次位置相差 "+Metres(cm)+"，随后位置稳定。";
      if(!combat){
        Fields(row,"cm","combat");return text+"自由探索没有核对移动额度。";
      }
      Fields(row,"cm","combat","before","after");
      int before=ReadCount(row,"before",cm,100000),after=ReadCount(row,"after",0,100000);
      return text+"剩余移动从 "+Metres(before)+" 变为 "+Metres(after)+"。";
    }
    static string ReadStrike(Obj row){
      Fields(row,"damage","zero","miss","before","after");
      bool damage=(bool)row["damage"],zero=(bool)row["zero"],miss=(bool)row["miss"];
      int before=ReadCount(row,"before",1,1000);
      string result=damage&&miss&&zero?"同时有伤害、未命中和零伤害记录":damage&&zero?"有伤害和零伤害记录":
        damage&&miss?"同时有伤害与未命中记录":damage?"有伤害记录":
        miss&&zero?"有未命中和零伤害记录":miss?"有未命中记录":zero?"仅见零伤害，命中未知":"只有目标事件，结果未知";
      string points="未能核对出手后的行动点。";
      if(row.ContainsKey("after")){
        int after=ReadCount(row,"after",0,1000);
        points="行动点采样 "+before+" → "+after+"。";
      }
      return "主手普通攻击。"+result+"。"+points;
    }
    internal static TurnProof Read(Obj row,Party state,int slot,bool battle){
      Fields(row,"focus","travel","check","step","strike");
      string focus,travel,check;
      switch((string)row["focus"]){
        case "free":Need(!state.Fighting&&state.Exploring(slot));focus="正在自由探索";break;
        case "active":Need(state.Fighting&&state.Acting(slot));focus="正在该队员的回合";break;
        case "pick":focus="请在游戏里选中这位队员";break;
        case "busy":focus="等角色恢复，或结束对话和切换场景";break;
        case "wait":focus="正在等这位队员可以行动";break;
        case "unknown":focus="暂时读不到回合";break;
        default:throw new InvalidDataException();
      }
      string step=null,attack=null;
      string motion=(string)row["travel"],strike=(string)row["check"];
      Need(row.ContainsKey("step")==(motion=="recorded")&&row.ContainsKey("strike")==(strike=="seen"));
      Need(battle||(strike!="seen"&&strike!="pending"));
      if(row.ContainsKey("step"))Need((bool)((Obj)row["step"])["combat"]==battle);
      switch(motion){
        case "recorded":travel="位置已核对";step=ReadMove((Obj)row["step"]);break;
        case "watch":travel="等一小段位移，停稳后再核对。";break;
        case "moving":travel="位置正在变化，等停稳。";break;
        case "far":travel="这段超过 3 米，等下一段。";break;
        case "spent":travel="移动额度不足，跳过这段。";break;
        case "blocked":travel="角色暂时无法移动。";break;
        case "wait":travel="等队员可以行动。";break;
        case "unknown":travel="位置或移动额度读不到，暂不判断。";break;
        default:throw new InvalidDataException();
      }
      switch(strike){
        case "seen":check="主手动作已记录";attack=ReadStrike((Obj)row["strike"]);break;
        case "watch":check="遇到战斗才核对，平时可直接跳过。";break;
        case "pending":check="已见主手目标，正等同一次动作的结果。";break;
        case "link":check="缺少有效的动作编号。";break;
        case "turn":check="回合未能确认。";break;
        case "unknown":check="核对条件不足，暂不判断。";break;
        case "spent":check="此前没有足够的行动点。";break;
        case "weapon":check="没有核对到主手武器。";break;
        case "target":check="无法确认同场敌对目标。";break;
        case "hidden":check="视线或可见性不符。";break;
        case "range":check="超出这次核对的 1.5 米范围。";break;
        case "ambiguous":check="动作对应不止一个目标或招式。";break;
        default:throw new InvalidDataException();
      }
      return new TurnProof(focus,travel,check,step,attack);
    }
  }

  // Can only be opened from a previously verified, non-demo sight frame.
  // An ordinary member is a temporary comparator, never a companion binding.
  internal sealed class TurnSurvey {
    internal const int Seconds=120;
    internal readonly string Run=Guid.NewGuid().ToString("N");
    internal readonly Avatar Lead,Other;
    internal readonly string Scope;
    readonly string session;
    readonly int serial;
    bool reachedCombat,started;
    internal TurnProof Latest {get;private set;}
    internal string Step {get;private set;}
    internal string Attack {get;private set;}
    internal bool Complete {get{return Step!=null&&Attack!=null;}}
    internal TurnSurvey(SightFrame frame,Party state,SightBinding binding){
      if(frame==null||frame.Demo||!frame.Current(state)||!state.SupportsTrace||frame.Main.Slot==frame.Other.Slot
          ||!frame.Main.Host||frame.Other.Host||frame.Scope!=binding.Scope||
          (frame.Trial?binding.Bound:!binding.Matches(frame)))
        throw new Notice("未能复核原来的两位队员。请回到独立视角重新读取。");
      Scope=frame.Scope;Lead=frame.Main;Other=frame.Other;
      session=state.Session;serial=state.Serial;
    }
    internal bool Matches(Party state,SightBinding binding){
      if(state==null||!state.SupportsTrace||state.Key==null||state.Session!=session||binding.Scope!=Scope
          ||!state.HasSeat(Lead.Slot)||!state.HasSeat(Other.Slot))return false;
      if(Other.IsAvatar?(binding.Lead!=Lead.Ref||binding.Friend!=Other.Ref):binding.Bound)return false;
      return !reachedCombat&&state.Serial==serial&&!state.Fighting
        ||(long)state.Serial==(long)serial+1&&(state.Fighting||reachedCombat);
    }
    internal bool DuringBattle(Party state){return (long)state.Serial==(long)serial+1;}
    internal void Accept(TurnProof sample){
      Latest=sample;
      if(Step==null)Step=sample.Step;
      if(Attack==null)Attack=sample.Attack;
    }
    internal async Task<string> Watch(string path,SightBinding binding,CancellationToken stop,Action updated){
      if(started)throw new Notice("这次核对已启动过。");
      started=true;
      using(var time=CancellationTokenSource.CreateLinkedTokenSource(stop)){
        time.CancelAfter(Seconds*1000);
        try{
          while(!Complete){
            time.Token.ThrowIfCancellationRequested();
            var state=Party.Read(path);
            if(!Matches(state,binding))throw new Notice("载入、连接或角色有变，已停止核对。");
            if(state.Fighting)reachedCombat=true;
            var query=new SightQuery(state,binding,this);
            SightResult response;
            try{response=await query.Capture(path,binding,time.Token);}
            catch(Notice){
              // Only the observed start of the next fight can invalidate an
              // in-flight free-roam receipt without ending this short check.
              var next=Party.Read(path);
              if(!reachedCombat&&Matches(next,binding)&&next.Fighting)continue;
              throw;
            }
            time.Token.ThrowIfCancellationRequested();
            Accept(response.Proof);updated();
            if(reachedCombat&&!state.Fighting)return "战斗已结束，核对已停止。";
            if(!Complete)await Task.Delay(80,time.Token);
          }
          return "两项都收到了，已自动停止。";
        }catch(OperationCanceledException){
          if(stop.IsCancellationRequested)throw;
          return "两分钟已到，未记录的项目保持未知。";
        }
      }
    }
  }
}
