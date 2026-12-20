using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using NAudio.Wave;
using SherpaOnnx;

namespace CampfireSpeech {
  // Separate 64-bit process. A worker only opens a device on --mic, never for tests.
  class Engine {
    const int Rate=16000;
    static float[] ReadTestWave(){
      using(var data=new MemoryStream()){
        Console.OpenStandardInput().CopyTo(data);
        data.Position=0;
        using(var wave=new WaveFileReader(data))
        using(var pcm=WaveFormatConversionStream.CreatePcmStream(wave))
        using(var convert=new WaveFormatConversionStream(new WaveFormat(Rate,16,1),pcm))
        using(var bytes=new MemoryStream()){
          convert.CopyTo(bytes);
          return Samples(bytes.ToArray());
        }
      }
    }
    static float[] Samples(byte[] bytes){
      float[] result=new float[bytes.Length/2];
      for(int i=0;i<result.Length;i++)result[i]=BitConverter.ToInt16(bytes,i*2)/32768f;
      return result;
    }
    static float[] Capture(bool manual){
      using(var bytes=new MemoryStream())
      using(var stop=new ManualResetEventSlim())
      using(var closed=new ManualResetEventSlim())
      using(var device=new WaveInEvent{WaveFormat=new WaveFormat(Rate,16,1),BufferMilliseconds=50}){
        int voiced=0,quiet=0,frames=0;
        bool failed=false;
        device.DataAvailable+=delegate(object sender, WaveInEventArgs e){
          bytes.Write(e.Buffer,0,e.BytesRecorded);
          double energy=0;
          for(int i=0;i+1<e.BytesRecorded;i+=2){double x=BitConverter.ToInt16(e.Buffer,i);energy+=x*x;}
          double rms=Math.Sqrt(energy/Math.Max(1,e.BytesRecorded/2));
          ++frames;
          if(rms>170){voiced++;quiet=0;}else{quiet++;}
          // Keep all audio, including the first syllable and mid-phrase pauses.
          if(!manual && ((voiced>=4 && quiet>=34) || (voiced==0 && frames>=150)))stop.Set();
        };
        device.RecordingStopped+=delegate(object sender,StoppedEventArgs e){failed=e.Exception!=null;stop.Set();closed.Set();};
        device.StartRecording();
        Console.WriteLine("LISTENING");
        Task.Run(delegate{
          try{if(Console.ReadLine()=="finish")stop.Set();}catch(ObjectDisposedException){}
        });
        bool timedOut=!stop.Wait(20000);
        device.StopRecording();
        if(!closed.Wait(2000)||failed)throw new IOException();
        if(timedOut)throw new TimeoutException();
        if(!manual&&voiced==0)return new float[0];
        return Samples(bytes.ToArray());
      }
    }
    static string Decode(float[] samples){
      if(samples.Length<Rate/5)return "";
      var config=new OfflineRecognizerConfig();
      config.FeatConfig.SampleRate=Rate;
      config.FeatConfig.FeatureDim=80;
      config.ModelConfig.SenseVoice.Model="model.int8.onnx";
      config.ModelConfig.SenseVoice.Language="zh";
      config.ModelConfig.SenseVoice.UseInverseTextNormalization=1;
      config.ModelConfig.Tokens="tokens.txt";
      config.ModelConfig.NumThreads=2;
      config.ModelConfig.Provider="cpu";
      config.DecodingMethod="greedy_search";
      using(var recognizer=new OfflineRecognizer(config))
      using(var stream=recognizer.CreateStream()){
        stream.AcceptWaveform(Rate,samples);
        recognizer.Decode(stream);
        return Regex.Replace(stream.Result.Text,@"<\|[^|]*\|>","").Trim().Replace("\n"," ").Replace("\r"," ");
      }
    }
    static int Main(string[] args){
      Console.OutputEncoding=new UTF8Encoding(false);
      try{
        if(args.Length!=1||(args[0]!="--wav"&&args[0]!="--mic"&&args[0]!="--manual"))return 2;
        var samples=args[0]=="--wav"?ReadTestWave():Capture(args[0]=="--manual");
        Console.WriteLine("DECODING");
        Console.WriteLine("TEXT "+Decode(samples));
        return 0;
      }catch(TimeoutException){Console.WriteLine("TIMEOUT");return 4;}
       catch(Exception e){Console.Error.WriteLine(e.GetType().Name);return 1;}
    }
  }
}
