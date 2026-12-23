using System;

namespace Campfire {
  // A style never grants consent. Both profiles use the same per-run clocks and ledgers.
  internal sealed class Companionship {
    internal static readonly Companionship Quiet=new Companionship("轻声陪伴",15,600,3,8,6,3);
    internal static readonly Companionship Chatty=new Companionship("结伴畅聊",5,60,12,4,18,5);
    internal readonly string Name;
    internal readonly int Reserve,Pause,Asides,Interval,Decisions,Legs;
    internal bool Lively {get{return this==Chatty;}}
    Companionship(string name,int reserve,int pause,int asides,int interval,int decisions,int legs){
      Name=name;Reserve=reserve;Pause=pause;Asides=asides;Interval=interval;Decisions=decisions;Legs=legs;
    }
    internal string JourneyLimit {
      get{return "每小时最多 "+Decisions+" 次，间隔至少 "+Interval+" 秒，预留 "+Reserve+"% 额度。";}
    }
    internal string Topic(int index){
      var choices=Lively?Invitations:Brief;
      return choices[index%choices.Length];
    }
    static readonly string[] Brief={
      "陪我歇一小会儿吧。","要是让你来选，咱们今天去哪儿？","说句只有我们俩能听见的悄悄话吧。"
    };
    static readonly string[] Invitations={
      "要是今天让你带路，你最想带我去干什么？也说说你的理由。",
      "咱们定个只有彼此听得懂的暗号吧。要是我打算开溜，你觉得该怎么说？",
      "来，轮流讲一件自己舍不得丢的小东西。你先。",
      "假如我们俩开间小酒馆，你想给它取什么名字？我来想招牌菜。",
      "这趟冒险里，你希望我什么时候跟紧你，什么时候放你自己去逛？"
    };
    internal string LocalAnswer(string message,int index){
      if(!Lively||message.Contains("长休")||message.Contains("晚安"))return Local.Reply(message,index);
      if(message.Contains("特地回来告诉我"))return "危险得第一个告诉你。可要是发现一块刚好能坐两个人、能看到晚霞的石头，我也会跑回来找你。";
      if(message.Contains("在哪儿会合"))return "挑个离岔路最近、咱俩都认得的地方。要是你先到，就吹两声口哨，我会回你一声。";
      if(message.Contains("路上找点什么"))return "我想找个能把回声送很远的山谷。这样咱俩就算分开走，我也能隔着半座山叫你。";
      if(message.Contains("怎么叫住我"))return "我会喊，慢一点，给我留个并肩走的位置。你要还不停，我就只好使出绝招了。喵。";
      if(message.Contains("暗号"))return "就说「汤要凉了」。\n要是我回你「锅也带上」，咱们就一起跑。你说谁拿锅？";
      if(message.Contains("舍不得"))return "我会留一枚缺了口的铜币。每次拿不定主意，就把它抛起来。落地前那一瞬，我总能知道自己盼的是哪一面。";
      if(message.Contains("酒馆"))return "叫「最后一盏灯」吧。走夜路的人瞧见这名字，心里会松一口气。你的招牌菜想好了吗？";
      if(message.Contains("猫")||message.Contains("喵"))return "喵。你也学一声，我想听听。\n要是不像，咱们就对外宣称这是一种古老的精灵语。";
      if(message.Contains("路")||message.Contains("去哪")||message.Contains("跟紧"))return "我想挑一条能听见水声的小路，自己先走一段。要是找到了适合歇脚的地方，我会回来叫你。你想一起找吗？";
      if(message.Contains("累")||message.Contains("忙"))return "那我陪你安静坐会儿。今天就算只走到篝火边，也算咱们一起走了一程。";
      if(message.Contains("在吗")||message.Contains("你好"))return "在呢。我刚想问你，假如今晚能暂时把拯救世界的事放一放，你想做什么？我想去钓鱼。";
      return index%2==0?"我想听你细讲。尤其是你拿不定主意的那一段，我大概会选个和你不一样的办法。":
        "嗯，我有点好奇。要是换成咱们刚认识那会儿，你也会这么说吗？";
    }
  }
}
