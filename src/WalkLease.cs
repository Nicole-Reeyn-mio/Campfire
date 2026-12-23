using System;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Text;
using System.Threading;
using System.Windows.Threading;

namespace Campfire {
  // A single foreground trial, independent of the observer's file polling.
  // Nothing is persisted. A blocked dispatcher cannot renew this permission.
  internal sealed class WalkLease:IDisposable {
    internal const int Size=72, Magic=0x31574643, ProbeMagic=0x31504643;
    readonly bool probe;
    internal bool Inspected {get{return probe&&Phase==24&&Failure==null&&frames==0;}}
    internal static string Channel {
      get{
#if OFFLINE_CHECKS
        var scope=Environment.GetEnvironmentVariable("CAMPFIRE_TEST_CHANNEL");
        if(!Valid(scope))throw new InvalidOperationException("Isolated test scope required");
        return @"Local\Campfire.Test.Walk."+scope;
#else
        return @"Local\Campfire.Walk.1";
#endif
      }
    }
    static bool Valid(string token){
      if(token==null||token.Length!=32)return false;
      foreach(char c in token)if(!((c>='a'&&c<='f')||(c>='0'&&c<='9')))return false;
      return true;
    }
    internal static long Now {
      get{
        long t=Stopwatch.GetTimestamp(),f=Stopwatch.Frequency;
        return t/f*1000+t%f*1000/f;
      }
    }
    MemoryMappedFile file;
    MemoryMappedViewAccessor view;
    readonly DispatcherTimer timer;
    readonly Action<int> changed;
    readonly Func<bool> allowed;
    readonly CancellationTokenSource limit;
    readonly object sync=new object();
    readonly long born;
    long last,seen;
    int peer,frames;
    bool closed,revoked;
    internal string Failure {get;private set;}
    internal int Phase {get;private set;}
    internal bool Landed {get{return Phase==6&&frames>0&&Failure==null;}}
    internal static string Label(int phase){
      switch(phase){
        case 0:return "等待实验组件";
        case 1:return "切回游戏，等待镜头稳定";
        case 2:return "先松开 F7";
        case 3:return "按住 F7 允许一步";
        case 4:return "继续按住 F7";
        case 5:return "正在试走，松开即停";
        case 6:return "摇杆已归零，等位置停稳";
        case 7:return "已松开 F7，本次试走结束。";
        case 8:return "游戏不在前台，试走已停止。";
        case 9:return "检测到其他操作，已交还控制。";
        case 10:return "路线许可中断。请核对队员、镜头和地面。";
        case 11:return "桌宠许可已过期，本次试走结束。";
        case 12:return "已有手柄或游戏输入环境不兼容，未接管。";
        case 13:return "实验手柄未就绪或已中断，已停止。";
        case 14:return "等候或行走超时，已停止。";
        case 15:case 16:return "行走采样异常，已停止。";
        case 17:return "没有收到有效方向。请检查镜头跟随和队员选择。";
        case 18:return "给出方向后仍停在原地，已撤回试走。请核对手柄模式或通路。";
        case 19:return "检测到计划外的移动，已停止。";
        case 20:return "无法确认镜头跟随或操控角色，试走已停止。";
        case 21:return "前方或两侧的地面不再合适，试走已停止。";
        case 22:return "旅伴看见危险，试走已停止。";
        case 23:return "队伍、角色控制或游戏状态改变，试走已停止。";
        case 24:return "角色、镜头和实验组件已连通。未创建手柄，未试走。";
        default:return "无法核对实验组件，已停止。";
      }
    }
    internal static string InspectionLabel(int phase){
      switch(phase){
        case 10:return "检查时路线或方向信号中断。请核对分组与位置。";
        case 12:return "已有手柄或输入环境不兼容，检查结束。";
        case 13:return "实验组件无法使用当前游戏的手柄接口。";
        case 17:return "没有收到检查信号。请确认已启用实验包，镜头正跟随旅伴。";
        case 20:return "检查未通过。无法确认镜头跟随或操控角色。";
        case 21:return "检查未通过。当前通路不适合试走。";
        case 22:return "旅伴看见危险，检查结束。";
        case 23:return "角色、队伍或现场状态改变，检查结束。";
        case 24:return Label(24);
        default:return "本机检查被中断。没有尝试行走。";
      }
    }
    internal WalkLease(string run,CancellationTokenSource timeout,Func<bool> valid,Action<int> notify,bool inspect=false){
      if(!Stopwatch.IsHighResolution||!Valid(run)||timeout==null||valid==null||notify==null)
        throw new Notice("无法准备单步试走。");
      limit=timeout;allowed=valid;changed=notify;probe=inspect;
      born=last=Now;
      timer=new DispatcherTimer(DispatcherPriority.Normal){Interval=TimeSpan.FromMilliseconds(50)};
      timer.Tick+=Pulse;
      try{
        timeout.Token.ThrowIfCancellationRequested();
        if(!valid())throw new Notice("试走许可已失效。");
        file=MemoryMappedFile.CreateNew(Channel,Size,MemoryMappedFileAccess.ReadWrite);
        view=file.CreateViewAccessor(0,Size);
        using(var self=Process.GetCurrentProcess())view.Write(4,self.Id);
        var bytes=Encoding.ASCII.GetBytes(run);view.WriteArray(16,bytes,0,bytes.Length);
        view.Write(8,born);Thread.MemoryBarrier();view.Write(0,probe?ProbeMagic:Magic);
        timer.Start();
      }catch(OperationCanceledException){Dispose();throw;}
      catch(Exception){Dispose();throw new Notice("无法独占本机试走许可，请稍后重新观察。");}
    }
    internal void Revoke(){
      lock(sync){
        if(revoked)return;
        revoked=true;
        if(view!=null){view.Write(0,0);Thread.MemoryBarrier();view.Write(8,0L);}
      }
    }
    void Fail(string problem){
      if(Failure!=null)return;
      Failure=problem;Revoke();timer.Stop();
      limit.Cancel();
    }
    void Pulse(object sender,EventArgs args){
      if(closed||revoked)return;
      try{
        if(limit.IsCancellationRequested){Revoke();return;}
        long now=Now;
        if(now<last||now-last>155||now-born>19000||!allowed()){Fail(Label(11));return;}
        int pid=view.ReadInt32(48);
        long beat=view.ReadInt64(56);
        int phase=view.ReadInt32(52),count=view.ReadInt32(64);
        if(view.ReadInt32(0)!=(probe?ProbeMagic:Magic)||phase==24&&!probe||
           probe&&(count!=0||phase>=2&&phase<=6)){Fail(Label(15));return;}
        if(phase>=7&&phase!=24){Fail(probe?InspectionLabel(phase):Label(phase));return;}
        if(pid==0||beat==0||phase==0){
          if(peer!=0||now-born>2600){Fail("未连上单步实验组件。没有继续请求行走。");return;}
        }else{
          // Sample the clock again after reading the other process's pulse.
          now=Now;
          if(pid<1||peer!=0&&pid!=peer||beat<seen||beat>now||phase<1||count<frames||
              (Phase==6&&phase!=6)||(Phase==5&&phase<5)||(Phase==4&&phase<4)||
              (phase<5&&count>0)||phase==6&&count==0||phase!=6&&now-beat>220){
            Fail(Label(15));return;
          }
          peer=pid;seen=beat;frames=count;
        }
        if(phase==24&&(pid==0||beat==0||!probe)){Fail(Label(15));return;}
        if(Phase!=phase){Phase=phase;changed(phase);}
        if(Inspected){Revoke();timer.Stop();limit.Cancel();return;}
        last=now;
        if(Landed){Revoke();timer.Stop();return;}
        lock(sync){if(!revoked)view.Write(8,now);}
      }catch(Exception){Fail(Label(15));}
    }
    public void Dispose(){
      if(closed)return;
      closed=true;timer.Stop();timer.Tick-=Pulse;
      Revoke();
      if(view!=null)view.Dispose();
      if(file!=null)file.Dispose();
    }
  }
}
