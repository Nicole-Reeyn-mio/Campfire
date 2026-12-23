using System;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using Obj = System.Collections.Generic.Dictionary<string,object>;

namespace Campfire {
  // The only text allowed out is rendered here from numbers and a closed set of phases.
  sealed class Party {
    internal static readonly string DataFolder=Path.Combine(
      Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
      @"Larian Studios\Baldur's Gate 3");
    internal static readonly string FileName=Path.Combine(DataFolder,@"Script Extender\Campfire\state.json");
    const int Limit=8192;
    internal readonly string Display,Summary;
    internal string Session,Key;
    internal int Serial;
    internal bool Fighting;
    internal bool SupportsSight,SupportsTrace,SupportsGuide,SupportsHint,SupportsDecision;
    internal bool SupportsRoam,SupportsStep,SupportsWalk;
    internal string RoamAck,Rest;
    internal bool Free {get{return Key!=null&&!Fighting&&seats.Length>0&&exploring.Count==seats.Length;}}
    int[] seats=new int[0];
    readonly System.Collections.Generic.HashSet<int> exploring=new System.Collections.Generic.HashSet<int>();
    readonly System.Collections.Generic.HashSet<int> acting=new System.Collections.Generic.HashSet<int>();
    internal bool Acting(int slot){return acting.Contains(slot);}
    internal bool HasSeat(int slot){return Array.IndexOf(seats,slot)>=0;}
    internal bool Exploring(int slot){return exploring.Contains(slot);}
    Party(string display,string summary=null){Display=display;Summary=summary;}
    static string Phase(string phase){
      switch(phase){
        case "free":return "探索";
        case "forced":return "回合制";
        case "active":return "正在行动";
        case "waiting":return "等待回合";
        case "combat":return "战斗中";
        case "unknown":return "回合未知";
        default:throw new InvalidDataException();
      }
    }
    internal static Party Read(string path){return ReadFresh(path,System.Threading.Thread.Sleep);}
    // A Windows replacement can briefly lock the path or leave it missing
    // between renames. Allow one missing-file gap within a bounded set of
    // opens. Never substitute cached data or retry a parsed load transition.
    static FileStream OpenState(string path,Action<int> pause){
      bool missed=false;
      for(int attempt=0;;attempt++){
        try{return new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite);}
        catch(IOException e){
          int code=e.HResult&0xffff;
          if(attempt>=3)throw;
          if(code==2&&!missed)missed=true;
          else if(code!=32&&code!=33)throw;
          pause(attempt==0?1:attempt==1?3:8);
        }
      }
    }
    internal static Party ReadFresh(string path,Action<int> pause){
      const string invalid="状态暂不可用 · 请等下一次更新。";
      try{
        using(var file=OpenState(path,pause)){
          var stamp=File.GetLastWriteTimeUtc(path);
          var age=DateTime.UtcNow-stamp;
          if(age.TotalSeconds>=6 || age<TimeSpan.Zero)
            return new Party("连接中断 · 队伍状态已失效。\n进入游戏后会自动重试。");
          long length=file.Length;
          if(length<2 || length>Limit)return new Party(invalid);
          var bytes=new byte[(int)length];
          if(file.Read(bytes,0,bytes.Length)!=bytes.Length || file.Length!=length ||
             File.GetLastWriteTimeUtc(path)!=stamp)return new Party(invalid);
          var json=new JavaScriptSerializer{MaxJsonLength=Limit,RecursionLimit=6};
          var data=(Obj)json.DeserializeObject(new UTF8Encoding(false,true).GetString(bytes));
          int version=(int)data["version"];
          if(version!=1&&version!=2)return new Party("请更新 Campfire Observer 和桌宠。");
          var status=(string)data["status"];
          if(status=="loading")return new Party("正在等角色进入游戏…");
          if(status=="error")return new Party("已连接 · 暂时无法读取队伍。");
          if(status!="ok" && status!="partial")return new Party(invalid);
          var members=(object[])data["party"];
          if(members.Length==0 || members.Length>16)return new Party(invalid);
          var lines=new string[members.Length];
          var keys=new int[members.Length];
          for(int i=0;i<members.Length;i++){
            var item=(Obj)members[i];
            int hp=(int)item["hp"],max=(int)item["max"];
            if(max<1 || max>1000000 || hp<0 || hp>max)return new Party(invalid);
            int slot=version==2?(int)item["slot"]:i+1;
            if(slot<1||slot>9999||Array.IndexOf(keys,slot)>=0)return new Party(invalid);
            keys[i]=slot;
            lines[i]=(version==2?"队员":"位置")+slot+"   "+hp+"/"+max+"   "+Phase((string)item["phase"]);
          }
          Array.Sort(keys,lines);
          string text=String.Join("\n",lines);
          if(status!="ok")return new Party("队伍信息不全 · 仅本机显示\n"+text);
          var result=new Party(text,text){seats=keys};
          object feature;
          if(version==2&&data.TryGetValue("perspective",out feature)&&feature is int&&(int)feature==1){
            result.SupportsSight=true;
            result.SupportsTrace=data.TryGetValue("turnTrace",out feature)&&feature is int&&(int)feature==1;
            result.SupportsGuide=data.TryGetValue("routeGuide",out feature)&&feature is int&&(int)feature==1;
            result.SupportsStep=result.SupportsGuide&&data.TryGetValue("stepWatch",out feature)&&feature is int&&(int)feature==1;
            result.SupportsHint=result.SupportsGuide&&data.TryGetValue("routeHint",out feature)&&feature is int&&(int)feature==1;
            result.SupportsDecision=result.SupportsGuide&&data.TryGetValue("trailChoice",out feature)&&feature is int&&(int)feature==1;
            result.SupportsWalk=result.SupportsDecision&&result.SupportsStep&&data.TryGetValue("walkLab",out feature)&&feature is int&&(int)feature==1;
            result.SupportsRoam=data.TryGetValue("roam",out feature)&&feature is int&&(int)feature==1;
            if(result.SupportsRoam&&data.TryGetValue("roamAck",out feature)&&feature is string&&
              System.Text.RegularExpressions.Regex.IsMatch((string)feature,@"\A[a-f0-9]{32}\z")){
              result.RoamAck=(string)feature;
              if(data.TryGetValue("rest",out feature)&&feature is string&&
                System.Text.RegularExpressions.Regex.IsMatch((string)feature,@"\A[0-9]{1,18}\z"))
                result.Rest=(string)feature;
            }
            foreach(Obj item in members){
              if((int)item["hp"]<=0)continue;
              if((string)item["phase"]=="free")result.exploring.Add((int)item["slot"]);
              if((string)item["phase"]=="active")result.acting.Add((int)item["slot"]);
            }
          }
          if(data.ContainsKey("session")&&data.ContainsKey("serial")&&data.ContainsKey("fighting")){
            result.Session=BattleLog.Plain((string)data["session"],64);
            result.Serial=(int)data["serial"];
            if(result.Session.Length==0||result.Session.Contains("/")||result.Serial<0)throw new InvalidDataException();
            result.Key=result.Session+"/"+result.Serial;
            result.Fighting=(bool)data["fighting"];
            if(result.Fighting&&result.Serial==0)throw new InvalidDataException();
          }
          return result;
        }
      }catch(FileNotFoundException){return Missing();}
      catch(DirectoryNotFoundException){return Missing();}
      catch(Exception){return new Party(invalid);}
    }
    static Party Missing(){return new Party("还没收到队伍状态。\n请启用 Campfire Observer，进入单人测试档。");}
  }
}
