using System;
using System.Text.Json.Nodes;

namespace Aion.Util.Json;

public static class JsonValueExtensions
{
    extension(JsonValue jsonValue)
    {
        /// <summary>Returns the native primitive so Scriban evaluates the value instead of the JSON node.</summary>
        public object ToNative()
        {
            if (jsonValue.TryGetValue<string>(out var text))
            {
                return text;
            }

            if (jsonValue.TryGetValue<bool>(out var boolean))
            {
                return boolean;
            }

            // Deserialized numbers support several representations. Manually created values retain their CLR type.
            if (jsonValue.TryGetValue<int>(out var integer))
            {
                return integer;
            }

            if (jsonValue.TryGetValue<long>(out var longInteger))
            {
                return longInteger;
            }

            if (jsonValue.TryGetValue<decimal>(out var number))
            {
                return number;
            }

            if (jsonValue.TryGetValue<double>(out var floatingPoint) && double.IsFinite(floatingPoint))
            {
                return floatingPoint;
            }

            throw new InvalidOperationException($"Unsupported JSON primitive '{jsonValue.GetValueKind()}'.");
        }
    }
}
