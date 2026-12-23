using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Obj=System.Collections.Generic.Dictionary<string,object>;

namespace Campfire {
  // Explicit, offline comparison only. No scanning, copying or editing of mods,
  // profiles or load orders. Never infer that the game actually loaded this file.
  internal sealed class ObserverFiles {
    const string FileName="CampfireObserver.pak";
    readonly string source,installed,experiment;
    internal enum Result {Same,WalkLab,Different,Missing,NoReference,Unreadable}
    internal ObserverFiles(string desktopDirectory,string gameData){
      source=Path.Combine(desktopDirectory,"artifacts","V"+BuildInfo.Version,FileName);
      experiment=Path.Combine(Path.GetDirectoryName(source),"WalkLab",FileName);
      installed=Path.Combine(gameData,"Mods",FileName);
    }
    static byte[] ReadPackage(string file){
      try{
        if((File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException();
        using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read)){
          if(stream.Length<24||stream.Length>1024*1024)throw new InvalidDataException();
          var raw=new byte[(int)stream.Length];
          int offset=0;
          while(offset<raw.Length){
            int n=stream.Read(raw,offset,raw.Length-offset);
            if(n==0)throw new EndOfStreamException();
            offset+=n;
          }
          if(Encoding.ASCII.GetString(raw,0,4)!="LSPK")throw new InvalidDataException();
          return raw;
        }
      }catch(FileNotFoundException){return null;}
      catch(DirectoryNotFoundException){return null;}
    }
    static bool SameBytes(byte[] left,byte[] right){
      if(left==null||right==null||left.Length!=right.Length)return false;
      for(int i=0;i<left.Length;i++)if(left[i]!=right[i])return false;
      return true;
    }
    internal Result Compare(){
      try{
        var reference=ReadPackage(source);
        if(reference==null)return Result.NoReference;
        var actual=ReadPackage(installed);
        if(actual==null)return Result.Missing;
        if(SameBytes(reference,actual))return Result.Same;
        return SameBytes(ReadPackage(experiment),actual)?Result.WalkLab:Result.Different;
      }catch(IOException){return Result.Unreadable;}
      catch(UnauthorizedAccessException){return Result.Unreadable;}
      catch(InvalidDataException){return Result.Unreadable;}
      catch(System.Security.SecurityException){return Result.Unreadable;}
    }
  }

  internal sealed class SightResult {
    internal readonly SightRoster Roster;
    internal readonly SightFrame Frame;
    internal readonly bool Verified;
    internal readonly TurnProof Proof;
    internal readonly RouteProof Route;
    internal readonly TrailOptions Options;
    internal SightResult(TrailOptions options){Options=options;}
    internal SightResult(RouteProof route){Route=route;}
    internal SightResult(TurnProof proof){Proof=proof;}
    internal SightResult(SightRoster roster){Roster=roster;}
    internal SightResult(SightFrame frame){Frame=frame;}
    internal SightResult(){Verified=true;}
  }

  // Only listings, sampled views and manual observations. There are no
  // fields for raw UUIDs, coordinates, game commands or arbitrary paths.
  internal sealed class SightQuery {
    static readonly Regex RefFormat=new Regex(@"\A[a-f0-9]{24}\z");
    static readonly Regex SessionFormat=new Regex(@"\A[0-9]{1,24}-[0-9]{1,16}\z");
    static readonly Regex GuidText=new Regex(@"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-");
    const int MaxBytes=32768;
    static readonly Encoding Utf8=new UTF8Encoding(false,true);
    static readonly SemaphoreSlim gate=new SemaphoreSlim(1,1);
    readonly string session,scope,mode,lead,friend;
    readonly int serial;
    readonly SightFrame pinned;
    readonly TurnSurvey survey;
    readonly RouteGuide guide;
    readonly TrailOffer offer;
    internal readonly string Ticket=Guid.NewGuid().ToString("N");
    internal readonly string Key;
    bool Hint {get{return mode=="h"||mode=="q";}}
    bool Glance {get{return mode=="j"||mode=="q";}}
    internal SightQuery(Party state,SightBinding binding,TrailOffer visit,bool verify){
      if(visit==null||!visit.Matches(state,binding)||!SessionFormat.IsMatch(state.Session)||verify!=(visit.Options!=null))
        throw new Notice("旅伴、连接或出发时机已变，请重新看一眼。");
      offer=visit;scope=visit.Pair.Scope;lead=visit.Pair.Main.Ref;friend=visit.Pair.Other.Ref;
      Key=state.Key;session=state.Session;serial=state.Serial;mode=verify?"i":visit.Continuation?"f":"s";
    }
    internal SightQuery(Party state,SightBinding binding,RouteGuide trip,bool compare,bool hint,bool glance=false){
      if(trip==null||!trip.Matches(state,binding)||!SessionFormat.IsMatch(state.Session)
          ||(!compare&&(hint||glance))||(hint&&!state.SupportsHint)||compare!=(trip.Latest!=null)
          ||(trip.Decision&&compare&&!glance)||trip.Pilot&&hint)
        throw new Notice("原来的队员、连接或路标支持有变，已停止看路。");
      guide=trip;scope=trip.Pair.Scope;lead=trip.Pair.Main.Ref;friend=trip.Pair.Other.Ref;
      Key=state.Key;session=state.Session;serial=state.Serial;mode=trip.Mode(compare,hint,glance);
    }
    internal SightQuery(Party state,SightBinding binding,TurnSurvey watch){
      if(watch==null||!watch.Matches(state,binding)||!SessionFormat.IsMatch(state.Session))
        throw new Notice("队伍或选择有变，核对已停止。");
      survey=watch;scope=watch.Scope;lead=watch.Lead.Ref;friend=watch.Other.Ref;
      Key=state.Key;session=state.Session;serial=state.Serial;mode=watch.Other.IsAvatar?"w":"u";
    }
    internal SightQuery(Party state,SightBinding binding,SightFrame frame):this(state,binding,false){
      if(!binding.Matches(frame)||!frame.Current(state))throw new Notice("原来的角色已经无法核实，未发送。");
      pinned=frame;mode="k";
    }
    internal SightQuery(Party state,SightBinding binding,bool names,SightRoster roster=null,Avatar comparison=null){
      if(state==null||state.Key==null)throw new Notice("未连接完整队伍。可以先用本机演练。");
      if(!state.SupportsSight)throw new Notice("独立视角需要只读 Mod "+BuildInfo.SightMod+"。旧版仍可使用原有功能。");
      if(state.Fighting)throw new Notice("正在战斗，独立观察已暂停。");
      if(!SessionFormat.IsMatch(state.Session))throw new Notice("未能核对载入标记。请等队伍更新。");
      Key=state.Key;session=state.Session;serial=state.Serial;scope=binding.Scope;
      lead=binding.Lead;friend=binding.Friend;
      mode=!binding.Bound?"r":names?"n":"v";
      if(comparison!=null){
        if(binding.Bound||names||comparison.Host||comparison.IsAvatar||roster==null||roster.Demo
          ||!roster.Current(state)||scope!=roster.Scope||!roster.Others.Contains(comparison))
          throw new Notice("无法核对临时对照角色。请重新读取角色。");
        lead=roster.Main.Ref;friend=comparison.Ref;mode="t";
      }
    }
    internal bool Current(Party state,SightBinding binding){
      if(offer!=null)return offer.Matches(state,binding)&&state.Key==Key;
      if(guide!=null)return guide.Matches(state,binding)&&state.Key==Key&&(!Hint||state.SupportsHint);
      if(survey!=null)return survey.Matches(state,binding)&&state.Key==Key;
      return state!=null&&state.Key==Key&&state.SupportsSight&&!state.Fighting&&scope==binding.Scope
        &&(pinned==null||pinned.Current(state))
        &&(mode=="t"?!binding.Bound:lead==binding.Lead&&friend==binding.Friend);
    }
    internal string Marker(long epoch){
      return String.Join(":",epoch.ToString(CultureInfo.InvariantCulture),Ticket,session,
        serial.ToString(CultureInfo.InvariantCulture),scope,mode,lead??"0",friend??"0")
        +(offer!=null?":"+offer.Run:guide!=null?":"+guide.Run:survey==null?"":":"+survey.Run)
        +(guide!=null&&guide.WatchStep&&"phjq".Contains(mode)?(guide.Probe?":4":guide.Pilot?":3":":2"):"");
    }
    static void Require(bool valid){if(!valid)throw new InvalidDataException();}
    static void Fields(Obj row,params string[] allowed){
      Require(row!=null);
      foreach(string k in row.Keys)Require(Array.IndexOf(allowed,k)>=0);
    }
    static string Reference(Obj row){
      string id=row["ref"] as string;
      Require(id!=null&&RefFormat.IsMatch(id));
      return id;
    }
    static string Label(Obj row,bool permitted){
      if(!row.ContainsKey("label"))return null;
      Require(permitted);
      string name=row["label"] as string;
      Require(!String.IsNullOrWhiteSpace(name)&&name==BattleLog.Plain(name,180)&&!GuidText.IsMatch(name));
      return name;
    }
    static Avatar ReadAvatar(Obj row,Party state,bool list){
      if(list)Fields(row,"slot","host","ref","selected","label","avatar");
      else Fields(row,"slot","host","ref","avatar");
      int slot=(int)row["slot"];
      bool host=(bool)row["host"],avatar=(bool)row["avatar"];
      Require(state.HasSeat(slot)&&(!host||avatar));
      return new Avatar(Reference(row),slot,host,Label(row,list),list&&(bool)row["selected"],avatar);
    }
    SightRoster ReadRoster(Obj data,Party state){
      Fields(data,"version","ticket","session","serial","status","mode","members");
      var members=(object[])data["members"];
      Require(members!=null&&members.Length>=1&&members.Length<=16);
      var refs=new HashSet<string>();
      var seats=new HashSet<int>();
      var others=new List<Avatar>();
      Avatar main=null;
      foreach(Obj row in members){
        var person=ReadAvatar(row,state,true);
        Require(refs.Add(person.Ref)&&seats.Add(person.Slot));
        if(person.Host){Require(main==null);main=person;}
        else others.Add(person);
      }
      Require(main!=null);
      others.Sort((a,b)=>a.IsAvatar==b.IsAvatar?a.Slot.CompareTo(b.Slot):a.IsAvatar?-1:1);
      return new SightRoster(Key,scope,main,others);
    }
    FieldOfView ReadSide(Obj row){
      Fields(row,"count","partial","seen");
      int n=(int)row["count"];
      Require(n>=0&&n<=12&&row.ContainsKey("seen")==(n!=0));
      var list=n==0?new object[0]:(object[])row["seen"];
      Require(list!=null&&list.Length==n);
      var people=new List<Sighting>();
      var refs=new HashSet<string>();
      int previous=-1;
      foreach(Obj item in list){
        Fields(item,"ref","dm","label");
        string key=Reference(item);
        int distance=(int)item["dm"];
        Require(key!=lead&&key!=friend&&refs.Add(key)&&distance>=0&&distance<=120&&distance>=previous);
        previous=distance;
        people.Add(new Sighting(key,distance,Label(item,mode=="n")));
      }
      return new FieldOfView(people,(bool)row["partial"]);
    }
    SightFrame ReadFrame(Obj data,Party state){
      Fields(data,"version","ticket","session","serial","status","mode","main","other","linked","sameRegion","gap","mutual","mine","theirs");
      var main=ReadAvatar((Obj)data["main"],state,false);
      var other=ReadAvatar((Obj)data["other"],state,false);
      Require(main.Host&&!other.Host&&main.Ref==lead&&other.Ref==friend&&main.Slot!=other.Slot);
      Require(other.IsAvatar==(mode!="t"));
      Require(state.Exploring(main.Slot)&&state.Exploring(other.Slot));
      bool same=(bool)data["sameRegion"];
      Require(same==data.ContainsKey("gap"));
      int? gap=null;
      if(same){gap=(int)data["gap"];Require(gap>=0&&gap<=10000000);}
      bool mutual=(bool)data["mutual"];
      Require(!mutual||(same&&gap<=30));
      var mine=ReadSide((Obj)data["mine"]);
      var theirs=ReadSide((Obj)data["theirs"]);
      foreach(var a in mine.People)foreach(var b in theirs.People){
        if(a.Ref==b.Ref)Require(same&&a.Label==b.Label);
      }
      return new SightFrame(Key,scope,main,other,(bool)data["linked"],gap,mine,theirs,false,mutual);
    }
    static Obj Parse(string raw){
      if(String.IsNullOrEmpty(raw)||raw.Length>MaxBytes||Utf8.GetByteCount(raw)>MaxBytes)throw new InvalidDataException();
      return (Obj)new JavaScriptSerializer{MaxJsonLength=MaxBytes,RecursionLimit=8}.DeserializeObject(raw);
    }
    internal SightResult Decode(string raw,Party current){return Decode(Parse(raw),current);}
    SightResult Decode(Obj data,Party current){
      if(!Owns(data))return null;
      Require((int)data["version"]==1&&(string)data["mode"]==mode&&(string)data["session"]==session
        &&(int)data["serial"]==serial);
      if(current==null||!current.SupportsSight||current.Key!=Key||(survey==null?current.Fighting:!current.SupportsTrace))
        throw new Notice("队伍或战斗状态已变，已丢弃旧视角。");
      switch((string)data["status"]){
        case "route":{
          var pair=offer!=null?offer.Pair:guide==null?null:guide.Pair;
          Require(pair!=null&&current.SupportsGuide&&(!Hint||current.SupportsHint)&&pair.Current(current));
          if(offer!=null||guide.Decision)Require(current.SupportsDecision);
          Fields(data,"version","ticket","session","serial","status","mode","main","other","evidence");
          var main=ReadAvatar((Obj)data["main"],current,false);
          var other=ReadAvatar((Obj)data["other"],current,false);
          Require(main.Host&&main.Ref==lead&&main.Slot==pair.Main.Slot&&!other.Host&&other.Ref==friend
            &&other.Slot==pair.Other.Slot&&other.IsAvatar==pair.Other.IsAvatar);
          if(offer!=null)return new SightResult(new TrailOptions((Obj)data["evidence"]));
          Require(guide.WatchStep==current.SupportsStep&&(!guide.Pilot||current.SupportsWalk));
          var route=new RouteProof((Obj)data["evidence"],guide.Toward,guide.Latest,Glance,guide.WatchStep);
          Require(!guide.Decision||!route.Linked);
          return new SightResult(route);
        }
        case "region":throw new Notice("两位队员不在同一区域，已停止看路。");
        case "trace":{
          Require(survey!=null);
          Fields(data,"version","ticket","session","serial","status","mode","main","other","evidence");
          var main=ReadAvatar((Obj)data["main"],current,false);
          var other=ReadAvatar((Obj)data["other"],current,false);
          Require(main.Host&&main.Ref==lead&&main.Slot==survey.Lead.Slot&&!other.Host&&other.Ref==friend
            &&other.Slot==survey.Other.Slot&&other.IsAvatar==survey.Other.IsAvatar);
          return new SightResult(TurnProof.Read((Obj)data["evidence"],current,other.Slot,survey.DuringBattle(current)));
        }
        case "roster":Require(mode=="r");return new SightResult(ReadRoster(data,current));
        case "view":Require(mode=="v"||mode=="n"||mode=="t");return new SightResult(ReadFrame(data,current));
        case "verified":{
          Require(mode=="k"&&pinned!=null&&pinned.Current(current));
          Fields(data,"version","ticket","session","serial","status","mode","main","other");
          var main=ReadAvatar((Obj)data["main"],current,false);
          var other=ReadAvatar((Obj)data["other"],current,false);
          Require(main.Host&&main.Ref==lead&&main.Slot==pinned.Main.Slot&&!other.Host&&other.Ref==friend
            &&other.Slot==pinned.Other.Slot&&other.IsAvatar);
          return new SightResult();
        }
        case "host":throw new Notice("未认出房主角色，暂不观察。");
        case "users":throw new Notice("独立视角仅用于单人游戏。检测到的玩家数不符合条件。");
        case "busy":throw new Notice("战斗、对话、回合制、倒地或场景切换中，已暂停观察。");
        case "avatars":throw new Notice("无法核实玩家角色名单，请等场景加载完毕。");
        case "unbound":throw new Notice("没有同时认出原来的两位角色。已停止，未改选其他成员。");
        case "ambiguous":throw new Notice("身份标记重复，已停止观察。请清除选择后再核对。");
        case "group":throw new Notice("已核对到角色，但暂时读不到跟随分组。请回到自由探索后刷新。");
        case "position":throw new Notice("已核对到角色，但位置或距离暂不可用。请等场景加载完毕。");
        case "spatial":throw new Notice("角色和分组核对成功，但附近角色查询不可用。请检查 BG3SE 版本。");
        case "changed":case "incomplete":throw new Notice("当前队伍已改变或信息不完整。请重新核对。");
        case "unavailable":throw new Notice("游戏暂时不能核对身份、分组或视野。观察已停止。");
        default:throw new InvalidDataException();
      }
    }
    static string ReadSmall(string file,int limit){
      using(var f=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read)){
        if(f.Length==0)throw new EndOfStreamException();
        if(f.Length>limit)throw new InvalidDataException();
        var buf=new byte[(int)f.Length];int n=0;
        while(n<buf.Length){
          int count=f.Read(buf,n,buf.Length-n);
          if(count==0)throw new EndOfStreamException();
          n+=count;
        }
        return Utf8.GetString(buf);
      }
    }
    static void RemoveMine(string file,string expected,int limit){
      // Script Extender may briefly have the marker open without delete
      // sharing. Recheck the complete request on every attempt. An expired
      // marker cannot renew the independent native motion permission.
      for(int attempt=0;attempt<5;attempt++){
        try{
          if(File.Exists(file)&&ReadSmall(file,limit)==expected)File.Delete(file);
          return;
        }catch(IOException){
          if(attempt==4)return;
          Thread.Sleep(2);
        }catch(Exception){return;}
      }
    }
    bool Owns(Obj data){return data!=null&&data.ContainsKey("ticket")&&data["ticket"] as string==Ticket;}
    void RemoveReceipt(string file){
      try{
        if(!File.Exists(file))return;
        string raw=ReadSmall(file,MaxBytes);
        if(Owns(Parse(raw)))RemoveMine(file,raw,MaxBytes);
      }catch(Exception){}
    }
    internal async Task<SightResult> Capture(string statePath,SightBinding binding,CancellationToken stop){
      await gate.WaitAsync(stop);
      try{
        stop.ThrowIfCancellationRequested();
        if(!Current(Party.Read(statePath),binding))throw new Notice("当前载入或选择已变。请重新核对。");
        string folder=Path.GetDirectoryName(Path.GetFullPath(statePath));
        string request=Path.Combine(folder,"read-sight.txt"),reply=Path.Combine(folder,"sight.json");
        string marker=Marker(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        var wait=Stopwatch.StartNew();
        try{
          File.WriteAllText(request,marker,Utf8);
          while(wait.ElapsedMilliseconds<6000){
            await Task.Delay(125,stop);
            stop.ThrowIfCancellationRequested();
            var current=Party.Read(statePath);
            if(!Current(current,binding))throw new Notice("观察期间连接或载入有变，未采用旧数据。");
            if(!File.Exists(reply))continue;
            // A writer may still be replacing a previous response. Never remove
            // a reply unless a complete envelope identifies this request.
            Obj data;
            try{data=Parse(ReadSmall(reply,MaxBytes));}
            catch(IOException){continue;}
            catch(InvalidDataException){continue;}
            catch(InvalidCastException){continue;}
            catch(ArgumentException){continue;}
            catch(InvalidOperationException){continue;}
            if(wait.ElapsedMilliseconds>=6000)break;
            if(!Owns(data))continue;
            try{return Decode(data,current);}
            catch(Notice){throw;}
            catch(Exception){throw new Notice("视角回执格式异常，未显示内容。");}
          }
          var version=offer!=null||(guide!=null&&guide.Decision)?BuildInfo.DecisionMod:
            guide!=null?BuildInfo.GuideMod:survey==null?BuildInfo.SightMod:BuildInfo.TraceMod;
          throw new Notice("未收到本次观察。请确认游戏在运行，且已安装只读 Mod "+version+" 或更新版本。");
        }finally{RemoveMine(request,marker,224);RemoveReceipt(reply);}
      }catch(OperationCanceledException){throw;}
      catch(Notice){throw;}
      catch(Exception){throw new Notice("无法读取本机视角。请检查连接和文件权限。");}
      finally{gate.Release();}
    }
  }
}
