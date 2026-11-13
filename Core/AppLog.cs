using System;
using System.IO;

namespace Vyperia.Optimizer;

internal static class AppLog
{
    private static readonly object Guard = new();
    private static string LogPath => Path.Combine(Recovery.DefaultFolder, "errors.log");

    internal static void Write(string operation, Exception error)
    {
        lock (Guard)
        {
            try
            {
                Directory.CreateDirectory(Recovery.DefaultFolder);
                var path = LogPath;
                if (File.Exists(path) && new FileInfo(path).Length > 256 * 1024)
                    File.Delete(path);
                File.AppendAllText(path, $"[{DateTimeOffset.Now:O}] {operation}: {error.Message}{Environment.NewLine}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { System.Diagnostics.Trace.TraceWarning(ex.Message); }
        }
    }

    internal static string Read()
    {
        lock (Guard)
        {
            try { return File.Exists(LogPath) ? File.ReadAllText(LogPath) : "No errors logged."; }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return error.Message; }
        }
    }
}
