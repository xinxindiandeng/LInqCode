namespace LinqCode.Abstractions.Execution;

public interface IQuerySessionFactory
{
    IQuerySession Create(ExecutionOptions options);
}
