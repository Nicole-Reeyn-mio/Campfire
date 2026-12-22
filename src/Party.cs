using System;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using Obj = System.Collections.Generic.Dictionary<string,object>;

namespace Campfire {
  // The only text allowed out is rendered here from numbers and a closed set of phases.
  sealed class Party {
    internal static readonly string FileName=Path.Combine(
      Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
      @"Larian Studios\Baldur's Gate 3\Script Extender\Campfire\state.json");
    const int Limit=8192;
    internal readonly string Display,Summary;
    internal string Session,Key;
    internal bool Fighting;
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
    internal static Party Read(string path){
      const string invalid="状态暂不可用 · 请等下一次更新。";
      if(!File.Exists(path))return new Party("还没收到队伍状态。\n请启用 Campfire Observer，进入单人测试档。");
      try{
        using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)){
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
          var result=new Party(text,text);
          if(data.ContainsKey("session")&&data.ContainsKey("serial")&&data.ContainsKey("fighting")){
            result.Session=BattleLog.Plain((string)data["session"],64);
            result.Key=result.Session+"/"+(int)data["serial"];
            result.Fighting=(bool)data["fighting"];
          }
          return result;
        }
      }catch(Exception){return new Party(invalid);}
    }
  }
}
