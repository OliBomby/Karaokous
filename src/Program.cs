global using static SDL2.SDL;
global using static SDL2.SDL.SDL_Keycode;
using Karaoke;

System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
foreach (var file in args) Console.WriteLine(Charts.Read(file));
