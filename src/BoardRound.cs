using System;
using System.Collections.Generic;

namespace Campfire {
  // Shared by both synthetic boards. The only movable piece is the cat.
  internal abstract class BoardRound {
    internal const int Width=9,Height=6,Size=Width*Height;
    internal readonly int Player;
    public int Cat {get;protected set;}
    public int Pick {get;protected set;}
    public int Waiting {get;protected set;}
    public bool Running {get;protected set;}
    public bool Auto {get;protected set;}
    public bool Finished {get;protected set;}
    public string Note {get;protected set;}
    public string Status {get;protected set;}
    protected readonly HashSet<int> walls=new HashSet<int>();
    protected readonly List<int> path=new List<int>(),steps=new List<int>();
    internal IList<int> Route {get{return path.AsReadOnly();}}
    internal IList<int> Trail {get{return steps.AsReadOnly();}}
    protected BoardRound(int player,int cat){Player=player;Cat=cat;Pick=-1;}
    internal static int Cell(int x,int y){return y*Width+x;}
    internal static int X(int cell){return cell%Width;}
    internal static int Y(int cell){return cell/Width;}
    protected static bool Valid(int n){return n>=0&&n<Size;}
    internal bool Wall(int n){return walls.Contains(n);}
    internal static int Distance(int a,int b){return Math.Abs(X(a)-X(b))+Math.Abs(Y(a)-Y(b));}
    protected virtual bool Clear(int n){return Valid(n)&&n!=Player&&!Wall(n);}
    internal abstract bool Select(int cell);
    internal abstract void Suggest();
    internal abstract bool Start(bool auto);
    internal abstract void Halt();
    internal abstract void Tick();

    // Breadth first, cardinal neighbours, never wrap across row boundaries.
    // Only return a complete route to an explicitly acceptable destination.
    protected List<int> FindPath(Func<int,bool> goal){
      var next=new Queue<int>();var previous=new Dictionary<int,int>();
      previous.Add(Cat,-1);next.Enqueue(Cat);
      while(next.Count>0){
        int n=next.Dequeue();
        if(goal(n)){
          var found=new List<int>();
          while(n!=Cat){found.Add(n);n=previous[n];}
          found.Reverse();return found;
        }
        foreach(int m in new[]{n+1,n-Width,n+Width,n-1}){
          if(!Clear(m)||Distance(n,m)!=1||previous.ContainsKey(m))continue;
          previous.Add(m,n);next.Enqueue(m);
        }
      }
      return null;
    }
    protected bool TakeStep(){
      if(path.Count==0||!Clear(path[0])||Distance(Cat,path[0])!=1)return false;
      steps.Add(Cat);Cat=path[0];path.RemoveAt(0);
      return true;
    }
  }
}
