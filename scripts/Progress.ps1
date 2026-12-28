# Показывает, что идёт работа: в консоли время шага растёт каждую секунду, в файле и на GitHub — только строка в начале и в конце.
# Пока время идёт, сама работа ничего не печатает: её вывод показывается, если шаг не удался.
if (!('EasyPassVault.Clock' -as [type])) {
    Add-Type -TypeDefinition @'
using System; using System.Diagnostics; using System.Threading;
namespace EasyPassVault {
    public static class Clock {
        static readonly object gate = new object(); static Timer timer; static Stopwatch watch; static string text; static bool live;
        static string Time() { return string.Format("{0}:{1:00}", (int)watch.Elapsed.TotalMinutes, watch.Elapsed.Seconds); }
        static void Draw(string end) {
            string line = text.PadRight(44) + " " + Time().PadLeft(5) + end; int width; try { width = Console.WindowWidth - 1; } catch { width = 79; }
            Console.Write("\r" + (line.Length > width ? line.Substring(0, width) : line.PadRight(width)));
        }
        public static void Start(string what) {
            Stop("", ConsoleColor.Gray);
            lock (gate) { text = what; watch = Stopwatch.StartNew(); live = !Console.IsOutputRedirected; if (!live) { Console.WriteLine(text); } else { Draw(""); timer = new Timer(delegate { lock (gate) if (timer != null) Draw(""); }, null, 1000, 1000); } }
        }
        public static void Stop(string word, ConsoleColor color) {
            lock (gate) {
                if (watch == null) return; if (timer != null) { timer.Dispose(); timer = null; }
                ConsoleColor before = Console.ForegroundColor; if (word.Length > 0) Console.ForegroundColor = color;
                if (live) { Draw(word.Length > 0 ? "  " + word : ""); Console.WriteLine(); } else if (word.Length > 0) Console.WriteLine(text + "  " + Time() + "  " + word);
                Console.ForegroundColor = before; watch = null;
            }
        }
    }
}
'@
}
function Start-Clock([string]$Text) { [EasyPassVault.Clock]::Start($Text) }
function Stop-Clock { [EasyPassVault.Clock]::Stop('готово', 'Green') }
function Stop-ClockFailed { [EasyPassVault.Clock]::Stop('ошибка', 'Red') }
