namespace Aion.Core.Specs;

public interface ISpec<in T>
{
    void LogErrorsIn(T subject);
}
