using System;
namespace Campfire {
  class Probe {
    static int Main(){
      try {
        using(var a=new Astra()){
          a.Check().GetAwaiter().GetResult();
          Console.WriteLine("ChatGPT sign-in and Astra in model list: OK");
          a.Budget().GetAwaiter().GetResult();
          Console.WriteLine("Budget check OK. No thread started.");
        }
        return 0;
      } catch (Exception e) { Console.Error.WriteLine(e);return 1; }
    }
  }
}
