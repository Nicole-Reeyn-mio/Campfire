using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Obj=System.Collections.Generic.Dictionary<string,object>;

namespace Campfire {
  internal enum TrailIntent { Wait,Approach,Depart,Share }

  // The complete set of facts a decision can reference. Do not generalise
  // this into a JSON or text pass-through from the game.
  internal sealed class TrailOptions {
    internal readonly int Band,Close,Mid,Far;
    internal readonly bool Approach,Depart;
    internal TrailOptions(Obj data){
      if(data==null)throw new InvalidDataException();
      var phase=(string)data["phase"];
      var problem=RouteProof.Problem(phase);
      if(problem!=null&&data.Count==1)throw new Notice(problem);
      if(phase!="options"||data.Count!=7)throw new InvalidDataException();
      Band=(int)data["band"];Close=(int)data["close"];Mid=(int)data["mid"];Far=(int)data["far"];
      Approach=(bool)data["approach"];Depart=(bool)data["depart"];
      if(Band<1||Band>3||Close<0||Mid<0||Far<0||(long)Close+Mid+Far>12||
        (!Approach&&!Depart)||(Band==1&&Approach))throw new InvalidDataException();
    }
    internal bool Same(TrailOptions next){
      return next!=null&&Band==next.Band&&Close==next.Close&&Mid==next.Mid&&Far==next.Far&&
        Approach==next.Approach&&Depart==next.Depart;
    }
    internal bool Allows(TrailIntent choice){
      return choice==TrailIntent.Wait||(choice==TrailIntent.Approach&&Approach)||(choice==TrailIntent.Depart&&Depart);
    }
    internal string Gap {get{return Band==1?"3 米以内":Band==2?"3 到 8 米":"8 到 12 米";}}
    internal string Choices {get{return "等候"+(Approach?"、靠近":"")+(Depart?"、探路":"");}}
    internal string People {get{return "3 米内 "+Close+" 位，3 到 8 米 "+Mid+" 位，8 到 12 米 "+Far+" 位";}}
    internal static TrailOptions Scene(int distance,int people){
      return new TrailOptions(new Obj{{"phase","options"},{"band",distance<=3?1:distance<=8?2:3},
        {"close",0},{"mid",people},{"far",0},{"approach",distance>3},{"depart",distance<=9}});
    }
  }

  // An offer is an expiring, single-leg observation. Only the game knows
  // identities of bystanders and actual destinations. A second sample with
  // the same ticket scope and run must still agree just before turn/start.
  internal sealed class TrailOffer {
    internal readonly SightFrame Pair;
    internal readonly string Run=Guid.NewGuid().ToString("N");
    internal readonly bool Continuation;
    internal TrailOptions Options {get;private set;}
    internal TrailOffer(SightFrame frame,Party current,SightBinding binding,bool continuation=false){
      if(frame==null||frame.Demo||frame.Trial||!frame.Main.IsAvatar||!frame.Main.Host||frame.Other.Host||
          frame.Main.Slot==frame.Other.Slot||frame.Main.Ref==frame.Other.Ref||!binding.Matches(frame))
        throw new Notice("这一步只供已确认的第二位玩家角色使用。");
      if(current==null||!current.SupportsDecision)
        throw new Notice("旅伴做决定需要只读 Mod "+BuildInfo.DecisionMod+" 或更新版本。");
      Pair=frame.SeatsOnly();Continuation=continuation;
      if(!Matches(current,binding))throw new Notice("连接或角色已变，请重新读取视角。");
    }
    internal bool Matches(Party current,SightBinding binding){
      return Pair.Current(current)&&current.SupportsDecision&&binding.Matches(Pair);
    }
    internal bool Permits(bool toward){return Options!=null&&(toward?Options.Approach:Options.Depart);}
    internal async Task Read(string path,SightBinding binding,CancellationToken stop){
      var query=new SightQuery(Party.Read(path),binding,this,Options!=null);
      var result=await query.Capture(path,binding,stop);
      stop.ThrowIfCancellationRequested();
      Accept(result.Options);
    }
    internal void Accept(TrailOptions next){
      if(next==null||(Options!=null&&!Options.Same(next)))throw new Notice("旅伴看到的情况或可选方向变了。这趟先停下。");
      Options=next;
    }
  }

  // No game frame, journal, chat messages, names, text from the previous
  // reply, or arbitrary player text can cross this interface.
  internal sealed class TrailQuestion {
    internal const string Instructions="你是篝火边的旅伴 Astra。你有自己的好奇心和分寸，可以分头走、等一等或回到同伴身边。"+
      "仅从本次给出的自身视野和上一段结果决定下一步。人数不代表身份、态度或危险。探路是沿两人连线向外走一小段，靠近是向同伴走一小段。"+
      "若可选分享，可以停下说一句刚才看见别人的事。只谈当时所见，不猜测对方身份、位置和去向。"+
      "别编造剧情、人物或见闻，不假装已经行动。每次只选一个可选打算。仅输出一行，格式为选项、半角竖线、第一人称的简短中文打算。"+
      "打算用二至四十二个汉字和中文标点，不要编号、引号、换行、英文或数字。禁止使用工具和执行命令。";
    internal readonly TrailOptions Options;
    internal readonly bool Synthetic;
    internal readonly int Number,Added,Discovery;
    internal readonly Companionship Style;
    internal bool CanShare {get{return Discovery>0&&Options.Band==1;}}
    internal string Choices {get{return Options.Choices+(CanShare?"、分享":"");}}
    internal readonly TrailIntent Previous;
    internal TrailQuestion(TrailOptions options,bool synthetic,int number,TrailIntent previous,int added,int earlier=0,Companionship style=null){
      Style=style??Companionship.Quiet;
      if(options==null||number<1||number>Style.Legs||added<0||added>12||earlier<0||earlier>12||(number<3&&earlier!=0)||
          (number==1?(previous!=TrailIntent.Wait||added!=0):previous!=TrailIntent.Approach&&previous!=TrailIntent.Depart))
        throw new InvalidDataException();
      Options=options;Synthetic=synthetic;Number=number;Previous=previous;Added=added;
      // Do not sum counts across legs. They can refer to the same people.
      Discovery=added>0?added:earlier;
    }
    internal string Event {
      get{
        if(Number==1)return "刚准备出发";
        return "上一段打算"+TrailDecision.Label(Previous)+"，已在建议点附近停稳。"+(Added==0?
          "与出发时相比没有新面孔":"停下时看见 "+Added+" 位在起点没看见的角色");
      }
    }
    internal string Text {
      get{
        return (Synthetic?"虚构的本机演练，不记作真实经历。":"游戏中旅伴自己的匿名观察。")+"\n"+
          Event+"。与同伴相距 "+Options.Gap+"，未同组跟随。\n视野内的队外角色，"+Options.People+"。\n"+
          (CanShare&&Added==0?"更早一段停稳时比起点新看见 "+Discovery+" 位角色。\n":"")+
          (Style.Lively?"结伴畅聊，第 "+Number+" 次决定。打算里可以说说自己的理由。":"")+
          "这次可选 "+Choices+"。请按「选项|一句打算」的格式回答。";
      }
    }
    internal string Local {
      get{
        return (Synthetic?"这是虚构的林间小路。你在原地等，旅伴自己决定往哪儿走。":"这次只看旅伴自己的匿名观察。由你选中这位角色，在游戏里走。")+"\n"+
          "你们已经分组。"+(Options.Close+Options.Mid+Options.Far==0?"旅伴在附近没看见其他人。":"旅伴目前看见的队外角色，"+Options.People+"。")+"\n"+
          (Synthetic?"本机每次试走两米，停稳后再看看周围有什么变化。":"先等落脚点复核，再走一小段。停稳后会核对周围有什么变化。")+"\n"+
          "如果旅伴选择等候，或途中发现危险，这一趟就到此结束。";
      }
    }
  }

  internal sealed class TrailDecision {
    static readonly Regex format=new Regex(@"\A(等候|靠近|探路|分享)[|｜]([\u3400-\u9fff，。！？、…～]{2,42})\z");
    internal readonly TrailIntent Intent;
    internal readonly string Line;
    TrailDecision(TrailIntent intent,string line){Intent=intent;Line=line;}
    internal static string Label(TrailIntent intent){
      switch(intent){
        case TrailIntent.Approach:return "靠近";
        case TrailIntent.Depart:return "探路";
        case TrailIntent.Wait:return "等候";
        case TrailIntent.Share:return "分享";
        default:throw new InvalidDataException();
      }
    }
    internal static TrailDecision Parse(TrailQuestion question,string answer){
      var match=format.Match(answer!=null&&answer.Length<=46?answer:"");
      if(!match.Success||!Regex.IsMatch(match.Groups[2].Value,@"[\u3400-\u9fff]"))
        throw new Notice("没认出唯一的旅伴打算，先停下，不重新请求。");
      var word=match.Groups[1].Value;
      var intent=word=="等候"?TrailIntent.Wait:word=="靠近"?TrailIntent.Approach:word=="探路"?TrailIntent.Depart:TrailIntent.Share;
      if(intent==TrailIntent.Share?!question.CanShare:!question.Options.Allows(intent))
        throw new Notice("这次打算不在可选范围内，已停下。");
      return new TrailDecision(intent,match.Groups[2].Value);
    }
    internal static TrailDecision Rehearse(TrailQuestion question,bool pause){
      if(!pause&&question.CanShare)return new TrailDecision(TrailIntent.Share,"我刚才停下来时才发现，那边还有人。");
      if(!pause&&question.Style.Lively&&question.Number<question.Style.Legs){
        if(question.Number==2&&question.Options.Depart)
          return new TrailDecision(TrailIntent.Depart,"我还想往前瞧一小段，再回去找你。");
        if(question.Previous==TrailIntent.Approach&&question.Options.Approach)
          return new TrailDecision(TrailIntent.Approach,"我想走近些，省得咱们隔着老远喊话。");
      }
      if(pause||question.Number>=question.Style.Legs||question.Previous==TrailIntent.Approach)
        return new TrailDecision(TrailIntent.Wait,"我就在这儿等你一会儿。");
      if(question.Number==1&&question.Options.Depart)
        return new TrailDecision(TrailIntent.Depart,"我想再往外瞧瞧，咱们先分开几步。");
      if(question.Options.Approach)return new TrailDecision(TrailIntent.Approach,
        question.Added>0?"我想回你那边，把刚才看见的说给你听。":"我想先往你那边靠一靠。");
      return new TrailDecision(TrailIntent.Wait,"我先等等，看你怎么走。");
    }
  }
}
