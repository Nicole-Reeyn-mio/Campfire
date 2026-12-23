using System;
using System.Collections.Generic;

namespace Campfire {
  internal enum Outing { Fork, Rockfall, Alarm, Empty }
  // A trip reuses the two-view memory from the observer. The board exposes
  // terrain and movement, never the other side's sightings before a meeting.
  internal sealed class ScoutTrip:BoardRound {
    internal static readonly string[] Scenes={
      "01   林间岔路  ·  让黑猫选", "02   落石  ·  受阻后重新找路",
      "03   警戒  ·  发现敌情就停", "04   静林  ·  没遇到人"
    };
    internal static readonly int Pine=Cell(7,1),Brook=Cell(7,4);
    static readonly Avatar lead=new Avatar("camp",1,true),other=new Avatar("scout",2,false);
    readonly SightWalk memory=new SightWalk();
    readonly Outing scene;
    internal int Rock {get;private set;}
    internal bool Returning {get;private set;}
    internal int VisitedSpot {get;private set;}
    internal bool Visited {get{return VisitedSpot>=0;}}
    internal bool Alarm {get;private set;}
    internal int Gap {get{return RangeTo(Cat,Player);}}
    internal bool Ready {get{return !Finished&&!Alarm&&!Running;}}
    internal bool AtCamp {get{return Meets(Cat);}}
    internal SightReport Report {get{return Finished?memory.Reunion:null;}}
    internal bool Separated {get{return memory.AwaySamples>0;}}
    internal int CampCount {get{return memory.Mine.Count;}}
    internal string Goal {get{return Pick==Pine?"北边的松林":Pick==Brook?"南边的溪岸":"营地";}}
    internal ScoutTrip(Outing kind):base(Cell(0,3),Cell(1,3)){
      if(!Enum.IsDefined(typeof(Outing),kind))throw new ArgumentOutOfRangeException("kind");
      scene=kind;Rock=VisitedSpot=-1;
      walls.UnionWith(new[]{Cell(0,0),Cell(1,1),Cell(2,1),Cell(3,5),Cell(3,3),Cell(4,3),
        Cell(5,3),Cell(5,0),Cell(6,2),Cell(7,2),Cell(8,2),Cell(5,5),Cell(8,5),Cell(1,5)});
      Observe();Suggest();
    }
    static int RangeTo(int a,int b){
      int dx=X(a)-X(b),dy=Y(a)-Y(b);
      return (int)Math.Ceiling(20*Math.Sqrt(dx*dx+dy*dy));
    }
    // Short lines through cell centres. At an exact corner neither side
    // may contain a solid wall, including the newly fallen rock.
    bool ClearView(int from,int dest){
      int x=X(from),y=Y(from),dx=X(dest)-x,dy=Y(dest)-y;
      int sx=Math.Sign(dx),sy=Math.Sign(dy),ix=0,iy=0;
      dx=Math.Abs(dx);dy=Math.Abs(dy);
      while(ix<dx||iy<dy){
        int a=(1+2*ix)*dy,b=(1+2*iy)*dx;
        if(a==b&&(Wall(Cell(x+sx,y))||Wall(Cell(x,y+sy))))return false;
        if(a<=b){x+=sx;ix++;}
        if(a>=b){y+=sy;iy++;}
        if(Wall(Cell(x,y)))return false;
      }
      return true;
    }
    bool Meets(int n){return RangeTo(n,Player)<=30&&ClearView(n,Player);}
    FieldOfView View(int from){
      var rows=new List<Sighting>();
      Action<int,string> look=delegate(int target,string contact){
        int distance=RangeTo(from,target);
        if(distance<=50&&ClearView(from,target))rows.Add(new Sighting(contact,distance));
      };
      look(Cell(0,5),"camp-only");
      if(scene!=Outing.Empty){
        look(Cell(7,0),"north-a");look(Cell(8,1),"north-b");look(Cell(8,4),"south-a");
      }
      return new FieldOfView(rows,false);
    }
    void Observe(){
      memory.Add(new SightFrame("practice-trip","synthetic-only",lead,other,false,Gap,
        View(Player),View(Cat),true,AtCamp));
    }
    void Disarm(){
      Running=Auto=false;Pick=-1;Waiting=0;path.Clear();
    }
    bool Pause(string status,string note){
      Disarm();Status=status;Note=note;return false;
    }
    internal override void Halt(){
      if(Finished||Alarm)return;
      Pause("已交还给你",Visited?"我在这里等你。准备好了就叫我回来。":"我先待在这儿。选个目的地重新出发，或叫我回去。");
    }
    internal override void Suggest(){
      if(!Ready)return;
      if(Visited||Returning){PlanHome();return;}
      // Compare only the known route lengths. Never look up future contacts,
      // hidden encounters or transient obstacles to choose a destination.
      var pine=FindPath(n=>n==Pine);var brook=FindPath(n=>n==Brook);
      if(pine==null&&brook==null){Pause("已停下","两条路都断了，我等你。");return;}
      Select(brook==null||pine!=null&&pine.Count<=brook.Count?Pine:Brook);
      if(Pick>=0)Note="我想先去"+Goal+"。那条路近些，回来再和你说。";
    }
    internal override bool Select(int cell){
      if(!Ready)return false;
      if(cell==Player)return AtCamp?Pause("还在营地","咱们离得很近。点松林或溪岸，我就知道去哪了。"):PlanHome();
      if(Visited){Note="我已经到过旗子边了。先回营地会合吧。";return false;}
      if(cell!=Pine&&cell!=Brook){
        return Pause("等你选路","选个目的地吧。松林在北边，溪岸在南边。");
      }
      Returning=false;
      var route=FindPath(n=>n==cell);
      if(route==null||route.Count==0)return Pause("已受阻","去那里的路断了，我先等着。");
      Disarm();path.AddRange(route);Pick=cell;
      Status="等你点头";Note="好，我去"+Goal+"看看。路上有变，我会停下。";
      return true;
    }
    bool PlanHome(){
      if(!Ready||AtCamp)return false;
      Returning=true;
      var route=FindPath(Meets);
      if(route==null||route.Count==0)return Pause("回程受阻","找不到回去的路。我留在原地，等你过来。");
      Disarm();path.AddRange(route);Pick=Player;
      Status="准备返回";Note="我往你那边走。碰面之前，见闻先留在我这儿。";
      return true;
    }
    internal bool ComeBack(){
      if(Alarm||Finished||AtCamp)return false;
      if(Running)Halt();
      return PlanHome()&&Start(false);
    }
    internal override bool Start(bool roundTrip){
      if(!Ready)return false;
      if(path.Count==0&&roundTrip)Suggest();
      if(path.Count==0||Pick<0)return false;
      Waiting=2;Running=true;Auto=roundTrip;
      Status=Returning?"准备返回":"准备出发";
      return true;
    }
    void Meet(){
      Disarm();Finished=true;Status="已会合";
      Note=Report==null?"我们还没走远，这一趟没有分开时的见闻。":Report.Local;
    }
    bool EnemyInSight(){
      if(scene!=Outing.Alarm)return false;
      foreach(int tile in new[]{Cell(6,4),Cell(6,1)})
        if(RangeTo(Cat,tile)<=40&&ClearView(Cat,tile))return true;
      return false;
    }
    internal override void Tick(){
      if(!Running||Alarm||Finished)return;
      if(Waiting>0&&--Waiting>0)return;
      if(scene==Outing.Rockfall&&!Returning&&Rock<0&&steps.Count>=3&&path.Count>0){
        Rock=path[0];walls.Add(Rock);
      }
      if(steps.Count>=2*Size||!TakeStep()){
        Pause("已受阻","前面被挡住了。可以重新选路，也可以叫我回去。");return;
      }
      if(EnemyInSight()){
        Alarm=true;Pause("遇敌停步","前面有动静。我先停下，不再靠近，等你处理。");return;
      }
      Observe();
      if((Returning||memory.Reunion!=null)&&AtCamp){Meet();return;}
      Status=Returning?"正在返回":"正在探路";
      if(path.Count>0)return;
      if(Returning||Cat!=Pick){Pause("已停下","位置不对，我先不走了。");return;}
      VisitedSpot=Cat;
      bool back=Auto;
      Disarm();Status="已到达";
      Note="到了。你要是准备好了，就叫我回去吧。";
      if(back&&PlanHome())Start(true);
    }
  }
}
