namespace DCSNavLink.Server;

/// <summary>Tiny file logger (%APPDATA%\DCSNavLink\log.txt, rolled at 1 MB) with an in-memory tail for the UI.</summary>
public static class Log
{
    static readonly object Gate = new();
    static readonly Queue<string> Tail = new();
    public static string FilePath { get; } = Path.Combine(AppSettings.Dir, "log.txt");
    public static event Action<string>? Line;

    public static void Info(string m) => Write("INFO", m);
    public static void Warn(string m) => Write("WARN", m);
    public static void Error(string m) => Write("ERROR", m);

    public static string[] Recent()
    {
        lock (Gate) return Tail.ToArray();
    }

    static void Write(string level, string msg)
    {
        string line = $"{DateTime.Now:HH:mm:ss} {level,-5} {msg}";
        lock (Gate)
        {
            Tail.Enqueue(line);
            while (Tail.Count > 300) Tail.Dequeue();
            try
            {
                Directory.CreateDirectory(AppSettings.Dir);
                var fi = new FileInfo(FilePath);
                if (fi.Exists && fi.Length > 1_000_000) File.Move(FilePath, FilePath + ".1", true);
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd} {line}{Environment.NewLine}");
            }
            catch { /* logging must never crash the app */ }
        }
        Line?.Invoke(line);
    }
}
