using System.Globalization;
using System.Text;

namespace Lens.App.Logging;

/// <summary>
/// Minimal structured log: one line per event, "timestamp LEVEL event key=value ...".
/// Avoids a logging package for a single-user desktop app. Never log credentials or personal data here.
/// </summary>
internal sealed class FileLog : IDisposable
{
    private readonly Lock _gate = new();
    private readonly StreamWriter _writer;

    public FileLog(string directory)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"lens-{DateTime.Now:yyyyMMdd}.log");
        _writer = new StreamWriter(path, append: true, Encoding.UTF8) { AutoFlush = true };
        FilePath = path;
    }

    public string FilePath { get; }

    public void Info(string eventName, params (string Key, object? Value)[] fields) => Write("INFO", eventName, null, fields);

    public void Warn(string eventName, params (string Key, object? Value)[] fields) => Write("WARN", eventName, null, fields);

    public void Error(string eventName, Exception exception, params (string Key, object? Value)[] fields) =>
        Write("ERROR", eventName, exception, fields);

    public void Dispose()
    {
        lock (_gate)
        {
            _writer.Dispose();
        }
    }

    private void Write(string level, string eventName, Exception? exception, (string Key, object? Value)[] fields)
    {
        var line = new StringBuilder()
            .Append(DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture))
            .Append(' ').Append(level)
            .Append(' ').Append(eventName);

        foreach (var (key, value) in fields)
        {
            line.Append(' ').Append(key).Append('=').Append(Format(value));
        }

        if (exception is not null)
        {
            line.Append(" exception=").Append(Format(exception.ToString()));
        }

        lock (_gate)
        {
            _writer.WriteLine(line.ToString());
        }
    }

    private static string Format(object? value)
    {
        var text = value switch
        {
            null => "null",
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? "null",
        };

        return text.Contains(' ', StringComparison.Ordinal) || text.Contains('\n', StringComparison.Ordinal)
            ? "\"" + text.Replace("\"", "'", StringComparison.Ordinal).ReplaceLineEndings(" | ") + "\""
            : text;
    }
}
