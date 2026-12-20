using System;
namespace Campfire {
  static class Renderer {
    [STAThread] public static int Main(string[] args) {
      try { Artwork.Preview("preview");return 0; }
      catch(Exception ex) {Console.Error.WriteLine(ex);return 1;}
    }
  }
}
