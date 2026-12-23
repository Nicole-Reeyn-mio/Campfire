using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;

namespace Campfire {
  // The only source is the embedded, synthetic WalkReplay.ps1 capture.
  // It has no wall clock, ticket, save data, actor, game path or file picker.
  internal sealed class WalkSample {
    internal readonly int Time,Step,StickX,StickY;
    internal readonly double Forward,Across,Distance;
    internal double Power {get{return Math.Sqrt((double)StickX*StickX+(double)StickY*StickY)/32767;}}
    internal WalkSample(string line,WalkSample prior){
      var cells=line.Split(' ');
      if(cells.Length!=6)throw new InvalidDataException();
      int[] n=Array.ConvertAll(cells,cell=>Int32.Parse(cell,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture));
      Time=n[0];Forward=n[1]/1000.0;Across=n[2]/1000.0;StickX=n[3];StickY=n[4];Step=n[5];
      if(Time<0||Time>4300||Forward<0||Forward>2.3||Math.Abs(Across)>1.4||
           Step<5||Step>23||(Step==5?(Power<0.32||Power>0.48):Power!=0))throw new InvalidDataException();
      if(prior==null){
        if(Time!=0||Forward!=0||Across!=0||Step!=5)throw new InvalidDataException();
      }else{
        double segment=Gap(prior.Forward,prior.Across);
        if(prior.Step!=5||Time<=prior.Time||Time-prior.Time>150||
             segment>(Time-prior.Time)*0.002+0.004)throw new InvalidDataException();
        Distance=prior.Distance+segment;
      }
    }
    internal double Gap(double x,double z){
      double dx=x-Forward,dz=z-Across;
      return Math.Sqrt(dx*dx+dz*dz);
    }
  }

  internal sealed class WalkTrial {
    internal readonly string Code,Title,Verdict,Detail;
    internal readonly int Result;
    internal readonly double GoalX,GoalZ;
    internal readonly List<WalkSample> Points=new List<WalkSample>();
    internal WalkSample End {get{return Points[Points.Count-1];}}
    internal bool Arrived {get{return Result==6;}}
    internal WalkTrial(string id,string name,int status,string verdict,string detail){
      Code=id;Title=name;Result=status;Verdict=verdict;Detail=detail;
      double angle=id=="side"?32*Math.PI/180:0;
      GoalX=id=="side"?1.85*Math.Cos(angle):2;
      GoalZ=id=="side"?-1.85*Math.Sin(angle):0;
    }
    internal int At(double time){
      int i=0;
      while(i+1<Points.Count&&Points[i+1].Time<=time)i++;
      return i;
    }
    public override string ToString(){return Title;}
  }

  internal static class WalkAlbum {
    internal static WalkTrial[] Read(){
      var scenes=new[]{
        new WalkTrial("straight","沿路走近目标",6,"接近目标后收步","先看前方和两侧，接近目标后逐渐减小摇杆幅度。最后一次采样时，摇杆已回到中心。"),
        new WalkTrial("side","直路被挡，转向侧路",6,"换一个可走的落点","两处直行落点都不合适。旅伴选了偏转约 32° 的小路，继续往原先想去的方向走。"),
        new WalkTrial("bend","沿弯道经过转角",6,"经过转角再转向","寻路结果里有一个拐点。旅伴先到转角附近，再朝目标走，没从中间抄近道。"),
        new WalkTrial("rotated","镜头转过九十度",6,"方向跟着镜头换算","和直路相同的目的地，这次镜头换了角度。观察左摇杆的方向，地图仍按出发方向绘制。"),
        new WalkTrial("release","我松开了 F7",7,"玩家松手","松开按键后，实验组件撤回方向。再次按下也不会重新开始这一段。"),
        new WalkTrial("override","我动了鼠标",9,"有人接手","模拟收到鼠标操作，旅伴让出控制。组件只撤回自己的摇杆，不吞掉玩家的操作。"),
        new WalkTrial("focus","切到别的窗口",8,"游戏失去焦点","试走只在游戏前台有效。切出去再回来，需要重新确认这一步。"),
        new WalkTrial("cancel","从桌宠叫停",11,"撤回桌面许可","桌宠在途中取消了这次试走。控制组件读到许可撤销后，让摇杆回到中心。"),
        new WalkTrial("freeze","桌宠暂时卡住",11,"桌面许可超时","模拟桌宠界面不再响应，组件等不到新的确认，主动撤回摇杆。"),
        new WalkTrial("switch","镜头切到别人",20,"跟随对象改变","镜头跟随的对象与选中的旅伴不一致。这次试走结束，不会把原来的方向用在新角色身上。"),
        new WalkTrial("obstacle","前方突然被挡住",21,"原路不再适合走","试走时重新检查脚下和前方，发现原先确认的路变了。旅伴先停下，不擅自换路。"),
        new WalkTrial("hostile","旅伴看见敌意",22,"先停下来","周围多了一位旅伴能看见的敌对角色，探索到此为止。没有擅自靠近或发起攻击。"),
        new WalkTrial("lost","游戏信号中断",10,"方向过期","游戏一侧不再提供新方向。实验组件只短暂保留最后一次确认，超时后立即归零。"),
        new WalkTrial("stuck","试着走，脚下没动",18,"没有迈出第一步","虽然摇杆有读数，角色一直留在原地。约半秒后结束试走，避免一直顶着障碍走。"),
        new WalkTrial("combat","进入战斗",23,"停止探索","状态变成战斗后，实验组件不继续赶路。这次没有接管战斗或结束角色回合。")
      };
      using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("WalkSamples"))
      using(var reader=new StreamReader(s,Encoding.ASCII)){
        int index=-1;
        string row;
        while((row=reader.ReadLine())!=null){
          if(row.StartsWith("@",StringComparison.Ordinal)){
            if(++index>=scenes.Length||row!="@"+scenes[index].Code)throw new InvalidDataException();
          }else{
            if(index<0||scenes[index].Points.Count>128)throw new InvalidDataException();
            var scene=scenes[index];
            scene.Points.Add(new WalkSample(row,scene.Points.Count==0?null:scene.End));
          }
        }
        if(index+1!=scenes.Length)throw new InvalidDataException();
      }
      foreach(var scene in scenes){
        if(scene.Points.Count<3||scene.End.Step!=scene.Result||
           (scene.End.Gap(scene.GoalX,scene.GoalZ)<=0.35)!=scene.Arrived)throw new InvalidDataException();
      }
      return scenes;
    }
  }
}
