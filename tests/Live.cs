using System;
using System.Diagnostics;
using System.Threading.Tasks;

namespace Campfire {
  // Explicit opt-in only. Do not read a player's journal, start the microphone or print chat text.
  class Live {
    static async Task Run(){
      string clue="晚星"+Guid.NewGuid().ToString("N").Substring(0,6);
      string step="preflight";
      using(var cat=new Astra()){
        try {
          await cat.Check();
          await cat.Budget();
          Console.WriteLine("ChatGPT / {0} ready, before: {1}",Astra.Model,cat.Remaining);
          string[] prompt={"收到今晚的暗号了吗？只回答“收到”，暂时不要说出暗号。",
                           "刚才约定的完整暗号是什么？只说暗号。"};
          bool ok=true;
          for(int i=0;i<prompt.Length;i++){
            step="turn "+(i+1);
            var watch=Stopwatch.StartNew();
            string answer=await cat.Reply(prompt[i],i==0?"今晚的暗号为 "+clue+"。":"");
            watch.Stop();
            bool pass=i==0 ? answer.Contains("收到")&&!answer.Contains(clue) :
                answer.IndexOf(clue,StringComparison.OrdinalIgnoreCase)>=0;
            Console.WriteLine("{0}: {1}, {2} ms, {3} chars",step,pass?"PASS":"MISMATCH",watch.ElapsedMilliseconds,answer.Length);
            Console.WriteLine(cat.Usage??"Usage not reported");
            ok &= pass;
          }
          step="postflight";
          await cat.Budget();
          Console.WriteLine("After: "+cat.Remaining);
          if(!ok || cat.Turns!=2) throw new Notice("两轮输出未通过暗号检查。");
        } catch(Exception) {
          Console.Error.WriteLine("Stopped at "+step+". Completed turns: "+cat.Turns);
          throw;
        }
      }
    }
    static int Main(){
      try {Run().GetAwaiter().GetResult();return 0;}
      catch(Notice e){ Console.Error.WriteLine(e.Message);return 1; }
      catch(Exception e){Console.Error.WriteLine(e.GetType().Name);return 1;}
    }
  }
}
