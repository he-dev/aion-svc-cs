using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using Serilog.Events;
using Serilog.Formatting;
using Serilog.Formatting.Display;

namespace Aion.Util.Serilog;

public static class LogEventExtensions
{
    extension(IEnumerable<LogEvent> events)
    {
        public IEnumerable<string> Format(string template, IFormatProvider? formatProvider = null)
        {
            return events.Format(new MessageTemplateTextFormatter(template, formatProvider));
        }

        private IEnumerable<string> Format(ITextFormatter formatter)
        {
            return events.Select(e =>
            {
                using var writer = new StringWriter();
                formatter.Format(e, writer);
                return writer.ToString();
            });
        }
    }

    extension(LogEventLevel level)
    {
        public bool IsGreaterThanOrEqual(Microsoft.Extensions.Logging.LogLevel minLogLevel)
        {
            return level >= minLogLevel switch
            {
                Microsoft.Extensions.Logging.LogLevel.Trace => LogEventLevel.Verbose,
                Microsoft.Extensions.Logging.LogLevel.Debug => LogEventLevel.Debug,
                Microsoft.Extensions.Logging.LogLevel.Information => LogEventLevel.Information,
                Microsoft.Extensions.Logging.LogLevel.Warning => LogEventLevel.Warning,
                Microsoft.Extensions.Logging.LogLevel.Error => LogEventLevel.Error,
                Microsoft.Extensions.Logging.LogLevel.Critical => LogEventLevel.Fatal,
                Microsoft.Extensions.Logging.LogLevel.None => (LogEventLevel)int.MaxValue,
                _ => throw new ArgumentOutOfRangeException(nameof(minLogLevel), minLogLevel, null)
            };
        }
    }

    extension(IReadOnlyDictionary<string, LogEventPropertyValue> properties)
    {
        public bool WhereScalar<T>(string name, Func<T, bool>? predicate = null)
        {
            return
                properties.TryGetValue(name, out var property)
                && property is ScalarValue { Value: T scalar }
                && (predicate?.Invoke(scalar) ?? true);
        }

        [return: NotNullIfNotNull("defaultValue")]
        public T? ScalarOrDefault<T>(string name, T? defaultValue = default)
        {
            return
                properties.TryGetValue(name, out var property) && property is ScalarValue { Value: T scalar }
                    ? scalar
                    : defaultValue;
        }

        public T Scalar<T>(string name)
        {
            return
                properties.TryGetValue(name, out var property) && property is ScalarValue { Value: T scalar }
                    ? scalar
                    : throw new ArgumentException($"Unknown scalar '{name}'", nameof(name));
        }
    }


    public static bool TryGetScalar<T>(this LogEvent logEvent, string name, [MaybeNullWhen(false)] out T value)
    {
        if (logEvent.Properties.TryGetValue(name, out var property) && property is ScalarValue { Value: T scalar })
        {
            value = scalar;
            return true;
        }

        value = default;
        return false;
    }
}