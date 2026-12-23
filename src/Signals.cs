using System;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Security.Principal;
using System.Text;
using System.Threading;

namespace Campfire {
  // Optional, one-way plain-text notice slot for this Windows login. No socket, no file, no model input.
  // Only the latest short message is relevant. Do not treat it as a trusted instruction.
  sealed class Signals : IDisposable {
    const int Limit=120;
    const int Bytes=1024;
#if OFFLINE_CHECKS
    // Test listeners and their --bubble child must never share a channel with a running pet.
    static readonly string Tag=TestTag();
    static string TestTag(){
      Guid value;
      if(!Guid.TryParseExact(Environment.GetEnvironmentVariable("CAMPFIRE_TEST_CHANNEL"),"N",out value))
        value=Guid.NewGuid();
      return @"Local\Campfire_Test_"+value.ToString("N");
    }
#else
    static string Tag {get{using(var id=WindowsIdentity.GetCurrent()) return @"Local\Campfire_6f2a_"+id.User.Value;}}
#endif
    MemoryMappedFile slot;
    EventWaitHandle bell;
    RegisteredWaitHandle registration;
    readonly object gate=new object();
    public Signals(Action<string> onNote){
      try {
        string tag=Tag;
        slot=MemoryMappedFile.CreateNew(tag+"_bubble",Bytes);
        bell=new EventWaitHandle(false,EventResetMode.AutoReset,tag+"_notify");
        registration=ThreadPool.RegisterWaitForSingleObject(bell,delegate {
          try {
            string s;
            lock(gate){
              if(slot==null) return;
              using(var src=slot.CreateViewAccessor(0,Bytes)){
                int n=src.ReadInt32(0);
                if(n<=0||n>Bytes-4)return;
                var data=new byte[n];
                src.ReadArray<byte>(4,data,0,n);
                src.Write(0,0);
                s=Clean(Encoding.UTF8.GetString(data));
              }
            }
            if(!String.IsNullOrEmpty(s)) onNote(s);
          } catch (IOException) { } catch (InvalidOperationException) { }
        },null,Timeout.Infinite,false);
      }catch{Dispose();throw;}
    }
    static string Clean(string s){
      if(String.IsNullOrWhiteSpace(s) || s.Length>Limit)return null;
      var b=new StringBuilder();
      foreach(char c in s){
        if(Char.IsControl(c)) b.Append(' ');
        else if(Char.GetUnicodeCategory(c)!=System.Globalization.UnicodeCategory.Format)b.Append(c);
      }
      return b.ToString().Trim();
    }
    internal static int Send(string text){
      text=Clean(text); if(String.IsNullOrEmpty(text)) return 3;
      try{
        string tag=Tag;
        var data=Encoding.UTF8.GetBytes(text);
        using(var map=MemoryMappedFile.OpenExisting(tag+"_bubble",MemoryMappedFileRights.Write))
        using(var target=map.CreateViewAccessor(0,Bytes,MemoryMappedFileAccess.Write))
        using(var done=EventWaitHandle.OpenExisting(tag+"_notify")){
          target.Write(0,0);
          target.WriteArray<byte>(4,data,0,data.Length);
          target.Write(0,data.Length);
          done.Set();
        }
        return 0;
      } catch(IOException){return 2;}catch(UnauthorizedAccessException){return 2;}
        catch(WaitHandleCannotBeOpenedException){return 2;}
    }
    public void Dispose(){
      lock(gate){
        if(registration!=null){registration.Unregister(null);registration=null;}
        if(bell!=null){bell.Dispose();bell=null;}
        if(slot!=null){slot.Dispose();slot=null;}
      }
    }
  }
}
