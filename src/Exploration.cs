using System;
using System.Text.RegularExpressions;

namespace Campfire {
  // Persist only a signed index. Positive means success, negative means failure.
  // These indices are part of the on-disk format. Append new skills at the end.
  internal sealed class Exploration {
    static readonly string[] Skills={"察觉","调查","洞悉","奥秘","历史","宗教","自然","求生","驯兽","医药","游说","欺瞒","威吓","表演","说服","生存","驯服动物"};
    static readonly Regex Line=new Regex(
      @"\A(?<actor>[\p{L}\p{N}_·'-]{1,48}?)(?:(?:(?<pass>成功通过了?)|(?<fail>未能通过|未通过))(?:一次)?(?<skill>"
      +String.Join("|",Skills)+@")检定|(?:的|在)?(?<skill>"+String.Join("|",Skills)
      +@")检定(?:中)?(?<result>成功|失败))[。！!]?\z",RegexOptions.CultureInvariant);
    static readonly string[] Ambiguous={"检定","未","不","没有","成功","失败","通过","如果","可能","假如","希望","猜","听说","以为","是否","或许","避免"};
    internal readonly int Code;
    internal readonly DateTime Seen;
    readonly int ordinal;
    Exploration(int code,DateTime seen,int index){Code=code;Seen=seen;ordinal=index;}
    internal string Stamp {get{return Seen.ToLocalTime().ToString("HH:mm:ss")+"  ·  第 "+ordinal+" 行";}}
    internal static bool Valid(int code){return code!=0&&code>=-Skills.Length&&code<=Skills.Length;}
    internal static string Label(int code){
      if(!Valid(code))throw new System.IO.InvalidDataException();
      return Skills[Math.Abs(code)-1]+"检定"+(code>0?"成功":"失败");
    }
    internal static string Evidence(int code){
      return "游戏日志识别（待核对） · "+Label(code)+"。未确认参与者、选择或后果。";
    }
    internal static Exploration Parse(string line,DateTime seen,int index=1){
      if(String.IsNullOrWhiteSpace(line)||line.Length>100)return null;
      string text=line.Replace(" ","").Replace("　","");
      var m=Line.Match(text);
      if(!m.Success)return null;
      string actor=m.Groups["actor"].Value;
      foreach(string token in Ambiguous)
        if(actor.Contains(token))return null;
      int skill=Array.IndexOf(Skills,m.Groups["skill"].Value)+1;
      return new Exploration(m.Groups["pass"].Success||m.Groups["result"].Value=="成功"?skill:-skill,seen,index);
    }
  }
}
