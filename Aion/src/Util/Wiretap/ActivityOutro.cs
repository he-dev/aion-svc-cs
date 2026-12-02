namespace Aion.Util.Wiretap;


public record ActivityOutro(string Value)
{
    public const string Key = "activity.outro";

    public static implicit operator (string Key, string Value)(ActivityOutro content) => (Key, content.Value);
}