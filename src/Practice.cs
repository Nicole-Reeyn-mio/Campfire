using System;

namespace Campfire {
  // The board is its own closed world. It only accepts a tile number and a
  // built-in scene. It has no game, file, keyboard automation or model adapter.
  internal enum Drill { Clearing, Bend, Miss, Barricade, Fog, Waiting, Spent, Withdraw }
  internal enum MoveKind { None, Walk, Strike }
  internal sealed class Practice:BoardRound {
    internal const int Range=3;
    internal static readonly string[] Scenes={
      "01   林中空地  ·  走近再出手", "02   绕过树桩  ·  换一条路",
      "03   风吹草动  ·  攻击落空", "04   落石挡路  ·  中途停步",
      "05   晨雾  ·  失去视线", "06   守候  ·  还没轮到我",
      "07   余力  ·  行动已用完", "08   空靶  ·  目标离开"
    };
    internal readonly Drill Scene;
    internal readonly int Dummy;
    internal int Left {get;private set;}
    internal int Points {get;private set;}
    internal bool Visible {get;private set;}
    internal bool Present {get;private set;}
    internal bool Turn {get;private set;}
    internal bool Stopped {get;private set;}
    internal bool Struck {get;private set;}
    internal bool Missed {get{return Struck&&Scene==Drill.Miss;}}
    internal string Result {get;private set;}
    internal MoveKind Kind {get;private set;}
    protected override bool Clear(int n){return base.Clear(n)&&(!Present||n!=Dummy);}

    internal Practice(Drill scene):base(Cell(1,4),Cell(2,3)){
      if(!Enum.IsDefined(typeof(Drill),scene))throw new ArgumentOutOfRangeException("scene");
      Scene=scene;
      Turn=scene!=Drill.Waiting;Visible=Present=true;
      Points=scene==Drill.Spent?0:1;Left=Range;
      Dummy=scene==Drill.Bend?Cell(5,3):scene==Drill.Miss||scene==Drill.Spent||scene==Drill.Withdraw?Cell(3,3):Cell(6,3);
      walls.UnionWith(new[]{Cell(0,1),Cell(1,1),Cell(3,1),Cell(4,1),Cell(7,1),Cell(7,2),Cell(5,5),Cell(6,5),Cell(8,4)});
      if(scene==Drill.Bend)walls.Add(Cell(3,3));
      Result="还未行动";
      Suggest();
    }
    bool InReach(int from){
      int dx=Math.Abs(X(from)-X(Dummy)),dy=Math.Abs(Y(from)-Y(Dummy));
      if(dx+dy==0||dx>1||dy>1)return false;
      return dx+dy==1||(!Wall(Cell(X(from),Y(Dummy)))&&!Wall(Cell(X(Dummy),Y(from))));
    }
    string CheckTurn(){
      if(Finished)return "这轮已经交还给你了。想再试一次，可以重来。";
      if(!Turn)return "现在是你的回合，我先等着。";
      return null;
    }
    string CheckStrike(){
      if(!Present)return "木靶已经撤走。我收手了，不会换个目标打。";
      if(!Visible)return "雾把木靶遮住了。看不清，我就不出手。";
      if(!InReach(Cat))return "够不着木靶，得先靠近一点。";
      if(Points<1)return "这回合的行动用完了。我不会再出手。";
      return null;
    }
    void ClearPlan(){Kind=MoveKind.None;path.Clear();Pick=-1;Waiting=0;}
    bool Reject(string why){
      ClearPlan();Running=Auto=false;Stopped=true;
      Note=why;Status=Finished?"本轮已结束":"已停下";return false;
    }
    internal override void Suggest(){Select(Dummy);}
    internal override bool Select(int cell){
      if(Running)return false;
      ClearPlan();
      string issue=CheckTurn();
      if(issue!=null)return Reject(issue);
      if(!Valid(cell))return Reject("这里在演练场外，换个落脚点吧。");
      if(cell==Player)return Reject("这是你的位置。我只管自己这一枚棋子。");
      if(cell==Cat)return Reject("我就在这里呀。点一下木靶，我来找路。");
      if(cell==Dummy&&(!Present||!Visible))return Reject(CheckStrike());
      if(Wall(cell))return Reject("那一格有障碍。另选一块空地吧。");
      if(cell==Dummy&&InReach(Cat)){
        issue=CheckStrike();if(issue!=null)return Reject(issue);
        Kind=MoveKind.Strike;Pick=Dummy;
        Note="就在我旁边。用一次普通攻击，够了。";
      }else{
        var route=FindPath(n=>cell==Dummy?InReach(n):n==cell);
        if(route==null||route.Count==0)return Reject("这条路走不通。我先停在这儿。");
        if(route.Count>Left||route.Count>Range)
          return Reject("要走 "+route.Count+" 米，这回合只剩 "+Left+" 米。选近一点吧。");
        Kind=MoveKind.Walk;path.AddRange(route);Pick=path[path.Count-1];
        Note=cell!=Dummy?"就走到你挑的这格。到地方，我会等你。":
          Scene==Drill.Bend?"树桩挡在中间，我绕到它旁边去。":"我先靠近木靶，再看能不能出手。";
      }
      Status="等你点头";Stopped=false;return true;
    }
    internal override bool Start(bool auto){
      if(Running||Finished)return false;
      if(auto)Suggest();
      if(Kind==MoveKind.None)return false;
      Running=true;Auto=auto;Waiting=3;Status="准备中";
      return true;
    }
    internal override void Halt(){
      if(Finished)return;
      Reject("你来吧。我停在这里，已经走过的路和花掉的行动照算。");
      Status="已交还给你";
    }
    internal void End(){
      if(Running||!Turn||Finished)return;
      Turn=false;Finished=true;Reject(CheckTurn());
    }
    internal override void Tick(){
      if(!Running)return;
      string issue=CheckTurn();
      if(issue!=null){Reject(issue);return;}
      if(Waiting>0&&--Waiting>0)return;
      if(Kind==MoveKind.Walk){
        if(Scene==Drill.Barricade&&steps.Count>0&&path.Count>0)walls.Add(path[0]);
        if(path.Count>Left||!TakeStep()){
          Reject("前面有落石。我停在这儿，等你重新选路。");return;
        }
        Left--;
        Result="已走 "+steps.Count+" 米";Status="正在移动";
        if(path.Count>0)return;
        bool follow=Auto;
        Running=Auto=false;
        ClearPlan();
        if(!InReach(Cat)){
          Status="已到达";Note="到这里了。我等你的下一步。";return;
        }
        if(!Select(Dummy))return;
        if(follow)Start(false); // never enter another walking plan here
        Auto=Running;
        if(!Running)Status="已到达";
        return;
      }
      if(Scene==Drill.Fog)Visible=false;
      if(Scene==Drill.Withdraw)Present=false;
      issue=CheckStrike();
      if(issue!=null||Kind!=MoveKind.Strike||Pick!=Dummy){Reject(issue??"目标有变，已停手。");return;}
      Points--;Struck=true;Running=Auto=false;
      ClearPlan();Status=Missed?"攻击落空":"命中木靶";
      Result=(steps.Count>0?"已走 "+steps.Count+" 米  ·  ":"")+Status;
      Note=Missed?"打空了，行动也花掉了。我不补打。":Left==0?"打中了。路也走完了，等你结束这回合。":"打中了。要不要再挪个位置，由你决定。";
    }
  }
}
