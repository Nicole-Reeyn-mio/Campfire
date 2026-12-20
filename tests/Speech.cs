using System;
using System.IO;
using System.Speech.Synthesis;
using System.Speech.AudioFormat;
using System.Speech.Recognition;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Diagnostics;
namespace Campfire {
  class SpeechTest {
    static string Normalize(string s){return Regex.Replace(s,@"[\p{P}\s]","");}
    static string Local(string exe,MemoryStream audio){
      var spec=new ProcessStartInfo(exe,"--wav"){WorkingDirectory=Path.GetDirectoryName(exe),
        UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,
        StandardOutputEncoding=Encoding.UTF8};
      using(var p=Process.Start(spec)){
        audio.Position=0; audio.CopyTo(p.StandardInput.BaseStream);p.StandardInput.Close();
        if(!p.WaitForExit(10000)){p.Kill();throw new Exception("Decoder timeout");}
        if(p.ExitCode!=0)throw new Exception("Decoder failed");
        string msg;
        while((msg=p.StandardOutput.ReadLine())!=null)if(msg.StartsWith("TEXT "))return msg.Substring(5);
        throw new Exception("Decoder protocol");
      }
    }
    [STAThread] public static int Main(string[] args){
      bool compare=args.Length==1;
      string[] cases=compare?new[]{"你好","我们走吧","我们一起去冒险吧","我们回营地休息吧","你先别动那扇门","我去左边，你帮我望风","等一下，我的法术位用完了","我们绕到后面偷袭","你看到远处的敌人了吗","前面好像有一个陷阱","博德之门","阿斯代伦","影心的治疗术","我们去找明萨拉吧"}:new[]{"你好","我们走吧","我们一起去冒险吧","我们回营地休息吧"};
      using(var ear=Listen.Create())
      using(var speaker=new SpeechSynthesizer()){
        speaker.SelectVoiceByHints(VoiceGender.NotSet,VoiceAge.NotSet,0,CultureInfo.GetCultureInfo("zh-CN"));
        Console.WriteLine("Recognizer: "+ear.RecognizerInfo.Culture+"  Voice: "+speaker.Voice.Name);
        int total=0,local=0;
        long elapsed=0;
        foreach(string s in cases){
          using(var audio=new MemoryStream()) {
            speaker.SetOutputToWaveStream(audio);
            speaker.Speak(s);speaker.SetOutputToNull();
            audio.Position=0;
            ear.SetInputToWaveStream(audio);
            var t=ear.Recognize(TimeSpan.FromSeconds(5));
            string heard=t==null?"(empty)":t.Text;
            string report=s+" -> "+heard;
            if(Normalize(heard)==Normalize(s))total++;
            ear.SetInputToNull();
            if(compare){
              var sw=Stopwatch.StartNew();
              string value=Local(args[0],audio);
              elapsed+=sw.ElapsedMilliseconds;
              if(Normalize(value)==Normalize(s))local++;
              report+=" | "+value+" ("+sw.ElapsedMilliseconds+" ms)";
            }
            Console.WriteLine(report);
          }
        }
        Console.WriteLine("Windows matches without punctuation: "+total+"/"+cases.Length);
        if(compare) Console.WriteLine("SenseVoice: "+local+"/"+cases.Length+", mean "+elapsed/cases.Length+" ms");
        return total>0?0:1;
      }
    }
  }
}
