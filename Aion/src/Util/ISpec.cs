namespace Aion.Util.Specs;

public interface ISpec<in T>
{
    void LogErrorsIn(T subject);
}
