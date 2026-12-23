using System;
using System.Collections.Generic;
using System.Globalization;

namespace Campfire {
  // Only the in-memory pair of run-scoped references survives closing the view.
  // Neither a changing party number nor a display name is an identity.
  internal sealed class SightBinding {
    internal string Scope {get;private set;}
    internal string Lead {get;private set;}
    internal string Friend {get;private set;}
    internal bool Bound {get{return Friend!=null;}}
    internal SightBinding(){Clear();}
    internal void Clear(){
      Scope=Guid.NewGuid().ToString("N");Lead=Friend=null;
    }
    internal void Choose(SightRoster roster,Avatar candidate,Party current){
      if(Bound||roster==null||roster.Scope!=Scope||!roster.Current(current)||roster.Demo)
        throw new Notice("队伍已经改变，请重新读取角色。");
      if(candidate==null||candidate.Host||!candidate.IsAvatar||candidate.Ref==roster.Main.Ref||!roster.Others.Contains(candidate))
        throw new Notice("请在候选中选择你创建的第二位角色。");
      if(!roster.Identifiable(candidate))throw new Notice(SightRoster.Ambiguous);
      Lead=roster.Main.Ref;Friend=candidate.Ref;
    }
    internal bool Matches(SightFrame frame){
      return Bound&&frame!=null&&!frame.Demo&&!frame.Trial&&frame.Scope==Scope&&frame.Main.Ref==Lead&&frame.Other.Ref==Friend;
    }
  }

  internal sealed class Avatar {
    internal readonly string Ref,Label;
    internal readonly int Slot;
    internal readonly bool Host,Selected,IsAvatar;
    internal Avatar(string id,int slot,bool host,string label=null,bool selected=false,bool avatar=true){
      Ref=id;Slot=slot;Host=host;Label=label;Selected=selected;IsAvatar=avatar;
    }
    internal string Seat {get{return "队员 "+Slot;}}
    public override string ToString(){
      return (Host?"":IsAvatar?"玩家角色  /  ":"本机对照  /  ")+Seat
        +(String.IsNullOrWhiteSpace(Label)?"":" · "+Label)+(Selected?"（正操控）":"");
    }
  }
  internal sealed class SightRoster {
    internal const string Ambiguous="名称缺失或重名。请在游戏里选中你的自创角色，再点「重选」并重新读取，核对「正操控」标记。";
    internal readonly string Key,Scope;
    internal readonly bool Demo;
    internal readonly Avatar Main;
    internal readonly List<Avatar> Others;
    internal SightRoster(string key,string scope,Avatar lead,List<Avatar> others,bool demo=false){
      Key=key;Scope=scope;Main=lead;Others=others;Demo=demo;
    }
    internal bool Current(Party state){
      if(Demo||state==null||state.Key!=Key||!state.SupportsSight||state.Fighting||!state.HasSeat(Main.Slot))return false;
      return Others.TrueForAll(item=>state.HasSeat(item.Slot));
    }
    internal bool Identifiable(Avatar candidate){
      if(candidate==null||!Others.Contains(candidate))return false;
      if(!candidate.IsAvatar)return true;
      bool distinct=!String.IsNullOrWhiteSpace(candidate.Label)&&candidate.Label!=Main.Label;
      bool selected=candidate.Selected&&!Main.Selected;
      foreach(var peer in Others){
        if(peer==candidate)continue;
        if(peer.Label==candidate.Label)distinct=false;
        if(peer.Selected)selected=false;
      }
      return distinct||selected;
    }
  }

  internal sealed class Sighting {
    internal readonly string Ref,Label;
    internal readonly int Decimetres;
    internal Sighting(string id,int dm,string label=null){Ref=id;Decimetres=dm;Label=label;}
    internal static string Range(int dm){return (dm/10.0).ToString("0.#",CultureInfo.InvariantCulture)+" 米";}
  }
  internal sealed class FieldOfView {
    internal readonly IList<Sighting> People;
    internal readonly bool Partial;
    internal FieldOfView(List<Sighting> people,bool partial){
      People=people.AsReadOnly();Partial=partial;
    }
    internal bool Contains(Sighting target){
      foreach(var seen in People)if(seen.Ref==target.Ref)return true;
      return false;
    }
    internal int SharedWith(FieldOfView other){
      int both=0;
      foreach(var seen in People)if(other.Contains(seen))both++;
      return both;
    }
    internal FieldOfView Anonymous(){
      var rows=new List<Sighting>();
      foreach(var s in People)rows.Add(new Sighting(s.Ref,s.Decimetres));
      return new FieldOfView(rows,Partial);
    }
  }
  internal sealed class SightFrame {
    internal readonly Avatar Main,Other;
    internal readonly FieldOfView Mine,Theirs;
    internal readonly bool Linked,Demo,Mutual;
    internal bool Trial {get{return !Other.IsAvatar;}}
    internal readonly int? Gap;
    internal readonly string Key,Scope;
    internal readonly DateTime Observed;
    internal SightFrame(string key,string scope,Avatar main,Avatar other,bool linked,int? gap,
                        FieldOfView mine,FieldOfView theirs,bool demo=false,bool mutual=false,DateTime? observed=null){
      Key=key;Scope=scope;Main=main;Other=other;Linked=linked;Gap=gap;
      Mine=mine;Theirs=theirs;Demo=demo;Mutual=mutual;Observed=observed??DateTime.UtcNow;
    }
    internal SightFrame Anonymous(){
      return new SightFrame(Key,Scope,Main,Other,Linked,Gap,Mine.Anonymous(),Theirs.Anonymous(),Demo,Mutual,Observed);
    }
    internal SightFrame SeatsOnly(){
      var empty=new FieldOfView(new List<Sighting>(),false);
      return new SightFrame(Key,Scope,new Avatar(Main.Ref,Main.Slot,Main.Host,null,false,Main.IsAvatar),
        new Avatar(Other.Ref,Other.Slot,Other.Host,null,false,Other.IsAvatar),false,null,empty,empty,Demo,false,Observed);
    }
    internal bool Current(Party state){
      return !Demo&&state!=null&&state.SupportsSight&&state.Key==Key&&!state.Fighting
        &&state.Exploring(Main.Slot)&&state.Exploring(Other.Slot);
    }
    internal int Shared {get{return Mine.SharedWith(Theirs);}}
    internal string Separation {
      get{return (Linked?"同组跟随":"未同组跟随")+"  ·  "+
        (Gap.HasValue?"相距 "+Sighting.Range(Gap.Value):"不同区域，距离未知");}
    }
  }

  // Separate sets even when the same NPC appears in both views at different times.
  // The observer never sees the other side's history through this object.
  internal sealed class SightMemory {
    const int Limit=128;
    readonly HashSet<string> encountered=new HashSet<string>();
    readonly HashSet<string> recent=new HashSet<string>();
    internal bool Capped {get;private set;}
    internal int Count {get{return encountered.Count;}}
    internal bool First(Sighting person){return recent.Contains(person.Ref);}
    internal void Add(FieldOfView view){
      recent.Clear();
      foreach(var row in view.People){
        if(encountered.Contains(row.Ref))continue;
        if(encountered.Count==Limit){Capped=true;continue;}
        encountered.Add(row.Ref);recent.Add(row.Ref);
      }
    }
    internal void Clear(){encountered.Clear();recent.Clear();Capped=false;}
  }

  // One outward leg keeps the closest distance per anonymous reference.
  // No actor names or player-side records are needed to produce its report.
  internal sealed class AwayLeg {
    readonly Dictionary<string,int> closest=new Dictionary<string,int>();
    bool partial;
    internal int Samples {get;private set;}
    internal void Add(FieldOfView view){
      Samples++;
      partial|=view.Partial;
      foreach(var row in view.People){
        int distance;
        if(closest.TryGetValue(row.Ref,out distance)){
          if(row.Decimetres<distance)closest[row.Ref]=row.Decimetres;
        }else if(closest.Count<128)closest.Add(row.Ref,row.Decimetres);
        else partial=true;
      }
    }
    internal SightReport Finish(){return new SightReport(closest.Values,partial,Samples);}
  }

  // A local comparison surface only. Session keys, aliases, overlap and labels
  // do not belong in the companion's report.
  internal sealed class SightWalk {
    internal readonly SightMemory Mine=new SightMemory(),Theirs=new SightMemory();
    internal SightFrame Latest {get;private set;}
    internal SightReport Reunion {get;private set;}
    AwayLeg leg;
    internal int AwaySamples {get{return leg==null?0:leg.Samples;}}
    internal int Samples {get;private set;}
    internal void Clear(){Mine.Clear();Theirs.Clear();Latest=null;Samples=0;Reunion=null;leg=null;}
    internal void ForgetNames(){if(Latest!=null)Latest=Latest.Anonymous();}
    internal void Add(SightFrame next){
      if(Latest!=null&&(Latest.Key!=next.Key||Latest.Scope!=next.Scope||Latest.Main.Ref!=next.Main.Ref
         ||Latest.Other.Ref!=next.Other.Ref||Latest.Demo!=next.Demo||Latest.Trial!=next.Trial))Clear();
      Mine.Add(next.Mine);Theirs.Add(next.Theirs);Latest=next;Samples++;
      if(next.Trial)return;
      // Group changes alone are not a meeting, and a nearby wall can block sight.
      // Skip the meeting sample itself: only report the earlier field observations.
      if(leg!=null&&next.Mutual&&next.Gap.HasValue&&next.Gap<=30){
        Reunion=leg.Finish();leg=null;
      }else if(!next.Linked&&(!next.Gap.HasValue||next.Gap>=80)){
        if(leg==null)leg=new AwayLeg();
        leg.Add(next.Theirs);
      }
    }
  }

  // A one-way projection of one side only. No strings from the game can be carried by this type.
  internal sealed class SightReport {
    readonly int close,mid,far;
    readonly bool partial;
    internal readonly int AwaySamples;
    static IEnumerable<int> Distances(FieldOfView view){
      foreach(var person in view.People)yield return person.Decimetres;
    }
    internal SightReport(FieldOfView view):this(Distances(view),view.Partial,0){}
    internal SightReport(IEnumerable<int> distances,bool limited,int samples){
      partial=limited;AwaySamples=samples;
      foreach(int distance in distances){
        if(distance<=30)close++;
        else if(distance<=80)mid++;
        else far++;
      }
    }
    internal string Local {
      get{
        int n=close+mid+far;
        string when=AwaySamples>0?"分开那会儿，我":"我这边";
        if(n==0)return partial?"我这边看不全，暂时还说不准。":when+"没看见附近有谁。咱们还是留点神。";
        string nearest=close>0?"最近的就在我三米之内":mid>0?"最近的离我有三到八米":"都在八米开外";
        return when+(AwaySamples>1&&n>1?"前后":"")+"看见 "+(partial?"至少 ":"")+n+" 个身影，"+nearest+"。"+(partial?"有些地方我没看清。":"");
      }
    }
    internal string Prompt(){
      return "只根据下面属于旅伴自己的观察，用第一人称向我说一句自然的简短见闻。"
        +(AwaySamples==0?"这是一次局部记录，不能确定现在是否仍在场。":"这是分开时的回顾，已去重，每个角色只计与旅伴距离最短时的区间，不能当作同时在场。")
        +"你不知道我那边看见了什么，也不知道角色身份、敌意、动机、地点、对白或剧情。"
        +"别编造行动、名字和发现，不剧透。没记录到不能说明周围无人或安全。"
        +"\n旅伴视角，排除队内角色，不推断种族。3 米内 "+close+" 个，超过 3 米至 8 米 "+mid+" 个，超过 8 米至 12 米 "+far+" 个。"
        +(partial?"有遗漏，只说能确认的部分。":"只据采样回应。");
    }
  }
}
