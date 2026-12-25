using System;
using System.Diagnostics;
using System.Reactive.Linq;
using Serilog.Events;

namespace Aion.Util.Serilog;

// TODO: Move this extension to Wiretap.
public static class LogEventObservableExtensions
{
    extension(IObservable<LogEvent> source)
    {
        /// <summary>Filters events to the trace active when this method is called.</summary>
        public IObservable<LogEvent> ForCurrentTrace()
        {
            // meta: Capture the trace here. During event delivery, Activity.Current belongs to the event's producer.
            var traceId = Activity.Current!.TraceId;
            return source.Where(e => e.TraceId == traceId);
        }
    }
}
