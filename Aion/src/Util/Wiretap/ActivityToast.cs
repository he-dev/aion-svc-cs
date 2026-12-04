namespace Aion.Util.Wiretap;


public record ActivityToast(string Value)
{
    public const string Key = "activity.toast";

    public static implicit operator (string Key, string Value)(ActivityToast content) => (Key, content.Value);
}