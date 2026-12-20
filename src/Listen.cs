using System;
using System.Globalization;
using System.Speech.Recognition;
using System.Windows.Threading;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace Campfire {
  // No wake-word service. Capture exactly one utterance, then release the device.
  internal sealed class Listen : IDisposable {
    SpeechRecognitionEngine speech;
    readonly Dispatcher dispatcher;
    readonly DispatcherTimer deadline;
    Process worker;
    static readonly string Extension=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"runtime","speech");
    static readonly string Exe=Path.Combine(Extension,"CampfireSpeech.exe");
    internal static bool Installed{
      get {
        foreach(var file in new[]{"CampfireSpeech.exe","sherpa-onnx.dll","sherpa-onnx-c-api.dll","onnxruntime.dll","NAudio.dll","model.int8.onnx","tokens.txt"})
          if(!File.Exists(Path.Combine(Extension,file)))return false;
        return true;
      }
    }
    internal bool UseLocal=Installed;
    internal bool Manual;
    internal bool Names;
    internal bool Active{ get{return speech!=null||worker!=null;} }
    internal bool CanFinish{get;private set;}
    internal Action<string> Status;
    internal static string NormalizeNames(string s){
      return s.Replace("伯德之门","博德之门").Replace("博得之门","博德之门")
        .Replace("阿斯戴伦","阿斯代伦").Replace("阿斯戴轮","阿斯代伦")
        .Replace("隐心","影心").Replace("明莎拉","明萨拉");
    }
    public Listen(Dispatcher ui){
      dispatcher=ui;
      deadline=new DispatcherTimer{Interval=TimeSpan.FromSeconds(18)};
      deadline.Tick+=delegate { if(Active) Finish(null,"听写超时，麦克风已关闭。"); };
    }
    internal static SpeechRecognitionEngine Create(){
      var e=new SpeechRecognitionEngine(CultureInfo.GetCultureInfo("zh-CN"));
      try {
        e.InitialSilenceTimeout=TimeSpan.FromSeconds(6);
        e.BabbleTimeout=TimeSpan.FromSeconds(6);
        e.EndSilenceTimeout=TimeSpan.FromMilliseconds(1050);
        e.EndSilenceTimeoutAmbiguous=TimeSpan.FromMilliseconds(1350);
        e.LoadGrammar(new DictationGrammar());
        return e;
      }catch{e.Dispose();throw;}
    }
    Action<string,string> onEnd;
    Action<string> onPhrase;
    async void RunWorker(Process p){
      try{
        string result=null;
        while(worker==p){
          string line=await p.StandardOutput.ReadLineAsync();
          if(worker!=p)return;
          if(line==null)break;
          if(line=="LISTENING"){
            CanFinish=true;
            if(Status!=null) Status(Manual?"正在听 · 说完点「完成」 · 最长 20 秒":"正在听 · 停顿 1.7 秒或点「完成」");
          }else if(line=="DECODING"){
            CanFinish=false;
            if(Status!=null) Status("已关闭麦克风 · 本机识别中…");
          }else if(line=="TIMEOUT"){
            Finish(null,"已到 20 秒，未发送。请分成两句再说。");return;
          }else if(line.StartsWith("TEXT ")) result=line.Substring(5).Trim();
        }
        if(worker!=p)return;
        if(result==null)Finish(null,"识别失败，请检查麦克风或切换 Windows 听写。");
        else if(result.Length==0)Finish(null,"没听清，请重试或改用手动结束。");
        else Finish(result,null);
      }catch(Exception){
        if(worker==p)Finish(null,"识别程序中断，未发送。");
      }
    }
    internal void EndPhrase(){
      if(!CanFinish||worker==null)return;
      CanFinish=false;
      try{worker.StandardInput.WriteLine("finish");}
      catch(Exception){Finish(null,"麦克风已关闭，未发送。");}
    }
    internal void Start(Action<string> preview, Action<string,string> complete){
      if(Active) return;
      onEnd=complete; onPhrase=preview;
      try{
        if(UseLocal){
          var spec=new ProcessStartInfo(Exe,Manual?"--manual":"--mic"){
            UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Extension,
            RedirectStandardInput=true,RedirectStandardOutput=true,StandardOutputEncoding=Encoding.UTF8
          };
          worker=Process.Start(spec);
          deadline.Interval=TimeSpan.FromSeconds(33);
          deadline.Start();
          RunWorker(worker);
          return;
        }
        deadline.Interval=TimeSpan.FromSeconds(18);
        var current=Create();
        speech=current;
        current.SpeechHypothesized+=delegate(object sender,SpeechHypothesizedEventArgs e){
          string text=e.Result.Text;
          dispatcher.BeginInvoke(new Action(delegate{ if(speech==current) onPhrase(text); }));
        };
        current.RecognizeCompleted+=delegate(object sender,RecognizeCompletedEventArgs e){
          string text=null;
          if(e.Error==null && !e.Cancelled && e.Result!=null) text=e.Result.Text;
          dispatcher.BeginInvoke(new Action(delegate{if(speech==current) Finish(text,String.IsNullOrWhiteSpace(text)?"没听清，再试一次或直接打字。":null);}));
        };
        current.SetInputToDefaultAudioDevice();
        current.RecognizeAsync(RecognizeMode.Single);
        deadline.Start();
      } catch {Finish(null,"听写不可用，请检查中文语音包和麦克风权限。");}
    }
    void Finish(string text,string error){
      var done=onEnd;
      Dispose();
      if(done!=null) done(Names&&text!=null?NormalizeNames(text):text,error);
    }
    public void Dispose(){
      deadline.Stop();
      CanFinish=false;
      var child=worker;worker=null;
      if(child!=null){
        try{if(!child.HasExited) child.Kill();}catch(InvalidOperationException){}finally{child.Dispose();}
      }
      var old=speech; speech=null; onEnd=null; onPhrase=null;
      if(old==null) return;
      try{old.RecognizeAsyncCancel();}catch(InvalidOperationException){}
      try{old.Dispose();}catch(InvalidOperationException){}
    }
  }
}
