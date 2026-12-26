using System;
using System.IO;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Serilog;
using Wiretap.Core;
using Wiretap.Util;

namespace Aion.Util.Serilog;

public class CreateLogger(ILogger<CreateLogger> logger)
{
    /// <summary>Creates a logger from a complete, rendered JSON configuration document.</summary>
    public global::Serilog.ILogger? FromJsonOrDefault(string configuration)
    {
        try
        {
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(configuration));
            var config = new ConfigurationBuilder().AddJsonStream(stream).Build();

            // Serilog silently creates a logger without sinks when its section is missing.
            config.GetRequiredSection(ConfigurationLoggerConfigurationExtensions.DefaultSectionName);
            return new LoggerConfiguration().ReadFrom.Configuration(config).CreateLogger();
        }
        catch (Exception e)
        {
            logger.Wired.Internal.LogError(e, "Failed to create a Serilog logger.");
        }

        return null;
    }
}
