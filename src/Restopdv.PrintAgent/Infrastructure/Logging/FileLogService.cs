using System.IO;
using System.Threading;
using Microsoft.Extensions.Logging;
using Restopdv.PrintAgent.Core.Interfaces;
using Restopdv.PrintAgent.Core.Models;

namespace Restopdv.PrintAgent.Infrastructure.Logging;

/// <summary>
/// Serviço de logs com rotação e limite de tamanho
/// </summary>
public class FileLogService : ILogService, IDisposable
{
    private readonly string _logDir;
    private readonly string _logFilePath;
    private readonly object _lock = new();
    private readonly int _maxLogSizeBytes;
    private readonly int _retentionDays;
    private readonly DateTime _lastCleanup = DateTime.MinValue;
        private System.Threading.Timer? _cleanupTimer;

    public string LogFilePath => _logFilePath;

    public FileLogService(int retentionDays = 7, int maxSizeMB = 5)
    {
        _retentionDays = retentionDays;
        _maxLogSizeBytes = maxSizeMB * 1024 * 1024;

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        _logDir = Path.Combine(appData, "Restopdv.PrintAgent", "logs");
        Directory.CreateDirectory(_logDir);

        _logFilePath = Path.Combine(_logDir, $"print-agent-{DateTime.Now:yyyy-MM-dd}.log");

        // Timer para cleanup periódico (a cada 6 horas)
        _cleanupTimer = new System.Threading.Timer(_ => CleanupOldLogs(_retentionDays, maxSizeMB), null, TimeSpan.FromHours(6), TimeSpan.FromHours(6));
    }

    public void Log(LogLevel level, string message, Exception? exception = null)
    {
        var entry = new LogEntry
        {
            Timestamp = DateTime.Now,
            Level = level,
            Message = message,
            Exception = exception?.ToString()
        };

        var line = FormatEntry(entry);

        lock (_lock)
        {
            try
            {
                File.AppendAllText(_logFilePath, line);
                CheckRotation();
            }
            catch
            {
                // Falha silenciosa de log não deve quebrar a aplicação
            }
        }
    }

    public IReadOnlyList<LogEntry> GetRecentLogs(int count = 100)
    {
        var entries = new List<LogEntry>();

        try
        {
            var files = Directory.GetFiles(_logDir, "print-agent-*.log")
                .OrderByDescending(f => f)
                .ToList();

            foreach (var file in files)
            {
                var lines = File.ReadAllLines(file);
                for (int i = lines.Length - 1; i >= 0 && entries.Count < count; i--)
                {
                    if (TryParseEntry(lines[i], out var entry))
                        entries.Add(entry);
                }
                if (entries.Count >= count) break;
            }
        }
        catch
        {
            // Ignora erro
        }

        return entries.Take(count).ToList();
    }

    public void CleanupOldLogs(int retentionDays, int maxSizeMB)
    {
        try
        {
            var cutoff = DateTime.Now.AddDays(-retentionDays);
            var maxBytes = maxSizeMB * 1024 * 1024;

            var files = Directory.GetFiles(_logDir, "print-agent-*.log")
                .Select(f => new FileInfo(f))
                .OrderBy(f => f.LastWriteTime)
                .ToList();

            // Remove por data
            foreach (var file in files.Where(f => f.LastWriteTime < cutoff).ToList())
            {
                try { file.Delete(); } catch { }
            }

            // Remove por tamanho total
            long totalSize = files.Sum(f => f.Length);
            foreach (var file in files)
            {
                if (totalSize <= maxBytes) break;
                try
                {
                    file.Delete();
                    totalSize -= file.Length;
                }
                catch { }
            }
        }
        catch
        {
            // Ignora erro
        }
    }

    private string FormatEntry(LogEntry entry)
    {
        var levelStr = entry.Level switch
        {
            LogLevel.Trace => "TRACE",
            LogLevel.Debug => "DEBUG",
            LogLevel.Information => "INFO ",
            LogLevel.Warning => "WARN ",
            LogLevel.Error => "ERROR",
            LogLevel.Critical => "FATAL",
            _ => "INFO "
        };

        var sb = new System.Text.StringBuilder();
        sb.Append($"[{entry.Timestamp:yyyy-MM-dd HH:mm:ss.fff}] [{levelStr}] {entry.Message}");
        if (!string.IsNullOrEmpty(entry.Exception))
            sb.Append($" | {entry.Exception}");
        sb.AppendLine();
        return sb.ToString();
    }

    private bool TryParseEntry(string line, out LogEntry entry)
    {
        entry = new LogEntry();
        try
        {
            // Formato: [2026-11-19 19:26:54.123] [INFO ] Mensagem
            if (line.Length < 26 || line[0] != '[') return false;

            var timestampStr = line[1..24];
            if (!DateTime.TryParseExact(timestampStr, "yyyy-MM-dd HH:mm:ss.fff", null, System.Globalization.DateTimeStyles.None, out var ts))
                return false;

            entry.Timestamp = ts;

            var levelStart = line.IndexOf("[", 26);
            var levelEnd = line.IndexOf("]", levelStart);
            if (levelStart < 0 || levelEnd < 0) return false;

            var levelStr = line[(levelStart + 1)..levelEnd].Trim();
            entry.Level = levelStr switch
            {
                "TRACE" => LogLevel.Trace,
                "DEBUG" => LogLevel.Debug,
                "INFO" => LogLevel.Information,
                "WARN" => LogLevel.Warning,
                "ERROR" => LogLevel.Error,
                "FATAL" => LogLevel.Critical,
                _ => LogLevel.Information
            };

            var msgStart = levelEnd + 2;
            if (msgStart >= line.Length) return false;

            var msg = line[msgStart..];
            var pipeIdx = msg.IndexOf(" | ");
            if (pipeIdx > 0)
            {
                entry.Message = msg[..pipeIdx];
                entry.Exception = msg[(pipeIdx + 3)..];
            }
            else
            {
                entry.Message = msg;
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private void CheckRotation()
    {
        try
        {
            var info = new FileInfo(_logFilePath);
            if (info.Length > _maxLogSizeBytes)
            {
                // Rotaciona: renomeia atual e cria novo
                var newName = Path.Combine(_logDir, $"print-agent-{DateTime.Now:yyyy-MM-dd-HHmmss}.log");
                File.Move(_logFilePath, newName, true);
            }
        }
        catch { }
    }

    public void Dispose()
    {
        _cleanupTimer?.Dispose();
        _cleanupTimer = null;
    }
}