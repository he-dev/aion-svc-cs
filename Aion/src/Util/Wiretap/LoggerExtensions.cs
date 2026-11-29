using Microsoft.Extensions.Logging;
using Wiretap.Core;
using Wiretap.Util.Logging;

namespace Aion.Util.Wiretap;

public static class LoggerExtensions
{
    public static PropertyLogger With<T>(this ILogger logger, T outro) where T : ActivityOutro
    {
        return logger.With((ActivityOutro.Key, outro.Value));
    }
}

public record ActivityOutro(string Value)
{
    public const string Key = "activity.outro";

    public static implicit operator (string Key, string Value)(ActivityOutro content) => (Key, content.Value);
}