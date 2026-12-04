using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using Aion.Util.Wiretap;
using Serilog.Events;
using Serilog.Formatting;
using Serilog.Formatting.Display;
using Wiretap.Data;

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

        public IEnumerable<LogEvent> WhereLogger<TLoggerName>()
        {
            return events.Where(e => e.LoggerIs<TLoggerName>());
        }

        public IEnumerable<LogEvent> Where(ActivityEvent activityEvent)
        {
            return events.Where(e => e.WhereScalar<ActivityEvent>("activity.event", x => x == activityEvent));
        }

        public LogEvent Single(ActivityEvent activityEvent)
        {
            return events.Single(e => e.WhereScalar<ActivityEvent>("activity.event", x => x == activityEvent));
        }

        public LogEvent Single(ActivityToast activityToast)
        {
            return events.Single(e => e.WhereScalar<string>(ActivityToast.Key, x => StringComparer.InvariantCultureIgnoreCase.Equals(x, activityToast.Value)));
        }
    }

    extension(LogEventLevel level)
    {
        public bool WhereMin(Microsoft.Extensions.Logging.LogLevel minLogLevel)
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

    extension(LogEvent logEvent)
    {
        public bool ScalarExists(string name)
        {
            return
                logEvent.Properties.TryGetValue(name, out var property)
                && property is ScalarValue;
        }

        public bool LoggerIs<TLoggerName>()
        {
            return
                logEvent.Properties.TryGetValue("SourceContext", out var value)
                && value is ScalarValue { Value: string name }
                && StringComparer.OrdinalIgnoreCase.Equals(name, typeof(TLoggerName).FullName);
        }

        public bool WhereScalar<T>(string name, Func<T, bool> predicate)
        {
            return
                logEvent.Properties.TryGetValue(name, out var property)
                && property is ScalarValue { Value: T scalar }
                && predicate(scalar);
        }

        [return: NotNullIfNotNull("defaultValue")]
        public T? ScalarOrDefault<T>(string name, T? defaultValue = default)
        {
            return
                logEvent.Properties.TryGetValue(name, out var property) && property is ScalarValue { Value: T scalar }
                    ? scalar
                    : defaultValue;
        }

        public T Scalar<T>(string name)
        {
            return
                logEvent.Properties.TryGetValue(name, out var property)
                && property is ScalarValue { Value: T scalar }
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